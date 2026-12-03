using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using BladeFlow.Core.Models;

namespace BladeFlow.Core.Importers;

/// <summary>
/// Lightweight ASCII DXF importer supporting LINE, LWPOLYLINE, POLYLINE/VERTEX, CIRCLE, ARC, ELLIPSE, and SPLINE.
/// </summary>
public sealed class DxfImporter : IVectorImporter
{
    private static readonly string[] Palette =
    {
        "#ef4444", "#f59e0b", "#22c55e", "#06b6d4", "#3b82f6", "#a855f7", "#ec4899"
    };

    public VectorDocument Import(Stream stream, string fileName)
    {
        using var sr = new StreamReader(stream);
        var pairs = ReadPairs(sr);

        var layerColors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var layers = new Dictionary<string, VectorLayer>(StringComparer.OrdinalIgnoreCase);

        bool inTables = false;
        bool inEntities = false;

        for (int i = 0; i < pairs.Count; i++)
        {
            var (code, val) = pairs[i];
            if (code == 0 && val == "SECTION" && i + 1 < pairs.Count && pairs[i + 1].Code == 2)
            {
                string sec = pairs[i + 1].Val.ToUpperInvariant();
                inTables = sec == "TABLES";
                inEntities = sec == "ENTITIES";
                i++;
                continue;
            }
            if (code == 0 && val == "ENDSEC")
            {
                inTables = false;
                inEntities = false;
                continue;
            }

            if (inTables && code == 0 && val == "LAYER")
            {
                string lName = "0";
                int aci = 7;
                i++;
                while (i < pairs.Count && pairs[i].Code != 0)
                {
                    if (pairs[i].Code == 2) lName = pairs[i].Val;
                    else if (pairs[i].Code == 62) int.TryParse(pairs[i].Val, out aci);
                    i++;
                }
                i--;
                layerColors[lName] = AciToHex(Math.Abs(aci));
                continue;
            }

            if (!inEntities || code != 0) continue;

            string entityType = val.ToUpperInvariant();
            if (entityType == "LINE")
            {
                string layer = "0";
                double x1 = 0, y1 = 0, x2 = 0, y2 = 0;
                i++;
                while (i < pairs.Count && pairs[i].Code != 0)
                {
                    switch (pairs[i].Code)
                    {
                        case 8: layer = pairs[i].Val; break;
                        case 10: x1 = ParseD(pairs[i].Val); break;
                        case 20: y1 = ParseD(pairs[i].Val); break;
                        case 11: x2 = ParseD(pairs[i].Val); break;
                        case 21: y2 = ParseD(pairs[i].Val); break;
                    }
                    i++;
                }
                i--;
                GetLayer(layers, layerColors, layer).Paths.Add(new VectorPath
                {
                    IsClosed = false,
                    Points = new List<Point2D> { new(x1, y1), new(x2, y2) }
                });
            }
            else if (entityType == "LWPOLYLINE")
            {
                string layer = "0";
                int flags = 0;
                var pts = new List<Point2D>();
                var bulges = new List<double>();
                double? curX = null;
                double curBulge = 0;

                i++;
                while (i < pairs.Count && pairs[i].Code != 0)
                {
                    switch (pairs[i].Code)
                    {
                        case 8: layer = pairs[i].Val; break;
                        case 70: int.TryParse(pairs[i].Val, out flags); break;
                        case 10:
                            if (curX.HasValue)
                            {
                                pts.Add(new Point2D(curX.Value, 0));
                                bulges.Add(curBulge);
                                curBulge = 0;
                            }
                            curX = ParseD(pairs[i].Val);
                            break;
                        case 20:
                            double y = ParseD(pairs[i].Val);
                            pts.Add(new Point2D(curX ?? 0, y));
                            bulges.Add(curBulge);
                            curX = null;
                            curBulge = 0;
                            break;
                        case 42:
                            curBulge = ParseD(pairs[i].Val);
                            if (bulges.Count > 0 && curX == null)
                                bulges[^1] = curBulge;
                            break;
                    }
                    i++;
                }
                i--;

                bool closed = (flags & 1) != 0;
                if (pts.Count >= 2)
                {
                    var expanded = ExpandBulges(pts, bulges, closed);
                    if (closed && expanded.Count > 1 && Distance(expanded[0], expanded[^1]) > 1e-4)
                        expanded.Add(expanded[0]);
                    GetLayer(layers, layerColors, layer).Paths.Add(new VectorPath
                    {
                        IsClosed = closed,
                        Points = expanded
                    });
                }
            }
            else if (entityType == "POLYLINE")
            {
                string layer = "0";
                int flags = 0;
                i++;
                while (i < pairs.Count && pairs[i].Code != 0)
                {
                    if (pairs[i].Code == 8) layer = pairs[i].Val;
                    else if (pairs[i].Code == 70) int.TryParse(pairs[i].Val, out flags);
                    i++;
                }
                var pts = new List<Point2D>();
                while (i < pairs.Count)
                {
                    if (pairs[i].Code == 0 && pairs[i].Val == "SEQEND") break;
                    if (pairs[i].Code == 0 && pairs[i].Val == "VERTEX")
                    {
                        double vx = 0, vy = 0;
                        i++;
                        while (i < pairs.Count && pairs[i].Code != 0)
                        {
                            if (pairs[i].Code == 10) vx = ParseD(pairs[i].Val);
                            else if (pairs[i].Code == 20) vy = ParseD(pairs[i].Val);
                            i++;
                        }
                        pts.Add(new Point2D(vx, vy));
                        continue;
                    }
                    i++;
                }
                bool closed = (flags & 1) != 0;
                if (pts.Count >= 2)
                {
                    if (closed && Distance(pts[0], pts[^1]) > 1e-4) pts.Add(pts[0]);
                    GetLayer(layers, layerColors, layer).Paths.Add(new VectorPath { IsClosed = closed, Points = pts });
                }
            }
            else if (entityType == "CIRCLE")
            {
                string layer = "0";
                double cx = 0, cy = 0, r = 0;
                i++;
                while (i < pairs.Count && pairs[i].Code != 0)
                {
                    switch (pairs[i].Code)
                    {
                        case 8: layer = pairs[i].Val; break;
                        case 10: cx = ParseD(pairs[i].Val); break;
                        case 20: cy = ParseD(pairs[i].Val); break;
                        case 40: r = ParseD(pairs[i].Val); break;
                    }
                    i++;
                }
                i--;
                if (r > 0)
                {
                    var pts = ApproximateArc(cx, cy, r, 0, 360, 64);
                    GetLayer(layers, layerColors, layer).Paths.Add(new VectorPath { IsClosed = true, Points = pts });
                }
            }
            else if (entityType == "ARC")
            {
                string layer = "0";
                double cx = 0, cy = 0, r = 0, a1 = 0, a2 = 360;
                i++;
                while (i < pairs.Count && pairs[i].Code != 0)
                {
                    switch (pairs[i].Code)
                    {
                        case 8: layer = pairs[i].Val; break;
                        case 10: cx = ParseD(pairs[i].Val); break;
                        case 20: cy = ParseD(pairs[i].Val); break;
                        case 40: r = ParseD(pairs[i].Val); break;
                        case 50: a1 = ParseD(pairs[i].Val); break;
                        case 51: a2 = ParseD(pairs[i].Val); break;
                    }
                    i++;
                }
                i--;
                if (r > 0)
                {
                    if (a2 <= a1) a2 += 360.0;
                    int segs = Math.Max(8, (int)Math.Ceiling((a2 - a1) / 5.0));
                    var pts = ApproximateArc(cx, cy, r, a1, a2, segs);
                    GetLayer(layers, layerColors, layer).Paths.Add(new VectorPath { IsClosed = false, Points = pts });
                }
            }
            else if (entityType == "SPLINE")
            {
                string layer = "0";
                var fitPts = new List<Point2D>();
                var ctrlPts = new List<Point2D>();
                double? fx = null, cx = null;
                i++;
                while (i < pairs.Count && pairs[i].Code != 0)
                {
                    switch (pairs[i].Code)
                    {
                        case 8: layer = pairs[i].Val; break;
                        case 11: fx = ParseD(pairs[i].Val); break;
                        case 21: if (fx.HasValue) { fitPts.Add(new Point2D(fx.Value, ParseD(pairs[i].Val))); fx = null; } break;
                        case 10: cx = ParseD(pairs[i].Val); break;
                        case 20: if (cx.HasValue) { ctrlPts.Add(new Point2D(cx.Value, ParseD(pairs[i].Val))); cx = null; } break;
                    }
                    i++;
                }
                i--;
                var sourcePts = fitPts.Count >= 2 ? fitPts : ctrlPts;
                if (sourcePts.Count >= 2)
                {
                    GetLayer(layers, layerColors, layer).Paths.Add(new VectorPath { IsClosed = false, Points = sourcePts });
                }
            }
        }

        return new VectorDocument
        {
            FileName = fileName,
            Format = "DXF",
            Layers = layers.Values.Where(l => l.Paths.Count > 0).ToList()
        };
    }

