using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using BladeFlow.Core.Calibration;
using BladeFlow.Core.Commissioning;
using BladeFlow.Core.Config;
using BladeFlow.Core.Importers;
using BladeFlow.Core.Models;
using BladeFlow.Core.Motion;
using BladeFlow.Core.Planning;
using BladeFlow.Core.Spindle;
using BladeFlow.Core.Updates;
using BladeFlow.Core.Vision;

namespace BladeFlow.App;

public sealed class BridgeDispatcher : IDisposable
{
    public const string AppVersion = "0.7.37";

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly Form _ownerForm;
    private readonly Action<string> _emitEventJson;
    private readonly List<MachineProfile> _profiles = new();
    private readonly AppSettingsStore _settingsStore = new();
    private AppSettings _settings = new();
    private readonly List<string> _eventLog = new();
    private MachineProfile _activeProfile;
    private VectorDocument _originalDocument;
    private VectorDocument _document;
    private VectorDocument? _preNestDocument;
    private CutPlan _plan;
    private HardwareSafetyOptions _hardwareSafety = new();
    private JobExecutionOptions _jobOptions = new();
    private readonly ModbusSpindleController _spindleController = new();
    private IMotionController _controller;
    private ICameraService _camera = new SimulatedCameraService { SimulatedShiftX = 1.8, SimulatedShiftY = -1.2 };
    private AlignmentResult? _lastAlignment;
    private UpdateCheckResult? _lastUpdateCheck;
    private bool _adminUnlocked;

    public BridgeDispatcher(Form ownerForm, Action<string> emitEventJson)
    {
        _ownerForm = ownerForm;
        _emitEventJson = emitEventJson;

        _settings = _settingsStore.Load();
        LoadDefaultProfiles();
        LoadSavedTpsFolders();
        foreach (var prof in _profiles)
            EnsureCuttersAndOverrides(prof);

        _activeProfile = _profiles.FirstOrDefault(p => string.Equals(p.Id, _settings.ActiveProfileId, StringComparison.OrdinalIgnoreCase))
                         ?? _profiles.FirstOrDefault()
                         ?? CreateStandbyPlaceholderProfile();
        _jobOptions.ApplyHeightMap = _activeProfile.Features.HasHeightMapSensor &&
            ((_activeProfile.HeightMap?.Enabled ?? false) || (_activeProfile.LocalHeightMap?.Enabled ?? false));

        bool prodReady = IsProfileProductionReady(_activeProfile.Id);
        _hardwareSafety = new HardwareSafetyOptions
        {
            MonitorOnly = !prodReady,
            SpeedLimitPercent = _settings.PreferredSpeedLimitPercent,
            EStopActiveLow = _settings.EStopActiveLow,
            CollisionActiveLow = _settings.CollisionActiveLow,
            OutputsActiveLow = _settings.OutputsActiveLow,
            RequireHomingBeforeCut = prodReady
        }.Normalize();

        _spindleController.Configure(_settings.Spindle);

        _document = LoadInitialDocument();
        TpsToolCatalog.SyncDocumentLayersWithProfile(_document, _activeProfile);
        _originalDocument = CloneDoc(_document);
        _plan = ToolpathPlanner.Generate(_document, _activeProfile, _jobOptions.ApplyHeightMap);

        _controller = new SimulatedMotionController();
        _controller.StateChanged += OnControllerStateChanged;
        _ = _controller.ConnectAsync(_activeProfile);
        ApplySafetyOptionsToActiveController();
        _ = ConnectDefaultCameraAsync();
        AppendLog($"Aplicação iniciada v{AppVersion} com perfil '{_activeProfile.Name}' (Simulação activa; GTS em {(_hardwareSafety.MonitorOnly ? "Só Leitura" : "Produção")}).");
    }

    private void ApplySafetyOptionsToActiveController()
    {
        if (_controller.Mode == ControllerMode.GtsHardware)
        {
            _controller.UpdateSafetyOptions(_hardwareSafety);
            return;
        }

        _controller.UpdateSafetyOptions(new HardwareSafetyOptions
        {
            MonitorOnly = false,
            SpeedLimitPercent = 100,
            EStopActiveLow = _hardwareSafety.EStopActiveLow,
            CollisionActiveLow = _hardwareSafety.CollisionActiveLow,
            OutputsActiveLow = _hardwareSafety.OutputsActiveLow,
            CardNumber = _hardwareSafety.CardNumber
        }.Normalize());
        _controller.SetServoEnabled(true);
    }

