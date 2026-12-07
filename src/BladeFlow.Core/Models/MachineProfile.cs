using System;
using System.Collections.Generic;

namespace BladeFlow.Core.Models;

public enum MachineModelType
{
    X9_2516,
    S2,
    CZ,
    Custom
}

public enum CutterMode
{
    SingleHead,
    DualHead,
    TripleHead,
    S2_4060,
    S6_1660
}

public sealed class NestingDefaultsConfig
{
    public double SheetMarginMm { get; set; } = 10.0;
    public double PartSpacingMm { get; set; } = 5.0;
    public bool PartInPart { get; set; } = true;
    public bool LoadedFromFile { get; set; }
}

public sealed class MachineFeatures
{
    public bool AirDivision { get; set; }
    public bool Router { get; set; }
    public bool TapeFunction { get; set; }
    public bool GcodeFunction { get; set; }
    public bool CameraEnabled { get; set; } = true;
    public bool HasHeightMapSensor { get; set; }
}

public sealed class AxisConfig
{
    public int Index { get; set; }
    public string Name { get; set; } = string.Empty;
    public double PulseStep { get; set; }
    public double EncodePulseStep { get; set; }
    public double Backlash { get; set; }
    public double HomeOffset { get; set; }
    public double MaxTravel { get; set; }
    public double MinTravel { get; set; }
    public double HomingSpeed { get; set; }
    public double MachiningSpeed { get; set; }
    public int DirFlag { get; set; } = 1;
    public int HomeDir { get; set; } = 1;
    public double ManualAcc { get; set; } = 1.0;
    public double ManualDec { get; set; } = 0.8;
}

public sealed class CutterHeadConfig
{
    public int Index { get; set; }
    public int CurrentTool { get; set; }
    public int CurrentToolIndex { get; set; }
    public string ColorHex { get; set; } = "#22d3ee";
    public bool RotationEnabled { get; set; } = true;

    // Left column (TPS Tool parameters)
    public double AngleWithX { get; set; }
    public double UpCompensation { get; set; }
    public double DownCompensation { get; set; }
    public double CuttingSpeed { get; set; }
    public double UpSpeed { get; set; }
    public double DownSpeed { get; set; }
    public double UpDownFastSpeed { get; set; }
    public double CuttingAcc { get; set; }
    public double ToolUpDownAcc { get; set; }
    public double MaximalDepth { get; set; }
    public double SafeHeight { get; set; } = 10.0;
    public double InclinedAngle { get; set; }
    public double XyAirSpeed { get; set; }
    public double AAxisAirSpeed { get; set; }
    public bool PunchAtCenter { get; set; }

    // Right column (TPS Tool parameters)
    public double EccentricX { get; set; }
    public double EccentricY { get; set; }
    public double WaitTimeBeforeUpMs { get; set; }
    public double WaitTimeAfterUpMs { get; set; }
    public double WaitTimeBeforeDownMs { get; set; }
    public double WaitTimeAfterDownMs { get; set; }
    public double AutoHeightComp { get; set; }
    public double OffsetToLightX { get; set; }
    public double OffsetToLightY { get; set; }
    public double SecondaryOffsetX { get; set; }
    public double SecondaryOffsetY { get; set; }
    public bool VCutRoundEnabled { get; set; }
    public double VCutRoundDepth { get; set; }

    // Legacy / extra metadata
    public double DepthAdd { get; set; }
    public int Sequence { get; set; }
    public bool Active { get; set; }

    public CutterHeadConfig Clone() => (CutterHeadConfig)MemberwiseClone();
}

