using System;
using System.Collections.Generic;
using System.IO;
using BladeFlow.Core.Commissioning;
using BladeFlow.Core.Config;
using BladeFlow.Core.Models;
using BladeFlow.Core.Motion;
using BladeFlow.Core.Spindle;
using BladeFlow.Core.Vision;
using Xunit;

namespace BladeFlow.Core.Tests;

public class CommissioningAndSettingsTests
{
    [Fact]
    public void AppSettingsStorePersistsAndReloadsSettingsAndHandlesCorruptJson()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "BladeFlowTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string settingsPath = Path.Combine(tempDir, "nested", "settings.json");

        try
        {
            var store = new AppSettingsStore(settingsPath);
            var original = new AppSettings
            {
                ActiveProfileId = "x9-2516",
                ImportedTpsFolders = new List<string> { @"C:\TPS\TPSParameters" },
                EStopActiveLow = true,
                CollisionActiveLow = false,
                OutputsActiveLow = true,
                PreferredSpeedLimitPercent = 25,
                Spindle = new SpindleConfig
                {
                    Enabled = true,
                    ComPort = "COM5",
                    BaudRate = 19200,
                    SlaveAddress = 2,
                    MaxRpm = 48000
                },
                Camera = new CameraParameters
                {
                    Exposure = 12000,
                    Gain = 6.5,
                    Threshold = 90,
                    MmPerPixel = 0.05,
                    ExpectedMarkRadiusMm = 3.0
                }
            };

            var rec = new ProfileCommissioningRecord { ProfileId = "x9-2516" };
            CommissioningService.SetStepStatus(rec, "env_dlls", CommissioningStepStatus.Passed, "DLLs verificadas");
            original.CommissioningByProfile["x9-2516"] = rec;

            store.Save(original);
            Assert.True(File.Exists(settingsPath));

            var reloaded = store.Load();
            Assert.Equal("x9-2516", reloaded.ActiveProfileId);
            Assert.Single(reloaded.ImportedTpsFolders);
            Assert.Equal(@"C:\TPS\TPSParameters", reloaded.ImportedTpsFolders[0]);
            Assert.False(reloaded.CollisionActiveLow);
            Assert.Equal(25, reloaded.PreferredSpeedLimitPercent);
            Assert.Equal("COM5", reloaded.Spindle.ComPort);
            Assert.NotNull(reloaded.Camera);
            Assert.Equal(12000, reloaded.Camera!.Exposure);
            Assert.True(reloaded.CommissioningByProfile.ContainsKey("x9-2516"));
            Assert.Equal(CommissioningStepStatus.Passed, reloaded.CommissioningByProfile["x9-2516"].Steps["env_dlls"].Status);

            File.WriteAllText(settingsPath, "{ not valid json !!!");
            var fallback = store.Load();
            Assert.NotNull(fallback);
            Assert.Equal(10, fallback.PreferredSpeedLimitPercent);
            Assert.Empty(fallback.ImportedTpsFolders);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void CommissioningServiceEvaluatesProgressiveAutoChecksAndComputesReadiness()
    {
        var profile = new MachineProfile
        {
            Id = "s2-9062",
            Name = "TPS S2 (900×620)",
            ModelType = MachineModelType.S2,
            TableWidthMm = 900,
            TableHeightMm = 620
        };

        var stateMonitor = new ControllerState
        {
            Mode = ControllerMode.GtsHardware,
            RunState = MachineRunState.Idle,
            MonitorOnly = true,
            ServoEnabled = false,
            SpeedLimitPercent = 10,
            IsHomed = true,
            DryRunActive = true,
            Io = new DigitalIoSnapshot
            {
                EStopActive = false,
                CollisionTriggered = false
            }
        };

        var alignment = new AlignmentResult
        {
            Success = true,
            MaxResidualMm = 0.08,
            MarksUsed = 4,
            Message = "Alinhamento OK"
        };

        var saved = new ProfileCommissioningRecord { ProfileId = profile.Id };
        var snapshot = CommissioningService.Evaluate(
            profile,
            stateMonitor,
            gtsAvailable: true,
            gtsDllPath: @"C:\TPS\gts.dll",
            mvAvailable: true,
            mvDllPath: @"C:\MVS\MvCameraControl.dll",
            alignment,
            saved);

        Assert.Equal(8, snapshot.TotalCount);
        Assert.Equal(0, snapshot.CompletedCount);
        Assert.False(snapshot.ReadyForProduction);

        Assert.True(AssertStep(snapshot, "env_dlls").AutoCheckPassed);
        Assert.True(AssertStep(snapshot, "gts_readonly").AutoCheckPassed);
        Assert.True(AssertStep(snapshot, "safety_inputs").AutoCheckPassed);
        Assert.True(AssertStep(snapshot, "io_outputs").AutoCheckPassed);
        Assert.False(AssertStep(snapshot, "servos_jog_10").AutoCheckPassed);
        Assert.True(AssertStep(snapshot, "homing_aki").AutoCheckPassed);
        Assert.True(AssertStep(snapshot, "dry_run_air").AutoCheckPassed);
        Assert.True(AssertStep(snapshot, "ccd_alignment").AutoCheckPassed);

        var stateActiveJog = new ControllerState
        {
            Mode = ControllerMode.GtsHardware,
            RunState = MachineRunState.Idle,
            MonitorOnly = false,
            ServoEnabled = true,
            SpeedLimitPercent = 10
        };
        var jogSnapshot = CommissioningService.Evaluate(profile, stateActiveJog, true, null, true, null, null, saved);
        Assert.True(AssertStep(jogSnapshot, "servos_jog_10").AutoCheckPassed);

        foreach (var step in snapshot.Steps)
            CommissioningService.SetStepStatus(saved, step.Id, CommissioningStepStatus.Passed, "OK");

        var readySnapshot = CommissioningService.Evaluate(profile, stateMonitor, true, null, true, null, alignment, saved);
        Assert.Equal(8, readySnapshot.CompletedCount);
        Assert.True(readySnapshot.ReadyForProduction);
    }

    [Fact]
    public void CommissioningServiceStepUpdatesAndResetWorkPerProfile()
    {
        var rec = new ProfileCommissioningRecord { ProfileId = "x9-2516" };
        CommissioningService.SetStepStatus(rec, "safety_inputs", CommissioningStepStatus.Failed, "Polaridade invertida no pino DI3");

        Assert.True(rec.Steps.ContainsKey("safety_inputs"));
        Assert.Equal(CommissioningStepStatus.Failed, rec.Steps["safety_inputs"].Status);
        Assert.Equal("Polaridade invertida no pino DI3", rec.Steps["safety_inputs"].OperatorNote);
        Assert.NotNull(rec.Steps["safety_inputs"].VerifiedAtUtc);

        CommissioningService.SetStepStatus(rec, "safety_inputs", CommissioningStepStatus.Passed, "Corrigido NC");
        Assert.Equal(CommissioningStepStatus.Passed, rec.Steps["safety_inputs"].Status);

        CommissioningService.ResetProfile(rec);
        Assert.Empty(rec.Steps);
    }

    [Fact]
    public void DiagnosticReportMarkdownIncludesProfileDllsIoAndChecklist()
    {
        var profile = new MachineProfile
        {
            Id = "x9-2516",
            Name = "TPS X9 2516 (2500×1600)",
            ModelType = MachineModelType.X9_2516,
            TableWidthMm = 2500,
            TableHeightMm = 1600
        };

        var state = new ControllerState
        {
            Mode = ControllerMode.GtsHardware,
            RunState = MachineRunState.Idle,
            X = 123.45,
            Y = 678.90,
            Z = 10.0,
            Io = new DigitalIoSnapshot
            {
                RawDiMask = 0x1A2B,
                RawDoMask = 0x00C3
            }
        };

        var saved = new ProfileCommissioningRecord { ProfileId = profile.Id };
        CommissioningService.SetStepStatus(saved, "env_dlls", CommissioningStepStatus.Passed, "Ambas x64");

        var report = CommissioningService.BuildDiagnosticReport(
            "0.5.0",
            profile,
            state,
            new HardwareSafetyOptions { MonitorOnly = true, SpeedLimitPercent = 10 },
            new SpindleConfig { Enabled = true, ComPort = "COM4" },
            gtsAvailable: true,
            gtsDllPath: @"C:\TPS\gts.dll",
            mvAvailable: false,
            mvDllPath: null,
            lastAlignment: new AlignmentResult { Success = true, MarksUsed = 4, MaxResidualMm = 0.04, RmsErrorMm = 0.02, Message = "OK" },
            savedCommissioning: saved,
            recentLogs: new[] { "[14:00:00] Teste inicial concluído" });

        string md = CommissioningService.FormatDiagnosticMarkdown(report);

        Assert.Contains("TPS X9 2516 (2500×1600)", md);
        Assert.Contains(@"C:\TPS\gts.dll", md);
        Assert.Contains("0x1A2B", md);
        Assert.Contains("0x00C3", md);
        Assert.Contains("COM4", md);
        Assert.Contains("Ambiente 64-bit e DLLs", md);
        Assert.Contains("Câmara CCD Hikvision e Alinhamento de 4 Marcas", md);
        Assert.Contains("Teste inicial concluído", md);
    }

    private static CommissioningStepState AssertStep(CommissioningSnapshot snapshot, string id)
    {
        var step = snapshot.Steps.Find(s => s.Id == id);
        Assert.NotNull(step);
        return step!;
    }
}
