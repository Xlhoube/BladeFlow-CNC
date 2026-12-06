using System;
using System.Collections.Generic;
using System.Linq;
using BladeFlow.Core.Models;

namespace BladeFlow.Core.Planning;

/// <summary>
/// Generates an ordered, continuous tangential-aware CNC cut plan from a VectorDocument and MachineProfile.
/// </summary>
public static class ToolpathPlanner
{
    public static CutPlan Generate(VectorDocument doc, MachineProfile profile, bool applyHeightMap = false)
    {
        var plan = new CutPlan();
        var activeLayers = doc.Layers
            .Where(l => l.Visible && l.Operation != CutOperationType.Ignore && l.Paths.Count > 0)
            .OrderBy(l => l.Order)
            .ToList();

        double curX = 0, curY = 0;
        double rapidSpeed = Math.Max(40.0, profile.Axes.FirstOrDefault()?.MachiningSpeed * 5 ?? 120.0);
        double largeAngleThreshold = profile.LargeAngleDeg > 0 ? profile.LargeAngleDeg : 15.0;
        double currentAngle = 0.0;
        bool useHeightMap = applyHeightMap && profile.HasActiveHeightMapData();
        double heightMapSubStepMm = useHeightMap ? ResolveHeightMapSubStepMm(profile) : double.PositiveInfinity;

        foreach (var layer in activeLayers)
        {
            double speed = Math.Max(1.0, layer.SpeedMmPerSec);
            var passDepths = ComputePassDepths(layer);
            double safeZ = layer.SafetyHeightMm > 0 ? layer.SafetyHeightMm : 5.0;

            if (layer.Operation == CutOperationType.Router)
            {
                plan.Segments.Add(new MotionSegment
                {
                    Type = MotionSegmentType.SpindleOn,
                    X1 = curX, Y1 = curY, X2 = curX, Y2 = curY, Z = safeZ,
                    TangentialAngleDeg = currentAngle,
                    SpeedMmPerSec = speed,
                    LayerId = layer.Id,
                    Operation = layer.Operation
                });
            }

            var holeLookup = DetectInteriorHoles(layer.Paths);

            // Nearest-neighbor ordering per layer to minimize rapid air travel
            var orderedPaths = OrderPathsNearestNeighbor(layer.Paths, curX, curY);

            foreach (var path in orderedPaths)
            {
                if (path.Points.Count < 2) continue;

                bool isHole = holeLookup.Contains(path);
                var offsetPts = ApplyToolOffset(path, layer.OffsetMode, layer.ToolDiameterMm * 0.5, isHole);
                if (layer.ReverseDirection)
                    offsetPts.Reverse();

                var processedPath = new VectorPath { IsClosed = path.IsClosed, Points = offsetPts };
                var pts = ApplyOvercutIfNeeded(processedPath, layer);
                if (pts.Count < 2) continue;

                for (int passIdx = 0; passIdx < passDepths.Count; passIdx++)
                {
                    int pass = passIdx + 1;
                    double passDepth = -passDepths[passIdx];
                    var start = pts[0];
                    double rawStartAngle = ComputeAngleDeg(pts[0], pts[1]);
                    double startAngle = UnwrapAngleDeg(currentAngle, rawStartAngle);

                    double rapidDist = Hypot(start.X - curX, start.Y - curY);
                    if (rapidDist > 1e-4)
                    {
                        plan.Segments.Add(new MotionSegment
                        {
                            Type = MotionSegmentType.Rapid,
                            X1 = curX, Y1 = curY,
                            X2 = start.X, Y2 = start.Y,
                            Z = safeZ,
                            TangentialAngleDeg = startAngle,
                            SpeedMmPerSec = rapidSpeed,
                            LayerId = layer.Id,
                            Operation = layer.Operation,
                            PassIndex = pass
                        });
                        plan.TotalRapidLengthMm += rapidDist;
                        plan.EstimatedDurationSec += rapidDist / rapidSpeed;
                    }

                    double baseZ = useHeightMap
                        ? profile.SampleHeightCompensationMm(start.X, start.Y)
                        : 0.0;
                    double initialSegDepth = ComputeSegmentPassDepth(passDepth, layer.Operation, profile, pts[0], pts[1]);

                    plan.Segments.Add(new MotionSegment
                    {
                        Type = MotionSegmentType.ToolDown,
                        X1 = start.X, Y1 = start.Y,
                        X2 = start.X, Y2 = start.Y,
                        Z = baseZ + initialSegDepth,
                        TangentialAngleDeg = startAngle,
                        SpeedMmPerSec = speed,
                        LayerId = layer.Id,
                        Operation = layer.Operation,
                        PassIndex = pass
                    });

                    double prevAngle = startAngle;

                    for (int i = 0; i < pts.Count - 1; i++)
                    {
                        var p1 = pts[i];
                        var p2 = pts[i + 1];
                        double segLen = Hypot(p2.X - p1.X, p2.Y - p1.Y);
                        if (segLen < 1e-5) continue;

                        double segPassDepth = ComputeSegmentPassDepth(passDepth, layer.Operation, profile, p1, p2);
                        double rawAngle = ComputeAngleDeg(p1, p2);
                        double angle = UnwrapAngleDeg(prevAngle, rawAngle);
                        double deltaAngle = AngularDifferenceDeg(prevAngle, angle);

                        if (i > 0 && IsTangentialTool(layer.Operation) && deltaAngle > largeAngleThreshold)
                        {
                            double cornerBaseZ = useHeightMap
                                ? profile.SampleHeightCompensationMm(p1.X, p1.Y)
                                : 0.0;

                            plan.Segments.Add(new MotionSegment
                            {
                                Type = MotionSegmentType.ToolUp,
                                X1 = p1.X, Y1 = p1.Y, X2 = p1.X, Y2 = p1.Y,
                                Z = safeZ,
                                TangentialAngleDeg = angle,
                                SpeedMmPerSec = speed,
                                LayerId = layer.Id,
                                Operation = layer.Operation,
                                PassIndex = pass
                            });

                            plan.Segments.Add(new MotionSegment
                            {
                                Type = MotionSegmentType.ToolDown,
                                X1 = p1.X, Y1 = p1.Y, X2 = p1.X, Y2 = p1.Y,
                                Z = cornerBaseZ + segPassDepth,
                                TangentialAngleDeg = angle,
                                SpeedMmPerSec = speed,
                                LayerId = layer.Id,
                                Operation = layer.Operation,
                                PassIndex = pass
                            });
                            plan.EstimatedDurationSec += 0.08;
                        }

                        if (useHeightMap && segLen > heightMapSubStepMm)
                        {
                            int subCount = (int)Math.Ceiling(segLen / heightMapSubStepMm);
                            for (int s = 0; s < subCount; s++)
                            {
                                double t0 = (double)s / subCount;
                                double t1 = (double)(s + 1) / subCount;
                                double sx1 = p1.X + (p2.X - p1.X) * t0;
                                double sy1 = p1.Y + (p2.Y - p1.Y) * t0;
                                double sx2 = p1.X + (p2.X - p1.X) * t1;
                                double sy2 = p1.Y + (p2.Y - p1.Y) * t1;
                                double endBaseZ = profile.SampleHeightCompensationMm(sx2, sy2);

                                plan.Segments.Add(new MotionSegment
                                {
                                    Type = MotionSegmentType.Cut,
                                    X1 = sx1, Y1 = sy1,
                                    X2 = sx2, Y2 = sy2,
                                    Z = endBaseZ + segPassDepth,
                                    TangentialAngleDeg = angle,
                                    SpeedMmPerSec = speed,
                                    LayerId = layer.Id,
                                    Operation = layer.Operation,
                                    PassIndex = pass
                                });
                            }
                        }
                        else
                        {
                            double endBaseZ = useHeightMap
                                ? profile.SampleHeightCompensationMm(p2.X, p2.Y)
                                : 0.0;

                            plan.Segments.Add(new MotionSegment
                            {
                                Type = MotionSegmentType.Cut,
                                X1 = p1.X, Y1 = p1.Y,
                                X2 = p2.X, Y2 = p2.Y,
                                Z = endBaseZ + segPassDepth,
                                TangentialAngleDeg = angle,
                                SpeedMmPerSec = speed,
                                LayerId = layer.Id,
                                Operation = layer.Operation,
                                PassIndex = pass
                            });
                        }

                        plan.TotalCutLengthMm += segLen;
                        plan.EstimatedDurationSec += segLen / speed;
                        prevAngle = angle;
                    }

                    currentAngle = prevAngle;
                    var endPt = pts[^1];
                    plan.Segments.Add(new MotionSegment
                    {
                        Type = MotionSegmentType.ToolUp,
                        X1 = endPt.X, Y1 = endPt.Y,
                        X2 = endPt.X, Y2 = endPt.Y,
                        Z = safeZ,
                        TangentialAngleDeg = currentAngle,
                        SpeedMmPerSec = speed,
                        LayerId = layer.Id,
                        Operation = layer.Operation,
                        PassIndex = pass
                    });
                    plan.EstimatedDurationSec += 0.1;

                    curX = endPt.X;
                    curY = endPt.Y;
                }
            }

            if (layer.Operation == CutOperationType.Router)
            {
                plan.Segments.Add(new MotionSegment
                {
                    Type = MotionSegmentType.SpindleOff,
                    X1 = curX, Y1 = curY, X2 = curX, Y2 = curY, Z = safeZ,
                    TangentialAngleDeg = currentAngle,
                    SpeedMmPerSec = speed,
                    LayerId = layer.Id,
                    Operation = layer.Operation
                });
            }
        }

        return plan;
    }

