using System.Collections.Generic;
using System.Threading.Tasks;
using BladeFlow.Core.Models;
using BladeFlow.Core.Motion;
using BladeFlow.Core.Planning;
using BladeFlow.Core.Spindle;
using Xunit;

namespace BladeFlow.Core.Tests;

internal sealed class FakeSpindleController : ISpindleController
{
    public SpindleConfig Config { get; private set; } = new();
    public bool IsRunning { get; private set; }
    public int CurrentRpm { get; private set; }
    public int StartCalls { get; private set; }
    public int StopCalls { get; private set; }

    public void Configure(SpindleConfig config) => Config = config;
    public Task<bool> StartAsync(int rpm)
    {
        StartCalls++;
        IsRunning = true;
        CurrentRpm = rpm;
        return Task.FromResult(true);
    }
    public Task<bool> StopAsync()
    {
        StopCalls++;
        IsRunning = false;
        CurrentRpm = 0;
        return Task.FromResult(true);
    }
    public void Dispose() { }
}

public class GtsCuttingAndAkiTests
{
    [Fact]
    public async Task ExecutesRealCutPlanWithLookAheadSpindleAndProgress()
    {
        var mock = new MockGtsApi();
        var spindle = new FakeSpindleController();
        using var ctrl = new GtsMotionController(
            mock,
            new HardwareSafetyOptions { MonitorOnly = false, SpeedLimitPercent = 100 },
            spindleController: spindle);

        var profile = GtsMotionControllerTests.CreateProfile();
        await ctrl.ConnectAsync(profile);
        ctrl.SetServoEnabled(true);

        var doc = new VectorDocument
        {
            Layers = new List<VectorLayer>
            {
                new()
                {
                    Operation = CutOperationType.Router,
                    SpeedMmPerSec = 40,
                    DepthMm = 3.0,
                    Passes = 1,
                    Paths = new List<VectorPath>
                    {
                        new() { Points = new List<Point2D> { new(10, 10), new(110, 10), new(110, 60) } }
                    }
                }
            }
        };

        var plan = ToolpathPlanner.Generate(doc, profile);
        Assert.True(await ctrl.ExecutePlanAsync(plan, new JobExecutionOptions { DryRun = false }));

        Assert.True(mock.CrdInitialized);
        Assert.Equal(2, mock.LnXyzCalls.Count);
        Assert.Equal(120 * 110, mock.LnXyzCalls[1].X); // 110 mm * 120 pulses/mm
        Assert.Equal(200 * 60, mock.LnXyzCalls[1].Y);  // 60 mm * 200 pulses/mm
        Assert.Equal(-600, mock.LnXyzCalls[1].Z);      // -3 mm * 200 pulses/mm
        Assert.Equal(1, spindle.StartCalls);
        Assert.True(spindle.StopCalls >= 1);
        Assert.Equal(1.0, ctrl.GetState().JobProgress, 2);
    }

    [Fact]
    public async Task DryRunClampsZToSafeHeightAndKeepsSpindleOff()
    {
        var mock = new MockGtsApi();
        var spindle = new FakeSpindleController();
        using var ctrl = new GtsMotionController(
            mock,
            new HardwareSafetyOptions { MonitorOnly = false, SpeedLimitPercent = 50 },
            spindleController: spindle);

        var profile = GtsMotionControllerTests.CreateProfile();
        await ctrl.ConnectAsync(profile);
        ctrl.SetServoEnabled(true);

        var doc = new VectorDocument
        {
            Layers = new List<VectorLayer>
            {
                new()
                {
                    Operation = CutOperationType.Router,
                    SpeedMmPerSec = 40,
                    DepthMm = 5.0,
                    Passes = 1,
                    Paths = new List<VectorPath>
                    {
                        new() { Points = new List<Point2D> { new(20, 20), new(120, 20) } }
                    }
                }
            }
        };

        var plan = ToolpathPlanner.Generate(doc, profile);
        Assert.True(await ctrl.ExecutePlanAsync(plan, new JobExecutionOptions { DryRun = true }));

        Assert.Equal(0, spindle.StartCalls);
        Assert.Single(mock.LnXyzCalls);
        Assert.Equal(2000, mock.LnXyzCalls[0].Z); // +10 mm * 200 pulses/mm (never plunges!)
    }

