using System;

namespace BladeFlow.Core.Updates;

public sealed class UpdateCheckResult
{
    public bool UpdateAvailable { get; set; }
    public string CurrentVersion { get; set; } = string.Empty;
    public string LatestVersion { get; set; } = string.Empty;
    public string ReleaseTitle { get; set; } = string.Empty;
    public string ReleaseNotes { get; set; } = string.Empty;
    public string ReleaseUrl { get; set; } = string.Empty;
    public DateTimeOffset? PublishedAtUtc { get; set; }
    public string? AssetName { get; set; }
    public string? DownloadUrl { get; set; }
    public long AssetSizeBytes { get; set; }
    public bool SkippedByUser { get; set; }
    public bool OfflineOrError { get; set; }
    public string StatusMessage { get; set; } = string.Empty;
}

public sealed class UpdateDownloadProgress
{
    public string Stage { get; set; } = string.Empty;
    public double Percent { get; set; }
    public string Message { get; set; } = string.Empty;
}

public sealed class UpdateInstallResult
{
    public bool Started { get; set; }
    public string Message { get; set; } = string.Empty;
    public string? StagingZipPath { get; set; }
    public string? UpdaterScriptPath { get; set; }
}
