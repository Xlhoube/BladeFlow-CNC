using System;
using System.Collections.Generic;
using System.Linq;
using BladeFlow.Core.Models;
using BladeFlow.Core.Planning;
using Xunit;

namespace BladeFlow.Core.Tests;

public class NestingEngineTests
{
    private static VectorPath MakeRect(double x, double y, double w, double h) => new()
    {
        IsClosed = true,
        Points = new List<Point2D>
        {
            new(x, y),
            new(x + w, y),
            new(x + w, y + h),
            new(x, y + h),
            new(x, y)
        }
    };

    private static VectorDocument MakeBoxWithCreaseDoc(double x, double y, double w, double h) => new()
    {
        FileName = "box.dxf",
        Format = "DXF",
        Layers = new List<VectorLayer>
        {
            new()
            {
                Id = "cut",
                Name = "CUT_OUTER",
                Operation = CutOperationType.OscillatingKnife,
                Visible = true,
                Order = 1,
                MaterialThicknessMm = 3.0,
                CutThrough = true,
                AdditionalDepthMm = 0.25,
                Paths = new List<VectorPath> { MakeRect(x, y, w, h) }
            },
            new()
            {
                Id = "crease",
                Name = "CREASE",
                Operation = CutOperationType.CreasingWheel,
                Visible = true,
                Order = 0,
                Paths = new List<VectorPath>
                {
                    new()
                    {
                        IsClosed = false,
                        Points = new List<Point2D>
                        {
                            new(x + 10, y + h * 0.5),
                            new(x + w - 10, y + h * 0.5)
                        }
                    }
                }
            }
        }
    };

    [Fact]
    public void AutoFillPacksMultipleCopiesOfMultiLayerBoxWithinMarginsAndSpacing()
    {
        var doc = MakeBoxWithCreaseDoc(50, 50, 200, 100);
        var res = NestingEngine.Nest(doc, new NestingOptions
        {
            SheetWidthMm = 450,
            SheetHeightMm = 240,
            SheetMarginMm = 10,
            PartSpacingMm = 10,
            AutoFill = true,
            RotationMode = NestingRotationMode.None,
            GroupMode = NestingGroupMode.AutoParts
        });

        // Usable = 430 x 220 -> cols: floor((430+10)/(200+10)) = 2, rows: floor((220+10)/(100+10)) = 2 -> 4 pieces
        Assert.Equal(1, res.Summary.DistinctPartsDetected);
        Assert.Equal(4, res.Summary.PlacedCount);
        Assert.Equal(4, res.Document.Layers.First(l => l.Id == "cut").Paths.Count);
        Assert.Equal(4, res.Document.Layers.First(l => l.Id == "crease").Paths.Count);

        var cutLayer = res.Document.Layers.First(l => l.Id == "cut");
        Assert.Equal(0.25, cutLayer.AdditionalDepthMm);

        var bounds = res.Document.ComputeBounds();
        Assert.True(bounds.MinX >= 10.0 - 1e-6);
        Assert.True(bounds.MinY >= 10.0 - 1e-6);
        Assert.True(bounds.MaxX <= 440.0 + 1e-6);
        Assert.True(bounds.MaxY <= 230.0 + 1e-6);
    }

    [Fact]
    public void OrthogonalRotationPacksMoreRectangularPartsThanNoRotation()
    {
        // Sheet usable = 300 x 250 -> part 120 x 80:
        // Without rotation: floor(300/120)=2 cols, floor(250/80)=3 rows => 6 parts
        // With 90 deg rotation (80 x 120): floor(300/80)=3 cols, floor(250/120)=2 rows => 6;
        // Try 120 x 220 on usable 240 x 350:
        // No rotation: 2 cols x 1 row = 2 parts
        // 90 deg (220 x 120): 1 col x 2 rows = 2, wait: try usable 260 x 370 with part 250 x 80:
        // No rotation (250x80): 1 col x 4 rows = 4 parts; rotated 90 (80x250): 3 cols x 1 row = 3;
        // Try usable 500 x 260 with part 250 x 120 vs 510 x 255:
        // Best contrast: usable = 250 x 400 (Sheet 250 x 400, margin 0, spacing 0), part = 240 x 80:
        // 0 deg: 1 x 5 = 5; Sheet 500 x 260, part 240 x 90: 0 deg => 2x2=4; wait usable = 320 x 250, part = 190 x 80:
        // 0 deg: 1 x 3 = 3; 90 deg (80x190): 4 x 1 = 4!
        var doc = MakeBoxWithCreaseDoc(0, 0, 190, 80);

        var noRot = NestingEngine.Nest(doc, new NestingOptions
        {
            SheetWidthMm = 320,
            SheetHeightMm = 250,
            SheetMarginMm = 0,
            PartSpacingMm = 0,
            AutoFill = true,
            RotationMode = NestingRotationMode.None
        });

        var rot90 = NestingEngine.Nest(doc, new NestingOptions
        {
            SheetWidthMm = 320,
            SheetHeightMm = 250,
            SheetMarginMm = 0,
            PartSpacingMm = 0,
            AutoFill = true,
            RotationMode = NestingRotationMode.Orthogonal90
        });

        Assert.Equal(3, noRot.Summary.PlacedCount);
        Assert.Equal(4, rot90.Summary.PlacedCount);
    }

