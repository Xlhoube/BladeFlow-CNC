using System.Collections.Generic;

namespace BladeFlow.Core.Models;

public enum MotionSegmentType
{
    Rapid,
    Cut,
    ToolDown,
    ToolUp,
    SpindleOn,
    SpindleOff,
    ConveyorFeed
}

public sealed class MotionSegment
{
    public MotionSegmentType Type { get; set; }
    public double X1 { get; set; }
    public double Y1 { get; set; }
    public double X2 { get; set; }
    public double Y2 { get; set; }
    public double Z { get; set; }
    public double TangentialAngleDeg { get; set; }
    public double SpeedMmPerSec { get; set; }
    public string LayerId { get; set; } = string.Empty;
    public CutOperationType Operation { get; set; } = CutOperationType.OscillatingKnife;
    public int PassIndex { get; set; } = 1;
}

public sealed class CutPlan
{
    public List<MotionSegment> Segments { get; set; } = new();
    public double TotalCutLengthMm { get; set; }
    public double TotalRapidLengthMm { get; set; }
    public double EstimatedDurationSec { get; set; }
    public int SegmentCount => Segments.Count;
}
