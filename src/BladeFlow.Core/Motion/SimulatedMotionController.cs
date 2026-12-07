using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BladeFlow.Core.Config;
using BladeFlow.Core.Models;

namespace BladeFlow.Core.Motion;

/// <summary>
/// Real-time virtual CNC motion controller enforcing machine profile soft limits,
/// E-Stop safety interlocks, vacuum zones, conveyor feed, dry-run, and animated cut-plan execution.
/// </summary>
public sealed class SimulatedMotionController : IMotionController
{
    private readonly object _gate = new();
    private readonly ControllerState _state = new()
    {
        Mode = ControllerMode.Simulation,
        RunState = MachineRunState.Disconnected,
        ServoEnabled = true,
        MonitorOnly = false,
        SpeedLimitPercent = 100,
        StatusMessage = "Simulador pronto"
    };

    private MachineProfile _profile = new();
    private HardwareSafetyOptions _options = new() { MonitorOnly = false, SpeedLimitPercent = 100 };
    private CancellationTokenSource? _jobCts;
    private volatile bool _paused;

    public ControllerMode Mode => ControllerMode.Simulation;
    public event Action<ControllerState>? StateChanged;

    public ControllerState GetState()
    {
        lock (_gate)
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
        bool extCfgFound = false;
        bool extActiveLow = _options.OutputsActiveLow;
        string extDetail = "tps_extmdl.cfg ausente na pasta da máquina";
        if (!string.IsNullOrWhiteSpace(profile.SourceFolderPath))
        {
            string extCfgPath = Path.Combine(profile.SourceFolderPath, "tps_extmdl.cfg");
            if (!File.Exists(extCfgPath))
                extCfgPath = Path.Combine(profile.SourceFolderPath, "ExtModule.cfg");

            if (File.Exists(extCfgPath))
            {
                extCfgFound = true;
                var defOutputs = TpsParametersParser.ParseExtMdlDefaultOutputs(extCfgPath);
                short mod = (short)Math.Clamp(profile.Ports.VacuumExtModuleIndex, 0, 7);
                if (defOutputs.TryGetValue(mod, out ushort mask))
                    extActiveLow = mask != 0;
                extDetail = $"{Path.GetFileName(extCfgPath)} pronto para GTS";
            }
        }

        lock (_gate)
        {
            _profile = profile;
            int zoneCount = Math.Clamp(Math.Max(1, profile.VacuumZonesX) * Math.Max(1, profile.VacuumZonesY), 1, 32);
            _state.Io.VacuumZonesOn = new bool[zoneCount];
            _state.Io.ExtMdlConfigFound = extCfgFound;
            _state.Io.ExtMdlOpened = false;
            _state.Io.ExtMdlActiveLow = extActiveLow;
            _state.Io.ExtMdlStatusDetail = extDetail;
            _state.RunState = MachineRunState.Idle;
            _state.ServoEnabled = !_options.MonitorOnly;
            _state.MonitorOnly = _options.MonitorOnly;
            _state.SpeedLimitPercent = _options.SpeedLimitPercent;
            _state.Io.EStopActive = false;
            _state.StatusMessage = $"Simulador ligado ({profile.Name})";
        }
        Notify();
        return Task.FromResult(true);
    }

    public Task DisconnectAsync()
    {
        _jobCts?.Cancel();
        lock (_gate)
        {
            _state.RunState = MachineRunState.Disconnected;
            _state.IsHomed = false;
            _state.ServoEnabled = false;
            _state.Io.VacuumMasterOn = false;
            _state.Io.SpindleOn = false;
            _state.Io.EotOn = false;
            _state.Io.LaserOn = false;
            _state.Io.BlowbackOn = false;
            _state.LaserPreviewActive = false;
            _state.StatusMessage = "Simulador desligado";
        }
        Notify();
        return Task.CompletedTask;
    }

    public bool SetServoEnabled(bool enabled)
    {
        lock (_gate)
        {
            if (_state.Io.EStopActive && enabled) return false;
            _state.ServoEnabled = enabled;
            _state.StatusMessage = enabled ? "Servos ligados (Simulação)" : "Servos desligados";
        }
        Notify();
        return true;
    }

