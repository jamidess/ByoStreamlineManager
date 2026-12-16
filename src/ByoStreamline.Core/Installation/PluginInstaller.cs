using ByoStreamline.Core.Catalog;
using ByoStreamline.Core.Models;
using ByoStreamline.Core.Verification;

namespace ByoStreamline.Core.Installation;

/// <summary>
/// Performs verify-before-write installation and strict whitelist-only uninstallation.
/// Never writes any unverified binary, non-whitelisted filename, .json file, or symlink to the target directory.
/// </summary>
public sealed class PluginInstaller
{
    private readonly IDllVerifier _verifier;

    public PluginInstaller(IDllVerifier? verifier = null)
    {
        _verifier = verifier ?? new DllVerifier();
    }

    public InstallSummary Install(
        string targetDirectory,
        IEnumerable<StagedDllSource> sources,
        IReadOnlySet<string>? selectedFileNamesFilter = null)
    {
        var normalizedTarget = FileSystemSecurity.EnsureSafeTargetDirectory(targetDirectory);
        var stagingDir = FileSystemSecurity.CreateIsolatedStagingDirectory("install");
        var results = new List<InstallItemResult>();

        try
        {
            var index = 0;
            foreach (var source in sources)
            {
                var fileName = source.Descriptor.FileName;
                if (!DllCatalog.TryGetByFileName(fileName, out var descriptor) || descriptor is null)
                {
                    results.Add(new InstallItemResult(
                        fileName,
                        InstallItemOutcome.RejectedVerificationFailed,
                        null,
                        "Filename is not in the strict 10-DLL whitelist."));
                    continue;
                }

                if (selectedFileNamesFilter is not null && !selectedFileNamesFilter.Contains(descriptor.FileName))
                {
                    results.Add(new InstallItemResult(
                        descriptor.FileName,
                        InstallItemOutcome.SkippedNotSelected,
                        null,
                        "Skipped (not part of selected feature set)."));
                    continue;
                }

                if (string.IsNullOrWhiteSpace(source.StagedFilePath) || !File.Exists(source.StagedFilePath))
                {
                    results.Add(new InstallItemResult(
                        descriptor.FileName,
                        InstallItemOutcome.FailedIoError,
                        null,
                        "Source file no longer exists."));
                    continue;
                }

                if (FileSystemSecurity.IsReparsePoint(source.StagedFilePath))
                {
                    results.Add(new InstallItemResult(
                        descriptor.FileName,
                        InstallItemOutcome.RejectedVerificationFailed,
                        null,
                        "Source file is a symbolic link or reparse point."));
                    continue;
                }

                // Snapshot into isolated staging to eliminate TOCTOU races between verification and write.
                var slotDir = Path.Combine(stagingDir, $"i{index++}");
                Directory.CreateDirectory(slotDir);
                var snapshotPath = Path.Combine(slotDir, descriptor.FileName);

                try
                {
                    File.Copy(source.StagedFilePath, snapshotPath, overwrite: true);
                }
                catch (Exception ex)
                {
                    results.Add(new InstallItemResult(
                        descriptor.FileName,
                        InstallItemOutcome.FailedIoError,
                        null,
                        $"Failed to stage source file: {ex.Message}"));
                    continue;
                }

                // Full mandatory security verification gate BEFORE touching the target folder.
                var verification = _verifier.Verify(snapshotPath, descriptor.FileName);
                if (!verification.IsFullyValid)
                {
                    results.Add(new InstallItemResult(
                        descriptor.FileName,
                        InstallItemOutcome.RejectedVerificationFailed,
                        verification.FileVersion,
                        string.Join(" ", verification.FailureReasons)));
                    continue;
                }

                string destPath;
                try
                {
                    destPath = FileSystemSecurity.GetSafeWhitelistedDestinationPath(normalizedTarget, descriptor);
                }
                catch (Exception ex)
                {
                    results.Add(new InstallItemResult(
                        descriptor.FileName,
                        InstallItemOutcome.RejectedVerificationFailed,
                        verification.FileVersion,
                        ex.Message));
                    continue;
                }

                // Atomic write via temporary file in target directory followed by overwrite move.
                var tempDestPath = Path.Combine(normalizedTarget, $".{descriptor.FileName}.{Guid.NewGuid():N}.tmp");
                try
                {
                    File.Copy(snapshotPath, tempDestPath, overwrite: false);
                    File.Move(tempDestPath, destPath, overwrite: true);

                    results.Add(new InstallItemResult(
                        descriptor.FileName,
                        InstallItemOutcome.Installed,
                        verification.FileVersion,
                        $"Installed verified x64 DLL (v{verification.FileVersion ?? "unknown"}) from {source.OriginDescription}."));
                }
                catch (IOException ex)
                {
                    TryDeleteFile(tempDestPath);
                    var reason = FileSystemSecurity.IsSharingViolation(ex)
                        ? $"Cannot update {descriptor.FileName} because it is locked by a running application. Close the target application (e.g., Wildfire) before updating or uninstalling DLLs."
                        : $"Cannot write {descriptor.FileName} — close any application using it (e.g., Wildfire) and try again. ({ex.Message})";

                    results.Add(new InstallItemResult(
                        descriptor.FileName,
                        InstallItemOutcome.FailedIoError,
                        verification.FileVersion,
                        reason));
                }
                catch (UnauthorizedAccessException ex)
                {
                    TryDeleteFile(tempDestPath);
                    var reason = FileSystemSecurity.IsFileLockedByRunningProcess(destPath)
                        ? $"Cannot update {descriptor.FileName} because it is locked by a running application. Close the target application (e.g., Wildfire) before updating or uninstalling DLLs."
                        : $"Access denied writing {descriptor.FileName} (close any running target application such as Wildfire, or check folder permissions): {ex.Message}";

                    results.Add(new InstallItemResult(
                        descriptor.FileName,
                        InstallItemOutcome.FailedIoError,
                        verification.FileVersion,
                        reason));
                }
            }
        }
        finally
        {
            FileSystemSecurity.TryDeleteDirectory(stagingDir);
        }

        return new InstallSummary(normalizedTarget, results);
    }

