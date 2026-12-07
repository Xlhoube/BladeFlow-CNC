using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using BladeFlow.Core.Models;

namespace BladeFlow.Core.Config;

/// <summary>
/// Parses native TPS Studio configuration folders (EightAxis.ini, MaterialInfo.lib,
/// ToolInfo.lib, CameraPara.ini, HeightMap.ini) into a clean MachineProfile.
/// </summary>
public static class TpsParametersParser
{
    public static MachineProfile LoadFromDirectory(string folderPath, string? profileName = null)
    {
        if (!Directory.Exists(folderPath))
            throw new DirectoryNotFoundException($"TPSParameters directory not found: {folderPath}");

        var eightAxisPath = Path.Combine(folderPath, "EightAxis.ini");
        if (!File.Exists(eightAxisPath))
            throw new FileNotFoundException($"Required TPS config file missing: {eightAxisPath}");

        var sections = ParseIniSections(eightAxisPath);
        var userData = sections.GetValueOrDefault("UserData") ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var axisValue = sections.GetValueOrDefault("AxisValue") ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var cutterData = sections.GetValueOrDefault("CutterData") ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var toolData = sections.GetValueOrDefault("ToolData") ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var portData = sections.GetValueOrDefault("PortData") ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        double tableW = GetDouble(userData, "m_dTableSizeX", 900.0);
        double tableH = GetDouble(userData, "m_dTableSizeY", 620.0);

        int machineTypeCode = GetInt(userData, "m_iMachineType", 0);
        bool isGearMachine = GetInt(userData, "m_bIsGearMachine", 0) == 1;
        bool isS2Flag = GetInt(userData, "m_bTrueS24060") == 1
                        || GetInt(userData, "m_bS24060") == 1
                        || GetInt(userData, "m_bS61660") == 1;

        string normPath = folderPath.TrimEnd('\\', '/');
        double maxDim = Math.Max(tableW, tableH);
        bool pathHintCz = normPath.Contains("_CZ", StringComparison.OrdinalIgnoreCase)
                          || normPath.Contains("CZ-", StringComparison.OrdinalIgnoreCase)
                          || normPath.Contains("\\CZ\\", StringComparison.OrdinalIgnoreCase);
        bool pathHintX9 = normPath.Contains("X9", StringComparison.OrdinalIgnoreCase);
        bool pathHintS2 = normPath.Contains("S2", StringComparison.OrdinalIgnoreCase);

        MachineModelType modelType;
        if (pathHintCz)
            modelType = MachineModelType.CZ;
        else if (pathHintS2)
            modelType = MachineModelType.S2;
        else if (pathHintX9)
            modelType = MachineModelType.X9_2516;
        else if (machineTypeCode == 1 || isGearMachine)
            modelType = MachineModelType.CZ;
        else if (machineTypeCode == 4 || isS2Flag)
            modelType = MachineModelType.S2;
        else if (machineTypeCode == 2)
            modelType = MachineModelType.X9_2516;
        else if (GetInt(userData, "m_bNewCard4Router") == 1
                 && GetInt(userData, "m_bRouterSpeedSetting") == 1
                 && GetInt(userData, "m_bOriginPosition", 1) == 0)
            modelType = MachineModelType.CZ;
        else if (maxDim >= 1200.0)
            modelType = MachineModelType.X9_2516;
        else
            modelType = MachineModelType.S2;

        bool isCz = modelType == MachineModelType.CZ;
        bool isX9 = modelType == MachineModelType.X9_2516;
        string modelFamily = TpsMachineCatalog.InferFamily(modelType);

        var cutterMode = DetermineCutterMode(userData, isX9 || isCz);
        var originPos = GetInt(userData, "m_bOriginPosition", 1) switch
        {
            0 => "LeftBottom",
            1 => "RightBottom",
            2 => "LeftTop",
            3 => "RightTop",
            _ => "RightBottom"
        };

        var profile = new MachineProfile
        {
            Id = Guid.NewGuid().ToString("N")[..8],
            Name = profileName ?? $"TPS {modelFamily} ({tableW:0}×{tableH:0})",
            ModelType = modelType,
            ModelFamily = modelFamily,
            TableWidthMm = tableW,
            TableHeightMm = tableH,
            OriginPosition = originPos,
            FactoryOriginPosition = originPos,
            OriginIsManualOverride = false,
            CutterMode = cutterMode,
            AutoToolHeightX = GetDouble(userData, "m_dAutoDuidaoPtX", 10.0),
            AutoToolHeightY = GetDouble(userData, "m_dAutoDuidaoPtY", -40.0),
            LargeAngleDeg = GetDouble(userData, "m_dLargeAngle", 15.0),
            PublicAcc = GetDouble(userData, "m_dPublicAcc", 2.0),
            CreasingHeightStepMm = GetDouble(userData, "m_dHeightsetpforCrasingTool", 0.0),
            CorrugationDirection = GetInt(userData, "m_iDirectonnofBoard", 1) == 0 ? "X" : "Y",
            VCutSideCompensationMm = GetDouble(userData, "m_dVCutSideComp", 0.0),
            TableOriginX = GetDouble(userData, "m_dTableOriginX", 0.0),
            TableOriginY = GetDouble(userData, "m_dTableOriginY", 0.0),
            SourceFolderPath = folderPath,
            ConfigFingerprint = ComputeShortFileSha256(eightAxisPath),
            TpsMachineTypeCode = machineTypeCode,
            Features = new MachineFeatures
            {
                AirDivision = GetInt(portData, "m_iFrontAreaNum", 0) > 0 || GetInt(portData, "Port0m_iArea_nPort", 0) > 0,
                Router = GetInt(userData, "m_bNewCard4Router", 0) == 1 || GetInt(portData, "m_iSpindlePort", 0) > 0,
                TapeFunction = GetInt(userData, "m_bTapeFun", 0) == 1,
                GcodeFunction = true,
                CameraEnabled = true
            }
        };

        // Parse axes 0..7 (TPS paired head convention: X, Y, Z1/A1 for T1, Z2/A2 for T2, Z3/A3 for T3)
        string[] axisNames = { "X", "Y", "Z1 (T1)", "A1 (T1)", "Z2 (T2)", "A2 (T2)", "Z3 (T3)", "A3 (T3)" };
        for (int i = 0; i < 8; i++)
        {
            string p = $"Axis{i}";
            profile.Axes.Add(new AxisConfig
            {
                Index = i,
                Name = axisNames[i],
                PulseStep = GetDouble(axisValue, $"{p}m_dPulseStep", 0.0),
                EncodePulseStep = GetDouble(axisValue, $"{p}m_dPulseEncodeStep", 0.0),
                Backlash = GetDouble(axisValue, $"{p}m_dAxisBackLash", 0.0),
                HomeOffset = GetDouble(axisValue, $"{p}m_dHomeOffset", 0.0),
                MaxTravel = GetDouble(axisValue, $"{p}m_dAxisMaxTravel", 0.0),
                MinTravel = GetDouble(axisValue, $"{p}m_dAxisMinTrave", 0.0),
                HomingSpeed = GetDouble(axisValue, $"{p}m_dHomingSpeed", 1.0),
                MachiningSpeed = GetDouble(axisValue, $"{p}m_dMachiningSpeed", 10.0),
                DirFlag = GetInt(axisValue, $"{p}m_iDirFlag", 1),
                HomeDir = GetInt(axisValue, $"{p}m_iHomeDir", 1),
                ManualAcc = GetDouble(axisValue, $"{p}m_dManualAcc", 1.0),
                ManualDec = GetDouble(axisValue, $"{p}m_dManualDec", 0.8)
            });
        }

        // Parse tool colors from [ToolData] (colors belong to the TPS tool, not the cutter slot)
        profile.ToolColors = TpsToolCatalog.BuildDefaultToolColors();
        for (int code = 0; code <= 20; code++)
        {
            string colorKey = $"Tool{code}m_color_assign";
            if (!toolData.ContainsKey(colorKey)) continue;
            int rawColor = GetInt(toolData, colorKey, 0);
            if (rawColor > 0)
            {
                profile.ToolColors[code] = ColorRefToHex(rawColor, TpsToolCatalog.GetDefaultColor(code));
            }
        }

        // Parse cutters 0..4 enriched with [ToolData], SlaveCutter, and [UserData] settings
        bool punchAtCenter = GetInt(userData, "m_bPunchAtcenter", 0) == 1;
        bool vCutRoundEnabled = GetInt(userData, "m_bRoundCurves", 0) == 1;
        double vCutRoundDepth = GetDouble(userData, "m_dVCutToolWidth", 0.0);

        for (int i = 0; i < 5; i++)
        {
            string p = $"Cutter{i}";
            if (!cutterData.ContainsKey($"{p}m_iCurrentTool") && i > 0) continue;
            int toolCode = GetInt(cutterData, $"{p}m_iCurrentTool", 0);
            string tp = $"Tool{toolCode}";
            string sp = $"SlaveCutter{i}";
            double depthAdd = GetDouble(cutterData, $"{p}m_CutterDepthAdd", 0.0);
            string colorHex = TpsToolCatalog.ResolveToolColor(profile.ToolColors, toolCode);

            profile.Cutters.Add(new CutterHeadConfig
            {
                Index = i,
                CurrentTool = toolCode,
                CurrentToolIndex = GetInt(cutterData, $"{p}m_iCurrentToolIndex", 0),
                ColorHex = colorHex,
                RotationEnabled = GetInt(toolData, $"{tp}m_bRotationEnable", 1) == 1,
                AngleWithX = GetDouble(toolData, $"{tp}m_dAngletoX", 0.0),
                UpCompensation = GetDouble(toolData, $"{tp}m_dCutterUpCompensation", 0.0),
                DownCompensation = GetDouble(toolData, $"{tp}m_dCutterDownCompensation", 0.0),
                CuttingSpeed = GetDouble(cutterData, $"{p}m_dCuttingSpeedX", 20.0),
                UpSpeed = GetDouble(toolData, $"{tp}m_dCutterUpSpeed", 8.0),
                DownSpeed = GetDouble(toolData, $"{tp}m_dCutterDownSpeed", 8.0),
                UpDownFastSpeed = GetDouble(toolData, $"{tp}m_dCutterFastSpeed", 8.0),
                CuttingAcc = GetDouble(toolData, $"{tp}m_dCUttingAcc", 0.8),
                ToolUpDownAcc = GetDouble(toolData, $"{tp}m_dCUtterAcc", 1.0),
                MaximalDepth = GetDouble(cutterData, $"{p}m_MaximalCutterDepthX", GetDouble(toolData, $"{tp}m_MaximalCutterDepth_base", 10.0)),
                SafeHeight = GetDouble(toolData, $"{tp}m_dCutterUpHeight", 10.0),
                InclinedAngle = GetDouble(cutterData, $"{p}m_dClinedAngle", 0.0),
                XyAirSpeed = GetDouble(toolData, $"{tp}m_dAxisXYAirSpeed", 30.0),
                AAxisAirSpeed = GetDouble(toolData, $"{tp}m_dAxisAAirSpeed", 100.0),
                PunchAtCenter = punchAtCenter,
                EccentricX = GetDouble(cutterData, $"{p}m_deccentricDis_XX", 0.0),
                EccentricY = GetDouble(cutterData, $"{p}m_deccentricDis_YX", 0.0),
                WaitTimeBeforeUpMs = GetDouble(toolData, $"{tp}m_dCutterUpWaitTimeBefore", 0.0),
                WaitTimeAfterUpMs = GetDouble(toolData, $"{tp}m_dCutterUpWaitTimeAfter", 0.0),
                WaitTimeBeforeDownMs = GetDouble(toolData, $"{tp}m_dCutterDownWaitTimeBefore", 0.0),
                WaitTimeAfterDownMs = GetDouble(toolData, $"{tp}m_dCutterDownWaitTimeAfter", 0.0),
                AutoHeightComp = GetDouble(toolData, $"{tp}m_dAutoDuidaoDepthCompensation", depthAdd),
                OffsetToLightX = GetDouble(cutterData, $"{p}m_dDisToLightX", 0.0),
                OffsetToLightY = GetDouble(cutterData, $"{p}m_dDisToLightY", 0.0),
                SecondaryOffsetX = GetDouble(cutterData, $"{sp}m_dDisToLightX_X", 0.0),
                SecondaryOffsetY = GetDouble(cutterData, $"{sp}m_dDisToLightY_X", 0.0),
                VCutRoundEnabled = vCutRoundEnabled,
                VCutRoundDepth = vCutRoundDepth,
                DepthAdd = depthAdd,
                Sequence = GetInt(cutterData, $"{p}m_iCutterSequence", i + 1),
                Active = GetInt(cutterData, $"{p}m_bActive", i == 0 ? 1 : 0) == 1
            });
        }

        // Parse Ports
        var ports = new PortMapping
        {
            StopPort = GetInt(portData, "m_iStopPort", 0),
            PausePort = GetInt(portData, "m_iPausePort", -1),
            CollisionAvoidancePort = GetInt(portData, "m_iCollisionAvoidancePort", 0),
            VacuumPumpPort = GetInt(portData, "m_iFanPort", 1),
            DualVacuumPumpPort = GetInt(portData, "m_iDualFanPort", 0),
            SpindlePort = GetInt(portData, "m_iSpindlePort", 0),
            PenPort = GetInt(portData, "m_iPenPort", 0),
            TapeCutPort = GetInt(portData, "m_comboTapeCutPort", 0),
            AutoHeightPort = GetInt(portData, "m_iHeightPort", 0),
            VCutPort = GetInt(portData, "m_iVCutPort", 0),
            EotPort = GetInt(portData, "m_i5VoltPort", 0),
            LaserPort = 0,
            BlowbackPort = GetInt(portData, "m_iFanchuiCylinderPort", 0),
            DustCoverPort = userData.ContainsKey("m_iVacumePortCover")
                ? GetInt(userData, "m_iVacumePortCover", 0)
                : GetInt(portData, "m_iVacumePortCover", 0),
            DustVacuumPort = userData.ContainsKey("m_iVacuum_Port")
                ? GetInt(userData, "m_iVacuum_Port", 0)
                : GetInt(portData, "m_iVacuum_Port", 0),
            PotPort = GetInt(portData, "m_iPOTPort", 0),
            UseExtendIo = GetInt(userData, "m_bUsingExtendIO", 0) == 1
        };

        bool zonesFromMultiArea = false;
        for (int z = 0; z < 16; z++)
        {
            int pNum = GetInt(portData, $"Port{z}m_iArea_nPort", 0);
            if (pNum <= 0) continue;
            if (portData.ContainsKey($"Port{z}m_bArea_nPort_status") &&
                GetInt(portData, $"Port{z}m_bArea_nPort_status", 1) == 0)
                continue;
            ports.VacuumZonePorts.Add(pNum);
        }

        if (ports.VacuumZonePorts.Count == 0)
        {
            bool anyRouterStatus = Enumerable.Range(0, 32)
                .Any(z => GetInt(portData, $"Port{z}m_iMulti_Area_Port_router_status", 0) == 1);
            for (int z = 0; z < 32; z++)
            {
                int pNum = GetInt(portData, $"Port{z}m_iMulti_Area_port_router", 0);
                if (pNum <= 0) continue;
                if (anyRouterStatus && GetInt(portData, $"Port{z}m_iMulti_Area_Port_router_status", 0) != 1)
                    continue;
                ports.VacuumZonePorts.Add(pNum);
                zonesFromMultiArea = true;
            }
        }

        if (ports.VacuumZonePorts.Count == 0)
        {
            for (int z = 0; z < 60; z++)
            {
                int pNum = GetInt(portData, $"Port{z}m_iMulti_Area_port_New", 0);
                if (pNum <= 0) continue;
                if (GetInt(portData, $"Port{z}m_iMulti_Area_Port_New_status", 0) != 1)
                    continue;
                ports.VacuumZonePorts.Add(pNum);
                zonesFromMultiArea = true;
            }
        }

        bool anyPortAbove16 = ports.VacuumZonePorts.Any(p => p > 16);
        bool anyCollisionWithMainDo = ports.VacuumZonePorts.Any(ports.IsReservedMainBoardOutputPort);
        ports.VacuumZonesUseExtIo = zonesFromMultiArea
                                    || anyPortAbove16
                                    || (ports.UseExtendIo && anyCollisionWithMainDo);
        ports.VacuumExtModuleIndex = 0;

        profile.Ports = ports;
        profile.Features.AirDivision =
            GetInt(userData, "m_bIsAirAreaDivisionMode", 0) == 1 ||
            ports.VacuumZonePorts.Count > 0 ||
            GetInt(portData, "m_iFrontAreaNum", 0) > 0;

        (int vacCols, int vacRows) = TpsMachineCatalog.ComputeDefaultVacuumGrid(tableW, tableH);
        int frontNum = GetInt(portData, "m_iFrontAreaNum", 0);
        int backNum = GetInt(portData, "m_iBackAreaNum", 0);
        if (ports.VacuumZonePorts.Count > 0)
        {
            (vacCols, vacRows) = ComputeGridFromZoneCount(ports.VacuumZonePorts.Count, frontNum, backNum);
        }
        profile.VacuumZonesX = vacCols;
        profile.VacuumZonesY = vacRows;
        profile.VacuumZonesIsManualOverride = false;

        // Parse optional companion files
        var matPath = Path.Combine(folderPath, "MaterialInfo.lib");
        if (File.Exists(matPath))
            profile.Materials = ParseMaterials(matPath);

        var toolPath = Path.Combine(folderPath, "ToolInfo.lib");
        if (File.Exists(toolPath))
            profile.Tools = ParseTools(toolPath);

        var camPath = Path.Combine(folderPath, "CameraPara.ini");
        if (File.Exists(camPath))
            profile.Camera = ParseCamera(camPath);

        if (cutterData.ContainsKey("Cutter3m_dDisToLightX"))
            profile.Camera.OffsetToLightX = GetDouble(cutterData, "Cutter3m_dDisToLightX", 0.0);
        if (cutterData.ContainsKey("Cutter3m_dDisToLightY"))
            profile.Camera.OffsetToLightY = GetDouble(cutterData, "Cutter3m_dDisToLightY", 0.0);

        var hmPath = Path.Combine(folderPath, "HeightMap.ini");
        if (File.Exists(hmPath))
            profile.HeightMap = ParseHeightMap(hmPath);

        var localHmPath = Path.Combine(folderPath, "LocalHeightMap.ini");
        if (File.Exists(localHmPath))
            profile.LocalHeightMap = ParseHeightMap(localHmPath);

        var nestParPath = Path.Combine(folderPath, "TPS_NESTPAR.ini");
        if (File.Exists(nestParPath))
            profile.NestingDefaults = ParseNestingDefaults(nestParPath);

        double maxBed = Math.Max(tableW, tableH);
        profile.Features.HasHeightMapSensor =
            (profile.HeightMap != null && (profile.HeightMap.MeasureMode > 0 || profile.HeightMap.SensorPort > 0 || profile.HeightMap.ComputeStats().HasData)) ||
            (profile.ModelType is MachineModelType.X9_2516 or MachineModelType.CZ && maxBed >= 1600.0);

        TpsToolCatalog.SyncProfileToolColors(profile);

        return profile;
    }

