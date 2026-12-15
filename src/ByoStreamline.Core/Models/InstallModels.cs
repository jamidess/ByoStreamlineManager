using ByoStreamline.Core.Catalog;

namespace ByoStreamline.Core.Models;

public enum InstallItemOutcome
{
    Installed,
    SkippedNotSelected,
    RejectedVerificationFailed,
    FailedIoError,
}

public sealed record InstallItemResult(
    string FileName,
    InstallItemOutcome Outcome,
    string? FileVersion,
    string Message);

public sealed record InstallSummary(
    string TargetDirectory,
    IReadOnlyList<InstallItemResult> Items)
{
    public int InstalledCount => Items.Count(i => i.Outcome == InstallItemOutcome.Installed);
    public int RejectedCount => Items.Count(i => i.Outcome == InstallItemOutcome.RejectedVerificationFailed);
    public int ErrorCount => Items.Count(i => i.Outcome == InstallItemOutcome.FailedIoError);
    public bool AllSucceeded => RejectedCount == 0 && ErrorCount == 0 && InstalledCount > 0;
}

public sealed record UninstallSummary(
    string TargetDirectory,
    IReadOnlyList<string> RemovedFiles,
    IReadOnlyList<string> SkippedFiles,
    IReadOnlyList<string> Errors);

public sealed record StagedDllSource(
    DllDescriptor Descriptor,
    string StagedFilePath,
    string OriginDescription);
