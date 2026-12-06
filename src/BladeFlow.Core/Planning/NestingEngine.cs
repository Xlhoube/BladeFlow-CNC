using System;
using System.Collections.Generic;
using System.Linq;
using BladeFlow.Core.Models;

namespace BladeFlow.Core.Planning;

public enum NestingRotationMode
{
    None,
    Flip180,
    Orthogonal90
}

public enum NestingGroupMode
{
    AutoParts,
    WholeDocument
}

public sealed class NestingOptions
{
    public double SheetWidthMm { get; set; } = 2500.0;
    public double SheetHeightMm { get; set; } = 1600.0;
    public double PartSpacingMm { get; set; } = 5.0;
    public double SheetMarginMm { get; set; } = 10.0;
    public int Copies { get; set; } = 1;
    public bool AutoFill { get; set; } = true;
    public int MaxParts { get; set; } = 400;
    public NestingRotationMode RotationMode { get; set; } = NestingRotationMode.Orthogonal90;
    public NestingGroupMode GroupMode { get; set; } = NestingGroupMode.AutoParts;
}

public sealed class NestingSummary
{
    public int DistinctPartsDetected { get; set; }
    public int RequestedCount { get; set; }
    public int PlacedCount { get; set; }
    public int UnplacedCount { get; set; }
    public double SheetWidthMm { get; set; }
    public double SheetHeightMm { get; set; }
    public double UsedWidthMm { get; set; }
    public double UsedHeightMm { get; set; }
    public double PartAreaMm2 { get; set; }
    public double UtilizationPercent { get; set; }
    public double UsedAreaUtilizationPercent { get; set; }
}

public sealed class NestingResult
{
    public VectorDocument Document { get; set; } = new();
    public NestingSummary Summary { get; set; } = new();
}

/// <summary>
/// Multi-layer automatic 2D sheet nesting engine preserving internal features (creases, holes, kiss-cuts)
/// attached to enclosing part contours, supporting 0/90/180/270 deg orientations and MaxRects-BSSF packing.
/// </summary>
public static class NestingEngine
{
    private sealed record LayerPathEntry(string LayerId, VectorPath Path, BoundingBox Bounds, bool Closed, double AbsArea);

    private sealed class NestPart
    {
        public required List<(string LayerId, VectorPath Path)> Items { get; init; }
        public double Width { get; init; }
        public double Height { get; init; }
        public double AreaMm2 { get; init; }
    }

    private readonly record struct Rect(double X, double Y, double W, double H);

    private sealed record PlacedPiece(NestPart Part, double X, double Y, int RotationDeg);

