using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BladeFlow.Core.Config;
using BladeFlow.Core.Models;
using BladeFlow.Core.Spindle;

namespace BladeFlow.Core.Motion;

/// <summary>
/// Live Googoltech GTS-PCIe hardware controller (Phases 2 & 3).
/// Provides serialized gts.dll access, 20 Hz safety watchdog, monitor-only commissioning mode,
/// Look-Ahead coordinate interpolation, continuous tangential knife tracking, AKI height probe,
/// Modbus VFD spindle control, Dry-Run mode, and multi-sheet conveyor repetition.
/// </summary>
public sealed class GtsMotionController : IMotionController
{
    private readonly IGtsApi _gts;
    private readonly ISpindleController _spindle;
    private readonly object _hwLock = new();
    private readonly object _stateLock = new();

    private MachineProfile _profile = new();
    private HardwareSafetyOptions _options;
    private CancellationTokenSource? _watchdogCts;
    private Task? _watchdogTask;
    private CancellationTokenSource? _jobCts;
    private volatile bool _paused;
    private bool _extMdlOpened;
    private bool _wasFaultTripped;
    private Dictionary<short, ushort> _extMdlDefaultOutputs = new();
    private string? _extMdlInitError;
    private readonly ControllerState _state;

    public GtsMotionController(
        IGtsApi gtsApi,
        HardwareSafetyOptions? options = null,
        string? gtsDllPath = null,
        ISpindleController? spindleController = null)
    {
        _gts = gtsApi ?? throw new ArgumentNullException(nameof(gtsApi));
        _spindle = spindleController ?? new ModbusSpindleController();
        _options = (options ?? new HardwareSafetyOptions()).Normalize();
        _state = new ControllerState
        {
            Mode = ControllerMode.GtsHardware,
            RunState = MachineRunState.Disconnected,
            MonitorOnly = _options.MonitorOnly,
            SpeedLimitPercent = _options.SpeedLimitPercent,
            EStopActiveLow = _options.EStopActiveLow,
            OutputsActiveLow = _options.OutputsActiveLow,
            GtsDllPath = gtsDllPath,
            StatusMessage = "Placa GTS desligada"
        };
    }

    public ControllerMode Mode => ControllerMode.GtsHardware;
    public event Action<ControllerState>? StateChanged;

    public ControllerState GetState()
    {
        lock (_stateLock)
        {
            return new ControllerState
            {
                Mode = _state.Mode,
                RunState = _state.RunState,
                IsHomed = _state.IsHomed,
                ServoEnabled = _state.ServoEnabled,
                MonitorOnly = _state.MonitorOnly,
                SpeedLimitPercent = _state.SpeedLimitPercent,
                EStopActiveLow = _state.EStopActiveLow,
                OutputsActiveLow = _state.OutputsActiveLow,
                GtsDllPath = _state.GtsDllPath,
                CalibratedToolZ = _state.CalibratedToolZ,
                DryRunActive = _state.DryRunActive,
                LaserPreviewActive = _state.LaserPreviewActive,
                X = _state.X,
                Y = _state.Y,
                Z = _state.Z,
                Z2 = _state.Z2,
                Z3 = _state.Z3,
                AngleDeg = _state.AngleDeg,
                Angle2Deg = _state.Angle2Deg,
                Angle3Deg = _state.Angle3Deg,
                ConveyorPosMm = _state.ConveyorPosMm,
                WorkOriginX = _state.WorkOriginX,
                WorkOriginY = _state.WorkOriginY,
                ActiveSegmentIndex = _state.ActiveSegmentIndex,
                TotalSegments = _state.TotalSegments,
                JobProgress = _state.JobProgress,
                StatusMessage = _state.StatusMessage,
                Io = new DigitalIoSnapshot
                {
                    EStopActive = _state.Io.EStopActive,
                    CollisionTriggered = _state.Io.CollisionTriggered,
                    VacuumMasterOn = _state.Io.VacuumMasterOn,
                    VacuumZonesOn = (bool[])_state.Io.VacuumZonesOn.Clone(),
                    SpindleOn = _state.Io.SpindleOn,
                    SpindleRpm = _state.Io.SpindleRpm,
                    ConveyorMoving = _state.Io.ConveyorMoving,
                    PenDown = _state.Io.PenDown,
                    EotOn = _state.Io.EotOn,
                    LaserOn = _state.Io.LaserOn,
                    BlowbackOn = _state.Io.BlowbackOn,
                    ExtMdlOpened = _state.Io.ExtMdlOpened,
                    ExtMdlConfigFound = _state.Io.ExtMdlConfigFound,
                    ExtMdlActiveLow = _state.Io.ExtMdlActiveLow,
                    ExtMdlStatusDetail = _state.Io.ExtMdlStatusDetail,
                    RawDiMask = _state.Io.RawDiMask,
                    RawDoMask = _state.Io.RawDoMask,
                    LimitPosMask = _state.Io.LimitPosMask,
                    LimitNegMask = _state.Io.LimitNegMask,
                    HomeMask = _state.Io.HomeMask,
                    AlarmMask = _state.Io.AlarmMask,
                    AxisStatusMasks = (int[])_state.Io.AxisStatusMasks.Clone()
                }
            };
        }
    }

    public Task<bool> ConnectAsync(MachineProfile profile)
    {
        _profile = profile ?? throw new ArgumentNullException(nameof(profile));

        lock (_hwLock)
        {
            short rc = _gts.SetCardNo(_options.CardNumber);
            if (rc != 0)
            {
                SetStatus(MachineRunState.Alarm, $"Falha ao seleccionar placa GTS ({rc})");
                return Task.FromResult(false);
            }

            rc = _gts.Open(0, 1);
            if (rc != 0)
            {
                SetStatus(MachineRunState.Disconnected, $"Não foi possível abrir a placa GTS (código {rc})");
                return Task.FromResult(false);
            }

            rc = _gts.Reset();
            if (rc != 0)
            {
                _gts.Close();
                SetStatus(MachineRunState.Alarm, $"Falha no reset da placa GTS (código {rc})");
                return Task.FromResult(false);
            }

            bool extCfgFound = false;
            string extDetail = "tps_extmdl.cfg ausente na pasta da máquina";
            if (!string.IsNullOrWhiteSpace(profile.SourceFolderPath))
            {
                string cfgPath = Path.Combine(profile.SourceFolderPath, "TPSTechEightAxis.cfg");
                if (File.Exists(cfgPath))
                {
                    rc = _gts.LoadConfig(cfgPath);
                    if (rc != 0)
                    {
                        _gts.Close();
                        SetStatus(MachineRunState.Alarm, $"Erro ao carregar TPSTechEightAxis.cfg (código {rc})");
                        return Task.FromResult(false);
                    }
                }

                string extCfgPath = Path.Combine(profile.SourceFolderPath, "tps_extmdl.cfg");
                if (!File.Exists(extCfgPath))
                    extCfgPath = Path.Combine(profile.SourceFolderPath, "ExtModule.cfg");

                _extMdlDefaultOutputs.Clear();
                _extMdlInitError = null;
                _extMdlOpened = false;

                if (File.Exists(extCfgPath))
                {
                    extCfgFound = true;
                    _extMdlDefaultOutputs = TpsParametersParser.ParseExtMdlDefaultOutputs(extCfgPath);
                    short extOpenRc = _gts.OpenExtMdl("gts.dll");
                    if (extOpenRc != 0 && !string.IsNullOrWhiteSpace(_state.GtsDllPath))
                        extOpenRc = _gts.OpenExtMdl(_state.GtsDllPath);

                    if (extOpenRc == 0)
                    {
                        short extLoadRc = _gts.LoadExtConfig(extCfgPath);
                        if (extLoadRc == 0)
                        {
                            _extMdlOpened = true;
                            extDetail = $"{Path.GetFileName(extCfgPath)} carregado";
                        }
                        else
                        {
                            _extMdlInitError = $"GT_LoadExtConfig falhou (código {extLoadRc})";
                            extDetail = _extMdlInitError;
                        }
                    }
                    else
                    {
                        _extMdlInitError = $"GT_OpenExtMdl falhou (código {extOpenRc})";
                        extDetail = _extMdlInitError;
                    }
                }
            }
            else
            {
                _extMdlDefaultOutputs.Clear();
                _extMdlInitError = null;
                _extMdlOpened = false;
            }

            _gts.ClrSts(1, 8);
            _wasFaultTripped = false;

            short vacMod = (short)Math.Clamp(profile.Ports.VacuumExtModuleIndex, 0, 7);
            bool extActiveLow = _extMdlDefaultOutputs.TryGetValue(vacMod, out ushort defMask)
                ? defMask != 0
                : _options.OutputsActiveLow;

            lock (_stateLock)
            {
                _state.Io.ExtMdlConfigFound = extCfgFound;
                _state.Io.ExtMdlOpened = _extMdlOpened;
                _state.Io.ExtMdlActiveLow = extActiveLow;
                _state.Io.ExtMdlStatusDetail = extDetail;
            }
        }

        lock (_stateLock)
        {
            int zoneCount = Math.Clamp(Math.Max(1, profile.VacuumZonesX) * Math.Max(1, profile.VacuumZonesY), 1, 32);
            _state.Io.VacuumZonesOn = new bool[zoneCount];
            _state.RunState = MachineRunState.Idle;
            _state.ServoEnabled = false;
            _state.MonitorOnly = _options.MonitorOnly;
            _state.SpeedLimitPercent = _options.SpeedLimitPercent;
            _state.EStopActiveLow = _options.EStopActiveLow;
            _state.OutputsActiveLow = _options.OutputsActiveLow;
            _state.StatusMessage = _options.MonitorOnly
                ? $"GTS ligada em modo Só Leitura ({profile.Name})"
                : $"GTS ligada ({profile.Name}) — Servos desligados";
        }

        PollHardwareOnce();
        StartWatchdog();
        Notify();
        return Task.FromResult(true);
    }

