namespace ByoStreamline.Core.Catalog;

/// <summary>
/// Authoritative 10-DLL whitelist and feature-group dependency catalog.
/// Never manages sl_nvperf.dll, .json override files, or any non-whitelisted binary.
/// </summary>
public static class DllCatalog
{
    public const string ExpectedLeafSignerCommonName = "NVIDIA Corporation";

    public const string StreamlineReleasesPageUrl = "https://github.com/NVIDIA-RTX/Streamline/releases";
    public const string StreamlineRepoUrl = "https://github.com/NVIDIA-RTX/Streamline";
    public const string StreamlineLicenseUrl = "https://github.com/NVIDIA-RTX/Streamline/blob/main/license.txt";
    public const string DlssReleasesPageUrl = "https://github.com/NVIDIA/DLSS/releases";
    public const string DlssRepoUrl = "https://github.com/NVIDIA/DLSS";
    public const string DlssLicenseUrl = "https://github.com/NVIDIA/DLSS/blob/main/LICENSE.txt";

    public static readonly Version MinimumRecommendedStreamlineVersion = new(2, 14, 0);

    /// <summary>
    /// Exact ordered whitelist of the 10 allowed x64 DLLs.
    /// </summary>
    public static IReadOnlyList<DllDescriptor> AllDlls { get; } =
    [
        new(
            FileName: "sl.interposer.dll",
            PrimaryFeature: FeatureId.Base,
            PrimarySource: OfficialSourceRepository.Streamline,
            PreferredArchiveSubPath: "bin/x64/sl.interposer.dll",
            RoleDescription: "Streamline core interposer (required)"),
        new(
            FileName: "sl.common.dll",
            PrimaryFeature: FeatureId.Base,
            PrimarySource: OfficialSourceRepository.Streamline,
            PreferredArchiveSubPath: "bin/x64/sl.common.dll",
            RoleDescription: "Streamline common runtime (required)"),
        new(
            FileName: "sl.dlss.dll",
            PrimaryFeature: FeatureId.DlssSuperResolution,
            PrimarySource: OfficialSourceRepository.Streamline,
            PreferredArchiveSubPath: "bin/x64/sl.dlss.dll",
            RoleDescription: "Streamline DLSS SR / DLAA plugin"),
        new(
            FileName: "nvngx_dlss.dll",
            PrimaryFeature: FeatureId.DlssSuperResolution,
            PrimarySource: OfficialSourceRepository.Dlss,
            PreferredArchiveSubPath: "lib/Windows_x86_64/rel/nvngx_dlss.dll",
            RoleDescription: "DLSS Super Resolution & DLAA runtime"),
        new(
            FileName: "sl.dlss_d.dll",
            PrimaryFeature: FeatureId.DlssRayReconstruction,
            PrimarySource: OfficialSourceRepository.Streamline,
            PreferredArchiveSubPath: "bin/x64/sl.dlss_d.dll",
            RoleDescription: "Streamline Ray Reconstruction plugin"),
        new(
            FileName: "nvngx_dlssd.dll",
            PrimaryFeature: FeatureId.DlssRayReconstruction,
            PrimarySource: OfficialSourceRepository.Dlss,
            PreferredArchiveSubPath: "lib/Windows_x86_64/rel/nvngx_dlssd.dll",
            RoleDescription: "DLSS Ray Reconstruction runtime"),
        new(
            FileName: "sl.reflex.dll",
            PrimaryFeature: FeatureId.Reflex,
            PrimarySource: OfficialSourceRepository.Streamline,
            PreferredArchiveSubPath: "bin/x64/sl.reflex.dll",
            RoleDescription: "Streamline Reflex plugin"),
        new(
            FileName: "sl.pcl.dll",
            PrimaryFeature: FeatureId.Reflex,
            PrimarySource: OfficialSourceRepository.Streamline,
            PreferredArchiveSubPath: "bin/x64/sl.pcl.dll",
            RoleDescription: "PC Latency (PCL) stats plugin"),
        new(
            FileName: "sl.dlss_g.dll",
            PrimaryFeature: FeatureId.DlssFrameGeneration,
            PrimarySource: OfficialSourceRepository.Streamline,
            PreferredArchiveSubPath: "bin/x64/sl.dlss_g.dll",
            RoleDescription: "Streamline DLSS Frame Generation plugin"),
        new(
            FileName: "nvngx_dlssg.dll",
            PrimaryFeature: FeatureId.DlssFrameGeneration,
            PrimarySource: OfficialSourceRepository.Streamline,
            PreferredArchiveSubPath: "bin/x64/nvngx_dlssg.dll",
            RoleDescription: "DLSS Frame Generation runtime",
            FallbackSource: OfficialSourceRepository.Dlss,
            FallbackArchiveSubPath: "lib/Windows_x86_64/rel/nvngx_dlssg.dll"),
    ];

