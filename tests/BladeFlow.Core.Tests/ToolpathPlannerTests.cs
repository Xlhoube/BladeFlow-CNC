using System;
using System.Collections.Generic;
using System.Linq;
using BladeFlow.Core.Models;
using BladeFlow.Core.Planning;
using BladeFlow.Core.Vision;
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

    [Fact]
    public void ComputesPartialThroughAdditionalDepthSafetyHeightAndLastPass()
    {
        var profile = new MachineProfile();
        var layer = new VectorLayer
        {
            Name = "PARTIAL",
            Operation = CutOperationType.OscillatingKnife,
            SpeedMmPerSec = 40,
            MaterialThicknessMm = 10.0,
            CutThrough = false,
            DepthMm = 5.0,
            AdditionalDepthMm = 0.2,
            SafetyHeightMm = 8.0,
            Passes = 2,
            LastPassEnabled = true,
            LastPassDepthMm = 0.4,
            OvercutMm = 0.0,
            Paths = new List<VectorPath>
            {
                new() { Points = new List<Point2D> { new(10, 10), new(60, 10) } }
            }
        };

        var doc = new VectorDocument { Layers = new List<VectorLayer> { layer } };
        var plan = ToolpathPlanner.Generate(doc, profile);

        var cuts = plan.Segments.Where(s => s.Type == MotionSegmentType.Cut).ToList();
        Assert.Equal(3, cuts.Count);
        Assert.Equal(-2.4, cuts[0].Z, 3);
        Assert.Equal(-4.8, cuts[1].Z, 3);
        Assert.Equal(-5.2, cuts[2].Z, 3);
        Assert.All(plan.Segments.Where(s => s.Type is MotionSegmentType.Rapid or MotionSegmentType.ToolUp),
            s => Assert.Equal(8.0, s.Z, 3));

        // CutThrough + StepDepth overrides partial DepthMm
        layer.CutThrough = true;
        layer.AdditionalDepthMm = 0.5;
        layer.LastPassEnabled = false;
        layer.StepDepthMm = 4.0;
        var steps = ToolpathPlanner.ComputePassDepths(layer);
        Assert.Equal(new[] { 4.0, 8.0, 10.5 }, steps);
    }

    [Fact]
    public void ReversesCuttingDirectionWhenReverseDirectionEnabled()
    {
        var profile = new MachineProfile();
        var doc = new VectorDocument
        {
            Layers = new List<VectorLayer>
            {
                new()
                {
                    Operation = CutOperationType.OscillatingKnife,
                    SpeedMmPerSec = 30,
                    DepthMm = 2.0,
                    OvercutMm = 0.0,
                    ReverseDirection = true,
                    Paths = new List<VectorPath>
                    {
                        new() { Points = new List<Point2D> { new(0, 0), new(100, 0) } }
                    }
                }
            }
        };

        var plan = ToolpathPlanner.Generate(doc, profile);
        var cut = Assert.Single(plan.Segments, s => s.Type == MotionSegmentType.Cut);
        Assert.Equal(100.0, cut.X1, 3);
        Assert.Equal(0.0, cut.X2, 3);
        Assert.Equal(180.0, Math.Abs(cut.TangentialAngleDeg), 2);
    }

    [Fact]
    public void OffsetsClosedContoursOuterInnerAndAutomatic()
    {
        var profile = new MachineProfile { LargeAngleDeg = 15 };
        VectorPath MakeSquare(double min, double max) => new()
        {
            IsClosed = true,
            Points = new List<Point2D>
            {
                new(min, min), new(max, min), new(max, max), new(min, max), new(min, min)
            }
        };

        // Outer mode expands [0..100] by radius 2 -> [-2..102]
        var outerLayer = new VectorLayer
        {
            Operation = CutOperationType.Router,
            ToolDiameterMm = 4.0,
            OffsetMode = CutOffsetMode.Outer,
            OvercutMm = 0.0,
            Paths = new List<VectorPath> { MakeSquare(0, 100) }
        };
        var outerPlan = ToolpathPlanner.Generate(new VectorDocument { Layers = new() { outerLayer } }, profile);
        var outerCuts = outerPlan.Segments.Where(s => s.Type == MotionSegmentType.Cut).ToList();
        Assert.Equal(-2.0, outerCuts.Min(s => Math.Min(s.X1, s.X2)), 3);
        Assert.Equal(102.0, outerCuts.Max(s => Math.Max(s.X1, s.X2)), 3);

        // Inner mode contracts [0..100] by radius 2 -> [2..98]
        outerLayer.OffsetMode = CutOffsetMode.Inner;
        var innerPlan = ToolpathPlanner.Generate(new VectorDocument { Layers = new() { outerLayer } }, profile);
        var innerCuts = innerPlan.Segments.Where(s => s.Type == MotionSegmentType.Cut).ToList();
        Assert.Equal(2.0, innerCuts.Min(s => Math.Min(s.X1, s.X2)), 3);
        Assert.Equal(98.0, innerCuts.Max(s => Math.Max(s.X1, s.X2)), 3);

        // Automatic mode: outer contour expands [-2..102], nested hole contracts [32..68]
        var autoLayer = new VectorLayer
        {
            Operation = CutOperationType.Router,
            ToolDiameterMm = 4.0,
            OffsetMode = CutOffsetMode.Automatic,
            OvercutMm = 0.0,
            Paths = new List<VectorPath> { MakeSquare(0, 100), MakeSquare(30, 70) }
        };
        var autoPlan = ToolpathPlanner.Generate(new VectorDocument { Layers = new() { autoLayer } }, profile);
        var autoCuts = autoPlan.Segments.Where(s => s.Type == MotionSegmentType.Cut).ToList();
        Assert.Equal(-2.0, autoCuts.Min(s => Math.Min(s.X1, s.X2)), 3);
        Assert.Equal(102.0, autoCuts.Max(s => Math.Max(s.X1, s.X2)), 3);
        Assert.Contains(autoCuts, s => Math.Abs(s.X1 - 32.0) < 1e-3 && Math.Abs(s.X2 - 68.0) < 1e-3);
    }

    [Fact]
    public void PreservesNewLayerCutParametersInContourAlignmentClone()
    {
        var source = new VectorDocument
        {
            FileName = "test.dxf",
            Layers = new List<VectorLayer>
            {
                new()
                {
                    Name = "CUT",
                    ToolCode = 13,
                    MaterialThicknessMm = 12.0,
                    CutThrough = false,
                    DepthMm = 6.0,
                    AdditionalDepthMm = 0.3,
                    SafetyHeightMm = 7.5,
                    StepDepthMm = 2.5,
                    LastPassEnabled = true,
                    LastPassDepthMm = 0.4,
                    ReverseDirection = true,
                    OffsetMode = CutOffsetMode.Automatic,
                    ToolDiameterMm = 3.175
                }
            }
        };

        var cloned = ContourAlignmentSolver.ApplyToDocument(source, new AffineTransform2D());
        var layer = Assert.Single(cloned.Layers);
        Assert.Equal(12.0, layer.MaterialThicknessMm, 3);
        Assert.False(layer.CutThrough);
        Assert.Equal(6.0, layer.DepthMm, 3);
        Assert.Equal(0.3, layer.AdditionalDepthMm, 3);
        Assert.Equal(7.5, layer.SafetyHeightMm, 3);
        Assert.Equal(2.5, layer.StepDepthMm, 3);
        Assert.True(layer.LastPassEnabled);
        Assert.Equal(0.4, layer.LastPassDepthMm, 3);
        Assert.True(layer.ReverseDirection);
        Assert.Equal(CutOffsetMode.Automatic, layer.OffsetMode);
        Assert.Equal(3.175, layer.ToolDiameterMm, 3);
    }
}
