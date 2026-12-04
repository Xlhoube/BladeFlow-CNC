using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BladeFlow.Core.Models;

namespace BladeFlow.Core.Vision;

/// <summary>
/// Offline Mono8 CCD camera simulator. Renders realistic illumination and dark circular registration marks
/// at configurable sheet offsets/rotation for deterministic offline vision testing and commissioning.
/// </summary>
public sealed class SimulatedCameraService : ICameraService
{
    private const int FrameWidth = 320;
    private const int FrameHeight = 240;

    private List<Point2D> _nominalMarks = new();
    public double SimulatedShiftX { get; set; }
    public double SimulatedShiftY { get; set; }
    public double SimulatedRotationDeg { get; set; }

    public bool IsConnected { get; private set; }
    public bool IsHardware => false;
    public string StatusMessage { get; private set; } = "Câmara simulada desligada";
    public CameraParameters Parameters { get; private set; } = new();

    public void SetNominalMarks(IEnumerable<RegistrationMark> marks)
    {
        _nominalMarks = new List<Point2D>();
        foreach (var m in marks)
            _nominalMarks.Add(new Point2D(m.X, m.Y));
    }

    public Task<bool> ConnectAsync(CameraParameters parameters)
    {
        Parameters = parameters ?? new CameraParameters();
        IsConnected = true;
        StatusMessage = "Câmara CCD simulada ligada (320×240 Mono8)";
        return Task.FromResult(true);
    }

    public Task DisconnectAsync()
    {
        IsConnected = false;
        StatusMessage = "Câmara simulada desligada";
        return Task.CompletedTask;
    }

    public void UpdateParameters(CameraParameters parameters)
    {
        Parameters = parameters ?? new CameraParameters();
    }

    public Task<CameraFrame?> CaptureFrameAsync(double machineX, double machineY, CancellationToken ct = default)
    {
        if (!IsConnected) return Task.FromResult<CameraFrame?>(null);

        byte[] pixels = new byte[FrameWidth * FrameHeight];
        double cx = FrameWidth * 0.5;
        double cy = FrameHeight * 0.5;
        double baseBright = Math.Clamp(155.0 + (Parameters.Exposure - 17800.0) / 400.0 + Parameters.Gain * 3.0, 90.0, 235.0);

        for (int y = 0; y < FrameHeight; y++)
        {
            for (int x = 0; x < FrameWidth; x++)
            {
                double dx = (x - cx) / FrameWidth;
                double dy = (y - cy) / FrameHeight;
                double vignette = 1.0 - 0.35 * (dx * dx + dy * dy);
                pixels[y * FrameWidth + x] = (byte)Math.Clamp((int)Math.Round(baseBright * vignette), 0, 255);
            }
        }

        double mmPerPx = Math.Max(0.01, Parameters.MmPerPixel);
        double radPx = Math.Clamp(Parameters.ExpectedMarkRadiusMm / mmPerPx * 0.35, 8.0, 32.0);
        double radTheta = SimulatedRotationDeg * Math.PI / 180.0;
        double cosT = Math.Cos(radTheta);
        double sinT = Math.Sin(radTheta);

        // Find physical mark near current camera position, or render a centered preview target if none nearby
        bool drewMark = false;
        foreach (var nom in _nominalMarks)
        {
            double physX = nom.X * cosT - nom.Y * sinT + SimulatedShiftX;
            double physY = nom.X * sinT + nom.Y * cosT + SimulatedShiftY;

            double offsetMmX = physX - machineX;
            double offsetMmY = physY - machineY;
            double px = cx + offsetMmX / mmPerPx;
            double py = cy - offsetMmY / mmPerPx;

            if (px >= -radPx && px < FrameWidth + radPx && py >= -radPx && py < FrameHeight + radPx)
            {
                DrawDarkCircle(pixels, FrameWidth, FrameHeight, px, py, radPx);
                drewMark = true;
            }
        }

        if (!drewMark)
        {
            double px = cx + (SimulatedShiftX / mmPerPx);
            double py = cy - (SimulatedShiftY / mmPerPx);
            DrawDarkCircle(pixels, FrameWidth, FrameHeight,
                Math.Clamp(px, radPx + 8, FrameWidth - radPx - 8),
                Math.Clamp(py, radPx + 8, FrameHeight - radPx - 8),
                radPx);
        }

        return Task.FromResult<CameraFrame?>(new CameraFrame
        {
            Width = FrameWidth,
            Height = FrameHeight,
            GrayPixels = pixels,
            TimestampUtc = DateTime.UtcNow
        });
    }

    private static void DrawDarkCircle(byte[] pixels, int w, int h, double cx, double cy, double radius)
    {
        int x0 = Math.Max(0, (int)Math.Floor(cx - radius - 2));
        int x1 = Math.Min(w - 1, (int)Math.Ceiling(cx + radius + 2));
        int y0 = Math.Max(0, (int)Math.Floor(cy - radius - 2));
        int y1 = Math.Min(h - 1, (int)Math.Ceiling(cy + radius + 2));

        for (int y = y0; y <= y1; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                double d = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                if (d <= radius - 1.0)
                {
                    pixels[y * w + x] = 22;
                }
                else if (d <= radius + 1.0)
                {
                    double t = (d - (radius - 1.0)) / 2.0;
                    byte bg = pixels[y * w + x];
                    pixels[y * w + x] = (byte)Math.Round(22 + (bg - 22) * t);
                }
            }
        }
    }

    public void Dispose()
    {
        IsConnected = false;
    }
}
