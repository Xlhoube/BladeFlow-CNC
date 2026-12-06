using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BladeFlow.Core.Calibration;
using BladeFlow.Core.Config;
using BladeFlow.Core.Models;
using BladeFlow.Core.Motion;
using BladeFlow.Core.Planning;
using Xunit;

namespace BladeFlow.Core.Tests;

public class CalibrationAndSystemTests
{
    private static string FindParamLibraryFolder(string folderName)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            string candidate = Path.Combine(dir.FullName, "Parameter Library", folderName);
            if (Directory.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException($"Could not locate Parameter Library\\{folderName}");
    }

    [Fact]
    public void ComputesAkiAutoHeightCompensationFormula()
    {
        // Manual page 26 & 76 examples: ManualMaxDepth - AutoMaxDepth = AutoHeightComp
        Assert.Equal(2.09369, CalibrationMath.ComputeAutoHeightCompensation(60.96369, 58.87), 5);
        Assert.Equal(-6.1, CalibrationMath.ComputeAutoHeightCompensation(50.23, 56.33), 5);
    }

    [Fact]
    public void ComputesPulseStepCameraCutterOffsetsAndPixelRatio()
    {
        double nextPulse = CalibrationMath.ComputePulseStepCorrection(119.873, 1000.0, 998.0);
        Assert.Equal(120.11323, nextPulse, 4);

        var camOff = CalibrationMath.ComputeCameraOffsetToLight(100.0, 200.0, 134.19, 179.86);
        Assert.Equal(34.19, camOff.OffsetX, 4);
        Assert.Equal(-20.14, camOff.OffsetY, 4);

        var headOff = CalibrationMath.ComputeCutterOffsetToLight(
            120.0, 150.0,
            125.64, 210.0,
            camOff.OffsetX, camOff.OffsetY);
        Assert.Equal(-28.55, headOff.OffsetX, 4);
        Assert.Equal(80.14, headOff.OffsetY, 4);

        double ratio = CalibrationMath.ComputePixelRatioMmPerPixel(6.0, 50.0);
        Assert.Equal(0.06, ratio, 5);
    }

    [Fact]
    public void ParsesAuthenticX9BlowbackPortCreasingStepAndCameraOffset()
    {
        string x9Dir = FindParamLibraryFolder("TPSParameters_X9");
        var profile = TpsParametersParser.LoadFromDirectory(x9Dir, "TPS X9 Factory");

        Assert.Equal(10, profile.Ports.BlowbackPort);
        Assert.Equal(1.0, profile.CreasingHeightStepMm, 3);
        Assert.Equal("Y", profile.CorrugationDirection);
        Assert.Equal(-34.19, profile.Camera.OffsetToLightX, 3);
        Assert.Equal(20.14, profile.Camera.OffsetToLightY, 3);
    }

    [Fact]
    public void AppliesCreasingDepthStepOnlyOnCrossFluteSegments()
    {
        var profile = new MachineProfile
        {
            CreasingHeightStepMm = 1.0,
            CorrugationDirection = "Y"
        };

        var doc = new VectorDocument
        {
            Layers = new List<VectorLayer>
            {
                new()
                {
                    Name = "CREASE",
                    Operation = CutOperationType.CreasingWheel,
                    SpeedMmPerSec = 30,
                    DepthMm = 1.0,
                    MaterialThicknessMm = 1.0,
                    CutThrough = true,
                    Paths = new List<VectorPath>
                    {
                        new() { IsClosed = false, Points = new List<Point2D> { new(0, 0), new(100, 0) } },
                        new() { IsClosed = false, Points = new List<Point2D> { new(100, 0), new(100, 100) } }
                    }
                }
            }
        };

        var planYFlute = ToolpathPlanner.Generate(doc, profile);
        var cutsY = planYFlute.Segments.Where(s => s.Type == MotionSegmentType.Cut).ToList();
        Assert.Equal(2, cutsY.Count);
        Assert.Equal(-2.0, cutsY[0].Z, 3); // X-aligned cut crosses Y corrugation
        Assert.Equal(-1.0, cutsY[1].Z, 3); // Y-aligned cut is parallel to Y corrugation

        profile.CorrugationDirection = "X";
        var planXFlute = ToolpathPlanner.Generate(doc, profile);
        var cutsX = planXFlute.Segments.Where(s => s.Type == MotionSegmentType.Cut).ToList();
        Assert.Equal(-1.0, cutsX[0].Z, 3); // X-aligned cut is parallel to X corrugation
        Assert.Equal(-2.0, cutsX[1].Z, 3); // Y-aligned cut crosses X corrugation
    }

    [Fact]
    public async Task BlowbackInterlocksWithVacuumInGtsAndSimulatedControllers()
    {
        var mock = new MockGtsApi();
        var profile = GtsMotionControllerTests.CreateProfile();
        profile.Ports.BlowbackPort = 10;

        using var gts = new GtsMotionController(mock, new HardwareSafetyOptions
        {
            MonitorOnly = false,
            SpeedLimitPercent = 50,
            OutputsActiveLow = true
        });
        await gts.ConnectAsync(profile);

        gts.SetVacuumMaster(true);
        Assert.True(gts.GetState().Io.VacuumMasterOn);
        Assert.False(gts.GetState().Io.BlowbackOn);
        Assert.Equal(0, mock.DoGpoMask & (1 << 0)); // Vacuum active-low ON

        gts.SetBlowback(true);
        Assert.True(gts.GetState().Io.BlowbackOn);
        Assert.False(gts.GetState().Io.VacuumMasterOn);
        Assert.Equal(0, mock.DoGpoMask & (1 << 9)); // DO 10 (Blowback) active-low ON
        Assert.NotEqual(0, mock.DoGpoMask & (1 << 0)); // DO 1 (Vacuum) turned OFF

        gts.SetVacuumMaster(true);
        Assert.True(gts.GetState().Io.VacuumMasterOn);
        Assert.False(gts.GetState().Io.BlowbackOn);
        Assert.NotEqual(0, mock.DoGpoMask & (1 << 9)); // Blowback turned OFF

        using var sim = new SimulatedMotionController();
        await sim.ConnectAsync(profile);
        sim.SetVacuumMaster(true);
        Assert.True(sim.GetState().Io.VacuumMasterOn);
        sim.SetBlowback(true);
        Assert.True(sim.GetState().Io.BlowbackOn);
        Assert.False(sim.GetState().Io.VacuumMasterOn);
    }
}