    public static NestingResult Nest(VectorDocument source, NestingOptions? rawOptions = null)
    {
        var opt = NormalizeOptions(rawOptions);
        var parts = ExtractParts(source, opt.GroupMode);

        double usableW = Math.Max(1.0, opt.SheetWidthMm - 2.0 * opt.SheetMarginMm);
        double usableH = Math.Max(1.0, opt.SheetHeightMm - 2.0 * opt.SheetMarginMm);

        if (parts.Count == 0)
        {
            return new NestingResult
            {
                Document = RebuildDocument(source, Array.Empty<PlacedPiece>(), 0.0),
                Summary = new NestingSummary
                {
                    DistinctPartsDetected = 0,
                    RequestedCount = 0,
                    PlacedCount = 0,
                    UnplacedCount = 0,
                    SheetWidthMm = opt.SheetWidthMm,
                    SheetHeightMm = opt.SheetHeightMm
                }
            };
        }

        int[] allowedAngles = opt.RotationMode switch
        {
            NestingRotationMode.None => new[] { 0 },
            NestingRotationMode.Flip180 => new[] { 0, 180 },
            _ => new[] { 0, 90, 180, 270 }
        };

        var rotatedCache = parts.Select(p =>
            allowedAngles.ToDictionary(a => a, a => RotatePart(p, a))
        ).ToList();

        List<PlacedPiece> placed;
        int requestedCount;

        if (opt.AutoFill)
        {
            var packed = PackAutoFill(parts, rotatedCache, allowedAngles, usableW, usableH, opt.PartSpacingMm, opt.MaxParts);
            placed = packed;
            requestedCount = placed.Count;
        }
        else
        {
            var items = new List<int>();
            for (int c = 0; c < opt.Copies; c++)
            {
                for (int i = 0; i < parts.Count; i++)
                    items.Add(i);
            }
            requestedCount = items.Count;
            // Sort larger bounding area first for tighter MaxRects packing
            items.Sort((a, b) => (parts[b].Width * parts[b].Height).CompareTo(parts[a].Width * parts[a].Height));
            placed = PackFixedList(items, rotatedCache, allowedAngles, usableW, usableH, opt.PartSpacingMm);
        }

        double maxUsedX = 0.0;
        double maxUsedY = 0.0;
        double totalPartArea = 0.0;
        foreach (var piece in placed)
        {
            maxUsedX = Math.Max(maxUsedX, piece.X + piece.Part.Width);
            maxUsedY = Math.Max(maxUsedY, piece.Y + piece.Part.Height);
            totalPartArea += piece.Part.AreaMm2;
        }

        double usedW = placed.Count > 0 ? Math.Min(opt.SheetWidthMm, maxUsedX + 2.0 * opt.SheetMarginMm) : 0.0;
        double usedH = placed.Count > 0 ? Math.Min(opt.SheetHeightMm, maxUsedY + 2.0 * opt.SheetMarginMm) : 0.0;
        double sheetArea = Math.Max(1.0, opt.SheetWidthMm * opt.SheetHeightMm);
        double usedRectArea = Math.Max(1.0, maxUsedX * maxUsedY);

        double utilPct = Math.Clamp((totalPartArea / sheetArea) * 100.0, 0.0, 100.0);
        double usedUtilPct = placed.Count > 0
            ? Math.Clamp((totalPartArea / usedRectArea) * 100.0, 0.0, 100.0)
            : 0.0;

        var nestedDoc = RebuildDocument(source, placed, opt.SheetMarginMm);

        return new NestingResult
        {
            Document = nestedDoc,
            Summary = new NestingSummary
            {
                DistinctPartsDetected = parts.Count,
                RequestedCount = requestedCount,
                PlacedCount = placed.Count,
                UnplacedCount = Math.Max(0, requestedCount - placed.Count),
                SheetWidthMm = Math.Round(opt.SheetWidthMm, 1),
                SheetHeightMm = Math.Round(opt.SheetHeightMm, 1),
                UsedWidthMm = Math.Round(usedW, 1),
                UsedHeightMm = Math.Round(usedH, 1),
                PartAreaMm2 = Math.Round(totalPartArea, 1),
                UtilizationPercent = Math.Round(utilPct, 1),
                UsedAreaUtilizationPercent = Math.Round(usedUtilPct, 1)
            }
        };
    }

    private static NestingOptions NormalizeOptions(NestingOptions? raw)
    {
        var o = raw ?? new NestingOptions();
        double w = Math.Clamp(o.SheetWidthMm > 10 ? o.SheetWidthMm : 2500.0, 50.0, 10000.0);
        double h = Math.Clamp(o.SheetHeightMm > 10 ? o.SheetHeightMm : 1600.0, 50.0, 10000.0);
        double margin = Math.Clamp(o.SheetMarginMm, 0.0, Math.Min(w, h) * 0.45);
        return new NestingOptions
        {
            SheetWidthMm = w,
            SheetHeightMm = h,
            PartSpacingMm = Math.Clamp(o.PartSpacingMm, 0.0, 200.0),
            SheetMarginMm = margin,
            Copies = Math.Clamp(o.Copies, 1, 500),
            AutoFill = o.AutoFill,
            MaxParts = Math.Clamp(o.MaxParts, 1, 500),
            RotationMode = o.RotationMode,
            GroupMode = o.GroupMode
        };
    }

