using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using BladeFlow.Core.Commissioning;
using BladeFlow.Core.Models;
using BladeFlow.Core.Spindle;
using BladeFlow.Core.Updates;
using BladeFlow.Core.Vision;

namespace BladeFlow.Core.Config;

public sealed class CommissioningStepRecord
{
    public CommissioningStepStatus Status { get; set; } = CommissioningStepStatus.Pending;
    public string OperatorNote { get; set; } = string.Empty;
    public DateTimeOffset? VerifiedAtUtc { get; set; }
}

public sealed class ProfileCommissioningRecord
{
    public string ProfileId { get; set; } = string.Empty;
    public Dictionary<string, CommissioningStepRecord> Steps { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class CustomMachinePresetRecord
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string FamilyCode { get; set; } = "X9";
    public double TableWidthMm { get; set; } = 2500.0;
    public double TableHeightMm { get; set; } = 1600.0;
    public string? OriginPosition { get; set; }
}

public sealed class VacuumGridOverrideRecord
{
    public int Cols { get; set; } = 2;
    public int Rows { get; set; } = 2;
}

public sealed class SystemParamsOverrideRecord
{
    public double? AutoToolHeightX { get; set; }
    public double? AutoToolHeightY { get; set; }
    public double? LargeAngleDeg { get; set; }
    public double? PublicAcc { get; set; }
    public double? CreasingHeightStepMm { get; set; }
    public string? CorrugationDirection { get; set; }
    public double? VCutSideCompensationMm { get; set; }
    public double? CameraOffsetToLightX { get; set; }
    public double? CameraOffsetToLightY { get; set; }
    public double? CameraScaleA { get; set; }
    public double? CameraScaleB { get; set; }
    public List<AxisConfig>? Axes { get; set; }
    public PortMapping? Ports { get; set; }
    public bool? HasHeightMapSensor { get; set; }
}

public sealed class AppSettings
{
    public string? ActiveProfileId { get; set; }
    public List<string> ImportedTpsFolders { get; set; } = new();
    public List<string> NativeDllSearchFolders { get; set; } = new();
    public string? CustomMvCameraDllPath { get; set; }
    public bool TechnicianMode { get; set; } = false;
    public List<string> ProductionApprovedProfiles { get; set; } = new();
    public List<string> CalibratedProfiles { get; set; } = new();
    public List<CustomMachinePresetRecord> CustomMachinePresets { get; set; } = new();
    public List<string> HiddenAutoDetectedFolders { get; set; } = new();
    public Dictionary<string, string> ProfileNamesById { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, List<CutterHeadConfig>> CutterOverridesByProfile { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, Dictionary<int, string>> ToolColorsByProfile { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> OriginOverridesByProfile { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, VacuumGridOverrideRecord> VacuumGridOverridesByProfile { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, SystemParamsOverrideRecord> SystemOverridesByProfile { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool EStopActiveLow { get; set; } = true;
    public bool CollisionActiveLow { get; set; } = false;
    public bool OutputsActiveLow { get; set; } = true;
    public int PreferredSpeedLimitPercent { get; set; } = 10;
    public SpindleConfig Spindle { get; set; } = new();
    public CameraParameters? Camera { get; set; }
    public string UpdateRepoOwner { get; set; } = UpdateService.DefaultRepoOwner;
    public string UpdateRepoName { get; set; } = UpdateService.DefaultRepoName;
    public bool AutoCheckUpdates { get; set; } = true;
    public string? SkippedUpdateVersion { get; set; }
    public Dictionary<string, ProfileCommissioningRecord> CommissioningByProfile { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Persists user machine preferences and per-profile commissioning progress in LocalAppData JSON.
/// </summary>
public sealed class AppSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _filePath;

    public AppSettingsStore(string? filePath = null)
    {
        _filePath = string.IsNullOrWhiteSpace(filePath)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "BladeFlowCNC",
                "settings.json")
            : filePath;
    }

    public string FilePath => _filePath;

    public string GetHeightMapFilePath(string profileId, bool isLocal)
    {
        string baseDir = Path.GetDirectoryName(_filePath) ?? Environment.CurrentDirectory;
        string hmDir = Path.Combine(baseDir, "heightmaps");
        string safeId = string.Concat((profileId ?? "default").Select(ch =>
            char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' ? ch : '_'));
        return Path.Combine(hmDir, isLocal ? $"{safeId}_local.ini" : $"{safeId}.ini");
    }

    public string GetManagedLibraryRoot()
    {
        string baseDir = Path.GetDirectoryName(_filePath) ?? Environment.CurrentDirectory;
        return Path.Combine(baseDir, "MachineLibrary");
    }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(_filePath))
                return new AppSettings();

            string json = File.ReadAllText(_filePath);
            var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            if (loaded == null)
                return new AppSettings();

            loaded.ImportedTpsFolders ??= new List<string>();
            loaded.NativeDllSearchFolders ??= new List<string>();
            loaded.ProductionApprovedProfiles ??= new List<string>();
            loaded.CalibratedProfiles ??= new List<string>();
            loaded.CustomMachinePresets ??= new List<CustomMachinePresetRecord>();
            loaded.HiddenAutoDetectedFolders ??= new List<string>();
            loaded.ProfileNamesById ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            loaded.CutterOverridesByProfile ??= new Dictionary<string, List<CutterHeadConfig>>(StringComparer.OrdinalIgnoreCase);
            loaded.ToolColorsByProfile ??= new Dictionary<string, Dictionary<int, string>>(StringComparer.OrdinalIgnoreCase);
            loaded.OriginOverridesByProfile ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            loaded.VacuumGridOverridesByProfile ??= new Dictionary<string, VacuumGridOverrideRecord>(StringComparer.OrdinalIgnoreCase);
            loaded.SystemOverridesByProfile ??= new Dictionary<string, SystemParamsOverrideRecord>(StringComparer.OrdinalIgnoreCase);
            loaded.Spindle ??= new SpindleConfig();
            loaded.CommissioningByProfile ??= new Dictionary<string, ProfileCommissioningRecord>(StringComparer.OrdinalIgnoreCase);
            return loaded;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        string? dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        string json = JsonSerializer.Serialize(settings, JsonOptions);
        string tmpPath = Path.Combine(dir ?? ".", $"{Path.GetFileName(_filePath)}.{Guid.NewGuid():N}.tmp");
        File.WriteAllText(tmpPath, json);
        File.Move(tmpPath, _filePath, overwrite: true);
    }
}
