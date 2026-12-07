using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace BladeFlow.Core.Vision;

/// <summary>
/// Live 64-bit Hikvision MVS camera service via MvCameraControl.dll.
/// </summary>
public sealed class HikvisionCameraService : ICameraService
{
    private readonly string? _profileFolder;
    private readonly IReadOnlyList<string>? _additionalSearchFolders;
    private readonly string? _customDllPath;
    private readonly object _camLock = new();
    private IntPtr _handle = IntPtr.Zero;
    private IntPtr _grabBuffer = IntPtr.Zero;
    private uint _payloadSize;

    public HikvisionCameraService(
        string? profileSourceFolder = null,
        IEnumerable<string>? additionalSearchFolders = null,
        string? customDllPath = null)
    {
        _profileFolder = profileSourceFolder;
        _additionalSearchFolders = additionalSearchFolders?.ToList();
        _customDllPath = customDllPath;
    }

    public bool IsConnected { get; private set; }
    public bool IsHardware => true;
    public string StatusMessage { get; private set; } = "Câmara Hikvision desligada";
    public CameraParameters Parameters { get; private set; } = new();

    public Task<bool> ConnectAsync(CameraParameters parameters)
    {
        return Task.Run(() =>
        {
            Parameters = parameters ?? new CameraParameters();
            string? dllPath = HikvisionNativeBridge.FindMvCameraDllPath(_profileFolder, _additionalSearchFolders, _customDllPath);
            if (dllPath == null || !HikvisionNativeBridge.TryLoadMvCameraLibrary(dllPath))
            {
                StatusMessage = "MvCameraControl.dll (x64) não encontrada ou falhou ao carregar";
                return false;
            }

            lock (_camLock)
            {
                try
                {
                    CleanupLocked();
                    IsConnected = false;

                    IntPtr listBuf = AllocZeroed(4096);
                    uint devCount;
                    try
                    {
                        int rc = HikvisionNativeBridge.MV_CC_EnumDevices(
                            HikvisionNativeBridge.MV_GIGE_DEVICE | HikvisionNativeBridge.MV_USB_DEVICE,
                            listBuf);
                        devCount = (uint)Marshal.ReadInt32(listBuf, 0);
                        if (rc != HikvisionNativeBridge.MV_OK)
                        {
                            StatusMessage = $"Falha ao enumerar câmaras MVS (0x{rc:X8})";
                            return false;
                        }
                        if (devCount == 0 || devCount > 256)
                        {
                            StatusMessage = "Nenhuma câmara Hikvision GigE/USB detectada";
                            return false;
                        }

                        // On 64-bit Windows MSVC ABI: nDeviceNum (uint, 4 bytes) + 4 bytes padding -> pDeviceInfo[0] at offset IntPtr.Size (8)
                        IntPtr pDev0 = Marshal.ReadIntPtr(listBuf, IntPtr.Size);
                        if (pDev0 == IntPtr.Zero)
                        {
                            StatusMessage = "Ponteiro de dispositivo MVS inválido";
                            return false;
                        }

                        rc = HikvisionNativeBridge.MV_CC_CreateHandle(ref _handle, pDev0);
                        if (rc != HikvisionNativeBridge.MV_OK || _handle == IntPtr.Zero)
                        {
                            _handle = IntPtr.Zero;
                            StatusMessage = $"Falha ao criar handle MVS (0x{rc:X8})";
                            return false;
                        }
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(listBuf);
                    }

                    int openRc = HikvisionNativeBridge.MV_CC_OpenDevice(_handle, HikvisionNativeBridge.MV_ACCESS_Exclusive, 0);
                    if (openRc != HikvisionNativeBridge.MV_OK)
                    {
                        HikvisionNativeBridge.MV_CC_DestroyHandle(_handle);
                        _handle = IntPtr.Zero;
                        StatusMessage = $"Falha ao abrir câmara MVS (0x{openRc:X8}) — fecha o MVS Viewer se estiver aberto";
                        return false;
                    }

                    // Best-effort trigger mode & Mono8 preference; color cameras may ignore Mono8 cleanly
                    HikvisionNativeBridge.MV_CC_SetEnumValue(_handle, "TriggerMode", 0);
                    HikvisionNativeBridge.MV_CC_SetEnumValue(_handle, "PixelFormat", HikvisionNativeBridge.PixelType_Gvsp_Mono8);
                    ApplyParametersLocked();

                    IntPtr valBuf = AllocZeroed(128);
                    uint queriedPayload = 0;
                    try
                    {
                        int pRc = HikvisionNativeBridge.MV_CC_GetIntValue(_handle, "PayloadSize", valBuf);
                        if (pRc == HikvisionNativeBridge.MV_OK)
                            queriedPayload = (uint)Marshal.ReadInt32(valBuf, 0);
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(valBuf);
                    }

                    _payloadSize = queriedPayload > 0
                        ? Math.Clamp(queriedPayload, 4u * 1024u * 1024u, 64u * 1024u * 1024u)
                        : 16u * 1024u * 1024u;
                    _grabBuffer = Marshal.AllocHGlobal((int)_payloadSize);

                    int grabRc = HikvisionNativeBridge.MV_CC_StartGrabbing(_handle);
                    if (grabRc != HikvisionNativeBridge.MV_OK)
                    {
                        CleanupLocked();
                        StatusMessage = $"Falha ao iniciar captura MVS (0x{grabRc:X8})";
                        return false;
                    }

                    IsConnected = true;
                    StatusMessage = $"Câmara Hikvision MVS ligada ({devCount} detectada(s))";
                    return true;
                }
                catch (Exception ex)
                {
                    CleanupLocked();
                    IsConnected = false;
                    StatusMessage = $"Erro ao ligar câmara Hikvision: {ex.Message}";
                    return false;
                }
            }
        });
    }

