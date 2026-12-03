using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using BladeFlow.Core.Models;

namespace BladeFlow.Core.Importers;

/// <summary>
/// HPGL / PLT importer (standard 40 units per millimeter). Separates layers by SP pen number.
/// </summary>
public sealed class PltImporter : IVectorImporter
{
    private const double UnitsPerMm = 40.0;
    private static readonly string[] PenColors = { "#ef4444", "#22c55e", "#3b82f6", "#f59e0b", "#a855f7", "#06b6d4" };

    public VectorDocument Import(Stream stream, string fileName)
    {
        using var sr = new StreamReader(stream);
        string text = sr.ReadToEnd();

        var layers = new Dictionary<int, VectorLayer>();
        int currentPen = 1;
        bool penDown = false;
        bool relative = false;
        double curX = 0, curY = 0;
        VectorPath? activePath = null;

        foreach (Match cmdMatch in Regex.Matches(text, @"([A-Za-z]{2})([^;]*);?", RegexOptions.Multiline))
        {
            string cmd = cmdMatch.Groups[1].Value.ToUpperInvariant();
            string argsStr = cmdMatch.Groups[2].Value.Trim();

            switch (cmd)
            {
                case "IN":
                    penDown = false;
                    relative = false;
                    curX = 0; curY = 0;
                    activePath = null;
                    break;
                case "PA":
                    relative = false;
                    MoveCoords(argsStr, false, ref curX, ref curY, penDown, currentPen, layers, ref activePath);
                    break;
                case "PR":
                    relative = true;
                    MoveCoords(argsStr, true, ref curX, ref curY, penDown, currentPen, layers, ref activePath);
                    break;
                case "PU":
                    penDown = false;
                    activePath = null;
                    if (!string.IsNullOrEmpty(argsStr))
                        MoveCoords(argsStr, relative, ref curX, ref curY, false, currentPen, layers, ref activePath);
                    break;
                case "PD":
                    penDown = true;
                    if (activePath == null)
                    {
                        activePath = new VectorPath { Points = new List<Point2D> { new(curX, curY) } };
                        GetPenLayer(layers, currentPen).Paths.Add(activePath);
                    }
                    if (!string.IsNullOrEmpty(argsStr))
                        MoveCoords(argsStr, relative, ref curX, ref curY, true, currentPen, layers, ref activePath);
                    break;
                case "SP":
                    activePath = null;
                    if (int.TryParse(argsStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int p) && p > 0)
                        currentPen = p;
                    break;
                case "CI":
                    var nums = ParseNumbers(argsStr);
                    if (nums.Count >= 1 && nums[0] > 0)
                    {
                        double r = nums[0] / UnitsPerMm;
                        var pts = new List<Point2D>();
                        for (int i = 0; i <= 48; i++)
                        {
                            double a = 2.0 * Math.PI * i / 48.0;
                            pts.Add(new Point2D(curX + r * Math.Cos(a), curY + r * Math.Sin(a)));
                        }
                        GetPenLayer(layers, currentPen).Paths.Add(new VectorPath { IsClosed = true, Points = pts });
                        activePath = null;
                    }
                    break;
            }
        }

        // Clean single-point artifacts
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
            Format = "PLT",
            Layers = layers.OrderBy(k => k.Key).Select(k => k.Value).Where(l => l.Paths.Count > 0).ToList()
        };
    }

    private static void MoveCoords(
        string args,
        bool relative,
        ref double curX,
        ref double curY,
        bool penDown,
        int pen,
        Dictionary<int, VectorLayer> layers,
        ref VectorPath? activePath)
    {
        var nums = ParseNumbers(args);
        for (int i = 0; i + 1 < nums.Count; i += 2)
        {
            double nx = nums[i] / UnitsPerMm;
            double ny = nums[i + 1] / UnitsPerMm;
            if (relative) { curX += nx; curY += ny; }
            else { curX = nx; curY = ny; }

            if (penDown)
            {
                if (activePath == null)
                {
                    activePath = new VectorPath();
                    GetPenLayer(layers, pen).Paths.Add(activePath);
                }
                activePath.Points.Add(new Point2D(curX, curY));
            }
        }
    }

    private static VectorLayer GetPenLayer(Dictionary<int, VectorLayer> layers, int pen)
    {
        if (!layers.TryGetValue(pen, out var layer))
        {
            var op = pen == 2 ? CutOperationType.CreasingWheel
                : pen == 3 ? CutOperationType.KissCut
                : CutOperationType.OscillatingKnife;
            layer = new VectorLayer
            {
                Name = $"Pen {pen}",
                ColorHex = PenColors[(pen - 1) % PenColors.Length],
                Operation = op,
                SpeedMmPerSec = 30.0,
                DepthMm = 1.0,
                OvercutMm = op == CutOperationType.OscillatingKnife ? 0.5 : 0.0
            };
            layers[pen] = layer;
        }
        return layer;
    }

    private static List<double> ParseNumbers(string s)
    {
        var list = new List<double>();
        foreach (Match m in Regex.Matches(s, @"[-+]?\d*\.?\d+"))
        {
            if (double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                list.Add(v);
        }
        return list;
    }
}