    private static List<NestPart> ExtractParts(VectorDocument doc, NestingGroupMode mode)
    {
        var entries = new List<LayerPathEntry>();
        foreach (var layer in doc.Layers.Where(l => l.Visible && l.Operation != CutOperationType.Ignore))
        {
            foreach (var p in layer.Paths)
            {
                if (p.Points.Count < 2) continue;
                var b = ComputePathBounds(p);
                bool closed = IsEffectivelyClosed(p);
                double area = closed ? Math.Abs(ComputeSignedPolygonArea(p.Points)) : 0.0;
                entries.Add(new LayerPathEntry(layer.Id, p, b, closed, area));
            }
        }

        if (entries.Count == 0)
            return new List<NestPart>();

        if (mode == NestingGroupMode.WholeDocument)
        {
            return new List<NestPart> { NormalizePart(entries) };
        }

        // Group closed outer boundaries with any interior closed holes or open features (creases/scores).
        var closedOrdered = entries
            .Where(e => e.Closed && e.Bounds.Width > 0.2 && e.Bounds.Height > 0.2)
            .OrderByDescending(e => Math.Max(e.AbsArea, e.Bounds.Width * e.Bounds.Height))
            .ToList();

        var groups = new List<List<LayerPathEntry>>();
        var groupOuter = new List<LayerPathEntry>();
        var assigned = new HashSet<LayerPathEntry>();

        foreach (var candidate in closedOrdered)
        {
            bool nestedInsideExisting = false;
            for (int g = 0; g < groups.Count; g++)
            {
                if (IsContainedIn(candidate, groupOuter[g]))
                {
                    groups[g].Add(candidate);
                    assigned.Add(candidate);
                    nestedInsideExisting = true;
                    break;
                }
            }

            if (!nestedInsideExisting)
            {
                groups.Add(new List<LayerPathEntry> { candidate });
                groupOuter.Add(candidate);
                assigned.Add(candidate);
            }
        }

        // Attach open paths (e.g. creases inside a box) or tiny closed dots to their enclosing outer group.
        foreach (var entry in entries)
        {
            if (assigned.Contains(entry)) continue;
            var mid = GetRepresentativePoint(entry);
            int targetGroup = -1;

            for (int g = 0; g < groups.Count; g++)
            {
                if (IsPointInsidePolygonOrExpandedBox(mid, groupOuter[g], 1.5))
                {
                    targetGroup = g;
                    break;
                }
            }

            if (targetGroup < 0)
            {
                for (int g = 0; g < groups.Count; g++)
                {
                    if (BoxesOverlap(entry.Bounds, groupOuter[g].Bounds, 1.5))
                    {
                        targetGroup = g;
                        break;
                    }
                }
            }

            if (targetGroup >= 0)
            {
                groups[targetGroup].Add(entry);
                assigned.Add(entry);
            }
        }

        // Any remaining unattached paths (e.g. an all-open-path part) cluster by expanded bbox overlap.
        var orphans = entries.Where(e => !assigned.Contains(e)).ToList();
        while (orphans.Count > 0)
        {
            var cluster = new List<LayerPathEntry> { orphans[0] };
            var clusterBounds = orphans[0].Bounds;
            orphans.RemoveAt(0);

            bool grew;
            do
            {
                grew = false;
                for (int i = orphans.Count - 1; i >= 0; i--)
                {
                    if (BoxesOverlap(orphans[i].Bounds, clusterBounds, 1.5))
                    {
                        cluster.Add(orphans[i]);
                        clusterBounds = UnionBounds(clusterBounds, orphans[i].Bounds);
                        orphans.RemoveAt(i);
                        grew = true;
                    }
                }
            } while (grew);

            groups.Add(cluster);
        }

        return groups.Select(NormalizePart).Where(p => p.Width > 0.01 || p.Height > 0.01).ToList();
    }

    private static NestPart NormalizePart(List<LayerPathEntry> cluster)
    {
        var union = cluster[0].Bounds;
        for (int i = 1; i < cluster.Count; i++)
            union = UnionBounds(union, cluster[i].Bounds);

        double dx = -union.MinX;
        double dy = -union.MinY;
        var items = new List<(string LayerId, VectorPath Path)>(cluster.Count);

        double maxClosedArea = 0.0;
        foreach (var e in cluster)
        {
            if (e.Closed && e.AbsArea > maxClosedArea)
                maxClosedArea = e.AbsArea;

            items.Add((e.LayerId, new VectorPath
            {
                IsClosed = e.Path.IsClosed,
                Points = e.Path.Points.Select(pt => new Point2D(pt.X + dx, pt.Y + dy)).ToList()
            }));
        }

        double w = Math.Max(0.1, union.Width);
        double h = Math.Max(0.1, union.Height);
        double area = maxClosedArea > 0.1 ? maxClosedArea : (w * h);

        return new NestPart
        {
            Items = items,
            Width = w,
            Height = h,
            AreaMm2 = area
        };
    }