    public async Task DisconnectAsync()
    {
        _jobCts?.Cancel();
        await StopWatchdogAsync();
        await _spindle.StopAsync();

        lock (_hwLock)
        {
            _gts.Stop(0xFF, 0xFF);
            TurnOffCriticalOutputsLocked();
            for (short ax = 1; ax <= 8; ax++)
                _gts.AxisOff(ax);
            if (_extMdlOpened)
            {
                _gts.CloseExtMdl();
                _extMdlOpened = false;
            }
            _gts.Close();
        }

        lock (_stateLock)
        {
            _state.RunState = MachineRunState.Disconnected;
            _state.ServoEnabled = false;
            _state.IsHomed = false;
            _state.DryRunActive = false;
            _state.LaserPreviewActive = false;
            _state.Io.VacuumMasterOn = false;
            _state.Io.SpindleOn = false;
            _state.Io.PenDown = false;
            _state.Io.EotOn = false;
            _state.Io.LaserOn = false;
            _state.Io.ExtMdlOpened = false;
            _state.StatusMessage = "Placa GTS desligada com segurança";
        }
        Notify();
    }

    public bool SetServoEnabled(bool enabled)
    {
        lock (_stateLock)
        {
            if (_state.RunState == MachineRunState.Disconnected) return false;
            if (enabled && (_state.MonitorOnly || _state.Io.EStopActive || _state.Io.CollisionTriggered))
            {
                _state.StatusMessage = _state.MonitorOnly
                    ? "Desactive o modo Só Leitura antes de ligar os servos"
                    : "Impossível ligar servos com E-Stop ou alarme activo";
                Notify();
                return false;
            }
        }

        lock (_hwLock)
        {
            if (enabled)
            {
                _gts.ClrSts(1, 8);
                for (short ax = 1; ax <= 4; ax++)
                {
                    short rc = _gts.AxisOn(ax);
                    if (rc != 0)
                    {
                        for (short rollback = 1; rollback < ax; rollback++)
                            _gts.AxisOff(rollback);
                        SetStatus(MachineRunState.Alarm, $"Falha ao ligar servo do eixo {ax} (código {rc})");
                        return false;
                    }
                }
                for (short ax = 5; ax <= 8; ax++)
                {
                    _gts.AxisOn(ax);
                }
            }
            else
            {
                _gts.Stop(0xFF, 0xFF);
                for (short ax = 1; ax <= 8; ax++)
                    _gts.AxisOff(ax);
            }
        }

        lock (_stateLock)
        {
            _state.ServoEnabled = enabled;
            if (enabled && _state.RunState == MachineRunState.Alarm && !_state.Io.EStopActive && !_state.Io.CollisionTriggered)
                _state.RunState = MachineRunState.Idle;
            _state.StatusMessage = enabled
                ? $"Servos GTS activos (limite velocidade {_options.SpeedLimitPercent}%)"
                : "Servos GTS desligados";
        }
        Notify();
        return true;
    }

    public void UpdateSafetyOptions(HardwareSafetyOptions options)
    {
        _options = options.Normalize();
        if (_options.MonitorOnly)
        {
            _jobCts?.Cancel();
            lock (_hwLock)
            {
                _gts.Stop(0xFF, 0xFF);
                for (short ax = 1; ax <= 8; ax++)
                    _gts.AxisOff(ax);
            }
        }

        lock (_stateLock)
        {
            _state.MonitorOnly = _options.MonitorOnly;
            _state.SpeedLimitPercent = _options.SpeedLimitPercent;
            _state.EStopActiveLow = _options.EStopActiveLow;
            _state.OutputsActiveLow = _options.OutputsActiveLow;
            if (_options.MonitorOnly) _state.ServoEnabled = false;
        }
        Notify();
    }

    public void PollHardwareOnce()
    {
        int di = 0, gpo = 0, lPos = 0, lNeg = 0, home = 0, alarm = 0;
        var axisSts = new int[8];
        var axisPos = new double[8];

        lock (_hwLock)
        {
            if (GetRunStateUnsafe() == MachineRunState.Disconnected) return;

            _gts.GetDi(GtsNativeBridge.MC_GPI, out di);
            _gts.GetDo(GtsNativeBridge.MC_GPO, out gpo);
            _gts.GetDi(GtsNativeBridge.MC_LIMIT_POSITIVE, out lPos);
            _gts.GetDi(GtsNativeBridge.MC_LIMIT_NEGATIVE, out lNeg);
            _gts.GetDi(GtsNativeBridge.MC_HOME, out home);
            _gts.GetDi(GtsNativeBridge.MC_ALARM, out alarm);

            for (short ax = 1; ax <= 8; ax++)
            {
                _gts.GetSts(ax, out axisSts[ax - 1]);
                _gts.GetPrfPos(ax, out axisPos[ax - 1]);
            }
        }

        bool eStop = IsInputActive(di, _profile.Ports.StopPort, _options.EStopActiveLow);
        bool collision = IsInputActive(di, _profile.Ports.CollisionAvoidancePort, _options.CollisionActiveLow);
        int alarmAxisIdx = -1;
        for (int a = 0; a < 4; a++)
        {
            if ((axisSts[a] & GtsNativeBridge.STS_ALARM) != 0)
            {
                alarmAxisIdx = a;
                break;
            }
        }
        bool anyServoAlarm = alarmAxisIdx >= 0;
        bool faultNow = eStop || collision || anyServoAlarm;

        if (faultNow && (eStop || !_wasFaultTripped))
        {
            _jobCts?.Cancel();
            _ = _spindle.StopAsync();
            lock (_hwLock)
            {
                _gts.Stop(0xFF, 0xFF);
                TurnOffCriticalOutputsLocked();
                if (eStop)
                {
                    for (short ax = 1; ax <= 8; ax++)
                        _gts.AxisOff(ax);
                }
            }
        }
        _wasFaultTripped = faultNow;

        lock (_stateLock)
        {
            _state.X = PulsesToMm(0, axisPos[0]);
            _state.Y = PulsesToMm(1, axisPos[1]);
            _state.Z = PulsesToMm(2, axisPos[2]);
            _state.AngleDeg = PulsesToMm(3, axisPos[3]);
            _state.Z2 = PulsesToMm(4, axisPos[4]);
            _state.Angle2Deg = PulsesToMm(5, axisPos[5]);
            _state.Z3 = PulsesToMm(6, axisPos[6]);
            _state.Angle3Deg = PulsesToMm(7, axisPos[7]);
            _state.ConveyorPosMm = IsSecondaryZAxisConfigured(6) ? 0.0 : PulsesToMm(7, axisPos[7]);

            _state.Io.RawDiMask = di;
            _state.Io.RawDoMask = gpo;
            _state.Io.LimitPosMask = lPos;
            _state.Io.LimitNegMask = lNeg;
            _state.Io.HomeMask = home;
            _state.Io.AlarmMask = alarm;
            _state.Io.AxisStatusMasks = axisSts;
            _state.Io.EStopActive = eStop;
            _state.Io.CollisionTriggered = collision;

            if (eStop)
            {
                _state.RunState = MachineRunState.EmergencyStop;
                _state.ServoEnabled = false;
                _state.DryRunActive = false;
                _state.Io.VacuumMasterOn = false;
                _state.Io.SpindleOn = false;
                _state.Io.PenDown = false;
                _state.Io.EotOn = false;
                _state.Io.BlowbackOn = false;
                _state.StatusMessage = "PARAGEM DE EMERGÊNCIA ACTIVA (DI)";
            }
            else if (collision)
            {
                _state.RunState = MachineRunState.Alarm;
                _state.Io.VacuumMasterOn = false;
                _state.Io.SpindleOn = false;
                _state.Io.EotOn = false;
                _state.Io.BlowbackOn = false;
                _state.StatusMessage = "ALARME: Sensor anticolisão activado";
            }
            else if (anyServoAlarm)
            {
                _state.RunState = MachineRunState.Alarm;
                _state.StatusMessage = $"ALARME: Falha no driver servo (Eixo {alarmAxisIdx + 1} · Sts=0x{axisSts[alarmAxisIdx]:X4})";
            }
        }
        Notify();
    }

    public Task<bool> HomeAllAsync(CancellationToken ct = default)
        => HomeAxesAsync("ALL", ct);