    [Fact]
    public void AutoPartsKeepsInteriorCreasesAttachedToParentPartWhenRotated()
    {
        // Part 180 x 60 forces 90 deg rotation inside narrow sheet 70 x 200
        var doc = MakeBoxWithCreaseDoc(10, 20, 180, 60);
        var res = NestingEngine.Nest(doc, new NestingOptions
        {
            SheetWidthMm = 70,
            SheetHeightMm = 200,
            SheetMarginMm = 5,
            PartSpacingMm = 0,
            Copies = 1,
            AutoFill = false,
            RotationMode = NestingRotationMode.Orthogonal90,
            GroupMode = NestingGroupMode.AutoParts
        });

        Assert.Equal(1, res.Summary.PlacedCount);
        var outer = res.Document.Layers.First(l => l.Id == "cut").Paths.Single();
        var crease = res.Document.Layers.First(l => l.Id == "crease").Paths.Single();

        double minX = outer.Points.Min(p => p.X);
        double maxX = outer.Points.Max(p => p.X);
        double minY = outer.Points.Min(p => p.Y);
        double maxY = outer.Points.Max(p => p.Y);

        // Crease endpoints stay strictly inside the rotated 60x180 outer box
        Assert.All(crease.Points, pt =>
        {
            Assert.InRange(pt.X, minX, maxX);
            Assert.InRange(pt.Y, minY, maxY);
        });
        Assert.True((maxY - minY) > (maxX - minX));
    }

    [Fact]
    public void PlacedPartsNeverOverlapAndStayInsideSheetBounds()
    {
        var doc = new VectorDocument
        {
            Layers = new List<VectorLayer>
            {
                new()
                {
                    Id = "cut",
                    Operation = CutOperationType.OscillatingKnife,
                    Visible = true,
                    Paths = new List<VectorPath>
                    {
                        MakeRect(0, 0, 140, 90),
                        MakeRect(200, 0, 80, 180),
                        MakeRect(400, 0, 60, 60)
                    }
                }
            }
        };

        var res = NestingEngine.Nest(doc, new NestingOptions
        {
            SheetWidthMm = 600,
            SheetHeightMm = 400,
            SheetMarginMm = 12,
            PartSpacingMm = 8,
            Copies = 3,
            AutoFill = false,
            RotationMode = NestingRotationMode.Orthogonal90
        });

        Assert.Equal(9, res.Summary.PlacedCount);
        var boxes = res.Document.Layers[0].Paths.Select(p => new
        {
            MinX = p.Points.Min(pt => pt.X),
            MaxX = p.Points.Max(pt => pt.X),
            MinY = p.Points.Min(pt => pt.Y),
            MaxY = p.Points.Max(pt => pt.Y)
        }).ToList();

        Assert.All(boxes, b =>
        {
            Assert.True(b.MinX >= 12.0 - 1e-6);
            Assert.True(b.MinY >= 12.0 - 1e-6);
            Assert.True(b.MaxX <= 588.0 + 1e-6);
            Assert.True(b.MaxY <= 388.0 + 1e-6);
        });

        for (int i = 0; i < boxes.Count; i++)
        {
            for (int j = i + 1; j < boxes.Count; j++)
            {
                var a = boxes[i];
                var b = boxes[j];
                bool separated =
                    a.MaxX + 8.0 <= b.MinX + 1e-5 ||
                    b.MaxX + 8.0 <= a.MinX + 1e-5 ||
                    a.MaxY + 8.0 <= b.MinY + 1e-5 ||
                    b.MaxY + 8.0 <= a.MinY + 1e-5;
                Assert.True(separated, $"Parts {i} and {j} violate 8 mm spacing");
            }
        }
    }

    [Fact]
    public void CopiesModeReportsUnplacedCountWhenExceedingSheetCapacity()
    {
        var doc = MakeBoxWithCreaseDoc(0, 0, 200, 200);
        var res = NestingEngine.Nest(doc, new NestingOptions
        {
            SheetWidthMm = 450,
            SheetHeightMm = 230,
            SheetMarginMm = 10,
            PartSpacingMm = 10,
            Copies = 5,
            AutoFill = false
        });

        // Usable = 430 x 210 -> fits 2 copies, 3 unplaced
        Assert.Equal(5, res.Summary.RequestedCount);
        Assert.Equal(2, res.Summary.PlacedCount);
        Assert.Equal(3, res.Summary.UnplacedCount);
    }

    [Fact]
    public void WholeDocumentModeTreatsAllPathsAsSingleRigidPart()
    {
        var doc = new VectorDocument
        {
            Layers = new List<VectorLayer>
            {
                new()
                {
                    Id = "cut",
                    Operation = CutOperationType.OscillatingKnife,
                    Visible = true,
                    Paths = new List<VectorPath>
                    {
                        MakeRect(0, 0, 50, 50),
                        MakeRect(100, 0, 50, 50)
                    }
                }
            }
        };

        var res = NestingEngine.Nest(doc, new NestingOptions
        {
            SheetWidthMm = 400,
            SheetHeightMm = 200,
            SheetMarginMm = 10,
            PartSpacingMm = 10,
            Copies = 2,
            AutoFill = false,
            RotationMode = NestingRotationMode.None,
            GroupMode = NestingGroupMode.WholeDocument
        });

        Assert.Equal(1, res.Summary.DistinctPartsDetected);
        Assert.Equal(2, res.Summary.PlacedCount);
        // Combined width = 150 mm -> 2 rigid groups * 2 paths = 4 paths total
        Assert.Equal(4, res.Document.Layers[0].Paths.Count);
    }
}
