using System;
using System.Collections.Generic;
using System.Linq;
using BladeFlow.Core.Models;

namespace BladeFlow.Core.Vision;

public sealed class AffineTransform2D
{
    public double A { get; set; } = 1.0;
    public double B { get; set; }
    public double Tx { get; set; }
    public double C { get; set; }
    public double D { get; set; } = 1.0;
    public double Ty { get; set; }

    public Point2D Apply(Point2D p)
        => new(A * p.X + B * p.Y + Tx, C * p.X + D * p.Y + Ty);
}

public sealed class AlignmentResult
{
    public bool Success { get; set; }
    public AffineTransform2D Transform { get; set; } = new();
    public double RotationDeg { get; set; }
    public double ScaleX { get; set; } = 1.0;
    public double ScaleY { get; set; } = 1.0;
    public double TranslationXMm { get; set; }
    public double TranslationYMm { get; set; }
    public double MaxResidualMm { get; set; }
    public double RmsErrorMm { get; set; }
    public int MarksUsed { get; set; }
    public string Message { get; set; } = string.Empty;
}

/// <summary>
/// Solves 2-point similarity or N>=3 least-squares 2D affine alignment from nominal-to-measured mark pairs.
/// </summary>
public static class ContourAlignmentSolver
{
    public static AlignmentResult Solve(IReadOnlyList<(Point2D Nominal, Point2D Measured)> pairs)
    {
        if (pairs == null || pairs.Count < 2)
        {
            return new AlignmentResult
            {
                Success = false,
                Message = "São necessárias pelo menos 2 marcas detectadas para alinhar o contorno."
            };
        }

        AffineTransform2D transform;
        if (pairs.Count == 2)
        {
            transform = SolveSimilarity2Point(pairs[0], pairs[1]);
        }
        else
        {
            var solved = SolveLeastSquaresAffine(pairs);
            if (solved == null)
            {
                return new AlignmentResult
                {
                    Success = false,
                    Message = "Marcas colineares — impossível resolver transformação afim."
                };
            }
            transform = solved;
        }

        double sumSq = 0.0;
        double maxErr = 0.0;
        foreach (var (nom, meas) in pairs)
        {
            var pred = transform.Apply(nom);
            double err = Math.Sqrt((pred.X - meas.X) * (pred.X - meas.X) + (pred.Y - meas.Y) * (pred.Y - meas.Y));
            sumSq += err * err;
            if (err > maxErr) maxErr = err;
        }

        double scaleX = Math.Sqrt(transform.A * transform.A + transform.C * transform.C);
        double scaleY = Math.Sqrt(transform.B * transform.B + transform.D * transform.D);
        double rotDeg = Math.Atan2(transform.C, transform.A) * 180.0 / Math.PI;

        return new AlignmentResult
        {
            Success = true,
            Transform = transform,
            RotationDeg = rotDeg,
            ScaleX = scaleX,
            ScaleY = scaleY,
            TranslationXMm = transform.Tx,
            TranslationYMm = transform.Ty,
            MaxResidualMm = maxErr,
            RmsErrorMm = Math.Sqrt(sumSq / pairs.Count),
            MarksUsed = pairs.Count,
            Message = $"Alinhamento concluído ({pairs.Count} marcas · erro máx. {maxErr:0.000} mm)"
        };
    }

    public static VectorDocument ApplyToDocument(VectorDocument source, AffineTransform2D transform)
    {
        var cloned = new VectorDocument
        {
            FileName = source.FileName,
            Format = source.Format,
            RegistrationMarks = source.RegistrationMarks.Select(m =>
            {
                var p = transform.Apply(new Point2D(m.X, m.Y));
                return new RegistrationMark
                {
                    Id = m.Id,
                    X = p.X,
                    Y = p.Y,
                    RadiusMm = m.RadiusMm,
                    Detected = m.Detected,
                    MeasuredX = m.MeasuredX,
                    MeasuredY = m.MeasuredY
                };
            }).ToList(),
            Layers = source.Layers.Select(l => new VectorLayer
            {
                Id = l.Id,
                Name = l.Name,
                ColorHex = l.ColorHex,
                Operation = l.Operation,
                ToolCode = l.ToolCode,
                HeadIndex = l.HeadIndex,
                SpeedMmPerSec = l.SpeedMmPerSec,
                DepthMm = l.DepthMm,
                MaterialThicknessMm = l.MaterialThicknessMm,
                CutThrough = l.CutThrough,
                AdditionalDepthMm = l.AdditionalDepthMm,
                SafetyHeightMm = l.SafetyHeightMm,
                Passes = l.Passes,
                StepDepthMm = l.StepDepthMm,
                LastPassEnabled = l.LastPassEnabled,
                LastPassDepthMm = l.LastPassDepthMm,
                OvercutMm = l.OvercutMm,
                ReverseDirection = l.ReverseDirection,
                OffsetMode = l.OffsetMode,
                ToolDiameterMm = l.ToolDiameterMm,
                Visible = l.Visible,
                Order = l.Order,
                Paths = l.Paths.Select(path => new VectorPath
                {
                    IsClosed = path.IsClosed,
                    Points = path.Points.Select(transform.Apply).ToList()
                }).ToList()
            }).ToList()
        };
        return cloned;
    }