    public Task DisconnectAsync()
    {
        lock (_camLock)
        {
            CleanupLocked();
            IsConnected = false;
            StatusMessage = "Câmara Hikvision desligada";
        }
        return Task.CompletedTask;
    }

    public void UpdateParameters(CameraParameters parameters)
    {
        Parameters = parameters ?? new CameraParameters();
        lock (_camLock)
        {
            if (IsConnected && _handle != IntPtr.Zero)
                ApplyParametersLocked();
        }
    }

    public Task<CameraFrame?> CaptureFrameAsync(double machineX, double machineY, CancellationToken ct = default)
    {
        lock (_camLock)
        {
            if (!IsConnected || _handle == IntPtr.Zero || _grabBuffer == IntPtr.Zero)
                return Task.FromResult<CameraFrame?>(null);

            IntPtr frameInfoBuf = IntPtr.Zero;
            try
            {
                frameInfoBuf = AllocZeroed(4096);
                int rc = HikvisionNativeBridge.MV_CC_GetOneFrameTimeout(_handle, _grabBuffer, _payloadSize, frameInfoBuf, 1000);
                if (rc != HikvisionNativeBridge.MV_OK)
                    return Task.FromResult<CameraFrame?>(null);

                int srcW = (ushort)Marshal.ReadInt16(frameInfoBuf, 0);
                int srcH = (ushort)Marshal.ReadInt16(frameInfoBuf, 2);
                uint pixelType = (uint)Marshal.ReadInt32(frameInfoBuf, 4);
                uint frameLen = (uint)Marshal.ReadInt32(frameInfoBuf, 32);

                if (srcW <= 0 || srcH <= 0 || frameLen == 0)
                    return Task.FromResult<CameraFrame?>(null);

                int copyLen = (int)Math.Min(frameLen, _payloadSize);
                if (copyLen <= 0)
                    return Task.FromResult<CameraFrame?>(null);

                byte[] raw = new byte[copyLen];
                Marshal.Copy(_grabBuffer, raw, 0, copyLen);

                byte[] scaled = DownsampleToGrayscale320x240(raw, srcW, srcH, pixelType);

                return Task.FromResult<CameraFrame?>(new CameraFrame
                {
                    Width = 320,
                    Height = 240,
                    GrayPixels = scaled,
                    TimestampUtc = DateTime.UtcNow
                });
            }
            catch
            {
                return Task.FromResult<CameraFrame?>(null);
            }
            finally
            {
                if (frameInfoBuf != IntPtr.Zero)
                    Marshal.FreeHGlobal(frameInfoBuf);
            }
        }
    }

    public static byte[] DownsampleToGrayscale320x240(byte[] raw, int srcW, int srcH, uint pixelType)
    {
        const int dstW = 320;
        const int dstH = 240;
        byte[] scaled = new byte[dstW * dstH];
        if (raw == null || raw.Length == 0 || srcW <= 0 || srcH <= 0)
            return scaled;

        uint bppBits = (pixelType >> 16) & 0xFF;
        long totalPixels = (long)srcW * srcH;
        int bpp = 1;
        if (bppBits == 24 || (bppBits == 0 && raw.Length >= totalPixels * 3))
            bpp = 3;
        else if (bppBits == 16 || (bppBits == 0 && raw.Length >= totalPixels * 2))
            bpp = 2;

        for (int y = 0; y < dstH; y++)
        {
            int sy = Math.Clamp(y * srcH / dstH, 0, srcH - 1);
            for (int x = 0; x < dstW; x++)
            {
                int sx = Math.Clamp(x * srcW / dstW, 0, srcW - 1);
                long offset = ((long)sy * srcW + sx) * bpp;
                if (offset < 0 || offset >= raw.Length)
                    continue;

                int idx = (int)offset;
                if (bpp == 3 && idx + 2 < raw.Length)
                {
                    scaled[y * dstW + x] = (byte)((raw[idx] + raw[idx + 1] + raw[idx + 2]) / 3);
                }
                else if (bpp == 2 && idx + 1 < raw.Length)
                {
                    // Use high byte of 10/12/16-bit little-endian monochrome sample
                    scaled[y * dstW + x] = raw[idx + 1];
                }
                else
                {
                    scaled[y * dstW + x] = raw[idx];
                }
            }
        }

        return scaled;
    }

    private static IntPtr AllocZeroed(int bytes)
    {
        IntPtr ptr = Marshal.AllocHGlobal(bytes);
        Marshal.Copy(new byte[bytes], 0, ptr, bytes);
        return ptr;
    }

    private void ApplyParametersLocked()
    {
        HikvisionNativeBridge.MV_CC_SetFloatValue(_handle, "ExposureTime", (float)Math.Clamp(Parameters.Exposure, 100.0, 200000.0));
        HikvisionNativeBridge.MV_CC_SetFloatValue(_handle, "Gain", (float)Math.Clamp(Parameters.Gain, 0.0, 24.0));
    }

    private void CleanupLocked()
    {
        if (_handle != IntPtr.Zero)
        {
            HikvisionNativeBridge.MV_CC_StopGrabbing(_handle);
            HikvisionNativeBridge.MV_CC_CloseDevice(_handle);
            HikvisionNativeBridge.MV_CC_DestroyHandle(_handle);
            _handle = IntPtr.Zero;
        }
        if (_grabBuffer != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(_grabBuffer);
            _grabBuffer = IntPtr.Zero;
        }
    }

    public void Dispose()
    {
        lock (_camLock)
        {
            CleanupLocked();
            IsConnected = false;
        }
    }
}