    private static NestPart RotatePart(NestPart src, int deg)
    {
        if (deg == 0) return src;

        double minX = double.PositiveInfinity;
        double minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double maxY = double.NegativeInfinity;

        var rotatedPaths = new List<(string LayerId, List<Point2D> Points, bool IsClosed)>(src.Items.Count);
        foreach (var (layerId, path) in src.Items)
        {
            var pts = new List<Point2D>(path.Points.Count);
            foreach (var p in path.Points)
            {
                Point2D rp = deg switch
                {
                    90 => new Point2D(-p.Y, p.X),
                    180 => new Point2D(-p.X, -p.Y),
                    270 => new Point2D(p.Y, -p.X),
                    _ => p
                };
                if (rp.X < minX) minX = rp.X;
                if (rp.Y < minY) minY = rp.Y;
                if (rp.X > maxX) maxX = rp.X;
                if (rp.Y > maxY) maxY = rp.Y;
                pts.Add(rp);
            }
            rotatedPaths.Add((layerId, pts, path.IsClosed));
        }

        var normalized = new List<(string LayerId, VectorPath Path)>(rotatedPaths.Count);
        foreach (var (layerId, pts, isClosed) in rotatedPaths)
        {
            normalized.Add((layerId, new VectorPath
            {
                IsClosed = isClosed,
                Points = pts.Select(pt => new Point2D(pt.X - minX, pt.Y - minY)).ToList()
            }));
        }

        return new NestPart
        {
            Items = normalized,
            Width = Math.Max(0.1, maxX - minX),
            Height = Math.Max(0.1, maxY - minY),
            AreaMm2 = src.AreaMm2
        };
    }

    private static List<PlacedPiece> PackAutoFill(
        List<NestPart> parts,
        List<Dictionary<int, NestPart>> rotatedCache,
        int[] allowedAngles,
        double usableW,
        double usableH,
        double spacing,
        int maxParts)
    {
        List<PlacedPiece>? bestSingleGrid = null;
        if (parts.Count == 1)
        {
            foreach (int deg in allowedAngles)
            {
                var rp = rotatedCache[0][deg];
                if (rp.Width > usableW + 1e-6 || rp.Height > usableH + 1e-6) continue;
                int cols = Math.Max(0, (int)Math.Floor((usableW + spacing + 1e-6) / (rp.Width + spacing)));
                int rows = Math.Max(0, (int)Math.Floor((usableH + spacing + 1e-6) / (rp.Height + spacing)));
                var candidate = new List<PlacedPiece>();
                for (int r = 0; r < rows && candidate.Count < maxParts; r++)
                {
                    for (int c = 0; c < cols && candidate.Count < maxParts; c++)
                    {
                        candidate.Add(new PlacedPiece(
                            rp,
                            c * (rp.Width + spacing),
                            r * (rp.Height + spacing),
                            deg));
                    }
                }
                if (bestSingleGrid == null || candidate.Count > bestSingleGrid.Count)
                    bestSingleGrid = candidate;
            }
        }

        // Mixed-orientation MaxRects fill (allows mixing 0 deg and 90 deg rows when extra edge strips remain!)
        var free = new List<Rect> { new(0, 0, usableW + spacing, usableH + spacing) };
        var maxRectsPlaced = new List<PlacedPiece>();
        var orderByArea = Enumerable.Range(0, parts.Count)
            .OrderByDescending(i => parts[i].Width * parts[i].Height)
            .ToList();

        int rrCursor = 0;
        while (maxRectsPlaced.Count < maxParts)
        {
            bool placedAny = false;
            for (int step = 0; step < orderByArea.Count && maxRectsPlaced.Count < maxParts; step++)
            {
                int partIdx = orderByArea[(rrCursor + step) % orderByArea.Count];
                var best = FindBestPlacement(free, rotatedCache[partIdx], allowedAngles, spacing);
                if (best == null) continue;

                var (rect, rotPart, deg) = best.Value;
                maxRectsPlaced.Add(new PlacedPiece(rotPart, rect.X, rect.Y, deg));
                SplitAndPruneFreeRects(free, new Rect(rect.X, rect.Y, rotPart.Width + spacing, rotPart.Height + spacing));
                placedAny = true;
                rrCursor = (rrCursor + step + 1) % orderByArea.Count;
                break;
            }
            if (!placedAny) break;
        }

        if (bestSingleGrid != null && bestSingleGrid.Count >= maxRectsPlaced.Count)
            return bestSingleGrid;
        return maxRectsPlaced;
    }