    private static CutterMode DetermineCutterMode(Dictionary<string, string> userData, bool isX9)
    {
        if (GetInt(userData, "m_bTrueS24060") == 1 || GetInt(userData, "m_bS24060") == 1)
            return CutterMode.S2_4060;
        if (GetInt(userData, "m_bS61660") == 1)
            return CutterMode.S6_1660;
        int cutterNum = GetInt(userData, "m_iCutterNumber", isX9 ? 2 : 1);
        return cutterNum switch
        {
            0 => CutterMode.SingleHead,
            1 => CutterMode.DualHead,
            2 => CutterMode.TripleHead,
            _ => isX9 ? CutterMode.TripleHead : CutterMode.DualHead
        };
    }

    private static List<MaterialPreset> ParseMaterials(string path)
    {
        var list = new List<MaterialPreset>();
        MaterialPreset? cur = null;

        foreach (var raw in File.ReadLines(path, Encoding.UTF8))
        {
            var line = raw.Trim();
            if (line == "MATERIALINFOBEGIN")
            {
                cur = new MaterialPreset();
            }
            else if (line == "MATERIALINFOEND" && cur != null)
            {
                if (!string.IsNullOrWhiteSpace(cur.Name))
                    list.Add(cur);
                cur = null;
            }
            else if (cur != null)
            {
                int idx = line.IndexOf(':');
                if (idx <= 0) continue;
                var key = line[..idx].Trim();
                var val = line[(idx + 1)..].Trim();
                switch (key)
                {
                    case "Name": cur.Name = val; break;
                    case "m_dMaterialThick": cur.ThicknessMm = SanitizeDouble(val, 1.0); break;
                    case "m_dCuttingSpeed": cur.CuttingSpeedMmPerSec = SanitizeDouble(val, 20.0); break;
                    case "m_dToolIndex": cur.ToolIndex = SanitizeInt(val, 0); break;
                    case "m_CutterDepthAdd": cur.DepthAddMm = SanitizeDouble(val, 0.0); break;
                    case "m_dTotalDepth_general": cur.TotalDepthMm = SanitizeDouble(val, 0.0); break;
                    case "m_dStepDepth_general": cur.StepDepthMm = SanitizeDouble(val, 0.0); break;
                }
            }
        }
        return list;
    }

