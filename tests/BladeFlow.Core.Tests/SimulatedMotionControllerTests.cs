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
}