    private static List<PlacedPiece> PackFixedList(
        List<int> itemIndices,
        List<Dictionary<int, NestPart>> rotatedCache,
        int[] allowedAngles,
        double usableW,
        double usableH,
        double spacing)
    {
        var free = new List<Rect> { new(0, 0, usableW + spacing, usableH + spacing) };
        var placed = new List<PlacedPiece>();

        foreach (int idx in itemIndices)
        {
            var best = FindBestPlacement(free, rotatedCache[idx], allowedAngles, spacing);
            if (best == null) continue;
            var (rect, rotPart, deg) = best.Value;
            placed.Add(new PlacedPiece(rotPart, rect.X, rect.Y, deg));
            SplitAndPruneFreeRects(free, new Rect(rect.X, rect.Y, rotPart.Width + spacing, rotPart.Height + spacing));
        }

        return placed;
    }

    private static (Rect Placement, NestPart Part, int Deg)? FindBestPlacement(
        List<Rect> freeRects,
        Dictionary<int, NestPart> rotations,
        int[] allowedAngles,
        double spacing)
    {
        double bestShort = double.PositiveInfinity;
        double bestLong = double.PositiveInfinity;
        double bestY = double.PositiveInfinity;
        double bestX = double.PositiveInfinity;
        (Rect Placement, NestPart Part, int Deg)? best = null;

        foreach (int deg in allowedAngles)
        {
            var rp = rotations[deg];
            double reqW = rp.Width + spacing;
            double reqH = rp.Height + spacing;

            foreach (var fr in freeRects)
            {
                if (fr.W + 1e-6 < reqW || fr.H + 1e-6 < reqH) continue;
                double leftoverH = Math.Abs(fr.W - reqW);
                double leftoverV = Math.Abs(fr.H - reqH);
                double shortSide = Math.Min(leftoverH, leftoverV);
                double longSide = Math.Max(leftoverH, leftoverV);

                bool better =
                    shortSide < bestShort - 1e-5 ||
                    (Math.Abs(shortSide - bestShort) <= 1e-5 && longSide < bestLong - 1e-5) ||
                    (Math.Abs(shortSide - bestShort) <= 1e-5 && Math.Abs(longSide - bestLong) <= 1e-5 && fr.Y < bestY - 1e-5) ||
                    (Math.Abs(shortSide - bestShort) <= 1e-5 && Math.Abs(longSide - bestLong) <= 1e-5 && Math.Abs(fr.Y - bestY) <= 1e-5 && fr.X < bestX - 1e-5);

                if (better)
                {
                    bestShort = shortSide;
                    bestLong = longSide;
                    bestY = fr.Y;
                    bestX = fr.X;
                    best = (new Rect(fr.X, fr.Y, rp.Width, rp.Height), rp, deg);
                }
            }
        }

        return best;
    }

