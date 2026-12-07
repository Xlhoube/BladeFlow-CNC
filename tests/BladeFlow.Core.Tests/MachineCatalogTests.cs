using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BladeFlow.Core.Config;
using BladeFlow.Core.Models;
using BladeFlow.Core.Motion;
using Xunit;

namespace BladeFlow.Core.Tests;

public class MachineCatalogTests
{
    [Fact]
    public void CatalogContainsAllThreeFamiliesAndStandardSizes()
    {
        var families = TpsMachineCatalog.GetFamilies();
        Assert.Equal(3, families.Count);
        Assert.Contains(families, f => f.FamilyCode == "X9" && f.ModelType == MachineModelType.X9_2516);
        Assert.Contains(families, f => f.FamilyCode == "S2" && f.ModelType == MachineModelType.S2);
        Assert.Contains(families, f => f.FamilyCode == "CZ" && f.ModelType == MachineModelType.CZ);

        var profiles = TpsMachineCatalog.BuildBuiltInProfiles();
        Assert.Equal(12, profiles.Count);

        var expectedIds = new[]
        {
            "x9-1612", "x9-2516", "x9-2525", "x9-3020", "x9-3225",
            "s2-4060", "s2-6090", "s2-9062",
            "cz-2513", "cz-2516", "cz-2525", "cz-3020"
        };
        foreach (string id in expectedIds)
        {
            Assert.Contains(profiles, p => p.Id == id && p.IsCatalogPreset);
        }

        var cz2513 = profiles.Single(p => p.Id == "cz-2513");
        Assert.Equal(2500, cz2513.TableWidthMm);
        Assert.Equal(1300, cz2513.TableHeightMm);
        Assert.Equal("CZ", cz2513.ModelFamily);
        Assert.True(cz2513.Features.Router);
        Assert.NotEmpty(cz2513.Materials);
    }

    [Fact]
    public void CreateCustomSizeProfileBuildsValidClampedProfileForAllFamilies()
    {
        var x9Custom = TpsMachineCatalog.CreateCustomSizeProfile("X9", 50, 99999);
        Assert.Equal(200, x9Custom.TableWidthMm);
        Assert.Equal(6000, x9Custom.TableHeightMm);
        Assert.Equal("X9", x9Custom.ModelFamily);
        Assert.False(x9Custom.IsCatalogPreset);
        Assert.Equal("custom-x9-200x6000", x9Custom.Id);

        var s2Custom = TpsMachineCatalog.CreateCustomSizeProfile("S2", 800, 600, "Minha S2 Especial");
        Assert.Equal(MachineModelType.S2, s2Custom.ModelType);
        Assert.Equal("S2", s2Custom.ModelFamily);
        Assert.Equal("Minha S2 Especial", s2Custom.Name);
        Assert.Equal(860, s2Custom.Axes.First(a => a.Index == 0).MaxTravel);
        Assert.Equal(620, s2Custom.Axes.First(a => a.Index == 1).MaxTravel);

        var czCustom = TpsMachineCatalog.CreateCustomSizeProfile("CZ", 3100, 2100);
        Assert.Equal(MachineModelType.CZ, czCustom.ModelType);
        Assert.Equal("CZ", czCustom.ModelFamily);
        Assert.True(czCustom.Features.Router);
        Assert.NotEmpty(czCustom.Materials);
    }