    public void UpdateSafetyOptions(HardwareSafetyOptions options)
    {
        lock (_gate)
        {
            _options = options.Normalize();
            _state.MonitorOnly = _options.MonitorOnly;
            _state.SpeedLimitPercent = _options.SpeedLimitPercent;
            _state.EStopActiveLow = _options.EStopActiveLow;
            _state.OutputsActiveLow = _options.OutputsActiveLow;
            if (_options.MonitorOnly) _state.ServoEnabled = false;
        }
        Notify();
    }

    public Task<bool> HomeAllAsync(CancellationToken ct = default)
        => HomeAxesAsync("ALL", ct);

    public async Task<bool> HomeAxesAsync(string scope, CancellationToken ct = default)
    {
        string norm = string.IsNullOrWhiteSpace(scope) ? "ALL" : scope.Trim().ToUpperInvariant();
        if (norm is not ("XY" or "Z" or "ZA" or "ALL"))
            norm = "ALL";

        bool monitorBlocked = false;
        lock (_gate)
        {
            if (_state.RunState == MachineRunState.EmergencyStop || _state.RunState == MachineRunState.Disconnected)
                return false;
            if (_state.MonitorOnly)
            {
                _state.StatusMessage = "Modo Só Leitura activo — desactive para movimentar";
                monitorBlocked = true;
            }
            else
            {
                _state.RunState = MachineRunState.Homing;
                _state.StatusMessage = norm switch
                {
                    "XY" => "A executar Reset XY...",
                    "Z" => "A executar Reset Z...",
                    "ZA" => "A executar Reset Z/A...",
                    _ => "A executar Homing aos eixos..."
                };
            }
        }
        Notify();
        if (monitorBlocked)
            return false;

        await Task.Delay(120, ct);

        lock (_gate)
        {
            if (_state.Io.EStopActive) return false;
            switch (norm)
            {
                case "XY":
                    _state.X = 0;
                    _state.Y = 0;
                    if (_state.Z < 10.0) _state.Z = 10.0;
                    if (_state.Z2 < 10.0) _state.Z2 = 10.0;
                    if (_state.Z3 < 10.0) _state.Z3 = 10.0;
                    _state.IsHomed = true;
                    _state.StatusMessage = "Reset XY concluído (X:0, Y:0)";
                    break;
                case "Z":
                    _state.Z = 10.0;
                    _state.Z2 = 10.0;
                    _state.Z3 = 10.0;
                    _state.StatusMessage = "Reset Z concluído (Z1/Z2/Z3: 10.0)";
                    break;
                case "ZA":
                    _state.Z = 10.0;
                    _state.Z2 = 10.0;
                    _state.Z3 = 10.0;
                    _state.AngleDeg = 0;
                    _state.Angle2Deg = 0;
                    _state.Angle3Deg = 0;
                    _state.StatusMessage = "Reset Z/A concluído (Z:10.0, A:0°)";
                    break;
                default:
                    _state.X = 0;
                    _state.Y = 0;
                    _state.Z = 10.0;
                    _state.Z2 = 10.0;
                    _state.Z3 = 10.0;
                    _state.AngleDeg = 0;
                    _state.Angle2Deg = 0;
                    _state.Angle3Deg = 0;
                    _state.IsHomed = true;
                    _state.StatusMessage = "Homing concluído (Origem máquina 0, 0)";
                    break;
            }
            _state.RunState = MachineRunState.Idle;
        }
        Notify();
        return true;
    }