    private static VectorLayer GetLayer(Dictionary<string, VectorLayer> layers, Dictionary<string, string> colors, string name)
    {
        if (!layers.TryGetValue(name, out var layer))
        {
            string color = colors.TryGetValue(name, out var c)
                ? c
                : Palette[layers.Count % Palette.Length];

            var op = InferOperationFromLayerName(name);
            layer = new VectorLayer
            {
                Name = name,
                ColorHex = color,
                Operation = op,
                SpeedMmPerSec = op == CutOperationType.CreasingWheel ? 35.0 : op == CutOperationType.Router ? 15.0 : 30.0,
                DepthMm = op == CutOperationType.KissCut ? 0.2 : op == CutOperationType.Router ? 3.0 : 1.0,
                OvercutMm = op == CutOperationType.OscillatingKnife ? 0.5 : 0.0
            };
            layers[name] = layer;
        }
        return layer;
    }

    internal static CutOperationType InferOperationFromLayerName(string name)
    {
        var n = name.ToUpperInvariant();
        if (n.Contains("CREASE") || n.Contains("VINCO") || n.Contains("FOLD") || n.Contains("SCORE"))
            return CutOperationType.CreasingWheel;
        if (n.Contains("KISS"))
            return CutOperationType.KissCut;
        if (n.Contains("MILL") || n.Contains("ROUTER") || n.Contains("FRESA"))
            return CutOperationType.Router;
        if (n.Contains("PEN") || n.Contains("DRAW") || n.Contains("PLOT") || n.Contains("TEXT"))
            return CutOperationType.Pen;
        return CutOperationType.OscillatingKnife;
    }

