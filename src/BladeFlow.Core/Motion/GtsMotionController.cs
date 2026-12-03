using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BladeFlow.Core.Models;

namespace BladeFlow.Core.Motion;

/// <summary>
/// Live Googoltech GTS-PCIe hardware controller (Phase 2).
/// Provides serialized access to gts.dll, a 20 Hz safety watchdog, monitor-only commissioning mode,
/// speed clamping, safe Z-first homing, trapezoidal jogging, digital I/O polarity handling, and conveyor control.
/// </summary>
public sealed class GtsMotionController : IMotionController
{
    private readonly IGtsApi _gts;
    private readonly object _hwLock = new();
    private readonly object _stateLock = new();

    private MachineProfile _profile = new();
    private HardwareSafetyOptions _options;
    private CancellationTokenSource? _watchdogCts;
    private Task? _watchdogTask;
    private readonly ControllerState _state;

    public GtsMotionController(IGtsApi gtsApi, HardwareSafetyOptions? options = null, string? gtsDllPath = null)
    {
        _gts = gtsApi ?? throw new ArgumentNullException(nameof(gtsApi));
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
                X = _state.X,
                Y = _state.Y,
                Z = _state.Z,
                AngleDeg = _state.AngleDeg,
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
            }

            _gts.ClrSts(1, 8);
        }

        lock (_stateLock)
        {
            _state.RunState = MachineRunState.Idle;
            _state.ServoEnabled = false; // Always require explicit Servo ON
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
        await StopWatchdogAsync();

        lock (_hwLock)
        {
            _gts.Stop(0xFF, 0xFF);
            TurnOffCriticalOutputsLocked();
            for (short ax = 1; ax <= 8; ax++)
                _gts.AxisOff(ax);
            _gts.Close();
        }

        lock (_stateLock)
        {
            _state.RunState = MachineRunState.Disconnected;
            _state.ServoEnabled = false;
            _state.IsHomed = false;
            _state.Io.VacuumMasterOn = false;
            _state.Io.SpindleOn = false;
            _state.Io.PenDown = false;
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
                for (short ax = 1; ax <= 8; ax++)
                {
                    if (_gts.AxisOn(ax) != 0)
                    {
                        for (short rollback = 1; rollback < ax; rollback++)
                            _gts.AxisOff(rollback);
                        SetStatus(MachineRunState.Alarm, $"Falha ao ligar servo do eixo {ax}");
                        return false;
                    }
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

    /// <summary>
    /// Reads all DI/DO registers, dedicated limits/alarms, and 8 axis positions/statuses,
    /// triggering immediate abrupt stop and output cutoff if any safety interlock trips.
    /// </summary>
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
        bool anyServoAlarm = axisSts.Any(s => (s & GtsNativeBridge.STS_ALARM) != 0);

        if (eStop || collision || anyServoAlarm)
        {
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

        lock (_stateLock)
        {
            _state.X = PulsesToMm(0, axisPos[0]);
            _state.Y = PulsesToMm(1, axisPos[1]);
            _state.Z = PulsesToMm(2, axisPos[2]);
            _state.AngleDeg = ((PulsesToMm(3, axisPos[3]) % 360.0) + 360.0) % 360.0;
            _state.ConveyorPosMm = PulsesToMm(7, axisPos[7]);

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
                _state.Io.VacuumMasterOn = false;
                _state.Io.SpindleOn = false;
                _state.Io.PenDown = false;
                _state.StatusMessage = "PARAGEM DE EMERGÊNCIA ACTIVA (DI)";
            }
            else if (collision)
            {
                _state.RunState = MachineRunState.Alarm;
                _state.Io.VacuumMasterOn = false;
                _state.Io.SpindleOn = false;
                _state.StatusMessage = "ALARME: Sensor anticolisão activado";
            }
            else if (anyServoAlarm)
            {
                _state.RunState = MachineRunState.Alarm;
                _state.StatusMessage = "ALARME: Falha no driver servo";
            }
        }
        Notify();
    }

    public async Task<bool> HomeAllAsync(CancellationToken ct = default)
    {
        if (!CanMoveHardware(out var reason))
        {
            SetStatus(GetRunStateUnsafe(), reason);
            return false;
        }

        lock (_stateLock)
        {
            _state.RunState = MachineRunState.Homing;
            _state.StatusMessage = "Homing seguro: a recolher eixo Z primeiro...";
        }
        Notify();

        // Always home Z (axis 3) before X (1), Y (2), and A (4)
        short[] safeOrder = { 3, 1, 2, 4 };
        foreach (short ax in safeOrder)
        {
            if (ct.IsCancellationRequested || IsSafetyTripped())
            {
                await StopAsync();
                return false;
            }

            if (!await HomeSingleAxisAsync(ax, ct))
            {
                SetStatus(MachineRunState.Alarm, $"Falha no homing do eixo {ax}");
                return false;
            }
        }

        lock (_stateLock)
        {
            _state.IsHomed = true;
            _state.RunState = MachineRunState.Idle;
            _state.StatusMessage = "Homing GTS concluído (Z → X → Y → A)";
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
            _gts.ClrSts(axisNum, 1);
            _gts.GetHomePrm(axisNum, out var prm);
            prm.MoveDir = (short)(cfg.HomeDir >= 0 ? 1 : -1);
            prm.VelHigh = velPulsesPerMs;
            prm.VelLow = Math.Max(0.05, velPulsesPerMs * 0.25);
            prm.Acc = Math.Max(0.1, cfg.ManualAcc);
            prm.Dec = Math.Max(0.1, cfg.ManualDec);
            if (_gts.GoHome(axisNum, ref prm) != 0)
                return false;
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

            if (hs.Error != 0) return false;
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
            "Z" => 3,
            "A" => 4,
            "CONVEYOR" => 8,
            _ => 0
        };
        if (axisNum == 0) return false;

        double currentMm = axisNum switch
        {
            1 => GetState().X,
            2 => GetState().Y,
            3 => GetState().Z,
            4 => GetState().AngleDeg,
            8 => GetState().ConveyorPosMm,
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

    public Task<bool> MeasureToolHeightAsync()
    {
        SetStatus(GetRunStateUnsafe(), "Medição automática AKI reservada para a Fase 3");
        return Task.FromResult(false);
    }

    public Task StopAsync()
    {
        lock (_hwLock)
        {
            _gts.Stop(0xFF, 0xFF);
            TurnOffCriticalOutputsLocked();
        }

        lock (_stateLock)
        {
            if (_state.RunState != MachineRunState.EmergencyStop && _state.RunState != MachineRunState.Disconnected)
                _state.RunState = MachineRunState.Idle;
            _state.Io.SpindleOn = false;
            _state.Io.PenDown = false;
            _state.Io.ConveyorMoving = false;
            _state.StatusMessage = "Paragem suave/abrupta executada";
        }
        PollHardwareOnce();
        return Task.CompletedTask;
    }

    public void EmergencyStop()
    {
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
            _state.Io.EStopActive = true;
            _state.Io.VacuumMasterOn = false;
            _state.Io.SpindleOn = false;
            _state.Io.SpindleRpm = 0;
            _state.Io.PenDown = false;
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
        lock (_hwLock) SetOutputPortLocked(_profile.Ports.VacuumPumpPort, enabled);
        lock (_stateLock)
        {
            _state.Io.VacuumMasterOn = enabled;
            _state.StatusMessage = enabled ? "Bomba de vácuo GTS ligada" : "Bomba de vácuo GTS desligada";
        }
        PollHardwareOnce();
    }

    public void SetVacuumZone(int zoneIndex, bool enabled)
    {
        if (zoneIndex < 0 || zoneIndex >= 4 || !CanWriteOutput(enabled)) return;
        int port = zoneIndex < _profile.Ports.VacuumZonePorts.Count ? _profile.Ports.VacuumZonePorts[zoneIndex] : 0;
        if (port > 0)
        {
            lock (_hwLock) SetOutputPortLocked(port, enabled);
        }
        lock (_stateLock)
        {
            _state.Io.VacuumZonesOn[zoneIndex] = enabled;
            _state.StatusMessage = $"Zona vácuo {zoneIndex + 1} (DO {port}): {(enabled ? "ON" : "OFF")}";
        }
        PollHardwareOnce();
    }

    public void SetSpindle(bool enabled, int rpm)
    {
        if (!CanWriteOutput(enabled)) return;
        if (_profile.Ports.SpindlePort > 0)
        {
            lock (_hwLock) SetOutputPortLocked(_profile.Ports.SpindlePort, enabled);
        }
        lock (_stateLock)
        {
            _state.Io.SpindleOn = enabled;
            _state.Io.SpindleRpm = enabled ? Math.Clamp(rpm, 3000, 60000) : 0;
            _state.StatusMessage = enabled ? $"Fresa ligada ({_state.Io.SpindleRpm} RPM)" : "Fresa desligada";
        }
        PollHardwareOnce();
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
    {
        SetStatus(GetRunStateUnsafe(), "Corte interpolado Look-Ahead reservado para a Fase 3 — utilize Simulação ou Controlo Manual");
        return Task.FromResult(false);
    }

    public void Pause() { }
    public void Resume() { }

    public void SetDigitalOutput(int bit, bool value)
    {
        if (bit is < 1 or > 16 || !CanWriteOutput(value)) return;
        lock (_hwLock) SetOutputPortLocked(bit, value);
        PollHardwareOnce();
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

        lock (_hwLock)
        {
            _gts.ClrSts(axisNum, 1);
            if (_gts.PrfTrap(axisNum) != 0) return false;
            _gts.GetTrapPrm(axisNum, out var prm);
            prm.Acc = Math.Max(0.05, cfg.ManualAcc * speedLimit);
            prm.Dec = Math.Max(0.05, cfg.ManualDec * speedLimit);
            prm.VelStart = 0;
            prm.SmoothTime = 20;
            if (_gts.SetTrapPrm(axisNum, ref prm) != 0) return false;
            if (_gts.SetVel(axisNum, velPulsesPerMs) != 0) return false;
            if (_gts.SetPos(axisNum, targetPulses) != 0) return false;
            return _gts.Update(1 << (axisNum - 1)) == 0;
        }
    }

    private async Task WaitForAxisDoneAsync(short axisNum, CancellationToken ct)
    {
        for (int i = 0; i < 200; i++)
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
        foreach (int zPort in _profile.Ports.VacuumZonePorts)
            SetOutputPortLocked(zPort, false);
    }

    private void SetOutputPortLocked(int oneBasedPort, bool active)
    {
        if (oneBasedPort is < 1 or > 16) return;
        // Hardware level: active-low (0 = ON, 1 = OFF) or active-high (1 = ON, 0 = OFF)
        short hwLevel = _options.OutputsActiveLow ? (short)(active ? 0 : 1) : (short)(active ? 1 : 0);
        _gts.SetDoBit(GtsNativeBridge.MC_GPO, (short)oneBasedPort, hwLevel);
    }

    private static bool IsInputActive(int diMask, int oneBasedPort, bool activeLow)
    {
        if (oneBasedPort is < 1 or > 32) return false;
        bool bitHigh = (diMask & (1 << (oneBasedPort - 1))) != 0;
        return activeLow ? !bitHigh : bitHigh;
    }

    private double ClampAxisTarget(short axisNum, double rawTarget) => axisNum switch
    {
        1 => Math.Clamp(rawTarget, 0.0, _profile.TableWidthMm > 0 ? _profile.TableWidthMm : 2500.0),
        2 => Math.Clamp(rawTarget, 0.0, _profile.TableHeightMm > 0 ? _profile.TableHeightMm : 1600.0),
        3 => Math.Clamp(rawTarget, -50.0, 60.0),
        _ => rawTarget
    };

    private AxisConfig GetAxisConfig(int zeroBasedIndex)
    {
        if (zeroBasedIndex >= 0 && zeroBasedIndex < _profile.Axes.Count)
            return _profile.Axes[zeroBasedIndex];
        return new AxisConfig { Index = zeroBasedIndex, PulseStep = 100.0, DirFlag = 1, HomeDir = 1, HomingSpeed = 5.0, ManualAcc = 1.0, ManualDec = 0.8 };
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
                catch { /* Keep watchdog alive */ }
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
        _watchdogCts?.Cancel();
        try
        {
            lock (_hwLock)
            {
                if (GetRunStateUnsafe() != MachineRunState.Disconnected)
                {
                    _gts.Stop(0xFF, 0xFF);
                    TurnOffCriticalOutputsLocked();
                    for (short ax = 1; ax <= 8; ax++)
                        _gts.AxisOff(ax);
                    _gts.Close();
                }
            }
        }
        catch { }
        _watchdogCts?.Dispose();
    }
}
