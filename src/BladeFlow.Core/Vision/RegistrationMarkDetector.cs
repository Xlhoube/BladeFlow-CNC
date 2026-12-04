using System;
using System.Collections.Generic;

namespace BladeFlow.Core.Vision;

public sealed class DetectedMarkResult
{
    public bool Found { get; set; }
    public double CenterX { get; set; }
    public double CenterY { get; set; }
    public double RadiusPx { get; set; }
    public double OffsetXPx { get; set; }
    public double OffsetYPx { get; set; }
    public double OffsetXMm { get; set; }
    public double OffsetYMm { get; set; }
    public double Circularity { get; set; }
    public double Confidence { get; set; }
}

/// <summary>
/// Pure managed sub-pixel circular registration mark detector on Mono8 frames.
/// </summary>
public static class RegistrationMarkDetector
{
    public static DetectedMarkResult DetectBestMark(CameraFrame frame, CameraParameters parameters)
    {
        if (frame.Width < 16 || frame.Height < 16 || frame.GrayPixels.Length < frame.Width * frame.Height)
            return new DetectedMarkResult { Found = false };

        int w = frame.Width;
        int h = frame.Height;
        int thr = Math.Clamp(parameters.Threshold, 10, 240);
        bool[] visited = new bool[w * h];
        var queue = new Queue<int>();

        DetectedMarkResult? best = null;
        double bestScore = double.NegativeInfinity;
        double frameCx = w * 0.5;
        double frameCy = h * 0.5;

        for (int y = 2; y < h - 2; y++)
        {
            for (int x = 2; x < w - 2; x++)
            {
                int startIdx = y * w + x;
                if (visited[startIdx] || frame.GrayPixels[startIdx] >= thr)
                    continue;

                visited[startIdx] = true;
                queue.Enqueue(startIdx);

                int count = 0;
                int minX = x, maxX = x, minY = y, maxY = y;
                double sumW = 0, sumWx = 0, sumWy = 0;

                while (queue.Count > 0)
                {
                    int idx = queue.Dequeue();
                    int px = idx % w;
                    int py = idx / w;
                    byte val = frame.GrayPixels[idx];
                    double weight = Math.Max(1.0, thr - val);

                    count++;
                    sumW += weight;
                    sumWx += weight * px;
                    sumWy += weight * py;

                    if (px < minX) minX = px;
                    if (px > maxX) maxX = px;
                    if (py < minY) minY = py;
                    if (py > maxY) maxY = py;

                    TryEnqueue(px - 1, py);
                    TryEnqueue(px + 1, py);
                    TryEnqueue(px, py - 1);
                    TryEnqueue(px, py + 1);
                }

                void TryEnqueue(int nx, int ny)
                {
                    if (nx < 1 || nx >= w - 1 || ny < 1 || ny >= h - 1) return;
                    int nIdx = ny * w + nx;
                    if (!visited[nIdx] && frame.GrayPixels[nIdx] < thr)
                    {
                        visited[nIdx] = true;
                        queue.Enqueue(nIdx);
                    }
                }

                if (count < 40 || count > (w * h) / 3)
                    continue;

                int boxW = maxX - minX + 1;
                int boxH = maxY - minY + 1;
                double aspect = (double)boxW / Math.Max(1, boxH);
                if (aspect < 0.70 || aspect > 1.40)
                    continue;

                double fillRatio = (double)count / (boxW * boxH);
                // Ideal circle inside bounding box has fill ratio PI/4 ~= 0.785
                double circularity = Math.Max(0.0, 1.0 - Math.Abs(fillRatio - (Math.PI / 4.0)) * 2.5);
                if (circularity < 0.55)
                    continue;

                double cx = sumWx / sumW;
                double cy = sumWy / sumW;
                double radiusPx = Math.Sqrt(count / Math.PI);
                double distFromCenter = Math.Sqrt((cx - frameCx) * (cx - frameCx) + (cy - frameCy) * (cy - frameCy));
                double score = circularity * 100.0 - distFromCenter * 0.25;

                if (score > bestScore)
                {
                    bestScore = score;
                    double offXPx = cx - frameCx;
                    double offYPx = frameCy - cy;
                    double mmPerPx = Math.Max(0.001, parameters.MmPerPixel);

                    best = new DetectedMarkResult
                    {
                        Found = true,
                        CenterX = cx,
                        CenterY = cy,
                        RadiusPx = radiusPx,
                        OffsetXPx = offXPx,
                        OffsetYPx = offYPx,
                        OffsetXMm = offXPx * mmPerPx,
                        OffsetYMm = offYPx * mmPerPx,
                        Circularity = circularity,
                        Confidence = Math.Clamp(circularity, 0.0, 1.0)
                    };
                }
            }
        }

        return best ?? new DetectedMarkResult { Found = false };
    }
}
