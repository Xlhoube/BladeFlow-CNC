using System;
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

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct MV_CC_DEVICE_INFO_LIST
    {
        public uint nDeviceNum;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
        public IntPtr[] pDeviceInfo;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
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

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct MVCC_INTVALUE
    {
        public uint nCurValue;
        public uint nMax;
        public uint nMin;
        public uint nInc;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public uint[] nReserved;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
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

    public static string? FindMvCameraDllPath(string? profileSourceFolder = null)
    {
        if (!OperatingSystem.IsWindows()) return null;

        string local = Path.Combine(AppContext.BaseDirectory, DllName);
        if (File.Exists(local)) return local;

        if (!string.IsNullOrWhiteSpace(profileSourceFolder))
        {
            var parent = Directory.GetParent(profileSourceFolder);
            if (parent != null)
            {
                string besideTps = Path.Combine(parent.FullName, DllName);
                if (File.Exists(besideTps)) return besideTps;
            }
        }

        string mvsCommon = @"C:\Program Files (x86)\Common Files\MVS\Runtime\Win64_x64\" + DllName;
        if (File.Exists(mvsCommon)) return mvsCommon;

        if (NativeLibrary.TryLoad(DllName, out nint handle))
        {
            NativeLibrary.Free(handle);
            return DllName;
        }

        return null;
    }

    public static bool IsMvCameraDllAvailable(string? profileSourceFolder = null)
        => FindMvCameraDllPath(profileSourceFolder) != null;

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_CC_EnumDevices(uint nTLayerType, ref MV_CC_DEVICE_INFO_LIST pstDevList);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_CC_CreateHandle(ref IntPtr handle, ref MV_CC_DEVICE_INFO pstDevInfo);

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
        ref MV_FRAME_OUT_INFO_EX pFrameInfo,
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
        ref MVCC_INTVALUE pstValue);
}
