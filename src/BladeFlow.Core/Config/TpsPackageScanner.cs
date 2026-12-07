using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using BladeFlow.Core.Models;

namespace BladeFlow.Core.Config;

public sealed class TpsScanCandidate
{
    public string SourcePath { get; set; } = string.Empty;
    public string? ScanRootPath { get; set; }
    public bool IsFromZip { get; set; }
    public string? ZipFilePath { get; set; }
    public string? ZipInnerDir { get; set; }
    public string SuggestedName { get; set; } = string.Empty;
    public string ModelFamily { get; set; } = string.Empty;
    public MachineModelType ModelType { get; set; } = MachineModelType.X9_2516;
    public int TpsMachineTypeCode { get; set; }
    public double TableWidthMm { get; set; }
    public double TableHeightMm { get; set; }
    public string OriginPosition { get; set; } = "RightBottom";
    public string CutterMode { get; set; } = "TripleHead";
    public bool HasRouter { get; set; }
    public bool HasTape { get; set; }
    public bool HasHeightMapData { get; set; }
    public bool HasGtsConfig { get; set; }
    public bool HasExtMdlConfig { get; set; }
    public bool HasNestPar { get; set; }
    public string Fingerprint { get; set; } = string.Empty;
    public string BundleFingerprint { get; set; } = string.Empty;
    public List<string> FilesFound { get; set; } = new();
    public string MatchStatus { get; set; } = "New";
    public string? MatchedProfileId { get; set; }
    public string? MatchedProfileName { get; set; }
    public string? MatchedSourceLabel { get; set; }
    public List<string> Differences { get; set; } = new();
}

