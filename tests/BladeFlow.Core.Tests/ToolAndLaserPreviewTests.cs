using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BladeFlow.Core.Config;
using BladeFlow.Core.Models;
using BladeFlow.Core.Motion;
using Xunit;

namespace BladeFlow.Core.Tests;

public class ToolAndLaserPreviewTests
{
    [Fact]
    public void TpsParametersParserParsesLaserPortForAllThreeModels()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        string? paramLibRoot = null;
        while (dir != null)
        {
            string candidate = Path.Combine(dir.FullName, "Parameter Library");
            if (Directory.Exists(candidate))
            {
                paramLibRoot = candidate;
                break;
            }
            dir = dir.Parent;
        }

        Assert.NotNull(paramLibRoot);

        var profiles = TpsMachineCatalog.BuildBuiltInProfiles(null, paramLibRoot);
        var x9 = profiles.Single(p => p.Id == "x9-2516");
        var s2 = profiles.Single(p => p.Id == "s2-9062");
        var cz = profiles.Single(p => p.Id == "cz-2513");

        Assert.Equal(5, x9.Ports.LaserPort);
        Assert.Equal(13, s2.Ports.LaserPort);
        Assert.Equal(4, cz.Ports.LaserPort);
    }

    [Fact]
    public async Task SimulatedMotionControllerRunsLaserPreviewSafelyAndTurnsOffAfterward()
    {
        using var sim = new SimulatedMotionController();
        var profile = TpsMachineCatalog.BuildBuiltInProfiles().First(p => p.Id == "x9-2516");
        await sim.ConnectAsync(profile);

        bool sawLaserOn = false;
        bool sawPreviewActive = false;
        bool sawSpindleOnDuringPreview = false;
        double minZDuringPreview = double.MaxValue;
        double maxXObserved = 0;
        double maxYObserved = 0;

        sim.StateChanged += st =>
        {
            if (st.LaserPreviewActive)
            {
                sawPreviewActive = true;
                if (st.Io.LaserOn) sawLaserOn = true;
                if (st.Io.SpindleOn) sawSpindleOnDuringPreview = true;
                if (st.Z < minZDuringPreview) minZDuringPreview = st.Z;
                if (st.X > maxXObserved) maxXObserved = st.X;
                if (st.Y > maxYObserved) maxYObserved = st.Y;
            }
        };

        bool ok = await sim.RunLaserFramePreviewAsync(20, 30, 220, 180, 120.0);
        Assert.True(ok);
        Assert.True(sawPreviewActive);
        Assert.True(sawLaserOn);
        Assert.False(sawSpindleOnDuringPreview);
        Assert.True(minZDuringPreview >= 10.0);
        Assert.InRange(maxXObserved, 219.9, 220.1);
        Assert.InRange(maxYObserved, 179.9, 180.1);

        var end = sim.GetState();
        Assert.False(end.LaserPreviewActive);
        Assert.False(end.Io.LaserOn);
        Assert.Equal(MachineRunState.Idle, end.RunState);
        Assert.InRange(end.X, 19.9, 20.1);
        Assert.InRange(end.Y, 29.9, 30.1);
    }

    [Fact]
    public async Task GtsMotionControllerLaserPreviewUsesLaserDoAndRespectsMonitorOnly()
    {
        var api = new MockGtsApi();
        using var ctrl = new GtsMotionController(api);
        var profile = new MachineProfile
        {
            Id = "x9-laser-test",
            Name = "X9 Laser Test",
            TableWidthMm = 2500,
            TableHeightMm = 1600,
            Ports = new PortMapping { LaserPort = 5, SpindlePort = 6, PenPort = 16 },
            Axes = new List<AxisConfig>
            {
                new() { Index = 0, PulseStep = 100, DirFlag = 1 },
                new() { Index = 1, PulseStep = 100, DirFlag = 1 },
                new() { Index = 2, PulseStep = 100, DirFlag = 1 },
            }
        };

        Assert.True(await ctrl.ConnectAsync(profile));

        // MonitorOnly blocks laser preview and laser DO writes
        ctrl.UpdateSafetyOptions(new HardwareSafetyOptions { MonitorOnly = true, OutputsActiveLow = true });
        Assert.False(await ctrl.RunLaserFramePreviewAsync(10, 10, 100, 100));

        // Disable MonitorOnly, enable servos -> preview traces box with laser ON and turns OFF after
        ctrl.UpdateSafetyOptions(new HardwareSafetyOptions { MonitorOnly = false, SpeedLimitPercent = 100, OutputsActiveLow = true });
        Assert.True(ctrl.SetServoEnabled(true));

        int laserBitMask = 1 << 4; // LaserPort=5 (1-based) -> bit 4
        bool sawLaserDoActive = false;
        ctrl.StateChanged += st =>
        {
            if (st.LaserPreviewActive && (api.DoGpoMask & laserBitMask) == 0) // Active-low: 0 means ON
                sawLaserDoActive = true;
        };

        bool ok = await ctrl.RunLaserFramePreviewAsync(50, 40, 350, 240, 120.0);
        Assert.True(ok);
        Assert.True(sawLaserDoActive);
        Assert.NotEqual(0, api.DoGpoMask & laserBitMask); // Active-low: back to 1 (OFF) at end
        Assert.False(ctrl.GetState().Io.LaserOn);
        Assert.False(ctrl.GetState().LaserPreviewActive);
    }

    [Fact]
    public void AppSettingsStorePersistsCutterOverridesByProfile()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "BladeFlowCutterOverrides_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string path = Path.Combine(tempDir, "settings.json");

        try
        {
            var store = new AppSettingsStore(path);
            var settings = new AppSettings();
            settings.CutterOverridesByProfile["x9-2516"] = new List<CutterHeadConfig>
            {
                new()
                {
                    Index = 0,
                    CurrentTool = 0,
                    CuttingSpeed = 42.5,
                    MaximalDepth = 8.0,
                    DepthAdd = 0.25,
                    OffsetToLightX = 1.66,
                    OffsetToLightY = -0.90,
                    Sequence = 1,
                    Active = true
                }
            };

            store.Save(settings);
            var reloaded = store.Load();

            Assert.True(reloaded.CutterOverridesByProfile.ContainsKey("x9-2516"));
            var c = Assert.Single(reloaded.CutterOverridesByProfile["x9-2516"]);
            Assert.Equal(42.5, c.CuttingSpeed);
            Assert.Equal(0.25, c.DepthAdd);
            Assert.Equal(1.66, c.OffsetToLightX);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void TpsParametersParserPopulatesFullToolDataFieldsFromRealX9()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        string? x9Dir = null;
        while (dir != null)
        {
            string candidate = Path.Combine(dir.FullName, "Parameter Library", "TPSParameters_X9");
            if (Directory.Exists(candidate))
            {
                x9Dir = candidate;
                break;
            }
            dir = dir.Parent;
        }

        Assert.NotNull(x9Dir);

        var profile = TpsParametersParser.LoadFromDirectory(x9Dir!);
        var c1 = profile.Cutters.Single(c => c.Index == 1);
        Assert.Equal(0, c1.CurrentTool);
        Assert.Equal(90.0, c1.AngleWithX);
        Assert.Equal(8.0, c1.UpSpeed);
        Assert.Equal(8.0, c1.DownSpeed);
        Assert.Equal(8.0, c1.UpDownFastSpeed);
        Assert.Equal(0.8, c1.CuttingAcc);
        Assert.Equal(1.0, c1.ToolUpDownAcc);
        Assert.Equal(10.0, c1.SafeHeight);
        Assert.Equal(45.0, c1.XyAirSpeed);
        Assert.Equal(200.0, c1.AAxisAirSpeed);
        Assert.Equal(50.0, c1.WaitTimeAfterDownMs);
        Assert.InRange(c1.AutoHeightComp, 3.95, 3.97);
        Assert.True(c1.RotationEnabled);
        Assert.InRange(c1.OffsetToLightX, -28.56, -28.54);
        Assert.InRange(c1.OffsetToLightY, -179.0, -178.98);
    }

    [Fact]
    public void AppSettingsStorePersistsExtendedCutterToolParameters()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "BladeFlowExtendedCutter_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string path = Path.Combine(tempDir, "settings.json");

        try
        {
            var store = new AppSettingsStore(path);
            var settings = new AppSettings();
            settings.CutterOverridesByProfile["x9-2516"] = new List<CutterHeadConfig>
            {
                new()
                {
                    Index = 1,
                    CurrentTool = 8,
                    ColorHex = "#00FF88",
                    RotationEnabled = false,
                    AngleWithX = -90,
                    UpCompensation = 0.5,
                    DownCompensation = -0.25,
                    CuttingSpeed = 12,
                    UpSpeed = 6,
                    DownSpeed = 4,
                    UpDownFastSpeed = 10,
                    CuttingAcc = 1.2,
                    ToolUpDownAcc = 1.5,
                    MaximalDepth = 30,
                    SafeHeight = 14,
                    InclinedAngle = 45,
                    XyAirSpeed = 35,
                    AAxisAirSpeed = 120,
                    PunchAtCenter = true,
                    EccentricX = 0.75,
                    EccentricY = -0.15,
                    WaitTimeBeforeUpMs = 20,
                    WaitTimeAfterUpMs = 40,
                    WaitTimeBeforeDownMs = 60,
                    WaitTimeAfterDownMs = 80,
                    AutoHeightComp = 1.8,
                    OffsetToLightX = 30.4,
                    OffsetToLightY = 80.26,
                    SecondaryOffsetX = 1.1,
                    SecondaryOffsetY = -2.2,
                    VCutRoundEnabled = true,
                    VCutRoundDepth = 1.99898,
                    Sequence = 2,
                    Active = true
                }
            };

            store.Save(settings);
            var reloaded = store.Load();
            var c = Assert.Single(reloaded.CutterOverridesByProfile["x9-2516"]);

            Assert.Equal("#00FF88", c.ColorHex);
            Assert.False(c.RotationEnabled);
            Assert.Equal(-90, c.AngleWithX);
            Assert.Equal(0.5, c.UpCompensation);
            Assert.Equal(-0.25, c.DownCompensation);
            Assert.Equal(6, c.UpSpeed);
            Assert.Equal(4, c.DownSpeed);
            Assert.Equal(10, c.UpDownFastSpeed);
            Assert.Equal(1.2, c.CuttingAcc);
            Assert.Equal(1.5, c.ToolUpDownAcc);
            Assert.Equal(14, c.SafeHeight);
            Assert.Equal(35, c.XyAirSpeed);
            Assert.Equal(120, c.AAxisAirSpeed);
            Assert.True(c.PunchAtCenter);
            Assert.Equal(20, c.WaitTimeBeforeUpMs);
            Assert.Equal(80, c.WaitTimeAfterDownMs);
            Assert.Equal(1.8, c.AutoHeightComp);
            Assert.Equal(1.1, c.SecondaryOffsetX);
            Assert.Equal(-2.2, c.SecondaryOffsetY);
            Assert.True(c.VCutRoundEnabled);
            Assert.InRange(c.VCutRoundDepth, 1.998, 1.9995);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
