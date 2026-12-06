using System;
using System.Collections.Generic;
using BladeFlow.Core.Config;
using BladeFlow.Core.Models;

namespace BladeFlow.Core.Calibration;

/// <summary>
/// Calibration formulas and test-pattern generators aligned with TPS Cutting Studio procedures
/// (AKI auto height compensation, pulse step test, camera/cutter offsets, pixel ratio, and V-Cut alignment).
/// </summary>
public static class CalibrationMath
{
    public static double ComputeAutoHeightCompensation(double manualMaxDepthMm, double autoMeasuredDepthMm)
        => Math.Round(manualMaxDepthMm - autoMeasuredDepthMm, 5);

    public static double ComputePulseStepCorrection(double currentPulseStep, double commandedMm, double measuredMm)
    {
        if (currentPulseStep <= 0)
            throw new ArgumentOutOfRangeException(nameof(currentPulseStep), "O valor actual de PulseStep deve ser positivo.");
        if (commandedMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(commandedMm), "A distância comandada deve ser positiva.");
        if (measuredMm <= 0.01)
            throw new ArgumentOutOfRangeException(nameof(measuredMm), "A distância medida deve ser superior a 0,01 mm.");

        return Math.Round(currentPulseStep * (commandedMm / measuredMm), 5);
    }

    public static (double OffsetX, double OffsetY) ComputeCameraOffsetToLight(
        double laserX,
        double laserY,
        double cameraX,
        double cameraY,
        double residualDxMm = 0.0,
        double residualDyMm = 0.0)
        => (
            Math.Round(cameraX - laserX + residualDxMm, 4),
            Math.Round(cameraY - laserY + residualDyMm, 4)
        );

    public static (double OffsetX, double OffsetY) ComputeCutterOffsetToLight(
        double cutCenterX,
        double cutCenterY,
        double cameraX,
        double cameraY,
        double cameraOffsetToLightX,
        double cameraOffsetToLightY,
        double residualDxMm = 0.0,
        double residualDyMm = 0.0)
        => (
            Math.Round((cameraX + residualDxMm - cameraOffsetToLightX) - cutCenterX, 4),
            Math.Round((cameraY + residualDyMm - cameraOffsetToLightY) - cutCenterY, 4)
        );

    public static double ComputePixelRatioMmPerPixel(double knownDiameterMm, double detectedRadiusPx)
    {
        if (knownDiameterMm <= 0.01)
            throw new ArgumentOutOfRangeException(nameof(knownDiameterMm), "O diâmetro de calibração deve ser superior a 0,01 mm.");
        if (detectedRadiusPx <= 0.01)
            throw new ArgumentOutOfRangeException(nameof(detectedRadiusPx), "O raio em píxeis deve ser superior a 0,01 px.");

        return Math.Round((knownDiameterMm * 0.5) / detectedRadiusPx, 6);
    }

    public static VectorDocument BuildTestCircleDocument(
        double centerX,
        double centerY,
        double diameterMm,
        int headIndex,
        int toolCode,
        double depthMm = 1.5,
        double speedMmPerSec = 15.0)
    {
        double radius = Math.Max(0.5, diameterMm * 0.5);
        const int segments = 36;
        var points = new List<Point2D>(segments + 1);
        for (int i = 0; i <= segments; i++)
        {
            double angle = (i / (double)segments) * Math.PI * 2.0;
            points.Add(new Point2D(
                Math.Round(centerX + radius * Math.Cos(angle), 4),
                Math.Round(centerY + radius * Math.Sin(angle), 4)));
        }

        return new VectorDocument
        {
            FileName = $"calibration_circle_{diameterMm:0.#}mm.dxf",
            Format = "CALIBRATION",
            Layers = new List<VectorLayer>
            {
                new()
                {
                    Name = "CAL_CIRCLE",
                    Operation = TpsToolCatalog.ToOperationType(toolCode),
                    ToolCode = toolCode,
                    HeadIndex = headIndex,
                    ColorHex = TpsToolCatalog.GetDefaultColor(toolCode),
                    SpeedMmPerSec = Math.Max(1.0, speedMmPerSec),
                    DepthMm = Math.Max(0.1, depthMm),
                    MaterialThicknessMm = Math.Max(0.1, depthMm),
                    CutThrough = true,
                    SafetyHeightMm = 5.0,
                    OvercutMm = 0.0,
                    Order = 0,
                    Visible = true,
                    Paths = new List<VectorPath> { new() { IsClosed = true, Points = points } }
                }
            }
        };
    }

    public static VectorDocument BuildVCutTestDocument(
        double originX,
        double originY,
        double lengthMm = 80.0,
        double spacingMm = 6.0,
        int headIndex = 0,
        double depthMm = 3.0,
        double speedMmPerSec = 10.0)
    {
        double len = Math.Clamp(lengthMm, 10.0, 500.0);
        double gap = Math.Clamp(spacingMm, 1.0, 50.0);

        return new VectorDocument
        {
            FileName = "vcut_eccentricity_test.dxf",
            Format = "CALIBRATION",
            Layers = new List<VectorLayer>
            {
                new()
                {
                    Name = "VCUT_TEST",
                    Operation = CutOperationType.OscillatingKnife,
                    ToolCode = 13,
                    HeadIndex = headIndex,
                    ColorHex = TpsToolCatalog.GetDefaultColor(13),
                    SpeedMmPerSec = Math.Max(1.0, speedMmPerSec),
                    DepthMm = Math.Max(0.2, depthMm),
                    MaterialThicknessMm = Math.Max(0.2, depthMm),
                    CutThrough = true,
                    SafetyHeightMm = 6.0,
                    OvercutMm = 0.0,
                    Order = 0,
                    Visible = true,
                    Paths = new List<VectorPath>
                    {
                        // Forward pass (0 deg) and return pass (180 deg) to diagnose Y-cross/gap & X-stagger
                        new() { IsClosed = false, Points = new List<Point2D> { new(originX, originY), new(originX + len, originY) } },
                        new() { IsClosed = false, Points = new List<Point2D> { new(originX + len, originY + gap), new(originX, originY + gap) } }
                    }
                }
            }
        };
    }
}