public sealed class PortMapping
{
    public int StopPort { get; set; }
    public int PausePort { get; set; }
    public int CollisionAvoidancePort { get; set; }
    public int VacuumPumpPort { get; set; }
    public int DualVacuumPumpPort { get; set; }
    public int SpindlePort { get; set; }
    public int PenPort { get; set; }
    public int TapeCutPort { get; set; }
    public int AutoHeightPort { get; set; }
    public int VCutPort { get; set; }
    public int EotPort { get; set; }
    public int LaserPort { get; set; }
    public int BlowbackPort { get; set; }
    public int DustCoverPort { get; set; }
    public int DustVacuumPort { get; set; }
    public int PotPort { get; set; }
    public bool UseExtendIo { get; set; }
    public bool VacuumZonesUseExtIo { get; set; }
    public int VacuumExtModuleIndex { get; set; }
    public List<int> VacuumZonePorts { get; set; } = new();

    public bool IsReservedMainBoardOutputPort(int oneBasedPort)
    {
        if (oneBasedPort <= 0) return false;
        return oneBasedPort == VacuumPumpPort
            || oneBasedPort == DualVacuumPumpPort
            || oneBasedPort == SpindlePort
            || oneBasedPort == PenPort
            || oneBasedPort == TapeCutPort
            || oneBasedPort == VCutPort
            || oneBasedPort == EotPort
            || oneBasedPort == LaserPort
            || oneBasedPort == BlowbackPort
            || oneBasedPort == DustCoverPort
            || oneBasedPort == DustVacuumPort
            || oneBasedPort == PotPort;
    }

    public PortMapping Clone() => new()
    {
        StopPort = StopPort,
        PausePort = PausePort,
        CollisionAvoidancePort = CollisionAvoidancePort,
        VacuumPumpPort = VacuumPumpPort,
        DualVacuumPumpPort = DualVacuumPumpPort,
        SpindlePort = SpindlePort,
        PenPort = PenPort,
        TapeCutPort = TapeCutPort,
        AutoHeightPort = AutoHeightPort,
        VCutPort = VCutPort,
        EotPort = EotPort,
        LaserPort = LaserPort,
        BlowbackPort = BlowbackPort,
        DustCoverPort = DustCoverPort,
        DustVacuumPort = DustVacuumPort,
        PotPort = PotPort,
        UseExtendIo = UseExtendIo,
        VacuumZonesUseExtIo = VacuumZonesUseExtIo,
        VacuumExtModuleIndex = VacuumExtModuleIndex,
        VacuumZonePorts = VacuumZonePorts.ToList()
    };
}

public sealed class MaterialPreset
{
    public string Name { get; set; } = string.Empty;
    public double ThicknessMm { get; set; }
    public double CuttingSpeedMmPerSec { get; set; }
    public int ToolIndex { get; set; }
    public double DepthAddMm { get; set; }
    public double TotalDepthMm { get; set; }
    public double StepDepthMm { get; set; }
}

public sealed class ToolInfoRecord
{
    public string Name { get; set; } = string.Empty;
    public int ToolIndex { get; set; }
    public double HeightMm { get; set; }
    public double RadiusMm { get; set; }
    public double EccentricX { get; set; }
    public double EccentricY { get; set; }
    public double InclinedAngle { get; set; }
}

public sealed class CameraConfig
{
    public double RadiusPt0 { get; set; } = 47.0;
    public int Threshold0 { get; set; } = 80;
    public double Exposure { get; set; } = 17800.0;
    public double Gain { get; set; } = 5.0;
    public double FrameRate { get; set; } = 60.0;
    public double FirstPointX { get; set; }
    public double FirstPointY { get; set; }
    public double OffsetToLightX { get; set; }
    public double OffsetToLightY { get; set; }
    public double ScaleA { get; set; }
    public double ScaleB { get; set; }
}

public sealed record HeightMapStats(
    bool HasData,
    double MinZ,
    double MaxZ,
    double MeanZ,
    double ReferenceZ,
    double RangeMm,
    int MeasuredCount);

public sealed class HeightMapGrid
{
    public const double MaxCompensationDeltaMm = 5.0;

