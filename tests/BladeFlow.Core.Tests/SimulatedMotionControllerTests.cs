using System.Collections.Generic;
using System.Threading.Tasks;
using BladeFlow.Core.Models;
using BladeFlow.Core.Motion;
using BladeFlow.Core.Planning;
using Xunit;

namespace BladeFlow.Core.Tests;

public class SimulatedMotionControllerTests
{
    [Fact]
    public async Task EnforcesSoftLimitsVacuumConveyorAndEStop()
    {
        using var sim = new SimulatedMotionController();
        var profile = new MachineProfile { Name = "S2", TableWidthMm = 900, TableHeightMm = 620 };

        Assert.True(await sim.ConnectAsync(profile));
        Assert.True(await sim.HomeAllAsync());
        Assert.True(sim.GetState().IsHomed);

        // Jog clamped within 900x620 bed
        await sim.JogAsync("X", 2000, 50);
        Assert.Equal(900.0, sim.GetState().X);

        await sim.JogAsync("Y", -100, 50);
        Assert.Equal(0.0, sim.GetState().Y);

        // Vacuum & Conveyor
        sim.SetVacuumMaster(true);
        sim.SetVacuumZone(1, true);
        Assert.True(sim.GetState().Io.VacuumMasterOn);
        Assert.True(sim.GetState().Io.VacuumZonesOn[1]);

        await sim.FeedConveyorAsync(150.0, 40.0);
        Assert.Equal(150.0, sim.GetState().ConveyorPosMm);

        // Execute short cut plan
        var doc = new VectorDocument
        {
            Layers = new List<VectorLayer>
            {
                new()
                {
                    Operation = CutOperationType.OscillatingKnife,
                    SpeedMmPerSec = 40,
                    Paths = new List<VectorPath>
                    {
                        new() { Points = new List<Point2D> { new(10, 10), new(50, 10) } }
                    }
                }
            }
        };
        var plan = ToolpathPlanner.Generate(doc, profile);
        Assert.True(await sim.ExecutePlanAsync(plan));
        Assert.Equal(1.0, sim.GetState().JobProgress, 2);

        // Emergency stop safety interlock
        sim.EmergencyStop();
        var estopState = sim.GetState();
        Assert.Equal(MachineRunState.EmergencyStop, estopState.RunState);
        Assert.True(estopState.Io.EStopActive);
        Assert.False(estopState.Io.VacuumMasterOn);
        Assert.False(await sim.JogAsync("X", 10, 10));

        Assert.True(sim.ResetAlarm());
        Assert.Equal(MachineRunState.Idle, sim.GetState().RunState);
    }

    [Fact]
    public async Task HomesXyAndZScopesWithoutSideEffects()
    {
        using var sim = new SimulatedMotionController();
        var profile = new MachineProfile { Name = "X9", TableWidthMm = 2500, TableHeightMm = 1600 };

        Assert.True(await sim.ConnectAsync(profile));
        await sim.JogAsync("X", 120, 50);
        await sim.JogAsync("Y", 85, 50);
        await sim.JogAsync("Z", -15, 50); // Z = -5.0
        await sim.JogAsync("A", 45, 50);

        // Reset Z only: keeps X, Y, A and IsHomed untouched
        Assert.True(await sim.HomeAxesAsync("Z"));
        var stZ = sim.GetState();
        Assert.Equal(10.0, stZ.Z, 2);
        Assert.Equal(120.0, stZ.X, 2);
        Assert.Equal(85.0, stZ.Y, 2);
        Assert.Equal(45.0, stZ.AngleDeg, 2);
        Assert.False(stZ.IsHomed);

        // Reset Z/A: resets Z and AngleDeg while keeping X and Y untouched
        await sim.JogAsync("Z", -12, 50);
        Assert.True(await sim.HomeAxesAsync("ZA"));
        var stZa = sim.GetState();
        Assert.Equal(10.0, stZa.Z, 2);
        Assert.Equal(0.0, stZa.AngleDeg, 2);
        Assert.Equal(120.0, stZa.X, 2);
        Assert.Equal(85.0, stZa.Y, 2);
        Assert.False(stZa.IsHomed);

        // Reset XY: zeroes X, Y, raises Z safely to 10.0 and marks IsHomed
        await sim.JogAsync("Z", -12, 50); // Z = -2.0
        Assert.True(await sim.HomeAxesAsync("XY"));
        var stXy = sim.GetState();
        Assert.Equal(0.0, stXy.X, 2);
        Assert.Equal(0.0, stXy.Y, 2);
        Assert.Equal(10.0, stXy.Z, 2);
        Assert.True(stXy.IsHomed);
    }

    [Fact]
    public async Task JogNotifiesWhenBlockedByMonitorOnly()
    {
        using var sim = new SimulatedMotionController();
        var profile = new MachineProfile { Name = "X9", TableWidthMm = 2500, TableHeightMm = 1600 };
        Assert.True(await sim.ConnectAsync(profile));

        sim.UpdateSafetyOptions(new HardwareSafetyOptions { MonitorOnly = true, SpeedLimitPercent = 100 });
        ControllerState? notified = null;
        sim.StateChanged += st => notified = st;

        Assert.False(await sim.JogAsync("X", 10, 60));
        Assert.NotNull(notified);
        Assert.Contains("Só Leitura", notified!.StatusMessage);
        Assert.Equal(0.0, sim.GetState().X, 2);

        sim.UpdateSafetyOptions(new HardwareSafetyOptions { MonitorOnly = false, SpeedLimitPercent = 100 });
        Assert.True(sim.SetServoEnabled(true));
        Assert.True(await sim.JogAsync("X", 10, 60));
        Assert.Equal(10.0, sim.GetState().X, 2);
    }
}
