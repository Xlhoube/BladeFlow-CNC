using System;
using System.Threading;
using System.Threading.Tasks;

namespace BladeFlow.Core.Vision;

public sealed class CameraFrame
{
    public int Width { get; set; }
    public int Height { get; set; }
    public byte[] GrayPixels { get; set; } = Array.Empty<byte>();
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
}

public sealed class CameraParameters
{
    public double Exposure { get; set; } = 17800.0;
    public double Gain { get; set; } = 5.0;
    public int Threshold { get; set; } = 80;
    public double MmPerPixel { get; set; } = 0.0525;
    public double ExpectedMarkRadiusMm { get; set; } = 3.0;
}

public interface ICameraService : IDisposable
{
    bool IsConnected { get; }
    bool IsHardware { get; }
    string StatusMessage { get; }
    CameraParameters Parameters { get; }

    Task<bool> ConnectAsync(CameraParameters parameters);
    Task DisconnectAsync();
    void UpdateParameters(CameraParameters parameters);
    Task<CameraFrame?> CaptureFrameAsync(double machineX, double machineY, CancellationToken ct = default);
}