    private static List<ToolInfoRecord> ParseTools(string path)
    {
        var list = new List<ToolInfoRecord>();
        ToolInfoRecord? cur = null;

        foreach (var raw in File.ReadLines(path, Encoding.UTF8))
        {
            var line = raw.Trim();
            if (line == "TOOLINFOBEGIN") cur = new ToolInfoRecord();
            else if (line == "TOOLINFOEND" && cur != null)
            {
                list.Add(cur);
                cur = null;
            }
            else if (cur != null)
            {
                int idx = line.IndexOf(':');
                if (idx <= 0) continue;
                var key = line[..idx].Trim();
                var val = line[(idx + 1)..].Trim();
                switch (key)
                {
                    case "Name": cur.Name = val; break;
                    case "m_dToolIndex": cur.ToolIndex = SanitizeInt(val, 0); break;
                    case "m_dToolHeight": cur.HeightMm = SanitizeDouble(val, 0.0); break;
                    case "m_dToolRadius": cur.RadiusMm = SanitizeDouble(val, 3.175); break;
                    case "m_deccentricDis_X": cur.EccentricX = SanitizeDouble(val, 0.0); break;
                    case "m_deccentricDis_Y": cur.EccentricY = SanitizeDouble(val, 0.0); break;
                    case "m_dClinedAngle": cur.InclinedAngle = SanitizeDouble(val, 0.0); break;
                }
            }
        }
        return list;
    }