    private static void SplitAndPruneFreeRects(List<Rect> freeRects, Rect placed)
    {
        for (int i = freeRects.Count - 1; i >= 0; i--)
        {
            var r = freeRects[i];
            if (placed.X >= r.X + r.W - 1e-6 || placed.X + placed.W <= r.X + 1e-6 ||
                placed.Y >= r.Y + r.H - 1e-6 || placed.Y + placed.H <= r.Y + 1e-6)
            {
                continue;
            }

            freeRects.RemoveAt(i);
            if (placed.X > r.X + 1e-5 && placed.X < r.X + r.W - 1e-5)
                freeRects.Add(new Rect(r.X, r.Y, placed.X - r.X, r.H));
            if (placed.X + placed.W < r.X + r.W - 1e-5)
                freeRects.Add(new Rect(placed.X + placed.W, r.Y, (r.X + r.W) - (placed.X + placed.W), r.H));
            if (placed.Y > r.Y + 1e-5 && placed.Y < r.Y + r.H - 1e-5)
                freeRects.Add(new Rect(r.X, r.Y, r.W, placed.Y - r.Y));
            if (placed.Y + placed.H < r.Y + r.H - 1e-5)
                freeRects.Add(new Rect(r.X, placed.Y + placed.H, r.W, (r.Y + r.H) - (placed.Y + placed.H)));
        }

        for (int i = freeRects.Count - 1; i >= 0; i--)
        {
            var a = freeRects[i];
            if (a.W <= 1e-3 || a.H <= 1e-3)
            {
                freeRects.RemoveAt(i);
                continue;
            }
            for (int j = 0; j < freeRects.Count; j++)
            {
                if (i == j) continue;
                var b = freeRects[j];
                if (a.X >= b.X - 1e-6 && a.Y >= b.Y - 1e-6 &&
                    a.X + a.W <= b.X + b.W + 1e-6 && a.Y + a.H <= b.Y + b.H + 1e-6)
                {
                    freeRects.RemoveAt(i);
                    break;
                }
            }
        }
    }

    private static VectorDocument RebuildDocument(VectorDocument source, IReadOnlyList<PlacedPiece> placed, double marginMm)
    {
        var outDoc = new VectorDocument
        {
            FileName = source.FileName,
            Format = source.Format,
            RegistrationMarks = new List<RegistrationMark>()
        };

        var layerMap = new Dictionary<string, VectorLayer>(StringComparer.Ordinal);
        foreach (var srcLayer in source.Layers)
        {
            bool preserveExisting = !srcLayer.Visible || srcLayer.Operation == CutOperationType.Ignore;
            var clonedLayer = new VectorLayer
            {
                Id = srcLayer.Id,
                Name = srcLayer.Name,
                ColorHex = srcLayer.ColorHex,
                Operation = srcLayer.Operation,
                ToolCode = srcLayer.ToolCode,
                HeadIndex = srcLayer.HeadIndex,
                SpeedMmPerSec = srcLayer.SpeedMmPerSec,
                DepthMm = srcLayer.DepthMm,
                MaterialThicknessMm = srcLayer.MaterialThicknessMm,
                CutThrough = srcLayer.CutThrough,
                AdditionalDepthMm = srcLayer.AdditionalDepthMm,
                SafetyHeightMm = srcLayer.SafetyHeightMm,
                Passes = srcLayer.Passes,
                StepDepthMm = srcLayer.StepDepthMm,
                LastPassEnabled = srcLayer.LastPassEnabled,
                LastPassDepthMm = srcLayer.LastPassDepthMm,
                OvercutMm = srcLayer.OvercutMm,
                ReverseDirection = srcLayer.ReverseDirection,
                OffsetMode = srcLayer.OffsetMode,
                ToolDiameterMm = srcLayer.ToolDiameterMm,
                Visible = srcLayer.Visible,
                Order = srcLayer.Order,
                Paths = preserveExisting
                    ? srcLayer.Paths.Select(p => new VectorPath { IsClosed = p.IsClosed, Points = p.Points.ToList() }).ToList()
                    : new List<VectorPath>()
            };
            outDoc.Layers.Add(clonedLayer);
            layerMap[clonedLayer.Id] = clonedLayer;
        }

        foreach (var piece in placed)
        {
            double ox = marginMm + piece.X;
            double oy = marginMm + piece.Y;
            foreach (var (layerId, path) in piece.Part.Items)
            {
                if (!layerMap.TryGetValue(layerId, out var targetLayer)) continue;
                targetLayer.Paths.Add(new VectorPath
                {
                    IsClosed = path.IsClosed,
                    Points = path.Points.Select(pt => new Point2D(pt.X + ox, pt.Y + oy)).ToList()
                });
            }
        }

        return outDoc;
    }

