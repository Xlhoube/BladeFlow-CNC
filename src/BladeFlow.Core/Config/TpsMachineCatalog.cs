using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BladeFlow.Core.Models;

namespace BladeFlow.Core.Config;

public sealed record CatalogTableSize(
    string Id,
    string Code,
    string Label,
    double WidthMm,
    double HeightMm,
    string Notes);

public sealed record CatalogFamily(
    string FamilyCode,
    string DisplayName,
    MachineModelType ModelType,
    string Subtitle,
    string Highlights,
    IReadOnlyList<CatalogTableSize> StandardSizes);

/// <summary>
/// Built-in catalog of TPS machine families (X9, S2, CZ), standard & custom table sizes,
/// and automatic detection of local TPSParameters folders.
/// </summary>
public static class TpsMachineCatalog
{
    public const double MinTableSizeMm = 200.0;
    public const double MaxTableSizeMm = 6000.0;
    public const int MinVacuumZonesX = 1;
    public const int MaxVacuumZonesX = 8;
    public const int MinVacuumZonesY = 1;
    public const int MaxVacuumZonesY = 4;

    private static readonly IReadOnlyList<CatalogFamily> Families = new List<CatalogFamily>
    {
        new(
            "X9",
            "TPS X9",
            MachineModelType.X9_2516,
            "Corte Digital Flatbed Industrial",
            "Tripla Cabeça · Router 1.8 kW (60 000 RPM) · 6 Zonas Vácuo · Tapete · AKI · CCD",
            new List<CatalogTableSize>
            {
                new("x9-1612", "X9-1612", "1600 × 1200 mm", 1600, 1200, "Compacta industrial"),
                new("x9-2516", "X9-2516", "2500 × 1600 mm", 2500, 1600, "Formato standard 2.5 × 1.6 m"),
                new("x9-2525", "X9-2525", "2500 × 2500 mm", 2500, 2500, "Mesa quadrada ampla"),
                new("x9-3020", "X9-3020", "3000 × 2000 mm", 3000, 2000, "Grande formato 3 × 2 m"),
                new("x9-3225", "X9-3225", "3200 × 2500 mm", 3200, 2500, "Produção contínua extra-larga")
            }),
        new(
            "S2",
            "TPS S2 / S2+",
            MachineModelType.S2,
            "Corte Digital c/ Alimentação Automática",
            "Cabeça Dupla · Alimentador Automático Folha/Rolo · EOT/UCT · CCD",
            new List<CatalogTableSize>
            {
                new("s2-4060", "S2+ 4060", "600 × 400 mm", 600, 400, "Espessura até 10 mm"),
                new("s2-6090", "S2+ 6090", "900 × 600 mm", 900, 600, "Espessura até 20 mm"),
                new("s2-9062", "S2 9062", "900 × 620 mm", 900, 620, "Curso estendido 900×620")
            }),
        new(
            "CZ",
            "TPS CZ",
            MachineModelType.CZ,
            "Router CNC Multifuncional Híbrida",
            "Spindle Refrigerado a Água 2.2–4.5 kW + Faca Oscilante (EOT/POT) · AKI · CCD · ±0.05 mm",
            new List<CatalogTableSize>
            {
                new("cz-2513", "CZ-2513 (C-2513Z)", "2500 × 1300 mm", 2500, 1300, "Chapa standard 1.3 × 2.5 m"),
                new("cz-2516", "CZ-2516 (C-2516Z)", "2500 × 1600 mm", 2500, 1600, "Formato híbrido 2.5 × 1.6 m"),
                new("cz-2525", "CZ-2525 (C-2525Z)", "2500 × 2500 mm", 2500, 2500, "Mesa larga rígidos/espumas"),
                new("cz-3020", "CZ-3020 (C-3020Z)", "3000 × 2000 mm", 3000, 2000, "Grande formato 3 × 2 m")
            })
    };

    public static IReadOnlyList<CatalogFamily> GetFamilies() => Families;

