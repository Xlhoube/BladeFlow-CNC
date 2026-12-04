using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BladeFlow.Core.Updates;

/// <summary>
/// Checks GitHub Releases for newer BladeFlow CNC versions, downloads/verifies ZIP updates,
/// and generates a safe PowerShell self-updater script that preserves hardware DLLs.
/// </summary>
public static class UpdateService
{
    public const string DefaultRepoOwner = "Xlhoube";
    public const string DefaultRepoName = "BladeFlow-CNC";

    private static readonly HttpClient SharedHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(8)
    };

    public static string NormalizeVersion(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        string s = raw.Trim();
        if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            s = s[1..].Trim();

        int dashIdx = s.IndexOf('-');
        if (dashIdx >= 0) s = s[..dashIdx];

        int plusIdx = s.IndexOf('+');
        if (plusIdx >= 0) s = s[..plusIdx];

        return s.Trim();
    }

    public static Version? ParseSemanticVersion(string? raw)
    {
        string norm = NormalizeVersion(raw);
        if (string.IsNullOrWhiteSpace(norm))
            return null;

        if (!norm.Contains('.'))
            norm += ".0.0";

        if (!Version.TryParse(norm, out var parsed))
            return null;

        return new Version(
            Math.Max(0, parsed.Major),
            Math.Max(0, parsed.Minor),
            Math.Max(0, parsed.Build));
    }

    public static bool IsNewerVersion(string currentVersion, string candidateVersion)
    {
        var cur = ParseSemanticVersion(currentVersion);
        var cand = ParseSemanticVersion(candidateVersion);
        if (cur == null || cand == null)
            return false;

        return cand > cur;
    }

    public static UpdateCheckResult ParseGitHubReleaseJson(
        string json,
        string currentVersion,
        string? skippedVersion = null)
    {
        string curNorm = NormalizeVersion(currentVersion);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        bool isDraft = root.TryGetProperty("draft", out var draftEl) && draftEl.ValueKind == JsonValueKind.True;
        string tag = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? "" : "";
        string latestNorm = NormalizeVersion(tag);
        string title = root.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? tag : tag;
        string body = root.TryGetProperty("body", out var bodyEl) ? bodyEl.GetString() ?? "" : "";
        string htmlUrl = root.TryGetProperty("html_url", out var urlEl) ? urlEl.GetString() ?? "" : "";

        DateTimeOffset? publishedAt = null;
        if (root.TryGetProperty("published_at", out var pubEl) &&
            pubEl.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(pubEl.GetString(), out var parsedDate))
        {
            publishedAt = parsedDate;
        }

        string? assetName = null;
        string? downloadUrl = null;
        long assetSize = 0;

        if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
        {
            string? fallbackName = null;
            string? fallbackUrl = null;
            long fallbackSize = 0;

            foreach (var asset in assetsEl.EnumerateArray())
            {
                string aName = asset.TryGetProperty("name", out var an) ? an.GetString() ?? "" : "";
                string aUrl = asset.TryGetProperty("browser_download_url", out var au) ? au.GetString() ?? "" : "";
                long aSize = asset.TryGetProperty("size", out var asz) && asz.TryGetInt64(out long sVal) ? sVal : 0;

                if (string.IsNullOrWhiteSpace(aName) || string.IsNullOrWhiteSpace(aUrl))
                    continue;

                if (aName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    if (aName.Contains("win-x64", StringComparison.OrdinalIgnoreCase))
                    {
                        assetName = aName;
                        downloadUrl = aUrl;
                        assetSize = aSize;
                        break;
                    }

                    if (fallbackUrl == null)
                    {
                        fallbackName = aName;
                        fallbackUrl = aUrl;
                        fallbackSize = aSize;
                    }
                }
            }

            if (downloadUrl == null && fallbackUrl != null)
            {
                assetName = fallbackName;
                downloadUrl = fallbackUrl;
                assetSize = fallbackSize;
            }
        }

        bool isNewer = !isDraft && IsNewerVersion(curNorm, latestNorm);
        bool updateAvailable = isNewer && !string.IsNullOrWhiteSpace(downloadUrl);
        bool skipped = !string.IsNullOrWhiteSpace(skippedVersion) &&
                       !string.IsNullOrWhiteSpace(latestNorm) &&
                       string.Equals(NormalizeVersion(skippedVersion), latestNorm, StringComparison.OrdinalIgnoreCase);

        string statusMsg;
        if (updateAvailable)
            statusMsg = $"Nova versão v{latestNorm} disponível.";
        else if (isNewer && string.IsNullOrWhiteSpace(downloadUrl))
            statusMsg = $"Versão v{latestNorm} publicada sem ficheiro .zip associável.";
        else
            statusMsg = $"A aplicação está actualizada (v{curNorm}).";

        return new UpdateCheckResult
        {
            UpdateAvailable = updateAvailable,
            CurrentVersion = curNorm,
            LatestVersion = latestNorm,
            ReleaseTitle = title,
            ReleaseNotes = body,
            ReleaseUrl = htmlUrl,
            PublishedAtUtc = publishedAt,
            AssetName = assetName,
            DownloadUrl = downloadUrl,
            AssetSizeBytes = assetSize,
            SkippedByUser = skipped,
            OfflineOrError = false,
            StatusMessage = statusMsg
        };
    }

    public static async Task<UpdateCheckResult> CheckForUpdateAsync(
        string currentVersion,
        string repoOwner = DefaultRepoOwner,
        string repoName = DefaultRepoName,
        string? skippedVersion = null,
        HttpClient? httpClient = null,
        CancellationToken ct = default)
    {
        string curNorm = NormalizeVersion(currentVersion);
        string owner = string.IsNullOrWhiteSpace(repoOwner) ? DefaultRepoOwner : repoOwner.Trim();
        string repo = string.IsNullOrWhiteSpace(repoName) ? DefaultRepoName : repoName.Trim();
        string url = $"https://api.github.com/repos/{owner}/{repo}/releases/latest";

        try
        {
            var client = httpClient ?? SharedHttpClient;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(8));

            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.UserAgent.Clear();
            req.Headers.UserAgent.Add(new ProductInfoHeaderValue("BladeFlow-CNC", string.IsNullOrEmpty(curNorm) ? "0.6.0" : curNorm));
            req.Headers.Accept.Clear();
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

            using var resp = await client.SendAsync(req, cts.Token).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.NotFound)
            {
                return new UpdateCheckResult
                {
                    UpdateAvailable = false,
                    CurrentVersion = curNorm,
                    LatestVersion = curNorm,
                    ReleaseUrl = $"https://github.com/{owner}/{repo}/releases",
                    OfflineOrError = false,
                    StatusMessage = "Ainda não existem versões publicadas no GitHub."
                };
            }

            if (!resp.IsSuccessStatusCode)
            {
                return new UpdateCheckResult
                {
                    UpdateAvailable = false,
                    CurrentVersion = curNorm,
                    LatestVersion = curNorm,
                    ReleaseUrl = $"https://github.com/{owner}/{repo}/releases",
                    OfflineOrError = true,
                    StatusMessage = "Sem ligação à internet ou GitHub indisponível."
                };
            }

            string json = await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            return ParseGitHubReleaseJson(json, curNorm, skippedVersion);
        }
        catch
        {
            return new UpdateCheckResult
            {
                UpdateAvailable = false,
                CurrentVersion = curNorm,
                LatestVersion = curNorm,
                ReleaseUrl = $"https://github.com/{owner}/{repo}/releases",
                OfflineOrError = true,
                StatusMessage = "Sem ligação à internet ou GitHub indisponível."
            };
        }
    }

    public static void ValidateUpdateZip(string zipPath)
    {
        if (!File.Exists(zipPath))
            throw new FileNotFoundException("Ficheiro de actualização não encontrado.", zipPath);

        using var archive = ZipFile.OpenRead(zipPath);
        var entries = archive.Entries
            .Select(e => e.FullName.Replace('\\', '/').TrimStart('/'))
            .ToList();

        bool hasExe = entries.Any(e => e.Equals("BladeFlow.App.exe", StringComparison.OrdinalIgnoreCase));
        bool hasIndex = entries.Any(e => e.Equals("wwwroot/index.html", StringComparison.OrdinalIgnoreCase));

        if (!hasExe || !hasIndex)
            throw new InvalidDataException("O arquivo .zip de actualização é inválido ou está incompleto (falta BladeFlow.App.exe ou wwwroot/index.html).");
    }

    public static async Task<string> DownloadAndVerifyAsync(
        string downloadUrl,
        string targetVersion,
        string? updatesRootDir = null,
        IProgress<UpdateDownloadProgress>? progress = null,
        HttpClient? httpClient = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(downloadUrl))
            throw new ArgumentException("URL de transferência vazio.", nameof(downloadUrl));

        string verNorm = NormalizeVersion(targetVersion);
        if (string.IsNullOrWhiteSpace(verNorm))
            verNorm = "latest";

        string root = string.IsNullOrWhiteSpace(updatesRootDir)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "BladeFlowCNC",
                "updates")
            : updatesRootDir;

        string targetDir = Path.Combine(root, $"v{verNorm}");
        Directory.CreateDirectory(targetDir);
        string zipPath = Path.Combine(targetDir, "BladeFlow_Update.zip");
        string tmpPath = zipPath + ".part";

        var client = httpClient ?? new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        bool disposeClient = httpClient == null;

        try
        {
            progress?.Report(new UpdateDownloadProgress
            {
                Stage = "downloading",
                Percent = 0,
                Message = "A transferir pacote de actualização..."
            });

            using var req = new HttpRequestMessage(HttpMethod.Get, downloadUrl);
            req.Headers.UserAgent.Clear();
            req.Headers.UserAgent.Add(new ProductInfoHeaderValue("BladeFlow-CNC", verNorm));

            using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();

            long totalBytes = resp.Content.Headers.ContentLength ?? -1L;
            await using (var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var dst = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true))
            {
                byte[] buffer = new byte[65536];
                long totalRead = 0;
                int lastReported = -1;
                int read;
                while ((read = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await dst.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    totalRead += read;

                    if (totalBytes > 0)
                    {
                        int pct = (int)Math.Min(90, Math.Round((double)totalRead * 90.0 / totalBytes));
                        if (pct != lastReported)
                        {
                            lastReported = pct;
                            double mbDone = totalRead / (1024.0 * 1024.0);
                            double mbTot = totalBytes / (1024.0 * 1024.0);
                            progress?.Report(new UpdateDownloadProgress
                            {
                                Stage = "downloading",
                                Percent = pct,
                                Message = $"A transferir actualização ({mbDone:0.1} / {mbTot:0.1} MB)..."
                            });
                        }
                    }
                }
            }

            if (File.Exists(zipPath))
                File.Delete(zipPath);
            File.Move(tmpPath, zipPath);

            progress?.Report(new UpdateDownloadProgress
            {
                Stage = "verifying",
                Percent = 95,
                Message = "A verificar integridade do pacote .zip..."
            });

            ValidateUpdateZip(zipPath);

            progress?.Report(new UpdateDownloadProgress
            {
                Stage = "ready",
                Percent = 100,
                Message = "Pacote verificado e pronto para instalar."
            });

            return zipPath;
        }
        finally
        {
            if (File.Exists(tmpPath))
            {
                try { File.Delete(tmpPath); } catch { }
            }
            if (disposeClient)
                client.Dispose();
        }
    }

    public static string GenerateApplyScript(
        string zipPath,
        string targetInstallDir,
        int currentProcessId,
        string exeName = "BladeFlow.App.exe",
        string? scriptDir = null)
    {
        string dir = string.IsNullOrWhiteSpace(scriptDir)
            ? (Path.GetDirectoryName(zipPath) ?? Path.GetTempPath())
            : scriptDir;
        Directory.CreateDirectory(dir);

        string scriptPath = Path.Combine(dir, "Apply-Update.ps1");
        string cleanTarget = targetInstallDir.TrimEnd('\\', '/');
        string cleanZip = zipPath;

        var sb = new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'Stop'");
        sb.AppendLine($"$targetPid = {currentProcessId}");
        sb.AppendLine($"$zipPath = '{EscapePsSingleQuote(cleanZip)}'");
        sb.AppendLine($"$installDir = '{EscapePsSingleQuote(cleanTarget)}'");
        sb.AppendLine($"$exeName = '{EscapePsSingleQuote(exeName)}'");
        sb.AppendLine();
        sb.AppendLine("$deadline = (Get-Date).AddSeconds(30)");
        sb.AppendLine("while ((Get-Date) -lt $deadline) {");
        sb.AppendLine("    $proc = Get-Process -Id $targetPid -ErrorAction SilentlyContinue");
        sb.AppendLine("    if (-not $proc) { break }");
        sb.AppendLine("    Start-Sleep -Milliseconds 300");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("$extractDir = Join-Path (Split-Path -Parent $zipPath) ('extract_' + [Guid]::NewGuid().ToString('N'))");
        sb.AppendLine("New-Item -ItemType Directory -Force -Path $extractDir | Out-Null");
        sb.AppendLine("Expand-Archive -LiteralPath $zipPath -DestinationPath $extractDir -Force");
        sb.AppendLine();
        sb.AppendLine("Get-ChildItem -Path $extractDir -Recurse -File | ForEach-Object {");
        sb.AppendLine("    $rel = $_.FullName.Substring($extractDir.Length).TrimStart('\\', '/')");
        sb.AppendLine("    $dest = Join-Path $installDir $rel");
        sb.AppendLine("    $destParent = Split-Path -Parent $dest");
        sb.AppendLine("    if (-not (Test-Path $destParent)) { New-Item -ItemType Directory -Force -Path $destParent | Out-Null }");
        sb.AppendLine("    $leaf = $_.Name.ToLowerInvariant()");
        sb.AppendLine("    if (($leaf -eq 'gts.dll' -or $leaf -eq 'mvcameracontrol.dll') -and (Test-Path $dest)) {");
        sb.AppendLine("        return");
        sb.AppendLine("    }");
        sb.AppendLine("    Copy-Item -LiteralPath $_.FullName -Destination $dest -Force");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("Remove-Item -LiteralPath $extractDir -Recurse -Force -ErrorAction SilentlyContinue");
        sb.AppendLine("$exePath = Join-Path $installDir $exeName");
        sb.AppendLine("if (Test-Path $exePath) {");
        sb.AppendLine("    Start-Process -FilePath $exePath -WorkingDirectory $installDir");
        sb.AppendLine("}");

        File.WriteAllText(scriptPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return scriptPath;
    }

    private static string EscapePsSingleQuote(string value) => value.Replace("'", "''");
}
