using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using BladeFlow.Core.Config;
using BladeFlow.Core.Models;
using Xunit;

namespace BladeFlow.Core.Tests;

public class TpsPackageScannerTests
{
    private static string LocateParameterLibraryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            string candidate = Path.Combine(dir.FullName, "Parameter Library");
            if (Directory.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Parameter Library folder not found from test directory.");
    }

    private static void CopyDirectory(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (string file in Directory.EnumerateFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), overwrite: true);
        }
    }

    [Fact]
    public void ScanDirectory_IdentifiesAllThreeModelsWithoutFolderNameHints()
    {
        string libRoot = LocateParameterLibraryRoot();
        string tempRoot = Path.Combine(Path.GetTempPath(), $"bf_scan_t1_{Guid.NewGuid():N}");

        try
        {
            CopyDirectory(Path.Combine(libRoot, "TPSParameters_X9"), Path.Combine(tempRoot, "MachineA"));
            CopyDirectory(Path.Combine(libRoot, "TPSParameters_S2"), Path.Combine(tempRoot, "MachineB"));
            CopyDirectory(Path.Combine(libRoot, "TPSParameters_CZ"), Path.Combine(tempRoot, "MachineC"));

            string dxfDir = Path.Combine(tempRoot, "Machined_Files");
            Directory.CreateDirectory(dxfDir);
            File.WriteAllText(Path.Combine(dxfDir, "sample.dxf"), "0\nSECTION\n2\nENTITIES\n0\nENDSEC\n0\nEOF\n");

            var results = TpsPackageScanner.ScanDirectory(tempRoot, Array.Empty<MachineProfile>());

            Assert.Equal(3, results.Count);
            Assert.Contains(results, r => r.SourcePath.EndsWith("MachineA") && r.ModelFamily == "X9" && r.ModelType == MachineModelType.X9_2516);
            Assert.Contains(results, r => r.SourcePath.EndsWith("MachineB") && r.ModelFamily == "S2" && r.ModelType == MachineModelType.S2);
            Assert.Contains(results, r => r.SourcePath.EndsWith("MachineC") && r.ModelFamily == "CZ" && r.ModelType == MachineModelType.CZ);
            Assert.All(results, r => Assert.Equal("New", r.MatchStatus));
            Assert.DoesNotContain(results, r => r.FilesFound.Any(f => f.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase)));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void ScanDirectory_DetectsIdenticalMatchByFingerprint()
    {
        string libRoot = LocateParameterLibraryRoot();
        var existing = TpsMachineCatalog.BuildBuiltInProfiles(samplesRoot: null, parameterLibraryRoot: libRoot);

        var results = TpsPackageScanner.ScanDirectory(libRoot, existing);

        Assert.Equal(3, results.Count);
        Assert.All(results, r =>
        {
            Assert.Equal("Identical", r.MatchStatus);
            Assert.False(string.IsNullOrWhiteSpace(r.Fingerprint));
            Assert.False(string.IsNullOrWhiteSpace(r.MatchedProfileId));
        });
    }

    [Fact]
    public void ScanDirectory_DetectsSameModelDifferentConfigWithDiffList()
    {
        string libRoot = LocateParameterLibraryRoot();
        var existing = TpsMachineCatalog.BuildBuiltInProfiles(samplesRoot: null, parameterLibraryRoot: libRoot);
        string tempRoot = Path.Combine(Path.GetTempPath(), $"bf_scan_t3_{Guid.NewGuid():N}");

        try
        {
            string czCopy = Path.Combine(tempRoot, "Backup_Desconhecido");
            CopyDirectory(Path.Combine(libRoot, "TPSParameters_CZ"), czCopy);

            string iniPath = Path.Combine(czCopy, "EightAxis.ini");
            string content = File.ReadAllText(iniPath).Replace("m_dAutoDuidaoPtX=-1.250000e+02", "m_dAutoDuidaoPtX=-9.900000e+01");
            File.WriteAllText(iniPath, content);

            string hmPath = Path.Combine(czCopy, "HeightMap.ini");
            File.AppendAllText(hmPath, "\n# modified heightmap comment\n");

            var results = TpsPackageScanner.ScanDirectory(tempRoot, existing);

            Assert.Single(results);
            var cand = results[0];
            Assert.Equal("CZ", cand.ModelFamily);
            Assert.Equal("SameModelDifferentConfig", cand.MatchStatus);
            Assert.NotEmpty(cand.Differences);
            Assert.Contains(cand.Differences, d => d.Contains("AKI", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(cand.Differences, d => d.Contains("HeightMap.ini", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void ScanZipArchive_AndImportToManagedLibrary_CopiesOnlyEssentialFiles()
    {
        string libRoot = LocateParameterLibraryRoot();
        string tempRoot = Path.Combine(Path.GetTempPath(), $"bf_scan_t4_{Guid.NewGuid():N}");

        try
        {
            Directory.CreateDirectory(tempRoot);
            string zipPath = Path.Combine(tempRoot, "backup_tps.zip");
            string czDir = Path.Combine(libRoot, "TPSParameters_CZ");

            using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                foreach (string file in Directory.EnumerateFiles(czDir))
                {
                    archive.CreateEntryFromFile(file, Path.GetFileName(file));
                }
                var dxfEntry = archive.CreateEntry("Batman.dxf");
                using var sw = new StreamWriter(dxfEntry.Open());
                sw.Write("0\nEOF\n");
            }

            var existing = TpsMachineCatalog.BuildBuiltInProfiles(samplesRoot: null, parameterLibraryRoot: libRoot);
            var scanned = TpsPackageScanner.ScanZipArchive(zipPath, existing);

            Assert.Single(scanned);
            var cand = scanned[0];
            Assert.True(cand.IsFromZip);
            Assert.Equal("CZ", cand.ModelFamily);
            Assert.Equal("Identical", cand.MatchStatus);
            Assert.True(cand.HasGtsConfig);
            Assert.True(cand.HasExtMdlConfig);
            Assert.True(cand.HasNestPar);

            string managedRoot = Path.Combine(tempRoot, "ManagedLibrary");
            string importedDir = TpsPackageScanner.ImportCandidateToManagedLibrary(cand, managedRoot);

            Assert.True(File.Exists(Path.Combine(importedDir, "EightAxis.ini")));
            Assert.True(File.Exists(Path.Combine(importedDir, "TPSTechEightAxis.cfg")));
            Assert.True(File.Exists(Path.Combine(importedDir, "tps_extmdl.cfg")));
            Assert.True(File.Exists(Path.Combine(importedDir, "TPS_NESTPAR.ini")));
            Assert.False(File.Exists(Path.Combine(importedDir, "Batman.dxf")));
            Assert.False(File.Exists(Path.Combine(importedDir, "ProjectorPara.ini")));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void ExportProfileBackupZip_IncludesEssentialFiles()
    {
        string libRoot = LocateParameterLibraryRoot();
        string czDir = Path.Combine(libRoot, "TPSParameters_CZ");
        var profile = TpsParametersParser.LoadFromDirectory(czDir);
        string tempZip = Path.Combine(Path.GetTempPath(), $"bf_export_t5_{Guid.NewGuid():N}.zip");

        try
        {
            int count = TpsPackageScanner.ExportProfileBackupZip(profile, tempZip);
            Assert.True(count >= 8);
            Assert.True(File.Exists(tempZip));

            using var archive = ZipFile.OpenRead(tempZip);
            var names = archive.Entries.Select(e => e.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Assert.Contains("EightAxis.ini", names);
            Assert.Contains("TPSTechEightAxis.cfg", names);
            Assert.Contains("tps_extmdl.cfg", names);
            Assert.Contains("TPS_NESTPAR.ini", names);
            Assert.DoesNotContain("ProjectorPara.ini", names);
        }
        finally
        {
            if (File.Exists(tempZip)) File.Delete(tempZip);
        }
    }

    [Fact]
    public void TpsParametersParser_LoadsNestParDefaults()
    {
        string libRoot = LocateParameterLibraryRoot();
        string czDir = Path.Combine(libRoot, "TPSParameters_CZ");

        var profile = TpsParametersParser.LoadFromDirectory(czDir);

        Assert.True(profile.NestingDefaults.LoadedFromFile);
        Assert.Equal(10.0, profile.NestingDefaults.SheetMarginMm, 2);
        Assert.Equal(2.0, profile.NestingDefaults.PartSpacingMm, 2);
        Assert.True(profile.NestingDefaults.PartInPart);
        Assert.Equal(1, profile.TpsMachineTypeCode);
        Assert.False(string.IsNullOrWhiteSpace(profile.ConfigFingerprint));
    }

    [Fact]
    public void ScanDirectory_SkipsBackupSubfoldersAndSuggestsParentName()
    {
        string libRoot = LocateParameterLibraryRoot();
        string tempRoot = Path.Combine(Path.GetTempPath(), $"bf_scan_t7_{Guid.NewGuid():N}");

        try
        {
            string machineRoot = Path.Combine(tempRoot, "S2-6090-3A-2025062601");
            CopyDirectory(Path.Combine(libRoot, "TPSParameters_S2"), Path.Combine(machineRoot, "TPSParameters"));
            CopyDirectory(Path.Combine(libRoot, "TPSParameters_S2"), Path.Combine(machineRoot, "Backup"));
            CopyDirectory(Path.Combine(libRoot, "TPSParameters_S2"), Path.Combine(machineRoot, "Old"));

            var results = TpsPackageScanner.ScanDirectory(tempRoot, Array.Empty<MachineProfile>());

            Assert.Single(results);
            Assert.Contains("TPSParameters", results[0].SourcePath);
            Assert.DoesNotContain("Backup", results[0].SourcePath);
            Assert.Contains("S2-6090-3A-2025062601", results[0].SuggestedName);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void ScanZipArchive_SkipsBackupSubfolders()
    {
        string libRoot = LocateParameterLibraryRoot();
        string tempRoot = Path.Combine(Path.GetTempPath(), $"bf_scan_t8_{Guid.NewGuid():N}");

        try
        {
            Directory.CreateDirectory(tempRoot);
            string zipPath = Path.Combine(tempRoot, "s2_client.zip");
            string s2Dir = Path.Combine(libRoot, "TPSParameters_S2");

            using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                foreach (string file in Directory.EnumerateFiles(s2Dir))
                {
                    string name = Path.GetFileName(file);
                    archive.CreateEntryFromFile(file, $"S2-6090/TPSParameters/{name}");
                    archive.CreateEntryFromFile(file, $"S2-6090/Backup/{name}");
                }
            }

            var results = TpsPackageScanner.ScanZipArchive(zipPath, Array.Empty<MachineProfile>());

            Assert.Single(results);
            Assert.Equal("S2-6090/TPSParameters", results[0].ZipInnerDir);
            Assert.Contains("S2-6090", results[0].SuggestedName);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void ScanDirectory_SetsScanRootPathOnCandidates()
    {
        string libRoot = LocateParameterLibraryRoot();
        string tempRoot = Path.Combine(Path.GetTempPath(), $"bf_scan_root_{Guid.NewGuid():N}");

        try
        {
            string tpsDir = Path.Combine(tempRoot, "MinhaMaquina", "TPSParameters");
            CopyDirectory(Path.Combine(libRoot, "TPSParameters_X9"), tpsDir);

            var results = TpsPackageScanner.ScanDirectory(tempRoot, Array.Empty<MachineProfile>());

            Assert.Single(results);
            Assert.Equal(Path.GetFullPath(tempRoot), results[0].ScanRootPath);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void ImportCandidateToManagedLibrary_FromZipExtracts64BitMvsRuntimeOr32BitFallback()
    {
        string libRoot = LocateParameterLibraryRoot();
        string tempRoot = Path.Combine(Path.GetTempPath(), $"bf_zip_mv_{Guid.NewGuid():N}");

        try
        {
            Directory.CreateDirectory(tempRoot);
            string x9Dir = Path.Combine(libRoot, "TPSParameters_X9");

            // 1. ZIP containing 64-bit MvCameraControl.dll + sibling runtime DLL
            string zip64 = Path.Combine(tempRoot, "equip_x64.zip");
            using (var archive = ZipFile.Open(zip64, ZipArchiveMode.Create))
            {
                foreach (string file in Directory.EnumerateFiles(x9Dir))
                    archive.CreateEntryFromFile(file, $"X9-1612/TPSParameters/{Path.GetFileName(file)}");

                WriteZipEntryBytes(archive, "X9-1612/Camera/x64/MvCameraControl.dll", BuildMinimalPeBytes(0x8664));
                WriteZipEntryBytes(archive, "X9-1612/Camera/x64/MVGigEVisionSDK.dll", BuildMinimalPeBytes(0x8664));
            }

            var scanned64 = TpsPackageScanner.ScanZipArchive(zip64, Array.Empty<MachineProfile>());
            Assert.Single(scanned64);
            string managed64 = Path.Combine(tempRoot, "Managed64");
            string imported64 = TpsPackageScanner.ImportCandidateToManagedLibrary(scanned64[0], managed64);
            Assert.True(File.Exists(Path.Combine(imported64, "MvsRuntime", "MvCameraControl.dll")));
            Assert.True(File.Exists(Path.Combine(imported64, "MvsRuntime", "MVGigEVisionSDK.dll")));

            // 2. ZIP containing only 32-bit MvCameraControl.dll
            string zip32 = Path.Combine(tempRoot, "equip_x86.zip");
            using (var archive = ZipFile.Open(zip32, ZipArchiveMode.Create))
            {
                foreach (string file in Directory.EnumerateFiles(x9Dir))
                    archive.CreateEntryFromFile(file, $"X9-1612/TPSParameters/{Path.GetFileName(file)}");

                WriteZipEntryBytes(archive, "X9-1612/Camera/x86/MvCameraControl.dll", BuildMinimalPeBytes(0x014C));
            }

            var scanned32 = TpsPackageScanner.ScanZipArchive(zip32, Array.Empty<MachineProfile>());
            Assert.Single(scanned32);
            string managed32 = Path.Combine(tempRoot, "Managed32");
            string imported32 = TpsPackageScanner.ImportCandidateToManagedLibrary(scanned32[0], managed32);
            Assert.True(File.Exists(Path.Combine(imported32, "MvsRuntime_x86", "MvCameraControl.dll")));
            Assert.False(Directory.Exists(Path.Combine(imported32, "MvsRuntime")));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    private static void WriteZipEntryBytes(ZipArchive archive, string entryPath, byte[] data)
    {
        var entry = archive.CreateEntry(entryPath);
        using var s = entry.Open();
        s.Write(data, 0, data.Length);
    }

    private static byte[] BuildMinimalPeBytes(ushort machine)
    {
        byte[] buf = new byte[128];
        buf[0] = (byte)'M';
        buf[1] = (byte)'Z';
        buf[0x3C] = 0x40;
        buf[0x40] = (byte)'P';
        buf[0x41] = (byte)'E';
        buf[0x42] = 0x00;
        buf[0x43] = 0x00;
        buf[0x44] = (byte)(machine & 0xFF);
        buf[0x45] = (byte)((machine >> 8) & 0xFF);
        return buf;
    }
}