    public static string InferFamily(MachineModelType modelType) => modelType switch
    {
        MachineModelType.S2 => "S2",
        MachineModelType.CZ => "CZ",
        _ => "X9"
    };

    public static string NormalizeOriginPosition(string? raw, string fallback = "RightBottom")
    {
        if (string.IsNullOrWhiteSpace(raw))
            return NormalizeOriginFallback(fallback);

        return raw.Trim().ToLowerInvariant() switch
        {
            "0" or "leftbottom" or "bottomleft" => "LeftBottom",
            "1" or "rightbottom" or "bottomright" => "RightBottom",
            "2" or "lefttop" or "topleft" => "LeftTop",
            "3" or "righttop" or "topright" => "RightTop",
            _ => NormalizeOriginFallback(fallback)
        };
    }

    private static string NormalizeOriginFallback(string? fallback) =>
        (fallback ?? "RightBottom").Trim().ToLowerInvariant() switch
        {
            "0" or "leftbottom" or "bottomleft" => "LeftBottom",
            "2" or "lefttop" or "topleft" => "LeftTop",
            "3" or "righttop" or "topright" => "RightTop",
            _ => "RightBottom"
        };

    public static (int Cols, int Rows) NormalizeVacuumGrid(int cols, int rows)
        => (Math.Clamp(cols, MinVacuumZonesX, MaxVacuumZonesX),
            Math.Clamp(rows, MinVacuumZonesY, MaxVacuumZonesY));

    public static (int Cols, int Rows) ComputeDefaultVacuumGrid(double tableWidthMm, double tableHeightMm)
    {
        int cols = tableWidthMm switch
        {
            < 800.0 => 1,
            < 1800.0 => 2,
            < 2800.0 => 3,
            < 3800.0 => 4,
            < 4800.0 => 5,
            _ => 6
        };

        int rows = tableHeightMm switch
        {
            < 900.0 => 1,
            < 2100.0 => 2,
            < 3200.0 => 3,
            _ => 4
        };

        return (cols, rows);
    }

    public static int GetVacuumZoneCount(MachineProfile profile)
    {
        (int c, int r) = NormalizeVacuumGrid(
            profile.VacuumZonesX > 0 ? profile.VacuumZonesX : 2,
            profile.VacuumZonesY > 0 ? profile.VacuumZonesY : 2);
        return c * r;
    }

    public static List<MachineProfile> BuildBuiltInProfiles(string? samplesRoot = null, string? parameterLibraryRoot = null)
    {
        var x9Template = LoadBaseTemplate("X9", samplesRoot, parameterLibraryRoot);
        var s2Template = LoadBaseTemplate("S2", samplesRoot, parameterLibraryRoot);
        var czTemplate = LoadBaseTemplate("CZ", samplesRoot, parameterLibraryRoot);

        var profiles = new List<MachineProfile>();
        foreach (var fam in Families)
        {
            var baseTpl = fam.FamilyCode switch
            {
                "S2" => s2Template,
                "CZ" => czTemplate,
                _ => x9Template
            };

            foreach (var sz in fam.StandardSizes)
            {
                var p = CloneProfileForSize(
                    baseTpl,
                    sz.Id,
                    $"TPS {sz.Code} ({sz.WidthMm:0}×{sz.HeightMm:0})",
                    fam.FamilyCode,
                    fam.ModelType,
                    sz.WidthMm,
                    sz.HeightMm,
                    isCatalogPreset: true);
                profiles.Add(p);
            }
        }

        return profiles;
    }

