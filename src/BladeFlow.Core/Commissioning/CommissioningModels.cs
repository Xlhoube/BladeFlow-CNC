using System;
using System.Collections.Generic;
using BladeFlow.Core.Models;
using BladeFlow.Core.Motion;
using BladeFlow.Core.Spindle;
using BladeFlow.Core.Vision;

namespace BladeFlow.Core.Commissioning;

public enum CommissioningStepStatus
{
    Pending,
    Passed,
    Failed,
    Skipped
}

public sealed class CommissioningStepState
{
    public string Id { get; set; } = string.Empty;
    public int Order { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string SafetyNote { get; set; } = string.Empty;
    public CommissioningStepStatus Status { get; set; } = CommissioningStepStatus.Pending;
    public bool AutoCheckPassed { get; set; }
    public string AutoCheckDetail { get; set; } = string.Empty;
    public string OperatorNote { get; set; } = string.Empty;
    public DateTimeOffset? VerifiedAtUtc { get; set; }
}

public sealed class CommissioningSnapshot
{
    public string ProfileId { get; set; } = string.Empty;
    public string ProfileName { get; set; } = string.Empty;
    public MachineModelType ModelType { get; set; }
    public int CompletedCount { get; set; }
    public int TotalCount { get; set; }
    public bool ReadyForProduction { get; set; }
    public List<CommissioningStepState> Steps { get; set; } = new();
}

public sealed class DiagnosticReport
{
    public DateTimeOffset GeneratedAtUtc { get; set; }
    public string AppVersion { get; set; } = string.Empty;
    public string OsDescription { get; set; } = string.Empty;
    public string ProcessArchitecture { get; set; } = string.Empty;
    public string ProfileId { get; set; } = string.Empty;
    public string ProfileName { get; set; } = string.Empty;
    public MachineModelType ModelType { get; set; }
    public double TableWidthMm { get; set; }
    public double TableHeightMm { get; set; }
    public bool GtsAvailable { get; set; }
    public string? GtsDllPath { get; set; }
    public bool MvAvailable { get; set; }
    public string? MvDllPath { get; set; }
    public ControllerState ControllerState { get; set; } = new();
    public HardwareSafetyOptions SafetyOptions { get; set; } = new();
    public SpindleConfig SpindleConfig { get; set; } = new();
    public AlignmentResult? LastAlignment { get; set; }
    public CommissioningSnapshot Commissioning { get; set; } = new();
    public List<string> RecentLogs { get; set; } = new();
}
