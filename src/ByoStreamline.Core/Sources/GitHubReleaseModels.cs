using ByoStreamline.Core.Catalog;

namespace ByoStreamline.Core.Sources;

public sealed record StreamlineReleaseInfo(
    string TagName,
    string ReleaseName,
    DateTimeOffset? PublishedAt,
    string HtmlUrl,
    string X64AssetName,
    string X64AssetDownloadUrl,
    long X64AssetSizeBytes,
    Version? ParsedVersion,
    bool MeetsRecommendedMinimum)
{
    public string DisplayLabel
    {
        get
        {
            var sizeMb = X64AssetSizeBytes > 0 ? $" ({X64AssetSizeBytes / (1024.0 * 1024.0):F1} MB)" : string.Empty;
            var date = PublishedAt.HasValue ? $" • {PublishedAt.Value:yyyy-MM-dd}" : string.Empty;
            var note = MeetsRecommendedMinimum ? string.Empty : " [older than v2.14]";
            return $"{TagName}{date}{sizeMb}{note}";
        }
    }
}

public sealed record DlssReleaseInfo(
    string TagName,
    string ReleaseName,
    DateTimeOffset? PublishedAt,
    string HtmlUrl,
    string ZipballUrl,
    IReadOnlyDictionary<string, string> DirectRelFileUrls)
{
    public string DisplayLabel
    {
        get
        {
            var date = PublishedAt.HasValue ? $" • {PublishedAt.Value:yyyy-MM-dd}" : string.Empty;
            return $"{TagName}{date}";
        }
    }
}

public sealed record OfficialReleasesCatalog(
    IReadOnlyList<StreamlineReleaseInfo> StreamlineReleases,
    IReadOnlyList<DlssReleaseInfo> DlssReleases);

public sealed record GitHubDownloadPlan(
    IReadOnlyList<DllDescriptor> RequestedDlls,
    StreamlineReleaseInfo? StreamlineRelease,
    DlssReleaseInfo? DlssRelease,
    bool UserAcceptedNvidiaLicenseTerms);

public sealed record DownloadProgressReport(
    string StageMessage,
    double? PercentComplete,
    long BytesReceived,
    long? TotalBytes);
