using System;
using System.IO;
using System.IO.Compression;
using BladeFlow.Core.Updates;
using Xunit;

namespace BladeFlow.Core.Tests;

public class UpdateServiceTests
{
    [Fact]
    public void SemanticVersionComparisonDetectsNewerEqualAndOlderVersions()
    {
        Assert.True(UpdateService.IsNewerVersion("0.5.0", "v0.6.0"));
        Assert.True(UpdateService.IsNewerVersion("0.6.0", "1.0.0-beta1"));
        Assert.False(UpdateService.IsNewerVersion("v0.6.0", "0.6.0"));
        Assert.False(UpdateService.IsNewerVersion("0.6.1", "0.6.0"));
        Assert.False(UpdateService.IsNewerVersion("0.6.0", "invalid"));
    }

    [Fact]
    public void ParseGitHubReleaseJsonSelectsWinX64AssetAndRespectsSkippedVersion()
    {
        const string sampleJson = """
        {
          "tag_name": "v0.7.0",
          "name": "BladeFlow CNC v0.7.0",
          "body": "Melhorias no suporte X9 e S2.",
          "html_url": "https://github.com/Xlhoube/BladeFlow-CNC/releases/tag/v0.7.0",
          "published_at": "2026-12-05T10:00:00Z",
          "draft": false,
          "assets": [
            {
              "name": "BladeFlow_Source.zip",
              "size": 1000000,
              "browser_download_url": "https://example.invalid/source.zip"
            },
            {
              "name": "BladeFlow_CNC_v0.7.0_win-x64.zip",
              "size": 72000000,
              "browser_download_url": "https://example.invalid/BladeFlow_CNC_v0.7.0_win-x64.zip"
            }
          ]
        }
        """;

        var result = UpdateService.ParseGitHubReleaseJson(sampleJson, "0.6.0", skippedVersion: "0.7.0");
        Assert.True(result.UpdateAvailable);
        Assert.Equal("0.6.0", result.CurrentVersion);
        Assert.Equal("0.7.0", result.LatestVersion);
        Assert.Equal("BladeFlow_CNC_v0.7.0_win-x64.zip", result.AssetName);
        Assert.Equal("https://example.invalid/BladeFlow_CNC_v0.7.0_win-x64.zip", result.DownloadUrl);
        Assert.Equal(72000000, result.AssetSizeBytes);
        Assert.True(result.SkippedByUser);

        var notSkipped = UpdateService.ParseGitHubReleaseJson(sampleJson, "0.6.0", skippedVersion: null);
        Assert.False(notSkipped.SkippedByUser);

        var sameVersion = UpdateService.ParseGitHubReleaseJson(sampleJson, "0.7.0", skippedVersion: null);
        Assert.False(sameVersion.UpdateAvailable);
    }

    [Fact]
    public void ValidateUpdateZipAcceptsValidPackageAndRejectsInvalidArchive()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "BladeFlowUpdTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            string validZip = Path.Combine(tempDir, "valid.zip");
            using (var archive = ZipFile.Open(validZip, ZipArchiveMode.Create))
            {
                var e1 = archive.CreateEntry("BladeFlow.App.exe");
                using (var w = new StreamWriter(e1.Open())) w.Write("MZ");
                var e2 = archive.CreateEntry("wwwroot/index.html");
                using (var w = new StreamWriter(e2.Open())) w.Write("<html></html>");
            }

            UpdateService.ValidateUpdateZip(validZip);

            string invalidZip = Path.Combine(tempDir, "invalid.zip");
            using (var archive = ZipFile.Open(invalidZip, ZipArchiveMode.Create))
            {
                var e1 = archive.CreateEntry("readme.txt");
                using (var w = new StreamWriter(e1.Open())) w.Write("incomplete");
            }

            Assert.Throws<InvalidDataException>(() => UpdateService.ValidateUpdateZip(invalidZip));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void GenerateApplyScriptCreatesUpdaterPreservingUserHardwareDlls()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "BladeFlowScriptTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            string zipPath = Path.Combine(tempDir, "BladeFlow_Update.zip");
            string installDir = Path.Combine(tempDir, "InstallTarget");
            string scriptPath = UpdateService.GenerateApplyScript(zipPath, installDir, currentProcessId: 999999);

            Assert.True(File.Exists(scriptPath));
            string content = File.ReadAllText(scriptPath);
            Assert.Contains("$targetPid = 999999", content);
            Assert.Contains("gts.dll", content);
            Assert.Contains("mvcameracontrol.dll", content);
            Assert.Contains("Expand-Archive", content);
            Assert.Contains("BladeFlow.App.exe", content);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
