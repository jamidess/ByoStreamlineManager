using ByoStreamline.Core.Catalog;
using ByoStreamline.Core.Sources;

namespace ByoStreamline.Core.Tests;

public sealed class GitHubReleaseSelectionTests
{
    [Fact]
    public void ParseStreamlineReleasesJson_SelectsX64ZipAndSkipsArm64Assets()
    {
        const string sampleJson = """
            [
              {
                "tag_name": "v2.14.16",
                "name": "Streamline SDK 2.14.16",
                "draft": false,
                "published_at": "2026-10-01T00:00:00Z",
                "html_url": "https://github.com/NVIDIA-RTX/Streamline/releases/tag/v2.14.16",
                "assets": [
                  {
                    "name": "streamline-sdk-v2.14.16-aarch64.zip",
                    "size": 269000000,
                    "browser_download_url": "https://github.com/NVIDIA-RTX/Streamline/releases/download/v2.14.16/streamline-sdk-v2.14.16-aarch64.zip"
                  },
                  {
                    "name": "streamline-sdk-v2.14.16-arm64ec.zip",
                    "size": 232000000,
                    "browser_download_url": "https://github.com/NVIDIA-RTX/Streamline/releases/download/v2.14.16/streamline-sdk-v2.14.16-arm64ec.zip"
                  },
                  {
                    "name": "streamline-sdk-v2.14.16.zip",
                    "size": 276000000,
                    "browser_download_url": "https://github.com/NVIDIA-RTX/Streamline/releases/download/v2.14.16/streamline-sdk-v2.14.16.zip"
                  }
                ]
              },
              {
                "tag_name": "v2.12.0",
                "name": "Streamline SDK 2.12.0",
                "draft": false,
                "published_at": "2026-01-01T00:00:00Z",
                "html_url": "https://github.com/NVIDIA-RTX/Streamline/releases/tag/v2.12.0",
                "assets": [
                  {
                    "name": "streamline-sdk-v2.12.0.zip",
                    "size": 231000000,
                    "browser_download_url": "https://github.com/NVIDIA-RTX/Streamline/releases/download/v2.12.0/streamline-sdk-v2.12.0.zip"
                  }
                ]
              }
            ]
            """;

        var releases = NvidiaGitHubClient.ParseStreamlineReleasesJson(sampleJson);
        Assert.Equal(2, releases.Count);

        Assert.Equal("v2.14.16", releases[0].TagName);
        Assert.Equal("streamline-sdk-v2.14.16.zip", releases[0].X64AssetName);
        Assert.True(releases[0].MeetsRecommendedMinimum);

        Assert.Equal("v2.12.0", releases[1].TagName);
        Assert.False(releases[1].MeetsRecommendedMinimum);
    }

    [Fact]
    public void ParseDlssReleasesJson_BuildsDirectRelRawUrls()
    {
        const string sampleJson = """
            [
              {
                "tag_name": "v310.9.16",
                "name": "DLSS 310.9.16 SDK",
                "draft": false,
                "published_at": "2026-10-01T00:00:00Z",
                "html_url": "https://github.com/NVIDIA/DLSS/releases/tag/v310.9.16",
                "zipball_url": "https://api.github.com/repos/NVIDIA/DLSS/zipball/v310.9.16"
              }
            ]
            """;

        var releases = NvidiaGitHubClient.ParseDlssReleasesJson(sampleJson);
        Assert.Single(releases);
        Assert.Equal(
            "https://raw.githubusercontent.com/NVIDIA/DLSS/v310.9.16/lib/Windows_x86_64/rel/nvngx_dlss.dll",
            releases[0].DirectRelFileUrls["nvngx_dlss.dll"]);
        Assert.Equal(
            "https://raw.githubusercontent.com/NVIDIA/DLSS/v310.9.16/lib/Windows_x86_64/rel/nvngx_dlssd.dll",
            releases[0].DirectRelFileUrls["nvngx_dlssd.dll"]);
    }

