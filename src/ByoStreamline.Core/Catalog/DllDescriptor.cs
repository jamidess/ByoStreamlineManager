namespace ByoStreamline.Core.Catalog;

/// <summary>
/// Immutable descriptor for one of the 10 strictly whitelisted x64 runtime DLLs.
/// </summary>
public sealed record DllDescriptor(
    string FileName,
    FeatureId PrimaryFeature,
    OfficialSourceRepository PrimarySource,
    string PreferredArchiveSubPath,
    string RoleDescription,
    OfficialSourceRepository? FallbackSource = null,
    string? FallbackArchiveSubPath = null);

/// <summary>
/// Immutable descriptor for a feature group and its exact DLL dependencies.
/// </summary>
public sealed record FeatureGroupDescriptor(
    FeatureId Id,
    string DisplayName,
    string ShortCode,
    string GpuRequirement,
    IReadOnlyList<string> DirectDlls,
    IReadOnlyList<FeatureId> Dependencies,
    IReadOnlyList<string> AllRequiredDlls);
