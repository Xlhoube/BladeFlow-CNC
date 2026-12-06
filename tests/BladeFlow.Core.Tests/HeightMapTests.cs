using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BladeFlow.Core.Config;
using BladeFlow.Core.Models;
using BladeFlow.Core.Motion;
using BladeFlow.Core.Planning;
using Xunit;

namespace BladeFlow.Core.Tests;

public class HeightMapTests
{
    private static string RepoRoot => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    [Fact]
    public void SampleDeltaZComputesRelativeDeviationAndIgnoresUnmeasuredZeroSentinels()
    {
        var grid = new HeightMapGrid
        {
            StartX = 0.0,
            StartY = 0.0,
            CountX = 2,
            CountY = 2,
            SizeX = 100.0,
            SizeY = 100.0,
            Enabled = true,
            ReferenceZ = 57.60,
            ZValues = new[,]
            {
                { 57.80, 57.40 },
                { 57.60, 0.0 } // Unmeasured sentinel cell (0.0)
            }
        };

        var stats = grid.ComputeStats();
        Assert.True(stats.HasData);
        Assert.Equal(3, stats.MeasuredCount);
        Assert.Equal(57.40, stats.MinZ, 3);
        Assert.Equal(57.80, stats.MaxZ, 3);
        Assert.Equal(0.40, stats.RangeMm, 3);

        // At (0, 0): 57.80 - 57.60 = +0.20 mm
        Assert.Equal(0.20, grid.SampleDeltaZ(0.0, 0.0), 3);
        // At (100, 100): unmeasured sentinel falls back to ReferenceZ -> delta = 0.00 mm (never -57.6 mm!)
        Assert.Equal(0.0, grid.SampleDeltaZ(100.0, 100.0), 3);
    }

    [Fact]
    public void SampleDeltaZClampsExtremeOutliersToSafetyBand()
    {
        var grid = new HeightMapGrid
        {
            StartX = 0.0,
            StartY = 0.0,
            CountX = 2,
            CountY = 2,
            SizeX = 100.0,
            SizeY = 100.0,
            Enabled = true,
            ReferenceZ = 50.0,
            ZValues = new[,]
            {
                { 70.0, 30.0 },
                { 50.0, 50.0 }
            }
        };

        Assert.Equal(5.0, grid.SampleDeltaZ(0.0, 0.0), 3);
        Assert.Equal(-5.0, grid.SampleDeltaZ(0.0, 100.0), 3);
    }

    [Fact]
    public void ToolpathPlannerAppliesRelativeDeltaAndSubdividesLongSegments()
    {
        var profile = new MachineProfile
        {
            Id = "test-hm",
            TableWidthMm = 1000,
            TableHeightMm = 1000,
            Features = new MachineFeatures { HasHeightMapSensor = true },
            HeightMap = new HeightMapGrid
            {
                StartX = 0,
                StartY = 0,
                CountX = 3,
                CountY = 3,
                SizeX = 200,
                SizeY = 200,
                Enabled = true,
                ReferenceZ = 57.50,
                ZValues = new[,]
                {
                    { 57.50, 57.50, 57.50 },
                    { 57.90, 57.90, 57.90 },
                    { 57.10, 57.10, 57.10 }
                }
            }
        };

        var doc = new VectorDocument
        {
            Layers = new List<VectorLayer>
            {
                new()
                {
                    Id = "cut",
                    Name = "CUT",
                    Operation = CutOperationType.OscillatingKnife,
                    SpeedMmPerSec = 30,
                    DepthMm = 2.0,
                    MaterialThicknessMm = 2.0,
                    CutThrough = true,
                    SafetyHeightMm = 6.0,
                    Passes = 1,
                    Visible = true,
                    Paths = new List<VectorPath>
                    {
                        new()
                        {
                            IsClosed = false,
                            Points = new List<Point2D> { new(0, 0), new(200, 0) }
                        }
                    }
                }
            }
        };

        var plan = ToolpathPlanner.Generate(doc, profile, applyHeightMap: true);
        var cutSegments = plan.Segments.Where(s => s.Type == MotionSegmentType.Cut).ToList();

        // 200 mm line across 100 mm grid (subStep=50 mm) -> subdivided into 4 segments of 50 mm each
        Assert.Equal(4, cutSegments.Count);
        Assert.Equal(200.0, plan.TotalCutLengthMm, 2);

        // Relative Z around -2.0 mm +/- 0.4 mm (NEVER -2 + 57.5 = +55.5 mm!)
        Assert.All(cutSegments, s => Assert.InRange(s.Z, -3.0, -1.0));
        // Midpoint at X=100 has delta +0.40 -> Z = -1.60
        Assert.Equal(-1.60, cutSegments[1].Z, 2);
        // End at X=200 has delta -0.40 -> Z = -2.40
        Assert.Equal(-2.40, cutSegments[3].Z, 2);
    }

