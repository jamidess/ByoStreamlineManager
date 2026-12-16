using ByoStreamline.Core.Catalog;
using ByoStreamline.Core.Models;
using ByoStreamline.Core.Verification;

namespace ByoStreamline.Core.Discovery;

/// <summary>
/// Inspects a target plugin directory and reports verification status for all 10 whitelisted DLLs,
/// completeness of all 5 feature groups, and warnings about prohibited .json override files or symlinks.
/// </summary>
public sealed class TargetDirectoryInspector
{
    private readonly IDllVerifier _verifier;

    public TargetDirectoryInspector(IDllVerifier? verifier = null)
    {
        _verifier = verifier ?? new DllVerifier();
    }

    public TargetDirectoryStatus Inspect(string targetDirectory)
    {
        var hasValidPath = FileSystemSecurity.TryValidateTargetDirectoryPath(targetDirectory, out var normalizedDir, out _);
        var displayDir = hasValidPath ? normalizedDir : (targetDirectory?.Trim() ?? string.Empty);

        var dirExists = !string.IsNullOrWhiteSpace(displayDir) && Directory.Exists(displayDir);
        var reparseWarning = !string.IsNullOrWhiteSpace(displayDir) &&
                             FileSystemSecurity.HasReparsePointOrSymlinkInDirectoryHierarchy(displayDir);

        var dllStatuses = new List<InstalledDllStatus>(DllCatalog.AllDlls.Count);
        var validDllNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var lockedDllNames = new List<string>();

        foreach (var descriptor in DllCatalog.AllDlls)
        {
            var expectedPath = string.IsNullOrWhiteSpace(displayDir)
                ? descriptor.FileName
                : Path.Combine(displayDir, descriptor.FileName);

            if (!dirExists || !File.Exists(expectedPath))
            {
                dllStatuses.Add(new InstalledDllStatus(
                    descriptor,
                    InstalledDllState.Missing,
                    expectedPath,
                    Verification: null,
                    IsLockedByRunningProcess: false));
                continue;
            }

            var verification = _verifier.Verify(expectedPath, descriptor.FileName);
            var isLocked = FileSystemSecurity.IsFileLockedByRunningProcess(expectedPath);
            if (isLocked)
            {
                lockedDllNames.Add(descriptor.FileName);
            }

            var state = verification.IsFullyValid
                ? InstalledDllState.InstalledValid
                : InstalledDllState.InstalledInvalid;

            if (state == InstalledDllState.InstalledValid)
            {
                validDllNames.Add(descriptor.FileName);
            }

            dllStatuses.Add(new InstalledDllStatus(
                descriptor,
                state,
                expectedPath,
                verification,
                IsLockedByRunningProcess: isLocked));
        }

        var featureReadiness = new List<FeatureReadiness>(DllCatalog.AllFeatures.Count);
        foreach (var feature in DllCatalog.AllFeatures)
        {
            var missing = feature.AllRequiredDlls
                .Where(dll => !validDllNames.Contains(dll))
                .ToList();

            featureReadiness.Add(new FeatureReadiness(
                feature,
                IsComplete: missing.Count == 0,
                MissingOrInvalidDlls: missing));
        }

        var unexpectedJson = new List<string>();
        var unexpectedOther = new List<string>();

        if (dirExists && !reparseWarning)
        {
            try
            {
                foreach (var entryPath in Directory.EnumerateFiles(displayDir))
                {
                    var name = Path.GetFileName(entryPath);
                    if (DllCatalog.IsWhitelistedFileName(name))
                    {
                        continue;
                    }

                    if (name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    {
                        unexpectedJson.Add(name);
                    }
                    else
                    {
                        unexpectedOther.Add(name);
                    }
                }
            }
            catch
            {
                // Ignore directory enumeration failures on restricted folders.
            }
        }

        return new TargetDirectoryStatus(
            TargetDirectory: displayDir,
            DirectoryExists: dirExists,
            DirectoryHasReparsePointWarning: reparseWarning,
            DllStatuses: dllStatuses,
            FeatureReadinessList: featureReadiness,
            UnexpectedJsonFiles: unexpectedJson,
            UnexpectedOtherFiles: unexpectedOther,
            LockedInstalledDlls: lockedDllNames);
    }
}