    public double StartX { get; set; }
    public double StartY { get; set; }
    public int CountX { get; set; }
    public int CountY { get; set; }
    public double SizeX { get; set; }
    public double SizeY { get; set; }
    public bool Enabled { get; set; }
    public bool DisplayOnBed { get; set; }
    public bool UseTemporaryLocalMap { get; set; }
    public int MeasureMode { get; set; } = 1;
    public int SensorPort { get; set; } = 15;
    public double ReferenceZ { get; set; }
    public double[,] ZValues { get; set; } = new double[0, 0];

    /// <summary>
    /// Computes min, max, mean, reference, and total range over measured points.
    /// Zero values are treated as unmeasured sentinels whenever non-zero points exist.
    /// </summary>
    public HeightMapStats ComputeStats()
    {
        int lenX = ZValues.GetLength(0);
        int lenY = ZValues.GetLength(1);
        int cx = Math.Min(CountX, lenX);
        int cy = Math.Min(CountY, lenY);
        if (cx <= 0 || cy <= 0)
            return new HeightMapStats(false, 0.0, 0.0, 0.0, 0.0, 0.0, 0);

        double minNonZero = double.PositiveInfinity;
        double maxNonZero = double.NegativeInfinity;
        double sumNonZero = 0.0;
        int nonZeroCount = 0;

        for (int ix = 0; ix < cx; ix++)
        {
            for (int iy = 0; iy < cy; iy++)
            {
                double v = ZValues[ix, iy];
                if (double.IsNaN(v) || double.IsInfinity(v)) continue;
                if (Math.Abs(v) > 1e-6)
                {
                    if (v < minNonZero) minNonZero = v;
                    if (v > maxNonZero) maxNonZero = v;
                    sumNonZero += v;
                    nonZeroCount++;
                }
            }
        }

        if (nonZeroCount == 0)
            return new HeightMapStats(false, 0.0, 0.0, 0.0, 0.0, 0.0, 0);

        double meanZ = sumNonZero / nonZeroCount;
        double refZ = Math.Abs(ReferenceZ) > 1e-6 ? ReferenceZ : meanZ;
        return new HeightMapStats(
            HasData: true,
            MinZ: minNonZero,
            MaxZ: maxNonZero,
            MeanZ: meanZ,
            ReferenceZ: refZ,
            RangeMm: maxNonZero - minNonZero,
            MeasuredCount: nonZeroCount);
    }

    /// <summary>
    /// Performs clamped bilinear interpolation of raw Z height at machine coordinates (x, y).
    /// </summary>
    public double SampleZ(double x, double y)
    {
        int lenX = ZValues.GetLength(0);
        int lenY = ZValues.GetLength(1);
        int cx = Math.Min(CountX, lenX);
        int cy = Math.Min(CountY, lenY);
        if (cx <= 0 || cy <= 0)
            return 0.0;

        if (cx == 1 && cy == 1)
            return ZValues[0, 0];

        double stepX = cx > 1 && SizeX > 0 ? SizeX / (cx - 1) : 1.0;
        double stepY = cy > 1 && SizeY > 0 ? SizeY / (cy - 1) : 1.0;

        double fx = Math.Clamp((x - StartX) / stepX, 0.0, cx - 1);
        double fy = Math.Clamp((y - StartY) / stepY, 0.0, cy - 1);

        int x0 = (int)Math.Floor(fx);
        int y0 = (int)Math.Floor(fy);
        int x1 = Math.Min(x0 + 1, cx - 1);
        int y1 = Math.Min(y0 + 1, cy - 1);

        double tx = fx - x0;
        double ty = fy - y0;

        double z00 = ZValues[x0, y0];
        double z10 = ZValues[x1, y0];
        double z01 = ZValues[x0, y1];
        double z11 = ZValues[x1, y1];

        double z0 = z00 + (z10 - z00) * tx;
        double z1 = z01 + (z11 - z01) * tx;
        return z0 + (z1 - z0) * ty;
    }