    private static CameraConfig ParseCamera(string path)
    {
        var sec = ParseIniSections(path).GetValueOrDefault("CameraData") ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        return new CameraConfig
        {
            RadiusPt0 = GetDouble(sec, "m_dradiusForLocaitionPt_0", 47.0),
            Threshold0 = GetInt(sec, "m_iThreadsholdValue_0", 80),
            Exposure = GetDouble(sec, "m_dExposureEdit", 17800.0),
            Gain = GetDouble(sec, "m_dGainEdit", 5.0),
            FrameRate = GetDouble(sec, "m_dFrameRateEdit", 60.0),
            FirstPointX = GetDouble(sec, "m_dFirstPt_X", 0.0),
            FirstPointY = GetDouble(sec, "m_dFirstPt_Y", 0.0),
            ScaleA = GetDouble(sec, "m_a", 0.0),
            ScaleB = GetDouble(sec, "m_b", 0.0)
        };
    }

    public static HeightMapGrid ParseHeightMap(string path)
    {
        var sec = ParseIniSections(path).GetValueOrDefault("HeightMapData") ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int cx = Math.Clamp(GetInt(sec, "m_ixCount", 0), 0, 500);
        int cy = Math.Clamp(GetInt(sec, "m_iyCount", 0), 0, 500);
        var grid = new HeightMapGrid
        {
            StartX = GetDouble(sec, "m_StartXPos", 0.0),
            StartY = GetDouble(sec, "m_StartYPos", 0.0),
            CountX = cx,
            CountY = cy,
            SizeX = GetDouble(sec, "m_dSizeX", 0.0),
            SizeY = GetDouble(sec, "m_dSizeY", 0.0),
            Enabled = GetInt(sec, "m_bStartHeightMap", 0) == 1,
            DisplayOnBed = GetInt(sec, "m_bDisplayHeightMap", 0) == 1,
            UseTemporaryLocalMap = GetInt(sec, "m_bStartTemporaryHeightMap", 0) == 1,
            MeasureMode = GetInt(sec, "m_bHeightMapMeasureMode", 1),
            SensorPort = GetInt(sec, "m_comboPort4HeightMode", 15),
            ZValues = cx > 0 && cy > 0 ? new double[cx, cy] : new double[0, 0]
        };

        for (int ix = 0; ix < cx; ix++)
        {
            for (int iy = 0; iy < cy; iy++)
            {
                grid.ZValues[ix, iy] = GetDouble(sec, $"Point_{ix}_{iy}_m_dzCoordinates", 0.0);
            }
        }
        double refZ = GetDouble(sec, "m_dReferenceZ", 0.0);
        if (Math.Abs(refZ) > 1e-6)
        {
            grid.ReferenceZ = refZ;
        }
        else
        {
            var stats = grid.ComputeStats();
            if (stats.HasData)
                grid.ReferenceZ = stats.MeanZ;
        }
        return grid;
    }