    public Task<bool> JogAsync(string axis, double deltaMm, double speedMmPerSec, CancellationToken ct = default)
    {
        bool blockedWithNotification = false;
        lock (_gate)
        {
            if (_state.RunState is MachineRunState.EmergencyStop or MachineRunState.Disconnected or MachineRunState.Running)
                return Task.FromResult(false);
            if (_state.MonitorOnly)
            {
                _state.StatusMessage = "Modo Só Leitura activo — desactive para movimentar";
                blockedWithNotification = true;
            }
            else if (!_state.ServoEnabled)
            {
                _state.StatusMessage = "Active os servos antes de movimentar";
                blockedWithNotification = true;
            }
            else
            {
                double maxX = _profile.TableWidthMm > 0 ? _profile.TableWidthMm : 2500.0;
                double maxY = _profile.TableHeightMm > 0 ? _profile.TableHeightMm : 1600.0;

                switch (axis.ToUpperInvariant())
                {
                    case "X": _state.X = Math.Clamp(_state.X + deltaMm, 0.0, maxX); break;
                    case "Y": _state.Y = Math.Clamp(_state.Y + deltaMm, 0.0, maxY); break;
                    case "Z":
                    case "Z1": _state.Z = Math.Clamp(_state.Z + deltaMm, -50.0, 80.0); break;
                    case "Z2": _state.Z2 = Math.Clamp(_state.Z2 + deltaMm, -50.0, 80.0); break;
                    case "Z3": _state.Z3 = Math.Clamp(_state.Z3 + deltaMm, -50.0, 80.0); break;
                    case "A":
                    case "A1": _state.AngleDeg = ((_state.AngleDeg + deltaMm) % 360.0 + 360.0) % 360.0; break;
                    case "A2": _state.Angle2Deg = ((_state.Angle2Deg + deltaMm) % 360.0 + 360.0) % 360.0; break;
                    case "A3": _state.Angle3Deg = ((_state.Angle3Deg + deltaMm) % 360.0 + 360.0) % 360.0; break;
                }
                string zLabel = axis.ToUpperInvariant() switch
                {
                    "Z2" => $"Z2:{_state.Z2:0.0}",
                    "Z3" => $"Z3:{_state.Z3:0.0}",
                    _ => $"Z:{_state.Z:0.0}"
                };
                _state.StatusMessage = $"Jog {axis.ToUpperInvariant()} ({speedMmPerSec:0} mm/s) → X:{_state.X:0.0} Y:{_state.Y:0.0} {zLabel}";
            }
        }
        Notify();
        return Task.FromResult(!blockedWithNotification);
    }

    public Task<bool> MoveToAsync(double x, double y, double z, double speedMmPerSec, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_state.RunState is MachineRunState.EmergencyStop or MachineRunState.Disconnected)
                return Task.FromResult(false);
            if (_state.MonitorOnly || !_state.ServoEnabled)
                return Task.FromResult(false);