    /// <summary>
    /// Returns the signed Z deviation relative to the calibrated reference plane,
    /// safely clamped to [-5.0, +5.0] mm so absolute probe coordinates never offset cut depth directly.
    /// </summary>
    public double SampleDeltaZ(double x, double y, bool clampToBounds = true)
    {
        var stats = ComputeStats();
        if (!stats.HasData)
            return 0.0;

        int lenX = ZValues.GetLength(0);
        int lenY = ZValues.GetLength(1);
        int cx = Math.Min(CountX, lenX);
        int cy = Math.Min(CountY, lenY);
        if (cx <= 0 || cy <= 0)
            return 0.0;

        if (!clampToBounds && (x < StartX || x > StartX + SizeX || y < StartY || y > StartY + SizeY))
            return 0.0;

        double stepX = cx > 1 && SizeX > 0 ? SizeX / (cx - 1) : 1.0;
        double stepY = cy > 1 && SizeY > 0 ? SizeY / (cy - 1) : 1.0;

        double fx = Math.Clamp((x - StartX) / stepX, 0.0, cx - 1);
        double fy = Math.Clamp((y - StartY) / stepY, 0.0, cy - 1);

        int x0 = (int)Math.Floor(fx);
        int y0 = (int)Math.Floor(fy);
        int x1 = Math.Min(x0 + 1, cx - 1);
        int y1 = Math.Min(y0 + 1, cy - 1);

        double tx = fx - x0;
        double ty = fy - y0;

        double z00 = ResolveCellOrRef(ZValues[x0, y0], stats);
        double z10 = ResolveCellOrRef(ZValues[x1, y0], stats);
        double z01 = ResolveCellOrRef(ZValues[x0, y1], stats);
        double z11 = ResolveCellOrRef(ZValues[x1, y1], stats);

        double z0 = z00 + (z10 - z00) * tx;
        double z1 = z01 + (z11 - z01) * tx;
        double interpolated = z0 + (z1 - z0) * ty;
        return Math.Clamp(interpolated - stats.ReferenceZ, -MaxCompensationDeltaMm, MaxCompensationDeltaMm);
    }

    private static double ResolveCellOrRef(double raw, HeightMapStats stats)
    {
        if (double.IsNaN(raw) || double.IsInfinity(raw))
            return stats.ReferenceZ;
        // Guard against partial INI scans where unmeasured cells remain 0.0 while valid heights sit around ~57 mm
        if (Math.Abs(raw) <= 1e-6 && Math.Abs(stats.MeanZ) > 1.0)
            return stats.ReferenceZ;
        return raw;
    }

    public HeightMapGrid Clone() => new()
    {
        StartX = StartX,
        StartY = StartY,
        CountX = CountX,
        CountY = CountY,
        SizeX = SizeX,
        SizeY = SizeY,
        Enabled = Enabled,
        DisplayOnBed = DisplayOnBed,
        UseTemporaryLocalMap = UseTemporaryLocalMap,
        MeasureMode = MeasureMode,
        SensorPort = SensorPort,
        ReferenceZ = ReferenceZ,
        ZValues = (double[,])ZValues.Clone()
    };

    public double[][] ToJaggedArray()
    {
        int lenX = ZValues.GetLength(0);
        int lenY = ZValues.GetLength(1);
        int cx = Math.Min(CountX, lenX);
        int cy = Math.Min(CountY, lenY);
        if (cx <= 0 || cy <= 0)
            return Array.Empty<double[]>();

        var rows = new double[cx][];
        for (int ix = 0; ix < cx; ix++)
        {
            rows[ix] = new double[cy];
            for (int iy = 0; iy < cy; iy++)
            {
                rows[ix][iy] = ZValues[ix, iy];
            }
        }
        return rows;
    }

    public static double[,] FromJaggedArray(double[][]? data, int countX, int countY)
    {
        int cx = Math.Clamp(countX, 0, 500);
        int cy = Math.Clamp(countY, 0, 500);
        var arr = new double[cx, cy];
        if (data == null) return arr;
        for (int ix = 0; ix < Math.Min(cx, data.Length); ix++)
        {
            var col = data[ix];
            if (col == null) continue;
            for (int iy = 0; iy < Math.Min(cy, col.Length); iy++)
            {
                arr[ix, iy] = col[iy];
            }
        }
        return arr;
    }
}

