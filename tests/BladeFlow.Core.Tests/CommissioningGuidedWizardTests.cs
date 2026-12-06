using BladeFlow.Core.Commissioning;
using BladeFlow.Core.Config;
using BladeFlow.Core.Models;
using BladeFlow.Core.Motion;
using Xunit;

namespace BladeFlow.Core.Tests;

public class CommissioningGuidedWizardTests
{
    [Fact]
    public void EvaluateStep1Dlls_PassesWhenX64AndBothDllsPresent()
    {
        var outcome = CommissioningService.EvaluateStep1Dlls(
            is64BitProcess: true,
            gtsAvailable: true,
            gtsDllPath: @"C:\BladeFlow\gts.dll",
            mvAvailable: true,
            mvDllPath: @"C:\Program Files\MVS\MvCameraControl.dll",
            allowWithoutCamera: false);

        Assert.True(outcome.Passed);
        Assert.Equal(CommissioningStepStatus.Passed, outcome.Status);
        Assert.Contains(outcome.Checks, c => c.Contains("gts.dll"));
        Assert.Contains(outcome.Checks, c => c.Contains("MvCameraControl.dll"));
    }

    [Fact]
    public void EvaluateStep1Dlls_FailsWhenGtsMissing()
    {
        var outcome = CommissioningService.EvaluateStep1Dlls(
            is64BitProcess: true,
            gtsAvailable: false,
            gtsDllPath: null,
            mvAvailable: true,
            mvDllPath: @"C:\MVS\MvCameraControl.dll",
            allowWithoutCamera: true);

        Assert.False(outcome.Passed);
        Assert.Equal(CommissioningStepStatus.Failed, outcome.Status);
    }

    [Fact]
    public void EvaluateStep1Dlls_FailsWhenMvMissingUnlessAllowedWithoutCamera()
    {
        var blocked = CommissioningService.EvaluateStep1Dlls(
            is64BitProcess: true,
            gtsAvailable: true,
            gtsDllPath: @"C:\BladeFlow\gts.dll",
            mvAvailable: false,
            mvDllPath: null,
            allowWithoutCamera: false);

        Assert.False(blocked.Passed);
        Assert.Equal(CommissioningStepStatus.Failed, blocked.Status);

        var bypassed = CommissioningService.EvaluateStep1Dlls(
            is64BitProcess: true,
            gtsAvailable: true,
            gtsDllPath: @"C:\BladeFlow\gts.dll",
            mvAvailable: false,
            mvDllPath: null,
            allowWithoutCamera: true);

        Assert.True(bypassed.Passed);
        Assert.Equal(CommissioningStepStatus.Passed, bypassed.Status);
    }

    [Fact]
    public void EvaluateStep2GtsReadOnly_PassesOnGtsMonitorOnlyAndFailsWhenDisconnected()
    {
        var simState = new ControllerState
        {
            Mode = ControllerMode.Simulation,
            RunState = MachineRunState.Idle,
            MonitorOnly = true,
            ServoEnabled = false
        };
        var failSim = CommissioningService.EvaluateStep2GtsReadOnly(simState, connectSucceeded: false, "Placa ausente");
        Assert.False(failSim.Passed);
        Assert.Equal(CommissioningStepStatus.Failed, failSim.Status);

        var gtsState = new ControllerState
        {
            Mode = ControllerMode.GtsHardware,
            RunState = MachineRunState.Idle,
            MonitorOnly = true,
            ServoEnabled = false,
            X = 12.5,
            Y = 34.0,
            Z = 10.0,
            Io = new DigitalIoSnapshot { RawDiMask = 0x0005, RawDoMask = 0x0001 }
        };
        var okGts = CommissioningService.EvaluateStep2GtsReadOnly(gtsState, connectSucceeded: true);
        Assert.True(okGts.Passed);
        Assert.Equal(CommissioningStepStatus.Passed, okGts.Status);
        Assert.Contains(okGts.Checks, c => c.Contains("DI=0x0005"));
    }

    [Fact]
    public void CanRunStep_EnforcesSequentialOrder()
    {
        var rec = new ProfileCommissioningRecord { ProfileId = "test" };

        Assert.True(CommissioningService.CanRunStep(rec, "env_dlls"));
        Assert.False(CommissioningService.CanRunStep(rec, "gts_readonly"));

        CommissioningService.SetStepStatus(rec, "env_dlls", CommissioningStepStatus.Failed, "missing");
        Assert.False(CommissioningService.CanRunStep(rec, "gts_readonly"));

        CommissioningService.SetStepStatus(rec, "env_dlls", CommissioningStepStatus.Passed, "ok");
        Assert.True(CommissioningService.CanRunStep(rec, "gts_readonly"));
        Assert.False(CommissioningService.CanRunStep(rec, "safety_inputs"));
    }

    [Fact]
    public void CompleteRemainingForSimulation_MarksAllPendingAndFailedStepsPassed()
    {
        var rec = new ProfileCommissioningRecord { ProfileId = "sim-test" };
        CommissioningService.SetStepStatus(rec, "env_dlls", CommissioningStepStatus.Passed, "Real DLLs verified");
        CommissioningService.SetStepStatus(rec, "gts_readonly", CommissioningStepStatus.Failed, "No card");

        CommissioningService.CompleteRemainingForSimulation(rec);

        Assert.Equal(8, rec.Steps.Count);
        Assert.All(rec.Steps.Values, s => Assert.Equal(CommissioningStepStatus.Passed, s.Status));
        Assert.Equal("Real DLLs verified", rec.Steps["env_dlls"].OperatorNote);
        Assert.Contains("[Simulação]", rec.Steps["gts_readonly"].OperatorNote);
        Assert.Contains("[Simulação]", rec.Steps["ccd_alignment"].OperatorNote);
    }

    [Fact]
    public void CompleteRemainingForSimulation_ResultsInReadySnapshot()
    {
        var rec = new ProfileCommissioningRecord { ProfileId = "sim-ready" };
        CommissioningService.CompleteRemainingForSimulation(rec);

        var snap = CommissioningService.Evaluate(
            new MachineProfile { Id = "sim-ready", Name = "Sim", ModelType = MachineModelType.X9_2516 },
            new ControllerState { Mode = ControllerMode.Simulation },
            gtsAvailable: false,
            gtsDllPath: null,
            mvAvailable: false,
            mvDllPath: null,
            alignment: null,
            saved: rec);

        Assert.Equal(8, snap.CompletedCount);
        Assert.True(snap.ReadyForProduction);
    }
}
