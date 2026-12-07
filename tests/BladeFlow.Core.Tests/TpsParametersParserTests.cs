using System;
using System.IO;
using BladeFlow.Core.Config;
using BladeFlow.Core.Models;
using Xunit;

namespace BladeFlow.Core.Tests;

public class TpsParametersParserTests
{
    private static string RepoRoot => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    [Fact]
    public void LoadsRealS2ParametersAndSanitizesSentinels()
    {
        string s2Path = Path.Combine(RepoRoot, "samples", "TPSParameters_S2");
        var profile = TpsParametersParser.LoadFromDirectory(s2Path, "TPS S2");

        Assert.Equal(MachineModelType.S2, profile.ModelType);
        Assert.Equal(900.0, profile.TableWidthMm);
        Assert.Equal(620.0, profile.TableHeightMm);
        Assert.Equal(8, profile.Axes.Count);
        Assert.Equal(200.0, profile.Axes[0].PulseStep);
        Assert.True(profile.Materials.Count > 0);
        Assert.Contains(profile.Materials, m => m.Name == "Cartao_0.5000");

        // Ensure no uninitialized MSVC debug sentinels leaked into numeric fields
        Assert.All(profile.Cutters, c => Assert.True(Math.Abs(c.MaximalDepth) < 1e6));
        Assert.NotNull(profile.HeightMap);
        Assert.Equal(50, profile.HeightMap!.CountX);
        Assert.Equal(50, profile.HeightMap.CountY);

        double zSample = profile.HeightMap.SampleZ(100.0, 200.0);
        Assert.InRange(zSample, 50.0, 65.0);
    }

    [Fact]
    public void LoadsX9ProfileWith2500x1600Bed()
    {
        string x9Path = Path.Combine(RepoRoot, "samples", "TPSParameters_X9");
        var profile = TpsParametersParser.LoadFromDirectory(x9Path, "TPS X9 2516");

        Assert.Equal(MachineModelType.X9_2516, profile.ModelType);
        Assert.Equal(2500.0, profile.TableWidthMm);
        Assert.Equal(1600.0, profile.TableHeightMm);
        Assert.Equal(CutterMode.TripleHead, profile.CutterMode);
        Assert.Equal(119.873, profile.Axes[0].PulseStep, 3);
        Assert.Equal("X", profile.Axes[0].Name);
        Assert.Equal("Z1 (T1)", profile.Axes[2].Name);
        Assert.Equal("Z2 (T2)", profile.Axes[4].Name);
        Assert.Equal("Z3 (T3)", profile.Axes[6].Name);
        Assert.Equal("A3 (T3)", profile.Axes[7].Name);
        Assert.True(profile.Features.Router);
        Assert.True(profile.Features.TapeFunction);
    }
}