public sealed class MachineProfile
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public MachineModelType ModelType { get; set; } = MachineModelType.X9_2516;
    public double TableWidthMm { get; set; } = 2500.0;
    public double TableHeightMm { get; set; } = 1600.0;
    public int VacuumZonesX { get; set; } = 3;
    public int VacuumZonesY { get; set; } = 2;
    public bool VacuumZonesIsManualOverride { get; set; }
    public string OriginPosition { get; set; } = "RightBottom";
    public string FactoryOriginPosition { get; set; } = "RightBottom";
    public bool OriginIsManualOverride { get; set; }
    public CutterMode CutterMode { get; set; } = CutterMode.TripleHead;
    public double AutoToolHeightX { get; set; } = 10.0;
    public double AutoToolHeightY { get; set; } = -40.0;
    public double LargeAngleDeg { get; set; } = 15.0;
    public double PublicAcc { get; set; } = 2.0;
    public double CreasingHeightStepMm { get; set; } = 0.0;
    public string CorrugationDirection { get; set; } = "Y";
    public double VCutSideCompensationMm { get; set; } = 0.0;
    public double TableOriginX { get; set; }
    public double TableOriginY { get; set; }
    public MachineFeatures Features { get; set; } = new();
    public List<AxisConfig> Axes { get; set; } = new();
    public List<CutterHeadConfig> Cutters { get; set; } = new();
    public Dictionary<int, string> ToolColors { get; set; } = new();
    public PortMapping Ports { get; set; } = new();
    public List<MaterialPreset> Materials { get; set; } = new();
    public List<ToolInfoRecord> Tools { get; set; } = new();
    public CameraConfig Camera { get; set; } = new();
    public HeightMapGrid? HeightMap { get; set; }
    public HeightMapGrid? LocalHeightMap { get; set; }
    public string SourceFolderPath { get; set; } = string.Empty;
    public string ConfigFingerprint { get; set; } = string.Empty;
    public int TpsMachineTypeCode { get; set; }
    public bool IsManagedLibraryProfile { get; set; }
    public NestingDefaultsConfig NestingDefaults { get; set; } = new();
    public string ModelFamily { get; set; } = string.Empty;
    public bool IsCatalogPreset { get; set; }
    public bool IsAutoDetected { get; set; }

    /// <summary>
    /// Samples the active height compensation delta (in mm) at machine coordinates (x, y),
    /// giving precedence to LocalHeightMap within its regional bounds when temporary local mode is active.
    /// </summary>
    public double SampleHeightCompensationMm(double x, double y)
    {
        bool preferLocal = (HeightMap?.UseTemporaryLocalMap ?? false) || (LocalHeightMap?.Enabled ?? false);
        if (preferLocal && LocalHeightMap != null && LocalHeightMap.ComputeStats().HasData)
        {
            if (x >= LocalHeightMap.StartX && x <= LocalHeightMap.StartX + LocalHeightMap.SizeX &&
                y >= LocalHeightMap.StartY && y <= LocalHeightMap.StartY + LocalHeightMap.SizeY)
            {
                return LocalHeightMap.SampleDeltaZ(x, y, clampToBounds: false);
            }
        }

        if (HeightMap != null && HeightMap.ComputeStats().HasData)
            return HeightMap.SampleDeltaZ(x, y, clampToBounds: true);

        return 0.0;
    }

    public bool HasActiveHeightMapData()
    {
        if (HeightMap != null && HeightMap.ComputeStats().HasData)
            return true;
        bool preferLocal = (HeightMap?.UseTemporaryLocalMap ?? false) || (LocalHeightMap?.Enabled ?? false);
        return preferLocal && LocalHeightMap != null && LocalHeightMap.ComputeStats().HasData;
    }
}