    private static string BuildStableFolderId(string folderPath)
    {
        string norm = Path.GetFullPath(folderPath.Trim()).TrimEnd('\\', '/').ToUpperInvariant();
        byte[] hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(norm));
        return "tps-" + Convert.ToHexString(hash[..4]).ToLowerInvariant();
    }

    private void LoadSavedTpsFolders()
    {
        string managedRoot = _settingsStore.GetManagedLibraryRoot();
        foreach (string folder in _settings.ImportedTpsFolders)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                continue;

            try
            {
                if (_profiles.Any(p => string.Equals(p.SourceFolderPath, folder, StringComparison.OrdinalIgnoreCase)))
                    continue;

                var loaded = TpsParametersParser.LoadFromDirectory(folder);
                loaded.Id = BuildStableFolderId(folder);
                loaded.ModelFamily = TpsMachineCatalog.InferFamily(loaded.ModelType);
                loaded.IsManagedLibraryProfile = IsInsideDirectory(folder, managedRoot);
                if (_settings.ProfileNamesById.TryGetValue(loaded.Id, out string? savedName) &&
                    !string.IsNullOrWhiteSpace(savedName))
                {
                    loaded.Name = savedName;
                }
                if (!_profiles.Any(p => string.Equals(p.Id, loaded.Id, StringComparison.OrdinalIgnoreCase)))
                    _profiles.Add(loaded);
            }
            catch
            {
                // Ignore invalid or inaccessible user TPS folders at startup
            }
        }
    }

    private static bool IsInsideDirectory(string? childPath, string rootDir)
    {
        if (string.IsNullOrWhiteSpace(childPath) || string.IsNullOrWhiteSpace(rootDir))
            return false;
        try
        {
            string fullChild = Path.GetFullPath(childPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                               + Path.DirectorySeparatorChar;
            string fullRoot = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                              + Path.DirectorySeparatorChar;
            return fullChild.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private void SaveSettings()
    {
        try
        {
            _settingsStore.Save(_settings);
        }
        catch (Exception ex)
        {
            AppendLog($"Falha ao gravar definições: {ex.Message}");
        }
    }

    private void AppendLog(string message)
    {
        string entry = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] {message}";
        lock (_eventLog)
        {
            _eventLog.Add(entry);
            while (_eventLog.Count > 100)
                _eventLog.RemoveAt(0);
        }
    }

    private List<string> GetRecentLogsSnapshot()
    {
        lock (_eventLog)
        {
            return _eventLog.ToList();
        }
    }

    private async Task ConnectDefaultCameraAsync()
    {
        var camParams = _settings.Camera ?? BuildCameraParamsFromProfile(_activeProfile);
        await _camera.ConnectAsync(camParams);
        if (_camera is SimulatedCameraService simCam)
            simCam.SetNominalMarks(_document.RegistrationMarks);
    }

    private static CameraParameters BuildCameraParamsFromProfile(MachineProfile p) => new()
    {
        Exposure = p.Camera.Exposure > 0 ? p.Camera.Exposure : 17800.0,
        Gain = p.Camera.Gain,
        Threshold = p.Camera.Threshold0 > 0 ? p.Camera.Threshold0 : 80,
        MmPerPixel = Math.Abs(p.Camera.ScaleB) > 1e-4 ? Math.Abs(p.Camera.ScaleB) : 0.0525,
        ExpectedMarkRadiusMm = 3.0
    };

    private static MachineProfile CreateStandbyPlaceholderProfile()
    {
        var p = TpsMachineCatalog.CreateCustomSizeProfile("X9", 2500, 1600, "Sem Equipamento Configurado");
        p.Id = "__unconfigured__";
        p.IsCatalogPreset = false;
        return p;
    }

    private void LoadDefaultProfiles()
    {
        string baseDir = AppContext.BaseDirectory;
        string? samplesRoot = LocateSamplesRoot(baseDir);
        string? paramLibRoot = LocateParameterLibraryRoot(baseDir);

        var detectedDirs = TpsMachineCatalog.AutoDetectTpsFolders(new[]
        {
            Path.Combine(baseDir, "TPSParameters")
        });

        foreach (string folder in detectedDirs)
        {
            try
            {
                string normFolder = Path.GetFullPath(folder.Trim()).TrimEnd('\\', '/');
                if (_settings.HiddenAutoDetectedFolders.Any(h =>
                        string.Equals(h.Trim().TrimEnd('\\', '/'), normFolder, StringComparison.OrdinalIgnoreCase)))
                    continue;

                if (_profiles.Any(p => string.Equals(p.SourceFolderPath, folder, StringComparison.OrdinalIgnoreCase)))
                    continue;

                var loaded = TpsParametersParser.LoadFromDirectory(folder);
                loaded.Id = BuildStableFolderId(folder);
                loaded.IsAutoDetected = true;
                loaded.ModelFamily = TpsMachineCatalog.InferFamily(loaded.ModelType);
                if (!loaded.Name.StartsWith("[Auto]", StringComparison.OrdinalIgnoreCase))
                    loaded.Name = $"[Auto] {loaded.Name}";

                if (!_profiles.Any(p => string.Equals(p.Id, loaded.Id, StringComparison.OrdinalIgnoreCase)))
                    _profiles.Add(loaded);
            }
            catch
            {
                // Ignore malformed local TPSParameters folders
            }
        }

        foreach (var custom in _settings.CustomMachinePresets)
        {
            try
            {
                var built = TpsMachineCatalog.CreateCustomSizeProfile(
                    custom.FamilyCode,
                    custom.TableWidthMm,
                    custom.TableHeightMm,
                    custom.Name,
                    samplesRoot,
                    paramLibRoot);
                if (!string.IsNullOrWhiteSpace(custom.Id))
                    built.Id = custom.Id;
                if (!string.IsNullOrWhiteSpace(custom.OriginPosition))
                    built.OriginPosition = TpsMachineCatalog.NormalizeOriginPosition(custom.OriginPosition, built.OriginPosition);

                if (!_profiles.Any(p => string.Equals(p.Id, built.Id, StringComparison.OrdinalIgnoreCase)))
                    _profiles.Add(built);
            }
            catch
            {
                // Ignore invalid saved custom preset entries
            }
        }
    }

    private VectorDocument LoadInitialDocument()
    {
        return new VectorDocument { FileName = "Sem ficheiro", Format = string.Empty };
    }

    private static string? LocateSamplesRoot(string startDir)
        => LocateFolderUpwards(startDir, "samples");

    private static string? LocateParameterLibraryRoot(string startDir)
        => LocateFolderUpwards(startDir, "Parameter Library");

    private static string? LocateFolderUpwards(string startDir, string folderName)
    {
        string local = Path.Combine(startDir, folderName);
        if (Directory.Exists(local)) return local;

        var dir = new DirectoryInfo(startDir);
        while (dir != null)
        {
            string candidate = Path.Combine(dir.FullName, folderName);
            if (Directory.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        return null;
    }

    private void OnControllerStateChanged(ControllerState state)
    {
        var payload = JsonSerializer.Serialize(new { eventName = "telemetry", @event = "telemetry", data = state }, JsonOptions);
        _emitEventJson(payload);
    }

    private void EmitHeightMapProgress(HeightMapScanProgress prog)
    {
        var payload = JsonSerializer.Serialize(new { eventName = "heightMapProgress", @event = "heightMapProgress", data = prog }, JsonOptions);
        _emitEventJson(payload);
    }

    public async Task<string> HandleMessageAsync(string rawJson)
    {
        string id = "";
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;
            id = root.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
            string method = root.GetProperty("method").GetString() ?? "";
            var p = root.TryGetProperty("params", out var pEl) ? pEl : default;

            object? result = method switch
            {
                "app.init" => BuildInitPayload(),
                "auth.unlock" => UnlockAdmin(p),
                "auth.lock" => LockAdmin(),
                "app.setTechnicianMode" => SetTechnicianMode(p),
                "catalog.get" => TpsMachineCatalog.GetFamilies(),
                "profile.list" => _profiles.Select(MapProfileDto).ToList(),
                "profile.select" => await SelectProfileAsync(GetStr(p, "profileId")),
                "profile.configureCustom" => await ConfigureCustomProfileAsync(p),
                "profile.loadDemo" => await LoadDemoProfileAsync(p),
                "profile.delete" => await DeleteProfileAsync(GetStr(p, "profileId")),
                "profile.clearAll" => await ClearAllProfilesAsync(),
                "profile.setProductionReady" => SetProductionReady(p),
                "profile.setOrigin" => SetProfileOrigin(p),
                "profile.setVacuumZones" => SetProfileVacuumZones(p),
                "profile.updateSystemParams" => UpdateSystemParams(p),
                "profile.importFolder" => await ImportTpsFolderOnUiAsync(),
                "profile.scanTpsFolder" => await ScanTpsFolderAsync(p),
                "profile.scanTpsZip" => await ScanTpsZipAsync(p),
                "profile.importScanned" => await ImportScannedCandidateAsync(p),
                "profile.exportBackupZip" => await ExportProfileBackupZipAsync(p),
                "file.openDialog" => await OpenFileOnUiAsync(),
                "file.importContent" => ImportFromBase64(GetStr(p, "fileName"), GetStr(p, "contentBase64")),
                "layer.update" => UpdateLayer(p.GetProperty("layer")),
                "layer.reorder" => ReorderLayer(GetStr(p, "layerId"), GetInt(p, "direction")),
                "material.apply" => ApplyMaterial(GetStr(p, "materialName")),
                "document.transform" => TransformDocument(p),
                "document.nest" => NestDocument(p),
                "document.undoNest" => UndoNestDocument(),
                "plan.generate" => RebuildPlan(),
                "tool.update" => UpdateToolHead(p),
                "tool.setColor" => SetToolColor(p),
                "motion.connect" => await SwitchControllerModeAsync(GetStr(p, "mode")),
                "motion.setServo" => _controller.SetServoEnabled(GetBool(p, "enabled")),
                "motion.setSafetyOptions" => ApplySafetyOptions(p),
                "motion.setOutputBit" => CallVoid(() => _controller.SetDigitalOutput(GetInt(p, "bit"), GetBool(p, "enabled"))),
                "hardware.diagnostics" => GetHardwareDiagnostics(),
                "spindle.configure" => ConfigureSpindle(p),
                "job.setOptions" => UpdateJobOptions(p),
                "motion.home" => await HomeAxesAsync(p),
                "motion.jog" => await _controller.JogAsync(
                    GetStr(p, "axis"),
                    GetDouble(p, "deltaMm"),
                    Math.Clamp(GetDouble(p, "speedMmPerSec", 30.0), 1.0, 500.0)),
                "motion.setOrigin" => await SetOriginAsync(),
                "motion.setOriginAtLaser" => await SetOriginAtLaserAsync(),
                "motion.goToOrigin" => await GoToOriginAsync(),
                "motion.measureHeight" => await MeasureToolHeightSafeAsync(p),
                "motion.vacuum" => SetVacuum(p),
                "motion.blowback" => CallVoid(() => _controller.SetBlowback(GetBool(p, "enabled"))),
                "motion.spindle" => SetSpindle(p),
                "motion.eot" => CallVoid(() => _controller.SetEot(GetBool(p, "enabled"))),
                "motion.laser" => CallVoid(() => _controller.SetLaser(GetBool(p, "enabled"))),
                "motion.laserPreview" => StartLaserPreview(),
                "motion.conveyor" => await _controller.FeedConveyorAsync(GetDouble(p, "distanceMm"), 40.0),
                "motion.startJob" => StartJob(p),
                "motion.pause" => CallVoid(() => _controller.Pause()),
                "motion.resume" => CallVoid(() => _controller.Resume()),
                "motion.stop" => await StopJobAsync(),
                "motion.estop" => HandleEStop(),
                "motion.reset" => _controller.ResetAlarm(),
                "ccd.connect" => await SwitchCameraModeAsync(GetBool(p, "hardware")),
                "ccd.setParams" => UpdateCameraParams(p),
                "ccd.captureFrame" => await CaptureFrameDtoAsync(),
                "ccd.generateMarks" => GenerateMarks(),
                "ccd.scanAndAlign" => await ScanAndAlignAsync(),
                "ccd.resetAlignment" => ResetAlignment(),
                "ccd.detectMarks" => _document.RegistrationMarks,
                "calibration.saveToolHeight" => SaveToolHeightCalibration(p),
                "calibration.saveAAxisHomeOffset" => SaveAAxisHomeOffset(p),
                "calibration.saveCameraOffset" => SaveCameraOffsetCalibration(p),
                "calibration.saveCutterOffset" => SaveCutterOffsetCalibration(p),
                "calibration.saveVCut" => SaveVCutCalibration(p),
                "calibration.markCompleted" => MarkCalibrationCompleted(p),
                "calibration.cutTestCircle" => CutTestCircle(p),
                "calibration.generateVCutTest" => GenerateVCutTest(p),
                "heightMap.configure" => ConfigureHeightMap(p),
                "heightMap.scan" => await ScanHeightMapAsync(p),
                "heightMap.cancelScan" => await CancelHeightMapScanAsync(),
                "heightMap.clear" => ClearHeightMap(p),
                "heightMap.importIni" => await ImportHeightMapOnUiAsync(p),
                "heightMap.exportIni" => await ExportHeightMapOnUiAsync(p),
                "commissioning.get" => BuildCommissioningSnapshot(),
                "commissioning.setStep" => UpdateCommissioningStep(p),
                "commissioning.runStep" => await RunCommissioningStepAsync(p),
                "commissioning.pickMvDll" => await PickMvCameraDllOnUiAsync(),
                "commissioning.completeForSimulation" => CompleteCommissioningForSimulation(),
                "commissioning.reset" => ResetCommissioning(),
                "diagnostics.export" => await ExportDiagnosticsOnUiAsync(),
                "update.check" => await CheckForUpdateAsync(GetBool(p, "manual")),
                "update.skip" => SkipUpdateVersion(GetStr(p, "version")),
                "update.install" => await InstallUpdateAsync(),
                "update.openReleasePage" => OpenUpdateReleasePage(),
                _ => throw new InvalidOperationException($"Unknown bridge method: {method}")
            };

            return JsonSerializer.Serialize(new { id, ok = true, data = result }, JsonOptions);
        }
        catch (Exception ex)
        {
            return JsonSerializer.Serialize(new { id, ok = false, error = ex.Message }, JsonOptions);
        }
    }

    private object BuildInitPayload() => new
    {
        appVersion = AppVersion,
        profiles = _profiles.Select(MapProfileDto).ToList(),
        catalog = TpsMachineCatalog.GetFamilies(),
        activeProfileId = _profiles.Count > 0 ? _activeProfile.Id : string.Empty,
        hasConfiguredMachines = _profiles.Count > 0,
        adminUnlocked = _adminUnlocked,
        technicianMode = _adminUnlocked && _settings.TechnicianMode,
        productionReady = IsProfileProductionReady(_activeProfile.Id),
        calibrationCompleted = _profiles.Count > 0 && IsProfileCalibrated(_activeProfile.Id),
        document = _document,
        plan = _plan,
        state = _controller.GetState(),
        jobOptions = _jobOptions,
        spindleConfig = _spindleController.Config,
        gtsAvailable = FindGtsDllForCurrentProfile() != null,
        mvAvailable = FindMvCameraDllForCurrentProfile() != null,
        commissioning = BuildCommissioningSnapshot()
    };

    private IEnumerable<string> GetNativeDllSearchFolders()
        => _settings.ImportedTpsFolders.Concat(_settings.NativeDllSearchFolders);

    private void RememberNativeDllFolder(string? folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
            return;

        try
        {
            string norm = Path.GetFullPath(folderPath.Trim()).TrimEnd('\\', '/');
            if (string.IsNullOrEmpty(norm) || !Directory.Exists(norm))
                return;

            string? root = Path.GetPathRoot(norm)?.TrimEnd('\\', '/');
            if (string.Equals(norm, root, StringComparison.OrdinalIgnoreCase))
                return;

            if (!_settings.NativeDllSearchFolders.Any(f =>
                    string.Equals(f.Trim().TrimEnd('\\', '/'), norm, StringComparison.OrdinalIgnoreCase)))
            {
                _settings.NativeDllSearchFolders.Add(norm);
            }
        }
        catch
        {
            // Ignore invalid folder paths
        }
    }

    private void TryCaptureEquipmentMvDll(params string?[] folders)
    {
        var validFolders = folders
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Select(f => f!.Trim())
            .Where(Directory.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (validFolders.Count == 0)
            return;

        string? found64 = HikvisionNativeBridge.FindMvCameraDllInFolders(validFolders, want32Bit: false, maxDepth: 3);
        if (!string.IsNullOrWhiteSpace(found64))
        {
            if (string.IsNullOrWhiteSpace(_settings.CustomMvCameraDllPath) ||
                !File.Exists(_settings.CustomMvCameraDllPath) ||
                HikvisionNativeBridge.IsExplicitly32BitPe(_settings.CustomMvCameraDllPath))
            {
                _settings.CustomMvCameraDllPath = found64;
            }
            RememberNativeDllFolder(Path.GetDirectoryName(found64));
            AppendLog($"Biblioteca Hikvision MvCameraControl.dll x64 detectada na pasta do equipamento: {found64}");
            return;
        }

        string? found32 = HikvisionNativeBridge.FindMvCameraDllInFolders(validFolders, want32Bit: true, maxDepth: 3);
        if (!string.IsNullOrWhiteSpace(found32))
        {
            AppendLog($"Aviso: MvCameraControl.dll encontrada na pasta do equipamento ({found32}) é 32-bit (x86); o BladeFlow requer 64-bit (Win64_x64).");
        }
    }

    private string? FindGtsDllForCurrentProfile()
        => GtsNativeBridge.FindGtsDllPath(_activeProfile.SourceFolderPath, GetNativeDllSearchFolders());

    private string? FindMvCameraDllForCurrentProfile()
        => HikvisionNativeBridge.FindMvCameraDllPath(
            _activeProfile.SourceFolderPath,
            GetNativeDllSearchFolders(),
            _settings.CustomMvCameraDllPath);

    private bool IsProfileProductionReady(string profileId)
    {
        if (_settings.ProductionApprovedProfiles.Any(id => string.Equals(id, profileId, StringComparison.OrdinalIgnoreCase)))
            return true;

        if (_settings.CommissioningByProfile.TryGetValue(profileId, out var rec) &&
            rec.Steps.Count >= 8 &&
            rec.Steps.Values.All(s => s.Status == CommissioningStepStatus.Passed))
        {
            return true;
        }

        return false;
    }

    private bool IsProfileCalibrated(string profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId) || string.Equals(profileId, "__unconfigured__", StringComparison.OrdinalIgnoreCase))
            return false;

        return _settings.CalibratedProfiles.Any(id => string.Equals(id, profileId, StringComparison.OrdinalIgnoreCase));
    }

    private object UnlockAdmin(JsonElement p)
    {
        string password = GetStr(p, "password");
        if (TechnicianAuthService.VerifyPassword(password))
        {
            _adminUnlocked = true;
            AppendLog("Acesso técnico desbloqueado.");
            return new { unlocked = true };
        }

        AppendLog("Tentativa de acesso técnico com palavra-passe incorrecta.");
        return new { unlocked = false, error = "Palavra-passe incorrecta." };
    }

    private object LockAdmin()
    {
        _adminUnlocked = false;
        _settings.TechnicianMode = false;
        SaveSettings();
        AppendLog("Acesso técnico bloqueado.");
        return new { unlocked = false, technicianMode = false };
    }

    private object SetTechnicianMode(JsonElement p)
    {
        bool enabled = GetBool(p, "enabled");
        if (enabled && !_adminUnlocked)
            throw new InvalidOperationException("Introduza a palavra-passe técnica para activar o Modo Técnico.");

        _settings.TechnicianMode = enabled;
        SaveSettings();
        AppendLog($"Modo alterado para {(_settings.TechnicianMode ? "Técnico" : "Operador")}.");
        return new { technicianMode = _settings.TechnicianMode };
    }

    private async Task<object> DeleteProfileAsync(string profileId)
    {
        if (!_adminUnlocked)
            throw new InvalidOperationException("Acesso técnico necessário para eliminar máquinas.");

        var target = _profiles.FirstOrDefault(x => string.Equals(x.Id, profileId, StringComparison.OrdinalIgnoreCase));
        if (target == null)
            throw new InvalidOperationException("Máquina não encontrada.");

        if (target.IsCatalogPreset)
            throw new InvalidOperationException("Não é possível eliminar modelos standard do catálogo TPS.");

        _profiles.Remove(target);
        _settings.CustomMachinePresets.RemoveAll(c => string.Equals(c.Id, target.Id, StringComparison.OrdinalIgnoreCase));
        _settings.ProductionApprovedProfiles.RemoveAll(id => string.Equals(id, target.Id, StringComparison.OrdinalIgnoreCase));
        _settings.CommissioningByProfile.Remove(target.Id);
        _settings.OriginOverridesByProfile.Remove(target.Id);
        _settings.CutterOverridesByProfile.Remove(target.Id);
        _settings.ToolColorsByProfile.Remove(target.Id);
        _settings.VacuumGridOverridesByProfile.Remove(target.Id);
        _settings.ProfileNamesById.Remove(target.Id);
        _settings.CalibratedProfiles.RemoveAll(id => string.Equals(id, target.Id, StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrWhiteSpace(target.SourceFolderPath))
        {
            string normSource = Path.GetFullPath(target.SourceFolderPath.Trim()).TrimEnd('\\', '/');
            _settings.ImportedTpsFolders.RemoveAll(f =>
                string.Equals(f.Trim().TrimEnd('\\', '/'), normSource, StringComparison.OrdinalIgnoreCase));

            if (target.IsAutoDetected && !_settings.HiddenAutoDetectedFolders.Any(h =>
                    string.Equals(h.Trim().TrimEnd('\\', '/'), normSource, StringComparison.OrdinalIgnoreCase)))
            {
                _settings.HiddenAutoDetectedFolders.Add(normSource);
            }

            string managedRoot = _settingsStore.GetManagedLibraryRoot();
            bool stillReferenced = _profiles.Any(p =>
                !string.IsNullOrWhiteSpace(p.SourceFolderPath) &&
                string.Equals(Path.GetFullPath(p.SourceFolderPath.Trim()).TrimEnd('\\', '/'), normSource, StringComparison.OrdinalIgnoreCase));
            if (!stillReferenced && IsInsideDirectory(normSource, managedRoot) && Directory.Exists(normSource))
            {
                try { Directory.Delete(normSource, recursive: true); } catch { }
            }
        }

        if (string.Equals(_activeProfile.Id, target.Id, StringComparison.OrdinalIgnoreCase))
        {
            var next = _profiles.FirstOrDefault();
            if (next != null)
            {
                await SelectProfileAsync(next.Id);
            }
            else
            {
                _activeProfile = CreateStandbyPlaceholderProfile();
                _settings.ActiveProfileId = null;
                SaveSettings();
                await _controller.ConnectAsync(_activeProfile);
            }
        }
        else
        {
            SaveSettings();
        }

        AppendLog($"Máquina eliminada: {target.Name}.");
        return new
        {
            profiles = _profiles.Select(MapProfileDto).ToList(),
            activeProfile = _profiles.Count > 0 ? MapProfileDto(_activeProfile) : (object?)null,
            productionReady = _profiles.Count > 0 && IsProfileProductionReady(_activeProfile.Id),
            document = _document,
            plan = _plan,
            state = _controller.GetState()
        };
    }

    private async Task<object> ClearAllProfilesAsync()
    {
        if (!_adminUnlocked)
            throw new InvalidOperationException("Acesso técnico necessário para limpar a biblioteca.");

        string managedRoot = _settingsStore.GetManagedLibraryRoot();
        foreach (var prof in _profiles)
        {
            if (prof.IsAutoDetected && !string.IsNullOrWhiteSpace(prof.SourceFolderPath))
            {
                string norm = Path.GetFullPath(prof.SourceFolderPath.Trim()).TrimEnd('\\', '/');
                if (!_settings.HiddenAutoDetectedFolders.Any(h =>
                        string.Equals(h.Trim().TrimEnd('\\', '/'), norm, StringComparison.OrdinalIgnoreCase)))
                {
                    _settings.HiddenAutoDetectedFolders.Add(norm);
                }
            }

            if (!string.IsNullOrWhiteSpace(prof.SourceFolderPath))
            {
                string normSource = Path.GetFullPath(prof.SourceFolderPath.Trim()).TrimEnd('\\', '/');
                if (IsInsideDirectory(normSource, managedRoot) && Directory.Exists(normSource))
                {
                    try { Directory.Delete(normSource, recursive: true); } catch { }
                }
            }
        }

        _profiles.Clear();
        _settings.ImportedTpsFolders.Clear();
        _settings.CustomMachinePresets.Clear();
        _settings.ProfileNamesById.Clear();
        _settings.ProductionApprovedProfiles.Clear();
        _settings.CalibratedProfiles.Clear();
        _settings.CommissioningByProfile.Clear();
        _settings.OriginOverridesByProfile.Clear();
        _settings.CutterOverridesByProfile.Clear();
        _settings.ToolColorsByProfile.Clear();
        _settings.VacuumGridOverridesByProfile.Clear();
        _settings.SystemOverridesByProfile.Clear();
        _settings.ActiveProfileId = null;

        _activeProfile = CreateStandbyPlaceholderProfile();
        SaveSettings();
        await _controller.ConnectAsync(_activeProfile);
        _plan = ToolpathPlanner.Generate(_document, _activeProfile, false);
        AppendLog("Biblioteca de máquinas limpa: todos os equipamentos foram removidos.");

        return new
        {
            profiles = Array.Empty<object>(),
            activeProfile = (object?)null,
            productionReady = false,
            document = _document,
            plan = _plan,
            state = _controller.GetState()
        };
    }

    private async Task<object> LoadDemoProfileAsync(JsonElement p)
    {
        if (!_adminUnlocked && _profiles.Count > 0)
            throw new InvalidOperationException("Acesso técnico necessário para adicionar máquinas de demonstração.");

        string rawFamily = GetStr(p, "familyCode");
        string family = rawFamily.ToUpperInvariant() switch
        {
            "S2" => "S2",
            "CZ" => "CZ",
            _ => "X9"
        };
        (double w, double h) = family switch
        {
            "S2" => (900.0, 620.0),
            "CZ" => (2500.0, 1300.0),
            _ => (2500.0, 1600.0)
        };

        string? samplesRoot = LocateSamplesRoot(AppContext.BaseDirectory);
        string? paramLibRoot = LocateParameterLibraryRoot(AppContext.BaseDirectory);
        var profile = TpsMachineCatalog.CreateCustomSizeProfile(
            family,
            w,
            h,
            $"Demo TPS {family} (Simulação)",
            samplesRoot,
            paramLibRoot);
        profile.Id = $"demo-{family.ToLowerInvariant()}";
        profile.IsCatalogPreset = false;

        EnsureCuttersAndOverrides(profile);
        int idx = _profiles.FindIndex(x => string.Equals(x.Id, profile.Id, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0) _profiles[idx] = profile;
        else _profiles.Add(profile);

        _settings.CustomMachinePresets.RemoveAll(c => string.Equals(c.Id, profile.Id, StringComparison.OrdinalIgnoreCase));
        _settings.CustomMachinePresets.Add(new CustomMachinePresetRecord
        {
            Id = profile.Id,
            Name = profile.Name,
            FamilyCode = family,
            TableWidthMm = w,
            TableHeightMm = h,
            OriginPosition = profile.OriginPosition
        });

        // Pre-pass onboarding in Simulation mode so Demo mode enters the studio immediately
        // without altering real GTS ProductionApprovedProfiles safety locks.
        var rec = GetOrCreateCommissioningRecord(profile.Id);
        CommissioningService.CompleteRemainingForSimulation(rec);

        await SelectProfileAsync(profile.Id);
        AppendLog($"Modo Demonstração carregado: {profile.Name}.");
        return new
        {
            profiles = _profiles.Select(MapProfileDto).ToList(),
            activeProfile = MapProfileDto(_activeProfile),
            productionReady = IsProfileProductionReady(_activeProfile.Id),
            commissioning = BuildCommissioningSnapshot(),
            document = _document,
            plan = _plan,
            state = _controller.GetState()
        };
    }

    private object SetProductionReady(JsonElement p)
    {
        bool ready = GetBool(p, "ready");
        if (ready)
        {
            if (!_settings.ProductionApprovedProfiles.Any(id => string.Equals(id, _activeProfile.Id, StringComparison.OrdinalIgnoreCase)))
                _settings.ProductionApprovedProfiles.Add(_activeProfile.Id);
        }
        else
        {
            _settings.ProductionApprovedProfiles.RemoveAll(id => string.Equals(id, _activeProfile.Id, StringComparison.OrdinalIgnoreCase));
        }

        _hardwareSafety = new HardwareSafetyOptions
        {
            MonitorOnly = !ready,
            SpeedLimitPercent = _hardwareSafety.SpeedLimitPercent,
            EStopActiveLow = _hardwareSafety.EStopActiveLow,
            CollisionActiveLow = _hardwareSafety.CollisionActiveLow,
            OutputsActiveLow = _hardwareSafety.OutputsActiveLow,
            RequireHomingBeforeCut = ready
        }.Normalize();
        ApplySafetyOptionsToActiveController();
        SaveSettings();
        AppendLog($"Perfil '{_activeProfile.Name}' marcado como {(ready ? "Pronto para Produção" : "Em Validação (Só Leitura)")}.");
        return new
        {
            productionReady = IsProfileProductionReady(_activeProfile.Id),
            state = _controller.GetState()
        };
    }

    private object SetProfileOrigin(JsonElement p)
    {
        if (!_adminUnlocked)
            throw new InvalidOperationException("Acesso técnico (S3M) necessário para alterar o ponto zero da máquina.");

        bool useFactory = GetBool(p, "useFactory");
        if (useFactory)
        {
            if (!string.IsNullOrWhiteSpace(_activeProfile.SourceFolderPath) &&
                File.Exists(Path.Combine(_activeProfile.SourceFolderPath, "EightAxis.ini")))
            {
                try
                {
                    var reloaded = TpsParametersParser.LoadFromDirectory(_activeProfile.SourceFolderPath);
                    _activeProfile.FactoryOriginPosition = TpsMachineCatalog.NormalizeOriginPosition(
                        reloaded.FactoryOriginPosition, _activeProfile.FactoryOriginPosition);
                }
                catch
                {
                    // Keep existing FactoryOriginPosition if folder is temporarily unavailable
                }
            }

            _settings.OriginOverridesByProfile.Remove(_activeProfile.Id);
            _activeProfile.OriginPosition = TpsMachineCatalog.NormalizeOriginPosition(
                _activeProfile.FactoryOriginPosition, _activeProfile.OriginPosition);
            _activeProfile.OriginIsManualOverride = false;

            var customRec = _settings.CustomMachinePresets.FirstOrDefault(c =>
                string.Equals(c.Id, _activeProfile.Id, StringComparison.OrdinalIgnoreCase));
            if (customRec != null)
                customRec.OriginPosition = null;

            SaveSettings();
            AppendLog($"Ponto zero de '{_activeProfile.Name}' reposto para o padrão de fábrica ({_activeProfile.OriginPosition}).");
        }
        else
        {
            string factory = TpsMachineCatalog.NormalizeOriginPosition(_activeProfile.FactoryOriginPosition, _activeProfile.OriginPosition);
            string rawOrigin = GetStr(p, "originPosition");
            string normalized = TpsMachineCatalog.NormalizeOriginPosition(rawOrigin, factory);
            bool isManual = !string.Equals(normalized, factory, StringComparison.OrdinalIgnoreCase);

            _activeProfile.OriginPosition = normalized;
            _activeProfile.OriginIsManualOverride = isManual;

            if (isManual)
                _settings.OriginOverridesByProfile[_activeProfile.Id] = normalized;
            else
                _settings.OriginOverridesByProfile.Remove(_activeProfile.Id);

            var customRec = _settings.CustomMachinePresets.FirstOrDefault(c =>
                string.Equals(c.Id, _activeProfile.Id, StringComparison.OrdinalIgnoreCase));
            if (customRec != null)
                customRec.OriginPosition = isManual ? normalized : null;

            SaveSettings();
            AppendLog($"Ponto zero de '{_activeProfile.Name}' alterado para {normalized}.");
        }

        return new
        {
            profiles = _profiles.Select(MapProfileDto).ToList(),
            activeProfile = MapProfileDto(_activeProfile)
        };
    }

    private object SetProfileVacuumZones(JsonElement p)
    {
        if (!_adminUnlocked)
            throw new InvalidOperationException("Acesso técnico (S3M) necessário para alterar as zonas de vácuo da máquina.");

        (int autoCols, int autoRows) = TpsMachineCatalog.ComputeDefaultVacuumGrid(_activeProfile.TableWidthMm, _activeProfile.TableHeightMm);
        if (!string.IsNullOrWhiteSpace(_activeProfile.SourceFolderPath) &&
            File.Exists(Path.Combine(_activeProfile.SourceFolderPath, "EightAxis.ini")))
        {
            try
            {
                var reloaded = TpsParametersParser.LoadFromDirectory(_activeProfile.SourceFolderPath);
                (autoCols, autoRows) = TpsMachineCatalog.NormalizeVacuumGrid(reloaded.VacuumZonesX, reloaded.VacuumZonesY);
            }
            catch
            {
                // Keep computed size-based grid if folder is temporarily unavailable
            }
        }

        bool useAuto = GetBool(p, "useAuto");
        if (useAuto)
        {
            _settings.VacuumGridOverridesByProfile.Remove(_activeProfile.Id);
            _activeProfile.VacuumZonesX = autoCols;
            _activeProfile.VacuumZonesY = autoRows;
            _activeProfile.VacuumZonesIsManualOverride = false;
            AppendLog($"Zonas de vácuo de '{_activeProfile.Name}' repostas para automático ({autoCols}×{autoRows} = {autoCols * autoRows} zonas).");
        }
        else
        {
            int rawCols = GetInt(p, "cols", _activeProfile.VacuumZonesX);
            int rawRows = GetInt(p, "rows", _activeProfile.VacuumZonesY);
            (int cols, int rows) = TpsMachineCatalog.NormalizeVacuumGrid(rawCols, rawRows);
            bool isManual = cols != autoCols || rows != autoRows;

            _activeProfile.VacuumZonesX = cols;
            _activeProfile.VacuumZonesY = rows;
            _activeProfile.VacuumZonesIsManualOverride = isManual;

            if (isManual)
            {
                _settings.VacuumGridOverridesByProfile[_activeProfile.Id] = new VacuumGridOverrideRecord
                {
                    Cols = cols,
                    Rows = rows
                };
            }
            else
            {
                _settings.VacuumGridOverridesByProfile.Remove(_activeProfile.Id);
            }

            AppendLog($"Zonas de vácuo de '{_activeProfile.Name}' alteradas para {cols}×{rows} ({cols * rows} zonas).");
        }

        _controller.SetVacuumZoneCount(_activeProfile.VacuumZonesX * _activeProfile.VacuumZonesY);
        SaveSettings();

        return new
        {
            profiles = _profiles.Select(MapProfileDto).ToList(),
            activeProfile = MapProfileDto(_activeProfile),
            state = _controller.GetState()
        };
    }

    private async Task<object> SelectProfileAsync(string profileId)
    {
        var found = _profiles.FirstOrDefault(x => string.Equals(x.Id, profileId, StringComparison.OrdinalIgnoreCase)) ?? _activeProfile;
        _activeProfile = found;
        _settings.ActiveProfileId = _activeProfile.Id;

        bool ready = IsProfileProductionReady(_activeProfile.Id);
        _hardwareSafety = new HardwareSafetyOptions
        {
            MonitorOnly = !ready,
            SpeedLimitPercent = _hardwareSafety.SpeedLimitPercent,
            EStopActiveLow = _hardwareSafety.EStopActiveLow,
            CollisionActiveLow = _hardwareSafety.CollisionActiveLow,
            OutputsActiveLow = _hardwareSafety.OutputsActiveLow,
            RequireHomingBeforeCut = ready
        }.Normalize();
        ApplySafetyOptionsToActiveController();

        SaveSettings();
        await _controller.ConnectAsync(_activeProfile);
        _camera.UpdateParameters(_settings.Camera ?? BuildCameraParamsFromProfile(_activeProfile));
        TpsToolCatalog.SyncDocumentLayersWithProfile(_document, _activeProfile);
        TpsToolCatalog.SyncDocumentLayersWithProfile(_originalDocument, _activeProfile);
        _jobOptions.ApplyHeightMap = _activeProfile.Features.HasHeightMapSensor &&
            ((_activeProfile.HeightMap?.Enabled ?? false) || (_activeProfile.LocalHeightMap?.Enabled ?? false));
        _plan = ToolpathPlanner.Generate(_document, _activeProfile, _jobOptions.ApplyHeightMap);
        AppendLog($"Perfil alterado para '{_activeProfile.Name}'.");
        return new
        {
            activeProfile = MapProfileDto(_activeProfile),
            productionReady = ready,
            document = _document,
            plan = _plan,
            jobOptions = _jobOptions,
            state = _controller.GetState()
        };
    }

    private async Task<object> ConfigureCustomProfileAsync(JsonElement p)
    {
        string familyCode = GetStr(p, "familyCode");
        if (string.IsNullOrWhiteSpace(familyCode))
            familyCode = string.IsNullOrWhiteSpace(_activeProfile.ModelFamily)
                ? TpsMachineCatalog.InferFamily(_activeProfile.ModelType)
                : _activeProfile.ModelFamily;

        double widthMm = GetDouble(p, "widthMm", _activeProfile.TableWidthMm);
        double heightMm = GetDouble(p, "heightMm", _activeProfile.TableHeightMm);
        string customName = GetStr(p, "name");
        string rawOrigin = GetStr(p, "originPosition");

        string? samplesRoot = LocateSamplesRoot(AppContext.BaseDirectory);
        string? paramLibRoot = LocateParameterLibraryRoot(AppContext.BaseDirectory);
        var profile = TpsMachineCatalog.CreateCustomSizeProfile(
            familyCode,
            widthMm,
            heightMm,
            string.IsNullOrWhiteSpace(customName) ? null : customName,
            samplesRoot,
            paramLibRoot);

        if (!string.IsNullOrWhiteSpace(rawOrigin))
        {
            profile.OriginPosition = TpsMachineCatalog.NormalizeOriginPosition(rawOrigin, profile.OriginPosition);
            _settings.OriginOverridesByProfile[profile.Id] = profile.OriginPosition;
        }

        int existingIdx = _profiles.FindIndex(x => string.Equals(x.Id, profile.Id, StringComparison.OrdinalIgnoreCase));
        EnsureCuttersAndOverrides(profile);
        if (existingIdx >= 0)
            _profiles[existingIdx] = profile;
        else
            _profiles.Add(profile);

        _settings.CustomMachinePresets.RemoveAll(c => string.Equals(c.Id, profile.Id, StringComparison.OrdinalIgnoreCase));
        _settings.CustomMachinePresets.Add(new CustomMachinePresetRecord
        {
            Id = profile.Id,
            Name = profile.Name,
            FamilyCode = profile.ModelFamily,
            TableWidthMm = profile.TableWidthMm,
            TableHeightMm = profile.TableHeightMm,
            OriginPosition = profile.OriginPosition
        });

        await SelectProfileAsync(profile.Id);
        return new
        {
            profiles = _profiles.Select(MapProfileDto).ToList(),
            activeProfile = MapProfileDto(_activeProfile),
            productionReady = IsProfileProductionReady(_activeProfile.Id),
            document = _document,
            plan = _plan,
            state = _controller.GetState()
        };
    }

    private ProfileCommissioningRecord GetOrCreateCommissioningRecord(string profileId)
    {
        if (!_settings.CommissioningByProfile.TryGetValue(profileId, out var rec))
        {
            rec = new ProfileCommissioningRecord { ProfileId = profileId };
            _settings.CommissioningByProfile[profileId] = rec;
        }
        return rec;
    }

    private CommissioningSnapshot BuildCommissioningSnapshot()
    {
        string? gtsPath = FindGtsDllForCurrentProfile();
        string? mvPath = FindMvCameraDllForCurrentProfile();
        string? mv32Path = mvPath == null
            ? HikvisionNativeBridge.Find32BitMvCameraDllPath(_activeProfile.SourceFolderPath, GetNativeDllSearchFolders())
            : null;
        _settings.CommissioningByProfile.TryGetValue(_activeProfile.Id, out var saved);
        return CommissioningService.Evaluate(
            _activeProfile,
            _controller.GetState(),
            gtsPath != null,
            gtsPath,
            mvPath != null,
            mvPath,
            _lastAlignment,
            saved,
            mv32Path);
    }

    private CommissioningSnapshot UpdateCommissioningStep(JsonElement p)
    {
        string stepId = GetStr(p, "stepId");
        string statusStr = GetStr(p, "status");
        string note = GetStr(p, "note");
        if (!Enum.TryParse<CommissioningStepStatus>(statusStr, ignoreCase: true, out var status))
            status = CommissioningStepStatus.Pending;

        var rec = GetOrCreateCommissioningRecord(_activeProfile.Id);
        CommissioningService.SetStepStatus(rec, stepId, status, note);
        SaveSettings();
        AppendLog($"Validação [{_activeProfile.Id}] passo '{stepId}' -> {status}.");
        return BuildCommissioningSnapshot();
    }

    private async Task<object> RunCommissioningStepAsync(JsonElement p)
    {
        string stepId = GetStr(p, "stepId");
        bool allowWithoutCamera = !(p.ValueKind == JsonValueKind.Object &&
                                    p.TryGetProperty("allowWithoutCamera", out var awc) &&
                                    awc.ValueKind == JsonValueKind.False);
        bool bypassSimulation = p.ValueKind == JsonValueKind.Object &&
                                p.TryGetProperty("bypassSimulation", out var bsim) &&
                                bsim.GetBoolean();
        var rec = GetOrCreateCommissioningRecord(_activeProfile.Id);

        if (bypassSimulation)
        {
            if (_controller.Mode != ControllerMode.Simulation)
                throw new InvalidOperationException("Só é possível ultrapassar passos automaticamente em Modo Simulação.");

            string simNote = "[Simulação] Ultrapassado em modo simulação (sem placa/DLL física).";
            CommissioningService.SetStepStatus(rec, stepId, CommissioningStepStatus.Passed, simNote);
            SaveSettings();
            AppendLog($"Assistente Passo ({stepId}) ultrapassado em Modo Simulação.");
            return new
            {
                stepId,
                passed = true,
                status = CommissioningStepStatus.Passed,
                message = "Passo ultrapassado em Modo Simulação e bloqueado.",
                checks = new List<string>
                {
                    "Modo Simulação activo",
                    simNote
                },
                snapshot = BuildCommissioningSnapshot(),
                state = _controller.GetState()
            };
        }

        if (string.Equals(stepId, "env_dlls", StringComparison.OrdinalIgnoreCase))
        {
            string? gtsPath = FindGtsDllForCurrentProfile();
            string? mvPath = FindMvCameraDllForCurrentProfile();
            string? mv32Path = mvPath == null
                ? HikvisionNativeBridge.Find32BitMvCameraDllPath(_activeProfile.SourceFolderPath, GetNativeDllSearchFolders())
                : null;
            bool gtsOk = gtsPath != null;
            bool mvOk = mvPath != null;

            var outcome = CommissioningService.EvaluateStep1Dlls(
                Environment.Is64BitProcess,
                gtsOk,
                gtsPath,
                mvOk,
                mvPath,
                allowWithoutCamera,
                mv32Path);

            CommissioningService.SetStepStatus(rec, "env_dlls", outcome.Status, outcome.OperatorNote);
            SaveSettings();
            AppendLog($"Assistente Passo 1 (env_dlls) -> {outcome.Status}: {outcome.Message}");

            return new
            {
                stepId = "env_dlls",
                passed = outcome.Passed,
                status = outcome.Status,
                message = outcome.Message,
                checks = outcome.Checks,
                snapshot = BuildCommissioningSnapshot(),
                state = _controller.GetState(),
                gtsAvailable = gtsOk,
                mvAvailable = mvOk
            };
        }

        if (string.Equals(stepId, "gts_readonly", StringComparison.OrdinalIgnoreCase))
        {
            _hardwareSafety = new HardwareSafetyOptions
            {
                MonitorOnly = true,
                SpeedLimitPercent = Math.Min(_hardwareSafety.SpeedLimitPercent, 10),
                EStopActiveLow = _hardwareSafety.EStopActiveLow,
                CollisionActiveLow = _hardwareSafety.CollisionActiveLow,
                OutputsActiveLow = _hardwareSafety.OutputsActiveLow,
                CardNumber = _hardwareSafety.CardNumber
            }.Normalize();
            ApplySafetyOptionsToActiveController();

            bool connectOk = false;
            string? connectErr = null;
            try
            {
                await SwitchControllerModeAsync("GtsHardware");
                _controller.SetServoEnabled(false);
                connectOk = _controller.Mode == ControllerMode.GtsHardware;
            }
            catch (Exception ex)
            {
                connectOk = false;
                connectErr = ex.Message;
            }

            var st = _controller.GetState();
            var outcome = CommissioningService.EvaluateStep2GtsReadOnly(st, connectOk, connectErr);
            CommissioningService.SetStepStatus(rec, "gts_readonly", outcome.Status, outcome.OperatorNote);
            SaveSettings();
            AppendLog($"Assistente Passo 2 (gts_readonly) -> {outcome.Status}: {outcome.Message}");

            return new
            {
                stepId = "gts_readonly",
                passed = outcome.Passed,
                status = outcome.Status,
                message = outcome.Message,
                checks = outcome.Checks,
                snapshot = BuildCommissioningSnapshot(),
                state = st
            };
        }

        if (string.Equals(stepId, "io_outputs", StringComparison.OrdinalIgnoreCase))
        {
            _hardwareSafety = new HardwareSafetyOptions
            {
                MonitorOnly = false,
                SpeedLimitPercent = Math.Min(_hardwareSafety.SpeedLimitPercent, 10),
                EStopActiveLow = _hardwareSafety.EStopActiveLow,
                CollisionActiveLow = _hardwareSafety.CollisionActiveLow,
                OutputsActiveLow = _hardwareSafety.OutputsActiveLow,
                RequireHomingBeforeCut = _hardwareSafety.RequireHomingBeforeCut,
                CardNumber = _hardwareSafety.CardNumber
            }.Normalize();
            ApplySafetyOptionsToActiveController();
            _controller.SetServoEnabled(false);
            var st = _controller.GetState();
            AppendLog("Assistente Passo 4: saídas I/O desbloqueadas com servos DESLIGADOS.");

            return new
            {
                stepId = "io_outputs",
                passed = false,
                status = CommissioningStepStatus.Pending,
                message = "Saídas I/O desbloqueadas (Servos continuam DESLIGADOS). Testa agora o Vácuo Principal e as zonas Z1..Zn.",
                checks = new List<string>
                {
                    st.MonitorOnly ? "Aviso: Só Leitura ainda activo." : "Modo Só Leitura desactivado.",
                    !st.ServoEnabled ? "Servos mantidos DESLIGADOS (seguro)." : "Aviso: servos activos.",
                    $"Polaridade saídas Active-Low: {(st.OutputsActiveLow ? "SIM" : "NÃO")}"
                },
                snapshot = BuildCommissioningSnapshot(),
                state = st
            };
        }

        if (string.Equals(stepId, "servos_jog_10", StringComparison.OrdinalIgnoreCase))
        {
            _hardwareSafety = new HardwareSafetyOptions
            {
                MonitorOnly = false,
                SpeedLimitPercent = 10,
                EStopActiveLow = _hardwareSafety.EStopActiveLow,
                CollisionActiveLow = _hardwareSafety.CollisionActiveLow,
                OutputsActiveLow = _hardwareSafety.OutputsActiveLow,
                CardNumber = _hardwareSafety.CardNumber
            }.Normalize();
            ApplySafetyOptionsToActiveController();
            bool servoOk = _controller.SetServoEnabled(true);
            var st = _controller.GetState();
            var checks = new List<string>
            {
                st.MonitorOnly ? "Aviso: Só Leitura ainda activo." : "Só Leitura desactivado.",
                $"Limite de velocidade definido para {st.SpeedLimitPercent}%.",
                servoOk || st.ServoEnabled ? "Servos energizados — pronto para testar jog curto." : "Falha ao activar servos."
            };
            AppendLog("Assistente Passo 5: modo seguro 10% + servos activado.");

            return new
            {
                stepId = "servos_jog_10",
                passed = false,
                status = CommissioningStepStatus.Pending,
                message = "Servos activos a 10%. Executa deslocamentos curtos em X, Y e Z e confirma o sentido.",
                checks,
                snapshot = BuildCommissioningSnapshot(),
                state = st
            };
        }

        if (string.Equals(stepId, "dry_run_air", StringComparison.OrdinalIgnoreCase))
        {
            var curSt = _controller.GetState();
            if (curSt.Io.EStopActive || curSt.Io.CollisionTriggered || curSt.RunState == MachineRunState.Alarm)
            {
                string errMsg = $"Não é possível iniciar Corte no Ar: {curSt.StatusMessage}";
                return new
                {
                    stepId = "dry_run_air",
                    passed = false,
                    status = CommissioningStepStatus.Failed,
                    message = errMsg,
                    checks = new List<string>
                    {
                        $"Estado actual: {curSt.RunState}",
                        "Limpa o alarme ou solta o E-Stop/Anticolisão antes de tentar novamente."
                    },
                    snapshot = BuildCommissioningSnapshot(),
                    state = curSt,
                    jobOptions = _jobOptions
                };
            }

            if (curSt.MonitorOnly || !curSt.ServoEnabled)
            {
                const string errMsg = "Não é possível iniciar Corte no Ar: activa primeiro os servos a 10% (clica em '1. Activar Servos (10%)').";
                return new
                {
                    stepId = "dry_run_air",
                    passed = false,
                    status = CommissioningStepStatus.Failed,
                    message = errMsg,
                    checks = new List<string>
                    {
                        curSt.MonitorOnly ? "Só Leitura activo (bloqueia movimento)" : "Só Leitura desactivado",
                        curSt.ServoEnabled ? "Servos ligados" : "Servos desligados"
                    },
                    snapshot = BuildCommissioningSnapshot(),
                    state = curSt,
                    jobOptions = _jobOptions
                };
            }

            var dryOpts = new JobExecutionOptions
            {
                DryRun = true,
                ApplyHeightMap = _jobOptions.ApplyHeightMap,
                RepeatCount = 1,
                ConveyorAdvanceMm = 0
            }.Normalize();
            _jobOptions = dryOpts;

            VectorDocument docForTest = _document;
            bool usingTempTestSquare = false;
            if (_document.Layers.Count == 0 || ToolpathPlanner.Generate(_document, _activeProfile, dryOpts.ApplyHeightMap).SegmentCount == 0)
            {
                usingTempTestSquare = true;
                double w = Math.Max(20.0, Math.Min(100.0, _activeProfile.TableWidthMm * 0.4));
                double h = Math.Max(20.0, Math.Min(100.0, _activeProfile.TableHeightMm * 0.4));
                double ox = Math.Min(Math.Max(20.0, _activeProfile.TableWidthMm * 0.1), Math.Max(0.0, _activeProfile.TableWidthMm - w));
                double oy = Math.Min(Math.Max(20.0, _activeProfile.TableHeightMm * 0.1), Math.Max(0.0, _activeProfile.TableHeightMm - h));
                docForTest = new VectorDocument
                {
                    FileName = "Teste_CorteNoAr.tmp",
                    Format = "TMP",
                    Layers = new List<VectorLayer>
                    {
                        new()
                        {
                            Name = "Teste Corte no Ar",
                            ColorHex = "#38bdf8",
                            Operation = CutOperationType.OscillatingKnife,
                            HeadIndex = 0,
                            SpeedMmPerSec = 30.0,
                            DepthMm = 1.0,
                            SafetyHeightMm = 10.0,
                            Visible = true,
                            Paths = new List<VectorPath>
                            {
                                new()
                                {
                                    IsClosed = true,
                                    Points = new List<Point2D>
                                    {
                                        new(ox, oy),
                                        new(ox + w, oy),
                                        new(ox + w, oy + h),
                                        new(ox, oy + h),
                                        new(ox, oy)
                                    }
                                }
                            }
                        }
                    }
                };
            }

            var testPlan = ToolpathPlanner.Generate(docForTest, _activeProfile, dryOpts.ApplyHeightMap);
            if (!usingTempTestSquare)
                _plan = testPlan;

            _ = Task.Run(() => _controller.ExecutePlanAsync(testPlan, dryOpts, CancellationToken.None));
            AppendLog("Assistente Passo 7: teste em Corte no Ar (+10 mm) iniciado.");

            return new
            {
                stepId = "dry_run_air",
                passed = false,
                status = CommissioningStepStatus.Pending,
                message = usingTempTestSquare
                    ? "Corte no Ar iniciado com quadrado de teste (100×100 mm, +10 mm). Observa o percurso e valida no fim."
                    : "Corte no Ar iniciado (+10 mm acima do material). Observa o percurso e valida no fim.",
                checks = new List<string>
                {
                    "Dry-Run (+10 mm) activo",
                    "Fresa desligada",
                    $"Segmentos planeados: {testPlan.SegmentCount}"
                },
                snapshot = BuildCommissioningSnapshot(),
                state = _controller.GetState(),
                jobOptions = _jobOptions
            };
        }

        if (string.Equals(stepId, "ccd_alignment", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                if (!_camera.IsHardware)
                    await SwitchCameraModeAsync(hardware: true);

                bool usingTempMarksDoc = _originalDocument.RegistrationMarks.Count < 2;
                VectorDocument docForCcd = _originalDocument;
                if (usingTempMarksDoc)
                {
                    double w = Math.Max(40.0, Math.Min(200.0, _activeProfile.TableWidthMm * 0.5));
                    double h = Math.Max(40.0, Math.Min(200.0, _activeProfile.TableHeightMm * 0.5));
                    double ox = Math.Min(Math.Max(20.0, _activeProfile.TableWidthMm * 0.1), Math.Max(0.0, _activeProfile.TableWidthMm - w));
                    double oy = Math.Min(Math.Max(20.0, _activeProfile.TableHeightMm * 0.1), Math.Max(0.0, _activeProfile.TableHeightMm - h));
                    docForCcd = new VectorDocument
                    {
                        FileName = "Teste_CCD.tmp",
                        Format = "TMP",
                        Layers = new List<VectorLayer>
                        {
                            new()
                            {
                                Name = "Teste CCD",
                                Paths = new List<VectorPath>
                                {
                                    new()
                                    {
                                        IsClosed = true,
                                        Points = new List<Point2D>
                                        {
                                            new(ox, oy),
                                            new(ox + w, oy),
                                            new(ox + w, oy + h),
                                            new(ox, oy + h),
                                            new(ox, oy)
                                        }
                                    }
                                }
                            }
                        }
                    };
                    RegistrationScanCoordinator.EnsureFourCornerMarks(docForCcd);
                }

                var (res, aligned) = await RegistrationScanCoordinator.ScanAndAlignAsync(
                    docForCcd,
                    _activeProfile,
                    _controller,
                    _camera,
                    CancellationToken.None);

                _lastAlignment = res;
                if (!usingTempMarksDoc && aligned != null)
                {
                    _document = aligned;
                    _plan = ToolpathPlanner.Generate(_document, _activeProfile, _jobOptions.ApplyHeightMap);
                }

                bool ok = res.Success && res.MaxResidualMm <= 0.5;
                var status = ok ? CommissioningStepStatus.Passed : CommissioningStepStatus.Failed;
                string msg = ok
                    ? $"Alinhamento CCD validado ({res.MarksUsed} marcas · erro máx. {res.MaxResidualMm:0.000} mm)."
                    : $"Alinhamento CCD falhou: {res.Message}";
                CommissioningService.SetStepStatus(rec, "ccd_alignment", status, msg);
                SaveSettings();
                AppendLog($"Assistente Passo 8 (ccd_alignment) -> {status}: {msg}");

                return new
                {
                    stepId = "ccd_alignment",
                    passed = ok,
                    status,
                    message = msg,
                    checks = new List<string>
                    {
                        $"Câmara hardware: {(_camera.IsHardware ? "Ligada" : "Inactiva")}",
                        $"Marcas usadas: {res.MarksUsed}",
                        $"Erro residual máx.: {res.MaxResidualMm:0.000} mm (limite 0.500 mm)"
                    },
                    snapshot = BuildCommissioningSnapshot(),
                    state = _controller.GetState(),
                    alignment = res
                };
            }
            catch (Exception ex)
            {
                string errMsg = $"Falha ao testar câmara/alinhamento CCD: {ex.Message}";
                CommissioningService.SetStepStatus(rec, "ccd_alignment", CommissioningStepStatus.Failed, errMsg);
                SaveSettings();
                AppendLog($"Assistente Passo 8 (ccd_alignment) -> Failed: {ex.Message}");

                return new
                {
                    stepId = "ccd_alignment",
                    passed = false,
                    status = CommissioningStepStatus.Failed,
                    message = errMsg,
                    checks = new List<string> { ex.Message },
                    snapshot = BuildCommissioningSnapshot(),
                    state = _controller.GetState(),
                    alignment = _lastAlignment
                };
            }
        }

        throw new InvalidOperationException($"Passo desconhecido ou manual: {stepId}");
    }

    private Task<object?> PickMvCameraDllOnUiAsync()
    {
        var tcs = new TaskCompletionSource<object?>();
        _ownerForm.BeginInvoke(() =>
        {
            try
            {
                using var dlg = new OpenFileDialog
                {
                    Title = "Seleccionar MvCameraControl.dll (64-bit / Win64_x64)",
                    Filter = "Hikvision MVS (MvCameraControl.dll)|MvCameraControl.dll|Bibliotecas DLL (*.dll)|*.dll",
                    FileName = HikvisionNativeBridge.DllName,
                    CheckFileExists = true
                };

                if (dlg.ShowDialog(_ownerForm) != DialogResult.OK || string.IsNullOrWhiteSpace(dlg.FileName))
                {
                    tcs.SetResult(new
                    {
                        cancelled = true,
                        mvAvailable = FindMvCameraDllForCurrentProfile() != null,
                        path = (string?)null,
                        message = "Selecção cancelada.",
                        snapshot = BuildCommissioningSnapshot()
                    });
                    return;
                }

                string selected = Path.GetFullPath(dlg.FileName);
                if (HikvisionNativeBridge.IsExplicitly32BitPe(selected))
                {
                    tcs.SetResult(new
                    {
                        cancelled = false,
                        mvAvailable = FindMvCameraDllForCurrentProfile() != null,
                        path = selected,
                        error = "O ficheiro seleccionado é 32-bit (x86). Selecciona a versão 64-bit (ex: Win64_x64\\MvCameraControl.dll).",
                        snapshot = BuildCommissioningSnapshot()
                    });
                    return;
                }

                _settings.CustomMvCameraDllPath = selected;
                string? dir = Path.GetDirectoryName(selected);
                if (!string.IsNullOrWhiteSpace(dir) &&
                    !_settings.NativeDllSearchFolders.Any(f => string.Equals(f.Trim().TrimEnd('\\', '/'), dir.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)))
                {
                    _settings.NativeDllSearchFolders.Add(dir);
                }
                SaveSettings();
                AppendLog($"Biblioteca Hikvision MvCameraControl.dll configurada: {selected}");

                string? resolved = FindMvCameraDllForCurrentProfile();
                tcs.SetResult(new
                {
                    cancelled = false,
                    mvAvailable = resolved != null,
                    path = resolved ?? selected,
                    message = $"MvCameraControl.dll x64 configurada com sucesso: {resolved ?? selected}",
                    snapshot = BuildCommissioningSnapshot()
                });
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });
        return tcs.Task;
    }

    private CommissioningSnapshot ResetCommissioning()
    {
        var rec = GetOrCreateCommissioningRecord(_activeProfile.Id);
        CommissioningService.ResetProfile(rec);
        SaveSettings();
        AppendLog($"Checklist de validação reposta para '{_activeProfile.Id}'.");
        return BuildCommissioningSnapshot();
    }

    private CommissioningSnapshot CompleteCommissioningForSimulation()
    {
        if (_controller.Mode != ControllerMode.Simulation)
            throw new InvalidOperationException("Só é possível ultrapassar passos automaticamente em Modo Simulação.");

        var rec = GetOrCreateCommissioningRecord(_activeProfile.Id);
        CommissioningService.CompleteRemainingForSimulation(rec);
        SaveSettings();
        AppendLog($"Passos restantes ultrapassados em Modo Simulação para '{_activeProfile.Name}' (Só Leitura mantido para GTS real).");
        return BuildCommissioningSnapshot();
    }

    private async Task<UpdateCheckResult> CheckForUpdateAsync(bool manual)
    {
        var result = await UpdateService.CheckForUpdateAsync(
            AppVersion,
            _settings.UpdateRepoOwner,
            _settings.UpdateRepoName,
            manual ? null : _settings.SkippedUpdateVersion);

        _lastUpdateCheck = result;
        if (result.UpdateAvailable)
            AppendLog($"Actualização disponível no GitHub: v{result.LatestVersion}.");
        return result;
    }

    private object SkipUpdateVersion(string version)
    {
        string norm = UpdateService.NormalizeVersion(version);
        _settings.SkippedUpdateVersion = string.IsNullOrWhiteSpace(norm) ? null : norm;
        SaveSettings();
        AppendLog($"Actualização v{norm} ignorada pelo utilizador.");
        return new { skipped = true, version = _settings.SkippedUpdateVersion };
    }

    private async Task<UpdateInstallResult> InstallUpdateAsync()
    {
        var runState = _controller.GetState().RunState;
        if (runState is MachineRunState.Running or MachineRunState.Homing or MachineRunState.Paused)
        {
            throw new InvalidOperationException("Não é possível actualizar enquanto a máquina está em movimento. Pare o trabalho primeiro.");
        }

        if (_lastUpdateCheck == null || !_lastUpdateCheck.UpdateAvailable || string.IsNullOrWhiteSpace(_lastUpdateCheck.DownloadUrl))
        {
            _lastUpdateCheck = await CheckForUpdateAsync(manual: true);
        }

        if (!_lastUpdateCheck.UpdateAvailable || string.IsNullOrWhiteSpace(_lastUpdateCheck.DownloadUrl))
        {
            throw new InvalidOperationException(_lastUpdateCheck.StatusMessage);
        }

        var progressReporter = new Progress<UpdateDownloadProgress>(prog =>
        {
            var payload = JsonSerializer.Serialize(new { eventName = "updateProgress", @event = "updateProgress", data = prog }, JsonOptions);
            _emitEventJson(payload);
        });

        string zipPath = await UpdateService.DownloadAndVerifyAsync(
            _lastUpdateCheck.DownloadUrl,
            _lastUpdateCheck.LatestVersion,
            progress: progressReporter);

        string scriptPath = UpdateService.GenerateApplyScript(
            zipPath,
            AppContext.BaseDirectory,
            Environment.ProcessId);

        var applyingPayload = JsonSerializer.Serialize(new
        {
            eventName = "updateProgress",
            @event = "updateProgress",
            data = new UpdateDownloadProgress
            {
                Stage = "applying",
                Percent = 100,
                Message = "A fechar para aplicar a actualização..."
            }
        }, JsonOptions);
        _emitEventJson(applyingPayload);

        AppendLog($"A aplicar actualização v{_lastUpdateCheck.LatestVersion} a partir de '{zipPath}'.");

        Process.Start(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true
        });

        _ = Task.Run(async () =>
        {
            await Task.Delay(350);
            if (!_ownerForm.IsDisposed)
                _ownerForm.BeginInvoke(() => Application.Exit());
        });

        return new UpdateInstallResult
        {
            Started = true,
            Message = "Actualização pronta — a reiniciar o BladeFlow CNC...",
            StagingZipPath = zipPath,
            UpdaterScriptPath = scriptPath
        };
    }

    private bool OpenUpdateReleasePage()
    {
        string url = !string.IsNullOrWhiteSpace(_lastUpdateCheck?.ReleaseUrl)
            ? _lastUpdateCheck!.ReleaseUrl
            : $"https://github.com/{_settings.UpdateRepoOwner}/{_settings.UpdateRepoName}/releases";

        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        return true;
    }

    private Task<object> ExportDiagnosticsOnUiAsync()
    {
        string? gtsPath = FindGtsDllForCurrentProfile();
        string? mvPath = FindMvCameraDllForCurrentProfile();
        _settings.CommissioningByProfile.TryGetValue(_activeProfile.Id, out var saved);

        var report = CommissioningService.BuildDiagnosticReport(
            AppVersion,
            _activeProfile,
            _controller.GetState(),
            _hardwareSafety,
            _spindleController.Config,
            gtsPath != null,
            gtsPath,
            mvPath != null,
            mvPath,
            _lastAlignment,
            saved,
            GetRecentLogsSnapshot());

        string markdown = CommissioningService.FormatDiagnosticMarkdown(report);
        string json = JsonSerializer.Serialize(report, new JsonSerializerOptions(JsonOptions) { WriteIndented = true });
        string safeId = string.Concat(_activeProfile.Id.Select(ch => char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' ? ch : '_'));
        string defaultName = $"BladeFlow_Diagnostico_{safeId}_{DateTime.Now:yyyyMMdd_HHmm}.md";

        var tcs = new TaskCompletionSource<object>();
        _ownerForm.BeginInvoke(() =>
        {
            try
            {
                using var dlg = new SaveFileDialog
                {
                    Title = "Guardar Relatório de Diagnóstico",
                    Filter = "Relatório Markdown (*.md)|*.md|Todos os ficheiros (*.*)|*.*",
                    FileName = defaultName,
                    DefaultExt = "md"
                };

                if (dlg.ShowDialog(_ownerForm) == DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.FileName))
                {
                    string mdPath = dlg.FileName;
                    string jsonPath = Path.ChangeExtension(mdPath, ".json");
                    File.WriteAllText(mdPath, markdown);
                    File.WriteAllText(jsonPath, json);
                    AppendLog($"Diagnóstico exportado para '{mdPath}'.");
                    tcs.SetResult(new
                    {
                        saved = true,
                        path = mdPath,
                        jsonPath,
                        summary = $"Relatório exportado ({report.Commissioning.CompletedCount}/{report.Commissioning.TotalCount} passos validados)."
                    });
                }
                else
                {
                    tcs.SetResult(new
                    {
                        saved = false,
                        path = (string?)null,
                        jsonPath = (string?)null,
                        summary = "Exportação cancelada pelo utilizador."
                    });
                }
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });

        return tcs.Task;
    }

    private async Task<object> SwitchCameraModeAsync(bool hardware)
    {
        if (hardware)
        {
            var cam = new HikvisionCameraService(
                _activeProfile.SourceFolderPath,
                GetNativeDllSearchFolders(),
                _settings.CustomMvCameraDllPath);
            bool ok = await cam.ConnectAsync(_camera.Parameters);
            if (!ok)
            {
                string msg = cam.StatusMessage;
                cam.Dispose();
                throw new InvalidOperationException(msg);
            }
            await SwapCameraAsync(cam);
        }
        else
        {
            var sim = new SimulatedCameraService { SimulatedShiftX = 1.8, SimulatedShiftY = -1.2 };
            sim.SetNominalMarks(_document.RegistrationMarks);
            await sim.ConnectAsync(_camera.Parameters);
            await SwapCameraAsync(sim);
        }

        AppendLog($"Modo CCD alterado para {(hardware ? "Hikvision MVS" : "Simulador")}: {_camera.StatusMessage}");
        return new
        {
            isHardware = _camera.IsHardware,
            isConnected = _camera.IsConnected,
            statusMessage = _camera.StatusMessage,
            parameters = _camera.Parameters,
            mvAvailable = FindMvCameraDllForCurrentProfile() != null
        };
    }

    private async Task SwapCameraAsync(ICameraService next)
    {
        var old = _camera;
        await old.DisconnectAsync();
        old.Dispose();
        _camera = next;
    }

    private CameraParameters UpdateCameraParams(JsonElement p)
    {
        var cur = _camera.Parameters;
        var next = new CameraParameters
        {
            Exposure = p.TryGetProperty("exposure", out var ex) && ex.TryGetDouble(out double ev) ? ev : cur.Exposure,
            Gain = p.TryGetProperty("gain", out var gn) && gn.TryGetDouble(out double gv) ? gv : cur.Gain,
            Threshold = GetInt(p, "threshold", cur.Threshold),
            MmPerPixel = p.TryGetProperty("mmPerPixel", out var mp) && mp.TryGetDouble(out double mv) ? mv : cur.MmPerPixel,
            ExpectedMarkRadiusMm = cur.ExpectedMarkRadiusMm
        };
        _camera.UpdateParameters(next);
        _settings.Camera = _camera.Parameters;
        SaveSettings();
        return _camera.Parameters;
    }

    private async Task<object> CaptureFrameDtoAsync()
    {
        if (!_camera.IsConnected)
            await _camera.ConnectAsync(BuildCameraParamsFromProfile(_activeProfile));

        var st = _controller.GetState();
        var frame = await _camera.CaptureFrameAsync(st.X, st.Y);
        var detected = frame != null
            ? RegistrationMarkDetector.DetectBestMark(frame, _camera.Parameters)
            : new DetectedMarkResult { Found = false };

        return new
        {
            width = frame?.Width ?? 320,
            height = frame?.Height ?? 240,
            grayBase64 = frame != null ? Convert.ToBase64String(frame.GrayPixels) : "",
            detectedMark = detected,
            isHardware = _camera.IsHardware,
            statusMessage = _camera.StatusMessage,
            mvAvailable = FindMvCameraDllForCurrentProfile() != null,
            parameters = _camera.Parameters
        };
    }

    private object GenerateMarks()
    {
        RegistrationScanCoordinator.EnsureFourCornerMarks(_originalDocument);
        RegistrationScanCoordinator.EnsureFourCornerMarks(_document);
        if (_camera is SimulatedCameraService simCam)
            simCam.SetNominalMarks(_document.RegistrationMarks);
        return new { document = _document };
    }

    private async Task<object> ScanAndAlignAsync()
    {
        var (res, aligned) = await RegistrationScanCoordinator.ScanAndAlignAsync(
            _originalDocument,
            _activeProfile,
            _controller,
            _camera);

        _lastAlignment = res;
        AppendLog($"Alinhamento CCD: {res.Message}");
        if (res.Success)
        {
            _document = aligned;
            _plan = ToolpathPlanner.Generate(_document, _activeProfile, _jobOptions.ApplyHeightMap);
        }

        return new
        {
            document = _document,
            plan = _plan,
            alignment = res
        };
    }

    private object ResetAlignment()
    {
        _lastAlignment = null;
        _document = CloneDoc(_originalDocument);
        _plan = ToolpathPlanner.Generate(_document, _activeProfile, _jobOptions.ApplyHeightMap);
        return new { document = _document, plan = _plan, alignment = _lastAlignment };
    }

    private static VectorDocument CloneDoc(VectorDocument src)
        => ContourAlignmentSolver.ApplyToDocument(src, new AffineTransform2D());

    private async Task<ControllerState> SwitchControllerModeAsync(string modeStr)
    {
        bool wantGts = string.Equals(modeStr, "GtsHardware", StringComparison.OrdinalIgnoreCase);
        if (wantGts)
        {
            string? dllPath = FindGtsDllForCurrentProfile();
            if (dllPath == null)
                throw new InvalidOperationException("Ficheiro gts.dll não encontrado na pasta da aplicação nem na pasta TPS.");

            var nativeApi = new NativeGtsApi(_activeProfile.SourceFolderPath, GetNativeDllSearchFolders());
            if (!nativeApi.EnsureLoaded(out dllPath))
                throw new InvalidOperationException("Falha ao carregar gts.dll (verifique se a versão é 64-bit x64).");

            _hardwareSafety.RequireHomingBeforeCut = IsProfileProductionReady(_activeProfile.Id);
            var nextCtrl = new GtsMotionController(nativeApi, _hardwareSafety, dllPath, _spindleController);
            bool opened = await nextCtrl.ConnectAsync(_activeProfile);
            if (!opened)
            {
                string err = nextCtrl.GetState().StatusMessage;
                nextCtrl.Dispose();
                throw new InvalidOperationException(err);
            }

            await SwapControllerAsync(nextCtrl);
            AppendLog($"Ligado à placa GTS ({dllPath}) em Só Leitura={_hardwareSafety.MonitorOnly}, Limite={_hardwareSafety.SpeedLimitPercent}%.");
            return _controller.GetState();
        }
        else
        {
            var sim = new SimulatedMotionController();
            await sim.ConnectAsync(_activeProfile);
            await SwapControllerAsync(sim);
            ApplySafetyOptionsToActiveController();
            AppendLog("Controlador alterado para Simulação.");
            return _controller.GetState();
        }
    }

    private async Task SwapControllerAsync(IMotionController next)
    {
        var old = _controller;
        old.StateChanged -= OnControllerStateChanged;
        await old.DisconnectAsync();
        old.Dispose();

        _controller = next;
        _controller.StateChanged += OnControllerStateChanged;
        OnControllerStateChanged(_controller.GetState());
    }

    private ControllerState ApplySafetyOptions(JsonElement p)
    {
        var next = new HardwareSafetyOptions
        {
            MonitorOnly = p.TryGetProperty("monitorOnly", out var mo) ? mo.GetBoolean() : _hardwareSafety.MonitorOnly,
            SpeedLimitPercent = p.TryGetProperty("speedLimitPercent", out var sp) && sp.TryGetInt32(out int s) ? s : _hardwareSafety.SpeedLimitPercent,
            EStopActiveLow = p.TryGetProperty("eStopActiveLow", out var es) ? es.GetBoolean() : _hardwareSafety.EStopActiveLow,
            CollisionActiveLow = p.TryGetProperty("collisionActiveLow", out var co) ? co.GetBoolean() : _hardwareSafety.CollisionActiveLow,
            OutputsActiveLow = p.TryGetProperty("outputsActiveLow", out var oa) ? oa.GetBoolean() : _hardwareSafety.OutputsActiveLow,
            RequireHomingBeforeCut = IsProfileProductionReady(_activeProfile.Id),
            CardNumber = _hardwareSafety.CardNumber
        }.Normalize();

        _hardwareSafety = next;
        _settings.EStopActiveLow = next.EStopActiveLow;
        _settings.CollisionActiveLow = next.CollisionActiveLow;
        _settings.OutputsActiveLow = next.OutputsActiveLow;
        _settings.PreferredSpeedLimitPercent = next.SpeedLimitPercent;
        SaveSettings();
        AppendLog($"Segurança actualizada: Só Leitura={next.MonitorOnly}, Vel={next.SpeedLimitPercent}%, EStopLow={next.EStopActiveLow}, SaídasLow={next.OutputsActiveLow}.");
        ApplySafetyOptionsToActiveController();
        return _controller.GetState();
    }

    private SpindleConfig ConfigureSpindle(JsonElement p)
    {
        var cfg = new SpindleConfig
        {
            Enabled = p.TryGetProperty("enabled", out var en) && en.GetBoolean(),
            ComPort = GetStr(p, "comPort") is { Length: > 0 } cp ? cp : _spindleController.Config.ComPort,
            BaudRate = GetInt(p, "baudRate", _spindleController.Config.BaudRate),
            SlaveAddress = (byte)Math.Clamp(GetInt(p, "slaveAddress", _spindleController.Config.SlaveAddress), 1, 247),
            MaxRpm = GetInt(p, "maxRpm", _spindleController.Config.MaxRpm)
        };
        _spindleController.Configure(cfg);
        _settings.Spindle = _spindleController.Config;
        SaveSettings();
        AppendLog($"Fresa Modbus configurada: Activo={cfg.Enabled}, Porta={cfg.ComPort} @ {cfg.BaudRate} bps.");
        return _spindleController.Config;
    }

    private object UpdateJobOptions(JsonElement p)
    {
        _jobOptions = new JobExecutionOptions
        {
            DryRun = p.TryGetProperty("dryRun", out var dr) ? dr.GetBoolean() : _jobOptions.DryRun,
            ApplyHeightMap = p.TryGetProperty("applyHeightMap", out var hm) ? hm.GetBoolean() : _jobOptions.ApplyHeightMap,
            RepeatCount = GetInt(p, "repeatCount", _jobOptions.RepeatCount),
            ConveyorAdvanceMm = p.TryGetProperty("conveyorAdvanceMm", out var ca) && ca.TryGetDouble(out double d) ? d : _jobOptions.ConveyorAdvanceMm
        }.Normalize();

        _plan = ToolpathPlanner.Generate(_document, _activeProfile, _jobOptions.ApplyHeightMap);
        return new { jobOptions = _jobOptions, plan = _plan };
    }

    private object GetHardwareDiagnostics()
    {
        string? dllPath = FindGtsDllForCurrentProfile();
        var st = _controller.GetState();
        return new
        {
            gtsAvailable = dllPath != null,
            gtsDllPath = dllPath,
            mvAvailable = FindMvCameraDllForCurrentProfile() != null,
            cardConnected = st.Mode == ControllerMode.GtsHardware && st.RunState != MachineRunState.Disconnected,
            mode = st.Mode,
            safetyOptions = _hardwareSafety,
            spindleConfig = _spindleController.Config
        };
    }

    private Task<object?> ImportTpsFolderOnUiAsync()
    {
        var tcs = new TaskCompletionSource<object?>();
        _ownerForm.BeginInvoke(async () =>
        {
            try
            {
                using var dlg = new OpenFileDialog
                {
                    Title = "Seleccionar EightAxis.ini dentro da pasta TPSParameters da máquina",
                    Filter = "Configuração TPS (EightAxis.ini)|EightAxis.ini|Ficheiros INI (*.ini)|*.ini",
                    FileName = "EightAxis.ini",
                    CheckFileExists = true
                };
                if (dlg.ShowDialog(_ownerForm) == DialogResult.OK)
                {
                    string selectedDir = Path.GetDirectoryName(dlg.FileName) ?? string.Empty;
                    var loaded = TpsParametersParser.LoadFromDirectory(selectedDir);
                    loaded.Id = BuildStableFolderId(selectedDir);
                    loaded.ModelFamily = TpsMachineCatalog.InferFamily(loaded.ModelType);
                    _settings.OriginOverridesByProfile.Remove(loaded.Id);
                    _settings.VacuumGridOverridesByProfile.Remove(loaded.Id);
                    _settings.SystemOverridesByProfile.Remove(loaded.Id);
                    EnsureCuttersAndOverrides(loaded);
                    int idx = _profiles.FindIndex(p => string.Equals(p.Id, loaded.Id, StringComparison.OrdinalIgnoreCase));
                    if (idx >= 0)
                        _profiles[idx] = loaded;
                    else
                        _profiles.Add(loaded);
                    _activeProfile = loaded;
                    if (!_settings.ImportedTpsFolders.Any(f => string.Equals(f, selectedDir, StringComparison.OrdinalIgnoreCase)))
                        _settings.ImportedTpsFolders.Add(selectedDir);
                    string normSelected = Path.GetFullPath(selectedDir.Trim()).TrimEnd('\\', '/');
                    _settings.HiddenAutoDetectedFolders.RemoveAll(h =>
                        string.Equals(h.Trim().TrimEnd('\\', '/'), normSelected, StringComparison.OrdinalIgnoreCase));
                    _settings.ActiveProfileId = _activeProfile.Id;
                    RememberNativeDllFolder(selectedDir);
                    RememberNativeDllFolder(Directory.GetParent(selectedDir)?.FullName);
                    TryCaptureEquipmentMvDll(selectedDir, Directory.GetParent(selectedDir)?.FullName);
                    SaveSettings();
                    AppendLog($"Pasta TPS importada: {selectedDir} ({loaded.Name}).");
                    await _controller.ConnectAsync(_activeProfile);
                    TpsToolCatalog.SyncDocumentLayersWithProfile(_document, _activeProfile);
                    TpsToolCatalog.SyncDocumentLayersWithProfile(_originalDocument, _activeProfile);
                    _plan = ToolpathPlanner.Generate(_document, _activeProfile, _jobOptions.ApplyHeightMap);
                    tcs.SetResult(new
                    {
                        profiles = _profiles.Select(MapProfileDto).ToList(),
                        activeProfile = MapProfileDto(_activeProfile),
                        document = _document,
                        plan = _plan,
                        state = _controller.GetState(),
                        gtsAvailable = FindGtsDllForCurrentProfile() != null,
                        mvAvailable = FindMvCameraDllForCurrentProfile() != null,
                        commissioning = BuildCommissioningSnapshot()
                    });
                }
                else
                {
                    tcs.SetResult(null);
                }
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });
        return tcs.Task;
    }

    private Task<object?> ScanTpsFolderAsync(JsonElement p)
    {
        if (!_adminUnlocked && _profiles.Count > 0)
            throw new InvalidOperationException("Acesso técnico necessário para procurar pastas TPS.");

        string explicitPath = GetStr(p, "folderPath");
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            RememberNativeDllFolder(explicitPath);
            TryCaptureEquipmentMvDll(explicitPath);
            SaveSettings();
            var candidates = TpsPackageScanner.ScanDirectory(explicitPath, _profiles);
            return Task.FromResult<object?>(new
            {
                cancelled = false,
                sourceLabel = explicitPath,
                candidates
            });
        }

        var tcs = new TaskCompletionSource<object?>();
        _ownerForm.BeginInvoke(() =>
        {
            try
            {
                using var dlg = new FolderBrowserDialog
                {
                    Description = "Seleccionar a pasta raiz do TPS Studio (ou pasta com backups de máquinas)",
                    UseDescriptionForTitle = true,
                    ShowNewFolderButton = false
                };
                if (dlg.ShowDialog(_ownerForm) == DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
                {
                    RememberNativeDllFolder(dlg.SelectedPath);
                    TryCaptureEquipmentMvDll(dlg.SelectedPath);
                    SaveSettings();
                    var candidates = TpsPackageScanner.ScanDirectory(dlg.SelectedPath, _profiles);
                    tcs.SetResult(new
                    {
                        cancelled = false,
                        sourceLabel = dlg.SelectedPath,
                        candidates
                    });
                }
                else
                {
                    tcs.SetResult(new { cancelled = true, sourceLabel = string.Empty, candidates = Array.Empty<TpsScanCandidate>() });
                }
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });
        return tcs.Task;
    }

    private Task<object?> ScanTpsZipAsync(JsonElement p)
    {
        if (!_adminUnlocked && _profiles.Count > 0)
            throw new InvalidOperationException("Acesso técnico necessário para analisar ficheiros ZIP TPS.");

        string explicitZip = GetStr(p, "zipPath");
        if (!string.IsNullOrWhiteSpace(explicitZip))
        {
            var candidates = TpsPackageScanner.ScanZipArchive(explicitZip, _profiles);
            return Task.FromResult<object?>(new
            {
                cancelled = false,
                sourceLabel = explicitZip,
                candidates
            });
        }

        var tcs = new TaskCompletionSource<object?>();
        _ownerForm.BeginInvoke(() =>
        {
            try
            {
                using var dlg = new OpenFileDialog
                {
                    Title = "Seleccionar ficheiro ZIP com parâmetros TPS",
                    Filter = "Ficheiros ZIP (*.zip)|*.zip|Todos (*.*)|*.*",
                    CheckFileExists = true
                };
                if (dlg.ShowDialog(_ownerForm) == DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.FileName))
                {
                    var candidates = TpsPackageScanner.ScanZipArchive(dlg.FileName, _profiles);
                    tcs.SetResult(new
                    {
                        cancelled = false,
                        sourceLabel = dlg.FileName,
                        candidates
                    });
                }
                else
                {
                    tcs.SetResult(new { cancelled = true, sourceLabel = string.Empty, candidates = Array.Empty<TpsScanCandidate>() });
                }
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });
        return tcs.Task;
    }

    private async Task<object> ImportScannedCandidateAsync(JsonElement p)
    {
        if (!_adminUnlocked && _profiles.Count > 0)
            throw new InvalidOperationException("Acesso técnico necessário para guardar máquinas na biblioteca.");

        if (!p.TryGetProperty("candidate", out var candEl))
            throw new InvalidOperationException("Dados da máquina em falta para importação.");

        var candidate = JsonSerializer.Deserialize<TpsScanCandidate>(candEl.GetRawText(), JsonOptions)
                        ?? throw new InvalidOperationException("Não foi possível ler os dados da máquina.");

        string customName = GetStr(p, "customName");
        string replaceProfileId = GetStr(p, "replaceProfileId");
        bool replaceAllPrevious = GetBool(p, "replaceAllPrevious");

        string managedRoot = _settingsStore.GetManagedLibraryRoot();
        string managedDir = TpsPackageScanner.ImportCandidateToManagedLibrary(candidate, managedRoot);
        string normNewManaged = Path.GetFullPath(managedDir.Trim()).TrimEnd('\\', '/');

        var loaded = TpsParametersParser.LoadFromDirectory(managedDir);
        loaded.Id = BuildStableFolderId(managedDir);
        loaded.ModelFamily = TpsMachineCatalog.InferFamily(loaded.ModelType);
        loaded.IsManagedLibraryProfile = true;

        if (!string.IsNullOrWhiteSpace(customName))
        {
            loaded.Name = customName.Trim();
            _settings.ProfileNamesById[loaded.Id] = loaded.Name;
        }
        else if (!string.IsNullOrWhiteSpace(candidate.SuggestedName))
        {
            loaded.Name = candidate.SuggestedName.Trim();
            _settings.ProfileNamesById[loaded.Id] = loaded.Name;
        }

        if (replaceAllPrevious)
        {
            foreach (var oldProf in _profiles.ToList())
            {
                if (string.Equals(oldProf.Id, loaded.Id, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (oldProf.IsAutoDetected && !string.IsNullOrWhiteSpace(oldProf.SourceFolderPath))
                {
                    string hNorm = Path.GetFullPath(oldProf.SourceFolderPath.Trim()).TrimEnd('\\', '/');
                    if (!_settings.HiddenAutoDetectedFolders.Any(h =>
                            string.Equals(h.Trim().TrimEnd('\\', '/'), hNorm, StringComparison.OrdinalIgnoreCase)))
                    {
                        _settings.HiddenAutoDetectedFolders.Add(hNorm);
                    }
                }
                if (!string.IsNullOrWhiteSpace(oldProf.SourceFolderPath))
                {
                    string oldNorm = Path.GetFullPath(oldProf.SourceFolderPath.Trim()).TrimEnd('\\', '/');
                    if (!string.Equals(oldNorm, normNewManaged, StringComparison.OrdinalIgnoreCase) &&
                        IsInsideDirectory(oldNorm, managedRoot) &&
                        Directory.Exists(oldNorm))
                    {
                        try { Directory.Delete(oldNorm, recursive: true); } catch { }
                    }
                }
                _settings.ProfileNamesById.Remove(oldProf.Id);
                _settings.ProductionApprovedProfiles.RemoveAll(id =>
                    string.Equals(id, oldProf.Id, StringComparison.OrdinalIgnoreCase));
                _settings.CalibratedProfiles.RemoveAll(id =>
                    string.Equals(id, oldProf.Id, StringComparison.OrdinalIgnoreCase));
            }
            _profiles.Clear();
            _settings.ImportedTpsFolders.Clear();
            _settings.CustomMachinePresets.Clear();
        }
        else if (!string.IsNullOrWhiteSpace(replaceProfileId) &&
            !string.Equals(replaceProfileId, loaded.Id, StringComparison.OrdinalIgnoreCase))
        {
            var oldTarget = _profiles.FirstOrDefault(x =>
                string.Equals(x.Id, replaceProfileId, StringComparison.OrdinalIgnoreCase));
            if (oldTarget != null && !oldTarget.IsCatalogPreset)
            {
                _profiles.Remove(oldTarget);
                _settings.ProfileNamesById.Remove(oldTarget.Id);
                if (!string.IsNullOrWhiteSpace(oldTarget.SourceFolderPath))
                {
                    string oldNorm = Path.GetFullPath(oldTarget.SourceFolderPath.Trim()).TrimEnd('\\', '/');
                    _settings.ImportedTpsFolders.RemoveAll(f =>
                        string.Equals(f.Trim().TrimEnd('\\', '/'), oldNorm, StringComparison.OrdinalIgnoreCase));
                    if (IsInsideDirectory(oldNorm, managedRoot) && Directory.Exists(oldNorm))
                    {
                        try { Directory.Delete(oldNorm, recursive: true); } catch { }
                    }
                }
            }
        }

        _settings.OriginOverridesByProfile.Remove(loaded.Id);
        _settings.VacuumGridOverridesByProfile.Remove(loaded.Id);
        _settings.SystemOverridesByProfile.Remove(loaded.Id);
        EnsureCuttersAndOverrides(loaded);

        int idx = _profiles.FindIndex(x => string.Equals(x.Id, loaded.Id, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0) _profiles[idx] = loaded;
        else _profiles.Add(loaded);

        _activeProfile = loaded;
        string normManaged = Path.GetFullPath(managedDir.Trim()).TrimEnd('\\', '/');
        if (!_settings.ImportedTpsFolders.Any(f => string.Equals(f.Trim().TrimEnd('\\', '/'), normManaged, StringComparison.OrdinalIgnoreCase)))
            _settings.ImportedTpsFolders.Add(managedDir);

        // Remember the original scanned TPS installation folder so gts.dll / MvCameraControl.dll beside TPSCuttingStudio.exe stay discoverable
        if (!candidate.IsFromZip)
        {
            string? origParent = !string.IsNullOrWhiteSpace(candidate.SourcePath) && Directory.Exists(candidate.SourcePath)
                ? Directory.GetParent(candidate.SourcePath)?.FullName
                : null;
            RememberNativeDllFolder(candidate.ScanRootPath);
            RememberNativeDllFolder(candidate.SourcePath);
            RememberNativeDllFolder(origParent);
            TryCaptureEquipmentMvDll(candidate.ScanRootPath, candidate.SourcePath, origParent, managedDir);
        }
        else
        {
            TryCaptureEquipmentMvDll(managedDir);
        }

        _settings.ActiveProfileId = _activeProfile.Id;
        SaveSettings();
        AppendLog($"Máquina importada para Biblioteca Gerida: {loaded.Name} (#{loaded.ConfigFingerprint}).");
        await _controller.ConnectAsync(_activeProfile);
        TpsToolCatalog.SyncDocumentLayersWithProfile(_document, _activeProfile);
        TpsToolCatalog.SyncDocumentLayersWithProfile(_originalDocument, _activeProfile);
        _jobOptions.ApplyHeightMap = _activeProfile.Features.HasHeightMapSensor &&
            ((_activeProfile.HeightMap?.Enabled ?? false) || (_activeProfile.LocalHeightMap?.Enabled ?? false));
        _plan = ToolpathPlanner.Generate(_document, _activeProfile, _jobOptions.ApplyHeightMap);

        return new
        {
            profiles = _profiles.Select(MapProfileDto).ToList(),
            activeProfile = MapProfileDto(_activeProfile),
            productionReady = IsProfileProductionReady(_activeProfile.Id),
            document = _document,
            plan = _plan,
            state = _controller.GetState(),
            gtsAvailable = FindGtsDllForCurrentProfile() != null,
            mvAvailable = FindMvCameraDllForCurrentProfile() != null,
            commissioning = BuildCommissioningSnapshot()
        };
    }

    private Task<object?> ExportProfileBackupZipAsync(JsonElement p)
    {
        if (!_adminUnlocked)
            throw new InvalidOperationException("Acesso técnico necessário para exportar backups de máquinas.");

        string profileId = GetStr(p, "profileId");
        var target = !string.IsNullOrWhiteSpace(profileId)
            ? (_profiles.FirstOrDefault(x => string.Equals(x.Id, profileId, StringComparison.OrdinalIgnoreCase)) ?? _activeProfile)
            : _activeProfile;

        string? hmPath = _settingsStore.GetHeightMapFilePath(target.Id, isLocal: false);
        string? localHmPath = _settingsStore.GetHeightMapFilePath(target.Id, isLocal: true);

        string explicitDest = GetStr(p, "destinationPath");
        if (!string.IsNullOrWhiteSpace(explicitDest))
        {
            int count = TpsPackageScanner.ExportProfileBackupZip(target, explicitDest, hmPath, localHmPath);
            AppendLog($"Backup ZIP exportado ({count} ficheiros): {explicitDest}");
            return Task.FromResult<object?>(new { cancelled = false, path = explicitDest, fileCount = count });
        }

        string family = string.IsNullOrWhiteSpace(target.ModelFamily) ? TpsMachineCatalog.InferFamily(target.ModelType) : target.ModelFamily;
        string fp = string.IsNullOrWhiteSpace(target.ConfigFingerprint) ? "00000000" : target.ConfigFingerprint;
        string suggestedZip = $"TPSParameters_{family}_{Math.Round(target.TableWidthMm):0}x{Math.Round(target.TableHeightMm):0}_{fp}.zip";

        var tcs = new TaskCompletionSource<object?>();
        _ownerForm.BeginInvoke(() =>
        {
            try
            {
                using var dlg = new SaveFileDialog
                {
                    Title = $"Exportar Backup TPS — {target.Name}",
                    Filter = "Arquivo ZIP (*.zip)|*.zip",
                    FileName = suggestedZip,
                    OverwritePrompt = true
                };
                if (dlg.ShowDialog(_ownerForm) == DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.FileName))
                {
                    int count = TpsPackageScanner.ExportProfileBackupZip(target, dlg.FileName, hmPath, localHmPath);
                    AppendLog($"Backup ZIP exportado ({count} ficheiros): {dlg.FileName}");
                    tcs.SetResult(new { cancelled = false, path = dlg.FileName, fileCount = count });
                }
                else
                {
                    tcs.SetResult(new { cancelled = true, path = string.Empty, fileCount = 0 });
                }
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });
        return tcs.Task;
    }

    private Task<object?> OpenFileOnUiAsync()
    {
        var tcs = new TaskCompletionSource<object?>();
        _ownerForm.BeginInvoke(() =>
        {
            try
            {
                using var dlg = new OpenFileDialog
                {
                    Title = "Importar Ficheiro de Corte",
                    Filter = "Ficheiros Vectoriais & CNC|*.dxf;*.plt;*.hpgl;*.svg;*.pdf;*.ai;*.gcode;*.nc;*.tap|Todos|*.*"
                };
                if (dlg.ShowDialog(_ownerForm) == DialogResult.OK)
                {
                    _document = FileImporterRegistry.ImportFile(dlg.FileName);
                    TpsToolCatalog.SyncDocumentLayersWithProfile(_document, _activeProfile);
                    _originalDocument = CloneDoc(_document);
                    _preNestDocument = null;
                    _lastAlignment = null;
                    _plan = ToolpathPlanner.Generate(_document, _activeProfile, _jobOptions.ApplyHeightMap);
                    tcs.SetResult(new { document = _document, plan = _plan });
                }
                else
                {
                    tcs.SetResult(null);
                }
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });
        return tcs.Task;
    }

    private object ImportFromBase64(string fileName, string contentBase64)
    {
        byte[] bytes = Convert.FromBase64String(contentBase64);
        using var ms = new MemoryStream(bytes);
        _document = FileImporterRegistry.ImportStream(ms, fileName);
        TpsToolCatalog.SyncDocumentLayersWithProfile(_document, _activeProfile);
        _originalDocument = CloneDoc(_document);
        _preNestDocument = null;
        _lastAlignment = null;
        _plan = ToolpathPlanner.Generate(_document, _activeProfile, _jobOptions.ApplyHeightMap);
        return new { document = _document, plan = _plan };
    }

    private object UpdateLayer(JsonElement layerEl)
    {
        var updated = JsonSerializer.Deserialize<VectorLayer>(layerEl.GetRawText(), JsonOptions);
        if (updated != null)
        {
            int idx = _document.Layers.FindIndex(l => l.Id == updated.Id);
            if (idx >= 0) _document.Layers[idx] = updated;
            int origIdx = _originalDocument.Layers.FindIndex(l => l.Id == updated.Id);
            if (origIdx >= 0) _originalDocument.Layers[origIdx] = updated;
        }
        TpsToolCatalog.SyncDocumentLayersWithProfile(_document, _activeProfile);
        TpsToolCatalog.SyncDocumentLayersWithProfile(_originalDocument, _activeProfile);
        _plan = ToolpathPlanner.Generate(_document, _activeProfile, _jobOptions.ApplyHeightMap);
        return new { document = _document, plan = _plan };
    }

    private object ReorderLayer(string layerId, int direction)
    {
        var sorted = _document.Layers.OrderBy(l => l.Order).ToList();
        int idx = sorted.FindIndex(l => l.Id == layerId);
        int target = idx + direction;
        if (idx >= 0 && target >= 0 && target < sorted.Count)
        {
            (sorted[idx], sorted[target]) = (sorted[target], sorted[idx]);
            for (int i = 0; i < sorted.Count; i++) sorted[i].Order = i;
            _document.Layers = sorted;
        }
        _plan = ToolpathPlanner.Generate(_document, _activeProfile, _jobOptions.ApplyHeightMap);
        return new { document = _document, plan = _plan };
    }

    private object ApplyMaterial(string materialName)
    {
        var mat = _activeProfile.Materials.FirstOrDefault(m => m.Name == materialName);
        if (mat != null)
        {
            foreach (var layer in _document.Layers.Where(l => l.Operation != CutOperationType.Ignore))
            {
                layer.SpeedMmPerSec = Math.Max(1.0, mat.CuttingSpeedMmPerSec);
                layer.MaterialThicknessMm = Math.Max(0.2, mat.ThicknessMm);
                layer.AdditionalDepthMm = mat.DepthAddMm;
                layer.DepthMm = layer.CutThrough
                    ? layer.MaterialThicknessMm
                    : Math.Min(Math.Max(0.1, layer.DepthMm), layer.MaterialThicknessMm);
                if (mat.StepDepthMm > 0)
                    layer.StepDepthMm = mat.StepDepthMm;
            }
        }
        _plan = ToolpathPlanner.Generate(_document, _activeProfile, _jobOptions.ApplyHeightMap);
        return new { document = _document, plan = _plan };
    }

    private object TransformDocument(JsonElement p)
    {
        string action = GetStr(p, "action");
        switch (action)
        {
            case "alignOrigin": _document.AlignToOrigin(); break;
            case "rotate90": _document.Rotate90Clockwise(); break;
            case "mirrorH": _document.Mirror(true, false); break;
            case "mirrorV": _document.Mirror(false, true); break;
            case "array":
                _document.CreateArray(
                    Math.Max(1, GetInt(p, "cols", 2)),
                    Math.Max(1, GetInt(p, "rows", 2)),
                    GetDouble(p, "gapX", 10),
                    GetDouble(p, "gapY", 10));
                break;
        }
        _originalDocument = CloneDoc(_document);
        _lastAlignment = null;
        _plan = ToolpathPlanner.Generate(_document, _activeProfile, _jobOptions.ApplyHeightMap);
        return new { document = _document, plan = _plan };
    }

    private CutPlan RebuildPlan()
    {
        _plan = ToolpathPlanner.Generate(_document, _activeProfile, _jobOptions.ApplyHeightMap);
        return _plan;
    }

    private object NestDocument(JsonElement p)
    {
        _preNestDocument ??= CloneDoc(_document);

        var rotStr = GetStr(p, "rotationMode");
        var rotMode = rotStr switch
        {
            "None" => NestingRotationMode.None,
            "Flip180" => NestingRotationMode.Flip180,
            _ => NestingRotationMode.Orthogonal90
        };

        var grpStr = GetStr(p, "groupMode");
        var grpMode = string.Equals(grpStr, "WholeDocument", StringComparison.OrdinalIgnoreCase)
            ? NestingGroupMode.WholeDocument
            : NestingGroupMode.AutoParts;

        var opts = new NestingOptions
        {
            SheetWidthMm = GetDouble(p, "sheetWidthMm", _activeProfile.TableWidthMm > 0 ? _activeProfile.TableWidthMm : 2500.0),
            SheetHeightMm = GetDouble(p, "sheetHeightMm", _activeProfile.TableHeightMm > 0 ? _activeProfile.TableHeightMm : 1600.0),
            PartSpacingMm = GetDouble(p, "partSpacingMm", 5.0),
            SheetMarginMm = GetDouble(p, "sheetMarginMm", 10.0),
            Copies = Math.Max(1, GetInt(p, "copies", 1)),
            AutoFill = p.ValueKind != JsonValueKind.Object || !p.TryGetProperty("autoFill", out var af) || af.ValueKind == JsonValueKind.True,
            RotationMode = rotMode,
            GroupMode = grpMode
        };

        var res = NestingEngine.Nest(_preNestDocument, opts);
        _document = res.Document;
        _originalDocument = CloneDoc(_document);
        _lastAlignment = null;
        _plan = ToolpathPlanner.Generate(_document, _activeProfile, _jobOptions.ApplyHeightMap);
        AppendLog($"Nesting aplicado: {res.Summary.PlacedCount} peças ({res.Summary.UtilizationPercent:0.0}% da chapa {res.Summary.SheetWidthMm:0}×{res.Summary.SheetHeightMm:0} mm).");
        return new
        {
            document = _document,
            plan = _plan,
            summary = res.Summary,
            canUndoNest = true
        };
    }

    private object UndoNestDocument()
    {
        if (_preNestDocument == null)
        {
            return new
            {
                document = _document,
                plan = _plan,
                canUndoNest = false
            };
        }

        _document = CloneDoc(_preNestDocument);
        _originalDocument = CloneDoc(_document);
        _preNestDocument = null;
        _lastAlignment = null;
        _plan = ToolpathPlanner.Generate(_document, _activeProfile, _jobOptions.ApplyHeightMap);
        AppendLog("Nesting desfeito — desenho original restaurado.");
        return new
        {
            document = _document,
            plan = _plan,
            canUndoNest = false
        };
    }

    private async Task<bool> SetOriginAsync()
    {
        await _controller.SetWorkOriginHereAsync();
        return true;
    }

    private async Task<bool> SetOriginAtLaserAsync()
    {
        await _controller.SetWorkOriginHereAsync();
        var st = _controller.GetState();
        AppendLog($"Origem de trabalho definida no ponto laser (F10): X={st.WorkOriginX:0.0} Y={st.WorkOriginY:0.0} mm.");
        return true;
    }

    private async Task<bool> GoToOriginAsync()
    {
        var st = _controller.GetState();
        if (st.MonitorOnly)
            throw new InvalidOperationException("Modo Só Leitura activo — desactive para movimentar até à origem.");
        if (_controller.Mode == ControllerMode.GtsHardware && !st.ServoEnabled)
            throw new InvalidOperationException("Active os servos antes de deslocar até à origem.");

        bool ok = await _controller.MoveToAsync(st.WorkOriginX, st.WorkOriginY, Math.Max(10.0, st.Z), 100.0);
        AppendLog($"Ir para origem (F8): {(ok ? "concluído" : "não executado")}.");
        return ok;
    }

    private async Task<bool> MeasureToolHeightSafeAsync(JsonElement p)
    {
        EnsureCuttersAndOverrides(_activeProfile);
        int headIndex = GetInt(p, "headIndex", -1);

        if (headIndex >= 0)
        {
            var cutter = _activeProfile.Cutters.FirstOrDefault(c => c.Index == headIndex);
            if (cutter == null || !TpsToolCatalog.SupportsAki(cutter.CurrentTool))
            {
                string label = TpsToolCatalog.GetLabel(cutter?.CurrentTool ?? -1);
                throw new InvalidOperationException(
                    $"A sonda AKI não é compatível com '{label}' (T{headIndex + 1}). O sensor AKI apenas pode ser usado em EOT, POT e Drag Knife.");
            }
        }
        else if (TpsToolCatalog.FindFirstAkiCompatibleHeadIndex(_activeProfile) == null)
        {
            throw new InvalidOperationException(
                "Nenhuma cabeça montada (T1–T3) possui ferramenta compatível com o sensor AKI (apenas EOT, POT e Drag Knife).");
        }

        int effectiveHead = headIndex >= 0
            ? headIndex
            : (TpsToolCatalog.FindFirstAkiCompatibleHeadIndex(_activeProfile) ?? 0);

        return await _controller.MeasureToolHeightAsync(effectiveHead);
    }

    private bool SetVacuum(JsonElement p)
    {
        if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty("zoneIndex", out var zEl))
            _controller.SetVacuumZone(zEl.GetInt32(), GetBool(p, "enabled"));
        else
            _controller.SetVacuumMaster(GetBool(p, "enabled"));
        return true;
    }

    private bool SetSpindle(JsonElement p)
    {
        _controller.SetSpindle(GetBool(p, "enabled"), GetInt(p, "rpm", 24000));
        return true;
    }

    private void EnsureCuttersAndOverrides(MachineProfile profile)
    {
        profile.Cutters ??= new List<CutterHeadConfig>();
        while (profile.Cutters.Count < 3)
        {
            int idx = profile.Cutters.Count;
            profile.Cutters.Add(new CutterHeadConfig
            {
                Index = idx,
                CurrentTool = idx == 0 ? 0 : (idx == 1 ? 6 : 7),
                CuttingSpeed = idx == 0 ? 30.0 : (idx == 1 ? 20.0 : 15.0),
                MaximalDepth = idx == 0 ? 10.0 : (idx == 1 ? 15.0 : 25.0),
                Sequence = idx + 1,
                Active = true
            });
        }

        if (_settings.CutterOverridesByProfile.TryGetValue(profile.Id, out var savedCutters) && savedCutters.Count > 0)
        {
            foreach (var ov in savedCutters)
            {
                int targetIdx = profile.Cutters.FindIndex(c => c.Index == ov.Index);
                if (targetIdx >= 0)
                {
                    profile.Cutters[targetIdx] = ov.Clone();
                }
            }
        }

        _settings.ToolColorsByProfile.TryGetValue(profile.Id, out var savedToolColors);
        TpsToolCatalog.SyncProfileToolColors(profile, savedToolColors);

        profile.FactoryOriginPosition = TpsMachineCatalog.NormalizeOriginPosition(
            profile.FactoryOriginPosition, profile.OriginPosition);

        if (_settings.OriginOverridesByProfile.TryGetValue(profile.Id, out var savedOrigin) &&
            !string.IsNullOrWhiteSpace(savedOrigin))
        {
            string normalized = TpsMachineCatalog.NormalizeOriginPosition(savedOrigin, profile.FactoryOriginPosition);
            profile.OriginPosition = normalized;
            profile.OriginIsManualOverride = !string.Equals(normalized, profile.FactoryOriginPosition, StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            profile.OriginPosition = profile.FactoryOriginPosition;
            profile.OriginIsManualOverride = false;
        }

        if (profile.VacuumZonesX <= 0 || profile.VacuumZonesY <= 0)
        {
            (profile.VacuumZonesX, profile.VacuumZonesY) = TpsMachineCatalog.ComputeDefaultVacuumGrid(
                profile.TableWidthMm,
                profile.TableHeightMm);
        }

        if (_settings.VacuumGridOverridesByProfile.TryGetValue(profile.Id, out var vacOv))
        {
            (profile.VacuumZonesX, profile.VacuumZonesY) = TpsMachineCatalog.NormalizeVacuumGrid(vacOv.Cols, vacOv.Rows);
            profile.VacuumZonesIsManualOverride = true;
        }
        else
        {
            (profile.VacuumZonesX, profile.VacuumZonesY) = TpsMachineCatalog.NormalizeVacuumGrid(
                profile.VacuumZonesX,
                profile.VacuumZonesY);
            profile.VacuumZonesIsManualOverride = false;
        }

        if (_settings.SystemOverridesByProfile.TryGetValue(profile.Id, out var sysOv))
        {
            if (sysOv.HasHeightMapSensor.HasValue) profile.Features.HasHeightMapSensor = sysOv.HasHeightMapSensor.Value;
            if (sysOv.AutoToolHeightX.HasValue) profile.AutoToolHeightX = sysOv.AutoToolHeightX.Value;
            if (sysOv.AutoToolHeightY.HasValue) profile.AutoToolHeightY = sysOv.AutoToolHeightY.Value;
            if (sysOv.LargeAngleDeg.HasValue) profile.LargeAngleDeg = sysOv.LargeAngleDeg.Value;
            if (sysOv.PublicAcc.HasValue) profile.PublicAcc = sysOv.PublicAcc.Value;
            if (sysOv.CreasingHeightStepMm.HasValue) profile.CreasingHeightStepMm = sysOv.CreasingHeightStepMm.Value;
            if (!string.IsNullOrWhiteSpace(sysOv.CorrugationDirection))
                profile.CorrugationDirection = string.Equals(sysOv.CorrugationDirection, "X", StringComparison.OrdinalIgnoreCase) ? "X" : "Y";
            if (sysOv.VCutSideCompensationMm.HasValue) profile.VCutSideCompensationMm = sysOv.VCutSideCompensationMm.Value;
            if (sysOv.CameraOffsetToLightX.HasValue) profile.Camera.OffsetToLightX = sysOv.CameraOffsetToLightX.Value;
            if (sysOv.CameraOffsetToLightY.HasValue) profile.Camera.OffsetToLightY = sysOv.CameraOffsetToLightY.Value;
            if (sysOv.CameraScaleA.HasValue) profile.Camera.ScaleA = sysOv.CameraScaleA.Value;
            if (sysOv.CameraScaleB.HasValue) profile.Camera.ScaleB = sysOv.CameraScaleB.Value;

            if (sysOv.Axes != null && sysOv.Axes.Count > 0)
            {
                foreach (var ovAx in sysOv.Axes)
                {
                    var targetAx = profile.Axes.FirstOrDefault(a => a.Index == ovAx.Index);
                    if (targetAx != null)
                    {
                        targetAx.PulseStep = ovAx.PulseStep;
                        targetAx.EncodePulseStep = ovAx.EncodePulseStep;
                        targetAx.Backlash = ovAx.Backlash;
                        targetAx.HomeOffset = ovAx.HomeOffset;
                        targetAx.MaxTravel = ovAx.MaxTravel;
                        targetAx.MinTravel = ovAx.MinTravel;
                        targetAx.HomingSpeed = ovAx.HomingSpeed;
                        targetAx.MachiningSpeed = ovAx.MachiningSpeed;
                        targetAx.DirFlag = ovAx.DirFlag;
                        targetAx.HomeDir = ovAx.HomeDir;
                        targetAx.ManualAcc = ovAx.ManualAcc;
                        targetAx.ManualDec = ovAx.ManualDec;
                    }
                }
            }

            if (sysOv.Ports != null)
            {
                int parsedEotPort = profile.Ports.EotPort;
                profile.Ports = sysOv.Ports.Clone();
                if (profile.Ports.EotPort <= 0 && parsedEotPort > 0 && profile.Ports.LaserPort == parsedEotPort)
                {
                    profile.Ports.EotPort = parsedEotPort;
                    profile.Ports.LaserPort = 0;
                }
            }
        }

        string savedGlobalHm = _settingsStore.GetHeightMapFilePath(profile.Id, isLocal: false);
        if (File.Exists(savedGlobalHm))
        {
            try { profile.HeightMap = TpsParametersParser.ParseHeightMap(savedGlobalHm); } catch { }
        }

        string savedLocalHm = _settingsStore.GetHeightMapFilePath(profile.Id, isLocal: true);
        if (File.Exists(savedLocalHm))
        {
            try { profile.LocalHeightMap = TpsParametersParser.ParseHeightMap(savedLocalHm); } catch { }
        }
    }

    private void SaveSystemOverridesFromProfile(MachineProfile profile)
    {
        _settings.SystemOverridesByProfile[profile.Id] = new SystemParamsOverrideRecord
        {
            HasHeightMapSensor = profile.Features.HasHeightMapSensor,
            AutoToolHeightX = profile.AutoToolHeightX,
            AutoToolHeightY = profile.AutoToolHeightY,
            LargeAngleDeg = profile.LargeAngleDeg,
            PublicAcc = profile.PublicAcc,
            CreasingHeightStepMm = profile.CreasingHeightStepMm,
            CorrugationDirection = profile.CorrugationDirection,
            VCutSideCompensationMm = profile.VCutSideCompensationMm,
            CameraOffsetToLightX = profile.Camera.OffsetToLightX,
            CameraOffsetToLightY = profile.Camera.OffsetToLightY,
            CameraScaleA = profile.Camera.ScaleA,
            CameraScaleB = profile.Camera.ScaleB,
            Axes = profile.Axes.Select(a => new AxisConfig
            {
                Index = a.Index,
                Name = a.Name,
                PulseStep = a.PulseStep,
                EncodePulseStep = a.EncodePulseStep,
                Backlash = a.Backlash,
                HomeOffset = a.HomeOffset,
                MaxTravel = a.MaxTravel,
                MinTravel = a.MinTravel,
                HomingSpeed = a.HomingSpeed,
                MachiningSpeed = a.MachiningSpeed,
                DirFlag = a.DirFlag,
                HomeDir = a.HomeDir,
                ManualAcc = a.ManualAcc,
                ManualDec = a.ManualDec
            }).ToList(),
            Ports = profile.Ports.Clone()
        };
    }

    private object UpdateSystemParams(JsonElement p)
    {
        bool quickCreasingOnly = GetBool(p, "quickCreasingOnly");
        bool quickAkiOnly = GetBool(p, "quickAkiOnly");
        if (!quickCreasingOnly && !quickAkiOnly && !_adminUnlocked)
            throw new UnauthorizedAccessException("É necessário desbloquear o Modo Técnico para alterar parâmetros de sistema e I/O.");

        EnsureCuttersAndOverrides(_activeProfile);

        if (quickCreasingOnly)
        {
            if (p.TryGetProperty("creasingHeightStepMm", out var chs) && chs.TryGetDouble(out double stepVal))
                _activeProfile.CreasingHeightStepMm = Math.Clamp(stepVal, -10.0, 10.0);
            string dir = GetStr(p, "corrugationDirection");
            if (!string.IsNullOrWhiteSpace(dir))
                _activeProfile.CorrugationDirection = string.Equals(dir, "X", StringComparison.OrdinalIgnoreCase) ? "X" : "Y";
        }
        else if (quickAkiOnly)
        {
            _activeProfile.AutoToolHeightX = GetDouble(p, "autoToolHeightX", _activeProfile.AutoToolHeightX);
            _activeProfile.AutoToolHeightY = GetDouble(p, "autoToolHeightY", _activeProfile.AutoToolHeightY);
        }
        else
        {
            _activeProfile.AutoToolHeightX = GetDouble(p, "autoToolHeightX", _activeProfile.AutoToolHeightX);
            _activeProfile.AutoToolHeightY = GetDouble(p, "autoToolHeightY", _activeProfile.AutoToolHeightY);
            _activeProfile.LargeAngleDeg = Math.Clamp(GetDouble(p, "largeAngleDeg", _activeProfile.LargeAngleDeg), 1.0, 180.0);
            _activeProfile.PublicAcc = Math.Clamp(GetDouble(p, "publicAcc", _activeProfile.PublicAcc), 0.1, 20.0);
            _activeProfile.CreasingHeightStepMm = Math.Clamp(GetDouble(p, "creasingHeightStepMm", _activeProfile.CreasingHeightStepMm), -10.0, 10.0);
            string dir = GetStr(p, "corrugationDirection");
            if (!string.IsNullOrWhiteSpace(dir))
                _activeProfile.CorrugationDirection = string.Equals(dir, "X", StringComparison.OrdinalIgnoreCase) ? "X" : "Y";
            _activeProfile.VCutSideCompensationMm = Math.Clamp(GetDouble(p, "vCutSideCompensationMm", _activeProfile.VCutSideCompensationMm), -20.0, 20.0);

            if (p.TryGetProperty("axes", out var axesEl) && axesEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var axEl in axesEl.EnumerateArray())
                {
                    int axIdx = GetInt(axEl, "index", -1);
                    var target = _activeProfile.Axes.FirstOrDefault(a => a.Index == axIdx);
                    if (target == null) continue;
                    double pulse = GetDouble(axEl, "pulseStep", target.PulseStep);
                    if (pulse > 0.0) target.PulseStep = pulse;
                    target.HomeOffset = GetDouble(axEl, "homeOffset", target.HomeOffset);
                    target.MaxTravel = GetDouble(axEl, "maxTravel", target.MaxTravel);
                    target.MinTravel = GetDouble(axEl, "minTravel", target.MinTravel);
                    target.HomingSpeed = Math.Clamp(GetDouble(axEl, "homingSpeed", target.HomingSpeed), 0.1, 500.0);
                    target.MachiningSpeed = Math.Clamp(GetDouble(axEl, "machiningSpeed", target.MachiningSpeed), 0.5, 1000.0);
                    target.ManualAcc = Math.Clamp(GetDouble(axEl, "manualAcc", target.ManualAcc), 0.05, 50.0);
                    target.ManualDec = Math.Clamp(GetDouble(axEl, "manualDec", target.ManualDec), 0.05, 50.0);
                    target.Backlash = Math.Clamp(GetDouble(axEl, "backlash", target.Backlash), -5.0, 5.0);
                    if (axEl.TryGetProperty("dirFlag", out var dfEl) && dfEl.TryGetInt32(out int df))
                        target.DirFlag = df >= 0 ? 1 : -1;
                    if (axEl.TryGetProperty("homeDir", out var hdEl) && hdEl.TryGetInt32(out int hd))
                        target.HomeDir = hd >= 0 ? 1 : -1;
                }
            }

            if (p.TryGetProperty("ports", out var portsEl) && portsEl.ValueKind == JsonValueKind.Object)
            {
                _activeProfile.Ports.StopPort = Math.Clamp(GetInt(portsEl, "stopPort", _activeProfile.Ports.StopPort), -1, 16);
                _activeProfile.Ports.CollisionAvoidancePort = Math.Clamp(GetInt(portsEl, "collisionAvoidancePort", _activeProfile.Ports.CollisionAvoidancePort), 0, 16);
                _activeProfile.Ports.AutoHeightPort = Math.Clamp(GetInt(portsEl, "autoHeightPort", _activeProfile.Ports.AutoHeightPort), 0, 16);
                _activeProfile.Ports.VacuumPumpPort = Math.Clamp(GetInt(portsEl, "vacuumPumpPort", _activeProfile.Ports.VacuumPumpPort), 0, 16);
                _activeProfile.Ports.BlowbackPort = Math.Clamp(GetInt(portsEl, "blowbackPort", _activeProfile.Ports.BlowbackPort), 0, 16);
                _activeProfile.Ports.EotPort = Math.Clamp(GetInt(portsEl, "eotPort", _activeProfile.Ports.EotPort), 0, 16);
                _activeProfile.Ports.PotPort = Math.Clamp(GetInt(portsEl, "potPort", _activeProfile.Ports.PotPort), 0, 16);
                _activeProfile.Ports.LaserPort = Math.Clamp(GetInt(portsEl, "laserPort", _activeProfile.Ports.LaserPort), 0, 16);
                _activeProfile.Ports.SpindlePort = Math.Clamp(GetInt(portsEl, "spindlePort", _activeProfile.Ports.SpindlePort), 0, 16);
                _activeProfile.Ports.PenPort = Math.Clamp(GetInt(portsEl, "penPort", _activeProfile.Ports.PenPort), 0, 16);
                _activeProfile.Ports.VCutPort = Math.Clamp(GetInt(portsEl, "vCutPort", _activeProfile.Ports.VCutPort), 0, 16);
                _activeProfile.Ports.TapeCutPort = Math.Clamp(GetInt(portsEl, "tapeCutPort", _activeProfile.Ports.TapeCutPort), 0, 16);
                _activeProfile.Ports.DustCoverPort = Math.Clamp(GetInt(portsEl, "dustCoverPort", _activeProfile.Ports.DustCoverPort), 0, 16);
                if (portsEl.TryGetProperty("vacuumZonesUseExtIo", out var extVacEl) &&
                    (extVacEl.ValueKind == JsonValueKind.True || extVacEl.ValueKind == JsonValueKind.False))
                {
                    _activeProfile.Ports.VacuumZonesUseExtIo = extVacEl.GetBoolean();
                }
                _activeProfile.Ports.VacuumExtModuleIndex = Math.Clamp(
                    GetInt(portsEl, "vacuumExtModuleIndex", _activeProfile.Ports.VacuumExtModuleIndex),
                    0,
                    7);
                if (portsEl.TryGetProperty("vacuumZonePorts", out var vzEl) && vzEl.ValueKind == JsonValueKind.Array)
                {
                    var updatedZones = new List<int>();
                    foreach (var item in vzEl.EnumerateArray())
                    {
                        if (item.TryGetInt32(out int portNum))
                            updatedZones.Add(Math.Clamp(portNum, 0, 32));
                    }
                    if (updatedZones.Count > 0)
                        _activeProfile.Ports.VacuumZonePorts = updatedZones;
                }
            }
        }

        SaveSystemOverridesFromProfile(_activeProfile);
        SaveSettings();
        _plan = ToolpathPlanner.Generate(_document, _activeProfile, _jobOptions.ApplyHeightMap);
        AppendLog(quickCreasingOnly
            ? $"Vinco ajustado: canelado={_activeProfile.CorrugationDirection}, Δ={_activeProfile.CreasingHeightStepMm:0.##} mm."
            : quickAkiOnly
                ? $"Coordenadas AKI actualizadas: X={_activeProfile.AutoToolHeightX:0.0} mm, Y={_activeProfile.AutoToolHeightY:0.0} mm."
                : $"Parâmetros de sistema e I/O guardados ({_activeProfile.Name}).");

        return new
        {
            profiles = _profiles.Select(MapProfileDto).ToList(),
            activeProfile = MapProfileDto(_activeProfile),
            plan = _plan,
            state = _controller.GetState()
        };
    }

    private object SaveToolHeightCalibration(JsonElement p)
    {
        int headIndex = Math.Clamp(GetInt(p, "headIndex", 0), 0, 2);
        EnsureCuttersAndOverrides(_activeProfile);
        var cutter = _activeProfile.Cutters.First(c => c.Index == headIndex);
        cutter.MaximalDepth = Math.Clamp(GetDouble(p, "maximalDepth", cutter.MaximalDepth), 0.0, 200.0);
        cutter.AutoHeightComp = Math.Clamp(GetDouble(p, "autoHeightComp", cutter.AutoHeightComp), -50.0, 50.0);

        _settings.CutterOverridesByProfile[_activeProfile.Id] = _activeProfile.Cutters.Select(c => c.Clone()).ToList();
        SaveSettings();
        AppendLog($"Calibração de altura T{headIndex + 1} guardada: Max={cutter.MaximalDepth:0.###} mm, CompAKI={cutter.AutoHeightComp:0.#####} mm.");
        return new { activeProfile = MapProfileDto(_activeProfile) };
    }

    private object SaveAAxisHomeOffset(JsonElement p)
    {
        int axisIndex = GetInt(p, "axisIndex", 3);
        EnsureCuttersAndOverrides(_activeProfile);
        var ax = _activeProfile.Axes.FirstOrDefault(a => a.Index == axisIndex)
                 ?? _activeProfile.Axes.FirstOrDefault(a => a.Index == 3);
        if (ax == null)
            throw new InvalidOperationException($"Eixo {axisIndex} não encontrado neste perfil.");

        ax.HomeOffset = Math.Clamp(GetDouble(p, "homeOffset", ax.HomeOffset), -360.0, 360.0);
        SaveSystemOverridesFromProfile(_activeProfile);
        SaveSettings();
        AppendLog($"Zero do eixo {ax.Name} guardado: HomeOffset={ax.HomeOffset:0.###}°.");
        return new { activeProfile = MapProfileDto(_activeProfile) };
    }

    private object SaveCameraOffsetCalibration(JsonElement p)
    {
        EnsureCuttersAndOverrides(_activeProfile);
        double offX = Math.Clamp(GetDouble(p, "offsetToLightX", _activeProfile.Camera.OffsetToLightX), -500.0, 500.0);
        double offY = Math.Clamp(GetDouble(p, "offsetToLightY", _activeProfile.Camera.OffsetToLightY), -500.0, 500.0);
        _activeProfile.Camera.OffsetToLightX = offX;
        _activeProfile.Camera.OffsetToLightY = offY;

        var camCutter = _activeProfile.Cutters.FirstOrDefault(c => c.Index == 3);
        if (camCutter != null)
        {
            camCutter.OffsetToLightX = offX;
            camCutter.OffsetToLightY = offY;
        }

        double mmPerPx = GetDouble(p, "mmPerPixel", 0.0);
        if (mmPerPx > 1e-5)
        {
            _activeProfile.Camera.ScaleA = mmPerPx;
            _activeProfile.Camera.ScaleB = mmPerPx;
            var camPrm = _camera.Parameters;
            camPrm.MmPerPixel = mmPerPx;
            _camera.UpdateParameters(camPrm);
            _settings.Camera = camPrm;
        }

        SaveSystemOverridesFromProfile(_activeProfile);
        SaveSettings();
        AppendLog($"Offset câmara↔laser guardado: X={offX:0.###} mm, Y={offY:0.###} mm.");
        return new { activeProfile = MapProfileDto(_activeProfile) };
    }

    private object SaveCutterOffsetCalibration(JsonElement p)
    {
        int headIndex = Math.Clamp(GetInt(p, "headIndex", 0), 0, 2);
        EnsureCuttersAndOverrides(_activeProfile);
        var cutter = _activeProfile.Cutters.First(c => c.Index == headIndex);
        cutter.OffsetToLightX = Math.Clamp(GetDouble(p, "offsetToLightX", cutter.OffsetToLightX), -500.0, 500.0);
        cutter.OffsetToLightY = Math.Clamp(GetDouble(p, "offsetToLightY", cutter.OffsetToLightY), -500.0, 500.0);

        _settings.CutterOverridesByProfile[_activeProfile.Id] = _activeProfile.Cutters.Select(c => c.Clone()).ToList();
        SaveSettings();
        AppendLog($"Offset da cabeça T{headIndex + 1} guardado: X={cutter.OffsetToLightX:0.###} mm, Y={cutter.OffsetToLightY:0.###} mm.");
        return new { activeProfile = MapProfileDto(_activeProfile) };
    }

    private object SaveVCutCalibration(JsonElement p)
    {
        int headIndex = Math.Clamp(GetInt(p, "headIndex", 2), 0, 2);
        EnsureCuttersAndOverrides(_activeProfile);
        var cutter = _activeProfile.Cutters.First(c => c.Index == headIndex);
        cutter.InclinedAngle = Math.Clamp(GetDouble(p, "inclinedAngle", cutter.InclinedAngle), 0.0, 60.0);
        cutter.EccentricX = Math.Clamp(GetDouble(p, "eccentricX", cutter.EccentricX), -50.0, 50.0);
        cutter.EccentricY = Math.Clamp(GetDouble(p, "eccentricY", cutter.EccentricY), -50.0, 50.0);
        _activeProfile.VCutSideCompensationMm = Math.Clamp(GetDouble(p, "vCutSideCompensationMm", _activeProfile.VCutSideCompensationMm), -20.0, 20.0);

        _settings.CutterOverridesByProfile[_activeProfile.Id] = _activeProfile.Cutters.Select(c => c.Clone()).ToList();
        SaveSystemOverridesFromProfile(_activeProfile);
        SaveSettings();
        AppendLog($"Parâmetros V-Cut T{headIndex + 1} guardados: Ângulo={cutter.InclinedAngle:0.#}°, ExcX={cutter.EccentricX:0.###}, ExcY={cutter.EccentricY:0.###}.");
        return new { activeProfile = MapProfileDto(_activeProfile) };
    }

    private object MarkCalibrationCompleted(JsonElement p)
    {
        if (_profiles.Count > 0 && !string.Equals(_activeProfile.Id, "__unconfigured__", StringComparison.OrdinalIgnoreCase))
        {
            if (!_settings.CalibratedProfiles.Any(id => string.Equals(id, _activeProfile.Id, StringComparison.OrdinalIgnoreCase)))
                _settings.CalibratedProfiles.Add(_activeProfile.Id);
            SaveSettings();
        }

        int calCount = GetInt(p, "calibratedCount", 0);
        int skipCount = GetInt(p, "skippedCount", 0);
        AppendLog($"Assistente de calibração concluído para {_activeProfile.Name} ({calCount} calibrado(s), {skipCount} de fábrica).");
        return new { calibrationCompleted = true };
    }

    private object CutTestCircle(JsonElement p)
    {
        var st = _controller.GetState();
        if (st.MonitorOnly)
            throw new InvalidOperationException("Modo Só Leitura activo — desactive em Controlo Manual para cortar círculo de teste.");
        if (_controller.Mode == ControllerMode.GtsHardware && !st.ServoEnabled)
            throw new InvalidOperationException("Active os servos antes de cortar o círculo de teste.");

        int headIndex = Math.Clamp(GetInt(p, "headIndex", 0), 0, 2);
        double diameterMm = Math.Clamp(GetDouble(p, "diameterMm", 6.0), 2.0, 40.0);
        EnsureCuttersAndOverrides(_activeProfile);
        var cutter = _activeProfile.Cutters.First(c => c.Index == headIndex);
        double cx = st.X > 15 ? st.X : 120.0;
        double cy = st.Y > 15 ? st.Y : 120.0;

        var testDoc = CalibrationMath.BuildTestCircleDocument(cx, cy, diameterMm, headIndex, cutter.CurrentTool);
        var testPlan = ToolpathPlanner.Generate(testDoc, _activeProfile, false);
        _ = Task.Run(() => _controller.ExecutePlanAsync(testPlan, new JobExecutionOptions { DryRun = false }, CancellationToken.None));
        AppendLog($"Círculo de calibração Ø{diameterMm:0.#} mm iniciado em ({cx:0.0}, {cy:0.0}) com T{headIndex + 1}.");
        return new { started = true, centerX = cx, centerY = cy, diameterMm };
    }

    private object GenerateVCutTest(JsonElement p)
    {
        int headIndex = Math.Clamp(GetInt(p, "headIndex", 2), 0, 2);
        double lengthMm = Math.Clamp(GetDouble(p, "lengthMm", 80.0), 10.0, 400.0);
        double spacingMm = Math.Clamp(GetDouble(p, "spacingMm", 6.0), 1.0, 40.0);
        var st = _controller.GetState();
        double ox = st.X > 10 ? st.X : 100.0;
        double oy = st.Y > 10 ? st.Y : 100.0;

        var vcutDoc = CalibrationMath.BuildVCutTestDocument(ox, oy, lengthMm, spacingMm, headIndex);
        TpsToolCatalog.SyncDocumentLayersWithProfile(vcutDoc, _activeProfile);
        _document = vcutDoc;
        _originalDocument = CloneDoc(_document);
        _preNestDocument = null;
        _plan = ToolpathPlanner.Generate(_document, _activeProfile, _jobOptions.ApplyHeightMap);
        AppendLog($"Padrão bidireccional V-Cut carregado em ({ox:0.0}, {oy:0.0}) · T{headIndex + 1}.");
        return new { document = _document, plan = _plan };
    }

    private HeightMapGrid EnsureHeightMapGrid(MachineProfile profile, bool isLocal)
    {
        var existing = isLocal ? profile.LocalHeightMap : profile.HeightMap;
        if (existing != null)
            return existing;

        int defCx = isLocal ? 5 : 10;
        int defCy = isLocal ? 5 : 10;
        double defSizeX = isLocal ? Math.Min(500.0, profile.TableWidthMm) : profile.TableWidthMm;
        double defSizeY = isLocal ? Math.Min(500.0, profile.TableHeightMm) : profile.TableHeightMm;
        var created = new HeightMapGrid
        {
            StartX = 0.0,
            StartY = 0.0,
            CountX = defCx,
            CountY = defCy,
            SizeX = defSizeX,
            SizeY = defSizeY,
            Enabled = false,
            DisplayOnBed = false,
            UseTemporaryLocalMap = isLocal,
            MeasureMode = 1,
            SensorPort = 15,
            ZValues = new double[defCx, defCy]
        };
        if (isLocal) profile.LocalHeightMap = created;
        else profile.HeightMap = created;
        return created;
    }

    private object ConfigureHeightMap(JsonElement p)
    {
        if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty("hasHeightMapSensor", out var hsEl))
        {
            _activeProfile.Features.HasHeightMapSensor = hsEl.ValueKind == JsonValueKind.True;
            SaveSystemOverridesFromProfile(_activeProfile);
        }

        bool isLocal = GetBool(p, "isLocal");
        var grid = EnsureHeightMapGrid(_activeProfile, isLocal);

        if (p.ValueKind == JsonValueKind.Object)
        {
            if (p.TryGetProperty("startX", out var sxEl) && sxEl.TryGetDouble(out double sx))
                grid.StartX = Math.Clamp(sx, 0.0, Math.Max(0.0, _activeProfile.TableWidthMm - 10.0));
            if (p.TryGetProperty("startY", out var syEl) && syEl.TryGetDouble(out double sy))
                grid.StartY = Math.Clamp(sy, 0.0, Math.Max(0.0, _activeProfile.TableHeightMm - 10.0));
            if (p.TryGetProperty("sizeX", out var wEl) && wEl.TryGetDouble(out double sizeX))
                grid.SizeX = Math.Clamp(sizeX, 10.0, Math.Max(10.0, _activeProfile.TableWidthMm - grid.StartX));
            if (p.TryGetProperty("sizeY", out var hEl) && hEl.TryGetDouble(out double sizeY))
                grid.SizeY = Math.Clamp(sizeY, 10.0, Math.Max(10.0, _activeProfile.TableHeightMm - grid.StartY));

            int newCx = p.TryGetProperty("countX", out var cxEl) && cxEl.TryGetInt32(out int cxVal) ? Math.Clamp(cxVal, 2, 50) : grid.CountX;
            int newCy = p.TryGetProperty("countY", out var cyEl) && cyEl.TryGetInt32(out int cyVal) ? Math.Clamp(cyVal, 2, 50) : grid.CountY;
            if (newCx != grid.CountX || newCy != grid.CountY)
            {
                grid.CountX = newCx;
                grid.CountY = newCy;
                grid.ZValues = new double[newCx, newCy];
                grid.ReferenceZ = 0.0;
            }

            if (p.TryGetProperty("measureMode", out var mmEl) && mmEl.TryGetInt32(out int mmVal))
                grid.MeasureMode = mmVal == 0 ? 0 : 1;
            if (p.TryGetProperty("sensorPort", out var spEl) && spEl.TryGetInt32(out int spVal))
                grid.SensorPort = Math.Clamp(spVal, 0, 32);
            if (p.TryGetProperty("referenceZ", out var rzEl) && rzEl.TryGetDouble(out double rzVal))
                grid.ReferenceZ = rzVal;
            if (p.TryGetProperty("displayOnBed", out var dbEl))
                grid.DisplayOnBed = dbEl.ValueKind == JsonValueKind.True;
            if (p.TryGetProperty("useTemporaryLocalMap", out var ulEl))
            {
                bool useLocal = ulEl.ValueKind == JsonValueKind.True;
                EnsureHeightMapGrid(_activeProfile, false).UseTemporaryLocalMap = useLocal;
                grid.UseTemporaryLocalMap = useLocal;
            }
            if (p.TryGetProperty("enabled", out var enEl))
            {
                bool en = enEl.ValueKind == JsonValueKind.True;
                grid.Enabled = en;
                _jobOptions.ApplyHeightMap = en && _activeProfile.Features.HasHeightMapSensor;
            }
        }

        TpsParametersParser.WriteHeightMap(_settingsStore.GetHeightMapFilePath(_activeProfile.Id, isLocal), grid);
        if (isLocal && _activeProfile.HeightMap != null)
            TpsParametersParser.WriteHeightMap(_settingsStore.GetHeightMapFilePath(_activeProfile.Id, false), _activeProfile.HeightMap);
        SaveSettings();

        _plan = ToolpathPlanner.Generate(_document, _activeProfile, _jobOptions.ApplyHeightMap);
        AppendLog($"Configuração HeightMap ({(isLocal ? "Regional" : "Mesa Completa")}) actualizada ({grid.CountX}×{grid.CountY} pts).");
        return new
        {
            profiles = _profiles.Select(MapProfileDto).ToList(),
            activeProfile = MapProfileDto(_activeProfile),
            plan = _plan,
            jobOptions = _jobOptions
        };
    }

    private async Task<object> ScanHeightMapAsync(JsonElement p)
    {
        if (!_activeProfile.Features.HasHeightMapSensor)
            throw new InvalidOperationException("Este modelo de máquina não está configurado com sensor de altura de mesa.");

        var st = _controller.GetState();
        if (st.MonitorOnly)
            throw new InvalidOperationException("Modo Só Leitura activo — desactive em Controlo Manual para executar o mapeamento da mesa.");
        if (_controller.Mode == ControllerMode.GtsHardware && !st.ServoEnabled)
            throw new InvalidOperationException("Active os servos antes de iniciar a leitura de altura da mesa.");

        bool isLocal = GetBool(p, "isLocal");
        var baseGrid = EnsureHeightMapGrid(_activeProfile, isLocal);
        var req = new HeightMapScanRequest
        {
            IsLocal = isLocal,
            StartX = GetDouble(p, "startX", baseGrid.StartX),
            StartY = GetDouble(p, "startY", baseGrid.StartY),
            SizeX = GetDouble(p, "sizeX", baseGrid.SizeX > 1 ? baseGrid.SizeX : _activeProfile.TableWidthMm),
            SizeY = GetDouble(p, "sizeY", baseGrid.SizeY > 1 ? baseGrid.SizeY : _activeProfile.TableHeightMm),
            CountX = Math.Clamp(GetInt(p, "countX", Math.Max(2, baseGrid.CountX)), 2, 50),
            CountY = Math.Clamp(GetInt(p, "countY", Math.Max(2, baseGrid.CountY)), 2, 50),
            MeasureMode = p.ValueKind == JsonValueKind.Object && p.TryGetProperty("measureMode", out var mmEl) && mmEl.TryGetInt32(out int mm) ? (mm == 0 ? 0 : 1) : baseGrid.MeasureMode,
            SensorPort = Math.Clamp(GetInt(p, "sensorPort", baseGrid.SensorPort > 0 ? baseGrid.SensorPort : 15), 0, 32),
            ActivateVacuum = p.ValueKind != JsonValueKind.Object || !p.TryGetProperty("activateVacuum", out var av) || av.ValueKind == JsonValueKind.True
        };

        var scanned = await _controller.ScanHeightMapAsync(req, EmitHeightMapProgress);
        if (scanned == null)
        {
            return new
            {
                completed = false,
                profiles = _profiles.Select(MapProfileDto).ToList(),
                activeProfile = MapProfileDto(_activeProfile),
                plan = _plan,
                jobOptions = _jobOptions
            };
        }

        scanned.Enabled = true;
        scanned.DisplayOnBed = true;
        scanned.UseTemporaryLocalMap = isLocal;
        if (isLocal)
        {
            _activeProfile.LocalHeightMap = scanned;
            EnsureHeightMapGrid(_activeProfile, false).UseTemporaryLocalMap = true;
            TpsParametersParser.WriteHeightMap(_settingsStore.GetHeightMapFilePath(_activeProfile.Id, false), _activeProfile.HeightMap!);
        }
        else
        {
            _activeProfile.HeightMap = scanned;
        }

        TpsParametersParser.WriteHeightMap(_settingsStore.GetHeightMapFilePath(_activeProfile.Id, isLocal), scanned);
        _jobOptions.ApplyHeightMap = true;
        _plan = ToolpathPlanner.Generate(_document, _activeProfile, _jobOptions.ApplyHeightMap);
        var stats = scanned.ComputeStats();
        AppendLog($"Leitura HeightMap ({(isLocal ? "Regional" : "Mesa")}) concluída: {stats.MeasuredCount} pts, desnível {stats.RangeMm:0.00} mm.");

        return new
        {
            completed = true,
            profiles = _profiles.Select(MapProfileDto).ToList(),
            activeProfile = MapProfileDto(_activeProfile),
            plan = _plan,
            jobOptions = _jobOptions
        };
    }

    private async Task<object> CancelHeightMapScanAsync()
    {
        await _controller.StopAsync();
        return new { cancelled = true };
    }

    private object ClearHeightMap(JsonElement p)
    {
        bool isLocal = GetBool(p, "isLocal");
        var grid = EnsureHeightMapGrid(_activeProfile, isLocal);
        grid.ZValues = new double[Math.Max(1, grid.CountX), Math.Max(1, grid.CountY)];
        grid.ReferenceZ = 0.0;
        grid.Enabled = false;
        if (isLocal && _activeProfile.HeightMap != null)
            _activeProfile.HeightMap.UseTemporaryLocalMap = false;

        TpsParametersParser.WriteHeightMap(_settingsStore.GetHeightMapFilePath(_activeProfile.Id, isLocal), grid);
        _jobOptions.ApplyHeightMap = _activeProfile.Features.HasHeightMapSensor && _activeProfile.HasActiveHeightMapData() &&
            ((_activeProfile.HeightMap?.Enabled ?? false) || (_activeProfile.LocalHeightMap?.Enabled ?? false));
        _plan = ToolpathPlanner.Generate(_document, _activeProfile, _jobOptions.ApplyHeightMap);
        AppendLog($"Mapa de alturas ({(isLocal ? "Regional" : "Mesa Completa")}) limpo.");

        return new
        {
            profiles = _profiles.Select(MapProfileDto).ToList(),
            activeProfile = MapProfileDto(_activeProfile),
            plan = _plan,
            jobOptions = _jobOptions
        };
    }

    private Task<object> ImportHeightMapOnUiAsync(JsonElement p)
    {
        bool isLocal = GetBool(p, "isLocal");
        var tcs = new TaskCompletionSource<object>();
        _ownerForm.BeginInvoke(() =>
        {
            try
            {
                using var dlg = new OpenFileDialog
                {
                    Title = isLocal ? "Importar LocalHeightMap.ini" : "Importar HeightMap.ini",
                    Filter = "Ficheiro HeightMap TPS (*.ini)|*.ini|Todos os ficheiros (*.*)|*.*",
                    FileName = isLocal ? "LocalHeightMap.ini" : "HeightMap.ini"
                };

                if (dlg.ShowDialog(_ownerForm) == DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.FileName))
                {
                    var imported = TpsParametersParser.ParseHeightMap(dlg.FileName);
                    imported.UseTemporaryLocalMap = isLocal;
                    if (isLocal) _activeProfile.LocalHeightMap = imported;
                    else _activeProfile.HeightMap = imported;

                    TpsParametersParser.WriteHeightMap(_settingsStore.GetHeightMapFilePath(_activeProfile.Id, isLocal), imported);
                    _plan = ToolpathPlanner.Generate(_document, _activeProfile, _jobOptions.ApplyHeightMap);
                    AppendLog($"Mapa de alturas importado de '{dlg.FileName}' ({imported.CountX}×{imported.CountY}).");
                    tcs.SetResult(new
                    {
                        imported = true,
                        profiles = _profiles.Select(MapProfileDto).ToList(),
                        activeProfile = MapProfileDto(_activeProfile),
                        plan = _plan
                    });
                }
                else
                {
                    tcs.SetResult(new { imported = false });
                }
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });
        return tcs.Task;
    }

    private Task<object> ExportHeightMapOnUiAsync(JsonElement p)
    {
        bool isLocal = GetBool(p, "isLocal");
        var grid = EnsureHeightMapGrid(_activeProfile, isLocal);
        var tcs = new TaskCompletionSource<object>();
        _ownerForm.BeginInvoke(() =>
        {
            try
            {
                using var dlg = new SaveFileDialog
                {
                    Title = isLocal ? "Exportar LocalHeightMap.ini" : "Exportar HeightMap.ini",
                    Filter = "Ficheiro HeightMap TPS (*.ini)|*.ini",
                    FileName = isLocal ? "LocalHeightMap.ini" : "HeightMap.ini",
                    DefaultExt = "ini"
                };

                if (dlg.ShowDialog(_ownerForm) == DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.FileName))
                {
                    TpsParametersParser.WriteHeightMap(dlg.FileName, grid);
                    AppendLog($"Mapa de alturas exportado para '{dlg.FileName}'.");
                    tcs.SetResult(new { exported = true, path = dlg.FileName });
                }
                else
                {
                    tcs.SetResult(new { exported = false });
                }
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });
        return tcs.Task;
    }

    private object UpdateToolHead(JsonElement p)
    {
        int headIndex = GetInt(p, "headIndex", 0);
        if (headIndex < 0 || headIndex > 2)
            throw new ArgumentOutOfRangeException(nameof(p), "Cabeça de ferramenta inválida (esperado 0..2).");

        EnsureCuttersAndOverrides(_activeProfile);
        var cutterEl = p.TryGetProperty("cutter", out var ce) ? ce : p;
        var target = _activeProfile.Cutters.FirstOrDefault(c => c.Index == headIndex) ?? _activeProfile.Cutters[headIndex];

        if (!_settings.ToolColorsByProfile.TryGetValue(_activeProfile.Id, out var savedColors))
        {
            savedColors = new Dictionary<int, string>();
            _settings.ToolColorsByProfile[_activeProfile.Id] = savedColors;
        }

        if (p.ValueKind == JsonValueKind.Object &&
            p.TryGetProperty("toolColors", out var tcEl) &&
            tcEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in tcEl.EnumerateObject())
            {
                if (int.TryParse(prop.Name, out int code) && code >= 0 && prop.Value.ValueKind == JsonValueKind.String)
                {
                    string? hex = prop.Value.GetString();
                    if (TpsToolCatalog.IsValidHexColor(hex))
                    {
                        string normalized = TpsToolCatalog.NormalizeHexColor(hex);
                        _activeProfile.ToolColors[code] = normalized;
                        savedColors[code] = normalized;
                    }
                }
            }
        }

        target.CurrentTool = GetInt(cutterEl, "currentTool", target.CurrentTool);
        target.CurrentToolIndex = GetInt(cutterEl, "currentToolIndex", target.CurrentToolIndex);
        string rawColor = GetStr(cutterEl, "colorHex");
        if (TpsToolCatalog.IsValidHexColor(rawColor))
        {
            string normalized = TpsToolCatalog.NormalizeHexColor(rawColor);
            if (target.CurrentTool >= 0)
            {
                _activeProfile.ToolColors[target.CurrentTool] = normalized;
                savedColors[target.CurrentTool] = normalized;
            }
        }
        if (cutterEl.ValueKind == JsonValueKind.Object && cutterEl.TryGetProperty("rotationEnabled", out var rotEl))
            target.RotationEnabled = rotEl.ValueKind == JsonValueKind.True;
        if (cutterEl.ValueKind == JsonValueKind.Object && cutterEl.TryGetProperty("active", out var actEl))
            target.Active = actEl.ValueKind == JsonValueKind.True;

        target.AngleWithX = GetDouble(cutterEl, "angleWithX", target.AngleWithX);
        target.UpCompensation = GetDouble(cutterEl, "upCompensation", target.UpCompensation);
        target.DownCompensation = GetDouble(cutterEl, "downCompensation", target.DownCompensation);
        target.CuttingSpeed = Math.Clamp(GetDouble(cutterEl, "cuttingSpeed", target.CuttingSpeed), 0.0, 1500.0);
        target.UpSpeed = Math.Clamp(GetDouble(cutterEl, "upSpeed", target.UpSpeed), 0.0, 500.0);
        target.DownSpeed = Math.Clamp(GetDouble(cutterEl, "downSpeed", target.DownSpeed), 0.0, 500.0);
        target.UpDownFastSpeed = Math.Clamp(GetDouble(cutterEl, "upDownFastSpeed", target.UpDownFastSpeed), 0.0, 500.0);
        target.CuttingAcc = Math.Clamp(GetDouble(cutterEl, "cuttingAcc", target.CuttingAcc), 0.0, 100.0);
        target.ToolUpDownAcc = Math.Clamp(GetDouble(cutterEl, "toolUpDownAcc", target.ToolUpDownAcc), 0.0, 100.0);
        target.MaximalDepth = Math.Clamp(GetDouble(cutterEl, "maximalDepth", target.MaximalDepth), 0.0, 200.0);
        target.SafeHeight = Math.Clamp(GetDouble(cutterEl, "safeHeight", target.SafeHeight), 0.0, 200.0);
        target.InclinedAngle = GetDouble(cutterEl, "inclinedAngle", target.InclinedAngle);
        target.XyAirSpeed = Math.Clamp(GetDouble(cutterEl, "xyAirSpeed", target.XyAirSpeed), 0.0, 500.0);
        target.AAxisAirSpeed = Math.Clamp(GetDouble(cutterEl, "aAxisAirSpeed", target.AAxisAirSpeed), 0.0, 5000.0);
        if (cutterEl.ValueKind == JsonValueKind.Object && cutterEl.TryGetProperty("punchAtCenter", out var punchEl))
            target.PunchAtCenter = punchEl.ValueKind == JsonValueKind.True;

        target.EccentricX = GetDouble(cutterEl, "eccentricX", target.EccentricX);
        target.EccentricY = GetDouble(cutterEl, "eccentricY", target.EccentricY);
        target.WaitTimeBeforeUpMs = Math.Clamp(GetDouble(cutterEl, "waitTimeBeforeUpMs", target.WaitTimeBeforeUpMs), 0.0, 10000.0);
        target.WaitTimeAfterUpMs = Math.Clamp(GetDouble(cutterEl, "waitTimeAfterUpMs", target.WaitTimeAfterUpMs), 0.0, 10000.0);
        target.WaitTimeBeforeDownMs = Math.Clamp(GetDouble(cutterEl, "waitTimeBeforeDownMs", target.WaitTimeBeforeDownMs), 0.0, 10000.0);
        target.WaitTimeAfterDownMs = Math.Clamp(GetDouble(cutterEl, "waitTimeAfterDownMs", target.WaitTimeAfterDownMs), 0.0, 10000.0);
        target.AutoHeightComp = GetDouble(cutterEl, "autoHeightComp", target.AutoHeightComp);
        target.OffsetToLightX = GetDouble(cutterEl, "offsetToLightX", target.OffsetToLightX);
        target.OffsetToLightY = GetDouble(cutterEl, "offsetToLightY", target.OffsetToLightY);
        target.SecondaryOffsetX = GetDouble(cutterEl, "secondaryOffsetX", target.SecondaryOffsetX);
        target.SecondaryOffsetY = GetDouble(cutterEl, "secondaryOffsetY", target.SecondaryOffsetY);
        if (cutterEl.ValueKind == JsonValueKind.Object && cutterEl.TryGetProperty("vCutRoundEnabled", out var vcutEl))
            target.VCutRoundEnabled = vcutEl.ValueKind == JsonValueKind.True;
        target.VCutRoundDepth = Math.Clamp(GetDouble(cutterEl, "vCutRoundDepth", target.VCutRoundDepth), 0.0, 100.0);
        target.DepthAdd = Math.Clamp(GetDouble(cutterEl, "depthAdd", target.DepthAdd), -20.0, 20.0);
        target.Sequence = Math.Clamp(GetInt(cutterEl, "sequence", target.Sequence), 1, 10);

        TpsToolCatalog.SyncProfileToolColors(_activeProfile);

        _settings.CutterOverridesByProfile[_activeProfile.Id] = _activeProfile.Cutters
            .Select(c => c.Clone())
            .ToList();
        SaveSettings();

        TpsToolCatalog.SyncDocumentLayersWithProfile(_document, _activeProfile);
        TpsToolCatalog.SyncDocumentLayersWithProfile(_originalDocument, _activeProfile);
        _plan = ToolpathPlanner.Generate(_document, _activeProfile, _jobOptions.ApplyHeightMap);
        AppendLog($"Parâmetros da ferramenta T{headIndex + 1} guardados ({_activeProfile.Name}).");
        return new
        {
            activeProfile = MapProfileDto(_activeProfile),
            document = _document,
            plan = _plan
        };
    }

    private object SetToolColor(JsonElement p)
    {
        int toolCode = GetInt(p, "toolCode", -1);
        string rawColor = GetStr(p, "colorHex");
        if (toolCode < 0)
            throw new ArgumentOutOfRangeException(nameof(p), "Código de ferramenta inválido.");
        if (!TpsToolCatalog.IsValidHexColor(rawColor))
            throw new ArgumentException("Cor hexadecimal inválida (esperado #RRGGBB).", nameof(p));

        EnsureCuttersAndOverrides(_activeProfile);
        string normalized = TpsToolCatalog.NormalizeHexColor(rawColor);

        if (!_settings.ToolColorsByProfile.TryGetValue(_activeProfile.Id, out var savedColors))
        {
            savedColors = new Dictionary<int, string>();
            _settings.ToolColorsByProfile[_activeProfile.Id] = savedColors;
        }

        _activeProfile.ToolColors[toolCode] = normalized;
        savedColors[toolCode] = normalized;

        TpsToolCatalog.SyncProfileToolColors(_activeProfile);
        _settings.CutterOverridesByProfile[_activeProfile.Id] = _activeProfile.Cutters
            .Select(c => c.Clone())
            .ToList();
        SaveSettings();

        TpsToolCatalog.SyncDocumentLayersWithProfile(_document, _activeProfile);
        TpsToolCatalog.SyncDocumentLayersWithProfile(_originalDocument, _activeProfile);
        _plan = ToolpathPlanner.Generate(_document, _activeProfile, _jobOptions.ApplyHeightMap);
        AppendLog($"Cor da ferramenta #{toolCode} alterada para {normalized}.");
        return new
        {
            activeProfile = MapProfileDto(_activeProfile),
            document = _document,
            plan = _plan
        };
    }

    private object StartLaserPreview()
    {
        var st = _controller.GetState();
        if (st.MonitorOnly)
            throw new InvalidOperationException("Modo Só Leitura activo — desactive para movimentar o ponteiro laser.");
        if (_controller.Mode == ControllerMode.GtsHardware && !st.ServoEnabled)
            throw new InvalidOperationException("Active os servos antes de iniciar a pré-visualização laser.");

        double minX = double.MaxValue;
        double minY = double.MaxValue;
        double maxX = double.MinValue;
        double maxY = double.MinValue;
        bool hasPoints = false;

        foreach (var layer in _document.Layers.Where(l => l.Visible && l.Operation != CutOperationType.Ignore))
        {
            foreach (var path in layer.Paths)
            {
                foreach (var pt in path.Points)
                {
                    hasPoints = true;
                    if (pt.X < minX) minX = pt.X;
                    if (pt.Y < minY) minY = pt.Y;
                    if (pt.X > maxX) maxX = pt.X;
                    if (pt.Y > maxY) maxY = pt.Y;
                }
            }
        }

        if (!hasPoints)
            throw new InvalidOperationException("Não existem linhas de corte activas para pré-visualizar com o laser.");

        AppendLog($"Pré-visualização Laser iniciada ({maxX - minX:0.0} × {maxY - minY:0.0} mm).");
        _ = Task.Run(() => _controller.RunLaserFramePreviewAsync(minX, minY, maxX, maxY, 120.0, CancellationToken.None));
        return new
        {
            started = true,
            minX,
            minY,
            maxX,
            maxY,
            widthMm = maxX - minX,
            heightMm = maxY - minY
        };
    }

    private bool StartJob(JsonElement p)
    {
        bool simulateOnly = p.ValueKind == JsonValueKind.Object &&
                            p.TryGetProperty("simulateOnly", out var so) &&
                            so.GetBoolean();

        if (_controller.Mode == ControllerMode.GtsHardware &&
            !simulateOnly &&
            IsProfileProductionReady(_activeProfile.Id) &&
            !_controller.GetState().IsHomed)
        {
            const string msg = "Reset obrigatório: faz primeiro o Reset de Todos os Eixos (Homing) antes de iniciar o corte na máquina real.";
            AppendLog($"Corte bloqueado (arranque sem Homing): {msg}");
            throw new InvalidOperationException(msg);
        }

        var opts = new JobExecutionOptions
        {
            DryRun = p.ValueKind == JsonValueKind.Object && p.TryGetProperty("dryRun", out var dr) ? dr.GetBoolean() : _jobOptions.DryRun,
            ApplyHeightMap = p.ValueKind == JsonValueKind.Object && p.TryGetProperty("applyHeightMap", out var hm) ? hm.GetBoolean() : _jobOptions.ApplyHeightMap,
            RepeatCount = p.ValueKind == JsonValueKind.Object ? GetInt(p, "repeatCount", _jobOptions.RepeatCount) : _jobOptions.RepeatCount,
            ConveyorAdvanceMm = p.ValueKind == JsonValueKind.Object ? GetDouble(p, "conveyorAdvanceMm", _jobOptions.ConveyorAdvanceMm) : _jobOptions.ConveyorAdvanceMm
        }.Normalize();

        _jobOptions = opts;
        _plan = ToolpathPlanner.Generate(_document, _activeProfile, opts.ApplyHeightMap);
        AppendLog($"Trabalho iniciado: DryRun={opts.DryRun}, HeightMap={opts.ApplyHeightMap}, Rep={opts.RepeatCount}.");
        _ = Task.Run(() => _controller.ExecutePlanAsync(_plan, opts, CancellationToken.None));
        return true;
    }

    private async Task<bool> HomeAxesAsync(JsonElement p)
    {
        string rawAxes = p.ValueKind == JsonValueKind.Object ? GetStr(p, "axes") : "";
        string scope = string.IsNullOrWhiteSpace(rawAxes) ? "ALL" : rawAxes.Trim().ToUpperInvariant();
        bool autoEnableServos = p.ValueKind == JsonValueKind.Object &&
                                p.TryGetProperty("autoEnableServos", out var aes) &&
                                aes.GetBoolean();

        if (autoEnableServos &&
            _controller.Mode == ControllerMode.GtsHardware &&
            IsProfileProductionReady(_activeProfile.Id))
        {
            var st = _controller.GetState();
            if (!st.MonitorOnly && !st.Io.EStopActive && !st.Io.CollisionTriggered && !st.ServoEnabled)
            {
                _controller.SetServoEnabled(true);
            }
        }

        bool ok = scope == "ALL"
            ? await _controller.HomeAllAsync()
            : await _controller.HomeAxesAsync(scope);
        AppendLog($"Reset/Homing ({scope}): {(ok ? "concluído" : "não executado")}.");
        return ok;
    }

    private bool HandleEStop()
    {
        _controller.EmergencyStop();
        AppendLog("E-STOP accionado pelo operador.");
        return true;
    }

    private async Task<bool> StopJobAsync()
    {
        await _controller.StopAsync();
        return true;
    }

    private static bool CallVoid(Action fn)
    {
        fn();
        return true;
    }

    private static object MapProfileDto(MachineProfile p) => new
    {
        p.Id,
        p.Name,
        p.ModelType,
        modelFamily = string.IsNullOrWhiteSpace(p.ModelFamily) ? TpsMachineCatalog.InferFamily(p.ModelType) : p.ModelFamily,
        p.IsCatalogPreset,
        p.IsAutoDetected,
        p.IsManagedLibraryProfile,
        p.SourceFolderPath,
        p.ConfigFingerprint,
        p.TpsMachineTypeCode,
        p.NestingDefaults,
        p.TableWidthMm,
        p.TableHeightMm,
        p.VacuumZonesX,
        p.VacuumZonesY,
        p.VacuumZonesIsManualOverride,
        p.OriginPosition,
        p.FactoryOriginPosition,
        p.OriginIsManualOverride,
        p.CutterMode,
        p.AutoToolHeightX,
        p.AutoToolHeightY,
        p.LargeAngleDeg,
        p.PublicAcc,
        p.CreasingHeightStepMm,
        p.CorrugationDirection,
        p.VCutSideCompensationMm,
        p.Features,
        p.Axes,
        p.Cutters,
        p.ToolColors,
        p.Ports,
        p.Materials,
        p.Camera,
        heightMapSummary = p.HeightMap == null
            ? null
            : new
            {
                p.HeightMap.Enabled,
                p.HeightMap.CountX,
                p.HeightMap.CountY,
                p.HeightMap.SizeX,
                p.HeightMap.SizeY
            },
        heightMap = MapHeightMapDto(p.HeightMap),
        localHeightMap = MapHeightMapDto(p.LocalHeightMap)
    };

    private static object? MapHeightMapDto(HeightMapGrid? g)
    {
        if (g == null) return null;
        var st = g.ComputeStats();
        return new
        {
            g.StartX,
            g.StartY,
            g.CountX,
            g.CountY,
            g.SizeX,
            g.SizeY,
            g.Enabled,
            g.DisplayOnBed,
            g.UseTemporaryLocalMap,
            g.MeasureMode,
            g.SensorPort,
            g.ReferenceZ,
            stats = new
            {
                st.HasData,
                st.MinZ,
                st.MaxZ,
                st.MeanZ,
                st.ReferenceZ,
                st.RangeMm,
                st.MeasuredCount
            },
            zGrid = g.ToJaggedArray()
        };
    }

    private static string GetStr(JsonElement p, string name)
        => p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out var v) ? v.GetString() ?? "" : "";

    private static int GetInt(JsonElement p, string name, int fallback = 0)
        => p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out var v) && v.TryGetInt32(out int i) ? i : fallback;

    private static double GetDouble(JsonElement p, string name, double fallback = 0.0)
        => p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out var v) && v.TryGetDouble(out double d) ? d : fallback;

    private static bool GetBool(JsonElement p, string name)
        => p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    public void Dispose()
    {
        _controller.StateChanged -= OnControllerStateChanged;
        _controller.Dispose();
        _camera.Dispose();
        _spindleController.Dispose();
    }
}