/// <summary>
/// Recursively discovers TPS Studio configuration bundles inside folders or ZIP archives,
/// classifies exact machine models from EightAxis.ini signatures, compares SHA-256 fingerprints
/// against existing profiles, and imports/exports clean essential parameter bundles.
/// </summary>
public static class TpsPackageScanner
{
    public static readonly HashSet<string> EssentialFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "EightAxis.ini",
        "TPSTechEightAxis.cfg",
        "tps_extmdl.cfg",
        "ExtModule.cfg",
        "MaterialInfo.lib",
        "ToolInfo.lib",
        "CameraPara.ini",
        "BigCameraPara.ini",
        "CaliPara.cal",
        "HeightMap.ini",
        "LocalHeightMap.ini",
        "TPS_NESTPAR.ini",
        "MillToolLib.ini",
        "MillToolInfo.lib"
    };

    private static readonly string[] CompanionFilesToCompare =
    {
        "TPSTechEightAxis.cfg",
        "tps_extmdl.cfg",
        "HeightMap.ini",
        "LocalHeightMap.ini",
        "MaterialInfo.lib",
        "ToolInfo.lib",
        "CameraPara.ini",
        "TPS_NESTPAR.ini"
    };

    private static readonly HashSet<string> SkippedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules",
        ".git",
        "bin",
        "obj",
        "release",
        "publish_stage",
        "Backup",
        "Backups",
        "Old",
        "Temp",
        "Tmp",
        "$RECYCLE.BIN",
        "System Volume Information"
    };

    private static readonly HashSet<string> GenericRootNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "TPS",
        "TPSStudio",
        "TPSCuttingStudio",
        "Parameter Library",
        "release"
    };

    public static List<TpsScanCandidate> ScanDirectory(
        string rootDir,
        IReadOnlyList<MachineProfile> existingProfiles,
        int maxDepth = 5)
    {
        if (string.IsNullOrWhiteSpace(rootDir) || !Directory.Exists(rootDir))
            return new List<TpsScanCandidate>();

        string fullRoot = Path.GetFullPath(rootDir);
        var discoveredDirs = new List<string>();
        CollectCandidateDirectories(fullRoot, 0, maxDepth, discoveredDirs);

        var results = new List<TpsScanCandidate>();
        foreach (string dir in discoveredDirs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var candidate = BuildCandidateFromDirectory(
                dir,
                sourcePathLabel: dir,
                isFromZip: false,
                zipFilePath: null,
                zipInnerDir: null,
                existingProfiles);
            if (candidate != null)
            {
                candidate.ScanRootPath = fullRoot;
                results.Add(candidate);
            }
        }

        return results;
    }

    public static List<TpsScanCandidate> ScanZipArchive(
        string zipPath,
        IReadOnlyList<MachineProfile> existingProfiles)
    {
        if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
            return new List<TpsScanCandidate>();

        var results = new List<TpsScanCandidate>();
        string tempRoot = Path.Combine(Path.GetTempPath(), $"bf_tps_scan_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            using var archive = ZipFile.OpenRead(zipPath);
            var groups = archive.Entries
                .Where(e => !string.IsNullOrEmpty(e.Name) && EssentialFileNames.Contains(e.Name))
                .GroupBy(e => NormalizeZipDir(e.FullName), StringComparer.OrdinalIgnoreCase)
                .Where(g => !HasSkippedPathSegment(g.Key) &&
                            g.Any(e => string.Equals(e.Name, "EightAxis.ini", StringComparison.OrdinalIgnoreCase)))
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .ToList();

            string zipFileName = Path.GetFileName(zipPath);
            int idx = 0;
            foreach (var group in groups)
            {
                string extractDir = Path.Combine(tempRoot, $"g{idx++}");
                Directory.CreateDirectory(extractDir);

                foreach (var entry in group)
                {
                    string safeName = Path.GetFileName(entry.Name);
                    if (string.IsNullOrWhiteSpace(safeName) || !EssentialFileNames.Contains(safeName))
                        continue;

                    string destPath = Path.Combine(extractDir, safeName);
                    using var src = entry.Open();
                    using var dst = File.Create(destPath);
                    src.CopyTo(dst);
                }

                string innerDir = group.Key;
                string label = string.IsNullOrEmpty(innerDir) ? zipFileName : $"{zipFileName}/{innerDir}";
                var candidate = BuildCandidateFromDirectory(
                    extractDir,
                    sourcePathLabel: label,
                    isFromZip: true,
                    zipFilePath: Path.GetFullPath(zipPath),
                    zipInnerDir: innerDir,
                    existingProfiles);
                if (candidate != null)
                    results.Add(candidate);
            }
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
            catch
            {
                // Ignore temp cleanup races.
            }
        }

        return results;
    }

    public static string ImportCandidateToManagedLibrary(
        TpsScanCandidate candidate,
        string managedLibraryRoot)
    {
        if (candidate == null) throw new ArgumentNullException(nameof(candidate));
        if (string.IsNullOrWhiteSpace(managedLibraryRoot))
            throw new ArgumentException("Managed library root path is required.", nameof(managedLibraryRoot));

        Directory.CreateDirectory(managedLibraryRoot);

        string family = string.IsNullOrWhiteSpace(candidate.ModelFamily)
            ? TpsMachineCatalog.InferFamily(candidate.ModelType)
            : candidate.ModelFamily;
        string fp = string.IsNullOrWhiteSpace(candidate.Fingerprint) ? "00000000" : candidate.Fingerprint;
        string folderName = SanitizeFileSegment($"{family}_{Math.Round(candidate.TableWidthMm):0}x{Math.Round(candidate.TableHeightMm):0}_{fp}");
        string targetDir = Path.Combine(managedLibraryRoot, folderName);
        Directory.CreateDirectory(targetDir);

        if (candidate.IsFromZip)
        {
            if (string.IsNullOrWhiteSpace(candidate.ZipFilePath) || !File.Exists(candidate.ZipFilePath))
                throw new FileNotFoundException($"Ficheiro ZIP não encontrado: {candidate.ZipFilePath}");

            string expectedDir = (candidate.ZipInnerDir ?? string.Empty).Replace('\\', '/').Trim('/');
            using var archive = ZipFile.OpenRead(candidate.ZipFilePath);
            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name) || !EssentialFileNames.Contains(entry.Name))
                    continue;
                string entryDir = NormalizeZipDir(entry.FullName);
                if (!string.Equals(entryDir, expectedDir, StringComparison.OrdinalIgnoreCase))
                    continue;

                string destFile = Path.Combine(targetDir, Path.GetFileName(entry.Name));
                using var src = entry.Open();
                using var dst = File.Create(destFile);
                src.CopyTo(dst);
            }

            ExtractNativeDllsFromZip(archive, expectedDir, targetDir);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(candidate.SourcePath) || !Directory.Exists(candidate.SourcePath))
                throw new DirectoryNotFoundException($"Pasta TPS não encontrada: {candidate.SourcePath}");

            foreach (string file in Directory.EnumerateFiles(candidate.SourcePath))
            {
                string fileName = Path.GetFileName(file);
                if (!EssentialFileNames.Contains(fileName))
                    continue;
                string destFile = Path.Combine(targetDir, fileName);
                File.Copy(file, destFile, overwrite: true);
            }
        }

        if (!File.Exists(Path.Combine(targetDir, "EightAxis.ini")))
            throw new FileNotFoundException($"EightAxis.ini em falta após importação para {targetDir}");

        return targetDir;
    }

    public static int ExportProfileBackupZip(
        MachineProfile profile,
        string destinationZipPath,
        string? appDataHeightMapPath = null,
        string? appDataLocalHeightMapPath = null)
    {
        if (profile == null) throw new ArgumentNullException(nameof(profile));
        if (string.IsNullOrWhiteSpace(destinationZipPath))
            throw new ArgumentException("Caminho de destino inválido.", nameof(destinationZipPath));

        var filesToPack = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(profile.SourceFolderPath) && Directory.Exists(profile.SourceFolderPath))
        {
            foreach (string file in Directory.EnumerateFiles(profile.SourceFolderPath))
            {
                string name = Path.GetFileName(file);
                if (EssentialFileNames.Contains(name))
                    filesToPack[name] = file;
            }
        }

        if (!string.IsNullOrWhiteSpace(appDataHeightMapPath) && File.Exists(appDataHeightMapPath))
            filesToPack["HeightMap.ini"] = appDataHeightMapPath;

        if (!string.IsNullOrWhiteSpace(appDataLocalHeightMapPath) && File.Exists(appDataLocalHeightMapPath))
            filesToPack["LocalHeightMap.ini"] = appDataLocalHeightMapPath;

        if (filesToPack.Count == 0)
            throw new InvalidOperationException("Este perfil não tem pasta de parâmetros TPS associada para exportar.");

        string? destDir = Path.GetDirectoryName(destinationZipPath);
        if (!string.IsNullOrEmpty(destDir))
            Directory.CreateDirectory(destDir);

        if (File.Exists(destinationZipPath))
            File.Delete(destinationZipPath);

        using var archive = ZipFile.Open(destinationZipPath, ZipArchiveMode.Create);
        foreach (var kv in filesToPack.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
        {
            archive.CreateEntryFromFile(kv.Value, kv.Key, CompressionLevel.Optimal);
        }

        return filesToPack.Count;
    }

    private static TpsScanCandidate? BuildCandidateFromDirectory(
        string physicalDir,
        string sourcePathLabel,
        bool isFromZip,
        string? zipFilePath,
        string? zipInnerDir,
        IReadOnlyList<MachineProfile> existingProfiles)
    {
        string eightAxisPath = Path.Combine(physicalDir, "EightAxis.ini");
        if (!File.Exists(eightAxisPath))
            return null;

        MachineProfile parsed;
        try
        {
            parsed = TpsParametersParser.LoadFromDirectory(physicalDir);
        }
        catch
        {
            return null;
        }

        var filesFound = Directory.EnumerateFiles(physicalDir)
            .Select(Path.GetFileName)
            .Where(name => !string.IsNullOrWhiteSpace(name) && EssentialFileNames.Contains(name!))
            .Select(name => name!)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        string bundleHash = ComputeBundleFingerprint(physicalDir, filesFound);
        string folderTag = ResolveFolderTag(physicalDir, isFromZip, zipInnerDir);

        string family = string.IsNullOrWhiteSpace(parsed.ModelFamily)
            ? TpsMachineCatalog.InferFamily(parsed.ModelType)
            : parsed.ModelFamily;

        string suggestedName = parsed.Name;
        if (!string.IsNullOrWhiteSpace(folderTag) &&
            !string.Equals(folderTag, "TPSParameters", StringComparison.OrdinalIgnoreCase) &&
            !folderTag.StartsWith($"TPSParameters_{family}", StringComparison.OrdinalIgnoreCase) &&
            !GenericRootNames.Contains(folderTag) &&
            !suggestedName.Contains(folderTag, StringComparison.OrdinalIgnoreCase))
        {
            suggestedName = $"TPS {family} ({parsed.TableWidthMm:0}×{parsed.TableHeightMm:0}) · {folderTag}";
        }

        var candidate = new TpsScanCandidate
        {
            SourcePath = sourcePathLabel,
            IsFromZip = isFromZip,
            ZipFilePath = zipFilePath,
            ZipInnerDir = zipInnerDir,
            SuggestedName = suggestedName,
            ModelFamily = family,
            ModelType = parsed.ModelType,
            TpsMachineTypeCode = parsed.TpsMachineTypeCode,
            TableWidthMm = parsed.TableWidthMm,
            TableHeightMm = parsed.TableHeightMm,
            OriginPosition = parsed.OriginPosition,
            CutterMode = parsed.CutterMode.ToString(),
            HasRouter = parsed.Features.Router,
            HasTape = parsed.Features.TapeFunction,
            HasHeightMapData = parsed.HasActiveHeightMapData(),
            HasGtsConfig = filesFound.Any(f => string.Equals(f, "TPSTechEightAxis.cfg", StringComparison.OrdinalIgnoreCase)),
            HasExtMdlConfig = filesFound.Any(f => string.Equals(f, "tps_extmdl.cfg", StringComparison.OrdinalIgnoreCase)),
            HasNestPar = parsed.NestingDefaults.LoadedFromFile,
            Fingerprint = parsed.ConfigFingerprint,
            BundleFingerprint = bundleHash,
            FilesFound = filesFound
        };

        CompareAgainstLibrary(parsed, physicalDir, candidate, existingProfiles);
        return candidate;
    }

    private static void CompareAgainstLibrary(
        MachineProfile parsed,
        string candidateDir,
        TpsScanCandidate candidate,
        IReadOnlyList<MachineProfile> existingProfiles)
    {
        // Pass 1: exact EightAxis.ini SHA-256 fingerprint match (prefer user/managed profiles, then closest dimensions)
        MachineProfile? exactMatch = null;
        double exactScore = double.MaxValue;
        foreach (var existing in existingProfiles)
        {
            string existingHash = ResolveProfileEightAxisHash(existing);
            if (string.IsNullOrEmpty(existingHash) ||
                !string.Equals(existingHash, candidate.Fingerprint, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            double minDelta = ComputeMinDimensionDelta(existing.TableWidthMm, existing.TableHeightMm, parsed.TableWidthMm, parsed.TableHeightMm);
            if (existing.IsCatalogPreset && minDelta > 100.0)
                continue;

            double score = minDelta + (existing.IsCatalogPreset ? 10.0 : 0.0);
            if (score < exactScore)
            {
                exactScore = score;
                exactMatch = existing;
            }
        }

        if (exactMatch != null)
        {
            var companionDiffs = CompareCompanionFiles(candidateDir, exactMatch.SourceFolderPath);
            candidate.MatchedProfileId = exactMatch.Id;
            candidate.MatchedProfileName = exactMatch.Name;
            candidate.MatchedSourceLabel = DescribeMatchedSource(exactMatch);

            if (companionDiffs.Count == 0)
            {
                candidate.MatchStatus = "Identical";
            }
            else
            {
                candidate.MatchStatus = "SameModelDifferentConfig";
                candidate.Differences.Add($"EightAxis.ini idêntico (#{candidate.Fingerprint}), mas há ficheiros companheiros diferentes:");
                candidate.Differences.AddRange(companionDiffs);
            }
            return;
        }

        // Pass 2: same family + comparable bed dimensions (normal or rotated)
        MachineProfile? closestSameModel = null;
        double closestScore = double.MaxValue;

        foreach (var existing in existingProfiles)
        {
            string existingFamily = string.IsNullOrWhiteSpace(existing.ModelFamily)
                ? TpsMachineCatalog.InferFamily(existing.ModelType)
                : existing.ModelFamily;
            if (!string.Equals(existingFamily, candidate.ModelFamily, StringComparison.OrdinalIgnoreCase))
                continue;

            double minDelta = ComputeMinDimensionDelta(existing.TableWidthMm, existing.TableHeightMm, parsed.TableWidthMm, parsed.TableHeightMm);
            if (minDelta > 100.0)
                continue;

            double score = minDelta + (existing.IsCatalogPreset ? 5.0 : 0.0);
            if (score < closestScore)
            {
                closestScore = score;
                closestSameModel = existing;
            }
        }

        if (closestSameModel != null)
        {
            candidate.MatchStatus = "SameModelDifferentConfig";
            candidate.MatchedProfileId = closestSameModel.Id;
            candidate.MatchedProfileName = closestSameModel.Name;
            candidate.MatchedSourceLabel = DescribeMatchedSource(closestSameModel);

            string existingHash = ResolveProfileEightAxisHash(closestSameModel);
            candidate.Differences.Add(
                $"EightAxis.ini diferente (#{candidate.Fingerprint} vs #{existingHash} — calibração, eixos ou offsets distintos)");

            if (Math.Abs(closestSameModel.TableWidthMm - parsed.TableWidthMm) > 1.0 ||
                Math.Abs(closestSameModel.TableHeightMm - parsed.TableHeightMm) > 1.0)
            {
                candidate.Differences.Add(
                    $"Dimensões da mesa: {parsed.TableWidthMm:0}×{parsed.TableHeightMm:0} mm vs {closestSameModel.TableWidthMm:0}×{closestSameModel.TableHeightMm:0} mm");
            }

            if (!string.Equals(closestSameModel.OriginPosition, parsed.OriginPosition, StringComparison.OrdinalIgnoreCase))
            {
                candidate.Differences.Add(
                    $"Origem da máquina: {parsed.OriginPosition} vs {closestSameModel.OriginPosition}");
            }

            if (Math.Abs(closestSameModel.AutoToolHeightX - parsed.AutoToolHeightX) > 0.5 ||
                Math.Abs(closestSameModel.AutoToolHeightY - parsed.AutoToolHeightY) > 0.5)
            {
                candidate.Differences.Add(
                    $"Posição AKI: ({parsed.AutoToolHeightX:0.##}, {parsed.AutoToolHeightY:0.##}) vs ({closestSameModel.AutoToolHeightX:0.##}, {closestSameModel.AutoToolHeightY:0.##}) mm");
            }

            candidate.Differences.AddRange(CompareCompanionFiles(candidateDir, closestSameModel.SourceFolderPath));
            return;
        }

        candidate.MatchStatus = "New";
    }

    private static double ComputeMinDimensionDelta(double w1, double h1, double w2, double h2)
    {
        double directDelta = Math.Abs(w1 - w2) + Math.Abs(h1 - h2);
        double swappedDelta = Math.Abs(w1 - h2) + Math.Abs(h1 - w2);
        return Math.Min(directDelta, swappedDelta);
    }

    private static List<string> CompareCompanionFiles(string dirA, string? dirB)
    {
        var diffs = new List<string>();
        if (string.IsNullOrWhiteSpace(dirB) || !Directory.Exists(dirB))
            return diffs;

        foreach (string fileName in CompanionFilesToCompare)
        {
            string pA = Path.Combine(dirA, fileName);
            string pB = Path.Combine(dirB, fileName);
            bool exA = File.Exists(pA);
            bool exB = File.Exists(pB);

            if (!exA && !exB) continue;
            if (exA && !exB)
            {
                diffs.Add($"{fileName} presente apenas neste ficheiro/pasta");
                continue;
            }
            if (!exA && exB)
            {
                diffs.Add($"{fileName} existe na biblioteca mas falta nesta pasta");
                continue;
            }

            string hA = TpsParametersParser.ComputeShortFileSha256(pA);
            string hB = TpsParametersParser.ComputeShortFileSha256(pB);
            if (!string.Equals(hA, hB, StringComparison.OrdinalIgnoreCase))
            {
                diffs.Add($"{fileName} diferente (#{hA} vs #{hB})");
            }
        }

        return diffs;
    }

    private static string ResolveProfileEightAxisHash(MachineProfile p)
    {
        if (!string.IsNullOrWhiteSpace(p.ConfigFingerprint))
            return p.ConfigFingerprint;
        if (string.IsNullOrWhiteSpace(p.SourceFolderPath))
            return string.Empty;
        return TpsParametersParser.ComputeShortFileSha256(Path.Combine(p.SourceFolderPath, "EightAxis.ini"));
    }

    private static string DescribeMatchedSource(MachineProfile p)
    {
        if (p.IsManagedLibraryProfile) return "Biblioteca Gerida BladeFlow";
        if (p.IsCatalogPreset) return "Predefinição de Fábrica (Parameter Library)";
        if (p.IsAutoDetected) return $"Auto-detectada ({p.SourceFolderPath})";
        return string.IsNullOrWhiteSpace(p.SourceFolderPath) ? "Perfil Guardado" : p.SourceFolderPath;
    }

    private static void CollectCandidateDirectories(string dir, int depth, int maxDepth, List<string> output)
    {
        try
        {
            if (File.Exists(Path.Combine(dir, "EightAxis.ini")))
                output.Add(dir);
        }
        catch
        {
            return;
        }

        if (depth >= maxDepth)
            return;

        IEnumerable<string> subdirs;
        try
        {
            subdirs = Directory.EnumerateDirectories(dir);
        }
        catch
        {
            return;
        }

        foreach (string sub in subdirs)
        {
            string name = Path.GetFileName(sub);
            if (string.IsNullOrWhiteSpace(name) || SkippedDirectories.Contains(name))
                continue;
            CollectCandidateDirectories(sub, depth + 1, maxDepth, output);
        }
    }

    private static string ResolveFolderTag(string physicalDir, bool isFromZip, string? zipInnerDir)
    {
        if (isFromZip && !string.IsNullOrEmpty(zipInnerDir))
        {
            var segs = zipInnerDir.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segs.Length >= 2 && string.Equals(segs[^1], "TPSParameters", StringComparison.OrdinalIgnoreCase))
                return segs[^2].Trim();
            return zipInnerDir.Replace('/', ' ').Trim();
        }

        var dirInfo = new DirectoryInfo(physicalDir);
        if (string.Equals(dirInfo.Name, "TPSParameters", StringComparison.OrdinalIgnoreCase))
        {
            string? parentName = dirInfo.Parent?.Name;
            if (!string.IsNullOrWhiteSpace(parentName) && !GenericRootNames.Contains(parentName))
                return parentName.Trim();
        }
        return dirInfo.Name;
    }

    private static readonly HashSet<string> SkippedNativeDllDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules",
        ".git",
        "obj",
        "publish_stage",
        "Backup",
        "Backups",
        "Old",
        "Temp",
        "Tmp",
        "$RECYCLE.BIN",
        "System Volume Information"
    };

    private static void ExtractNativeDllsFromZip(ZipArchive archive, string expectedDir, string targetDir)
    {
        string? parentDir = string.IsNullOrEmpty(expectedDir)
            ? null
            : (expectedDir.Contains('/') ? expectedDir[..expectedDir.LastIndexOf('/')] : string.Empty);

        var mvEntries = archive.Entries
            .Where(e => !string.IsNullOrEmpty(e.Name) &&
                        string.Equals(e.Name, "MvCameraControl.dll", StringComparison.OrdinalIgnoreCase) &&
                        !HasSkippedNativeDllSegment(e.FullName))
            .ToList();

        if (mvEntries.Count > 0)
        {
            var x64Candidates = new List<(ZipArchiveEntry Entry, string Dir, int Score)>();
            var x86Candidates = new List<(ZipArchiveEntry Entry, string Dir, int Score)>();

            foreach (var entry in mvEntries)
            {
                string entryDir = NormalizeZipDir(entry.FullName);
                int score = ScoreZipDllLocation(entryDir, expectedDir, parentDir);
                if (IsZipEntryExplicitly32BitPe(entry))
                {
                    x86Candidates.Add((entry, entryDir, score));
                }
                else
                {
                    if (entryDir.Contains("64", StringComparison.OrdinalIgnoreCase) ||
                        entryDir.Contains("x64", StringComparison.OrdinalIgnoreCase))
                    {
                        score += 100;
                    }
                    x64Candidates.Add((entry, entryDir, score));
                }
            }

            if (x64Candidates.Count > 0)
            {
                var chosen = x64Candidates.OrderByDescending(c => c.Score).First();
                string runtimeDir = Path.Combine(targetDir, "MvsRuntime");
                Directory.CreateDirectory(runtimeDir);
                foreach (var dllEntry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(dllEntry.Name) ||
                        !dllEntry.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string dllDir = NormalizeZipDir(dllEntry.FullName);
                    if (!string.Equals(dllDir, chosen.Dir, StringComparison.OrdinalIgnoreCase))
                        continue;

                    string destPath = Path.Combine(runtimeDir, Path.GetFileName(dllEntry.Name));
                    using var src = dllEntry.Open();
                    using var dst = File.Create(destPath);
                    src.CopyTo(dst);
                }
            }
            else if (x86Candidates.Count > 0)
            {
                var chosen = x86Candidates.OrderByDescending(c => c.Score).First();
                string x86Dir = Path.Combine(targetDir, "MvsRuntime_x86");
                Directory.CreateDirectory(x86Dir);
                string destPath = Path.Combine(x86Dir, Path.GetFileName(chosen.Entry.Name));
                using var src = chosen.Entry.Open();
                using var dst = File.Create(destPath);
                src.CopyTo(dst);
            }
        }

        string gtsDest = Path.Combine(targetDir, "gts.dll");
        if (!File.Exists(gtsDest))
        {
            var gtsCandidates = archive.Entries
                .Where(e => !string.IsNullOrEmpty(e.Name) &&
                            string.Equals(e.Name, "gts.dll", StringComparison.OrdinalIgnoreCase) &&
                            !HasSkippedNativeDllSegment(e.FullName) &&
                            !IsZipEntryExplicitly32BitPe(e))
                .Select(e => (Entry: e, Dir: NormalizeZipDir(e.FullName)))
                .Where(x => string.Equals(x.Dir, expectedDir, StringComparison.OrdinalIgnoreCase) ||
                            (parentDir != null && string.Equals(x.Dir, parentDir, StringComparison.OrdinalIgnoreCase)) ||
                            string.IsNullOrEmpty(x.Dir))
                .OrderByDescending(x => ScoreZipDllLocation(x.Dir, expectedDir, parentDir))
                .ToList();

            if (gtsCandidates.Count > 0)
            {
                using var src = gtsCandidates[0].Entry.Open();
                using var dst = File.Create(gtsDest);
                src.CopyTo(dst);
            }
        }
    }

    private static int ScoreZipDllLocation(string entryDir, string expectedDir, string? parentDir)
    {
        if (string.Equals(entryDir, expectedDir, StringComparison.OrdinalIgnoreCase))
            return 50;
        if (parentDir != null && string.Equals(entryDir, parentDir, StringComparison.OrdinalIgnoreCase))
            return 40;
        if (string.IsNullOrEmpty(entryDir))
            return 30;
        if (!string.IsNullOrEmpty(expectedDir) &&
            entryDir.StartsWith(expectedDir + "/", StringComparison.OrdinalIgnoreCase))
            return 25;
        if (!string.IsNullOrEmpty(parentDir) &&
            entryDir.StartsWith(parentDir + "/", StringComparison.OrdinalIgnoreCase))
            return 20;
        return 10;
    }

    private static bool HasSkippedNativeDllSegment(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return false;
        var segs = relativePath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
        return segs.Any(seg => SkippedNativeDllDirectories.Contains(seg));
    }

    private static bool IsZipEntryExplicitly32BitPe(ZipArchiveEntry entry)
    {
        try
        {
            if (entry.Length < 64)
                return false;

            using var stream = entry.Open();
            byte[] buf = new byte[Math.Min(4096, (int)entry.Length)];
            int readTotal = 0;
            while (readTotal < buf.Length)
            {
                int n = stream.Read(buf, readTotal, buf.Length - readTotal);
                if (n <= 0) break;
                readTotal += n;
            }

            if (readTotal < 64)
                return false;
            if (BitConverter.ToUInt16(buf, 0) != 0x5A4D) // "MZ"
                return false;

            int peOffset = BitConverter.ToInt32(buf, 0x3C);
            if (peOffset < 0 || peOffset + 6 > readTotal)
                return false;

            if (BitConverter.ToUInt32(buf, peOffset) != 0x00004550) // "PE\0\0"
                return false;

            ushort machine = BitConverter.ToUInt16(buf, peOffset + 4);
            return machine == 0x014C; // IMAGE_FILE_MACHINE_I386 (32-bit)
        }
        catch
        {
            return false;
        }
    }

    private static bool HasSkippedPathSegment(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return false;
        var segs = relativePath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
        return segs.Any(seg => SkippedDirectories.Contains(seg));
    }

    private static string NormalizeZipDir(string entryFullName)
    {
        string normalized = entryFullName.Replace('\\', '/');
        int lastSlash = normalized.LastIndexOf('/');
        return lastSlash <= 0 ? string.Empty : normalized[..lastSlash].Trim('/');
    }

    private static string ComputeBundleFingerprint(string dir, IReadOnlyList<string> sortedFileNames)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string name in sortedFileNames)
        {
            byte[] header = Encoding.UTF8.GetBytes(name.ToLowerInvariant() + "\n");
            sha.AppendData(header);
            string full = Path.Combine(dir, name);
            if (File.Exists(full))
                sha.AppendData(File.ReadAllBytes(full));
        }
        return Convert.ToHexString(sha.GetHashAndReset())[..8];
    }

    private static string SanitizeFileSegment(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (char ch in value)
        {
            sb.Append(char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' ? ch : '_');
        }
        return sb.ToString();
    }
}
