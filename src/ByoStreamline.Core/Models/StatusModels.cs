using ByoStreamline.Core.Catalog;

namespace ByoStreamline.Core.Models;

public enum InstalledDllState
{
    Missing,
    InstalledValid,
    InstalledInvalid,
}

public sealed record InstalledDllStatus(
    DllDescriptor Descriptor,
    InstalledDllState State,
    string ExpectedPath,
    DllVerificationResult? Verification,
    bool IsLockedByRunningProcess = false)
{
    public string VersionDisplay => Verification?.FileVersion ?? "—";

    public string SignatureDisplay => State switch
    {
        InstalledDllState.Missing => "Not installed",
        InstalledDllState.InstalledValid => Verification?.SignatureResult.RevocationCheckedOfflineOnly == true
            ? "OK (NVIDIA, offline cache)"
            : "OK (NVIDIA Corporation)",
        InstalledDllState.InstalledInvalid => Verification is null
            ? "Invalid"
            : string.Join("; ", Verification.FailureReasons),
        _ => "Unknown",
    };
}

public sealed record FeatureReadiness(
    FeatureGroupDescriptor Feature,
    bool IsComplete,
    IReadOnlyList<string> MissingOrInvalidDlls);

public sealed record TargetDirectoryStatus(
    string TargetDirectory,
    bool DirectoryExists,
    bool DirectoryHasReparsePointWarning,
    IReadOnlyList<InstalledDllStatus> DllStatuses,
    IReadOnlyList<FeatureReadiness> FeatureReadinessList,
    IReadOnlyList<string> UnexpectedJsonFiles,
    IReadOnlyList<string> UnexpectedOtherFiles,
    IReadOnlyList<string>? LockedInstalledDlls = null)
{
    public IReadOnlyList<string> LockedDlls => LockedInstalledDlls ?? [];
    public int InstalledValidCount => DllStatuses.Count(d => d.State == InstalledDllState.InstalledValid);
    public int InstalledInvalidCount => DllStatuses.Count(d => d.State == InstalledDllState.InstalledInvalid);
}