    public async Task<bool> HomeAxesAsync(string scope, CancellationToken ct = default)
    {
        if (!CanMoveHardware(out var reason))
        {
            SetStatus(GetRunStateUnsafe(), reason);
            return false;
        }

        string norm = string.IsNullOrWhiteSpace(scope) ? "ALL" : scope.Trim().ToUpperInvariant();
        if (norm is not ("XY" or "Z" or "ZA" or "ALL"))
            norm = "ALL";

        var activeZ = GetActiveZAxes();
        var activeA = GetActiveAAxes();
        short[] safeOrder = norm switch
        {
            "XY" => activeZ.Concat(new short[] { 1, 2 }).ToArray(),
            "Z" => activeZ,
            "ZA" => activeZ.Concat(activeA).ToArray(),
            _ => activeZ.Concat(new short[] { 1, 2 }).Concat(activeA).ToArray()
        };

        string startMsg = norm switch
        {
            "XY" => "Reset XY seguro: a recolher cabeças Z primeiro...",
            "Z" => "A executar Reset dos eixos Z activos...",
            "ZA" => "A executar Reset dos eixos Z e A activos...",
            _ => "Homing seguro: a recolher cabeças Z primeiro..."
        };

        string doneMsg = norm switch
        {
            "XY" => "Reset XY concluído (Z seguro → X → Y)",
            "Z" => "Reset Z concluído",
            "ZA" => "Reset Z/A concluído (Z → A)",
            _ => "Homing GTS concluído (Z → X → Y → A)"
        };

        lock (_stateLock)
        {
            _state.RunState = MachineRunState.Homing;
            _state.StatusMessage = startMsg;
        }
        Notify();

        foreach (short ax in safeOrder)
        {
            if (ct.IsCancellationRequested || IsSafetyTripped())
            {
                await StopAsync();
                return false;
            }

            if (!await HomeSingleAxisAsync(ax, ct))
            {
                string detail;
                lock (_stateLock) detail = _state.StatusMessage;
                string errMsg = detail.Contains("GoHome", StringComparison.OrdinalIgnoreCase) ||
                                detail.Contains("HomeError", StringComparison.OrdinalIgnoreCase)
                    ? detail
                    : $"Falha no homing do eixo {ax}";
                SetStatus(MachineRunState.Alarm, errMsg);
                return false;
            }
        }

        lock (_stateLock)
        {
            if (norm is "XY" or "ALL")
                _state.IsHomed = true;
            _state.RunState = MachineRunState.Idle;
            _state.StatusMessage = doneMsg;
        }
        PollHardwareOnce();
        return true;
    }

    private async Task<bool> HomeSingleAxisAsync(short axisNum, CancellationToken ct)
    {
        var cfg = GetAxisConfig(axisNum - 1);
        double pulseStep = cfg.PulseStep > 0 ? cfg.PulseStep : 100.0;
        double speedFactor = _options.SpeedLimitPercent / 100.0;
        double velPulsesPerMs = Math.Max(0.1, (Math.Max(1.0, cfg.HomingSpeed) * speedFactor * pulseStep) / 1000.0);

        lock (_hwLock)
        {
            _gts.HomeInit();
            _gts.ClrSts(axisNum, 1);
            _gts.GetHomePrm(axisNum, out var prm);
            if (prm.Mode == 0)
                prm.Mode = axisNum <= 2 ? (short)11 : (short)20; // 11=HOME_MODE_LIMIT_HOME, 20=HOME_MODE_HOME
            prm.MoveDir = (short)(cfg.HomeDir >= 0 ? 1 : -1);
            prm.Edge = 0;
            prm.VelHigh = velPulsesPerMs;
            prm.VelLow = Math.Max(0.05, velPulsesPerMs * 0.25);
            prm.Acc = Math.Max(0.1, cfg.ManualAcc > 0 ? cfg.ManualAcc : 0.5);
            prm.Dec = Math.Max(0.1, cfg.ManualDec > 0 ? cfg.ManualDec : 0.5);
            if (prm.EscapeStep == 0)
                prm.EscapeStep = 500;
            short goRc = _gts.GoHome(axisNum, ref prm);
            if (goRc != 0)
            {
                lock (_stateLock) _state.StatusMessage = $"Falha GT_GoHome eixo {axisNum} (código {goRc}, Mode={prm.Mode})";
                return false;
            }
        }

        for (int attempt = 0; attempt < 400; attempt++)
        {
            if (ct.IsCancellationRequested || IsSafetyTripped())
            {
                lock (_hwLock) _gts.Stop(1 << (axisNum - 1), 1 << (axisNum - 1));
                return false;
            }

            GtsNativeBridge.THomeStatus hs;
            lock (_hwLock)
            {
                _gts.GetHomeStatus(axisNum, out hs);
            }

            if (hs.Error != 0)
            {
                lock (_stateLock) _state.StatusMessage = $"Erro Homing eixo {axisNum} (HomeError={hs.Error}, Stage={hs.Stage})";
                return false;
            }
            if (hs.Run == 0)
            {
                lock (_hwLock) _gts.ZeroPos(axisNum, 1);
                return true;
            }

            await Task.Delay(25, ct);
        }

        return false;
    }

    public async Task<bool> JogAsync(string axis, double deltaMm, double speedMmPerSec, CancellationToken ct = default)
    {
        if (!CanMoveHardware(out var reason))
        {
            SetStatus(GetRunStateUnsafe(), reason);
            return false;
        }

        short axisNum = axis.ToUpperInvariant() switch
        {
            "X" => 1,
            "Y" => 2,
            "Z" or "Z1" => 3,
            "A" or "A1" => 4,
            "Z2" => 5,
            "A2" => 6,
            "Z3" => 7,
            "A3" => 8,
            "CONVEYOR" => 8,
            _ => 0
        };
        if (axisNum == 0) return false;

        var st = GetState();
        double currentMm = axisNum switch
        {
            1 => st.X,
            2 => st.Y,
            3 => st.Z,
            4 => st.AngleDeg,
            5 => st.Z2,
            6 => st.Angle2Deg,
            7 => st.Z3,
            8 => IsSecondaryZAxisConfigured(6) ? st.Angle3Deg : st.ConveyorPosMm,
            _ => 0
        };

        double targetMm = ClampAxisTarget(axisNum, currentMm + deltaMm);
        bool ok = ExecuteTrapMove(axisNum, targetMm, speedMmPerSec);
        if (ok)
        {
            await WaitForAxisDoneAsync(axisNum, ct);
            PollHardwareOnce();
            SetStatus(GetRunStateUnsafe(), $"Jog GTS {axis.ToUpperInvariant()} → {targetMm:0.0}");
        }
        return ok;
    }

    public async Task<bool> MoveToAsync(double x, double y, double z, double speedMmPerSec, CancellationToken ct = default)
    {
        if (!CanMoveHardware(out var reason))
        {
            SetStatus(GetRunStateUnsafe(), reason);
            return false;
        }

        double tx = ClampAxisTarget(1, x);
        double ty = ClampAxisTarget(2, y);
        double tz = ClampAxisTarget(3, z);

        bool ok = ExecuteTrapMove(3, tz, speedMmPerSec)
               && ExecuteTrapMove(1, tx, speedMmPerSec)
               && ExecuteTrapMove(2, ty, speedMmPerSec);
        if (ok)
        {
            await WaitForAxisDoneAsync(1, ct);
            await WaitForAxisDoneAsync(2, ct);
            await WaitForAxisDoneAsync(3, ct);
            PollHardwareOnce();
        }
        return ok;
    }

