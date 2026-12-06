using System;
using System.Collections.Generic;
using System.Linq;

namespace BladeFlow.Core.Models;

public enum CutOperationType
{
    OscillatingKnife,
    CreasingWheel,
    KissCut,
    Router,
    Pen,
    Ignore
}

public enum CutOffsetMode
{
    Middle,
    Outer,
    Inner,
    Automatic
}

public readonly record struct Point2D(double X, double Y);

public sealed class VectorPath
{
    public List<Point2D> Points { get; set; } = new();
    public bool IsClosed { get; set; }
}

public sealed class VectorLayer
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "Default";
    public string ColorHex { get; set; } = "#38bdf8";
    public CutOperationType Operation { get; set; } = CutOperationType.OscillatingKnife;
    public int? ToolCode { get; set; }
    public int HeadIndex { get; set; } = 0;
    public double SpeedMmPerSec { get; set; } = 30.0;
    public double DepthMm { get; set; } = 1.0;
    public double MaterialThicknessMm { get; set; } = 0.0;
    public bool CutThrough { get; set; } = true;
    public double AdditionalDepthMm { get; set; } = 0.0;
    public double SafetyHeightMm { get; set; } = 5.0;
    public int Passes { get; set; } = 1;
    public double StepDepthMm { get; set; } = 0.0;
    public bool LastPassEnabled { get; set; } = false;
    public double LastPassDepthMm { get; set; } = 0.0;
    public double OvercutMm { get; set; } = 0.5;
    public bool ReverseDirection { get; set; } = false;
    public CutOffsetMode OffsetMode { get; set; } = CutOffsetMode.Middle;
    public double ToolDiameterMm { get; set; } = 0.0;
    public bool Visible { get; set; } = true;
    public int Order { get; set; }
    public List<VectorPath> Paths { get; set; } = new();
}

public sealed class RegistrationMark
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..6];
    public double X { get; set; }
    public double Y { get; set; }
    public double RadiusMm { get; set; } = 3.0;
    public bool Detected { get; set; }
    public double MeasuredX { get; set; }
    public double MeasuredY { get; set; }
}

public readonly record struct BoundingBox(double MinX, double MinY, double MaxX, double MaxY)
{
    public double Width => MaxX - MinX;
    public double Height => MaxY - MinY;
}

public sealed class VectorDocument
{
    public string FileName { get; set; } = string.Empty;
    public string Format { get; set; } = string.Empty;
    public List<VectorLayer> Layers { get; set; } = new();
    public List<RegistrationMark> RegistrationMarks { get; set; } = new();

    public BoundingBox ComputeBounds()
    {
        double minX = double.PositiveInfinity;
        double minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double maxY = double.NegativeInfinity;
        bool any = false;

        foreach (var layer in Layers)
        {
            foreach (var path in layer.Paths)
            {
                foreach (var pt in path.Points)
                {
                    any = true;
                    if (pt.X < minX) minX = pt.X;
                    if (pt.Y < minY) minY = pt.Y;
                    if (pt.X > maxX) maxX = pt.X;
                    if (pt.Y > maxY) maxY = pt.Y;
                }
            }
        }

        return any
            ? new BoundingBox(minX, minY, maxX, maxY)
            : new BoundingBox(0, 0, 0, 0);
    }

    public void Translate(double dx, double dy)
    {
        foreach (var layer in Layers)
        {
            foreach (var path in layer.Paths)
            {
                for (int i = 0; i < path.Points.Count; i++)
                {
                    var p = path.Points[i];
                    path.Points[i] = new Point2D(p.X + dx, p.Y + dy);
                }
            }
        }
        foreach (var mark in RegistrationMarks)
        {
            mark.X += dx;
            mark.Y += dy;
        }
    }

    public void Rotate90Clockwise()
    {
        var bounds = ComputeBounds();
        double cx = (bounds.MinX + bounds.MaxX) * 0.5;
        double cy = (bounds.MinY + bounds.MaxY) * 0.5;

        foreach (var layer in Layers)
        {
            foreach (var path in layer.Paths)
            {
                for (int i = 0; i < path.Points.Count; i++)
                {
                    var p = path.Points[i];
                    double rx = p.X - cx;
                    double ry = p.Y - cy;
                    path.Points[i] = new Point2D(cx + ry, cy - rx);
                }
            }
        }
        foreach (var mark in RegistrationMarks)
        {
            double rx = mark.X - cx;
            double ry = mark.Y - cy;
            mark.X = cx + ry;
            mark.Y = cy - rx;
        }
    }

    public void Mirror(bool horizontal, bool vertical)
    {
        var bounds = ComputeBounds();
        double cx = (bounds.MinX + bounds.MaxX) * 0.5;
        double cy = (bounds.MinY + bounds.MaxY) * 0.5;

        foreach (var layer in Layers)
        {
            foreach (var path in layer.Paths)
            {
                for (int i = 0; i < path.Points.Count; i++)
                {
                    var p = path.Points[i];
                    double nx = horizontal ? (2 * cx - p.X) : p.X;
                    double ny = vertical ? (2 * cy - p.Y) : p.Y;
                    path.Points[i] = new Point2D(nx, ny);
                }
            }
        }
        foreach (var mark in RegistrationMarks)
        {
            if (horizontal) mark.X = 2 * cx - mark.X;
            if (vertical) mark.Y = 2 * cy - mark.Y;
        }
    }

    public void AlignToOrigin(double originX = 0.0, double originY = 0.0)
    {
        var bounds = ComputeBounds();
        if (bounds.Width == 0 && bounds.Height == 0 && !Layers.Any(l => l.Paths.Count > 0))
            return;
        Translate(originX - bounds.MinX, originY - bounds.MinY);
    }

    public void CreateArray(int cols, int rows, double gapX, double gapY)
    {
        if (cols <= 1 && rows <= 1) return;
        cols = Math.Max(1, cols);
        rows = Math.Max(1, rows);
        var bounds = ComputeBounds();
        double stepX = bounds.Width + gapX;
        double stepY = bounds.Height + gapY;

        foreach (var layer in Layers)
        {
            var originalPaths = layer.Paths.ToList();
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    if (r == 0 && c == 0) continue;
                    double dx = c * stepX;
                    double dy = r * stepY;
                    foreach (var src in originalPaths)
                    {
                        var clone = new VectorPath
                        {
                            IsClosed = src.IsClosed,
                            Points = src.Points.Select(p => new Point2D(p.X + dx, p.Y + dy)).ToList()
                        };
                        layer.Paths.Add(clone);
                    }
                }
            }
        }
    }
}