    private static double ComputeSegmentPassDepth(
        double basePassDepth,
        CutOperationType operation,
        MachineProfile profile,
        Point2D p1,
        Point2D p2)
    {
        if (operation != CutOperationType.CreasingWheel || Math.Abs(profile.CreasingHeightStepMm) <= 1e-4)
            return basePassDepth;

        bool isAlongX = Math.Abs(p2.X - p1.X) >= Math.Abs(p2.Y - p1.Y);
        bool corrAlongX = string.Equals(profile.CorrugationDirection, "X", StringComparison.OrdinalIgnoreCase);
        bool isCrossFlute = corrAlongX ? !isAlongX : isAlongX;
        if (!isCrossFlute)
            return basePassDepth;

        return -Math.Max(0.05, Math.Abs(basePassDepth) + profile.CreasingHeightStepMm);
    }

    /// <summary>
    /// Computes cumulative cut depths (mm, positive) for each pass based on thickness, through/partial mode,
    /// additional depth, step depth or pass count, and optional thin final pass.
    /// </summary>
    public static List<double> ComputePassDepths(VectorLayer layer)
    {
        double thickness = layer.MaterialThicknessMm > 0
            ? layer.MaterialThicknessMm
            : Math.Max(0.1, layer.DepthMm);
        double baseCutDepth = layer.CutThrough
            ? thickness
            : Math.Clamp(layer.DepthMm > 0 ? layer.DepthMm : thickness, 0.05, thickness);
        double finalDepth = Math.Max(0.05, baseCutDepth + layer.AdditionalDepthMm);

        bool useLastPass = layer.LastPassEnabled
                           && layer.LastPassDepthMm > 1e-4
                           && layer.LastPassDepthMm < finalDepth - 1e-4;
        double mainDepth = useLastPass ? finalDepth - layer.LastPassDepthMm : finalDepth;

        var depths = new List<double>();
        if (layer.StepDepthMm > 1e-4)
        {
            int count = Math.Max(1, (int)Math.Ceiling(mainDepth / layer.StepDepthMm - 1e-9));
            for (int i = 1; i <= count; i++)
                depths.Add(i == count ? mainDepth : Math.Min(mainDepth, i * layer.StepDepthMm));
        }
        else
        {
            int passes = Math.Max(1, layer.Passes);
            for (int i = 1; i <= passes; i++)
                depths.Add(i == passes ? mainDepth : mainDepth * i / passes);
        }

        if (useLastPass)
            depths.Add(finalDepth);

        return depths;
    }

