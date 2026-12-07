using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using BladeFlow.Core.Models;
using BladeFlow.Core.Motion;
using BladeFlow.Core.Vision;
using Xunit;

namespace BladeFlow.Core.Tests;

public class VisionAlignmentTests
{
    [Fact]
    public void DetectsCircularRegistrationMarkWithSubPixelAccuracy()
    {
        const int w = 320, h = 240;
        byte[] px = new byte[w * h];
        Array.Fill(px, (byte)200);

        double trueX = 183.4;
        double trueY = 107.6;
        double r = 16.0;

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                double d = Math.Sqrt((x - trueX) * (x - trueX) + (y - trueY) * (y - trueY));
                if (d <= r)
                    px[y * w + x] = 20;
            }
        }

        var frame = new CameraFrame { Width = w, Height = h, GrayPixels = px };
        var res = RegistrationMarkDetector.DetectBestMark(frame, new CameraParameters { Threshold = 80, MmPerPixel = 0.05 });

        Assert.True(res.Found);
        Assert.InRange(res.CenterX, trueX - 0.5, trueX + 0.5);
        Assert.InRange(res.CenterY, trueY - 0.5, trueY + 0.5);
        Assert.True(res.Circularity > 0.8);
    }

    [Fact]
    public void SolvesExact2PointSimilarityAlignment()
    {
        double rad = 15.0 * Math.PI / 180.0;
        double s = 1.02;
        Point2D Transform(Point2D p) => new(
            s * (p.X * Math.Cos(rad) - p.Y * Math.Sin(rad)) + 12.0,
            s * (p.X * Math.Sin(rad) + p.Y * Math.Cos(rad)) - 8.0);

        var n1 = new Point2D(50, 50);
        var n2 = new Point2D(450, 50);
        var res = ContourAlignmentSolver.Solve(new[] { (n1, Transform(n1)), (n2, Transform(n2)) });

        Assert.True(res.Success);
        Assert.InRange(res.MaxResidualMm, 0.0, 0.001);
        Assert.Equal(15.0, res.RotationDeg, 2);
        Assert.Equal(1.02, res.ScaleX, 3);
    }

    [Fact]
    public void Solves4PointAffineAlignmentWithSkewAndAppliesToDocument()
    {
        double rad = 2.5 * Math.PI / 180.0;
        double sx = 1.015;
        double sy = 0.995;
        double a = sx * Math.Cos(rad);
        double b = -sy * Math.Sin(rad);
        double c = sx * Math.Sin(rad);
        double d = sy * Math.Cos(rad);
        double tx = 4.2, ty = -3.1;

        Point2D TrueMap(Point2D p) => new(a * p.X + b * p.Y + tx, c * p.X + d * p.Y + ty);

        var marks = new[]
        {
            new Point2D(35, 35),
            new Point2D(465, 35),
            new Point2D(465, 335),
            new Point2D(35, 335)
        };
        var pairs = new List<(Point2D, Point2D)>();
        foreach (var m in marks) pairs.Add((m, TrueMap(m)));

        var res = ContourAlignmentSolver.Solve(pairs);
        Assert.True(res.Success);
        Assert.InRange(res.MaxResidualMm, 0.0, 0.001);

        var doc = new VectorDocument
        {
            Layers = new List<VectorLayer>
            {
                new()
                {
                    Paths = new List<VectorPath>
                    {
                        new() { Points = new List<Point2D> { new(100, 100), new(300, 200) } }
                    }
                }
            }
        };

        var aligned = ContourAlignmentSolver.ApplyToDocument(doc, res.Transform);
        var p0 = aligned.Layers[0].Paths[0].Points[0];
        var expected0 = TrueMap(new Point2D(100, 100));
        Assert.Equal(expected0.X, p0.X, 3);
        Assert.Equal(expected0.Y, p0.Y, 3);
    }

    [Fact]
    public async Task RegistrationScanCoordinatorMeasuresMarksAndAlignsJob()
    {
        var profile = new MachineProfile { TableWidthMm = 2500, TableHeightMm = 1600 };
        using var simMotion = new SimulatedMotionController();
        await simMotion.ConnectAsync(profile);

        using var simCam = new SimulatedCameraService
        {
            SimulatedShiftX = 2.0,
            SimulatedShiftY = -1.5,
            SimulatedRotationDeg = 0.0
        };

        var doc = new VectorDocument
        {
            FileName = "contour.dxf",
            RegistrationMarks = new List<RegistrationMark>
            {
                new() { Id = "M1", X = 40, Y = 40 },
                new() { Id = "M2", X = 440, Y = 40 },
                new() { Id = "M3", X = 440, Y = 340 },
                new() { Id = "M4", X = 40, Y = 340 }
            },
            Layers = new List<VectorLayer>
            {
                new()
                {
                    Paths = new List<VectorPath>
                    {
                        new() { Points = new List<Point2D> { new(100, 100), new(200, 100) } }
                    }
                }
            }
        };

        var (result, aligned) = await RegistrationScanCoordinator.ScanAndAlignAsync(doc, profile, simMotion, simCam);

        Assert.True(result.Success);
        Assert.Equal(4, result.MarksUsed);
        Assert.InRange(result.TranslationXMm, 1.85, 2.15);
        Assert.InRange(result.TranslationYMm, -1.65, -1.35);

        var pt = aligned.Layers[0].Paths[0].Points[0];
        Assert.InRange(pt.X, 101.85, 102.15);
        Assert.InRange(pt.Y, 98.35, 98.65);
    }

    [Fact]
    public void GeneratesFourCornerMarksAroundDocumentBounds()
    {
        var doc = new VectorDocument
        {
            Layers = new List<VectorLayer>
            {
                new()
                {
                    Paths = new List<VectorPath>
                    {
                        new() { Points = new List<Point2D> { new(50, 60), new(250, 180) } }
                    }
                }
            }
        };

        RegistrationScanCoordinator.EnsureFourCornerMarks(doc, 10.0);

        Assert.Equal(4, doc.RegistrationMarks.Count);
        Assert.Equal(40.0, doc.RegistrationMarks[0].X, 2);
        Assert.Equal(50.0, doc.RegistrationMarks[0].Y, 2);
        Assert.Equal(260.0, doc.RegistrationMarks[2].X, 2);
        Assert.Equal(190.0, doc.RegistrationMarks[2].Y, 2);
    }

    [Fact]
    public void HikvisionNativeBridge_StructOffsetsMatch64BitWindowsAbi()
    {
        Assert.Equal(IntPtr.Size, Marshal.OffsetOf<HikvisionNativeBridge.MV_CC_DEVICE_INFO_LIST>("pDeviceInfo").ToInt32());
        Assert.Equal(32, Marshal.OffsetOf<HikvisionNativeBridge.MV_FRAME_OUT_INFO_EX>("nFrameLen").ToInt32());
    }

    [Fact]
    public void HikvisionCameraService_DownsampleHandlesMono8Rgb8AndTruncatedBuffers()
    {
        const int srcW = 640;
        const int srcH = 480;

        byte[] mono8 = new byte[srcW * srcH];
        Array.Fill(mono8, (byte)123);
        byte[] outMono = HikvisionCameraService.DownsampleToGrayscale320x240(mono8, srcW, srcH, HikvisionNativeBridge.PixelType_Gvsp_Mono8);
        Assert.Equal(320 * 240, outMono.Length);
        Assert.Equal(123, outMono[0]);
        Assert.Equal(123, outMono[^1]);

        const uint pixelTypeRgb8Packed = 0x02180014;
        byte[] rgb8 = new byte[srcW * srcH * 3];
        for (int i = 0; i < srcW * srcH; i++)
        {
            rgb8[i * 3] = 30;
            rgb8[i * 3 + 1] = 60;
            rgb8[i * 3 + 2] = 90;
        }
        byte[] outRgb = HikvisionCameraService.DownsampleToGrayscale320x240(rgb8, srcW, srcH, pixelTypeRgb8Packed);
        Assert.Equal(320 * 240, outRgb.Length);
        Assert.Equal(60, outRgb[0]);

        byte[] truncated = new byte[100];
        Array.Fill(truncated, (byte)77);
        byte[] outTrunc = HikvisionCameraService.DownsampleToGrayscale320x240(truncated, srcW, srcH, HikvisionNativeBridge.PixelType_Gvsp_Mono8);
        Assert.Equal(320 * 240, outTrunc.Length);
        Assert.Equal(77, outTrunc[0]);
        Assert.Equal(0, outTrunc[^1]);
    }
}