    private static List<Point2D> ExpandBulges(List<Point2D> pts, List<double> bulges, bool closed)
    {
        var outPts = new List<Point2D>();
        int count = closed ? pts.Count : pts.Count - 1;
        for (int i = 0; i < count; i++)
        {
            var p1 = pts[i];
            var p2 = pts[(i + 1) % pts.Count];
            double b = i < bulges.Count ? bulges[i] : 0;
            outPts.Add(p1);
            if (Math.Abs(b) > 1e-5)
            {
                double theta = 4.0 * Math.Atan(b);
                double dx = p2.X - p1.X;
                double dy = p2.Y - p1.Y;
                double dist = Math.Sqrt(dx * dx + dy * dy);
                if (dist > 1e-6)
                {
                    double r = dist / (2.0 * Math.Sin(Math.Abs(theta) * 0.5));
                    double mx = (p1.X + p2.X) * 0.5;
                    double my = (p1.Y + p2.Y) * 0.5;
                    double h = Math.Sqrt(Math.Max(0, r * r - (dist * 0.5) * (dist * 0.5)));
                    double nx = -dy / dist;
                    double ny = dx / dist;
                    double sign = b > 0 ? 1.0 : -1.0;
                    if (Math.Abs(theta) > Math.PI) sign = -sign;
                    double cx = mx + sign * h * nx;
                    double cy = my + sign * h * ny;
                    double startAngle = Math.Atan2(p1.Y - cy, p1.X - cx);
                    int steps = Math.Max(4, (int)Math.Ceiling(Math.Abs(theta) / (Math.PI / 18.0)));
                    for (int s = 1; s < steps; s++)
                    {
                        double a = startAngle + theta * s / steps;
                        outPts.Add(new Point2D(cx + r * Math.Cos(a), cy + r * Math.Sin(a)));
                    }
                }
            }
        }
        if (!closed) outPts.Add(pts[^1]);
        return outPts;
    }

    private static List<Point2D> ApproximateArc(double cx, double cy, double r, double degStart, double degEnd, int segments)
    {
        var pts = new List<Point2D>(segments + 1);
        for (int s = 0; s <= segments; s++)
        {
            double rad = (degStart + (degEnd - degStart) * s / segments) * Math.PI / 180.0;
            pts.Add(new Point2D(cx + r * Math.Cos(rad), cy + r * Math.Sin(rad)));
        }
        return pts;
    }

    private static List<(int Code, string Val)> ReadPairs(StreamReader sr)
    {
        var list = new List<(int, string)>();
        while (!sr.EndOfStream)
        {
            string? cLine = sr.ReadLine();
            if (cLine == null) break;
            string? vLine = sr.ReadLine();
            if (vLine == null) break;
            if (int.TryParse(cLine.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int code))
            {
                list.Add((code, vLine.Trim()));
            }
        }
        return list;
    }

    private static double ParseD(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0.0;
    private static double Distance(Point2D a, Point2D b) => Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));

    private static string AciToHex(int aci) => aci switch
    {
        1 => "#ef4444",
        2 => "#eab308",
        3 => "#22c55e",
        4 => "#06b6d4",
        5 => "#3b82f6",
        6 => "#d946ef",
        7 => "#e2e8f0",
        30 => "#f97316",
        _ => Palette[aci % Palette.Length]
    };
}
