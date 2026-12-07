using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace BladeFlow.Core.Vision;

/// <summary>
/// 64-bit Hikvision MVS SDK (MvCameraControl.dll) P/Invoke declarations matching TPSCuttingStudio.exe.
/// </summary>
public static class HikvisionNativeBridge
{
    public const string DllName = "MvCameraControl.dll";

    public const int MV_OK = 0;
    public const uint MV_GIGE_DEVICE = 0x00000001;
    public const uint MV_USB_DEVICE = 0x00000004;
    public const uint MV_ACCESS_Exclusive = 1;
    public const uint PixelType_Gvsp_Mono8 = 0x01080001;

    [StructLayout(LayoutKind.Sequential)]
    public struct MV_CC_DEVICE_INFO_LIST
    {
        public uint nDeviceNum;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
        public IntPtr[] pDeviceInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MV_CC_DEVICE_INFO
    {
        public ushort nMajorVer;
        public ushort nMinorVer;
        public uint nMacAddrHigh;
        public uint nMacAddrLow;
        public uint nTLayerType;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public uint[] nReserved;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 540)]
        public byte[] SpecialInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MVCC_INTVALUE
    {
        public uint nCurValue;
        public uint nMax;
        public uint nMin;
        public uint nInc;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public uint[] nReserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MV_FRAME_OUT_INFO_EX
    {
        public ushort nWidth;
        public ushort nHeight;
        public uint enPixelType;
        public uint nFrameNum;
        public uint nDevTimeStampHigh;
        public uint nDevTimeStampLow;
        public uint nReserved0;
        public long nHostTimeStamp;
        public uint nFrameLen;
        public uint nSecondCount;
        public uint nCycleCount;
        public uint nCycleOffset;
        public float fGain;
        public float fExposureTime;
        public uint nAverageBrightness;
        public uint nRed;
        public uint nGreen;
        public uint nBlue;
        public uint nFrameCounter;
        public uint nTriggerIndex;
        public uint nInput;
        public uint nOutput;
        public ushort nOffsetX;
        public ushort nOffsetY;
        public ushort nChunkWidth;
        public ushort nChunkHeight;
        public uint nLostPacket;
        public uint nUnparsedChunkNum;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 36)]
        public uint[] nReserved;
    }

    private const uint LOAD_WITH_ALTERED_SEARCH_PATH = 0x00000008;
    private const uint LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR = 0x00000100;
    private const uint LOAD_LIBRARY_SEARCH_DEFAULT_DIRS = 0x00001000;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryExW(string lpLibFileName, IntPtr hFile, uint dwFlags);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int MvInitializeDelegate();

    private static readonly object _loadLock = new();
    private static IntPtr _loadedMvHandle = IntPtr.Zero;
    private static bool _resolverRegistered = false;
    private static bool _sdkInitialized = false;

    private static void EnsureDllImportResolverRegistered()
    {
        if (_resolverRegistered)
            return;

        _resolverRegistered = true;
        try
        {
            NativeLibrary.SetDllImportResolver(typeof(HikvisionNativeBridge).Assembly, (libraryName, assembly, searchPath) =>
            {
                if (string.Equals(libraryName, DllName, StringComparison.OrdinalIgnoreCase) &&
                    _loadedMvHandle != IntPtr.Zero)
                {
                    return _loadedMvHandle;
                }
                return IntPtr.Zero;
            });
        }
        catch
        {
            // Ignore if resolver is already set on this assembly
        }
    }

    /// <summary>
    /// Returns true only if the file is a valid PE executable explicitly compiled for 32-bit x86 (0x014C).
    /// Non-PE or tiny test sentinel files return false so unit tests using placeholder files still work.
    /// </summary>
    public static bool IsExplicitly32BitPe(string filePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return false;

            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs.Length < 64)
                return false;

            using var br = new BinaryReader(fs);
            if (br.ReadUInt16() != 0x5A4D) // "MZ"
                return false;

            fs.Seek(0x3C, SeekOrigin.Begin);
            int peOffset = br.ReadInt32();
            if (peOffset < 0 || peOffset + 6 > fs.Length)
                return false;

            fs.Seek(peOffset, SeekOrigin.Begin);
            if (br.ReadUInt32() != 0x00004550) // "PE\0\0"
                return false;

            ushort machine = br.ReadUInt16();
            return machine == 0x014C; // IMAGE_FILE_MACHINE_I386 (32-bit)
        }
        catch
        {
            return false;
        }
    }

    public static bool TryLoadMvCameraLibrary(string dllPath)
    {
        if (string.IsNullOrWhiteSpace(dllPath))
            return false;

        string clean = dllPath.Trim().Trim('"');
        if (OperatingSystem.IsWindows() && IsExplicitly32BitPe(clean))
            return false;

        lock (_loadLock)
        {
            EnsureDllImportResolverRegistered();

            if (_loadedMvHandle != IntPtr.Zero)
                return true;

            IntPtr h = IntPtr.Zero;
            if (OperatingSystem.IsWindows() && Path.IsPathRooted(clean) && File.Exists(clean))
            {
                h = LoadLibraryExW(
                    clean,
                    IntPtr.Zero,
                    LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_DEFAULT_DIRS);
                if (h == IntPtr.Zero)
                {
                    h = LoadLibraryExW(clean, IntPtr.Zero, LOAD_WITH_ALTERED_SEARCH_PATH);
                }
            }

            if (h == IntPtr.Zero)
            {
                NativeLibrary.TryLoad(clean, out h);
            }

            if (h == IntPtr.Zero)
                return false;

            if (!NativeLibrary.TryGetExport(h, "MV_CC_EnumDevices", out _))
                return false;

            _loadedMvHandle = h;
            if (!_sdkInitialized && NativeLibrary.TryGetExport(h, "MV_CC_Initialize", out IntPtr initFn))
            {
                try
                {
                    var initCall = Marshal.GetDelegateForFunctionPointer<MvInitializeDelegate>(initFn);
                    initCall();
                }
                catch
                {
                    // Ignore optional MV_CC_Initialize error on older SDK builds
                }
                _sdkInitialized = true;
            }

            return true;
        }
    }

    public static string? FindMvCameraDllPath(
        string? profileSourceFolder = null,
        IEnumerable<string>? additionalSearchFolders = null,
        string? customDllPath = null)
    {
        if (!OperatingSystem.IsWindows()) return null;

        // 1. Explicit user-configured path (file or folder)
        string? hit = ProbeFileOrDirectory(customDllPath);
        if (hit != null) return hit;

        // 2. Beside BladeFlow.App.exe and bundled Parameter Library
        hit = ProbeCandidateFile(Path.Combine(AppContext.BaseDirectory, DllName));
        if (hit != null) return hit;

        hit = ProbeCandidateFile(Path.Combine(AppContext.BaseDirectory, "Parameter Library", DllName));
        if (hit != null) return hit;

        // 3. Active machine profile folder & parent/grandparent TPS installation folder
        hit = ProbeFolderAndAncestors(profileSourceFolder);
        if (hit != null) return hit;

        // 4. Additional imported/remembered TPS search folders
        if (additionalSearchFolders != null)
        {
            foreach (string folder in additionalSearchFolders)
            {
                hit = ProbeFolderAndAncestors(folder);
                if (hit != null) return hit;
            }
        }

        // 5. Hikvision MVS official environment variables (MVCAM_COMMON_RUNENV, MVS_HOME, etc.)
        foreach (string envName in new[] { "MVCAM_COMMON_RUNENV", "MVCAM_MVS_PATH", "MVS_HOME" })
        {
            string? envVal = Environment.GetEnvironmentVariable(envName);
            if (string.IsNullOrWhiteSpace(envVal)) continue;

            string cleanEnv = envVal.Trim().Trim('"').TrimEnd('\\', '/');
            foreach (string rel in new[] { "Win64_x64", "win64", @"Runtime\Win64_x64", @"Development\Bin\win64", "" })
            {
                string candidate = string.IsNullOrEmpty(rel)
                    ? Path.Combine(cleanEnv, DllName)
                    : Path.Combine(cleanEnv, rel, DllName);
                hit = ProbeCandidateFile(candidate);
                if (hit != null) return hit;
            }
        }

        // 6. Standard Hikvision MVS 64-bit Runtime & SDK paths (x86 Common Files, x64 Common Files, Program Files, D:\)
        var mvsDirs = new List<string>
        {
            @"C:\Program Files (x86)\Common Files\MVS\Runtime\Win64_x64",
            @"C:\Program Files\Common Files\MVS\Runtime\Win64_x64",
            @"C:\Program Files\MVS\Runtime\Win64_x64",
            @"C:\Program Files (x86)\MVS\Runtime\Win64_x64",
            @"C:\MVS\Runtime\Win64_x64",
            @"C:\MVS\Development\Bin\win64",
            @"C:\Program Files\MVS\Development\Bin\win64",
            @"C:\Program Files (x86)\MVS\Development\Bin\win64",
            @"D:\Program Files (x86)\Common Files\MVS\Runtime\Win64_x64",
            @"D:\Program Files\Common Files\MVS\Runtime\Win64_x64",
            @"D:\MVS\Runtime\Win64_x64",
            @"D:\MVS\Development\Bin\win64"
        };

        string commonPf = Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles);
        string commonPfX86 = Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFilesX86);
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string pfX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        foreach (string root in new[] { commonPfX86, commonPf, pf, pfX86 })
        {
            if (string.IsNullOrWhiteSpace(root)) continue;
            mvsDirs.Add(Path.Combine(root, "MVS", "Runtime", "Win64_x64"));
            mvsDirs.Add(Path.Combine(root, "MVS", "Development", "Bin", "win64"));
            mvsDirs.Add(Path.Combine(root, "MVS", "Applications", "Win64"));
        }

        foreach (string regDir in QueryMvsInstallDirectoriesFromRegistry())
        {
            mvsDirs.Add(regDir);
            mvsDirs.Add(Path.Combine(regDir, "Runtime", "Win64_x64"));
            mvsDirs.Add(Path.Combine(regDir, "Development", "Bin", "win64"));
            mvsDirs.Add(Path.Combine(regDir, "Applications", "Win64"));
            mvsDirs.Add(Path.Combine(regDir, "Win64_x64"));
        }

        foreach (string dir in mvsDirs)
        {
            hit = ProbeCandidateFile(Path.Combine(dir, DllName));
            if (hit != null) return hit;
        }

        // Dynamic scan for MVS / Hikvision directories under Program Files / Common Files
        foreach (string root in new[] { commonPfX86, commonPf, pf, pfX86 })
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
            try
            {
                foreach (string dir in Directory.EnumerateDirectories(root, "*MVS*"))
                {
                    hit = ProbeFolderDirectAndSubdirs(dir);
                    if (hit != null) return hit;
                    hit = ProbeCandidateFile(Path.Combine(dir, "Development", "Bin", "win64", DllName));
                    if (hit != null) return hit;
                }
            }
            catch
            {
                // Ignore restricted directories
            }
        }

        // 7. Standard TPS Studio installation folders across common drives
        foreach (string drive in new[] { @"C:\", @"D:\", @"E:\" })
        {
            foreach (string name in new[] { "TPS", "TPSStudio", "TPSCuttingStudio", "TPS_Studio", "TPSTech" })
            {
                string tpsDir = Path.Combine(drive, name);
                hit = ProbeFolderDirectAndSubdirs(tpsDir);
                if (hit != null) return hit;
            }
        }

        foreach (string pfRoot in new[] { pf, pfX86 })
        {
            if (string.IsNullOrWhiteSpace(pfRoot) || !Directory.Exists(pfRoot)) continue;
            try
            {
                foreach (string dir in Directory.EnumerateDirectories(pfRoot, "*TPS*"))
                {
                    hit = ProbeFolderDirectAndSubdirs(dir);
                    if (hit != null) return hit;
                }
            }
            catch
            {
                // Ignore restricted directories
            }
        }

        // 8. System32 & PATH entries
        string sysDir = Environment.GetFolderPath(Environment.SpecialFolder.System);
        if (!string.IsNullOrWhiteSpace(sysDir))
        {
            hit = ProbeCandidateFile(Path.Combine(sysDir, DllName));
            if (hit != null) return hit;
        }

        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            foreach (string rawDir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                string cleanDir = rawDir.Trim().Trim('"');
                if (string.IsNullOrEmpty(cleanDir)) continue;
                hit = ProbeCandidateFile(Path.Combine(cleanDir, DllName));
                if (hit != null) return hit;
            }
        }

        if (NativeLibrary.TryLoad(DllName, out nint handle))
        {
            NativeLibrary.Free(handle);
            return DllName;
        }

        return null;
    }

    private static readonly HashSet<string> SkippedProbeDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules",
        ".git",
        "obj",
        "Backup",
        "Backups",
        "$RECYCLE.BIN",
        "System Volume Information",
        "Temp",
        "Tmp",
        "publish_stage"
    };

    private static bool IsDriveRoot(string dir)
    {
        try
        {
            string full = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string? root = Path.GetPathRoot(full)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(full, root, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return true;
        }
    }

    public static string? FindMvCameraDllInFolders(
        IEnumerable<string>? folders,
        bool want32Bit = false,
        int maxDepth = 3)
    {
        if (!OperatingSystem.IsWindows() || folders == null)
            return null;

        foreach (string rawFolder in folders)
        {
            if (string.IsNullOrWhiteSpace(rawFolder)) continue;
            string clean = rawFolder.Trim().Trim('"').TrimEnd('\\', '/');
            if (string.IsNullOrEmpty(clean) || !Directory.Exists(clean)) continue;

            string? hit = ProbeFolderTree(clean, maxDepth, want32Bit);
            if (hit != null) return hit;

            try
            {
                var parent = Directory.GetParent(clean);
                if (parent != null && !IsDriveRoot(parent.FullName))
                {
                    hit = ProbeFolderTree(parent.FullName, Math.Min(maxDepth, 2), want32Bit);
                    if (hit != null) return hit;
                }
            }
            catch
            {
                // Ignore malformed paths
            }
        }

        return null;
    }

    private static string? ProbeCandidateFile(string? candidatePath, bool want32Bit = false)
    {
        if (string.IsNullOrWhiteSpace(candidatePath))
            return null;

        try
        {
            if (!File.Exists(candidatePath))
                return null;

            bool is32 = IsExplicitly32BitPe(candidatePath);
            if (want32Bit ? is32 : !is32)
                return Path.GetFullPath(candidatePath);
        }
        catch
        {
            // Ignore invalid paths
        }

        return null;
    }

    private static string? ProbeFileOrDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        string clean = path.Trim().Trim('"').TrimEnd('\\', '/');
        if (string.IsNullOrEmpty(clean))
            return null;

        try
        {
            if (File.Exists(clean))
                return IsExplicitly32BitPe(clean) ? null : Path.GetFullPath(clean);

            if (Directory.Exists(clean))
                return ProbeFolderTree(clean, maxDepth: 3, want32Bit: false);
        }
        catch
        {
            // Ignore invalid paths
        }

        return null;
    }

    private static string? ProbeFolderDirectAndSubdirs(string dir, bool want32Bit = false)
    {
        if (string.IsNullOrWhiteSpace(dir))
            return null;

        try
        {
            if (!Directory.Exists(dir))
                return null;

            string[] rels = want32Bit
                ? new[] { "", "Win32_i86", "win32", "x86" }
                : new[] { "", "x64", "bin", "Win64_x64", @"Runtime\Win64_x64" };

            foreach (string rel in rels)
            {
                string candidate = string.IsNullOrEmpty(rel)
                    ? Path.Combine(dir, DllName)
                    : Path.Combine(dir, rel, DllName);
                string? hit = ProbeCandidateFile(candidate, want32Bit);
                if (hit != null) return hit;
            }
        }
        catch
        {
            // Ignore malformed or inaccessible directories
        }

        return null;
    }

    private static string? ProbeFolderTree(string? rootDir, int maxDepth, bool want32Bit)
    {
        if (string.IsNullOrWhiteSpace(rootDir))
            return null;

        string clean = rootDir.Trim().Trim('"').TrimEnd('\\', '/');
        if (string.IsNullOrEmpty(clean) || !Directory.Exists(clean))
            return null;

        string? fastHit = ProbeFolderDirectAndSubdirs(clean, want32Bit);
        if (fastHit != null)
            return fastHit;

        if (IsDriveRoot(clean) || maxDepth <= 0)
            return null;

        const int maxVisitedDirs = 200;
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((clean, 0));

        while (queue.Count > 0 && visited.Count < maxVisitedDirs)
        {
            var (dir, depth) = queue.Dequeue();
            if (!visited.Add(dir))
                continue;

            string? hit = ProbeCandidateFile(Path.Combine(dir, DllName), want32Bit);
            if (hit != null)
                return hit;

            if (depth >= maxDepth)
                continue;

            IEnumerable<string> subdirs;
            try
            {
                subdirs = Directory.EnumerateDirectories(dir);
            }
            catch
            {
                continue;
            }

            foreach (string sub in subdirs)
            {
                string name = Path.GetFileName(sub);
                if (string.IsNullOrWhiteSpace(name) || SkippedProbeDirs.Contains(name))
                    continue;
                queue.Enqueue((sub, depth + 1));
            }
        }

        return null;
    }

    private static string? ProbeFolderAndAncestors(string? folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
            return null;

        string clean = folderPath.Trim().Trim('"').TrimEnd('\\', '/');
        if (string.IsNullOrEmpty(clean))
            return null;

        try
        {
            string? hit = ProbeFolderTree(clean, maxDepth: 3, want32Bit: false);
            if (hit != null) return hit;

            var parent = Directory.GetParent(clean);
            if (parent != null)
            {
                hit = ProbeFolderTree(parent.FullName, maxDepth: 2, want32Bit: false);
                if (hit != null) return hit;

                var grandParent = parent.Parent;
                if (grandParent != null)
                {
                    hit = ProbeCandidateFile(Path.Combine(grandParent.FullName, DllName));
                    if (hit != null) return hit;

                    if (!IsDriveRoot(grandParent.FullName))
                    {
                        hit = ProbeFolderDirectAndSubdirs(grandParent.FullName);
                        if (hit != null) return hit;
                    }
                }
            }
        }
        catch
        {
            // Ignore malformed path strings
        }

        return null;
    }

    public static string? Find32BitMvCameraDllPath(
        string? profileSourceFolder = null,
        IEnumerable<string>? additionalSearchFolders = null)
    {
        if (!OperatingSystem.IsWindows()) return null;

        var equipmentFolders = new List<string>();
        if (!string.IsNullOrWhiteSpace(profileSourceFolder))
            equipmentFolders.Add(profileSourceFolder);
        if (additionalSearchFolders != null)
            equipmentFolders.AddRange(additionalSearchFolders);

        string? equipmentHit = FindMvCameraDllInFolders(equipmentFolders, want32Bit: true, maxDepth: 3);
        if (equipmentHit != null)
            return equipmentHit;

        var dirs = new List<string>
        {
            AppContext.BaseDirectory,
            @"C:\Program Files (x86)\Common Files\MVS\Runtime\Win32_i86",
            @"C:\Program Files\Common Files\MVS\Runtime\Win32_i86",
            @"C:\Program Files (x86)\MVS\Runtime\Win32_i86",
            @"C:\Program Files (x86)\MVS\Development\Bin\win32",
            @"C:\MVS\Runtime\Win32_i86",
            @"C:\TPS",
            @"C:\TPSStudio",
            @"C:\TPSCuttingStudio"
        };

        if (!string.IsNullOrWhiteSpace(profileSourceFolder))
        {
            string clean = profileSourceFolder.Trim().Trim('"').TrimEnd('\\', '/');
            if (!string.IsNullOrEmpty(clean))
            {
                dirs.Add(clean);
                var p = Directory.GetParent(clean);
                if (p != null) dirs.Add(p.FullName);
            }
        }

        if (additionalSearchFolders != null)
        {
            foreach (string folder in additionalSearchFolders)
            {
                if (string.IsNullOrWhiteSpace(folder)) continue;
                string clean = folder.Trim().Trim('"').TrimEnd('\\', '/');
                if (string.IsNullOrEmpty(clean)) continue;
                dirs.Add(clean);
                var p = Directory.GetParent(clean);
                if (p != null) dirs.Add(p.FullName);
            }
        }

        foreach (string regDir in QueryMvsInstallDirectoriesFromRegistry())
        {
            dirs.Add(regDir);
            dirs.Add(Path.Combine(regDir, "Runtime", "Win32_i86"));
            dirs.Add(Path.Combine(regDir, "Development", "Bin", "win32"));
        }

        foreach (string dir in dirs)
        {
            foreach (string rel in new[] { "", "Win32_i86", "win32", "x86" })
            {
                try
                {
                    string candidate = string.IsNullOrEmpty(rel)
                        ? Path.Combine(dir, DllName)
                        : Path.Combine(dir, rel, DllName);
                    if (File.Exists(candidate) && IsExplicitly32BitPe(candidate))
                        return Path.GetFullPath(candidate);
                }
                catch
                {
                    // Ignore invalid path
                }
            }
        }

        return null;
    }

    private static IEnumerable<string> QueryMvsInstallDirectoriesFromRegistry()
    {
        var dirs = new List<string>();
        if (!OperatingSystem.IsWindows())
            return dirs;

        string[] keys =
        {
            @"HKLM\SOFTWARE\MVS",
            @"HKLM\SOFTWARE\WOW6432Node\MVS",
            @"HKLM\SOFTWARE\Hikrobot\MVS",
            @"HKCU\SOFTWARE\MVS"
        };

        foreach (string regKey in keys)
        {
            try
            {
                using var proc = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = "reg.exe",
                        Arguments = $"query \"{regKey}\" /s",
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    }
                };
                if (!proc.Start()) continue;
                string output = proc.StandardOutput.ReadToEnd();
                proc.WaitForExit(1200);
                if (string.IsNullOrWhiteSpace(output)) continue;

                foreach (string rawLine in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string line = rawLine.Trim();
                    int regIdx = line.IndexOf("REG_SZ", StringComparison.OrdinalIgnoreCase);
                    if (regIdx < 0) continue;
                    if (!line.Contains("Path", StringComparison.OrdinalIgnoreCase) &&
                        !line.Contains("Dir", StringComparison.OrdinalIgnoreCase) &&
                        !line.Contains("MVS", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string val = line[(regIdx + "REG_SZ".Length)..].Trim().Trim('"').TrimEnd('\\', '/');
                    if (val.Length > 2 && (val[1] == ':' || val.StartsWith(@"\\")) && Directory.Exists(val))
                        dirs.Add(val);
                }
            }
            catch
            {
                // Registry query optional
            }
        }

        return dirs;
    }

    public static bool IsMvCameraDllAvailable(
        string? profileSourceFolder = null,
        IEnumerable<string>? additionalSearchFolders = null,
        string? customDllPath = null)
        => FindMvCameraDllPath(profileSourceFolder, additionalSearchFolders, customDllPath) != null;

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_CC_EnumDevices(uint nTLayerType, IntPtr pstDevList);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_CC_CreateHandle(ref IntPtr handle, IntPtr pstDevInfo);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_CC_DestroyHandle(IntPtr handle);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_CC_OpenDevice(IntPtr handle, uint nAccessMode, ushort nSwitchoverKey);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_CC_CloseDevice(IntPtr handle);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_CC_StartGrabbing(IntPtr handle);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_CC_StopGrabbing(IntPtr handle);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_CC_GetOneFrameTimeout(
        IntPtr handle,
        IntPtr pData,
        uint nDataSize,
        IntPtr pFrameInfo,
        uint nMsec);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_CC_SetFloatValue(
        IntPtr handle,
        [MarshalAs(UnmanagedType.LPStr)] string strKey,
        float fValue);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_CC_SetEnumValue(
        IntPtr handle,
        [MarshalAs(UnmanagedType.LPStr)] string strKey,
        uint nValue);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_CC_GetIntValue(
        IntPtr handle,
        [MarshalAs(UnmanagedType.LPStr)] string strKey,
        IntPtr pstValue);
}
