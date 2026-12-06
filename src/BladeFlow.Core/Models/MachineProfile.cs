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

public sealed class MachineFeatures
{
    public bool AirDivision { get; set; }
    public bool Router { get; set; }
    public bool TapeFunction { get; set; }
    public bool GcodeFunction { get; set; }
    public bool CameraEnabled { get; set; } = true;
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
    public int LaserPort { get; set; }
    public int BlowbackPort { get; set; }
    public List<int> VacuumZonePorts { get; set; } = new();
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

public sealed class HeightMapGrid
{
    public double StartX { get; set; }
    public double StartY { get; set; }
    public int CountX { get; set; }
    public int CountY { get; set; }
    public double SizeX { get; set; }
    public double SizeY { get; set; }
    public bool Enabled { get; set; }
    public double[,] ZValues { get; set; } = new double[0, 0];

    /// <summary>
    /// Performs clamped bilinear interpolation of Z height at machine coordinates (x, y).
    /// </summary>
    public double SampleZ(double x, double y)
    {
        if (CountX <= 0 || CountY <= 0 || ZValues.GetLength(0) == 0 || ZValues.GetLength(1) == 0)
            return 0.0;

        if (CountX == 1 && CountY == 1)
            return ZValues[0, 0];

        double stepX = CountX > 1 && SizeX > 0 ? SizeX / (CountX - 1) : 1.0;
        double stepY = CountY > 1 && SizeY > 0 ? SizeY / (CountY - 1) : 1.0;

        double fx = Math.Clamp((x - StartX) / stepX, 0.0, CountX - 1);
        double fy = Math.Clamp((y - StartY) / stepY, 0.0, CountY - 1);

        int x0 = (int)Math.Floor(fx);
        int y0 = (int)Math.Floor(fy);
        int x1 = Math.Min(x0 + 1, CountX - 1);
        int y1 = Math.Min(y0 + 1, CountY - 1);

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
    public string SourceFolderPath { get; set; } = string.Empty;
    public string ModelFamily { get; set; } = string.Empty;
    public bool IsCatalogPreset { get; set; }
    public bool IsAutoDetected { get; set; }
}
