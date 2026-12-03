using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BladeFlow.Core.Models;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics;
using UglyToad.PdfPig.Graphics.Colors;

namespace BladeFlow.Core.Importers;

/// <summary>
/// Extracts vector paths from PDF and PDF-compatible Adobe Illustrator (.ai) files using PdfPig.
/// Converts PDF points (72 pt/in) to millimeters and groups paths by stroke color.
/// </summary>
public sealed class PdfAiImporter : IVectorImporter
{
    private const double PtToMm = 25.4 / 72.0;

    public VectorDocument Import(Stream stream, string fileName)
    {
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        ms.Position = 0;

        using var pdf = PdfDocument.Open(ms);
        var layers = new Dictionary<string, VectorLayer>(StringComparer.OrdinalIgnoreCase);

        if (pdf.NumberOfPages > 0)
        {
            var page = pdf.GetPage(1);
            foreach (var pdfPath in page.ExperimentalAccess.Paths)
            {
                string colorHex = ColorToHex(pdfPath.StrokeColor ?? pdfPath.FillColor);
                if (!layers.TryGetValue(colorHex, out var layer))
                {
                    layer = new VectorLayer
                    {
                        Name = $"Vector {colorHex}",
                        ColorHex = colorHex,
                        Operation = CutOperationType.OscillatingKnife,
                        SpeedMmPerSec = 30.0,
                        DepthMm = 1.0,
                        OvercutMm = 0.5
                    };
                    layers[colorHex] = layer;
                }

                foreach (var sub in pdfPath)
                {
                    var pts = new List<Point2D>();
                    bool isClosed = false;
                    foreach (var cmd in sub.Commands)
                    {
                        switch (cmd)
                        {
                            case PdfSubpath.Move mv:
                                pts.Add(new Point2D(mv.Location.X * PtToMm, mv.Location.Y * PtToMm));
                                break;
                            case PdfSubpath.Line ln:
                                if (pts.Count == 0)
                                    pts.Add(new Point2D(ln.From.X * PtToMm, ln.From.Y * PtToMm));
                                pts.Add(new Point2D(ln.To.X * PtToMm, ln.To.Y * PtToMm));
                                break;
                            case PdfSubpath.CubicBezierCurve bz:
                                if (pts.Count == 0)
                                    pts.Add(new Point2D(bz.StartPoint.X * PtToMm, bz.StartPoint.Y * PtToMm));
                                for (int s = 1; s <= 10; s++)
                                {
                                    double t = s / 10.0;
                                    double u = 1.0 - t;
                                    double x = u * u * u * bz.StartPoint.X + 3 * u * u * t * bz.FirstControlPoint.X + 3 * u * t * t * bz.SecondControlPoint.X + t * t * t * bz.EndPoint.X;
                                    double y = u * u * u * bz.StartPoint.Y + 3 * u * u * t * bz.FirstControlPoint.Y + 3 * u * t * t * bz.SecondControlPoint.Y + t * t * t * bz.EndPoint.Y;
                                    pts.Add(new Point2D(x * PtToMm, y * PtToMm));
                                }
                                break;
                            case PdfSubpath.Close:
                                isClosed = true;
                                if (pts.Count >= 2 && Math.Sqrt((pts[0].X - pts[^1].X) * (pts[0].X - pts[^1].X) + (pts[0].Y - pts[^1].Y) * (pts[0].Y - pts[^1].Y)) > 1e-4)
                                    pts.Add(pts[0]);
                                break;
                        }
                    }
                    if (pts.Count >= 2)
                        layer.Paths.Add(new VectorPath { IsClosed = isClosed, Points = pts });
                }
            }
        }

        string ext = Path.GetExtension(fileName).TrimStart('.').ToUpperInvariant();
        return new VectorDocument
        {
            FileName = fileName,
            Format = string.IsNullOrEmpty(ext) ? "PDF" : ext,
            Layers = layers.Values.Where(l => l.Paths.Count > 0).ToList()
        };
    }

    private static string ColorToHex(IColor? color)
    {
        if (color == null) return "#38bdf8";
        var (r, g, b) = color.ToRGBValues();
        byte rb = (byte)Math.Clamp((int)Math.Round(r * 255), 0, 255);
        byte gb = (byte)Math.Clamp((int)Math.Round(g * 255), 0, 255);
        byte bb = (byte)Math.Clamp((int)Math.Round(b * 255), 0, 255);
        if (rb < 20 && gb < 20 && bb < 20) return "#e2e8f0";
        return $"#{rb:x2}{gb:x2}{bb:x2}";
    }
}
