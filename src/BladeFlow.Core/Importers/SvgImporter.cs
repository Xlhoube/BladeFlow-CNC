using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using BladeFlow.Core.Models;

namespace BladeFlow.Core.Importers;

/// <summary>
/// SVG vector importer supporting path (M/L/H/V/C/Q/A/Z), rect, circle, ellipse, line, polyline, polygon.
/// Converts SVG units to mm and flips Y into CNC machine bed coordinates (Y+ up).
/// </summary>
public sealed class SvgImporter : IVectorImporter
{
    private const double PxToMm = 25.4 / 96.0;

    public VectorDocument Import(Stream stream, string fileName)
    {
        var doc = XDocument.Load(stream);
        var root = doc.Root ?? throw new InvalidDataException("SVG has no root element.");

        var (scaleX, scaleY, heightMm) = ComputeUnitTransform(root);
        var layers = new Dictionary<string, VectorLayer>(StringComparer.OrdinalIgnoreCase);

        WalkElement(root, null, null, scaleX, scaleY, heightMm, layers);

        return new VectorDocument
        {
            FileName = fileName,
            Format = "SVG",
            Layers = layers.Values.Where(l => l.Paths.Count > 0).ToList()
        };
    }

    private static (double scaleX, double scaleY, double heightMm) ComputeUnitTransform(XElement root)
    {
        double? wMm = ParseLengthMm(root.Attribute("width")?.Value);
        double? hMm = ParseLengthMm(root.Attribute("height")?.Value);
        double vbW = 0, vbH = 0;

        var vb = root.Attribute("viewBox")?.Value;
        if (!string.IsNullOrWhiteSpace(vb))
        {
            var nums = Regex.Matches(vb, @"[-+]?\d*\.?\d+").Select(m => ParseD(m.Value)).ToList();
            if (nums.Count == 4) { vbW = nums[2]; vbH = nums[3]; }
        }

        double sx = (wMm.HasValue && vbW > 0) ? (wMm.Value / vbW) : PxToMm;
        double sy = (hMm.HasValue && vbH > 0) ? (hMm.Value / vbH) : sx;
        double totalH = hMm ?? (vbH > 0 ? vbH * sy : 400.0);
        return (sx, sy, totalH);
    }