    public static MachineProfile CreateCustomSizeProfile(
        string familyCode,
        double widthMm,
        double heightMm,
        string? customName = null,
        string? samplesRoot = null,
        string? parameterLibraryRoot = null)
    {
        string normFam = NormalizeFamilyCode(familyCode);
        double w = Math.Round(Math.Clamp(widthMm, MinTableSizeMm, MaxTableSizeMm), 1);
        double h = Math.Round(Math.Clamp(heightMm, MinTableSizeMm, MaxTableSizeMm), 1);

        var baseTpl = LoadBaseTemplate(normFam, samplesRoot, parameterLibraryRoot);

        var modelType = normFam switch
        {
            "S2" => MachineModelType.S2,
            "CZ" => MachineModelType.CZ,
            _ => MachineModelType.X9_2516
        };

        int wInt = (int)Math.Round(w);
        int hInt = (int)Math.Round(h);
        string id = $"custom-{normFam.ToLowerInvariant()}-{wInt}x{hInt}";
        string name = string.IsNullOrWhiteSpace(customName)
            ? $"TPS {normFam} Personalizada ({wInt}×{hInt})"
            : customName.Trim();

        return CloneProfileForSize(
            baseTpl,
            id,
            name,
            normFam,
            modelType,
            w,
            h,
            isCatalogPreset: false);
    }

    public static List<string> AutoDetectTpsFolders(IEnumerable<string>? extraCandidateDirs = null)
    {
        var candidates = new List<string>
        {
            @"C:\TPS\TPSParameters",
            @"C:\TPSStudio\TPSParameters",
            @"C:\TPSCuttingStudio\TPSParameters",
            @"D:\TPS\TPSParameters"
        };

        if (extraCandidateDirs != null)
            candidates.AddRange(extraCandidateDirs);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();

        foreach (string raw in candidates)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            string full;
            try
            {
                full = Path.GetFullPath(raw.Trim());
            }
            catch
            {
                continue;
            }

            if (!seen.Add(full))
                continue;

            if (Directory.Exists(full) && File.Exists(Path.Combine(full, "EightAxis.ini")))
            {
                result.Add(full);
            }
        }

