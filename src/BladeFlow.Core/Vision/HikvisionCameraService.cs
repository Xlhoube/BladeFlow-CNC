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
        Parameters = parameters ?? new CameraParameters();
        string? dllPath = HikvisionNativeBridge.FindMvCameraDllPath(_profileFolder, _additionalSearchFolders, _customDllPath);
        if (dllPath == null || !HikvisionNativeBridge.TryLoadMvCameraLibrary(dllPath))
        {
            StatusMessage = "MvCameraControl.dll (x64) não encontrada";
            return Task.FromResult(false);
        }

        lock (_camLock)
        {
            var devList = new HikvisionNativeBridge.MV_CC_DEVICE_INFO_LIST
            {
                pDeviceInfo = new IntPtr[256]
            };

            int rc = HikvisionNativeBridge.MV_CC_EnumDevices(
                HikvisionNativeBridge.MV_GIGE_DEVICE | HikvisionNativeBridge.MV_USB_DEVICE,
                ref devList);
            if (rc != HikvisionNativeBridge.MV_OK || devList.nDeviceNum == 0)
            {
                StatusMessage = "Nenhuma câmara Hikvision GigE/USB detectada";
                return Task.FromResult(false);
            }

            var devInfo = Marshal.PtrToStructure<HikvisionNativeBridge.MV_CC_DEVICE_INFO>(devList.pDeviceInfo[0]);
            rc = HikvisionNativeBridge.MV_CC_CreateHandle(ref _handle, ref devInfo);
            if (rc != HikvisionNativeBridge.MV_OK || _handle == IntPtr.Zero)
            {
                StatusMessage = $"Falha ao criar handle MVS ({rc})";
                return Task.FromResult(false);
            }

            rc = HikvisionNativeBridge.MV_CC_OpenDevice(_handle, HikvisionNativeBridge.MV_ACCESS_Exclusive, 0);
            if (rc != HikvisionNativeBridge.MV_OK)
            {
                HikvisionNativeBridge.MV_CC_DestroyHandle(_handle);
                _handle = IntPtr.Zero;
                StatusMessage = $"Falha ao abrir câmara MVS ({rc})";
                return Task.FromResult(false);
            }

            HikvisionNativeBridge.MV_CC_SetEnumValue(_handle, "TriggerMode", 0);
            HikvisionNativeBridge.MV_CC_SetEnumValue(_handle, "PixelFormat", HikvisionNativeBridge.PixelType_Gvsp_Mono8);
            ApplyParametersLocked();

            var payloadVal = new HikvisionNativeBridge.MVCC_INTVALUE();
            rc = HikvisionNativeBridge.MV_CC_GetIntValue(_handle, "PayloadSize", ref payloadVal);
            _payloadSize = rc == HikvisionNativeBridge.MV_OK && payloadVal.nCurValue > 0
                ? payloadVal.nCurValue
                : 4 * 1024 * 1024;
            _grabBuffer = Marshal.AllocHGlobal((int)_payloadSize);

            rc = HikvisionNativeBridge.MV_CC_StartGrabbing(_handle);
            if (rc != HikvisionNativeBridge.MV_OK)
            {
                CleanupLocked();
                StatusMessage = $"Falha ao iniciar captura MVS ({rc})";
                return Task.FromResult(false);
            }

            IsConnected = true;
            StatusMessage = "Câmara Hikvision MVS ligada";
            return Task.FromResult(true);
        }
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

            var frameInfo = new HikvisionNativeBridge.MV_FRAME_OUT_INFO_EX();
            int rc = HikvisionNativeBridge.MV_CC_GetOneFrameTimeout(_handle, _grabBuffer, _payloadSize, ref frameInfo, 1000);
            if (rc != HikvisionNativeBridge.MV_OK || frameInfo.nWidth == 0 || frameInfo.nHeight == 0)
                return Task.FromResult<CameraFrame?>(null);

            int srcW = frameInfo.nWidth;
            int srcH = frameInfo.nHeight;
            int len = Math.Min((int)frameInfo.nFrameLen, srcW * srcH);
            byte[] full = new byte[len];
            Marshal.Copy(_grabBuffer, full, 0, len);

            // Downsample to 320x240 for fast UI streaming while preserving spatial geometry
            const int dstW = 320;
            const int dstH = 240;
            byte[] scaled = new byte[dstW * dstH];
            for (int y = 0; y < dstH; y++)
            {
                int sy = Math.Clamp(y * srcH / dstH, 0, srcH - 1);
                for (int x = 0; x < dstW; x++)
                {
                    int sx = Math.Clamp(x * srcW / dstW, 0, srcW - 1);
                    int idx = sy * srcW + sx;
                    scaled[y * dstW + x] = idx < full.Length ? full[idx] : (byte)0;
                }
            }

            return Task.FromResult<CameraFrame?>(new CameraFrame
            {
                Width = dstW,
                Height = dstH,
                GrayPixels = scaled,
                TimestampUtc = DateTime.UtcNow
            });
        }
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