    private static HashSet<VectorPath> DetectInteriorHoles(List<VectorPath> paths)
    {
        var holes = new HashSet<VectorPath>(ReferenceEqualityComparer.Instance);
        var closedPaths = paths.Where(p => p.IsClosed && p.Points.Count >= 3).ToList();
        if (closedPaths.Count < 2)
            return holes;

        foreach (var candidate in closedPaths)
        {
            var probe = candidate.Points[0];
            int nestingDepth = 0;
            foreach (var other in closedPaths)
            {
                if (ReferenceEquals(other, candidate))
                    continue;
                if (IsPointInPolygon(probe, other.Points))
                    nestingDepth++;
            }

            if ((nestingDepth & 1) == 1)
                holes.Add(candidate);
        }

        return holes;
    }

    private static bool IsPointInPolygon(Point2D pt, List<Point2D> poly)
    {
        bool inside = false;
        int n = poly.Count;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            var pi = poly[i];
            var pj = poly[j];
            bool intersects = (pi.Y > pt.Y) != (pj.Y > pt.Y);
            if (!intersects) continue;

            double denom = pj.Y - pi.Y;
            if (Math.Abs(denom) < 1e-12) continue;
            double xIntersect = (pj.X - pi.X) * (pt.Y - pi.Y) / denom + pi.X;
            if (pt.X < xIntersect)
                inside = !inside;
        }
        return inside;
    }

    private static List<Point2D> ApplyToolOffset(
        VectorPath path,
        CutOffsetMode mode,
        double radius,
        bool isHole)
    {
        if (mode == CutOffsetMode.Middle || radius <= 1e-4 || path.Points.Count < 2)
            return new List<Point2D>(path.Points);

        if (path.IsClosed && path.Points.Count >= 3)
        {
            var ring = DeduplicateClosedRing(path.Points);
            if (ring.Count < 3)
                return new List<Point2D>(path.Points);

            double signedArea2 = 0.0;
            for (int i = 0; i < ring.Count; i++)
            {
                var a = ring[i];
                var b = ring[(i + 1) % ring.Count];
                signedArea2 += a.X * b.Y - b.X * a.Y;
            }
            if (Math.Abs(signedArea2) < 1e-8)
                return new List<Point2D>(path.Points);

            bool outward = mode switch
            {
                CutOffsetMode.Outer => true,
                CutOffsetMode.Inner => false,
                CutOffsetMode.Automatic => !isHole,
                _ => false
            };

            // For CCW (signedArea2 > 0), outward normal is edge right-hand normal (ty, -tx).
            double sign = (signedArea2 > 0.0 ? 1.0 : -1.0) * (outward ? 1.0 : -1.0);
            int n = ring.Count;
            var offsetRing = new List<Point2D>(n + 1);

            for (int i = 0; i < n; i++)
            {
                var prev = ring[(i - 1 + n) % n];
                var curr = ring[i];
                var next = ring[(i + 1) % n];
                offsetRing.Add(ComputeMiterVertex(prev, curr, next, radius, sign));
            }
            offsetRing.Add(offsetRing[0]);
            return offsetRing;
        }

        if (mode == CutOffsetMode.Automatic)
            return new List<Point2D>(path.Points);

        // Open path: Outer = left side (-ty, tx), Inner = right side (ty, -tx)
        double openSign = mode == CutOffsetMode.Outer ? -1.0 : 1.0;
        var openPts = new List<Point2D>(path.Points.Count);
        for (int i = 0; i < path.Points.Count; i++)
        {
            var curr = path.Points[i];
            if (i == 0)
            {
                var (tx, ty) = UnitTangent(curr, path.Points[1]);
                openPts.Add(new Point2D(curr.X + openSign * ty * radius, curr.Y - openSign * tx * radius));
            }
            else if (i == path.Points.Count - 1)
            {
                var (tx, ty) = UnitTangent(path.Points[^2], curr);
                openPts.Add(new Point2D(curr.X + openSign * ty * radius, curr.Y - openSign * tx * radius));
            }
            else
            {
                openPts.Add(ComputeMiterVertex(path.Points[i - 1], curr, path.Points[i + 1], radius, openSign));
            }
        }
        return openPts;
    }

    private static List<Point2D> DeduplicateClosedRing(List<Point2D> pts)
    {
        var ring = new List<Point2D>(pts.Count);
        foreach (var pt in pts)
        {
            if (ring.Count == 0 || Hypot(pt.X - ring[^1].X, pt.Y - ring[^1].Y) > 1e-6)
                ring.Add(pt);
        }
        if (ring.Count > 1 && Hypot(ring[^1].X - ring[0].X, ring[^1].Y - ring[0].Y) <= 1e-6)
            ring.RemoveAt(ring.Count - 1);
        return ring;
    }

    private static (double Tx, double Ty) UnitTangent(Point2D a, Point2D b)
    {
        double dx = b.X - a.X;
        double dy = b.Y - a.Y;
        double len = Math.Sqrt(dx * dx + dy * dy);
        return len > 1e-9 ? (dx / len, dy / len) : (1.0, 0.0);
    }

    private static Point2D ComputeMiterVertex(Point2D prev, Point2D curr, Point2D next, double radius, double sign)
    {
        var (t1x, t1y) = UnitTangent(prev, curr);
        var (t2x, t2y) = UnitTangent(curr, next);

        double n1x = sign * t1y, n1y = -sign * t1x;
        double n2x = sign * t2y, n2y = -sign * t2x;

        double p1x = curr.X + n1x * radius, p1y = curr.Y + n1y * radius;
        double p2x = curr.X + n2x * radius, p2y = curr.Y + n2y * radius;

        double denom = t1x * t2y - t1y * t2x;
        if (Math.Abs(denom) > 1e-6)
        {
            double dx = p2x - p1x;
            double dy = p2y - p1y;
            double u = (dx * t2y - dy * t2x) / denom;
            double cx = p1x + u * t1x;
            double cy = p1y + u * t1y;
            double dist = Hypot(cx - curr.X, cy - curr.Y);
            double limit = 4.0 * radius;
            if (dist > limit && dist > 1e-9)
            {
                double scale = limit / dist;
                return new Point2D(curr.X + (cx - curr.X) * scale, curr.Y + (cy - curr.Y) * scale);
            }
            return new Point2D(cx, cy);
        }

        return new Point2D((p1x + p2x) * 0.5, (p1y + p2y) * 0.5);
    }

    private static List<Point2D> ApplyOvercutIfNeeded(VectorPath path, VectorLayer layer)
    {
        var pts = new List<Point2D>(path.Points);
        if (layer.OvercutMm > 0.01 &&
            (layer.Operation == CutOperationType.OscillatingKnife || layer.Operation == CutOperationType.KissCut) &&
            path.IsClosed && pts.Count >= 3)
        {
            double remaining = layer.OvercutMm;
            for (int i = 0; i < pts.Count - 1 && remaining > 1e-4; i++)
            {
                var p1 = pts[i];
                var p2 = pts[i + 1];
                double d = Hypot(p2.X - p1.X, p2.Y - p1.Y);
                if (d <= 1e-5) continue;
                if (d <= remaining)
                {
                    pts.Add(p2);
                    remaining -= d;
                }
                else
                {
                    double t = remaining / d;
                    pts.Add(new Point2D(p1.X + (p2.X - p1.X) * t, p1.Y + (p2.Y - p1.Y) * t));
                    remaining = 0;
                }
            }
        }
        return pts;
    }

    private static List<VectorPath> OrderPathsNearestNeighbor(List<VectorPath> source, double startX, double startY)
    {
        var remaining = new List<VectorPath>(source);
        var ordered = new List<VectorPath>(source.Count);
        double cx = startX, cy = startY;

        while (remaining.Count > 0)
        {
            int bestIdx = 0;
            double bestDist = double.PositiveInfinity;
            for (int i = 0; i < remaining.Count; i++)
            {
                if (remaining[i].Points.Count == 0) continue;
                var p = remaining[i].Points[0];
                double d = Hypot(p.X - cx, p.Y - cy);
                if (d < bestDist)
                {
                    bestDist = d;
                    bestIdx = i;
                }
            }

            var chosen = remaining[bestIdx];
            remaining.RemoveAt(bestIdx);
            ordered.Add(chosen);
            if (chosen.Points.Count > 0)
            {
                cx = chosen.Points[^1].X;
                cy = chosen.Points[^1].Y;
            }
        }
        return ordered;
    }

    private static double ResolveHeightMapSubStepMm(MachineProfile profile)
    {
        bool preferLocal = (profile.HeightMap?.UseTemporaryLocalMap ?? false) || (profile.LocalHeightMap?.Enabled ?? false);
        var grid = (preferLocal && profile.LocalHeightMap != null && profile.LocalHeightMap.ComputeStats().HasData)
            ? profile.LocalHeightMap
            : profile.HeightMap;
        if (grid == null)
            return 30.0;

        double stepX = grid.CountX > 1 && grid.SizeX > 0 ? grid.SizeX / (grid.CountX - 1) : 30.0;
        double stepY = grid.CountY > 1 && grid.SizeY > 0 ? grid.SizeY / (grid.CountY - 1) : 30.0;
        return Math.Clamp(Math.Min(stepX, stepY), 15.0, 50.0);
    }

    private static bool IsTangentialTool(CutOperationType op)
        => op is CutOperationType.OscillatingKnife or CutOperationType.CreasingWheel or CutOperationType.KissCut;

    private static double Hypot(double dx, double dy) => Math.Sqrt(dx * dx + dy * dy);

    public static double ComputeAngleDeg(Point2D from, Point2D to)
    {
        double deg = Math.Atan2(to.Y - from.Y, to.X - from.X) * 180.0 / Math.PI;
        return (deg % 360.0 + 360.0) % 360.0;
    }

    /// <summary>
    /// Unwraps nextWrappedDeg relative to previousDeg so the knife rotates along the shortest arc (max +-180 deg).
    /// </summary>
    public static double UnwrapAngleDeg(double previousDeg, double nextWrappedDeg)
    {
        double delta = ((nextWrappedDeg - previousDeg) % 360.0 + 540.0) % 360.0 - 180.0;
        return previousDeg + delta;
    }

    public static double AngularDifferenceDeg(double a, double b)
    {
        double diff = Math.Abs(a - b) % 360.0;
        return diff > 180.0 ? 360.0 - diff : diff;
    }
}