    public Task SetWorkOriginHereAsync()
    {
        PollHardwareOnce();
        lock (_stateLock)
        {
            _state.WorkOriginX = _state.X;
            _state.WorkOriginY = _state.Y;
            _state.StatusMessage = $"Origem de trabalho definida em ({_state.WorkOriginX:0.0}, {_state.WorkOriginY:0.0})";
        }
        Notify();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Automatic Tool Height Initialization (AKI): moves to sensor XY, probes downward slowly until DI contact,
    /// records CalibratedToolZ, and retracts Z safely to +10 mm.
    /// </summary>
    public async Task<bool> MeasureToolHeightAsync(int headIndex = 0)
    {
        if (!CanMoveHardware(out var reason))
        {
            SetStatus(GetRunStateUnsafe(), reason);
            return false;
        }

        int probePort = _profile.Ports.AutoHeightPort;
        if (probePort <= 0)
        {
            SetStatus(GetRunStateUnsafe(), "Porta AKI não configurada em EightAxis.ini (m_iHeightPort)");
            return false;
        }

        short zAxisNum = headIndex switch
        {
            1 => 5,
            2 => 7,
            _ => 3
        };
        int zBit = 1 << (zAxisNum - 1);

        lock (_stateLock)
        {
            _state.StatusMessage = $"AKI T{headIndex + 1}: a deslocar para ({_profile.AutoToolHeightX:0.0}, {_profile.AutoToolHeightY:0.0})...";
        }
        Notify();

        foreach (short zAx in GetActiveZAxes())
        {
            if (!ExecuteTrapMove(zAx, 10.0, 10.0)) return false;
        }
        foreach (short zAx in GetActiveZAxes())
        {
            await WaitForAxisDoneAsync(zAx, CancellationToken.None);
        }

        double probeX = ClampAxisTarget(1, _profile.AutoToolHeightX);
        double probeY = ClampAxisTarget(2, _profile.AutoToolHeightY);
        if (!ExecuteTrapMove(1, probeX, 40.0) || !ExecuteTrapMove(2, probeY, 40.0)) return false;
        await WaitForAxisDoneAsync(1, CancellationToken.None);
        await WaitForAxisDoneAsync(2, CancellationToken.None);

        double zCursor = 10.0;
        bool triggered = false;
        while (zCursor >= -40.0 && !IsSafetyTripped())
        {
            zCursor -= 0.5;
            if (!ExecuteTrapMove(zAxisNum, zCursor, 4.0)) break;
            await WaitForAxisDoneAsync(zAxisNum, CancellationToken.None);

            int di;
            lock (_hwLock) _gts.GetDi(GtsNativeBridge.MC_GPI, out di);
            if (IsInputActive(di, probePort, _options.EStopActiveLow))
            {
                lock (_hwLock) _gts.Stop(zBit, zBit);
                triggered = true;
                break;
            }
        }

        ExecuteTrapMove(zAxisNum, 10.0, 10.0);
        await WaitForAxisDoneAsync(zAxisNum, CancellationToken.None);
        PollHardwareOnce();

        if (!triggered)
        {
            SetStatus(MachineRunState.Idle, $"AKI T{headIndex + 1}: sensor de altura não detectado até -40 mm");
            return false;
        }

        lock (_stateLock)
        {
            _state.CalibratedToolZ = zCursor;
            _state.StatusMessage = $"Altura T{headIndex + 1} calibrada (AKI Z = {zCursor:0.00} mm)";
        }
        Notify();
        return true;
    }

    public async Task<HeightMapGrid?> ScanHeightMapAsync(
        HeightMapScanRequest request,
        Action<HeightMapScanProgress>? onProgress = null,
        CancellationToken cancellationToken = default)
    {
        if (!CanMoveHardware(out var reason))
        {
            SetStatus(GetRunStateUnsafe(), reason);
            return null;
        }

        if (request.MeasureMode == 0 && _profile.Ports.AutoHeightPort <= 0 && request.SensorPort <= 0)
        {
            SetStatus(GetRunStateUnsafe(), "Porta da sonda de altura não configurada.");
            return null;
        }

        if (request.MeasureMode == 1 && request.SensorPort <= 0)
        {
            SetStatus(GetRunStateUnsafe(), "Porta COM do sensor laser de altura não configurada.");
            return null;
        }

        _jobCts?.Cancel();
        _jobCts?.Dispose();
        _jobCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var linkedCt = _jobCts.Token;

        double maxW = _profile.TableWidthMm > 0 ? _profile.TableWidthMm : 2500.0;
        double maxH = _profile.TableHeightMm > 0 ? _profile.TableHeightMm : 1600.0;
        int cx = Math.Clamp(request.CountX, 2, 50);
        int cy = Math.Clamp(request.CountY, 2, 50);
        double startX = Math.Clamp(request.StartX, 0.0, Math.Max(0.0, maxW - 10.0));
        double startY = Math.Clamp(request.StartY, 0.0, Math.Max(0.0, maxH - 10.0));
        double sizeX = Math.Clamp(request.SizeX > 1.0 ? request.SizeX : maxW, 10.0, maxW - startX);
        double sizeY = Math.Clamp(request.SizeY > 1.0 ? request.SizeY : maxH, 10.0, maxH - startY);
        int totalPoints = cx * cy;

        bool prevVacuum;
        lock (_stateLock)
        {
            prevVacuum = _state.Io.VacuumMasterOn;
            _paused = false;
            _state.RunState = MachineRunState.Running;
            _state.JobProgress = 0.0;
            _state.StatusMessage = request.IsLocal
                ? $"A mapear área regional ({cx}×{cy} pts)..."
                : $"A mapear altura da mesa ({cx}×{cy} pts)...";
        }
        Notify();

        var grid = new HeightMapGrid
        {
            StartX = startX,
            StartY = startY,
            CountX = cx,
            CountY = cy,
            SizeX = sizeX,
            SizeY = sizeY,
            Enabled = true,
            DisplayOnBed = true,
            UseTemporaryLocalMap = request.IsLocal,
            MeasureMode = request.MeasureMode,
            SensorPort = request.SensorPort,
            ZValues = new double[cx, cy]
        };

        SerialPort? laserSerial = null;
        int done = 0;
        double minZ = double.PositiveInfinity;
        double maxZ = double.NegativeInfinity;

        try
        {
            if (request.MeasureMode == 1)
            {
                laserSerial = new SerialPort($"COM{request.SensorPort}", 9600, Parity.None, 8, StopBits.One)
                {
                    ReadTimeout = 600,
                    WriteTimeout = 600,
                    NewLine = "\r\n"
                };
                laserSerial.Open();
            }

            if (request.ActivateVacuum)
            {
                SetVacuumMaster(true);
                await Task.Delay(350, linkedCt);
            }

            if (!ExecuteTrapMove(3, 10.0, 15.0))
                return null;
            await WaitForAxisDoneAsync(3, linkedCt);

            int probePort = _profile.Ports.AutoHeightPort > 0 ? _profile.Ports.AutoHeightPort : request.SensorPort;

            for (int iy = 0; iy < cy; iy++)
            {
                bool reverseX = iy % 2 == 1;
                for (int step = 0; step < cx; step++)
                {
                    linkedCt.ThrowIfCancellationRequested();
                    if (IsSafetyTripped())
                        return null;

                    int ix = reverseX ? (cx - 1 - step) : step;
                    double px = cx > 1 ? startX + sizeX * ix / (cx - 1) : startX;
                    double py = cy > 1 ? startY + sizeY * iy / (cy - 1) : startY;

                    double tx = ClampAxisTarget(1, px);
                    double ty = ClampAxisTarget(2, py);
                    if (!ExecuteTrapMove(1, tx, 80.0) || !ExecuteTrapMove(2, ty, 80.0))
                        return null;
                    await WaitForAxisDoneAsync(1, linkedCt);
                    await WaitForAxisDoneAsync(2, linkedCt);

                    double measuredZ;
                    if (request.MeasureMode == 1)
                    {
                        await Task.Delay(80, linkedCt);
                        measuredZ = ReadLaserSensorDisplacementMm(laserSerial!);
                    }
                    else
                    {
                        double zCursor = 10.0;
                        bool triggered = false;
                        while (zCursor >= -40.0 && !IsSafetyTripped() && !linkedCt.IsCancellationRequested)
                        {
                            zCursor -= 0.5;
                            if (!ExecuteTrapMove(3, zCursor, 5.0))
                                break;
                            await WaitForAxisDoneAsync(3, linkedCt);

                            int di;
                            lock (_hwLock) _gts.GetDi(GtsNativeBridge.MC_GPI, out di);
                            if (IsInputActive(di, probePort, _options.EStopActiveLow))
                            {
                                lock (_hwLock) _gts.Stop(1 << 2, 1 << 2);
                                triggered = true;
                                break;
                            }
                        }

                        ExecuteTrapMove(3, 10.0, 15.0);
                        await WaitForAxisDoneAsync(3, linkedCt);

                        if (!triggered)
                        {
                            SetStatus(MachineRunState.Idle, $"Sonda sem contacto no ponto ({px:0}, {py:0}) até -40 mm.");
                            return null;
                        }
                        measuredZ = zCursor;
                    }

                    grid.ZValues[ix, iy] = measuredZ;
                    if (measuredZ < minZ) minZ = measuredZ;
                    if (measuredZ > maxZ) maxZ = measuredZ;
                    done++;

                    string msg = $"Leitura mesa {done}/{totalPoints} · ({px:0}, {py:0}) → Z {measuredZ:0.000} mm";
                    lock (_stateLock)
                    {
                        _state.JobProgress = (double)done / totalPoints;
                        _state.StatusMessage = msg;
                    }
                    Notify();
                    onProgress?.Invoke(new HeightMapScanProgress
                    {
                        Active = true,
                        IsLocal = request.IsLocal,
                        CurrentPoint = done,
                        TotalPoints = totalPoints,
                        Ix = ix,
                        Iy = iy,
                        X = px,
                        Y = py,
                        MeasuredZ = measuredZ,
                        MinZ = minZ,
                        MaxZ = maxZ,
                        StatusMessage = msg
                    });
                }
            }

            var stats = grid.ComputeStats();
            grid.ReferenceZ = stats.MeanZ;

            onProgress?.Invoke(new HeightMapScanProgress
            {
                Active = false,
                IsLocal = request.IsLocal,
                CurrentPoint = totalPoints,
                TotalPoints = totalPoints,
                Ix = cx - 1,
                Iy = cy - 1,
                X = _state.X,
                Y = _state.Y,
                MeasuredZ = stats.MeanZ,
                MinZ = stats.MinZ,
                MaxZ = stats.MaxZ,
                StatusMessage = $"Mapa da mesa concluído ({totalPoints} pts, desnível {stats.RangeMm:0.00} mm)"
            });

            return grid;
        }
        catch (OperationCanceledException)
        {
            onProgress?.Invoke(new HeightMapScanProgress
            {
                Active = false,
                IsLocal = request.IsLocal,
                CurrentPoint = done,
                TotalPoints = totalPoints,
                StatusMessage = "Leitura de altura da mesa cancelada."
            });
            return null;
        }
        catch (Exception ex)
        {
            SetStatus(MachineRunState.Idle, $"Falha na leitura de altura da mesa (COM{request.SensorPort}): {ex.Message}");
            onProgress?.Invoke(new HeightMapScanProgress
            {
                Active = false,
                IsLocal = request.IsLocal,
                CurrentPoint = done,
                TotalPoints = totalPoints,
                StatusMessage = $"Erro na leitura: {ex.Message}"
            });
            return null;
        }
        finally
        {
            try { laserSerial?.Close(); laserSerial?.Dispose(); } catch { }
            if (request.ActivateVacuum && !prevVacuum)
                SetVacuumMaster(false);
            lock (_stateLock)
            {
                _state.JobProgress = 0.0;
                if (_state.RunState == MachineRunState.Running)
                {
                    _state.RunState = MachineRunState.Idle;
                    if (done == totalPoints)
                        _state.StatusMessage = $"Mapa da mesa concluído (Δ {(maxZ - minZ):0.00} mm)";
                }
            }
            Notify();
        }
    }

    private static double ReadLaserSensorDisplacementMm(SerialPort port)
    {
        port.DiscardInBuffer();
        string raw = port.ReadLine();
        var m = Regex.Match(raw ?? string.Empty, @"[-+]?\d+(?:[.,]\d+)?");
        if (!m.Success)
            throw new InvalidOperationException($"Resposta inválida do sensor laser: '{raw}'");
        string normalized = m.Value.Replace(',', '.');
        return double.Parse(normalized, CultureInfo.InvariantCulture);
    }

    public async Task StopAsync()
    {
        _paused = false;
        _jobCts?.Cancel();
        await _spindle.StopAsync();

        lock (_hwLock)
        {
            _gts.Stop(0xFF, 0xFF);
            TurnOffCriticalOutputsLocked();
        }

        lock (_stateLock)
        {
            if (_state.RunState != MachineRunState.EmergencyStop && _state.RunState != MachineRunState.Disconnected)
                _state.RunState = MachineRunState.Idle;
            _state.DryRunActive = false;
            _state.LaserPreviewActive = false;
            _state.Io.SpindleOn = false;
            _state.Io.SpindleRpm = 0;
            _state.Io.PenDown = false;
            _state.Io.EotOn = false;
            _state.Io.LaserOn = false;
            _state.Io.ConveyorMoving = false;
            _state.StatusMessage = "Paragem executada";
        }
        PollHardwareOnce();
    }

    public void EmergencyStop()
    {
        _paused = false;
        _jobCts?.Cancel();
        _ = _spindle.StopAsync();

        lock (_hwLock)
        {
            _gts.Stop(0xFF, 0xFF);
            TurnOffCriticalOutputsLocked();
            for (short ax = 1; ax <= 8; ax++)
                _gts.AxisOff(ax);
        }

        lock (_stateLock)
        {
            _state.RunState = MachineRunState.EmergencyStop;
            _state.ServoEnabled = false;
            _state.DryRunActive = false;
            _state.LaserPreviewActive = false;
            _state.Io.EStopActive = true;
            _state.Io.VacuumMasterOn = false;
            _state.Io.SpindleOn = false;
            _state.Io.SpindleRpm = 0;
            _state.Io.PenDown = false;
            _state.Io.EotOn = false;
            _state.Io.LaserOn = false;
            _state.Io.BlowbackOn = false;
            _state.StatusMessage = "PARAGEM DE EMERGÊNCIA ACTIVA";
        }
        Notify();
    }

    public bool ResetAlarm()
    {
        PollHardwareOnce();
        if (IsSafetyTripped())
        {
            SetStatus(MachineRunState.EmergencyStop, "Não é possível limpar alarme enquanto E-Stop ou anticolisão estiver activo");
            return false;
        }

        lock (_hwLock)
        {
            _gts.ClrSts(1, 8);
        }

        lock (_stateLock)
        {
            _state.RunState = MachineRunState.Idle;
            _state.StatusMessage = "Alarme limpo — placa GTS pronta";
        }
        Notify();
        return true;
    }

    public void SetVacuumMaster(bool enabled)
    {
        if (!CanWriteOutput(enabled)) return;
        lock (_hwLock)
        {
            if (enabled && _profile.Ports.BlowbackPort > 0)
                SetOutputPortLocked(_profile.Ports.BlowbackPort, false);
            SetOutputPortLocked(_profile.Ports.VacuumPumpPort, enabled);
        }
        lock (_stateLock)
        {
            if (enabled) _state.Io.BlowbackOn = false;
            _state.Io.VacuumMasterOn = enabled;
            _state.StatusMessage = enabled ? "Bomba de vácuo GTS ligada" : "Bomba de vácuo GTS desligada";
        }
        PollHardwareOnce();
    }

    public void SetBlowback(bool enabled)
    {
        if (!CanWriteOutput(enabled)) return;
        lock (_hwLock)
        {
            if (enabled && _profile.Ports.VacuumPumpPort > 0)
                SetOutputPortLocked(_profile.Ports.VacuumPumpPort, false);
            if (_profile.Ports.BlowbackPort > 0)
                SetOutputPortLocked(_profile.Ports.BlowbackPort, enabled);
        }
        lock (_stateLock)
        {
            if (enabled) _state.Io.VacuumMasterOn = false;
            _state.Io.BlowbackOn = enabled;
            _state.StatusMessage = enabled
                ? $"Sopro inverso (Blowback) ligado (DO {_profile.Ports.BlowbackPort})"
                : "Sopro inverso (Blowback) desligado";
        }
        PollHardwareOnce();
    }

    public void SetVacuumZoneCount(int zoneCount)
    {
        int count = Math.Clamp(zoneCount, 1, 32);
        lock (_stateLock)
        {
            var next = new bool[count];
            Array.Copy(_state.Io.VacuumZonesOn, next, Math.Min(_state.Io.VacuumZonesOn.Length, count));
            _state.Io.VacuumZonesOn = next;
        }
        Notify();
    }

    public void SetVacuumZone(int zoneIndex, bool enabled)
    {
        int zoneCount;
        lock (_stateLock) zoneCount = _state.Io.VacuumZonesOn.Length;
        if (zoneIndex < 0 || zoneIndex >= zoneCount || !CanWriteOutput(enabled)) return;
        int port = zoneIndex < _profile.Ports.VacuumZonePorts.Count ? _profile.Ports.VacuumZonePorts[zoneIndex] : 0;

        bool ok = true;
        string targetLabel = $"DO {port}";
        string? blockReason = null;
        if (port > 0)
        {
            lock (_hwLock) ok = SetVacuumZonePortLocked(port, enabled, out targetLabel, out blockReason);
        }

        if (!ok)
        {
            lock (_stateLock)
            {
                _state.StatusMessage = blockReason ?? $"Zona vácuo {zoneIndex + 1} ({targetLabel}) bloqueada por segurança.";
            }
            Notify();
            return;
        }

        lock (_stateLock)
        {
            if (zoneIndex < _state.Io.VacuumZonesOn.Length)
                _state.Io.VacuumZonesOn[zoneIndex] = enabled;
            _state.StatusMessage = $"Zona vácuo {zoneIndex + 1} ({targetLabel}): {(enabled ? "ON" : "OFF")}";
        }
        PollHardwareOnce();
    }

    public void SetSpindle(bool enabled, int rpm)
    {
        if (!CanWriteOutput(enabled)) return;
        int clampedRpm = enabled ? Math.Clamp(rpm, 3000, 60000) : 0;

        if (enabled) _ = _spindle.StartAsync(clampedRpm);
        else _ = _spindle.StopAsync();

        if (_profile.Ports.SpindlePort > 0)
        {
            lock (_hwLock) SetOutputPortLocked(_profile.Ports.SpindlePort, enabled);
        }
        lock (_stateLock)
        {
            _state.Io.SpindleOn = enabled;
            _state.Io.SpindleRpm = clampedRpm;
            _state.StatusMessage = enabled ? $"Fresa ligada ({clampedRpm} RPM)" : "Fresa desligada";
        }
        PollHardwareOnce();
    }

    public void SetEot(bool enabled)
    {
        if (!CanWriteOutput(enabled)) return;
        if (_profile.Ports.EotPort > 0)
        {
            lock (_hwLock) SetOutputPortLocked(_profile.Ports.EotPort, enabled);
        }
        lock (_stateLock)
        {
            _state.Io.EotOn = enabled;
            _state.StatusMessage = enabled
                ? $"Faca oscilante EOT ligada (DO {_profile.Ports.EotPort})"
                : "Faca oscilante EOT desligada";
        }
        PollHardwareOnce();
    }

    public void SetLaser(bool enabled)
    {
        if (!CanWriteOutput(enabled)) return;
        if (_profile.Ports.LaserPort <= 0)
        {
            lock (_stateLock)
            {
                _state.Io.LaserOn = false;
                _state.StatusMessage = "Ponteiro laser com alimentação fixa (sem relé DO configurado)";
            }
            Notify();
            return;
        }
        lock (_hwLock) SetOutputPortLocked(_profile.Ports.LaserPort, enabled);
        lock (_stateLock)
        {
            _state.Io.LaserOn = enabled;
            _state.StatusMessage = enabled
                ? $"Ponteiro laser ligado (DO {_profile.Ports.LaserPort})"
                : "Ponteiro laser desligado";
        }
        PollHardwareOnce();
    }

    public async Task<bool> RunLaserFramePreviewAsync(
        double minX,
        double minY,
        double maxX,
        double maxY,
        double speedMmPerSec = 120.0,
        CancellationToken ct = default)
    {
        if (!CanMoveHardware(out var reason))
        {
            SetStatus(GetRunStateUnsafe(), reason);
            return false;
        }

        _jobCts?.Cancel();
        _jobCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var linkedCt = _jobCts.Token;

        await _spindle.StopAsync();
        lock (_hwLock)
        {
            SetOutputPortLocked(_profile.Ports.SpindlePort, false);
            if (_profile.Ports.EotPort > 0)
                SetOutputPortLocked(_profile.Ports.EotPort, false);
            SetOutputPortLocked(_profile.Ports.PenPort, false);
            if (_profile.Ports.PotPort > 0)
                SetOutputPortLocked(_profile.Ports.PotPort, false);
            if (_profile.Ports.LaserPort > 0)
                SetOutputPortLocked(_profile.Ports.LaserPort, true);
        }

        double maxW = _profile.TableWidthMm > 0 ? _profile.TableWidthMm : 2500.0;
        double maxH = _profile.TableHeightMm > 0 ? _profile.TableHeightMm : 1600.0;
        double x0, y0, x1, y1;
        lock (_stateLock)
        {
            x0 = Math.Clamp(_state.WorkOriginX + Math.Min(minX, maxX), 0.0, maxW);
            x1 = Math.Clamp(_state.WorkOriginX + Math.Max(minX, maxX), 0.0, maxW);
            y0 = Math.Clamp(_state.WorkOriginY + Math.Min(minY, maxY), 0.0, maxH);
            y1 = Math.Clamp(_state.WorkOriginY + Math.Max(minY, maxY), 0.0, maxH);

            _state.RunState = MachineRunState.Running;
            _state.LaserPreviewActive = true;
            _state.DryRunActive = false;
            _state.Io.SpindleOn = false;
            _state.Io.SpindleRpm = 0;
            _state.Io.EotOn = false;
            _state.Io.PenDown = false;
            _state.Io.LaserOn = true;
            _state.JobProgress = 0.0;
            _state.StatusMessage = $"Pré-visualização Laser GTS ({x1 - x0:0} × {y1 - y0:0} mm)...";
        }
        Notify();

        double safeSpeed = Math.Clamp(speedMmPerSec, 10.0, 200.0);
        var corners = new (double X, double Y)[]
        {
            (x0, y0),
            (x1, y0),
            (x1, y1),
            (x0, y1),
            (x0, y0)
        };

        try
        {
            for (int i = 0; i < corners.Length; i++)
            {
                linkedCt.ThrowIfCancellationRequested();
                if (IsSafetyTripped()) return false;

                bool ok = await MoveToAsync(corners[i].X, corners[i].Y, 10.0, safeSpeed, linkedCt);
                if (!ok) return false;

                lock (_stateLock)
                {
                    _state.JobProgress = (double)(i + 1) / corners.Length;
                }
                Notify();
            }

            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            lock (_hwLock)
            {
                SetOutputPortLocked(_profile.Ports.LaserPort, false);
        if (_profile.Ports.BlowbackPort > 0)
            SetOutputPortLocked(_profile.Ports.BlowbackPort, false);
            }
            lock (_stateLock)
            {
                _state.Io.LaserOn = false;
                _state.LaserPreviewActive = false;
                _state.JobProgress = 0.0;
                if (_state.RunState == MachineRunState.Running)
                {
                    _state.RunState = MachineRunState.Idle;
                    _state.StatusMessage = "Pré-visualização laser GTS concluída";
                }
            }
            PollHardwareOnce();
        }
    }

    public async Task<bool> FeedConveyorAsync(double distanceMm, double speedMmPerSec, CancellationToken ct = default)
    {
        if (!CanMoveHardware(out var reason))
        {
            SetStatus(GetRunStateUnsafe(), reason);
            return false;
        }

        double targetMm = GetState().ConveyorPosMm + distanceMm;
        lock (_stateLock) _state.Io.ConveyorMoving = true;
        bool ok = ExecuteTrapMove(8, targetMm, speedMmPerSec);
        if (ok)
        {
            await WaitForAxisDoneAsync(8, ct);
            PollHardwareOnce();
        }
        lock (_stateLock)
        {
            _state.Io.ConveyorMoving = false;
            _state.StatusMessage = ok ? $"Tapete GTS deslocado {distanceMm:+0.0;-0.0} mm" : "Falha no tapete";
        }
        Notify();
        return ok;
    }

    public Task<bool> ExecutePlanAsync(CutPlan plan, CancellationToken ct = default)
        => ExecutePlanAsync(plan, null, ct);

    /// <summary>
    /// Streams a CutPlan through Googoltech GTS 3D Look-Ahead coordinate interpolation (crd 1),
    /// synchronising tangential knife Axis 4, Modbus spindle, Dry-Run safety height, and conveyor repeats.
    /// </summary>
    public async Task<bool> ExecutePlanAsync(CutPlan plan, JobExecutionOptions? options, CancellationToken ct = default)
    {
        if (plan.Segments.Count == 0) return false;
        if (!CanMoveHardware(out var reason))
        {
            SetStatus(GetRunStateUnsafe(), reason);
            return false;
        }

        bool isHomed;
        lock (_stateLock) isHomed = _state.IsHomed;
        if (_options.RequireHomingBeforeCut && !isHomed)
        {
            SetStatus(GetRunStateUnsafe(), "Reset obrigatório: executa primeiro o Reset de Todos os Eixos (Homing) antes de iniciar o corte.");
            return false;
        }

        var jobOpts = (options ?? new JobExecutionOptions()).Normalize();
        _jobCts?.Cancel();
        _jobCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var linkedCt = _jobCts.Token;
        _paused = false;

        if (!InitializeLookAheadCrd())
        {
            SetStatus(MachineRunState.Alarm, "Falha ao inicializar interpolação Look-Ahead (GT_SetCrdPrm / GT_InitLookAhead)");
            return false;
        }

        double speedFactor = _options.SpeedLimitPercent / 100.0;
        double toolZOffset = GetState().CalibratedToolZ;

        lock (_stateLock)
        {
            _state.RunState = MachineRunState.Running;
            _state.DryRunActive = jobOpts.DryRun;
            _state.ActiveSegmentIndex = 0;
            _state.TotalSegments = plan.Segments.Count;
            _state.JobProgress = 0.0;
            _state.StatusMessage = jobOpts.DryRun
                ? "Corte no Ar (Z +10 mm · fresa desligada)..."
                : "A cortar na máquina GTS (Look-Ahead)...";
        }
        Notify();

        try
        {
            for (int rep = 0; rep < jobOpts.RepeatCount; rep++)
            {
                if (rep > 0 && jobOpts.ConveyorAdvanceMm > 0)
                {
                    await FeedConveyorAsync(jobOpts.ConveyorAdvanceMm, 40.0, linkedCt);
                    InitializeLookAheadCrd();
                }

                for (int i = 0; i < plan.Segments.Count; i++)
                {
                    linkedCt.ThrowIfCancellationRequested();
                    if (IsSafetyTripped()) return false;

                    while (_paused)
                    {
                        linkedCt.ThrowIfCancellationRequested();
                        await Task.Delay(30, linkedCt);
                    }

                    var seg = plan.Segments[i];
                    double targetX = ClampAxisTarget(1, seg.X2);
                    double targetY = ClampAxisTarget(2, seg.Y2);
                    double targetZ = jobOpts.DryRun ? 10.0 : ClampAxisTarget(3, seg.Z + toolZOffset);

                    switch (seg.Type)
                    {
                        case MotionSegmentType.SpindleOn:
                            if (!jobOpts.DryRun) SetSpindle(true, 24000);
                            break;

                        case MotionSegmentType.SpindleOff:
                            SetSpindle(false, 0);
                            break;

                        case MotionSegmentType.Rapid:
                            ExecuteTrapMove(3, 10.0, 20.0);
                            await WaitForAxisDoneAsync(3, linkedCt);
                            ExecuteTrapMove(4, seg.TangentialAngleDeg, 360.0);
                            ExecuteTrapMove(1, targetX, Math.Max(20.0, seg.SpeedMmPerSec));
                            ExecuteTrapMove(2, targetY, Math.Max(20.0, seg.SpeedMmPerSec));
                            await WaitForAxisDoneAsync(1, linkedCt);
                            await WaitForAxisDoneAsync(2, linkedCt);
                            await WaitForAxisDoneAsync(4, linkedCt);
                            break;

                        case MotionSegmentType.ToolDown:
                            ExecuteTrapMove(4, seg.TangentialAngleDeg, 360.0);
                            await WaitForAxisDoneAsync(4, linkedCt);
                            ExecuteTrapMove(3, targetZ, 15.0);
                            await WaitForAxisDoneAsync(3, linkedCt);
                            if (!jobOpts.DryRun && _profile.Ports.PenPort > 0)
                            {
                                lock (_hwLock) SetOutputPortLocked(_profile.Ports.PenPort, true);
                            }
                            if (!jobOpts.DryRun &&
                                seg.Operation == CutOperationType.OscillatingKnife &&
                                _profile.Ports.EotPort > 0)
                            {
                                lock (_hwLock) SetOutputPortLocked(_profile.Ports.EotPort, true);
                                lock (_stateLock) _state.Io.EotOn = true;
                            }
                            break;

                        case MotionSegmentType.ToolUp:
                            if (_profile.Ports.EotPort > 0)
                            {
                                lock (_hwLock) SetOutputPortLocked(_profile.Ports.EotPort, false);
                                lock (_stateLock) _state.Io.EotOn = false;
                            }
                            if (_profile.Ports.PenPort > 0)
                            {
                                lock (_hwLock) SetOutputPortLocked(_profile.Ports.PenPort, false);
                            }
                            ExecuteTrapMove(3, 10.0, 20.0);
                            await WaitForAxisDoneAsync(3, linkedCt);
                            break;

                        case MotionSegmentType.Cut:
                            ExecuteTrapMove(4, seg.TangentialAngleDeg, 360.0);
                            await PushAndRunLookAheadSegmentAsync(targetX, targetY, targetZ, Math.Max(1.0, seg.SpeedMmPerSec * speedFactor), linkedCt);
                            break;
                    }

                    lock (_stateLock)
                    {
                        _state.X = targetX;
                        _state.Y = targetY;
                        _state.Z = targetZ;
                        _state.AngleDeg = seg.TangentialAngleDeg;
                        _state.ActiveSegmentIndex = i;
                        _state.JobProgress = (double)(rep * plan.Segments.Count + (i + 1)) / (jobOpts.RepeatCount * plan.Segments.Count);
                        _state.Io.PenDown = !jobOpts.DryRun && (seg.Type == MotionSegmentType.Cut || seg.Type == MotionSegmentType.ToolDown);
                    }
                    Notify();
                }
            }

            await FinishMotionSafelyAsync();
            lock (_stateLock)
            {
                _state.RunState = MachineRunState.Idle;
                _state.DryRunActive = false;
                _state.JobProgress = 1.0;
                _state.Z = 10.0;
                _state.Io.PenDown = false;
                _state.Io.EotOn = false;
                _state.Io.SpindleOn = false;
                _state.StatusMessage = jobOpts.DryRun
                    ? "Corte no Ar concluído com sucesso"
                    : "Corte GTS concluído com sucesso";
            }
            PollHardwareOnce();
            return true;
        }
        catch (OperationCanceledException)
        {
            await FinishMotionSafelyAsync();
            lock (_stateLock)
            {
                if (_state.RunState != MachineRunState.EmergencyStop)
                    _state.RunState = MachineRunState.Idle;
                _state.DryRunActive = false;
                _state.Io.PenDown = false;
                _state.Io.EotOn = false;
                _state.Io.SpindleOn = false;
            }
            PollHardwareOnce();
            return false;
        }
    }

    public void Pause()
    {
        lock (_stateLock)
        {
            if (_state.RunState == MachineRunState.Running)
            {
                _paused = true;
                _state.RunState = MachineRunState.Paused;
                _state.StatusMessage = "Trabalho em pausa";
            }
        }
        lock (_hwLock) _gts.Stop(0xFF, 0);
        Notify();
    }

    public void Resume()
    {
        lock (_stateLock)
        {
            if (_state.RunState == MachineRunState.Paused)
            {
                _paused = false;
                _state.RunState = MachineRunState.Running;
                _state.StatusMessage = "A retomar corte...";
            }
        }
        Notify();
    }

    public void SetDigitalOutput(int bit, bool value)
    {
        if (bit is < 1 or > 16 || !CanWriteOutput(value)) return;
        lock (_hwLock) SetOutputPortLocked(bit, value);
        PollHardwareOnce();
    }

    private bool InitializeLookAheadCrd()
    {
        var axX = GetAxisConfig(0);
        double stepX = axX.PulseStep > 0 ? axX.PulseStep : 100.0;
        double speedFactor = _options.SpeedLimitPercent / 100.0;
        double synVelMax = Math.Max(5.0, (200.0 * speedFactor * stepX) / 1000.0);
        double synAccMax = Math.Max(0.5, (_profile.PublicAcc > 0 ? _profile.PublicAcc : 2.0) * speedFactor);

        var prm = new GtsNativeBridge.TCrdPrm
        {
            Dimension = 3,
            Profile1 = 1,
            Profile2 = 2,
            Profile3 = 3,
            SynVelMax = synVelMax,
            SynAccMax = synAccMax,
            EvenTime = 10,
            SetOriginFlag = 0
        };

        lock (_hwLock)
        {
            if (_gts.SetCrdPrm(1, ref prm) != 0) return false;
            if (_gts.CrdClear(1, 0) != 0) return false;
            // Best-effort Look-Ahead: fall back to standard CRD interpolation if InitLookAhead returns non-zero
            _ = _gts.InitLookAhead(1, 0, 5.0, synAccMax, 200);
            return true;
        }
    }

    private async Task PushAndRunLookAheadSegmentAsync(double xMm, double yMm, double zMm, double speedMmPerSec, CancellationToken ct)
    {
        for (int wait = 0; wait < 100; wait++)
        {
            int space;
            lock (_hwLock) _gts.CrdSpace(1, out space, 0);
            if (space >= 4) break;
            await Task.Delay(10, ct);
        }

        int px = MmToPulses(0, xMm);
        int py = MmToPulses(1, yMm);
        int pz = MmToPulses(2, zMm);
        var axX = GetAxisConfig(0);
        double stepX = axX.PulseStep > 0 ? axX.PulseStep : 100.0;
        double velPulsesPerMs = Math.Max(0.1, (speedMmPerSec * stepX) / 1000.0);
        double accPulsesPerMs2 = Math.Max(0.1, (_profile.PublicAcc > 0 ? _profile.PublicAcc : 2.0) * (_options.SpeedLimitPercent / 100.0));

        lock (_hwLock)
        {
            _gts.LnXYZ(1, px, py, pz, velPulsesPerMs, accPulsesPerMs2, 0, 0);
            _gts.CrdDataFlush(1, 0);
            _gts.CrdStart(1, 0);
        }

        for (int i = 0; i < 400; i++)
        {
            if (ct.IsCancellationRequested || IsSafetyTripped()) break;
            short run;
            lock (_hwLock) _gts.CrdStatus(1, out run, out _, 0);
            if (run == 0) break;
            await Task.Delay(10, ct);
        }
    }

    private async Task FinishMotionSafelyAsync()
    {
        await _spindle.StopAsync();
        lock (_hwLock)
        {
            TurnOffCriticalOutputsLocked();
        }
        if (!IsSafetyTripped())
        {
            ExecuteTrapMove(3, 10.0, 20.0);
            await WaitForAxisDoneAsync(3, CancellationToken.None);
        }
    }

    private bool ExecuteTrapMove(short axisNum, double targetMm, double speedMmPerSec)
    {
        var cfg = GetAxisConfig(axisNum - 1);
        double pulseStep = cfg.PulseStep > 0 ? cfg.PulseStep : 100.0;
        int dirSign = cfg.DirFlag >= 0 ? 1 : -1;
        int targetPulses = (int)Math.Round(targetMm * pulseStep * dirSign);

        double speedLimit = _options.SpeedLimitPercent / 100.0;
        double effectiveSpeedMmSec = Math.Max(1.0, speedMmPerSec * speedLimit);
        double velPulsesPerMs = Math.Max(0.1, (effectiveSpeedMmSec * pulseStep) / 1000.0);
        double baseAcc = cfg.ManualAcc > 0 ? cfg.ManualAcc : 0.5;
        double baseDec = cfg.ManualDec > 0 ? cfg.ManualDec : 0.5;

        lock (_hwLock)
        {
            _gts.ClrSts(axisNum, 1);
            short rc = _gts.PrfTrap(axisNum);
            if (rc != 0)
            {
                _gts.GetSts(axisNum, out int sts);
                SetStatus(GetRunStateUnsafe(), $"GT_PrfTrap eixo {axisNum} falhou (rc={rc}, Sts=0x{sts:X4})");
                return false;
            }
            _gts.GetTrapPrm(axisNum, out var prm);
            prm.Acc = Math.Max(0.05, baseAcc * speedLimit);
            prm.Dec = Math.Max(0.05, baseDec * speedLimit);
            prm.VelStart = 0;
            prm.SmoothTime = 20;
            rc = _gts.SetTrapPrm(axisNum, ref prm);
            if (rc != 0)
            {
                _gts.GetSts(axisNum, out int sts);
                SetStatus(GetRunStateUnsafe(), $"GT_SetTrapPrm eixo {axisNum} falhou (rc={rc}, Sts=0x{sts:X4})");
                return false;
            }
            rc = _gts.SetVel(axisNum, velPulsesPerMs);
            if (rc != 0)
            {
                _gts.GetSts(axisNum, out int sts);
                SetStatus(GetRunStateUnsafe(), $"GT_SetVel eixo {axisNum} falhou (rc={rc}, Sts=0x{sts:X4})");
                return false;
            }
            rc = _gts.SetPos(axisNum, targetPulses);
            if (rc != 0)
            {
                _gts.GetSts(axisNum, out int sts);
                SetStatus(GetRunStateUnsafe(), $"GT_SetPos eixo {axisNum} falhou (rc={rc}, Sts=0x{sts:X4})");
                return false;
            }
            rc = _gts.Update(1 << (axisNum - 1));
            if (rc != 0)
            {
                _gts.GetSts(axisNum, out int sts);
                SetStatus(GetRunStateUnsafe(), $"GT_Update eixo {axisNum} falhou (rc={rc}, Sts=0x{sts:X4})");
                return false;
            }
            return true;
        }
    }

    private async Task WaitForAxisDoneAsync(short axisNum, CancellationToken ct)
    {
        for (int i = 0; i < 400; i++)
        {
            if (ct.IsCancellationRequested || IsSafetyTripped()) break;
            int sts;
            lock (_hwLock) _gts.GetSts(axisNum, out sts);
            if ((sts & GtsNativeBridge.STS_MOVING) == 0) break;
            await Task.Delay(15, ct);
        }
    }

    private bool CanMoveHardware(out string reason)
    {
        lock (_stateLock)
        {
            if (_state.RunState == MachineRunState.Disconnected) { reason = "Placa GTS desligada"; return false; }
            if (_state.MonitorOnly) { reason = "Modo Só Leitura activo — desactive para movimentar"; return false; }
            if (!_state.ServoEnabled) { reason = "Servos desligados — active os servos primeiro"; return false; }
            if (_state.Io.EStopActive || _state.RunState == MachineRunState.EmergencyStop) { reason = "Paragem de emergência activa"; return false; }
            if (_state.Io.CollisionTriggered || _state.RunState == MachineRunState.Alarm) { reason = "Alarme de segurança activo"; return false; }
            reason = string.Empty;
            return true;
        }
    }

    private bool CanWriteOutput(bool turningOn)
    {
        lock (_stateLock)
        {
            if (_state.RunState == MachineRunState.Disconnected) return false;
            if (turningOn && (_state.MonitorOnly || _state.Io.EStopActive || _state.Io.CollisionTriggered))
            {
                _state.StatusMessage = _state.MonitorOnly
                    ? "Modo Só Leitura bloqueia activação de saídas"
                    : "Saída bloqueada por E-Stop ou alarme";
                Notify();
                return false;
            }
            return true;
        }
    }

    private bool IsSafetyTripped()
    {
        lock (_stateLock)
            return _state.Io.EStopActive || _state.Io.CollisionTriggered;
    }

    private void TurnOffCriticalOutputsLocked()
    {
        SetOutputPortLocked(_profile.Ports.VacuumPumpPort, false);
        SetOutputPortLocked(_profile.Ports.SpindlePort, false);
        SetOutputPortLocked(_profile.Ports.PenPort, false);
        if (_profile.Ports.EotPort > 0)
            SetOutputPortLocked(_profile.Ports.EotPort, false);
        if (_profile.Ports.PotPort > 0)
            SetOutputPortLocked(_profile.Ports.PotPort, false);
        SetOutputPortLocked(_profile.Ports.LaserPort, false);
        if (_profile.Ports.BlowbackPort > 0)
            SetOutputPortLocked(_profile.Ports.BlowbackPort, false);
        foreach (int zPort in _profile.Ports.VacuumZonePorts)
        {
            if (zPort > 0)
                SetVacuumZonePortLocked(zPort, false, out _, out _);
        }
    }

    private bool SetVacuumZonePortLocked(int oneBasedPort, bool active, out string targetLabel, out string? blockReason)
    {
        blockReason = null;
        if (oneBasedPort <= 0)
        {
            targetLabel = "N/D";
            return true;
        }

        bool useExt = _profile.Ports.VacuumZonesUseExtIo || oneBasedPort > 16;
        if (useExt)
        {
            int effectivePort = oneBasedPort > 16 && !_profile.Ports.VacuumZonesUseExtIo
                ? oneBasedPort - 16
                : oneBasedPort;
            short mdl = (short)(Math.Clamp(_profile.Ports.VacuumExtModuleIndex, 0, 7) + (effectivePort - 1) / 16);
            short bitIdx = (short)((effectivePort - 1) % 16);
            targetLabel = $"ExtMdl{mdl} DO {bitIdx + 1}";

            if (!_extMdlOpened)
            {
                string detail = string.IsNullOrWhiteSpace(_extMdlInitError) ? string.Empty : $" ({_extMdlInitError})";
                blockReason = $"Módulo de expansão I/O (tps_extmdl.cfg) não está aberto{detail} — {targetLabel} bloqueada por segurança.";
                return false;
            }

            bool activeLow = _extMdlDefaultOutputs.TryGetValue(mdl, out ushort defMask)
                ? (defMask & (1 << bitIdx)) != 0
                : _options.OutputsActiveLow;
            ushort hwLevel = activeLow
                ? (ushort)(active ? 0 : 1)
                : (ushort)(active ? 1 : 0);
            _gts.SetExtIoBit(mdl, bitIdx, hwLevel);
            return true;
        }

        targetLabel = $"DO {oneBasedPort}";
        if (active && _profile.Ports.IsReservedMainBoardOutputPort(oneBasedPort))
        {
            blockReason = $"Bloqueado por segurança: DO {oneBasedPort} está reservada a outra função da máquina (fresa/laser/bomba/copa). Verifica o modo ExtMdl nos Parâmetros de Sistema.";
            return false;
        }

        SetOutputPortLocked(oneBasedPort, active);
        return true;
    }

    private void SetOutputPortLocked(int oneBasedPort, bool active)
    {
        if (oneBasedPort is < 1 or > 16) return;
        short hwLevel = _options.OutputsActiveLow ? (short)(active ? 0 : 1) : (short)(active ? 1 : 0);
        _gts.SetDoBit(GtsNativeBridge.MC_GPO, (short)oneBasedPort, hwLevel);
    }

    private static bool IsInputActive(int diMask, int oneBasedPort, bool activeLow)
    {
        if (oneBasedPort is < 1 or > 32) return false;
        bool bitHigh = (diMask & (1 << (oneBasedPort - 1))) != 0;
        return activeLow ? !bitHigh : bitHigh;
    }

    private bool IsSecondaryZAxisConfigured(int zeroBasedAxisIdx)
    {
        var cfg = _profile.Axes.FirstOrDefault(a => a.Index == zeroBasedAxisIdx);
        return cfg != null && cfg.PulseStep > 0 && cfg.MaxTravel > 0 && cfg.MaxTravel <= 500.0;
    }

    private bool IsSecondaryAAxisConfigured(int zeroBasedAxisIdx)
    {
        var cfg = _profile.Axes.FirstOrDefault(a => a.Index == zeroBasedAxisIdx);
        return cfg != null && cfg.PulseStep > 0 && (Math.Abs(cfg.MaxTravel) > 500.0 || Math.Abs(cfg.MinTravel) > 500.0);
    }

    private short[] GetActiveZAxes()
    {
        var list = new List<short> { 3 };
        if (IsSecondaryZAxisConfigured(4)) list.Add(5);
        if (IsSecondaryZAxisConfigured(6)) list.Add(7);
        return list.ToArray();
    }

    private short[] GetActiveAAxes()
    {
        var list = new List<short> { 4 };
        if (IsSecondaryZAxisConfigured(4) && IsSecondaryAAxisConfigured(5)) list.Add(6);
        if (IsSecondaryZAxisConfigured(6) && IsSecondaryAAxisConfigured(7)) list.Add(8);
        return list.ToArray();
    }

    private double ClampAxisTarget(short axisNum, double rawTarget)
    {
        double maxW = _profile.TableWidthMm > 0 ? _profile.TableWidthMm : 2500.0;
        double maxH = _profile.TableHeightMm > 0 ? _profile.TableHeightMm : 1600.0;
        var cfg = GetAxisConfig(axisNum - 1);
        double maxZTravel = axisNum is 3 or 5 or 7 ? Math.Max(80.0, cfg.MaxTravel) : 80.0;
        bool isHomed;
        lock (_stateLock) isHomed = _state.IsHomed;

        if (!isHomed)
        {
            return axisNum switch
            {
                1 => Math.Clamp(rawTarget, -maxW, maxW),
                2 => Math.Clamp(rawTarget, -maxH, maxH),
                3 or 5 or 7 => Math.Clamp(rawTarget, -60.0, maxZTravel),
                _ => rawTarget
            };
        }

        return axisNum switch
        {
            1 => Math.Clamp(rawTarget, 0.0, maxW),
            2 => Math.Clamp(rawTarget, 0.0, maxH),
            3 or 5 or 7 => Math.Clamp(rawTarget, -50.0, Math.Max(60.0, cfg.MaxTravel)),
            _ => rawTarget
        };
    }

    private AxisConfig GetAxisConfig(int zeroBasedIndex)
    {
        var byIndex = _profile.Axes.FirstOrDefault(a => a.Index == zeroBasedIndex);
        if (byIndex != null)
            return byIndex;
        if (zeroBasedIndex >= 0 && zeroBasedIndex < _profile.Axes.Count)
            return _profile.Axes[zeroBasedIndex];
        return new AxisConfig { Index = zeroBasedIndex, PulseStep = 100.0, DirFlag = 1, HomeDir = 1, HomingSpeed = 5.0, ManualAcc = 1.0, ManualDec = 0.8 };
    }

    private int MmToPulses(int zeroBasedIndex, double mm)
    {
        var cfg = GetAxisConfig(zeroBasedIndex);
        double step = cfg.PulseStep > 0 ? cfg.PulseStep : 100.0;
        int dir = cfg.DirFlag >= 0 ? 1 : -1;
        return (int)Math.Round(mm * step * dir);
    }

    private double PulsesToMm(int zeroBasedIndex, double pulses)
    {
        var cfg = GetAxisConfig(zeroBasedIndex);
        double step = cfg.PulseStep > 0 ? cfg.PulseStep : 100.0;
        int dir = cfg.DirFlag >= 0 ? 1 : -1;
        return pulses / (step * dir);
    }

    private MachineRunState GetRunStateUnsafe()
    {
        lock (_stateLock) return _state.RunState;
    }

    private void SetStatus(MachineRunState runState, string msg)
    {
        lock (_stateLock)
        {
            _state.RunState = runState;
            _state.StatusMessage = msg;
        }
        Notify();
    }

    private void StartWatchdog()
    {
        _watchdogCts?.Cancel();
        _watchdogCts = new CancellationTokenSource();
        var ct = _watchdogCts.Token;
        _watchdogTask = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    PollHardwareOnce();
                    await Task.Delay(50, ct);
                }
                catch (OperationCanceledException) { break; }
                catch { }
            }
        }, ct);
    }

    private async Task StopWatchdogAsync()
    {
        _watchdogCts?.Cancel();
        if (_watchdogTask != null)
        {
            try { await _watchdogTask; } catch { }
            _watchdogTask = null;
        }
        _watchdogCts?.Dispose();
        _watchdogCts = null;
    }

    private void Notify() => StateChanged?.Invoke(GetState());

    public void Dispose()
    {
        _jobCts?.Cancel();
        _watchdogCts?.Cancel();
        try
        {
            _spindle.Dispose();
            lock (_hwLock)
            {
                if (GetRunStateUnsafe() != MachineRunState.Disconnected)
                {
                    _gts.Stop(0xFF, 0xFF);
                    TurnOffCriticalOutputsLocked();
                    for (short ax = 1; ax <= 8; ax++)
                        _gts.AxisOff(ax);
                    if (_extMdlOpened)
                    {
                        _gts.CloseExtMdl();
                        _extMdlOpened = false;
                    }
                    _gts.Close();
                }
            }
        }
        catch { }
        _watchdogCts?.Dispose();
        _jobCts?.Dispose();
    }
}