    /// <summary>
    /// Removes ONLY the 10 strictly whitelisted Streamline/DLSS DLLs from the target directory.
    /// Never removes unrelated files or follows symlinks/reparse points.
    /// </summary>
    public UninstallSummary Uninstall(string targetDirectory)
    {
        if (!FileSystemSecurity.TryValidateTargetDirectoryPath(targetDirectory, out var normalizedTarget, out var error))
        {
            return new UninstallSummary(
                targetDirectory ?? string.Empty,
                RemovedFiles: [],
                SkippedFiles: [],
                Errors: [error ?? "Invalid target directory."]);
        }

        if (!Directory.Exists(normalizedTarget))
        {
            return new UninstallSummary(normalizedTarget, [], [], []);
        }

        var removed = new List<string>();
        var skipped = new List<string>();
        var errors = new List<string>();

        foreach (var descriptor in DllCatalog.AllDlls)
        {
            var path = Path.Combine(normalizedTarget, descriptor.FileName);
            if (!File.Exists(path))
            {
                continue;
            }

            if (FileSystemSecurity.IsReparsePoint(path))
            {
                skipped.Add(descriptor.FileName);
                errors.Add($"Skipped '{descriptor.FileName}' because it is a symbolic link or reparse point.");
                continue;
            }

            try
            {
                File.Delete(path);
                removed.Add(descriptor.FileName);
            }
            catch (IOException ex) when (FileSystemSecurity.IsSharingViolation(ex))
            {
                errors.Add($"Cannot remove '{descriptor.FileName}' because it is locked by a running application. Close the target application (e.g., Wildfire) before updating or uninstalling DLLs.");
            }
            catch (Exception ex)
            {
                errors.Add($"Could not remove '{descriptor.FileName}' (close the target application, e.g. Wildfire, and retry): {ex.Message}");
            }
        }

        return new UninstallSummary(normalizedTarget, removed, skipped, errors);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore cleanup failure.
        }
    }
}