    private static readonly Dictionary<string, DllDescriptor> ByName =
        AllDlls.ToDictionary(d => d.FileName, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// All feature groups with their exact GPU requirements and transitive DLL requirements.
    /// </summary>
    public static IReadOnlyList<FeatureGroupDescriptor> AllFeatures { get; } =
    [
        new(
            Id: FeatureId.Base,
            DisplayName: "Base (Required)",
            ShortCode: "Base",
            GpuRequirement: "NVIDIA GeForce RTX",
            DirectDlls: ["sl.interposer.dll", "sl.common.dll"],
            Dependencies: [],
            AllRequiredDlls: ["sl.interposer.dll", "sl.common.dll"]),
        new(
            Id: FeatureId.DlssSuperResolution,
            DisplayName: "DLSS Super Resolution & DLAA",
            ShortCode: "SR / DLAA",
            GpuRequirement: "RTX 20 / 30 / 40 / 50",
            DirectDlls: ["sl.dlss.dll", "nvngx_dlss.dll"],
            Dependencies: [FeatureId.Base],
            AllRequiredDlls: ["sl.interposer.dll", "sl.common.dll", "sl.dlss.dll", "nvngx_dlss.dll"]),
        new(
            Id: FeatureId.DlssRayReconstruction,
            DisplayName: "DLSS Ray Reconstruction (RR)",
            ShortCode: "RR",
            GpuRequirement: "RTX 20 / 30 / 40 / 50",
            DirectDlls: ["sl.dlss_d.dll", "nvngx_dlssd.dll"],
            Dependencies: [FeatureId.Base],
            AllRequiredDlls: ["sl.interposer.dll", "sl.common.dll", "sl.dlss_d.dll", "nvngx_dlssd.dll"]),
        new(
            Id: FeatureId.Reflex,
            DisplayName: "NVIDIA Reflex",
            ShortCode: "Reflex",
            GpuRequirement: "GTX 900+ / RTX",
            DirectDlls: ["sl.reflex.dll", "sl.pcl.dll"],
            Dependencies: [FeatureId.Base],
            AllRequiredDlls: ["sl.interposer.dll", "sl.common.dll", "sl.reflex.dll", "sl.pcl.dll"]),
        new(
            Id: FeatureId.DlssFrameGeneration,
            DisplayName: "DLSS Frame Generation (FG)",
            ShortCode: "FG",
            GpuRequirement: "RTX 40 / 50 (+ Windows HAGS)",
            DirectDlls: ["sl.dlss_g.dll", "nvngx_dlssg.dll"],
            Dependencies: [FeatureId.Base, FeatureId.Reflex],
            AllRequiredDlls:
            [
                "sl.interposer.dll",
                "sl.common.dll",
                "sl.reflex.dll",
                "sl.pcl.dll",
                "sl.dlss_g.dll",
                "nvngx_dlssg.dll",
            ]),
    ];

    private static readonly Dictionary<FeatureId, FeatureGroupDescriptor> FeaturesById =
        AllFeatures.ToDictionary(f => f.Id);

    /// <summary>
    /// Strict exact filename check against the 10-DLL whitelist.
    /// Rejects any path separators, traversal sequences, .json files, sl_nvperf.dll, or unknown names.
    /// </summary>
    public static bool TryGetByFileName(string? fileName, out DllDescriptor? descriptor)
    {
        descriptor = null;
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        // Reject any path components or whitespace padding.
        if (fileName.Contains('\\') || fileName.Contains('/') || fileName.Contains(':') ||
            fileName.Contains("..", StringComparison.Ordinal) ||
            fileName.Trim().Length != fileName.Length)
        {
            return false;
        }

        return ByName.TryGetValue(fileName, out descriptor);
    }

    public static bool IsWhitelistedFileName(string? fileName) =>
        TryGetByFileName(fileName, out _);

    public static FeatureGroupDescriptor GetFeature(FeatureId featureId) =>
        FeaturesById[featureId];

    /// <summary>
    /// Expands a set of requested features with all transitive dependencies (always includes Base;
    /// Frame Generation automatically includes Reflex).
    /// </summary>
    public static IReadOnlySet<FeatureId> ExpandFeatureDependencies(IEnumerable<FeatureId> requestedFeatures)
    {
        var resolved = new HashSet<FeatureId> { FeatureId.Base };
        var queue = new Queue<FeatureId>(requestedFeatures);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!FeaturesById.TryGetValue(current, out var group))
            {
                continue;
            }

            if (resolved.Add(current))
            {
                foreach (var dep in group.Dependencies)
                {
                    if (!resolved.Contains(dep))
                    {
                        queue.Enqueue(dep);
                    }
                }
            }
            else if (current == FeatureId.Base)
            {
                foreach (var dep in group.Dependencies)
                {
                    queue.Enqueue(dep);
                }
            }
        }