    private static AffineTransform2D SolveSimilarity2Point(
        (Point2D Nominal, Point2D Measured) p0,
        (Point2D Nominal, Point2D Measured) p1)
    {
        double dxN = p1.Nominal.X - p0.Nominal.X;
        double dyN = p1.Nominal.Y - p0.Nominal.Y;
        double dxM = p1.Measured.X - p0.Measured.X;
        double dyM = p1.Measured.Y - p0.Measured.Y;

        double lenN2 = dxN * dxN + dyN * dyN;
        if (lenN2 < 1e-9)
        {
            return new AffineTransform2D
            {
                Tx = p0.Measured.X - p0.Nominal.X,
                Ty = p0.Measured.Y - p0.Nominal.Y
            };
        }

        double a = (dxN * dxM + dyN * dyM) / lenN2;
        double c = (dxN * dyM - dyN * dxM) / lenN2;
        double b = -c;
        double d = a;
        double tx = p0.Measured.X - (a * p0.Nominal.X + b * p0.Nominal.Y);
        double ty = p0.Measured.Y - (c * p0.Nominal.X + d * p0.Nominal.Y);

        return new AffineTransform2D { A = a, B = b, Tx = tx, C = c, D = d, Ty = ty };
    }

    private static AffineTransform2D? SolveLeastSquaresAffine(IReadOnlyList<(Point2D Nominal, Point2D Measured)> pairs)
    {
        double[,] ata = new double[3, 3];
        double[] atbX = new double[3];
        double[] atbY = new double[3];

        foreach (var (nom, meas) in pairs)
        {
            double[] row = { nom.X, nom.Y, 1.0 };
            for (int r = 0; r < 3; r++)
            {
                for (int c = 0; c < 3; c++)
                    ata[r, c] += row[r] * row[c];
                atbX[r] += row[r] * meas.X;
                atbY[r] += row[r] * meas.Y;
            }
        }

        var solX = Solve3x3(ata, atbX);
        var solY = Solve3x3(ata, atbY);
        if (solX == null || solY == null) return null;

        return new AffineTransform2D
        {
            A = solX[0], B = solX[1], Tx = solX[2],
            C = solY[0], D = solY[1], Ty = solY[2]
        };
    }

    private static double[]? Solve3x3(double[,] matrix, double[] rhs)
    {
        double[,] m = (double[,])matrix.Clone();
        double[] b = (double[])rhs.Clone();

        for (int col = 0; col < 3; col++)
        {
            int pivot = col;
            double maxVal = Math.Abs(m[col, col]);
            for (int row = col + 1; row < 3; row++)
            {
                if (Math.Abs(m[row, col]) > maxVal)
                {
                    maxVal = Math.Abs(m[row, col]);
                    pivot = row;
                }
            }
            if (maxVal < 1e-12) return null;

            if (pivot != col)
            {
                for (int k = 0; k < 3; k++)
                    (m[col, k], m[pivot, k]) = (m[pivot, k], m[col, k]);
                (b[col], b[pivot]) = (b[pivot], b[col]);
            }

            double diag = m[col, col];
            for (int k = col; k < 3; k++) m[col, k] /= diag;
            b[col] /= diag;

            for (int row = 0; row < 3; row++)
            {
                if (row == col) continue;
                double factor = m[row, col];
                for (int k = col; k < 3; k++) m[row, k] -= factor * m[col, k];
                b[row] -= factor * b[col];
            }
        }

        return b;
    }
}
