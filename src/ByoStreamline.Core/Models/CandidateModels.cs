using ByoStreamline.Core.Catalog;

namespace ByoStreamline.Core.Models;

public sealed record TargetPreset(
    string Label,
    string Path,
    string SourceHint,
    bool DirectoryExists,
    bool ParentAppDetected);

public sealed record GameLibraryLocation(
    string StoreName,
    string RootPath);

public sealed record DiscoveredDllCandidate(
    DllDescriptor Descriptor,
    string SourceDisplayName,
    string SourcePath,
    string? ArchiveEntryPath,
    DllVerificationResult Verification,
    int PathPriorityScore)
{
    public string FileVersionDisplay => Verification.FileVersion ?? "Unknown";
    public Version SortVersion => Verification.ParsedVersion ?? new Version(0, 0, 0, 0);
}

public sealed record SystemHardwareHint(
    IReadOnlyList<string> GpuNames,
    bool HasNvidiaGpu,
    bool? HardwareAcceleratedGpuSchedulingEnabled,
    string SummaryText,
    FeaturePreset? RecommendedPreset = null);