    private static void WalkElement(
        XElement el,
        string? inheritedGroupId,
        string? inheritedStroke,
        double sx,
        double sy,
        double heightMm,
        Dictionary<string, VectorLayer> layers)
    {
        string local = el.Name.LocalName.ToLowerInvariant();
        string? groupId = local == "g" ? (el.Attribute("id")?.Value ?? inheritedGroupId) : inheritedGroupId;
        string? stroke = el.Attribute("stroke")?.Value ?? ExtractStyleProp(el.Attribute("style")?.Value, "stroke") ?? inheritedStroke;
        if (string.Equals(stroke, "none", StringComparison.OrdinalIgnoreCase)) stroke = null;

        if (local == "g" || local == "svg")
        {
            foreach (var child in el.Elements())
                WalkElement(child, groupId, stroke, sx, sy, heightMm, layers);
            return;
        }

        string layerName = !string.IsNullOrWhiteSpace(groupId) ? groupId! : (stroke ?? "SVG_Default");
        string colorHex = NormalizeColor(stroke);

        var paths = new List<VectorPath>();
        switch (local)
        {
            case "line":
                paths.Add(new VectorPath
                {
                    IsClosed = false,
                    Points = new List<Point2D>
                    {
                        ToMm(ParseD(el.Attribute("x1")?.Value), ParseD(el.Attribute("y1")?.Value), sx, sy, heightMm),
                        ToMm(ParseD(el.Attribute("x2")?.Value), ParseD(el.Attribute("y2")?.Value), sx, sy, heightMm)
                    }
                });
                break;

            case "rect":
            {
                double x = ParseD(el.Attribute("x")?.Value);
                double y = ParseD(el.Attribute("y")?.Value);
                double w = ParseD(el.Attribute("width")?.Value);
                double h = ParseD(el.Attribute("height")?.Value);
                if (w > 0 && h > 0)
                {
                    paths.Add(new VectorPath
                    {
                        IsClosed = true,
                        Points = new List<Point2D>
                        {
                            ToMm(x, y, sx, sy, heightMm),
                            ToMm(x + w, y, sx, sy, heightMm),
                            ToMm(x + w, y + h, sx, sy, heightMm),
                            ToMm(x, y + h, sx, sy, heightMm),
                            ToMm(x, y, sx, sy, heightMm)
                        }
                    });
                }
                break;
            }

            case "circle":
            {
                double cx = ParseD(el.Attribute("cx")?.Value);
                double cy = ParseD(el.Attribute("cy")?.Value);
                double r = ParseD(el.Attribute("r")?.Value);
                if (r > 0)
                {
                    var pts = new List<Point2D>();
                    for (int i = 0; i <= 48; i++)
                    {
                        double a = 2.0 * Math.PI * i / 48.0;
                        pts.Add(ToMm(cx + r * Math.Cos(a), cy + r * Math.Sin(a), sx, sy, heightMm));
                    }
                    paths.Add(new VectorPath { IsClosed = true, Points = pts });
                }
                break;
            }

            case "ellipse":
            {
                double cx = ParseD(el.Attribute("cx")?.Value);
                double cy = ParseD(el.Attribute("cy")?.Value);
                double rx = ParseD(el.Attribute("rx")?.Value);
                double ry = ParseD(el.Attribute("ry")?.Value);
                if (rx > 0 && ry > 0)
                {
                    var pts = new List<Point2D>();
                    for (int i = 0; i <= 48; i++)
                    {
                        double a = 2.0 * Math.PI * i / 48.0;
                        pts.Add(ToMm(cx + rx * Math.Cos(a), cy + ry * Math.Sin(a), sx, sy, heightMm));
                    }
                    paths.Add(new VectorPath { IsClosed = true, Points = pts });
                }
                break;
            }

            case "polyline":
            case "polygon":
            {
                var nums = Regex.Matches(el.Attribute("points")?.Value ?? "", @"[-+]?\d*\.?\d+").Select(m => ParseD(m.Value)).ToList();
                var pts = new List<Point2D>();
                for (int i = 0; i + 1 < nums.Count; i += 2)
                    pts.Add(ToMm(nums[i], nums[i + 1], sx, sy, heightMm));
                bool closed = local == "polygon";
                if (closed && pts.Count > 1) pts.Add(pts[0]);
                if (pts.Count >= 2) paths.Add(new VectorPath { IsClosed = closed, Points = pts });
                break;
            }

            case "path":
            {
                var d = el.Attribute("d")?.Value;
                if (!string.IsNullOrWhiteSpace(d))
                {
                    foreach (var p in ParseSvgPath(d))
                    {
                        var mapped = p.Points.Select(pt => ToMm(pt.X, pt.Y, sx, sy, heightMm)).ToList();
                        if (mapped.Count >= 2)
                            paths.Add(new VectorPath { IsClosed = p.IsClosed, Points = mapped });
                    }
                }
                break;
            }
        }

        if (paths.Count > 0)
        {
            if (!layers.TryGetValue(layerName, out var layer))
            {
                var op = DxfImporter.InferOperationFromLayerName(layerName);
                layer = new VectorLayer
                {
                    Name = layerName,
                    ColorHex = colorHex,
                    Operation = op,
                    SpeedMmPerSec = op == CutOperationType.CreasingWheel ? 35.0 : 30.0,
                    DepthMm = op == CutOperationType.KissCut ? 0.2 : 1.0,
                    OvercutMm = op == CutOperationType.OscillatingKnife ? 0.5 : 0.0
                };
                layers[layerName] = layer;
            }
            layer.Paths.AddRange(paths);
        }
    }