    [Fact]
    public void AutoDetectTpsFoldersFindsOnlyValidEightAxisDirectories()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "BladeFlowDetect_" + Guid.NewGuid().ToString("N"));
        string validDir = Path.Combine(tempRoot, "ValidTPS");
        string emptyDir = Path.Combine(tempRoot, "EmptyTPS");
        string missingDir = Path.Combine(tempRoot, "DoesNotExist");

        try
        {
            Directory.CreateDirectory(validDir);
            Directory.CreateDirectory(emptyDir);
            File.WriteAllText(Path.Combine(validDir, "EightAxis.ini"), "[UserData]\nm_dTableSizeX=2500\n");

            var found = TpsMachineCatalog.AutoDetectTpsFolders(new[] { validDir, validDir, emptyDir, missingDir });
            Assert.Contains(Path.GetFullPath(validDir), found, StringComparer.OrdinalIgnoreCase);
            Assert.DoesNotContain(Path.GetFullPath(emptyDir), found, StringComparer.OrdinalIgnoreCase);
            Assert.DoesNotContain(Path.GetFullPath(missingDir), found, StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void AppSettingsStorePersistsTechnicianModeProductionApprovalAndCustomPresets()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "BladeFlowCatalogSettings_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string path = Path.Combine(tempDir, "settings.json");

        try
        {
            var store = new AppSettingsStore(path);
            var settings = new AppSettings
            {
                ActiveProfileId = "cz-2513",
                TechnicianMode = true,
                ProductionApprovedProfiles = new List<string> { "cz-2513", "x9-1612" },
                CustomMachinePresets = new List<CustomMachinePresetRecord>
                {
                    new()
                    {
                        Id = "custom-cz-2200x1400",
                        Name = "CZ Cliente 2200×1400",
                        FamilyCode = "CZ",
                        TableWidthMm = 2200,
                        TableHeightMm = 1400
                    }
                }
            };

            store.Save(settings);
            var loaded = store.Load();

            Assert.True(loaded.TechnicianMode);
            Assert.Equal("cz-2513", loaded.ActiveProfileId);
            Assert.Equal(2, loaded.ProductionApprovedProfiles.Count);
            Assert.Single(loaded.CustomMachinePresets);
            Assert.Equal("CZ", loaded.CustomMachinePresets[0].FamilyCode);
            Assert.Equal(2200, loaded.CustomMachinePresets[0].TableWidthMm);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void BuildBuiltInProfilesLoadsAuthenticFactoryParametersFromParameterLibrary()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        string? paramLibRoot = null;
        while (dir != null)
        {
            string candidate = Path.Combine(dir.FullName, "Parameter Library");
            if (Directory.Exists(candidate))
            {
                paramLibRoot = candidate;
                break;
            }
            dir = dir.Parent;
        }

        Assert.NotNull(paramLibRoot);

        var profiles = TpsMachineCatalog.BuildBuiltInProfiles(null, paramLibRoot);
        var x9 = profiles.Single(p => p.Id == "x9-2516");
        Assert.InRange(x9.AutoToolHeightX, 30.2, 30.5);
        Assert.InRange(x9.AutoToolHeightY, -56.4, -56.2);
        Assert.NotEmpty(x9.Materials);
        Assert.NotEmpty(x9.Axes);

        var s2 = profiles.Single(p => p.Id == "s2-9062");
        Assert.InRange(s2.AutoToolHeightX, 9.9, 10.1);
        Assert.InRange(s2.AutoToolHeightY, -42.1, -41.9);
        Assert.NotEmpty(s2.Materials);

        var cz = profiles.Single(p => p.Id == "cz-2513");
        Assert.Equal(MachineModelType.CZ, cz.ModelType);
        Assert.Equal("LeftBottom", cz.OriginPosition);
        Assert.InRange(cz.AutoToolHeightX, -125.1, -124.9);
        Assert.Equal(165, cz.Axes.First(a => a.Index == 2).MaxTravel);
        Assert.True(cz.Features.Router);
        Assert.NotEmpty(cz.Materials);
        Assert.NotEmpty(cz.Tools);
    }

    [Fact]
    public void TpsParametersParserClassifiesRotatedX91612Correctly()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "BladeFlowX91612_" + Guid.NewGuid().ToString("N"));
        string tpsDir = Path.Combine(tempRoot, "X9-1612", "TPSParameters");
        try
        {
            Directory.CreateDirectory(tpsDir);
            File.WriteAllText(
                Path.Combine(tpsDir, "EightAxis.ini"),
                "[UserData]\nm_dTableSizeX=1200\nm_dTableSizeY=1600\nm_bNewCard4Router=0\n");

            var profile = TpsParametersParser.LoadFromDirectory(tpsDir);
            Assert.Equal(MachineModelType.X9_2516, profile.ModelType);
            Assert.Equal("X9", profile.ModelFamily);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void GtsNativeBridgeFindsDllInParentFolderEvenWithTrailingSlash()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "BladeFlowGtsLookup_" + Guid.NewGuid().ToString("N"));
        string machineDir = Path.Combine(tempRoot, "Machine");
        string tpsDir = Path.Combine(machineDir, "TPSParameters");
        string dllFile = Path.Combine(machineDir, "gts.dll");
        try
        {
            Directory.CreateDirectory(tpsDir);
            File.WriteAllBytes(dllFile, new byte[] { 0x4D, 0x5A });

            string? found = GtsNativeBridge.FindGtsDllPath(tpsDir + Path.DirectorySeparatorChar);
            Assert.Equal(dllFile, found);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void TechnicianAuthServiceVerifiesS3MPasswordCaseInsensitiveAndRejectsInvalid()
    {
        Assert.True(TechnicianAuthService.VerifyPassword("S3M"));
        Assert.True(TechnicianAuthService.VerifyPassword("s3m"));
        Assert.True(TechnicianAuthService.VerifyPassword(" S3M "));

        Assert.False(TechnicianAuthService.VerifyPassword(null));
        Assert.False(TechnicianAuthService.VerifyPassword(""));
        Assert.False(TechnicianAuthService.VerifyPassword("   "));
        Assert.False(TechnicianAuthService.VerifyPassword("1234"));
        Assert.False(TechnicianAuthService.VerifyPassword("S3M2"));
        Assert.False(TechnicianAuthService.VerifyPassword("admin"));
    }

    [Fact]
    public void AppSettingsStorePersistsHiddenAutoDetectedFolders()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "BladeFlowHiddenDirs_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string path = Path.Combine(tempDir, "settings.json");

        try
        {
            var store = new AppSettingsStore(path);
            var settings = new AppSettings
            {
                HiddenAutoDetectedFolders = new List<string> { @"C:\TPS\TPSParameters" }
            };
            store.Save(settings);

            var reloaded = store.Load();
            Assert.Single(reloaded.HiddenAutoDetectedFolders);
            Assert.Equal(@"C:\TPS\TPSParameters", reloaded.HiddenAutoDetectedFolders[0]);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void NormalizeOriginPosition_MapsAllFourCornersAndNumericIniCodes()
    {
        Assert.Equal("LeftBottom", TpsMachineCatalog.NormalizeOriginPosition("0"));
        Assert.Equal("RightBottom", TpsMachineCatalog.NormalizeOriginPosition("1"));
        Assert.Equal("LeftTop", TpsMachineCatalog.NormalizeOriginPosition("2"));
        Assert.Equal("RightTop", TpsMachineCatalog.NormalizeOriginPosition("3"));

        Assert.Equal("LeftBottom", TpsMachineCatalog.NormalizeOriginPosition("leftbottom"));
        Assert.Equal("RightBottom", TpsMachineCatalog.NormalizeOriginPosition("BottomRight"));
        Assert.Equal("LeftTop", TpsMachineCatalog.NormalizeOriginPosition("TopLeft"));
        Assert.Equal("RightTop", TpsMachineCatalog.NormalizeOriginPosition("righttop"));

        Assert.Equal("LeftTop", TpsMachineCatalog.NormalizeOriginPosition(null, "LeftTop"));
        Assert.Equal("RightBottom", TpsMachineCatalog.NormalizeOriginPosition("unknown"));
    }

    [Fact]
    public void AppSettingsStore_PersistsOriginOverridesAndCustomPresetOrigin()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "BladeFlowOriginSettings_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string path = Path.Combine(tempDir, "settings.json");

        try
        {
            var store = new AppSettingsStore(path);
            var settings = new AppSettings
            {
                CustomMachinePresets = new List<CustomMachinePresetRecord>
                {
                    new()
                    {
                        Id = "custom-x9-2000x1500",
                        Name = "X9 Especial",
                        FamilyCode = "X9",
                        TableWidthMm = 2000,
                        TableHeightMm = 1500,
                        OriginPosition = "LeftTop"
                    }
                },
                OriginOverridesByProfile = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["x9-2516"] = "RightTop",
                    ["cz-2513"] = "LeftBottom"
                }
            };

            store.Save(settings);
            var reloaded = store.Load();

            Assert.Single(reloaded.CustomMachinePresets);
            Assert.Equal("LeftTop", reloaded.CustomMachinePresets[0].OriginPosition);
            Assert.Equal("RightTop", reloaded.OriginOverridesByProfile["x9-2516"]);
            Assert.Equal("LeftBottom", reloaded.OriginOverridesByProfile["cz-2513"]);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void BuildBuiltInProfilesSetsCorrectFactoryOriginForAllThreeFamilies()
    {
        var fallbackProfiles = TpsMachineCatalog.BuildBuiltInProfiles(samplesRoot: "nonexistent", parameterLibraryRoot: "nonexistent");
        var fbX9 = fallbackProfiles.Single(p => p.Id == "x9-2516");
        var fbS2 = fallbackProfiles.Single(p => p.Id == "s2-9062");
        var fbCz = fallbackProfiles.Single(p => p.Id == "cz-2513");

        Assert.Equal("RightBottom", fbX9.OriginPosition);
        Assert.Equal("RightBottom", fbX9.FactoryOriginPosition);
        Assert.Equal("RightBottom", fbS2.OriginPosition);
        Assert.Equal("RightBottom", fbS2.FactoryOriginPosition);
        Assert.Equal("LeftBottom", fbCz.OriginPosition);
        Assert.Equal("LeftBottom", fbCz.FactoryOriginPosition);

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        string? paramLibRoot = null;
        while (dir != null)
        {
            string candidate = Path.Combine(dir.FullName, "Parameter Library");
            if (Directory.Exists(candidate))
            {
                paramLibRoot = candidate;
                break;
            }
            dir = dir.Parent;
        }

        Assert.NotNull(paramLibRoot);
        var realProfiles = TpsMachineCatalog.BuildBuiltInProfiles(null, paramLibRoot);
        Assert.Equal("RightBottom", realProfiles.Single(p => p.Id == "x9-2516").FactoryOriginPosition);
        Assert.Equal("RightBottom", realProfiles.Single(p => p.Id == "s2-9062").FactoryOriginPosition);
        Assert.Equal("LeftBottom", realProfiles.Single(p => p.Id == "cz-2513").FactoryOriginPosition);
    }

    [Fact]
    public void ComputeDefaultVacuumGridScalesWithTableDimensions()
    {
        Assert.Equal((1, 1), TpsMachineCatalog.ComputeDefaultVacuumGrid(600, 400));
        Assert.Equal((2, 1), TpsMachineCatalog.ComputeDefaultVacuumGrid(900, 620));
        Assert.Equal((2, 2), TpsMachineCatalog.ComputeDefaultVacuumGrid(1600, 1200));
        Assert.Equal((3, 2), TpsMachineCatalog.ComputeDefaultVacuumGrid(2500, 1600));
        Assert.Equal((3, 3), TpsMachineCatalog.ComputeDefaultVacuumGrid(2500, 2500));
        Assert.Equal((4, 2), TpsMachineCatalog.ComputeDefaultVacuumGrid(3000, 2000));
        Assert.Equal((4, 3), TpsMachineCatalog.ComputeDefaultVacuumGrid(3200, 2500));
        Assert.Equal((6, 4), TpsMachineCatalog.ComputeDefaultVacuumGrid(5000, 3500));

        var custom = TpsMachineCatalog.CreateCustomSizeProfile("X9", 3000, 2000);
        Assert.Equal(4, custom.VacuumZonesX);
        Assert.Equal(2, custom.VacuumZonesY);
        Assert.False(custom.VacuumZonesIsManualOverride);
        Assert.Equal(8, TpsMachineCatalog.GetVacuumZoneCount(custom));
    }

    [Fact]
    public async System.Threading.Tasks.Task MotionControllersSupportDynamicVacuumZoneCounts()
    {
        var profile6 = new MachineProfile
        {
            Id = "x9-6z",
            TableWidthMm = 2500,
            TableHeightMm = 1600,
            VacuumZonesX = 3,
            VacuumZonesY = 2,
            Ports = new PortMapping { VacuumZonePorts = new List<int> { 6, 7, 8, 9, 10, 11 } },
            Axes = new List<AxisConfig>
            {
                new() { Index = 0, PulseStep = 100, DirFlag = 1 },
                new() { Index = 1, PulseStep = 100, DirFlag = 1 },
                new() { Index = 2, PulseStep = 100, DirFlag = 1 },
            }
        };

        using var sim = new SimulatedMotionController();
        Assert.True(await sim.ConnectAsync(profile6));
        Assert.Equal(6, sim.GetState().Io.VacuumZonesOn.Length);

        sim.SetVacuumZone(5, true);
        Assert.True(sim.GetState().Io.VacuumZonesOn[5]);

        sim.SetVacuumZoneCount(12);
        var resizedSim = sim.GetState().Io.VacuumZonesOn;
        Assert.Equal(12, resizedSim.Length);
        Assert.True(resizedSim[5]);

        sim.SetVacuumZone(11, true);
        Assert.True(sim.GetState().Io.VacuumZonesOn[11]);

        var api = new MockGtsApi();
        using var gts = new GtsMotionController(api);
        Assert.True(await gts.ConnectAsync(profile6));
        gts.UpdateSafetyOptions(new HardwareSafetyOptions { MonitorOnly = false, SpeedLimitPercent = 100, OutputsActiveLow = true });
        Assert.Equal(6, gts.GetState().Io.VacuumZonesOn.Length);

        gts.SetVacuumZone(5, true);
        Assert.True(gts.GetState().Io.VacuumZonesOn[5]);

        gts.SetVacuumZoneCount(12);
        Assert.Equal(12, gts.GetState().Io.VacuumZonesOn.Length);
        Assert.True(gts.GetState().Io.VacuumZonesOn[5]);
        gts.SetVacuumZone(11, true);
        Assert.True(gts.GetState().Io.VacuumZonesOn[11]);
    }

    [Fact]
    public void AppSettingsStorePersistsVacuumGridOverridesByProfile()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "BladeFlowVacuumGrid_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string path = Path.Combine(tempDir, "settings.json");

        try
        {
            var store = new AppSettingsStore(path);
            var settings = new AppSettings();
            settings.VacuumGridOverridesByProfile["x9-2516"] = new VacuumGridOverrideRecord { Cols = 4, Rows = 3 };

            store.Save(settings);
            var reloaded = store.Load();

            Assert.True(reloaded.VacuumGridOverridesByProfile.ContainsKey("x9-2516"));
            Assert.Equal(4, reloaded.VacuumGridOverridesByProfile["x9-2516"].Cols);
            Assert.Equal(3, reloaded.VacuumGridOverridesByProfile["x9-2516"].Rows);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void TpsParametersParserDetectsX9MultiAreaRouterVacuumZones()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "BladeFlowX9Vac_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string ini = """
                [UserData]
                m_iMachineType=2
                m_bIsAirAreaDivisionMode=1
                m_iFrontAreaNum=0
                m_iBackAreaNum=0
                [Axis0]
                m_dSize=1200
                [Axis1]
                m_dSize=1600
                [PortData]
                m_iFrontAreaNum=2
                m_iBackAreaNum=1
                Port0m_iArea_nPort=0
                Port1m_iArea_nPort=0
                Port0m_iMulti_Area_port_router=1
                Port1m_iMulti_Area_port_router=2
                Port2m_iMulti_Area_port_router=3
                Port3m_iMulti_Area_port_router=4
                Port4m_iMulti_Area_port_router=5
                Port5m_iMulti_Area_port_router=6
                Port6m_iMulti_Area_port_router=7
                Port7m_iMulti_Area_port_router=8
                Port8m_iMulti_Area_port_router=9
                Port0m_iMulti_Area_Port_router_status=1
                Port1m_iMulti_Area_Port_router_status=1
                Port2m_iMulti_Area_Port_router_status=1
                Port3m_iMulti_Area_Port_router_status=1
                Port4m_iMulti_Area_Port_router_status=1
                Port5m_iMulti_Area_Port_router_status=1
                Port6m_iMulti_Area_Port_router_status=1
                Port7m_iMulti_Area_Port_router_status=1
                Port8m_iMulti_Area_Port_router_status=0
                """;
            File.WriteAllText(Path.Combine(tempDir, "EightAxis.ini"), ini);

            var profile = TpsParametersParser.LoadFromDirectory(tempDir);

            Assert.Equal(4, profile.VacuumZonesX);
            Assert.Equal(2, profile.VacuumZonesY);
            Assert.Equal(8, profile.Ports.VacuumZonePorts.Count);
            Assert.True(profile.Features.AirDivision);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void TpsParametersParserDetectsCzAsymmetricFrontBackVacuumZones()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "BladeFlowCzVac_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string ini = """
                [UserData]
                m_iMachineType=4
                m_bNewCard4Router=1
                [Axis0]
                m_dSize=2500
                [Axis1]
                m_dSize=1300
                [PortData]
                m_iFrontAreaNum=4
                m_iBackAreaNum=2
                Port0m_iArea_nPort=8
                Port1m_iArea_nPort=9
                Port2m_iArea_nPort=10
                Port3m_iArea_nPort=11
                Port4m_iArea_nPort=12
                Port5m_iArea_nPort=13
                Port0m_bArea_nPort_status=1
                Port1m_bArea_nPort_status=1
                Port2m_bArea_nPort_status=1
                Port3m_bArea_nPort_status=1
                Port4m_bArea_nPort_status=1
                Port5m_bArea_nPort_status=1
                """;
            File.WriteAllText(Path.Combine(tempDir, "EightAxis.ini"), ini);

            var profile = TpsParametersParser.LoadFromDirectory(tempDir);

            Assert.Equal(3, profile.VacuumZonesX);
            Assert.Equal(2, profile.VacuumZonesY);
            Assert.Equal(6, profile.Ports.VacuumZonePorts.Count);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void AppSettingsStorePersistsCalibratedProfiles()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "BladeFlowCalibStore_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string path = Path.Combine(tempDir, "settings.json");

        try
        {
            var store = new AppSettingsStore(path);
            var settings = new AppSettings();
            settings.CalibratedProfiles.Add("tps-08574c96");

            store.Save(settings);
            var reloaded = store.Load();

            Assert.Contains("tps-08574c96", reloaded.CalibratedProfiles);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void TpsToolCatalogSupportsAkiOnlyForEotPotAndDragKnife()
    {
        Assert.True(TpsToolCatalog.SupportsAki(0));  // EOT
        Assert.True(TpsToolCatalog.SupportsAki(6));  // Drag Knife
        Assert.True(TpsToolCatalog.SupportsAki(9));  // POT

        foreach (int disallowed in new[] { -1, 1, 2, 3, 4, 5, 7, 8, 10, 13 })
            Assert.False(TpsToolCatalog.SupportsAki(disallowed));

        var onlyRouterAndCrease = new MachineProfile
        {
            Cutters = new List<CutterHeadConfig>
            {
                new() { Index = 0, CurrentTool = 2, Active = true },
                new() { Index = 1, CurrentTool = 7, Active = true },
                new() { Index = 2, CurrentTool = 13, Active = true },
            }
        };
        Assert.Null(TpsToolCatalog.FindFirstAkiCompatibleHeadIndex(onlyRouterAndCrease));

        var withPotOnT2 = new MachineProfile
        {
            Cutters = new List<CutterHeadConfig>
            {
                new() { Index = 0, CurrentTool = 2, Active = true },
                new() { Index = 1, CurrentTool = 9, Active = true },
                new() { Index = 2, CurrentTool = 7, Active = true },
            }
        };
        Assert.Equal(1, TpsToolCatalog.FindFirstAkiCompatibleHeadIndex(withPotOnT2));
    }

    [Fact]
    public void TpsParametersParserDetectsExtMdlMultiAreaVacuumZonesAndCzDustCover()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "BladeFlowRealExtVac_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string x9Ini = """
                [UserData]
                m_iMachineType=2
                m_bUsingExtendIO=1
                m_bIsAirAreaDivisionMode=1
                [Axis0]
                m_dSize=1200
                [Axis1]
                m_dSize=1600
                [PortData]
                m_comboTapeCutPort=1
                m_iFanPort=4
                m_i5VoltPort=5
                m_iSpindlePort=6
                m_iPOTPort=8
                m_iFrontAreaNum=2
                m_iBackAreaNum=1
                Port0m_iMulti_Area_port_router=1
                Port1m_iMulti_Area_port_router=2
                Port2m_iMulti_Area_port_router=3
                Port3m_iMulti_Area_port_router=4
                Port4m_iMulti_Area_port_router=5
                Port5m_iMulti_Area_port_router=6
                Port6m_iMulti_Area_port_router=7
                Port7m_iMulti_Area_port_router=8
                Port0m_iMulti_Area_Port_router_status=1
                Port1m_iMulti_Area_Port_router_status=1
                Port2m_iMulti_Area_Port_router_status=1
                Port3m_iMulti_Area_Port_router_status=1
                Port4m_iMulti_Area_Port_router_status=1
                Port5m_iMulti_Area_Port_router_status=1
                Port6m_iMulti_Area_Port_router_status=1
                Port7m_iMulti_Area_Port_router_status=1
                """;
            File.WriteAllText(Path.Combine(tempDir, "EightAxis.ini"), x9Ini);
            var x9Profile = TpsParametersParser.LoadFromDirectory(tempDir);

            Assert.True(x9Profile.Ports.UseExtendIo);
            Assert.True(x9Profile.Ports.VacuumZonesUseExtIo);
            Assert.Equal(8, x9Profile.Ports.PotPort);
            Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7, 8 }, x9Profile.Ports.VacuumZonePorts);

            string extCfgPath = Path.Combine(tempDir, "tps_extmdl.cfg");
            File.WriteAllText(extCfgPath, """
                [module0]
                type=3
                address=0
                defaultoutput=0xffff
                [module1]
                type=3
                address=1
                defaultoutput=0
                """);
            var defOut = TpsParametersParser.ParseExtMdlDefaultOutputs(extCfgPath);
            Assert.Equal((ushort)0xFFFF, defOut[0]);
            Assert.Equal((ushort)0x0000, defOut[1]);

            string czDir = Path.Combine(tempDir, "CZ_Sub");
            Directory.CreateDirectory(czDir);
            string czIni = """
                [UserData]
                m_bNewCard4Router=1
                m_bRouterSpeedSetting=1
                m_bOriginPosition=0
                m_iVacumePortCover=15
                m_iVacuum_Port=6
                [Axis0]
                m_dSize=2500
                [Axis1]
                m_dSize=1300
                [PortData]
                m_iFanPort=5
                m_iSpindlePort=7
                m_i5VoltPort=4
                m_iPOTPort=16
                m_iFrontAreaNum=4
                m_iBackAreaNum=2
                Port0m_iArea_nPort=8
                Port1m_iArea_nPort=9
                Port2m_iArea_nPort=10
                Port3m_iArea_nPort=11
                Port4m_iArea_nPort=12
                Port5m_iArea_nPort=13
                Port0m_bArea_nPort_status=1
                Port1m_bArea_nPort_status=1
                Port2m_bArea_nPort_status=1
                Port3m_bArea_nPort_status=1
                Port4m_bArea_nPort_status=1
                Port5m_bArea_nPort_status=1
                """;
            File.WriteAllText(Path.Combine(czDir, "EightAxis.ini"), czIni);
            var czProfile = TpsParametersParser.LoadFromDirectory(czDir);

            Assert.Equal(15, czProfile.Ports.DustCoverPort);
            Assert.Equal(6, czProfile.Ports.DustVacuumPort);
            Assert.False(czProfile.Ports.VacuumZonesUseExtIo);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
