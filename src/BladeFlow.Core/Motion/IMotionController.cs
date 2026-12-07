using System;
using System.Threading;
using System.Threading.Tasks;
using BladeFlow.Core.Models;

namespace BladeFlow.Core.Motion;

public enum ControllerMode
{
    Simulation,
    GtsHardware
}

public enum MachineRunState
{
    Disconnected,
    Idle,
    Homing,
    Running,
    Paused,
    EmergencyStop,
    Alarm
}

public sealed class HardwareSafetyOptions
{
    public bool MonitorOnly { get; set; } = true;
    public int SpeedLimitPercent { get; set; } = 10;
    public bool EStopActiveLow { get; set; } = true;
    public bool CollisionActiveLow { get; set; } = false;
    public bool OutputsActiveLow { get; set; } = true;
    public bool RequireHomingBeforeCut { get; set; } = false;
    public short CardNumber { get; set; } = 0;

    public HardwareSafetyOptions Normalize() => new()
    {
        MonitorOnly = MonitorOnly,
        SpeedLimitPercent = Math.Clamp(SpeedLimitPercent, 5, 100),
        EStopActiveLow = EStopActiveLow,
        CollisionActiveLow = CollisionActiveLow,
        OutputsActiveLow = OutputsActiveLow,
        RequireHomingBeforeCut = RequireHomingBeforeCut,
        CardNumber = CardNumber
    };
}

public sealed class JobExecutionOptions
{
    public bool DryRun { get; set; } = false;
    public bool ApplyHeightMap { get; set; } = false;
    public int RepeatCount { get; set; } = 1;
    public double ConveyorAdvanceMm { get; set; } = 0.0;

    public JobExecutionOptions Normalize() => new()
    {
        DryRun = DryRun,
        ApplyHeightMap = ApplyHeightMap,
        RepeatCount = Math.Clamp(RepeatCount, 1, 999),
        ConveyorAdvanceMm = Math.Max(0.0, ConveyorAdvanceMm)
    };
}

public sealed class DigitalIoSnapshot
{
    public bool EStopActive { get; set; }
    public bool CollisionTriggered { get; set; }
    public bool VacuumMasterOn { get; set; }
    public bool[] VacuumZonesOn { get; set; } = new bool[4];
    public bool SpindleOn { get; set; }
    public int SpindleRpm { get; set; }
    public bool ConveyorMoving { get; set; }
    public bool PenDown { get; set; }
    public bool EotOn { get; set; }
    public bool LaserOn { get; set; }
    public bool BlowbackOn { get; set; }
    public bool ExtMdlOpened { get; set; }
    public bool ExtMdlConfigFound { get; set; }
    public bool ExtMdlActiveLow { get; set; } = true;
    public string? ExtMdlStatusDetail { get; set; }

    // Raw hardware diagnostics (Phase 2)
    public int RawDiMask { get; set; }
    public int RawDoMask { get; set; }
    public int LimitPosMask { get; set; }
    public int LimitNegMask { get; set; }
    public int HomeMask { get; set; }
    public int AlarmMask { get; set; }
    public int[] AxisStatusMasks { get; set; } = new int[8];
}

public sealed class ControllerState
{
    public ControllerMode Mode { get; set; } = ControllerMode.Simulation;
    public MachineRunState RunState { get; set; } = MachineRunState.Disconnected;
    public bool IsHomed { get; set; }
    public bool ServoEnabled { get; set; }
    public bool MonitorOnly { get; set; } = true;
    public int SpeedLimitPercent { get; set; } = 10;
    public bool EStopActiveLow { get; set; } = true;
    public bool OutputsActiveLow { get; set; } = true;
    public string? GtsDllPath { get; set; }

    // Phase 3 calibration & dry-run state
    public double CalibratedToolZ { get; set; }
    public bool DryRunActive { get; set; }
    public bool LaserPreviewActive { get; set; }

    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; } = 10.0;
    public double Z2 { get; set; } = 10.0;
    public double Z3 { get; set; } = 10.0;
    public double AngleDeg { get; set; }
    public double Angle2Deg { get; set; }
    public double Angle3Deg { get; set; }
    public double ConveyorPosMm { get; set; }
    public double WorkOriginX { get; set; }
    public double WorkOriginY { get; set; }
    public int ActiveSegmentIndex { get; set; } = -1;
    public int TotalSegments { get; set; }
    public double JobProgress { get; set; }
    public string StatusMessage { get; set; } = "Desligado";
    public DigitalIoSnapshot Io { get; set; } = new();
}

public sealed class HeightMapScanRequest
{
    public bool IsLocal { get; set; }
    public double StartX { get; set; }
    public double StartY { get; set; }
    public double SizeX { get; set; } = 1000.0;
    public double SizeY { get; set; } = 1000.0;
    public int CountX { get; set; } = 10;
    public int CountY { get; set; } = 10;
    public int MeasureMode { get; set; } = 1;
    public int SensorPort { get; set; } = 15;
    public bool ActivateVacuum { get; set; } = true;
}

public sealed class HeightMapScanProgress
{
    public bool Active { get; set; }
    public bool IsLocal { get; set; }
    public int CurrentPoint { get; set; }
    public int TotalPoints { get; set; }
    public int Ix { get; set; }
    public int Iy { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double MeasuredZ { get; set; }
    public double MinZ { get; set; }
    public double MaxZ { get; set; }
    public string StatusMessage { get; set; } = string.Empty;
}

public interface IMotionController : IDisposable
{
    ControllerMode Mode { get; }
    ControllerState GetState();
    event Action<ControllerState>? StateChanged;

    Task<bool> ConnectAsync(MachineProfile profile);
    Task DisconnectAsync();
    bool SetServoEnabled(bool enabled);
    void UpdateSafetyOptions(HardwareSafetyOptions options);
    Task<bool> HomeAllAsync(CancellationToken ct = default);
    Task<bool> HomeAxesAsync(string scope, CancellationToken ct = default);
    Task<bool> JogAsync(string axis, double deltaMm, double speedMmPerSec, CancellationToken ct = default);
    Task<bool> MoveToAsync(double x, double y, double z, double speedMmPerSec, CancellationToken ct = default);
    Task SetWorkOriginHereAsync();
    Task<bool> MeasureToolHeightAsync(int headIndex = 0);
    Task<HeightMapGrid?> ScanHeightMapAsync(
        HeightMapScanRequest request,
        Action<HeightMapScanProgress>? onProgress = null,
        CancellationToken cancellationToken = default);
    Task StopAsync();
    void EmergencyStop();
    bool ResetAlarm();
    void SetVacuumMaster(bool enabled);
    void SetVacuumZone(int zoneIndex, bool enabled);
    void SetVacuumZoneCount(int zoneCount);
    void SetSpindle(bool enabled, int rpm);
    void SetEot(bool enabled);
    void SetLaser(bool enabled);
    void SetBlowback(bool enabled);
    Task<bool> FeedConveyorAsync(double distanceMm, double speedMmPerSec, CancellationToken ct = default);
    Task<bool> RunLaserFramePreviewAsync(double minX, double minY, double maxX, double maxY, double speedMmPerSec = 120.0, CancellationToken ct = default);
    Task<bool> ExecutePlanAsync(CutPlan plan, CancellationToken ct = default);
    Task<bool> ExecutePlanAsync(CutPlan plan, JobExecutionOptions? options, CancellationToken ct = default);
    void Pause();
    void Resume();
    void SetDigitalOutput(int bit, bool value);
}
