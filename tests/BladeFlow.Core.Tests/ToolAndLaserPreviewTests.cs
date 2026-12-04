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
}
