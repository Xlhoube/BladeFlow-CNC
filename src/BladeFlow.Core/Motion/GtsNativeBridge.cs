using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace BladeFlow.Core.Motion;

/// <summary>
/// Googoltech GTS-PCIe 64-bit native P/Invoke declarations (gts.dll) matching gts.h.
/// </summary>
public static class GtsNativeBridge
{
    public const string DllName = "gts.dll";

    // Digital I/O & dedicated sensor types (gts.h)
    public const short MC_LIMIT_POSITIVE = 0;
    public const short MC_LIMIT_NEGATIVE = 1;
    public const short MC_ALARM = 2;
    public const short MC_HOME = 3;
    public const short MC_GPI = 4;
    public const short MC_ARRIVE = 5;
    public const short MC_ENABLE = 10;
    public const short MC_CLEAR = 11;
    public const short MC_GPO = 12;

    // Axis status bitmasks (GT_GetSts)
    public const int STS_ALARM = 0x0002;
    public const int STS_POS_ERR = 0x0010;
    public const int STS_LIMIT_POS = 0x0020;
    public const int STS_LIMIT_NEG = 0x0040;
    public const int STS_SMOOTH_STOP = 0x0080;
    public const int STS_ABRUPT_STOP = 0x0100;
    public const int STS_SERVO_ON = 0x0200;
    public const int STS_MOVING = 0x0400;

    [StructLayout(LayoutKind.Sequential)]
    public struct TTrapPrm
    {
        public double Acc;
        public double Dec;
        public double VelStart;
        public short SmoothTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct THomePrm
    {
        public short Mode;
        public short MoveDir;
        public short IndexDir;
        public short Edge;
        public short Pad1;
        public double VelHigh;
        public double VelLow;
        public double Acc;
        public double Dec;
        public short SmoothTime;
        public int HomeOffset;
        public int SearchHomeDistance;
        public int SearchIndexDistance;
        public int EscapeStep;
        public short Pad2_1;
        public short Pad2_2;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct THomeStatus
    {
        public short Run;
        public short Stage;
        public short Error;
        public short Pad1;
        public int CapturePos;
        public int TargetPos;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TCrdPrm
    {
        public short Dimension;
        public short Profile1;
        public short Profile2;
        public short Profile3;
        public short Profile4;
        public short Profile5;
        public short Profile6;
        public short Profile7;
        public short Profile8;
        public double SynVelMax;
        public double SynAccMax;
        public short EvenTime;
        public short SetOriginFlag;
        public int OriginPos1;
        public int OriginPos2;
        public int OriginPos3;
        public int OriginPos4;
        public int OriginPos5;
        public int OriginPos6;
        public int OriginPos7;
        public int OriginPos8;
    }

    public static string? FindGtsDllPath(
        string? profileSourceFolder = null,
        IEnumerable<string>? additionalTpsFolders = null)
    {
        if (!OperatingSystem.IsWindows()) return null;

        string local = Path.Combine(AppContext.BaseDirectory, DllName);
        if (File.Exists(local)) return local;

        string paramLibLocal = Path.Combine(AppContext.BaseDirectory, "Parameter Library", DllName);
        if (File.Exists(paramLibLocal)) return paramLibLocal;

        string? hit = ProbeTpsFolderAndParent(profileSourceFolder);
        if (hit != null) return hit;

        if (additionalTpsFolders != null)
        {
            foreach (string folder in additionalTpsFolders)
            {
                hit = ProbeTpsFolderAndParent(folder);
                if (hit != null) return hit;
            }
        }

        foreach (string stdDir in new[] { @"C:\TPS", @"C:\TPSStudio", @"C:\TPSCuttingStudio", @"D:\TPS" })
        {
            string candidate = Path.Combine(stdDir, DllName);
            if (File.Exists(candidate)) return candidate;
        }

        if (NativeLibrary.TryLoad(DllName, out nint handle))
        {
            NativeLibrary.Free(handle);
            return DllName;
        }

        return null;
    }

    private static string? ProbeTpsFolderAndParent(string? folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
            return null;

        string clean = folderPath.Trim().TrimEnd('\\', '/');
        if (string.IsNullOrEmpty(clean))
            return null;

        try
        {
            var parent = Directory.GetParent(clean);
            if (parent != null)
            {
                string besideTps = Path.Combine(parent.FullName, DllName);
                if (File.Exists(besideTps)) return besideTps;
            }

            string inFolder = Path.Combine(clean, DllName);
            if (File.Exists(inFolder)) return inFolder;
        }
        catch
        {
            // Ignore malformed path strings
        }

        return null;
    }

    public static bool IsGtsDllAvailable(
        string? profileSourceFolder = null,
        IEnumerable<string>? additionalTpsFolders = null)
        => FindGtsDllPath(profileSourceFolder, additionalTpsFolders) != null;

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_SetCardNo(short cardNo);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_Open(short channel, short param);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_Close();

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_Reset();

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_LoadConfig([MarshalAs(UnmanagedType.LPStr)] string pFile);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_ClrSts(short axis, short count);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_ZeroPos(short axis, short count);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_AxisOn(short axis);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_AxisOff(short axis);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_LmtsOn(short axis, short limitType);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_LmtsOff(short axis, short limitType);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_AlarmOn(short axis);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_AlarmOff(short axis);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_GetSts(short axis, out int pSts, short count, out uint pClock);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_GetPrfPos(short profile, out double pValue, short count, out uint pClock);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_GetEncPos(short encoder, out double pValue, short count, out uint pClock);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_PrfTrap(short profile);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_GetTrapPrm(short profile, out TTrapPrm pPrm);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_SetTrapPrm(short profile, ref TTrapPrm pPrm);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_SetVel(short profile, double vel);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_SetPos(short profile, int pos);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_Update(int mask);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_Stop(int mask, int option);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_HomeInit();

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_GetHomePrm(short axis, out THomePrm pHomePrm);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_GoHome(short axis, ref THomePrm pHomePrm);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_GetHomeStatus(short axis, out THomeStatus pHomeStatus);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_GetDi(short diType, out int pValue);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_GetDo(short doType, out int pValue);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_SetDo(short doType, int value);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_SetDoBit(short doType, short doIndex, short value);

    // Coordinate interpolation & Look-Ahead (Phase 3)
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_SetCrdPrm(short crd, ref TCrdPrm pCrdPrm);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_CrdClear(short crd, short fifo);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_CrdSpace(short crd, out int pSpace, short fifo);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_InitLookAhead(short crd, short fifo, double T, double accMax, short n, IntPtr pLookAheadBuf);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_CrdData(short crd, IntPtr pCrdData, short fifo);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_LnXY(short crd, int x, int y, double synVel, double synAcc, double velEnd, short fifo);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_LnXYZ(short crd, int x, int y, int z, double synVel, double synAcc, double velEnd, short fifo);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_BufIO(short crd, ushort doType, ushort doMask, ushort doValue, short fifo);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_BufDelay(short crd, ushort delayTime, short fifo);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_CrdStart(short mask, short option);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_CrdStatus(short crd, out short pRun, out int pSegment, short fifo);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_OpenExtMdl([MarshalAs(UnmanagedType.LPStr)] string pDllName);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_CloseExtMdl();

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_LoadExtConfig([MarshalAs(UnmanagedType.LPStr)] string pFile);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_ResetExtMdl();

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_GetExtIoValue(short mdl, out ushort pValue);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_GetExtDoValue(short mdl, out ushort pValue);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_SetExtIoBit(short mdl, short index, ushort value);
}
