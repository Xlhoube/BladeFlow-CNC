using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using BladeFlow.Core.Models;

namespace BladeFlow.Core.Importers;

/// <summary>
/// CNC G-Code importer supporting G0/G1/G2/G3, G20/G21, G90/G91, I/J arc centers, F feedrate, and T tool changes.
/// </summary>
public sealed class GCodeImporter : IVectorImporter
{
    public VectorDocument Import(Stream stream, string fileName)
    {
        using var sr = new StreamReader(stream);
        var layers = new Dictionary<int, VectorLayer>();
        int currentTool = 1;
        int motionMode = 0; // 0=rapid, 1=linear, 2=CW arc, 3=CCW arc
        bool absolute = true;
        double unitScale = 1.0; // mm default
        double x = 0, y = 0, z = 10.0;
        double feedMmPerSec = 25.0;
        VectorPath? activePath = null;

        while (!sr.EndOfStream)
        {
            var raw = sr.ReadLine();
            if (raw == null) break;
            var line = StripComments(raw).Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(line)) continue;

            var words = Regex.Matches(line, @"([A-Z])\s*([-+]?\d*\.?\d+)")
                             .Select(m => (Cmd: m.Groups[1].Value[0], Val: double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)))
                             .ToList();

            if (words.Count == 0) continue;

            double? nx = null, ny = null, nz = null, ni = null, nj = null;
            foreach (var (cmd, val) in words)
            {
                switch (cmd)
                {
                    case 'G':
                        int g = (int)Math.Round(val);
                        if (g is 0 or 1 or 2 or 3) motionMode = g;
                        else if (g == 20) unitScale = 25.4;
                        else if (g == 21) unitScale = 1.0;
                        else if (g == 90) absolute = true;
                        else if (g == 91) absolute = false;
                        break;
                    case 'T':
                        currentTool = Math.Max(1, (int)Math.Round(val));
                        activePath = null;
                        break;
                    case 'F':
                        feedMmPerSec = Math.Max(1.0, (val * unitScale) / 60.0);
                        break;
                    case 'X': nx = val * unitScale; break;
                    case 'Y': ny = val * unitScale; break;
                    case 'Z': nz = val * unitScale; break;
                    case 'I': ni = val * unitScale; break;
                    case 'J': nj = val * unitScale; break;
                }
            }

            double tx = nx.HasValue ? (absolute ? nx.Value : x + nx.Value) : x;
            double ty = ny.HasValue ? (absolute ? ny.Value : y + ny.Value) : y;
            double tz = nz.HasValue ? (absolute ? nz.Value : z + nz.Value) : z;

            bool movedXY = Math.Abs(tx - x) > 1e-5 || Math.Abs(ty - y) > 1e-5;
            if (motionMode == 0 || tz > 0.05)
            {
                activePath = null;
            }
            else if (movedXY)
            {
                var layer = GetToolLayer(layers, currentTool, feedMmPerSec, Math.Abs(tz));
                if (activePath == null)
                {
                    activePath = new VectorPath { Points = new List<Point2D> { new(x, y) } };
                    layer.Paths.Add(activePath);
                }

                if (motionMode == 1)
                {
                    activePath.Points.Add(new Point2D(tx, ty));
                }
                else if ((motionMode == 2 || motionMode == 3) && (ni.HasValue || nj.HasValue))
                {
                    double cx = x + (ni ?? 0);
                    double cy = y + (nj ?? 0);
                    double r = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                    if (r > 1e-4)
                    {
                        double a1 = Math.Atan2(y - cy, x - cx);
                        double a2 = Math.Atan2(ty - cy, tx - cx);
                        bool cw = motionMode == 2;
                        double sweep = a2 - a1;
                        if (cw && sweep >= -1e-6) sweep -= 2 * Math.PI;
                        if (!cw && sweep <= 1e-6) sweep += 2 * Math.PI;
                        int segs = Math.Max(8, (int)Math.Ceiling(Math.Abs(sweep) / (Math.PI / 18.0)));
                        for (int s = 1; s <= segs; s++)
                        {
                            double a = a1 + sweep * s / segs;
                            activePath.Points.Add(new Point2D(cx + r * Math.Cos(a), cy + r * Math.Sin(a)));
                        }
                    }
                }
            }

            x = tx; y = ty; z = tz;
        }

        foreach (var l in layers.Values)
        {
            l.Paths = l.Paths.Where(p => p.Points.Count >= 2).ToList();
            foreach (var p in l.Paths)
            {
                if (p.Points.Count >= 3 && Math.Sqrt((p.Points[0].X - p.Points[^1].X) * (p.Points[0].X - p.Points[^1].X) + (p.Points[0].Y - p.Points[^1].Y) * (p.Points[0].Y - p.Points[^1].Y)) < 0.05)
                    p.IsClosed = true;
            }
        }

        return new VectorDocument
        {
            FileName = fileName,
            Format = "G-Code",
            Layers = layers.OrderBy(k => k.Key).Select(k => k.Value).Where(l => l.Paths.Count > 0).ToList()
        };
    }

    private static VectorLayer GetToolLayer(Dictionary<int, VectorLayer> layers, int tool, double speed, double depth)
    {
        if (!layers.TryGetValue(tool, out var layer))
        {
            layer = new VectorLayer
            {
                Name = $"G-Code T{tool}",
                ColorHex = "#f59e0b",
                Operation = CutOperationType.Router,
                SpeedMmPerSec = Math.Round(speed, 1),
                DepthMm = Math.Max(0.5, Math.Round(depth, 2)),
                Passes = 1,
                OvercutMm = 0.0
            };
            layers[tool] = layer;
        }
        return layer;
    }

    private static string StripComments(string line)
    {
        line = Regex.Replace(line, @"\([^)]*\)", "");
        int semi = line.IndexOf(';');
        if (semi >= 0) line = line[..semi];
        return line;
    }
}