            double maxX = _profile.TableWidthMm > 0 ? _profile.TableWidthMm : 2500.0;
            double maxY = _profile.TableHeightMm > 0 ? _profile.TableHeightMm : 1600.0;
            _state.X = Math.Clamp(x, 0.0, maxX);
            _state.Y = Math.Clamp(y, 0.0, maxY);
            _state.Z = Math.Clamp(z, -50.0, 60.0);
        }
        Notify();
        return Task.FromResult(true);
    }

    public Task SetWorkOriginHereAsync()
    {
        lock (_gate)
        {
            _state.WorkOriginX = _state.X;
            _state.WorkOriginY = _state.Y;
            _state.StatusMessage = $"Origem de trabalho definida em ({_state.WorkOriginX:0.0}, {_state.WorkOriginY:0.0})";
        }
        Notify();
        return Task.CompletedTask;
    }

    public async Task<bool> MeasureToolHeightAsync(int headIndex = 0)
    {
        lock (_gate)
        {
            if (_state.RunState is MachineRunState.EmergencyStop or MachineRunState.Disconnected)
                return false;
            _state.StatusMessage = $"AKI T{headIndex + 1}: a medir altura da ferramenta em ({_profile.AutoToolHeightX:0.0}, {_profile.AutoToolHeightY:0.0})...";
        }
        Notify();
        await Task.Delay(120);
        lock (_gate)
        {
            _state.CalibratedToolZ = -2.5;
            if (headIndex == 1) _state.Z2 = 10.0;
            else if (headIndex == 2) _state.Z3 = 10.0;
            else _state.Z = 10.0;
            _state.StatusMessage = $"Altura T{headIndex + 1} calibrada (AKI Z = {_state.CalibratedToolZ:0.00} mm)";
        }
        Notify();
        return true;
    }

    public Task StopAsync()
    {
        _paused = false;
        _jobCts?.Cancel();
        lock (_gate)
        {
            if (_state.RunState != MachineRunState.EmergencyStop && _state.RunState != MachineRunState.Disconnected)
                _state.RunState = MachineRunState.Idle;
            _state.DryRunActive = false;
            _state.LaserPreviewActive = false;
            _state.Io.SpindleOn = false;
            _state.Io.PenDown = false;
            _state.Io.EotOn = false;
            _state.Io.LaserOn = false;
            _state.Io.ConveyorMoving = false;
            _state.StatusMessage = "Movimento parado";
        }
        Notify();
        return Task.CompletedTask;
    }

    public void EmergencyStop()
    {
        _paused = false;
        _jobCts?.Cancel();
        lock (_gate)
        {
            _state.RunState = MachineRunState.EmergencyStop;
            _state.ServoEnabled = false;
            _state.DryRunActive = false;
            _state.LaserPreviewActive = false;
            _state.Io.EStopActive = true;
            _state.Io.SpindleOn = false;
            _state.Io.SpindleRpm = 0;
            _state.Io.VacuumMasterOn = false;
            _state.Io.ConveyorMoving = false;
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
        lock (_gate)
        {
            _state.Io.EStopActive = false;
            _state.Io.CollisionTriggered = false;
            if (_state.RunState is MachineRunState.EmergencyStop or MachineRunState.Alarm)
            {
                _state.RunState = MachineRunState.Idle;
                _state.StatusMessage = "Alarme limpo — máquina pronta";
            }
        }
        Notify();
        return true;
    }

    public void SetVacuumMaster(bool enabled)
    {
        lock (_gate)
        {
            if (_state.Io.EStopActive) return;
            if (enabled)
            {
                _state.Io.BlowbackOn = false;
                SyncDoBit(_profile.Ports.BlowbackPort, false);
            }
            _state.Io.VacuumMasterOn = enabled;
            if (enabled && _state.Io.VacuumZonesOn.Length > 0 && !_state.Io.VacuumZonesOn.Any(z => z))
                _state.Io.VacuumZonesOn[0] = true;
            SyncDoBit(_profile.Ports.VacuumPumpPort, enabled);
            _state.StatusMessage = enabled ? "Bomba de vácuo ligada" : "Bomba de vácuo desligada";
        }
        Notify();
    }

    public void SetBlowback(bool enabled)
    {
        lock (_gate)
        {
            if (_state.Io.EStopActive && enabled) return;
            if (enabled)
            {
                _state.Io.VacuumMasterOn = false;
                SyncDoBit(_profile.Ports.VacuumPumpPort, false);
            }
            _state.Io.BlowbackOn = enabled;
            SyncDoBit(_profile.Ports.BlowbackPort, enabled);
            _state.StatusMessage = enabled ? "Sopro inverso (Blowback) ligado" : "Sopro inverso (Blowback) desligado";
        }
        Notify();
    }

    public void SetVacuumZoneCount(int zoneCount)
    {
        int count = Math.Clamp(zoneCount, 1, 32);
        lock (_gate)
        {
            var next = new bool[count];
            Array.Copy(_state.Io.VacuumZonesOn, next, Math.Min(_state.Io.VacuumZonesOn.Length, count));
            _state.Io.VacuumZonesOn = next;
        }
        Notify();
    }

    public void SetVacuumZone(int zoneIndex, bool enabled)
    {
        lock (_gate)
        {
            if (zoneIndex < 0 || zoneIndex >= _state.Io.VacuumZonesOn.Length) return;
            _state.Io.VacuumZonesOn[zoneIndex] = enabled;
            if (zoneIndex < _profile.Ports.VacuumZonePorts.Count)
                SyncDoBit(_profile.Ports.VacuumZonePorts[zoneIndex], enabled);
            _state.StatusMessage = $"Zona de vácuo {zoneIndex + 1}: {(enabled ? "ON" : "OFF")}";
        }
        Notify();
    }

    public void SetSpindle(bool enabled, int rpm)
    {
        lock (_gate)
        {
            if (_state.Io.EStopActive && enabled) return;
            _state.Io.SpindleOn = enabled;
            _state.Io.SpindleRpm = enabled ? Math.Clamp(rpm, 3000, 60000) : 0;
            SyncDoBit(_profile.Ports.SpindlePort, enabled);
            _state.StatusMessage = enabled ? $"Fresa ligada a {_state.Io.SpindleRpm} RPM" : "Fresa desligada";
        }
        Notify();
    }

    public async Task<bool> FeedConveyorAsync(double distanceMm, double speedMmPerSec, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_state.RunState is MachineRunState.EmergencyStop or MachineRunState.Disconnected)
                return false;
            _state.Io.ConveyorMoving = true;
            _state.StatusMessage = $"Tapete: a deslocar {distanceMm:+0.0;-0.0} mm...";
        }
        Notify();

        await Task.Delay(80, ct);

        lock (_gate)
        {
            _state.ConveyorPosMm += distanceMm;
            _state.Io.ConveyorMoving = false;
            _state.StatusMessage = $"Tapete concluído (posição acumulada: {_state.ConveyorPosMm:0.0} mm)";
        }
        Notify();
        return true;
    }

    public Task<bool> ExecutePlanAsync(CutPlan plan, CancellationToken ct = default)
        => ExecutePlanAsync(plan, null, ct);

    public async Task<bool> ExecutePlanAsync(CutPlan plan, JobExecutionOptions? options, CancellationToken ct = default)
    {
        if (plan.Segments.Count == 0) return false;
        var jobOpts = (options ?? new JobExecutionOptions()).Normalize();

        _jobCts?.Cancel();
        _jobCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var linkedCt = _jobCts.Token;
        _paused = false;

        lock (_gate)
        {
            if (_state.RunState == MachineRunState.EmergencyStop || _state.RunState == MachineRunState.Disconnected)
                return false;
            _state.RunState = MachineRunState.Running;
            _state.DryRunActive = jobOpts.DryRun;
            _state.ActiveSegmentIndex = 0;
            _state.TotalSegments = plan.Segments.Count;
            _state.JobProgress = 0.0;
            _state.StatusMessage = jobOpts.DryRun ? "Simulação Corte no Ar (Z seguro)..." : "A executar trabalho em simulação...";
        }
        Notify();

        try
        {
            for (int rep = 0; rep < jobOpts.RepeatCount; rep++)
            {
                if (rep > 0 && jobOpts.ConveyorAdvanceMm > 0)
                {
                    await FeedConveyorAsync(jobOpts.ConveyorAdvanceMm, 40.0, linkedCt);
                }

                for (int i = 0; i < plan.Segments.Count; i++)
                {
                    linkedCt.ThrowIfCancellationRequested();
                    while (_paused)
                    {
                        linkedCt.ThrowIfCancellationRequested();
                        await Task.Delay(40, linkedCt);
                    }

                    var seg = plan.Segments[i];
                    double dist = Math.Sqrt((seg.X2 - seg.X1) * (seg.X2 - seg.X1) + (seg.Y2 - seg.Y1) * (seg.Y2 - seg.Y1));
                    double speed = Math.Max(20.0, seg.SpeedMmPerSec * (_options.SpeedLimitPercent / 100.0));
                    int steps = seg.Type == MotionSegmentType.Cut || seg.Type == MotionSegmentType.Rapid
                        ? Math.Clamp((int)Math.Ceiling(dist / 35.0), 1, 10)
                        : 1;

                    for (int s = 1; s <= steps; s++)
                    {
                        linkedCt.ThrowIfCancellationRequested();
                        while (_paused)
                        {
                            linkedCt.ThrowIfCancellationRequested();
                            await Task.Delay(40, linkedCt);
                        }

                        double t = (double)s / steps;
                        lock (_gate)
                        {
                            if (_state.Io.EStopActive) return false;
                            _state.X = seg.X1 + (seg.X2 - seg.X1) * t;
                            _state.Y = seg.Y1 + (seg.Y2 - seg.Y1) * t;
                            _state.Z = jobOpts.DryRun ? 10.0 : seg.Z;
                            _state.AngleDeg = seg.TangentialAngleDeg;
                            _state.ActiveSegmentIndex = i;
                            _state.JobProgress = (rep + (i + t) / plan.Segments.Count) / jobOpts.RepeatCount;
                            _state.Io.PenDown = !jobOpts.DryRun && (seg.Type == MotionSegmentType.Cut || seg.Type == MotionSegmentType.ToolDown);
                            if (!jobOpts.DryRun && seg.Type == MotionSegmentType.SpindleOn) { _state.Io.SpindleOn = true; _state.Io.SpindleRpm = 24000; }
                            else if (seg.Type == MotionSegmentType.SpindleOff) { _state.Io.SpindleOn = false; _state.Io.SpindleRpm = 0; }
                        }
                        Notify();
                        if (steps > 1)
                            await Task.Delay(Math.Clamp((int)(dist / speed / steps * 150), 8, 25), linkedCt);
                    }
                }
            }

            lock (_gate)
            {
                _state.RunState = MachineRunState.Idle;
                _state.DryRunActive = false;
                _state.JobProgress = 1.0;
                _state.Z = 10.0;
                _state.Io.PenDown = false;
                _state.Io.SpindleOn = false;
                _state.StatusMessage = "Simulação concluída com sucesso";
            }
            Notify();
            return true;
        }
        catch (OperationCanceledException)
        {
            lock (_gate)
            {
                if (_state.RunState != MachineRunState.EmergencyStop)
                    _state.RunState = MachineRunState.Idle;
                _state.DryRunActive = false;
                _state.Io.PenDown = false;
                _state.Io.SpindleOn = false;
            }
            Notify();
            return false;
        }
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (_state.RunState == MachineRunState.Running)
            {
                _paused = true;
                _state.RunState = MachineRunState.Paused;
                _state.StatusMessage = "Trabalho em pausa";
            }
        }
        Notify();
    }

    public void Resume()
    {
        lock (_gate)
        {
            if (_state.RunState == MachineRunState.Paused)
            {
                _paused = false;
                _state.RunState = MachineRunState.Running;
                _state.StatusMessage = "A retomar trabalho...";
            }
        }
        Notify();
    }

    public void SetDigitalOutput(int bit, bool value)
    {
        lock (_gate)
        {
            SyncDoBit(bit, value);
        }
        Notify();
    }

    public void SetEot(bool enabled)
    {
        lock (_gate)
        {
            if (_state.Io.EStopActive && enabled) return;
            _state.Io.EotOn = enabled;
            if (_profile.Ports.EotPort > 0)
                SyncDoBit(_profile.Ports.EotPort, enabled);
            _state.StatusMessage = enabled ? "Faca oscilante EOT ligada" : "Faca oscilante EOT desligada";
        }
        Notify();
    }

    public void SetLaser(bool enabled)
    {
        lock (_gate)
        {
            if (_state.Io.EStopActive && enabled) return;
            if (_profile.Ports.LaserPort <= 0)
            {
                _state.Io.LaserOn = false;
                _state.StatusMessage = "Ponteiro laser com alimentação fixa (sem relé DO configurado)";
            }
            else
            {
                _state.Io.LaserOn = enabled;
                SyncDoBit(_profile.Ports.LaserPort, enabled);
                _state.StatusMessage = enabled ? "Ponteiro laser ligado" : "Ponteiro laser desligado";
            }
        }
        Notify();
    }

    public async Task<bool> RunLaserFramePreviewAsync(
        double minX,
        double minY,
        double maxX,
        double maxY,
        double speedMmPerSec = 120.0,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_state.RunState is MachineRunState.EmergencyStop or MachineRunState.Disconnected)
                return false;
            if (_state.MonitorOnly)
            {
                _state.StatusMessage = "Modo Só Leitura activo — desactive para movimentar";
                return false;
            }
        }

        _jobCts?.Cancel();
        _jobCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var linkedCt = _jobCts.Token;

        double maxW = _profile.TableWidthMm > 0 ? _profile.TableWidthMm : 2500.0;
        double maxH = _profile.TableHeightMm > 0 ? _profile.TableHeightMm : 1600.0;

        double x0, y0, x1, y1;
        lock (_gate)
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
            _state.Io.PenDown = false;
            _state.Io.EotOn = false;
            if (_profile.Ports.EotPort > 0)
                SyncDoBit(_profile.Ports.EotPort, false);
            _state.Io.LaserOn = true;
            if (_profile.Ports.LaserPort > 0)
                SyncDoBit(_profile.Ports.LaserPort, true);
            _state.Z = 10.0;
            _state.JobProgress = 0.0;
            _state.StatusMessage = $"Pré-visualização Laser ({x1 - x0:0} × {y1 - y0:0} mm)...";
        }
        Notify();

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
            const int subSteps = 5;
            int totalSteps = (corners.Length - 1) * subSteps;
            int stepCounter = 0;

            for (int c = 0; c < corners.Length - 1; c++)
            {
                var start = corners[c];
                var end = corners[c + 1];
                for (int s = 1; s <= subSteps; s++)
                {
                    linkedCt.ThrowIfCancellationRequested();
                    double t = (double)s / subSteps;
                    stepCounter++;
                    lock (_gate)
                    {
                        if (_state.Io.EStopActive) return false;
                        _state.X = start.X + (end.X - start.X) * t;
                        _state.Y = start.Y + (end.Y - start.Y) * t;
                        _state.Z = 10.0;
                        _state.JobProgress = (double)stepCounter / totalSteps;
                    }
                    Notify();
                    await Task.Delay(20, linkedCt);
                }
            }

            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            lock (_gate)
            {
                _state.Io.LaserOn = false;
                if (_profile.Ports.LaserPort > 0)
                    SyncDoBit(_profile.Ports.LaserPort, false);
                _state.LaserPreviewActive = false;
                _state.JobProgress = 0.0;
                if (_state.RunState == MachineRunState.Running)
                {
                    _state.RunState = MachineRunState.Idle;
                    _state.StatusMessage = "Pré-visualização laser concluída";
                }
            }
            Notify();
        }
    }

    public async Task<HeightMapGrid?> ScanHeightMapAsync(
        HeightMapScanRequest request,
        Action<HeightMapScanProgress>? onProgress = null,
        CancellationToken cancellationToken = default)
    {
        bool prevVacuum;
        lock (_gate)
        {
            if (_state.RunState is MachineRunState.Disconnected or MachineRunState.EmergencyStop)
                return null;
            prevVacuum = _state.Io.VacuumMasterOn;
            _paused = false;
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
        int delayMs = Math.Clamp(900 / Math.Max(1, totalPoints), 4, 25);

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

        if (request.ActivateVacuum)
            SetVacuumMaster(true);

        lock (_gate)
        {
            _state.RunState = MachineRunState.Running;
            _state.Z = 10.0;
            _state.JobProgress = 0.0;
            _state.StatusMessage = request.IsLocal
                ? $"A mapear área regional ({cx}×{cy} pts)..."
                : $"A mapear altura da mesa ({cx}×{cy} pts)...";
        }
        Notify();

        double minZ = double.PositiveInfinity;
        double maxZ = double.NegativeInfinity;
        int done = 0;

        try
        {
            for (int iy = 0; iy < cy; iy++)
            {
                bool reverseX = iy % 2 == 1;
                for (int step = 0; step < cx; step++)
                {
                    linkedCt.ThrowIfCancellationRequested();
                    int ix = reverseX ? (cx - 1 - step) : step;
                    double px = cx > 1 ? startX + sizeX * ix / (cx - 1) : startX;
                    double py = cy > 1 ? startY + sizeY * iy / (cy - 1) : startY;

                    double measuredZ = 57.60
                        + 0.22 * Math.Sin(px / 420.0) * Math.Cos(py / 380.0)
                        + 0.12 * (px / Math.Max(1.0, maxW) - 0.5)
                        - 0.08 * (py / Math.Max(1.0, maxH) - 0.5);
                    measuredZ = Math.Round(measuredZ, 4);

                    grid.ZValues[ix, iy] = measuredZ;
                    if (measuredZ < minZ) minZ = measuredZ;
                    if (measuredZ > maxZ) maxZ = measuredZ;
                    done++;

                    string msg = $"Leitura mesa {done}/{totalPoints} · ({px:0}, {py:0}) → Z {measuredZ:0.000} mm";
                    lock (_gate)
                    {
                        if (_state.Io.EStopActive) return null;
                        _state.X = px;
                        _state.Y = py;
                        _state.Z = 10.0;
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

                    await Task.Delay(delayMs, linkedCt);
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
                StatusMessage = $"Mapa concluído ({totalPoints} pts, desnível {stats.RangeMm:0.00} mm)"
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
        finally
        {
            if (request.ActivateVacuum && !prevVacuum)
                SetVacuumMaster(false);
            lock (_gate)
            {
                _state.JobProgress = 0.0;
                if (_state.RunState == MachineRunState.Running)
                {
                    _state.RunState = MachineRunState.Idle;
                    _state.StatusMessage = done == totalPoints
                        ? $"Mapa da mesa concluído (Δ {(maxZ - minZ):0.00} mm)"
                        : "Leitura de altura interrompida";
                }
            }
            Notify();
        }
    }

    private void SyncDoBit(int oneBasedPort, bool value)
    {
        if (oneBasedPort is < 1 or > 16) return;
        int mask = 1 << (oneBasedPort - 1);
        if (value) _state.Io.RawDoMask |= mask;
        else _state.Io.RawDoMask &= ~mask;
    }

    private void Notify() => StateChanged?.Invoke(GetState());

    public void Dispose()
    {
        _jobCts?.Cancel();
        _jobCts?.Dispose();
    }
}