        return resolved;
    }

    /// <summary>
    /// Resolves the exact ordered list of whitelisted DLL descriptors needed for the given features.
    /// </summary>
    public static IReadOnlyList<DllDescriptor> ResolveRequiredDlls(IEnumerable<FeatureId> requestedFeatures)
    {
        var expanded = ExpandFeatureDependencies(requestedFeatures);
        var requiredNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var featureId in expanded)
        {
            foreach (var dll in FeaturesById[featureId].AllRequiredDlls)
            {
                requiredNames.Add(dll);
            }
        }

        return AllDlls.Where(d => requiredNames.Contains(d.FileName)).ToList();
    }

    /// <summary>
    /// Returns the features associated with a named preset.
    /// </summary>
    public static IReadOnlySet<FeatureId> GetPresetFeatures(FeaturePreset preset) => preset switch
    {
        FeaturePreset.Rtx2030Recommended => ExpandFeatureDependencies(
        [
            FeatureId.Base,
            FeatureId.DlssSuperResolution,
            FeatureId.DlssRayReconstruction,
            FeatureId.Reflex,
        ]),
        FeaturePreset.Rtx4050Full => ExpandFeatureDependencies(
        [
            FeatureId.Base,
            FeatureId.DlssSuperResolution,
            FeatureId.DlssRayReconstruction,
            FeatureId.Reflex,
            FeatureId.DlssFrameGeneration,
        ]),
        FeaturePreset.DlssSuperResolutionOnly => ExpandFeatureDependencies(
        [
            FeatureId.Base,
            FeatureId.DlssSuperResolution,
        ]),
        FeaturePreset.ReflexOnly => ExpandFeatureDependencies(
        [
            FeatureId.Base,
            FeatureId.Reflex,
        ]),
        _ => ExpandFeatureDependencies([FeatureId.Base]),
    };

    /// <summary>
    /// Identifies which built-in preset matches an arbitrary feature selection (or Custom if none matches).
    /// </summary>
    public static FeaturePreset DetectMatchingPreset(IEnumerable<FeatureId> selectedFeatures)
    {
        var expanded = ExpandFeatureDependencies(selectedFeatures);

        FeaturePreset[] presets =
        [
            FeaturePreset.Rtx4050Full,
            FeaturePreset.Rtx2030Recommended,
            FeaturePreset.ReflexOnly,
            FeaturePreset.DlssSuperResolutionOnly,
        ];

        foreach (var preset in presets)
        {
            if (expanded.SetEquals(GetPresetFeatures(preset)))
            {
                return preset;
            }
        }

        return FeaturePreset.Custom;
    }
}
