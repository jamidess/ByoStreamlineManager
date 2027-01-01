using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using ByoStreamline.Core.Catalog;
using ByoStreamline.Core.Models;
using ByoStreamline.Core.Verification;

namespace ByoStreamline.Core.Sources;

/// <summary>
/// Strictly user-initiated client for NVIDIA's official GitHub releases:
/// - Streamline v2 (v2.14.x+): https://github.com/NVIDIA-RTX/Streamline/releases
/// - DLSS SR &amp; Ray Reconstruction: https://github.com/NVIDIA/DLSS/releases
/// Enforces HTTPS-only requests against a strict GitHub host allowlist and requires explicit user consent.
/// </summary>
public sealed partial class NvidiaGitHubClient : IDisposable
{
    public const string StreamlineApiUrl = "https://api.github.com/repos/NVIDIA-RTX/Streamline/releases?per_page=15";
    public const string DlssApiUrl = "https://api.github.com/repos/NVIDIA/DLSS/releases?per_page=15";

    private const long MaxDownloadBytes = 1024L * 1024 * 1024; // 1 GB hard cap

    private static readonly HashSet<string> AllowedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "api.github.com",
        "github.com",
        "raw.githubusercontent.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
        "codeload.github.com",
    };

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly IDllVerifier _verifier;
    private readonly LocalSourceImporter _zipImporter;

    [GeneratedRegex(@"v?(?<major>\d+)\.(?<minor>\d+)(?:\.(?<patch>\d+))?", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex TagVersionRegex();

    public NvidiaGitHubClient(IDllVerifier? verifier = null, HttpClient? httpClient = null)
    {
        _verifier = verifier ?? new DllVerifier();
        _zipImporter = new LocalSourceImporter(_verifier);

        if (httpClient is not null)
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }
        else
        {
            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            };
            _httpClient = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromMinutes(10),
            };
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("ByoStreamlineManager/1.2 (+MIT-Standalone-BYO-Tool)");
            _httpClient.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            _ownsHttpClient = true;
        }
    }

    public static bool IsAllowedOfficialUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return AllowedHosts.Contains(uri.Host);
    }

    /// <summary>
    /// Fetches public release metadata from NVIDIA-RTX/Streamline and NVIDIA/DLSS.
    /// Must only be called after an explicit user click.
    /// </summary>
    public async Task<OfficialReleasesCatalog> FetchAvailableReleasesAsync(CancellationToken cancellationToken = default)
    {
        var streamlineTask = FetchStreamlineReleasesAsync(cancellationToken);
        var dlssTask = FetchDlssReleasesAsync(cancellationToken);

        await Task.WhenAll(streamlineTask, dlssTask).ConfigureAwait(false);
        return new OfficialReleasesCatalog(streamlineTask.Result, dlssTask.Result);
    }

    /// <summary>
    /// Builds the exact list of official download URLs that will be contacted for a given plan,
    /// so the UI can display them clearly before user confirmation.
    /// </summary>
    public static IReadOnlyList<string> BuildPlannedSourceUrls(
        IReadOnlyList<DllDescriptor> requestedDlls,
        StreamlineReleaseInfo? streamlineRelease,
        DlssReleaseInfo? dlssRelease)
    {
        var urls = new List<string>();
        var needsStreamline = requestedDlls.Any(d => d.PrimarySource == OfficialSourceRepository.Streamline);
        var dlssDirectDlls = requestedDlls.Where(d => d.PrimarySource == OfficialSourceRepository.Dlss).ToList();
        var dlssFallbackDlls = requestedDlls
            .Where(d => d.PrimarySource != OfficialSourceRepository.Dlss &&
                        d.FallbackSource == OfficialSourceRepository.Dlss)
            .ToList();

        if (needsStreamline && streamlineRelease is not null)
        {
            urls.Add(streamlineRelease.X64AssetDownloadUrl);
        }

        if (dlssRelease is not null)
        {
            foreach (var dll in dlssDirectDlls)
            {
                if (dlssRelease.DirectRelFileUrls.TryGetValue(dll.FileName, out var url))
                {
                    urls.Add(url);
                }
            }

            foreach (var dll in dlssFallbackDlls)
            {
                if (dlssRelease.DirectRelFileUrls.TryGetValue(dll.FileName, out var url))
                {
                    urls.Add($"[fallback if absent from Streamline ZIP] {url}");
                }
            }
        }

        return urls;
    }

    /// <summary>
    /// Downloads only the required official NVIDIA release artifacts into an isolated staging folder,
    /// extracts whitelisted release x64 DLLs, and verifies PE64 + Authenticode (NVIDIA Corporation).
    /// Throws if UserAcceptedNvidiaLicenseTerms is false.
    /// </summary>
    public async Task<StagedImportSession> DownloadAndStageAsync(
        GitHubDownloadPlan plan,
        IProgress<DownloadProgressReport>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!plan.UserAcceptedNvidiaLicenseTerms)
        {
            throw new InvalidOperationException(
                "User must explicitly acknowledge and accept downloading directly under NVIDIA's license terms before starting.");
        }

        if (plan.RequestedDlls.Count == 0)
        {
            throw new InvalidOperationException("No DLLs were selected for download.");
        }

        var stagingDir = FileSystemSecurity.CreateIsolatedStagingDirectory("github");
        var validCandidates = new List<DiscoveredDllCandidate>();
        var rejected = new List<DllVerificationResult>();
        var warnings = new List<string>();
        var tempZipPaths = new List<string>();

        try
        {
            var streamlineDlls = plan.RequestedDlls
                .Where(d => d.PrimarySource == OfficialSourceRepository.Streamline)
                .ToList();
            var dlssDlls = plan.RequestedDlls
                .Where(d => d.PrimarySource == OfficialSourceRepository.Dlss)
                .ToList();

            // 1. Download & extract x64 Streamline SDK release archive if needed.
            if (streamlineDlls.Count > 0)
            {
                if (plan.StreamlineRelease is null)
                {
                    throw new InvalidOperationException("A Streamline release must be selected.");
                }

                var slZipPath = Path.Combine(stagingDir, "streamline-sdk.zip");
                tempZipPaths.Add(slZipPath);

                await DownloadFileWithAllowlistAsync(
                    plan.StreamlineRelease.X64AssetDownloadUrl,
                    slZipPath,
                    $"Downloading {plan.StreamlineRelease.X64AssetName} from NVIDIA-RTX/Streamline...",
                    progress,
                    cancellationToken).ConfigureAwait(false);

                progress?.Report(new DownloadProgressReport(
                    "Extracting and verifying Streamline x64 binaries...",
                    null,
                    0,
                    null));

                using var zipSession = _zipImporter.ImportFromZip(
                    slZipPath,
                    streamlineDlls,
                    cancellationToken,
                    stage => progress?.Report(new DownloadProgressReport(stage, null, 0, null)));
                warnings.AddRange(zipSession.Warnings);
                rejected.AddRange(zipSession.RejectedCandidates);

                foreach (var candidate in zipSession.ValidCandidates)
                {
                    var persistentDir = Path.Combine(stagingDir, "verified", candidate.Descriptor.FileName);
                    Directory.CreateDirectory(persistentDir);
                    var persistentFile = Path.Combine(persistentDir, candidate.Descriptor.FileName);
                    File.Copy(candidate.SourcePath, persistentFile, overwrite: true);

                    validCandidates.Add(candidate with
                    {
                        SourcePath = persistentFile,
                        SourceDisplayName = $"NVIDIA-RTX/Streamline {plan.StreamlineRelease.TagName} ({candidate.ArchiveEntryPath})",
                    });
                }
            }

            // Check if fallback to NVIDIA/DLSS is needed for nvngx_dlssg.dll (if missing from a Streamline zip).
            var missingFallbackDlls = streamlineDlls
                .Where(d => d.FallbackSource == OfficialSourceRepository.Dlss &&
                            !validCandidates.Any(c => string.Equals(c.Descriptor.FileName, d.FileName, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            var allDlssTargets = dlssDlls.Concat(missingFallbackDlls).ToList();

            // 2. Download requested NVIDIA/DLSS release DLLs directly from lib/Windows_x86_64/rel/ (or zipball fallback).
            if (allDlssTargets.Count > 0)
            {
                if (plan.DlssRelease is null)
                {
                    throw new InvalidOperationException(
                        "An NVIDIA DLSS release must be selected to download the requested DLSS binaries (including fallback nvngx_dlssg.dll).");
                }

                var missingViaRaw = new List<DllDescriptor>();

                foreach (var dll in allDlssTargets)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!plan.DlssRelease.DirectRelFileUrls.TryGetValue(dll.FileName, out var directUrl))
                    {
                        missingViaRaw.Add(dll);
                        continue;
                    }

                    var targetSlotDir = Path.Combine(stagingDir, "verified", dll.FileName);
                    Directory.CreateDirectory(targetSlotDir);
                    var stagedDllPath = Path.Combine(targetSlotDir, dll.FileName);

                    try
                    {
                        await DownloadFileWithAllowlistAsync(
                            directUrl,
                            stagedDllPath,
                            $"Downloading {dll.FileName} from NVIDIA/DLSS {plan.DlssRelease.TagName}...",
                            progress,
                            cancellationToken).ConfigureAwait(false);

                        progress?.Report(new DownloadProgressReport(
                            $"Verifying PE64 & Authenticode signature for {dll.FileName}...",
                            null,
                            0,
                            null));

                        var verification = _verifier.Verify(stagedDllPath, dll.FileName);
                        if (verification.IsFullyValid)
                        {
                            validCandidates.Add(new DiscoveredDllCandidate(
                                Descriptor: dll,
                                SourceDisplayName: $"NVIDIA/DLSS {plan.DlssRelease.TagName} (lib/Windows_x86_64/rel/{dll.FileName})",
                                SourcePath: stagedDllPath,
                                ArchiveEntryPath: $"lib/Windows_x86_64/rel/{dll.FileName}",
                                Verification: verification,
                                PathPriorityScore: 100));
                        }
                        else
                        {
                            rejected.Add(verification);
                            FileSystemSecurity.TryDeleteDirectory(targetSlotDir);
                        }
                    }
                    catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
                    {
                        FileSystemSecurity.TryDeleteDirectory(targetSlotDir);
                        missingViaRaw.Add(dll);
                    }
                }

                // Fallback to tag zipball only if a direct raw file returned 404 on an older tag.
                if (missingViaRaw.Count > 0 && !string.IsNullOrWhiteSpace(plan.DlssRelease.ZipballUrl))
                {
                    var dlssZipPath = Path.Combine(stagingDir, "dlss-sdk.zip");
                    tempZipPaths.Add(dlssZipPath);

                    await DownloadFileWithAllowlistAsync(
                        plan.DlssRelease.ZipballUrl,
                        dlssZipPath,
                        $"Downloading NVIDIA/DLSS {plan.DlssRelease.TagName} release archive...",
                        progress,
                        cancellationToken).ConfigureAwait(false);

                    using var zipSession = _zipImporter.ImportFromZip(
                        dlssZipPath,
                        missingViaRaw,
                        cancellationToken,
                        stage => progress?.Report(new DownloadProgressReport(stage, null, 0, null)));
                    warnings.AddRange(zipSession.Warnings);
                    rejected.AddRange(zipSession.RejectedCandidates);

                    foreach (var candidate in zipSession.ValidCandidates)
                    {
                        var persistentDir = Path.Combine(stagingDir, "verified", candidate.Descriptor.FileName);
                        Directory.CreateDirectory(persistentDir);
                        var persistentFile = Path.Combine(persistentDir, candidate.Descriptor.FileName);
                        File.Copy(candidate.SourcePath, persistentFile, overwrite: true);

                        validCandidates.Add(candidate with
                        {
                            SourcePath = persistentFile,
                            SourceDisplayName = $"NVIDIA/DLSS {plan.DlssRelease.TagName} ({candidate.ArchiveEntryPath})",
                        });
                    }
                }
            }

            // Delete downloaded ZIP archives immediately after extraction; only verified staged DLLs remain.
            foreach (var zip in tempZipPaths)
            {
                try
                {
                    if (File.Exists(zip))
                    {
                        File.Delete(zip);
                    }
                }
                catch
                {
                    // Ignore cleanup failure.
                }
            }

            return new StagedImportSession(stagingDir, validCandidates, rejected, warnings);
        }
        catch
        {
            FileSystemSecurity.TryDeleteDirectory(stagingDir);
            throw;
        }
    }

    private async Task<IReadOnlyList<StreamlineReleaseInfo>> FetchStreamlineReleasesAsync(CancellationToken cancellationToken)
    {
        var json = await GetStringWithAllowlistAsync(StreamlineApiUrl, cancellationToken).ConfigureAwait(false);
        return ParseStreamlineReleasesJson(json);
    }

    private async Task<IReadOnlyList<DlssReleaseInfo>> FetchDlssReleasesAsync(CancellationToken cancellationToken)
    {
        var json = await GetStringWithAllowlistAsync(DlssApiUrl, cancellationToken).ConfigureAwait(false);
        return ParseDlssReleasesJson(json);
    }

    internal static IReadOnlyList<StreamlineReleaseInfo> ParseStreamlineReleasesJson(string json)
    {
        var list = new List<StreamlineReleaseInfo>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            return list;
        }

        foreach (var rel in doc.RootElement.EnumerateArray())
        {
            if (rel.TryGetProperty("draft", out var draftProp) && draftProp.GetBoolean())
            {
                continue;
            }

            var tag = rel.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() : null;
            if (string.IsNullOrWhiteSpace(tag))
            {
                continue;
            }

            var name = rel.TryGetProperty("name", out var nameProp) ? nameProp.GetString() ?? tag : tag;
            var htmlUrl = rel.TryGetProperty("html_url", out var htmlProp)
                ? htmlProp.GetString() ?? DllCatalog.StreamlineReleasesPageUrl
                : DllCatalog.StreamlineReleasesPageUrl;
            DateTimeOffset? publishedAt = rel.TryGetProperty("published_at", out var pubProp) &&
                                          pubProp.ValueKind == JsonValueKind.String &&
                                          DateTimeOffset.TryParse(pubProp.GetString(), out var parsedDate)
                ? parsedDate
                : null;

            if (!rel.TryGetProperty("assets", out var assetsProp) || assetsProp.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            var chosenAsset = SelectBestStreamlineX64Asset(assetsProp, tag);
            if (chosenAsset is null)
            {
                continue;
            }

            var parsedVersion = TryParseTagVersion(tag);
            var meetsMin = parsedVersion is not null && parsedVersion >= DllCatalog.MinimumRecommendedStreamlineVersion;

            list.Add(new StreamlineReleaseInfo(
                TagName: tag,
                ReleaseName: name,
                PublishedAt: publishedAt,
                HtmlUrl: htmlUrl,
                X64AssetName: chosenAsset.Value.Name,
                X64AssetDownloadUrl: chosenAsset.Value.Url,
                X64AssetSizeBytes: chosenAsset.Value.Size,
                ParsedVersion: parsedVersion,
                MeetsRecommendedMinimum: meetsMin));
        }

        // Order recommended v2.14+ releases first, newest first.
        return list
            .OrderByDescending(r => r.MeetsRecommendedMinimum)
            .ThenByDescending(r => r.ParsedVersion ?? new Version(0, 0, 0))
            .ToList();
    }

    internal static IReadOnlyList<DlssReleaseInfo> ParseDlssReleasesJson(string json)
    {
        var list = new List<DlssReleaseInfo>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            return list;
        }

        foreach (var rel in doc.RootElement.EnumerateArray())
        {
            if (rel.TryGetProperty("draft", out var draftProp) && draftProp.GetBoolean())
            {
                continue;
            }

            var tag = rel.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() : null;
            if (string.IsNullOrWhiteSpace(tag))
            {
                continue;
            }

            var name = rel.TryGetProperty("name", out var nameProp) ? nameProp.GetString() ?? tag : tag;
            var htmlUrl = rel.TryGetProperty("html_url", out var htmlProp)
                ? htmlProp.GetString() ?? DllCatalog.DlssReleasesPageUrl
                : DllCatalog.DlssReleasesPageUrl;
            var zipballUrl = rel.TryGetProperty("zipball_url", out var zipProp)
                ? zipProp.GetString() ?? string.Empty
                : string.Empty;
            DateTimeOffset? publishedAt = rel.TryGetProperty("published_at", out var pubProp) &&
                                          pubProp.ValueKind == JsonValueKind.String &&
                                          DateTimeOffset.TryParse(pubProp.GetString(), out var parsedDate)
                ? parsedDate
                : null;

            var encodedTag = Uri.EscapeDataString(tag);
            var directUrls = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["nvngx_dlss.dll"] = $"https://raw.githubusercontent.com/NVIDIA/DLSS/{encodedTag}/lib/Windows_x86_64/rel/nvngx_dlss.dll",
                ["nvngx_dlssd.dll"] = $"https://raw.githubusercontent.com/NVIDIA/DLSS/{encodedTag}/lib/Windows_x86_64/rel/nvngx_dlssd.dll",
                ["nvngx_dlssg.dll"] = $"https://raw.githubusercontent.com/NVIDIA/DLSS/{encodedTag}/lib/Windows_x86_64/rel/nvngx_dlssg.dll",
            };

            list.Add(new DlssReleaseInfo(
                TagName: tag,
                ReleaseName: name,
                PublishedAt: publishedAt,
                HtmlUrl: htmlUrl,
                ZipballUrl: zipballUrl,
                DirectRelFileUrls: directUrls));
        }

        return list;
    }

    internal static (string Name, string Url, long Size)? SelectBestStreamlineX64Asset(JsonElement assetsArray, string tag)
    {
        (string Name, string Url, long Size, int Score)? best = null;

        foreach (var asset in assetsArray.EnumerateArray())
        {
            var name = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
            var url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
            var size = asset.TryGetProperty("size", out var s) && s.TryGetInt64(out var parsedSize) ? parsedSize : 0L;

            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url))
            {
                continue;
            }

            if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || !IsAllowedOfficialUrl(url))
            {
                continue;
            }

            var lower = name.ToLowerInvariant();
            if (lower.Contains("aarch64") || lower.Contains("arm64") || lower.Contains("linux") || lower.Contains("x86"))
            {
                continue;
            }

            var score = 0;
            if (lower.Equals($"streamline-sdk-{tag.ToLowerInvariant()}.zip", StringComparison.Ordinal))
            {
                score += 100;
            }
            else if (lower.Contains("streamline-sdk") || lower.Contains("x64"))
            {
                score += 50;
            }

            if (best is null || score > best.Value.Score)
            {
                best = (name, url, size, score);
            }
        }

        return best is null ? null : (best.Value.Name, best.Value.Url, best.Value.Size);
    }

    internal static Version? TryParseTagVersion(string tag)
    {
        var match = TagVersionRegex().Match(tag);
        if (!match.Success)
        {
            return null;
        }

        var major = int.Parse(match.Groups["major"].Value);
        var minor = int.Parse(match.Groups["minor"].Value);
        var patch = match.Groups["patch"].Success ? int.Parse(match.Groups["patch"].Value) : 0;
        return new Version(major, minor, patch);
    }

    private async Task<string> GetStringWithAllowlistAsync(string url, CancellationToken cancellationToken)
    {
        using var response = await SendWithAllowlistedRedirectsAsync(url, HttpCompletionOption.ResponseContentRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task DownloadFileWithAllowlistAsync(
        string url,
        string destinationPath,
        string stageLabel,
        IProgress<DownloadProgressReport>? progress,
        CancellationToken cancellationToken)
    {
        using var response = await SendWithAllowlistedRedirectsAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var totalBytes = response.Content.Headers.ContentLength;
        if (totalBytes is > MaxDownloadBytes)
        {
            throw new InvalidOperationException($"Remote file exceeds maximum allowed size ({MaxDownloadBytes} bytes).");
        }

        progress?.Report(new DownloadProgressReport(stageLabel, totalBytes.HasValue ? 0 : null, 0, totalBytes));

        await using var netStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var fileStream = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

        var buffer = new byte[81920];
        long received = 0;
        var lastReportedAt = Environment.TickCount64;
        int bytesRead;

        while ((bytesRead = await netStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            received += bytesRead;
            if (received > MaxDownloadBytes)
            {
                throw new InvalidOperationException("Download exceeded maximum allowed size.");
            }

            await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);

            var now = Environment.TickCount64;
            if (now - lastReportedAt >= 120 || (totalBytes.HasValue && received == totalBytes.Value))
            {
                lastReportedAt = now;
                double? pct = totalBytes is > 0 ? Math.Clamp(received * 100.0 / totalBytes.Value, 0, 100) : null;
                progress?.Report(new DownloadProgressReport(stageLabel, pct, received, totalBytes));
            }
        }
    }

    private async Task<HttpResponseMessage> SendWithAllowlistedRedirectsAsync(
        string initialUrl,
        HttpCompletionOption completionOption,
        CancellationToken cancellationToken)
    {
        var currentUrl = initialUrl;
        const int maxRedirects = 5;

        for (var i = 0; i <= maxRedirects; i++)
        {
            if (!IsAllowedOfficialUrl(currentUrl))
            {
                throw new InvalidOperationException(
                    $"Blocked download URL outside NVIDIA's official GitHub hosts: {currentUrl}");
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, currentUrl);
            var response = await _httpClient.SendAsync(request, completionOption, cancellationToken).ConfigureAwait(false);

            if ((int)response.StatusCode is >= 300 and <= 399 && response.Headers.Location is not null)
            {
                var nextUri = response.Headers.Location.IsAbsoluteUri
                    ? response.Headers.Location
                    : new Uri(new Uri(currentUrl), response.Headers.Location);
                response.Dispose();
                currentUrl = nextUri.AbsoluteUri;
                continue;
            }

            return response;
        }

        throw new InvalidOperationException("Too many HTTP redirects while contacting GitHub.");
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }
}