    public static void WriteHeightMap(string path, HeightMapGrid grid)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        int cx = Math.Clamp(grid.CountX, 0, 500);
        int cy = Math.Clamp(grid.CountY, 0, 500);
        var sb = new StringBuilder();
        sb.AppendLine("[HeightMapData]");
        sb.AppendLine(FormattableString.Invariant($"m_StartXPos={grid.StartX:e6}"));
        sb.AppendLine(FormattableString.Invariant($"m_StartYPos={grid.StartY:e6}"));
        sb.AppendLine(FormattableString.Invariant($"m_ixCount={cx}"));
        sb.AppendLine(FormattableString.Invariant($"m_iyCount={cy}"));
        sb.AppendLine(FormattableString.Invariant($"m_dSizeX={grid.SizeX:e6}"));
        sb.AppendLine(FormattableString.Invariant($"m_dSizeY={grid.SizeY:e6}"));
        sb.AppendLine($"m_bStartHeightMap={(grid.Enabled ? 1 : 0)}");
        sb.AppendLine($"m_bDisplayHeightMap={(grid.DisplayOnBed ? 1 : 0)}");
        sb.AppendLine($"m_bStartTemporaryHeightMap={(grid.UseTemporaryLocalMap ? 1 : 0)}");
        sb.AppendLine($"m_bHeightMapMeasureMode={grid.MeasureMode}");
        sb.AppendLine($"m_comboPort4HeightMode={grid.SensorPort}");
        if (Math.Abs(grid.ReferenceZ) > 1e-6)
            sb.AppendLine(FormattableString.Invariant($"m_dReferenceZ={grid.ReferenceZ:e6}"));

