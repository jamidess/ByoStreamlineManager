using ByoStreamline.Core.Discovery;

namespace ByoStreamline.Core.Tests;

public sealed class TargetPresetDetectorTests
{
    [Fact]
    public void DetectPresets_PrioritizesWildfireEnvVarAndListsBothWildfirePaths()
    {
        var fakeLocalAppData = Path.Combine(Path.GetTempPath(), $"byo-appdata-{Guid.NewGuid():N}");
        var fakeEnvPath = Path.Combine(Path.GetTempPath(), $"byo-env-{Guid.NewGuid():N}");

        try
        {
            Directory.CreateDirectory(Path.Combine(fakeLocalAppData, "WildfireOS_x64"));

            var presets = TargetPresetDetector.DetectPresets(
                localAppDataOverride: fakeLocalAppData,
                wildfireEnvVarOverride: fakeEnvPath);

            Assert.Equal(3, presets.Count);
            Assert.Contains("WILDFIRE_STREAMLINE_PLUGIN_DIR", presets[0].SourceHint);
            Assert.Equal(Path.GetFullPath(fakeEnvPath), presets[0].Path);
            Assert.Contains("WildfireOS_x64", presets[1].Path);
            Assert.True(presets[1].ParentAppDetected);
            Assert.Contains("Wildfire_x64", presets[2].Path);
            Assert.False(presets[2].ParentAppDetected);

            var best = TargetPresetDetector.GetRecommendedDefaultTarget(presets);
            Assert.Equal(Path.GetFullPath(fakeEnvPath), best);
        }
        finally
        {
            if (Directory.Exists(fakeLocalAppData))
            {
                Directory.Delete(fakeLocalAppData, recursive: true);
            }
        }
    }

    [Fact]
    public void ParseSteamLibraryFoldersVdf_ExtractsAllLibraryPaths()
    {
        const string sampleVdf = """
            "libraryfolders"
            {
                "0"
                {
                    "path"      "C:\\Program Files (x86)\\Steam"
                }
                "1"
                {
                    "path"      "D:\\SteamLibrary"
                }
            }
            """;

        var paths = LocalGameScanner.ParseSteamLibraryFoldersVdf(sampleVdf);
        Assert.Equal(2, paths.Count);
        Assert.Equal(@"C:\Program Files (x86)\Steam", paths[0]);
        Assert.Equal(@"D:\SteamLibrary", paths[1]);
    }
}