    [Fact]
    public void LocalHeightMapTakesPrecedenceInsideRegionalBounds()
    {
        var profile = new MachineProfile
        {
            TableWidthMm = 2500,
            TableHeightMm = 1600,
            Features = new MachineFeatures { HasHeightMapSensor = true },
            HeightMap = new HeightMapGrid
            {
                StartX = 0,
                StartY = 0,
                CountX = 2,
                CountY = 2,
                SizeX = 2500,
                SizeY = 1600,
                Enabled = true,
                UseTemporaryLocalMap = true,
                ReferenceZ = 50.0,
                ZValues = new[,] { { 50.2, 50.2 }, { 50.2, 50.2 } }
            },
            LocalHeightMap = new HeightMapGrid
            {
                StartX = 100,
                StartY = 100,
                CountX = 2,
                CountY = 2,
                SizeX = 200,
                SizeY = 200,
                Enabled = true,
                UseTemporaryLocalMap = true,
                ReferenceZ = 50.0,
                ZValues = new[,] { { 49.4, 49.4 }, { 49.4, 49.4 } }
            }
        };

        // Inside regional box [100..300, 100..300] -> uses LocalHeightMap (-0.60 mm)
        Assert.Equal(-0.60, profile.SampleHeightCompensationMm(200, 200), 3);
        // Outside regional box -> falls back to global HeightMap (+0.20 mm)
        Assert.Equal(0.20, profile.SampleHeightCompensationMm(800, 800), 3);
    }

    [Fact]
    public void WriteHeightMapRoundTripsThroughTpsParser()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"bf_hm_{Guid.NewGuid():N}.ini");
        try
        {
            var original = new HeightMapGrid
            {
                StartX = 40.5,
                StartY = 12.0,
                CountX = 3,
                CountY = 2,
                SizeX = 500.0,
                SizeY = 300.0,
                Enabled = true,
                DisplayOnBed = true,
                UseTemporaryLocalMap = true,
                MeasureMode = 1,
                SensorPort = 15,
                ReferenceZ = 57.65,
                ZValues = new[,]
                {
                    { 57.50, 57.60 },
                    { 57.70, 57.80 },
                    { 57.65, 57.75 }
                }
            };

            TpsParametersParser.WriteHeightMap(tempFile, original);
            var parsed = TpsParametersParser.ParseHeightMap(tempFile);

            Assert.Equal(40.5, parsed.StartX, 3);
            Assert.Equal(12.0, parsed.StartY, 3);
            Assert.Equal(3, parsed.CountX);
            Assert.Equal(2, parsed.CountY);
            Assert.Equal(500.0, parsed.SizeX, 3);
            Assert.Equal(300.0, parsed.SizeY, 3);
            Assert.True(parsed.Enabled);
            Assert.True(parsed.DisplayOnBed);
            Assert.True(parsed.UseTemporaryLocalMap);
            Assert.Equal(1, parsed.MeasureMode);
            Assert.Equal(15, parsed.SensorPort);
            Assert.Equal(57.65, parsed.ReferenceZ, 3);
            Assert.Equal(57.80, parsed.ZValues[1, 1], 3);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task SimulatedMotionControllerScansHeightMapWithProgressAndVacuum()
    {
        var profile = new MachineProfile
        {
            Id = "sim-x9",
            TableWidthMm = 2500,
            TableHeightMm = 1600,
            Features = new MachineFeatures { HasHeightMapSensor = true }
        };
        using var sim = new SimulatedMotionController();
        await sim.ConnectAsync(profile);

        var progressEvents = new List<HeightMapScanProgress>();
        var scanned = await sim.ScanHeightMapAsync(
            new HeightMapScanRequest
            {
                IsLocal = false,
                StartX = 0,
                StartY = 0,
                SizeX = 1000,
                SizeY = 800,
                CountX = 3,
                CountY = 3,
                MeasureMode = 1,
                SensorPort = 15,
                ActivateVacuum = true
            },
            p => progressEvents.Add(p));

        Assert.NotNull(scanned);
        Assert.Equal(3, scanned!.CountX);
        Assert.Equal(3, scanned.CountY);
        var stats = scanned.ComputeStats();
        Assert.True(stats.HasData);
        Assert.Equal(9, stats.MeasuredCount);
        Assert.True(progressEvents.Count >= 9);
        Assert.Equal(MachineRunState.Idle, sim.GetState().RunState);
    }

    [Fact]
    public void CatalogSetsHasHeightMapSensorTrueForX9AndFalseForCompactS2()
    {
        string samplesRoot = Path.Combine(RepoRoot, "samples");
        string paramLibRoot = Path.Combine(RepoRoot, "Parameter Library");
        var profiles = TpsMachineCatalog.BuildBuiltInProfiles(samplesRoot, paramLibRoot);

        var x9 = profiles.First(p => p.Id == "x9-2516");
        var s2 = profiles.First(p => p.Id == "s2-6090");

        Assert.True(x9.Features.HasHeightMapSensor);
        Assert.False(s2.Features.HasHeightMapSensor);
    }
}
