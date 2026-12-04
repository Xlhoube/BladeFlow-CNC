using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BladeFlow.Core.Models;
using BladeFlow.Core.Motion;

namespace BladeFlow.Core.Vision;

/// <summary>
/// Coordinates moving the CNC head over each registration mark, capturing a CCD frame,
/// measuring sub-pixel offsets, solving the 2D alignment, and transforming the cut document.
/// </summary>
public static class RegistrationScanCoordinator
{
    public static void EnsureFourCornerMarks(VectorDocument doc, double marginMm = 15.0)
    {
        if (doc.RegistrationMarks.Count >= 2) return;

        var b = doc.ComputeBounds();
        double minX = Math.Max(5.0, b.MinX - marginMm);
        double minY = Math.Max(5.0, b.MinY - marginMm);
        double maxX = b.MaxX + marginMm;
        double maxY = b.MaxY + marginMm;

        doc.RegistrationMarks = new List<RegistrationMark>
        {
            new() { Id = "M1", X = minX, Y = minY, RadiusMm = 3.0, Detected = false },
            new() { Id = "M2", X = maxX, Y = minY, RadiusMm = 3.0, Detected = false },
            new() { Id = "M3", X = maxX, Y = maxY, RadiusMm = 3.0, Detected = false },
            new() { Id = "M4", X = minX, Y = maxY, RadiusMm = 3.0, Detected = false }
        };
    }

    public static async Task<(AlignmentResult Result, VectorDocument AlignedDocument)> ScanAndAlignAsync(
        VectorDocument doc,
        MachineProfile profile,
        IMotionController controller,
        ICameraService camera,
        CancellationToken ct = default)
    {
        EnsureFourCornerMarks(doc);

        if (!camera.IsConnected)
        {
            var camParams = new CameraParameters
            {
                Exposure = profile.Camera.Exposure,
                Gain = profile.Camera.Gain,
                Threshold = profile.Camera.Threshold0,
                MmPerPixel = Math.Abs(profile.Camera.ScaleB) > 1e-4 ? Math.Abs(profile.Camera.ScaleB) : 0.0525,
                ExpectedMarkRadiusMm = 3.0
            };
            await camera.ConnectAsync(camParams);
        }

        if (camera is SimulatedCameraService simCam)
            simCam.SetNominalMarks(doc.RegistrationMarks);

        var pairs = new List<(Point2D Nominal, Point2D Measured)>();
        foreach (var mark in doc.RegistrationMarks)
        {
            ct.ThrowIfCancellationRequested();
            await controller.MoveToAsync(mark.X, mark.Y, 10.0, 80.0, ct);
            var frame = await camera.CaptureFrameAsync(mark.X, mark.Y, ct);
            if (frame == null)
            {
                mark.Detected = false;
                continue;
            }

            var det = RegistrationMarkDetector.DetectBestMark(frame, camera.Parameters);
            if (det.Found)
            {
                mark.Detected = true;
                mark.MeasuredX = mark.X + det.OffsetXMm;
                mark.MeasuredY = mark.Y + det.OffsetYMm;
                pairs.Add((new Point2D(mark.X, mark.Y), new Point2D(mark.MeasuredX, mark.MeasuredY)));
            }
            else
            {
                mark.Detected = false;
            }
        }

        var result = ContourAlignmentSolver.Solve(pairs);
        var aligned = result.Success
            ? ContourAlignmentSolver.ApplyToDocument(doc, result.Transform)
            : doc;

        return (result, aligned);
    }
}