        return result;
    }

    private static string NormalizeFamilyCode(string? familyCode)
    {
        if (string.IsNullOrWhiteSpace(familyCode))
            return "X9";

        string upper = familyCode.Trim().ToUpperInvariant();
        if (upper.StartsWith("S2", StringComparison.Ordinal))
            return "S2";
        if (upper.StartsWith("CZ", StringComparison.Ordinal))
            return "CZ";
        return "X9";
    }

    private static MachineProfile LoadBaseTemplate(string familyCode, string? samplesRoot, string? parameterLibraryRoot)
    {
        string? effectiveParamLib = parameterLibraryRoot;
        if (string.IsNullOrWhiteSpace(effectiveParamLib) && !string.IsNullOrWhiteSpace(samplesRoot))
        {
            string? parent = Directory.GetParent(samplesRoot.TrimEnd('\\', '/'))?.FullName;
            if (!string.IsNullOrWhiteSpace(parent))
            {
                string sibling = Path.Combine(parent, "Parameter Library");
                if (Directory.Exists(sibling))
                    effectiveParamLib = sibling;
            }
        }

        string sub = familyCode switch
        {
            "S2" => "TPSParameters_S2",
            "CZ" => "TPSParameters_CZ",
            _ => "TPSParameters_X9"
        };

        var candidateDirs = new List<string>();
        if (!string.IsNullOrWhiteSpace(effectiveParamLib))
            candidateDirs.Add(Path.Combine(effectiveParamLib, sub));
        if (!string.IsNullOrWhiteSpace(samplesRoot) && familyCode != "CZ")
            candidateDirs.Add(Path.Combine(samplesRoot, sub));

        foreach (string dir in candidateDirs)
        {
            if (Directory.Exists(dir) && File.Exists(Path.Combine(dir, "EightAxis.ini")))
            {
                try
                {
                    var loaded = TpsParametersParser.LoadFromDirectory(dir);
                    if (familyCode == "CZ")
                    {
                        loaded.ModelType = MachineModelType.CZ;
                        loaded.ModelFamily = "CZ";
                        loaded.Features.Router = true;
                        loaded.Features.CameraEnabled = true;
                        loaded.Features.GcodeFunction = true;
                        if (loaded.Materials.Count == 0)
                            loaded.Materials = GetDefaultCzMaterials();
                    }
                    return loaded;
                }
                catch
                {
                    // Fall back to next candidate or deterministic defaults below.
                }
            }
        }

        return familyCode switch
        {
            "S2" => BuildDefaultS2Template(),
            "CZ" => BuildCzBaseTemplate(LoadBaseTemplate("X9", samplesRoot, parameterLibraryRoot)),
            _ => BuildDefaultX9Template()
        };
    }

    private static List<MaterialPreset> GetDefaultCzMaterials() => new()
    {
        new() { Name = "Acrílico_5mm", ThicknessMm = 5.0, CuttingSpeedMmPerSec = 18, ToolIndex = 2, DepthAddMm = 0.3 },
        new() { Name = "Dibond_ACM_3mm", ThicknessMm = 3.0, CuttingSpeedMmPerSec = 22, ToolIndex = 2, DepthAddMm = 0.2 },
        new() { Name = "MDF_12mm", ThicknessMm = 12.0, CuttingSpeedMmPerSec = 14, ToolIndex = 2, DepthAddMm = 0.4 },
        new() { Name = "PVC_Expandido_10mm", ThicknessMm = 10.0, CuttingSpeedMmPerSec = 24, ToolIndex = 1, DepthAddMm = 0.3 },
        new() { Name = "EVA_Espuma_20mm", ThicknessMm = 20.0, CuttingSpeedMmPerSec = 28, ToolIndex = 1, DepthAddMm = 0.5 },
        new() { Name = "Canelado_3mm", ThicknessMm = 3.0, CuttingSpeedMmPerSec = 35, ToolIndex = 0, DepthAddMm = 0.2 }
    };

    private static MachineProfile BuildDefaultX9Template() => new()
    {
        Id = "x9-2516",
        Name = "TPS X9-2516 (2500×1600)",
        ModelType = MachineModelType.X9_2516,
        ModelFamily = "X9",
        TableWidthMm = 2500,
        TableHeightMm = 1600,
        VacuumZonesX = 3,
        VacuumZonesY = 2,
        OriginPosition = "RightBottom",
        FactoryOriginPosition = "RightBottom",
        CutterMode = CutterMode.TripleHead,
        AutoToolHeightX = 10,
        AutoToolHeightY = -40,
        LargeAngleDeg = 15,
        PublicAcc = 2.0,
        CreasingHeightStepMm = 1.0,
        CorrugationDirection = "Y",
        Features = new MachineFeatures
        {
            AirDivision = true,
            Router = true,
            TapeFunction = true,
            GcodeFunction = true,
            CameraEnabled = true,
            HasHeightMapSensor = true
        },
        Axes = new List<AxisConfig>
        {
            new() { Index = 0, Name = "X1", PulseStep = 119.873, MaxTravel = 2560, MinTravel = 0, HomingSpeed = 7, MachiningSpeed = 15, ManualAcc = 1, ManualDec = 0.8 },
            new() { Index = 1, Name = "Y", PulseStep = 200, MaxTravel = 1620, MinTravel = 0, HomingSpeed = 4, MachiningSpeed = 15, ManualAcc = 1, ManualDec = 0.8 },
            new() { Index = 2, Name = "Z", PulseStep = 200, MaxTravel = 120, MinTravel = 0, HomingSpeed = 1, MachiningSpeed = 2, ManualAcc = 1, ManualDec = 0.8 },
            new() { Index = 3, Name = "A (Rot)", PulseStep = 10, MaxTravel = 36000, MinTravel = -36000, HomingSpeed = 5, MachiningSpeed = 10, ManualAcc = 0.5, ManualDec = 0.5 },
            new() { Index = 7, Name = "Conveyor", PulseStep = 10, MaxTravel = 100000, MinTravel = -100000, HomingSpeed = 2, MachiningSpeed = 40, ManualAcc = 0.5, ManualDec = 0.5 }
        },
        Cutters = new List<CutterHeadConfig>
        {
            new() { Index = 0, CurrentTool = 0, ColorHex = TpsToolCatalog.GetDefaultColor(0), OffsetToLightX = -65.6, OffsetToLightY = 186.2, CuttingSpeed = 30, MaximalDepth = 6.8, Sequence = 4, Active = true },
            new() { Index = 1, CurrentTool = 6, ColorHex = TpsToolCatalog.GetDefaultColor(6), OffsetToLightX = -65.57, OffsetToLightY = 111.01, CuttingSpeed = 20, MaximalDepth = 12, Sequence = 3, Active = true },
            new() { Index = 2, CurrentTool = 13, ColorHex = TpsToolCatalog.GetDefaultColor(13), OffsetToLightX = -65.06, OffsetToLightY = 28.94, CuttingSpeed = 15, MaximalDepth = 19.97, Sequence = 2, Active = true }
        },
        ToolColors = TpsToolCatalog.BuildDefaultToolColors(),
        Ports = new PortMapping
        {
            StopPort = 3,
            CollisionAvoidancePort = 1,
            VacuumPumpPort = 1,
            SpindlePort = 0,
            PenPort = 16,
            TapeCutPort = 16,
            AutoHeightPort = 1,
            VCutPort = 8,
            LaserPort = 5,
            BlowbackPort = 10,
            VacuumZonePorts = new List<int> { 6, 7, 8, 9, 10, 11 }
        },
        Materials = new List<MaterialPreset>
        {
            new() { Name = "Cartao_0.5000", ThicknessMm = 0.5, CuttingSpeedMmPerSec = 30, ToolIndex = 0, DepthAddMm = 0 },
            new() { Name = "Canelado_3.0000", ThicknessMm = 3.0, CuttingSpeedMmPerSec = 25, ToolIndex = 1, DepthAddMm = 0.2 },
            new() { Name = "Vinil_KissCut_0.2", ThicknessMm = 0.2, CuttingSpeedMmPerSec = 45, ToolIndex = 0, DepthAddMm = 0 },
            new() { Name = "PVC_Expandido_5mm", ThicknessMm = 5.0, CuttingSpeedMmPerSec = 15, ToolIndex = 2, DepthAddMm = 0.3 }
        },
        Camera = new CameraConfig { RadiusPt0 = 47, Threshold0 = 80, Exposure = 17800, Gain = 5, FrameRate = 60 }
    };

    private static MachineProfile BuildDefaultS2Template() => new()
    {
        Id = "s2-6090",
        Name = "TPS S2+ 6090 (900×600)",
        ModelType = MachineModelType.S2,
        ModelFamily = "S2",
        TableWidthMm = 900,
        TableHeightMm = 600,
        VacuumZonesX = 2,
        VacuumZonesY = 1,
        OriginPosition = "RightBottom",
        FactoryOriginPosition = "RightBottom",
        CutterMode = CutterMode.DualHead,
        AutoToolHeightX = 10,
        AutoToolHeightY = -42,
        LargeAngleDeg = 15,
        PublicAcc = 2.0,
        CreasingHeightStepMm = 1.0,
        CorrugationDirection = "Y",
        Features = new MachineFeatures
        {
            AirDivision = true,
            Router = false,
            TapeFunction = true,
            GcodeFunction = true,
            CameraEnabled = true,
            HasHeightMapSensor = false
        },
        Axes = new List<AxisConfig>
        {
            new() { Index = 0, Name = "X1", PulseStep = 200, MaxTravel = 960, MinTravel = -115, HomingSpeed = 4, MachiningSpeed = 15, ManualAcc = 1, ManualDec = 0.8 },
            new() { Index = 1, Name = "Y", PulseStep = 200, MaxTravel = 620, MinTravel = -180, HomingSpeed = 4, MachiningSpeed = 15, ManualAcc = 1, ManualDec = 0.8 },
            new() { Index = 2, Name = "Z", PulseStep = 200, MaxTravel = 120, MinTravel = 0, HomingSpeed = 1, MachiningSpeed = 2, ManualAcc = 1, ManualDec = 0.8 },
            new() { Index = 3, Name = "A (Rot)", PulseStep = 10, MaxTravel = 36000, MinTravel = -36000, HomingSpeed = 5, MachiningSpeed = 10, ManualAcc = 0.5, ManualDec = 0.5 },
            new() { Index = 7, Name = "Conveyor", PulseStep = 10, MaxTravel = 100000, MinTravel = -100000, HomingSpeed = 2, MachiningSpeed = 40, ManualAcc = 0.5, ManualDec = 0.5 }
        },
        Cutters = new List<CutterHeadConfig>
        {
            new() { Index = 0, CurrentTool = 0, ColorHex = TpsToolCatalog.GetDefaultColor(0), OffsetToLightX = -58.2, OffsetToLightY = 142.0, CuttingSpeed = 35, MaximalDepth = 10.0, Sequence = 1, Active = true },
            new() { Index = 1, CurrentTool = 1, ColorHex = TpsToolCatalog.GetDefaultColor(1), OffsetToLightX = -58.0, OffsetToLightY = 72.5, CuttingSpeed = 25, MaximalDepth = 20.0, Sequence = 2, Active = true }
        },
        ToolColors = TpsToolCatalog.BuildDefaultToolColors(),
        Ports = new PortMapping
        {
            StopPort = 3,
            CollisionAvoidancePort = 1,
            VacuumPumpPort = 1,
            SpindlePort = 0,
            PenPort = 16,
            TapeCutPort = 16,
            LaserPort = 13,
            VacuumZonePorts = new List<int> { 6, 7 }
        },
        Materials = new List<MaterialPreset>
        {
            new() { Name = "Cartolina_350g", ThicknessMm = 0.4, CuttingSpeedMmPerSec = 40, ToolIndex = 0, DepthAddMm = 0 },
            new() { Name = "Autocolante_Vinil", ThicknessMm = 0.2, CuttingSpeedMmPerSec = 50, ToolIndex = 0, DepthAddMm = 0 },
            new() { Name = "Microcanelado_1.5mm", ThicknessMm = 1.5, CuttingSpeedMmPerSec = 30, ToolIndex = 1, DepthAddMm = 0.2 },
            new() { Name = "K-Line_5mm", ThicknessMm = 5.0, CuttingSpeedMmPerSec = 20, ToolIndex = 1, DepthAddMm = 0.3 }
        },
        Camera = new CameraConfig { RadiusPt0 = 45, Threshold0 = 80, Exposure = 16500, Gain = 5, FrameRate = 60 }
    };

    private static MachineProfile BuildCzBaseTemplate(MachineProfile x9Base)
    {
        var cz = CloneProfile(x9Base);
        cz.Id = "cz-2513";
        cz.Name = "TPS CZ-2513 (C-2513Z) (2500×1300)";
        cz.ModelType = MachineModelType.CZ;
        cz.ModelFamily = "CZ";
        cz.TableWidthMm = 2500;
        cz.TableHeightMm = 1300;
        (cz.VacuumZonesX, cz.VacuumZonesY) = ComputeDefaultVacuumGrid(cz.TableWidthMm, cz.TableHeightMm);
        cz.VacuumZonesIsManualOverride = false;
        cz.OriginPosition = "LeftBottom";
        cz.FactoryOriginPosition = "LeftBottom";
        cz.CutterMode = CutterMode.TripleHead;
        cz.Features = new MachineFeatures
        {
            AirDivision = true,
            Router = true,
            TapeFunction = false,
            GcodeFunction = true,
            CameraEnabled = true,
            HasHeightMapSensor = true
        };
        if (cz.Ports.VacuumZonePorts.Count < 6)
            cz.Ports.VacuumZonePorts = new List<int> { 6, 7, 8, 9, 10, 11 };
        if (cz.Ports.LaserPort <= 0)
            cz.Ports.LaserPort = 4;

        cz.Materials = GetDefaultCzMaterials();
        return cz;
    }

    private static MachineProfile CloneProfileForSize(
        MachineProfile src,
        string id,
        string name,
        string familyCode,
        MachineModelType modelType,
        double widthMm,
        double heightMm,
        bool isCatalogPreset)
    {
        var copy = CloneProfile(src);
        copy.Id = id;
        copy.Name = name;
        copy.ModelFamily = familyCode;
        copy.ModelType = modelType;
        copy.TableWidthMm = widthMm;
        copy.TableHeightMm = heightMm;
        (copy.VacuumZonesX, copy.VacuumZonesY) = ComputeDefaultVacuumGrid(widthMm, heightMm);
        copy.VacuumZonesIsManualOverride = false;
        copy.IsCatalogPreset = isCatalogPreset;
        copy.IsAutoDetected = false;
        copy.SourceFolderPath = isCatalogPreset ? src.SourceFolderPath : string.Empty;
        copy.ConfigFingerprint = isCatalogPreset ? src.ConfigFingerprint : string.Empty;
        copy.Features.HasHeightMapSensor =
            modelType is MachineModelType.X9_2516 or MachineModelType.CZ &&
            Math.Max(widthMm, heightMm) >= 1600.0;

        foreach (var axis in copy.Axes)
        {
            if (axis.Index == 0 || axis.Name.StartsWith("X", StringComparison.OrdinalIgnoreCase))
                axis.MaxTravel = widthMm + 60.0;
            else if (axis.Index == 1 || axis.Name.StartsWith("Y", StringComparison.OrdinalIgnoreCase))
                axis.MaxTravel = heightMm + 20.0;
        }

        return copy;
    }

    private static MachineProfile CloneProfile(MachineProfile src)
    {
        return new MachineProfile
        {
            Id = src.Id,
            Name = src.Name,
            ModelType = src.ModelType,
            ModelFamily = src.ModelFamily,
            TableWidthMm = src.TableWidthMm,
            TableHeightMm = src.TableHeightMm,
            VacuumZonesX = src.VacuumZonesX,
            VacuumZonesY = src.VacuumZonesY,
            VacuumZonesIsManualOverride = src.VacuumZonesIsManualOverride,
            OriginPosition = src.OriginPosition,
            FactoryOriginPosition = string.IsNullOrWhiteSpace(src.FactoryOriginPosition)
                ? NormalizeOriginPosition(src.OriginPosition)
                : NormalizeOriginPosition(src.FactoryOriginPosition),
            OriginIsManualOverride = src.OriginIsManualOverride,
            CutterMode = src.CutterMode,
            AutoToolHeightX = src.AutoToolHeightX,
            AutoToolHeightY = src.AutoToolHeightY,
            LargeAngleDeg = src.LargeAngleDeg,
            PublicAcc = src.PublicAcc,
            CreasingHeightStepMm = src.CreasingHeightStepMm,
            CorrugationDirection = string.IsNullOrWhiteSpace(src.CorrugationDirection) ? "Y" : src.CorrugationDirection,
            VCutSideCompensationMm = src.VCutSideCompensationMm,
            TableOriginX = src.TableOriginX,
            TableOriginY = src.TableOriginY,
            SourceFolderPath = src.SourceFolderPath,
            ConfigFingerprint = src.ConfigFingerprint,
            TpsMachineTypeCode = src.TpsMachineTypeCode,
            IsCatalogPreset = src.IsCatalogPreset,
            IsAutoDetected = src.IsAutoDetected,
            NestingDefaults = new NestingDefaultsConfig
            {
                SheetMarginMm = src.NestingDefaults?.SheetMarginMm ?? 10.0,
                PartSpacingMm = src.NestingDefaults?.PartSpacingMm ?? 5.0,
                PartInPart = src.NestingDefaults?.PartInPart ?? true,
                LoadedFromFile = src.NestingDefaults?.LoadedFromFile ?? false
            },
            Features = new MachineFeatures
            {
                AirDivision = src.Features.AirDivision,
                Router = src.Features.Router,
                TapeFunction = src.Features.TapeFunction,
                GcodeFunction = src.Features.GcodeFunction,
                CameraEnabled = src.Features.CameraEnabled,
                HasHeightMapSensor = src.Features.HasHeightMapSensor
            },
            Axes = src.Axes.Select(a => new AxisConfig
            {
                Index = a.Index,
                Name = a.Name,
                PulseStep = a.PulseStep,
                EncodePulseStep = a.EncodePulseStep,
                Backlash = a.Backlash,
                HomeOffset = a.HomeOffset,
                MaxTravel = a.MaxTravel,
                MinTravel = a.MinTravel,
                HomingSpeed = a.HomingSpeed,
                MachiningSpeed = a.MachiningSpeed,
                DirFlag = a.DirFlag,
                HomeDir = a.HomeDir,
                ManualAcc = a.ManualAcc,
                ManualDec = a.ManualDec
            }).ToList(),
            Cutters = src.Cutters.Select(c => c.Clone()).ToList(),
            ToolColors = new Dictionary<int, string>(src.ToolColors),
            Ports = new PortMapping
            {
                StopPort = src.Ports.StopPort,
                PausePort = src.Ports.PausePort,
                CollisionAvoidancePort = src.Ports.CollisionAvoidancePort,
                VacuumPumpPort = src.Ports.VacuumPumpPort,
                DualVacuumPumpPort = src.Ports.DualVacuumPumpPort,
                SpindlePort = src.Ports.SpindlePort,
                PenPort = src.Ports.PenPort,
                TapeCutPort = src.Ports.TapeCutPort,
                AutoHeightPort = src.Ports.AutoHeightPort,
                VCutPort = src.Ports.VCutPort,
                LaserPort = src.Ports.LaserPort,
                BlowbackPort = src.Ports.BlowbackPort,
                VacuumZonePorts = src.Ports.VacuumZonePorts.ToList()
            },
            Materials = src.Materials.Select(m => new MaterialPreset
            {
                Name = m.Name,
                ThicknessMm = m.ThicknessMm,
                CuttingSpeedMmPerSec = m.CuttingSpeedMmPerSec,
                ToolIndex = m.ToolIndex,
                DepthAddMm = m.DepthAddMm,
                TotalDepthMm = m.TotalDepthMm,
                StepDepthMm = m.StepDepthMm
            }).ToList(),
            Tools = src.Tools.Select(t => new ToolInfoRecord
            {
                Name = t.Name,
                ToolIndex = t.ToolIndex,
                HeightMm = t.HeightMm,
                RadiusMm = t.RadiusMm,
                EccentricX = t.EccentricX,
                EccentricY = t.EccentricY,
                InclinedAngle = t.InclinedAngle
            }).ToList(),
            Camera = new CameraConfig
            {
                RadiusPt0 = src.Camera.RadiusPt0,
                Threshold0 = src.Camera.Threshold0,
                Exposure = src.Camera.Exposure,
                Gain = src.Camera.Gain,
                FrameRate = src.Camera.FrameRate,
                FirstPointX = src.Camera.FirstPointX,
                FirstPointY = src.Camera.FirstPointY,
                OffsetToLightX = src.Camera.OffsetToLightX,
                OffsetToLightY = src.Camera.OffsetToLightY,
                ScaleA = src.Camera.ScaleA,
                ScaleB = src.Camera.ScaleB
            },
            HeightMap = src.HeightMap?.Clone(),
            LocalHeightMap = src.LocalHeightMap?.Clone()
        };
    }
}
