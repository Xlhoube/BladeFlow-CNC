using System;
using System.IO;
using System.Runtime.InteropServices;

namespace BladeFlow.Core.Motion;

/// <summary>
/// Googoltech GTS-PCIe native P/Invoke declarations (gts.dll).
/// Kept isolated for Phase 2 live hardware integration; offline simulation never calls into gts.dll.
/// </summary>
public static class GtsNativeBridge
{
    private const string DllName = "gts.dll";

    public static bool IsGtsDllAvailable()
    {
        if (!OperatingSystem.IsWindows()) return false;
        string local = Path.Combine(AppContext.BaseDirectory, DllName);
        if (File.Exists(local)) return true;
        if (NativeLibrary.TryLoad(DllName, out nint handle))
        {
            NativeLibrary.Free(handle);
            return true;
        }
        return false;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_Open(short channel = 0, short param = 1);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_Close();

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_Reset();

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_LoadConfig([MarshalAs(UnmanagedType.LPStr)] string pFile);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_ClrSts(short axis, short count = 1);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_AxisOn(short axis);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_AxisOff(short axis);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_Stop(int mask, int option);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_GetPrfPos(short profile, out double pValue, short count, out uint pClock);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_GetDi(short diType, out int pValue);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_SetDo(short doType, int value);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern short GT_SetDoBit(short doType, short doIndex, short value);
}