    private static BoundingBox ComputePathBounds(VectorPath path)
    {
        double minX = double.PositiveInfinity;
        double minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double maxY = double.NegativeInfinity;
        foreach (var pt in path.Points)
        {
            if (pt.X < minX) minX = pt.X;
            if (pt.Y < minY) minY = pt.Y;
            if (pt.X > maxX) maxX = pt.X;
            if (pt.Y > maxY) maxY = pt.Y;
        }
        return new BoundingBox(minX, minY, maxX, maxY);
    }

    private static BoundingBox UnionBounds(BoundingBox a, BoundingBox b)
        => new(Math.Min(a.MinX, b.MinX), Math.Min(a.MinY, b.MinY), Math.Max(a.MaxX, b.MaxX), Math.Max(a.MaxY, b.MaxY));

    private static bool BoxesOverlap(BoundingBox a, BoundingBox b, double pad)
        => a.MinX <= b.MaxX + pad && a.MaxX + pad >= b.MinX &&
           a.MinY <= b.MaxY + pad && a.MaxY + pad >= b.MinY;

    private static bool IsEffectivelyClosed(VectorPath p)
    {
        if (p.Points.Count < 3) return false;
        if (p.IsClosed) return true;
        var a = p.Points[0];
        var b = p.Points[^1];
        return Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)) <= 0.5;
    }

    private static double ComputeSignedPolygonArea(List<Point2D> pts)
    {
        double sum = 0.0;
        for (int i = 0; i < pts.Count; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % pts.Count];
            sum += a.X * b.Y - b.X * a.Y;
        }
        return sum * 0.5;
    }

    private static Point2D GetRepresentativePoint(LayerPathEntry entry)
    {
        if (entry.Path.Points.Count == 2)
        {
            var a = entry.Path.Points[0];
            var b = entry.Path.Points[1];
            return new Point2D((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5);
        }
        return new Point2D((entry.Bounds.MinX + entry.Bounds.MaxX) * 0.5, (entry.Bounds.MinY + entry.Bounds.MaxY) * 0.5);
    }

    private static bool IsContainedIn(LayerPathEntry inner, LayerPathEntry outer)
    {
        if (inner.Bounds.MinX < outer.Bounds.MinX - 0.5 || inner.Bounds.MaxX > outer.Bounds.MaxX + 0.5 ||
            inner.Bounds.MinY < outer.Bounds.MinY - 0.5 || inner.Bounds.MaxY > outer.Bounds.MaxY + 0.5)
        {
            return false;
        }
        return IsPointInsidePolygon(GetRepresentativePoint(inner), outer.Path.Points);
    }

    private static bool IsPointInsidePolygonOrExpandedBox(Point2D pt, LayerPathEntry poly, double tol)
    {
        if (pt.X < poly.Bounds.MinX - tol || pt.X > poly.Bounds.MaxX + tol ||
            pt.Y < poly.Bounds.MinY - tol || pt.Y > poly.Bounds.MaxY + tol)
        {
            return false;
        }
        if (IsPointInsidePolygon(pt, poly.Path.Points))
            return true;
        // Fallback when endpoint sits cleanly on perimeter edge
        return pt.X >= poly.Bounds.MinX - tol && pt.X <= poly.Bounds.MaxX + tol &&
               pt.Y >= poly.Bounds.MinY - tol && pt.Y <= poly.Bounds.MaxY + tol;
    }

    private static bool IsPointInsidePolygon(Point2D pt, List<Point2D> polygon)
    {
        bool inside = false;
        int n = polygon.Count;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            double xi = polygon[i].X, yi = polygon[i].Y;
            double xj = polygon[j].X, yj = polygon[j].Y;
            bool intersect = ((yi > pt.Y) != (yj > pt.Y)) &&
                             (pt.X < (xj - xi) * (pt.Y - yi) / ((yj - yi) == 0 ? 1e-12 : (yj - yi)) + xi);
            if (intersect) inside = !inside;
        }
        return inside;
    }
}