    [Theory]
    [InlineData("https://github.com/NVIDIA-RTX/Streamline/releases/download/v2.14.16/streamline-sdk-v2.14.16.zip", true)]
    [InlineData("https://raw.githubusercontent.com/NVIDIA/DLSS/v310.9.16/lib/Windows_x86_64/rel/nvngx_dlss.dll", true)]
    [InlineData("https://api.github.com/repos/NVIDIA/DLSS/releases", true)]
    [InlineData("http://github.com/NVIDIA-RTX/Streamline/releases", false)]
    [InlineData("https://evil.example.com/sl.interposer.dll", false)]
    [InlineData("https://github.com.evil.example.com/file.zip", false)]
    public void IsAllowedOfficialUrl_EnforcesHttpsAndGitHubAllowlist(string url, bool expected)
    {
        Assert.Equal(expected, NvidiaGitHubClient.IsAllowedOfficialUrl(url));
    }

    [Fact]
    public async Task DownloadAndStageAsync_ThrowsWhenUserDidNotAcceptLicenseTerms()
    {
        using var client = new NvidiaGitHubClient();
        var plan = new GitHubDownloadPlan(
            RequestedDlls: DllCatalog.ResolveRequiredDlls([FeatureId.Base]),
            StreamlineRelease: null,
            DlssRelease: null,
            UserAcceptedNvidiaLicenseTerms: false);

        await Assert.ThrowsAsync<InvalidOperationException>(() => client.DownloadAndStageAsync(plan));
    }

    [Fact]
    public void BuildPlannedSourceUrls_FrameGenerationWithoutSrRr_IncludesDlssFallbackUrl()
    {
        var fgDlls = DllCatalog.ResolveRequiredDlls([FeatureId.DlssFrameGeneration]);
        var slRelease = new StreamlineReleaseInfo(
            "v2.14.16", "Streamline 2.14.16", null,
            DllCatalog.StreamlineReleasesPageUrl,
            "streamline-sdk-v2.14.16.zip",
            "https://github.com/NVIDIA-RTX/Streamline/releases/download/v2.14.16/streamline-sdk-v2.14.16.zip",
            276000000, new Version(2, 14, 16), true);
        var dlssRelease = new DlssReleaseInfo(
            "v310.9.16", "DLSS 310.9.16", null,
            DllCatalog.DlssReleasesPageUrl,
            "https://api.github.com/repos/NVIDIA/DLSS/zipball/v310.9.16",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["nvngx_dlss.dll"] = "https://raw.githubusercontent.com/NVIDIA/DLSS/v310.9.16/lib/Windows_x86_64/rel/nvngx_dlss.dll",
                ["nvngx_dlssd.dll"] = "https://raw.githubusercontent.com/NVIDIA/DLSS/v310.9.16/lib/Windows_x86_64/rel/nvngx_dlssd.dll",
                ["nvngx_dlssg.dll"] = "https://raw.githubusercontent.com/NVIDIA/DLSS/v310.9.16/lib/Windows_x86_64/rel/nvngx_dlssg.dll",
            });

        var planned = NvidiaGitHubClient.BuildPlannedSourceUrls(fgDlls, slRelease, dlssRelease);

        Assert.Contains(slRelease.X64AssetDownloadUrl, planned);
        Assert.Contains(planned, u => u.Contains("fallback", StringComparison.OrdinalIgnoreCase) && u.Contains("nvngx_dlssg.dll"));
        Assert.DoesNotContain(planned, u => u.Contains("nvngx_dlss.dll"));
    }

    [Fact]
    public void OfficialLicenseUrls_AreAllowedByHostAllowlist()
    {
        Assert.True(NvidiaGitHubClient.IsAllowedOfficialUrl(DllCatalog.StreamlineLicenseUrl));
        Assert.True(NvidiaGitHubClient.IsAllowedOfficialUrl(DllCatalog.DlssLicenseUrl));
    }
}
