using System;
using System.Collections.Generic;
using System.IO;
using BladeFlow.Core.Commissioning;
using BladeFlow.Core.Config;
using BladeFlow.Core.Models;
using BladeFlow.Core.Motion;
using BladeFlow.Core.Vision;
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

    [Fact]
    public void EvaluateStep1Dlls_DefaultsToPassingWhenGtsPresentAndMvMissing()
    {
        var outcome = CommissioningService.EvaluateStep1Dlls(
            is64BitProcess: true,
            gtsAvailable: true,
            gtsDllPath: @"C:\BladeFlow\gts.dll",
            mvAvailable: false,
            mvDllPath: null);

        Assert.True(outcome.Passed);
        Assert.Equal(CommissioningStepStatus.Passed, outcome.Status);
        Assert.Contains("gts.dll", outcome.Message);
        Assert.Contains("opcional", outcome.Message, StringComparison.OrdinalIgnoreCase);

        var snap = CommissioningService.Evaluate(
            new MachineProfile { Id = "x9-real", Name = "X9 Real", ModelType = MachineModelType.X9_2516 },
            new ControllerState { Mode = ControllerMode.Simulation },
            gtsAvailable: true,
            gtsDllPath: @"C:\BladeFlow\gts.dll",
            mvAvailable: false,
            mvDllPath: null,
            alignment: null,
            saved: null);

        var step1 = snap.Steps.Find(s => s.Id == "env_dlls");
        Assert.NotNull(step1);
        Assert.True(step1!.AutoCheckPassed);
        Assert.Contains("opcional", step1.AutoCheckDetail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HikvisionNativeBridge_FindsDllInCustomAndAdditionalFoldersAndRejects32BitPe()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "BladeFlowMvTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);

        try
        {
            // 1. Create a fake 32-bit x86 PE header (0x014C) and a fake 64-bit x64 PE header (0x8664)
            string x86Dir = Path.Combine(tempRoot, "win32");
            string x64TpsRoot = Path.Combine(tempRoot, "TPSStudio");
            string x64ParamsDir = Path.Combine(x64TpsRoot, "TPSParameters");
            Directory.CreateDirectory(x86Dir);
            Directory.CreateDirectory(x64ParamsDir);

            string x86Dll = Path.Combine(x86Dir, HikvisionNativeBridge.DllName);
            string x64Dll = Path.Combine(x64TpsRoot, HikvisionNativeBridge.DllName);
            WriteMinimalPeStub(x86Dll, 0x014C); // x86 32-bit
            WriteMinimalPeStub(x64Dll, 0x8664); // x64 64-bit

            Assert.True(HikvisionNativeBridge.IsExplicitly32BitPe(x86Dll));
            Assert.False(HikvisionNativeBridge.IsExplicitly32BitPe(x64Dll));

            // 32-bit custom path is ignored while 64-bit DLL beside parent of trailing-slash additional folder is found
            string? resolved = HikvisionNativeBridge.FindMvCameraDllPath(
                profileSourceFolder: null,
                additionalSearchFolders: new[] { x64ParamsDir + Path.DirectorySeparatorChar },
                customDllPath: x86Dll);

            Assert.Equal(Path.GetFullPath(x64Dll), resolved);

            // Explicit 64-bit custom path resolves directly
            string? resolvedCustom = HikvisionNativeBridge.FindMvCameraDllPath(
                profileSourceFolder: null,
                additionalSearchFolders: null,
                customDllPath: x64Dll);

            Assert.Equal(Path.GetFullPath(x64Dll), resolvedCustom);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void HikvisionNativeBridge_FindsDllInNestedEquipmentSubfolder()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "BladeFlowMvNested_" + Guid.NewGuid().ToString("N"));
        try
        {
            string equipmentRoot = Path.Combine(tempRoot, "X9-1612");
            string nestedCameraDir = Path.Combine(equipmentRoot, "Camera", "SDK");
            string tpsParamsDir = Path.Combine(equipmentRoot, "TPSParameters");
            Directory.CreateDirectory(nestedCameraDir);
            Directory.CreateDirectory(tpsParamsDir);

            string x64Dll = Path.Combine(nestedCameraDir, HikvisionNativeBridge.DllName);
            WriteMinimalPeStub(x64Dll, 0x8664);

            string? resolved = HikvisionNativeBridge.FindMvCameraDllPath(
                profileSourceFolder: tpsParamsDir,
                additionalSearchFolders: new[] { equipmentRoot },
                customDllPath: null);

            Assert.Equal(Path.GetFullPath(x64Dll), resolved);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void HikvisionNativeBridge_FindMvCameraDllInFolders_Distinguishes32BitAnd64Bit()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "BladeFlowMvBits_" + Guid.NewGuid().ToString("N"));
        try
        {
            string eqDir = Path.Combine(tempRoot, "Equipamento32");
            string subDir = Path.Combine(eqDir, "Camera");
            Directory.CreateDirectory(subDir);

            string x86Dll = Path.Combine(subDir, HikvisionNativeBridge.DllName);
            WriteMinimalPeStub(x86Dll, 0x014C);

            string? as64 = HikvisionNativeBridge.FindMvCameraDllInFolders(new[] { eqDir }, want32Bit: false, maxDepth: 3);
            string? as32 = HikvisionNativeBridge.FindMvCameraDllInFolders(new[] { eqDir }, want32Bit: true, maxDepth: 3);

            Assert.Null(as64);
            Assert.Equal(Path.GetFullPath(x86Dll), as32);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void Evaluate_Reports32BitMvPathInStep1AutoCheckDetail()
    {
        const string sample32Path = @"C:\Equipamento\Camera\MvCameraControl.dll";
        var snap = CommissioningService.Evaluate(
            new MachineProfile { Id = "x9-32bit", Name = "X9 32bit", ModelType = MachineModelType.X9_2516 },
            new ControllerState { Mode = ControllerMode.Simulation },
            gtsAvailable: true,
            gtsDllPath: @"C:\Equipamento\gts.dll",
            mvAvailable: false,
            mvDllPath: null,
            alignment: null,
            saved: null,
            mv32BitPath: sample32Path);

        var step1 = snap.Steps.Find(s => s.Id == "env_dlls");
        Assert.NotNull(step1);
        Assert.Contains("32-bit", step1!.AutoCheckDetail, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(sample32Path, step1.AutoCheckDetail, StringComparison.OrdinalIgnoreCase);
    }

    private static void WriteMinimalPeStub(string path, ushort machine)
    {
        byte[] buf = new byte[128];
        buf[0] = (byte)'M';
        buf[1] = (byte)'Z';
        // e_lfanew = 0x40
        buf[0x3C] = 0x40;
        // PE\0\0 at 0x40
        buf[0x40] = (byte)'P';
        buf[0x41] = (byte)'E';
        buf[0x42] = 0x00;
        buf[0x43] = 0x00;
        // Machine field at 0x44
        buf[0x44] = (byte)(machine & 0xFF);
        buf[0x45] = (byte)((machine >> 8) & 0xFF);
        File.WriteAllBytes(path, buf);
    }
}
