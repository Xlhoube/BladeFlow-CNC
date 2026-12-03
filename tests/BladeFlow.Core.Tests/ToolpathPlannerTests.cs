using System.Collections.Generic;
using System.Linq;
using BladeFlow.Core.Models;
using BladeFlow.Core.Planning;
using Xunit;

namespace BladeFlow.Core.Tests;

public class ToolpathPlannerTests
{
    [Fact]
    public void GeneratesTangentialAnglesCornerLiftsAndOvercut()
    {
        var profile = new MachineProfile { TableWidthMm = 2500, TableHeightMm = 1600, LargeAngleDeg = 15 };
        var doc = new VectorDocument
        {
            FileName = "square.dxf",
            Format = "DXF",
            Layers = new List<VectorLayer>
            {
                new()
                {
                    Name = "CUT",
                    Operation = CutOperationType.OscillatingKnife,
                    SpeedMmPerSec = 50,
                    DepthMm = 2.0,
                    OvercutMm = 1.0,
                    Paths = new List<VectorPath>
                    {
                        new()
                        {
                            IsClosed = true,
                            Points = new List<Point2D>
                            {
                                new(0, 0), new(100, 0), new(100, 100), new(0, 100), new(0, 0)
                            }
                        }
                    }
                }
            }
        };

        var plan = ToolpathPlanner.Generate(doc, profile);

        Assert.Equal(401.0, plan.TotalCutLengthMm, 1); // 400mm perimeter + 1mm overcut
        var cutSegments = plan.Segments.Where(s => s.Type == MotionSegmentType.Cut).ToList();
        Assert.Equal(0.0, cutSegments[0].TangentialAngleDeg, 1);
        Assert.Equal(90.0, cutSegments[1].TangentialAngleDeg, 1);
        Assert.Equal(180.0, cutSegments[2].TangentialAngleDeg, 1);
        Assert.Equal(270.0, cutSegments[3].TangentialAngleDeg, 1);
        Assert.True(plan.Segments.Count(s => s.Type == MotionSegmentType.ToolUp) >= 4);
    }

    [Fact]
    public void GeneratesMultiPassRouterWithSpindleCommands()
    {
        var profile = new MachineProfile();
        var doc = new VectorDocument
        {
            Layers = new List<VectorLayer>
            {
                new()
                {
                    Name = "MILL",
                    Operation = CutOperationType.Router,
                    SpeedMmPerSec = 20,
                    DepthMm = 6.0,
                    Passes = 3,
                    Paths = new List<VectorPath>
                    {
                        new() { Points = new List<Point2D> { new(10, 10), new(110, 10) } }
                    }
                }
            }
        };

        var plan = ToolpathPlanner.Generate(doc, profile);

        Assert.Contains(plan.Segments, s => s.Type == MotionSegmentType.SpindleOn);
        Assert.Contains(plan.Segments, s => s.Type == MotionSegmentType.SpindleOff);
        var cuts = plan.Segments.Where(s => s.Type == MotionSegmentType.Cut).ToList();
        Assert.Equal(3, cuts.Count);
        Assert.Equal(-2.0, cuts[0].Z, 2);
        Assert.Equal(-4.0, cuts[1].Z, 2);
        Assert.Equal(-6.0, cuts[2].Z, 2);
    }
}