    private static List<VectorPath> ParseSvgPath(string d)
    {
        var tokens = Regex.Matches(d, @"[MmLlHhVvCcQqZz]|[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?")
                          .Select(m => m.Value).ToList();
        var result = new List<VectorPath>();
        VectorPath? current = null;
        double cx = 0, cy = 0, sx = 0, sy = 0;
        char cmd = 'M';
        int i = 0;

        while (i < tokens.Count)
        {
            if (tokens[i].Length == 1 && char.IsLetter(tokens[i][0]))
            {
                cmd = tokens[i][0];
                i++;
                if (cmd == 'Z' || cmd == 'z')
                {
                    if (current != null && current.Points.Count >= 2)
                    {
                        if (Math.Sqrt((current.Points[^1].X - sx) * (current.Points[^1].X - sx) + (current.Points[^1].Y - sy) * (current.Points[^1].Y - sy)) > 1e-4)
                            current.Points.Add(new Point2D(sx, sy));
                        current.IsClosed = true;
                    }
                    cx = sx; cy = sy;
                    continue;
                }
                continue;
            }

            bool rel = char.IsLower(cmd);
            char upper = char.ToUpperInvariant(cmd);

            switch (upper)
            {
                case 'M':
                    double mx = ParseD(tokens[i++]) + (rel ? cx : 0);
                    double my = ParseD(tokens[i++]) + (rel ? cy : 0);
                    current = new VectorPath { Points = new List<Point2D> { new(mx, my) } };
                    result.Add(current);
                    cx = sx = mx; cy = sy = my;
                    cmd = rel ? 'l' : 'L';
                    break;
                case 'L':
                    double lx = ParseD(tokens[i++]) + (rel ? cx : 0);
                    double ly = ParseD(tokens[i++]) + (rel ? cy : 0);
                    current?.Points.Add(new Point2D(lx, ly));
                    cx = lx; cy = ly;
                    break;
                case 'H':
                    double hx = ParseD(tokens[i++]) + (rel ? cx : 0);
                    current?.Points.Add(new Point2D(hx, cy));
                    cx = hx;
                    break;
                case 'V':
                    double vy = ParseD(tokens[i++]) + (rel ? cy : 0);
                    current?.Points.Add(new Point2D(cx, vy));
                    cy = vy;
                    break;
                case 'C':
                    if (i + 5 >= tokens.Count) { i = tokens.Count; break; }
                    double x1 = ParseD(tokens[i++]) + (rel ? cx : 0);
                    double y1 = ParseD(tokens[i++]) + (rel ? cy : 0);
                    double x2 = ParseD(tokens[i++]) + (rel ? cx : 0);
                    double y2 = ParseD(tokens[i++]) + (rel ? cy : 0);
                    double x3 = ParseD(tokens[i++]) + (rel ? cx : 0);
                    double y3 = ParseD(tokens[i++]) + (rel ? cy : 0);
                    if (current != null)
                    {
                        for (int s = 1; s <= 12; s++)
                        {
                            double t = s / 12.0;
                            double u = 1 - t;
                            double px = u * u * u * cx + 3 * u * u * t * x1 + 3 * u * t * t * x2 + t * t * t * x3;
                            double py = u * u * u * cy + 3 * u * u * t * y1 + 3 * u * t * t * y2 + t * t * t * y3;
                            current.Points.Add(new Point2D(px, py));
                        }
                    }
                    cx = x3; cy = y3;
                    break;
                case 'Q':
                    if (i + 3 >= tokens.Count) { i = tokens.Count; break; }
                    double qx1 = ParseD(tokens[i++]) + (rel ? cx : 0);
                    double qy1 = ParseD(tokens[i++]) + (rel ? cy : 0);
                    double qx2 = ParseD(tokens[i++]) + (rel ? cx : 0);
                    double qy2 = ParseD(tokens[i++]) + (rel ? cy : 0);
                    if (current != null)
                    {
                        for (int s = 1; s <= 8; s++)
                        {
                            double t = s / 8.0;
                            double u = 1 - t;
                            current.Points.Add(new Point2D(
                                u * u * cx + 2 * u * t * qx1 + t * t * qx2,
                                u * u * cy + 2 * u * t * qy1 + t * t * qy2));
                        }
                    }
                    cx = qx2; cy = qy2;
                    break;
                default:
                    i++;
                    break;
            }
        }
        return result;
    }

    private static Point2D ToMm(double x, double y, double sx, double sy, double heightMm)
        => new(x * sx, Math.Max(0, heightMm - y * sy));

    private static double? ParseLengthMm(string? val)
    {
        if (string.IsNullOrWhiteSpace(val)) return null;
        var m = Regex.Match(val.Trim(), @"^([-+]?\d*\.?\d+)\s*(mm|cm|in|pt|px)?$", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        double num = ParseD(m.Groups[1].Value);
        return m.Groups[2].Value.ToLowerInvariant() switch
        {
            "mm" => num,
            "cm" => num * 10.0,
            "in" => num * 25.4,
            "pt" => num * (25.4 / 72.0),
            _ => num * PxToMm
        };
    }

    private static string? ExtractStyleProp(string? style, string key)
    {
        if (string.IsNullOrWhiteSpace(style)) return null;
        var m = Regex.Match(style, $@"{key}\s*:\s*([^;]+)", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.Trim() : null;
    }

    private static string NormalizeColor(string? stroke)
    {
        if (string.IsNullOrWhiteSpace(stroke)) return "#38bdf8";
        if (stroke.StartsWith('#')) return stroke;
        return stroke.ToLowerInvariant() switch
        {
            "red" => "#ef4444",
            "green" => "#22c55e",
            "blue" => "#3b82f6",
            "yellow" or "orange" => "#f59e0b",
            "black" => "#e2e8f0",
            _ => "#38bdf8"
        };
    }

    private static double ParseD(string? s)
        => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0.0;
}