    [Fact]
    public async Task RepeatsJobWithAutomaticConveyorFeed()
    {
        var mock = new MockGtsApi();
        using var ctrl = new GtsMotionController(mock, new HardwareSafetyOptions { MonitorOnly = false, SpeedLimitPercent = 100 });
        var profile = GtsMotionControllerTests.CreateProfile();
        await ctrl.ConnectAsync(profile);
        ctrl.SetServoEnabled(true);

        var doc = new VectorDocument
        {
            Layers = new List<VectorLayer>
            {
                new()
                {
                    Operation = CutOperationType.OscillatingKnife,
                    SpeedMmPerSec = 50,
                    Paths = new List<VectorPath> { new() { Points = new List<Point2D> { new(0, 0), new(50, 0) } } }
                }
            }
        };

        var plan = ToolpathPlanner.Generate(doc, profile);
        Assert.True(await ctrl.ExecutePlanAsync(plan, new JobExecutionOptions { RepeatCount = 3, ConveyorAdvanceMm = 100.0 }));

        Assert.Equal(3, mock.LnXyzCalls.Count);
        Assert.Equal(200.0, ctrl.GetState().ConveyorPosMm, 1); // 2 feeds of 100mm between 3 copies
    }

    [Fact]
    public async Task AutoToolHeightAkiDetectsProbeAndRetractsSafely()
    {
        var mock = new MockGtsApi();
        // Trigger active-low AutoHeightPort (bit 7 = port 8) when Z descends to <= -2.0 mm (-400 pulses)
        mock.OnAxisUpdated = (m, ax) =>
        {
            if (ax == 3 && m.PrfPos[3] <= -400)
                m.DiGpiMask &= ~(1 << 7);
        };

        using var ctrl = new GtsMotionController(mock, new HardwareSafetyOptions { MonitorOnly = false, SpeedLimitPercent = 100, EStopActiveLow = true });
        await ctrl.ConnectAsync(GtsMotionControllerTests.CreateProfile());
        ctrl.SetServoEnabled(true);

        Assert.True(await ctrl.MeasureToolHeightAsync());
        var st = ctrl.GetState();
        Assert.Equal(-2.0, st.CalibratedToolZ, 2);
        Assert.Equal(10.0, st.Z, 2); // Retracted safely to +10 mm
    }

    [Fact]
    public void ToolpathPlannerUnwrapsTangentialAngleContinuously()
    {
        // Crossing 355 deg -> 5 deg should advance +10 deg to 365 deg, not spin -350 deg
        Assert.Equal(365.0, ToolpathPlanner.UnwrapAngleDeg(355.0, 5.0), 3);
        Assert.Equal(-5.0, ToolpathPlanner.UnwrapAngleDeg(5.0, 355.0), 3);
        Assert.Equal(455.0, ToolpathPlanner.UnwrapAngleDeg(365.0, 95.0), 3);
    }

    [Fact]
    public async Task ExecutePlanAbortsImmediatelyOnWatchdogEStop()
    {
        var mock = new MockGtsApi();
        using var ctrl = new GtsMotionController(mock, new HardwareSafetyOptions { MonitorOnly = false, EStopActiveLow = true });
        var profile = GtsMotionControllerTests.CreateProfile();
        await ctrl.ConnectAsync(profile);
        ctrl.SetServoEnabled(true);

        // Trip E-Stop (DI 3 = bit 2 low) before start
        mock.DiGpiMask &= ~(1 << 2);
        ctrl.PollHardwareOnce();

        var doc = new VectorDocument
        {
            Layers = new List<VectorLayer>
            {
                new() { Paths = new List<VectorPath> { new() { Points = new List<Point2D> { new(0, 0), new(50, 0) } } } }
            }
        };
        var plan = ToolpathPlanner.Generate(doc, profile);

        Assert.False(await ctrl.ExecutePlanAsync(plan, new JobExecutionOptions()));
        Assert.Empty(mock.LnXyzCalls);
        Assert.Equal(MachineRunState.EmergencyStop, ctrl.GetState().RunState);
    }
}
