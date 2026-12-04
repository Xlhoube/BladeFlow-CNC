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
        double safeZ = 10.0;
        double currentAngle = 0.0;

        foreach (var layer in activeLayers)
        {
            double speed = Math.Max(1.0, layer.SpeedMmPerSec);
            int passes = layer.Operation == CutOperationType.Router ? Math.Max(1, layer.Passes) : 1;
            double totalDepth = Math.Max(0.1, layer.DepthMm);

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

            // Nearest-neighbor ordering per layer to minimize rapid air travel
            var orderedPaths = OrderPathsNearestNeighbor(layer.Paths, curX, curY);

            foreach (var path in orderedPaths)
            {
                if (path.Points.Count < 2) continue;

                var pts = ApplyOvercutIfNeeded(path, layer);

                for (int pass = 1; pass <= passes; pass++)
                {
                    double passDepth = -(totalDepth * pass / passes);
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

                    double baseZ = applyHeightMap && profile.HeightMap != null
                        ? profile.HeightMap.SampleZ(start.X, start.Y)
                        : 0.0;

                    plan.Segments.Add(new MotionSegment
                    {
                        Type = MotionSegmentType.ToolDown,
                        X1 = start.X, Y1 = start.Y,
                        X2 = start.X, Y2 = start.Y,
                        Z = baseZ + passDepth,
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

                        double rawAngle = ComputeAngleDeg(p1, p2);
                        double angle = UnwrapAngleDeg(prevAngle, rawAngle);
                        double deltaAngle = AngularDifferenceDeg(prevAngle, angle);

                        if (i > 0 && IsTangentialTool(layer.Operation) && deltaAngle > largeAngleThreshold)
                        {
                            double cornerBaseZ = applyHeightMap && profile.HeightMap != null
                                ? profile.HeightMap.SampleZ(p1.X, p1.Y)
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
                                Z = cornerBaseZ + passDepth,
                                TangentialAngleDeg = angle,
                                SpeedMmPerSec = speed,
                                LayerId = layer.Id,
                                Operation = layer.Operation,
                                PassIndex = pass
                            });
                            plan.EstimatedDurationSec += 0.08;
                        }

                        double endBaseZ = applyHeightMap && profile.HeightMap != null
                            ? profile.HeightMap.SampleZ(p2.X, p2.Y)
                            : 0.0;

                        plan.Segments.Add(new MotionSegment
                        {
                            Type = MotionSegmentType.Cut,
                            X1 = p1.X, Y1 = p1.Y,
                            X2 = p2.X, Y2 = p2.Y,
                            Z = endBaseZ + passDepth,
                            TangentialAngleDeg = angle,
                            SpeedMmPerSec = speed,
                            LayerId = layer.Id,
                            Operation = layer.Operation,
                            PassIndex = pass
                        });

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