        int lenX = grid.ZValues.GetLength(0);
        int lenY = grid.ZValues.GetLength(1);
        for (int ix = 0; ix < cx; ix++)
        {
            for (int iy = 0; iy < cy; iy++)
            {
                double val = ix < lenX && iy < lenY ? grid.ZValues[ix, iy] : 0.0;
                sb.AppendLine(FormattableString.Invariant($"Point_{ix}_{iy}_m_dzCoordinates={val:e6}"));
            }
        }

        File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
    }

    public static Dictionary<short, ushort> ParseExtMdlDefaultOutputs(string cfgPath)
    {
        var result = new Dictionary<short, ushort>();
        if (string.IsNullOrWhiteSpace(cfgPath) || !File.Exists(cfgPath))
            return result;

        var sections = ParseIniSections(cfgPath);
        foreach (var (secName, values) in sections)
        {
            if (!secName.StartsWith("module", StringComparison.OrdinalIgnoreCase))
                continue;

            string idxStr = secName["module".Length..].Trim();
            if (!short.TryParse(idxStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out short mdlIdx) || mdlIdx < 0)
                continue;

            if (!values.TryGetValue("defaultoutput", out string? rawVal) || string.IsNullOrWhiteSpace(rawVal))
                continue;

            string clean = rawVal.Trim();
            ushort parsedMask;
            if (clean.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                if (!ushort.TryParse(clean[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out parsedMask))
                    continue;
            }
            else if (!ushort.TryParse(clean, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedMask))
            {
                continue;
            }

            result[mdlIdx] = parsedMask;
        }

        return result;
    }

    private static Dictionary<string, Dictionary<string, string>> ParseIniSections(string path)
    {
        var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string>? current = null;

        foreach (var raw in File.ReadLines(path, Encoding.UTF8))
        {
            var line = raw.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith(';') || line.StartsWith('#'))
                continue;

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                var name = line[1..^1].Trim();
                if (!result.TryGetValue(name, out current))
                {
                    current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    result[name] = current;
                }
                continue;
            }

            if (current == null) continue;
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var key = line[..eq].Trim();
            var val = line[(eq + 1)..].Trim();
            current[key] = val;
        }
        return result;
    }

    private static string ColorRefToHex(int colorRef, string fallback = "#22d3ee")
    {
        if (colorRef < 0) return fallback;
        int r = colorRef & 0xFF;
        int g = (colorRef >> 8) & 0xFF;
        int b = (colorRef >> 16) & 0xFF;
        return $"#{r:X2}{g:X2}{b:X2}";
    }

    private static double GetDouble(Dictionary<string, string> dict, string key, double fallback)
        => dict.TryGetValue(key, out var raw) ? SanitizeDouble(raw, fallback) : fallback;

    private static int GetInt(Dictionary<string, string> dict, string key, int fallback = 0)
        => dict.TryGetValue(key, out var raw) ? SanitizeInt(raw, fallback) : fallback;

    public static double SanitizeDouble(string raw, double fallback = 0.0)
    {
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
            return fallback;
        // Guard against MSVC uninitialized debug float/double sentinels (-6.277e+66, -9.25e+61, etc.)
        if (double.IsNaN(v) || double.IsInfinity(v) || Math.Abs(v) > 1e12)
            return fallback;
        return v;
    }

    public static int SanitizeInt(string raw, int fallback = 0)
    {
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
        {
            if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double dv) && Math.Abs(dv) < 1e9)
                v = (int)Math.Round(dv);
            else
                return fallback;
        }
        // Guard against MSVC uninitialized debug int sentinels (-842150451 / 0xCDCDCDCD, -858993460 / 0xCCCCCCCC)
        if (v < -1000000)
            return fallback;
        return v;
    }

    public static string ComputeShortFileSha256(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return string.Empty;

        using var stream = File.OpenRead(filePath);
        byte[] hash = SHA256.HashData(stream);
        return Convert.ToHexString(hash)[..8];
    }

    private static (int Cols, int Rows) ComputeGridFromZoneCount(int count, int frontNum, int backNum)
    {
        if (frontNum > 0 && backNum > 0 && frontNum == backNum && frontNum * 2 == count)
            return TpsMachineCatalog.NormalizeVacuumGrid(frontNum, 2);
        if (frontNum > 0 && backNum == 0 && frontNum == count)
            return TpsMachineCatalog.NormalizeVacuumGrid(frontNum, 1);

        return count switch
        {
            1 => (1, 1),
            2 => (2, 1),
            3 => (3, 1),
            4 => (2, 2),
            6 => (3, 2),
            8 => (4, 2),
            9 => (3, 3),
            12 => (4, 3),
            16 => (4, 4),
            _ when count <= 16 && count % 2 == 0 => TpsMachineCatalog.NormalizeVacuumGrid(count / 2, 2),
            _ => TpsMachineCatalog.NormalizeVacuumGrid(count, 1)
        };
    }

    private static NestingDefaultsConfig ParseNestingDefaults(string path)
    {
        var sec = ParseIniSections(path).GetValueOrDefault("NestData")
                  ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        double margin = GetDouble(sec, "m_dMatLeftMargin", GetDouble(sec, "m_dMatMargin", 10.0));
        double spacing = GetDouble(sec, "m_dPartDis", 5.0);
        bool partInPart = GetInt(sec, "m_bPartInPart", 1) != 0;

        return new NestingDefaultsConfig
        {
            SheetMarginMm = Math.Clamp(margin, 0.0, 200.0),
            PartSpacingMm = Math.Clamp(spacing, 0.0, 200.0),
            PartInPart = partInPart,
            LoadedFromFile = true
        };
    }
}
