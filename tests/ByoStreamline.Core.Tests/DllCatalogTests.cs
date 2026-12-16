using ByoStreamline.Core.Catalog;

namespace ByoStreamline.Core.Tests;

public sealed class DllCatalogTests
{
    [Fact]
    public void Catalog_ContainsExactlyTenWhitelistedDlls()
    {
        Assert.Equal(10, DllCatalog.AllDlls.Count);
        var names = DllCatalog.AllDlls.Select(d => d.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Equal(10, names.Count);

        string[] expected =
        [
            "sl.interposer.dll",
            "sl.common.dll",
            "sl.dlss.dll",
            "nvngx_dlss.dll",
            "sl.dlss_d.dll",
            "nvngx_dlssd.dll",
            "sl.reflex.dll",
            "sl.pcl.dll",
            "sl.dlss_g.dll",
            "nvngx_dlssg.dll",
        ];

        foreach (var name in expected)
        {
            Assert.True(DllCatalog.IsWhitelistedFileName(name), $"Expected {name} to be whitelisted.");
            Assert.True(DllCatalog.IsWhitelistedFileName(name.ToUpperInvariant()), $"Expected case-insensitive match for {name}.");
        }
    }

    [Theory]
    [InlineData("sl_nvperf.dll")]
    [InlineData("sl.nvperf.dll")]
    [InlineData("sl.override.json")]
    [InlineData("streamline.json")]
    [InlineData("nvngx_dlss.dll.json")]
    [InlineData("kernel32.dll")]
    [InlineData("..\\sl.interposer.dll")]
    [InlineData("bin/x64/sl.interposer.dll")]
    [InlineData(" sl.interposer.dll ")]
    [InlineData("")]
    [InlineData(null)]
    public void Whitelist_RejectsProhibitedAndArbitraryFilenames(string? fileName)
    {
        Assert.False(DllCatalog.IsWhitelistedFileName(fileName));
        Assert.False(DllCatalog.TryGetByFileName(fileName, out var descriptor));
        Assert.Null(descriptor);
    }

    [Fact]
    public void FeatureResolution_FrameGenerationAutomaticallyRequiresBaseAndReflex()
    {
        var dlls = DllCatalog.ResolveRequiredDlls([FeatureId.DlssFrameGeneration])
            .Select(d => d.FileName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Equal(6, dlls.Count);
        Assert.Contains("sl.interposer.dll", dlls);
        Assert.Contains("sl.common.dll", dlls);
        Assert.Contains("sl.reflex.dll", dlls);
        Assert.Contains("sl.pcl.dll", dlls);
        Assert.Contains("sl.dlss_g.dll", dlls);
        Assert.Contains("nvngx_dlssg.dll", dlls);
    }

    [Fact]
    public void Presets_MatchExpectedGpuPackages()
    {
        var rtx2030Dlls = DllCatalog.ResolveRequiredDlls(DllCatalog.GetPresetFeatures(FeaturePreset.Rtx2030Recommended))
            .Select(d => d.FileName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Equal(8, rtx2030Dlls.Count);
        Assert.DoesNotContain("sl.dlss_g.dll", rtx2030Dlls);
        Assert.DoesNotContain("nvngx_dlssg.dll", rtx2030Dlls);

        var rtx4050Dlls = DllCatalog.ResolveRequiredDlls(DllCatalog.GetPresetFeatures(FeaturePreset.Rtx4050Full))
            .Select(d => d.FileName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Equal(10, rtx4050Dlls.Count);
    }

    [Fact]
    public void DetectMatchingPreset_RecognizesAllGpuPresetsAndCustomCombinations()
    {
        Assert.Equal(FeaturePreset.Rtx4050Full, DllCatalog.DetectMatchingPreset(DllCatalog.GetPresetFeatures(FeaturePreset.Rtx4050Full)));
        Assert.Equal(FeaturePreset.Rtx2030Recommended, DllCatalog.DetectMatchingPreset(DllCatalog.GetPresetFeatures(FeaturePreset.Rtx2030Recommended)));
        Assert.Equal(FeaturePreset.ReflexOnly, DllCatalog.DetectMatchingPreset(DllCatalog.GetPresetFeatures(FeaturePreset.ReflexOnly)));
        Assert.Equal(FeaturePreset.DlssSuperResolutionOnly, DllCatalog.DetectMatchingPreset(DllCatalog.GetPresetFeatures(FeaturePreset.DlssSuperResolutionOnly)));
        Assert.Equal(FeaturePreset.Custom, DllCatalog.DetectMatchingPreset([FeatureId.Base, FeatureId.DlssRayReconstruction]));
    }
}
