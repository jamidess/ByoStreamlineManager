using System.IO.Compression;
using ByoStreamline.Core.Catalog;
using ByoStreamline.Core.Discovery;
using ByoStreamline.Core.Models;
using ByoStreamline.Core.Verification;

namespace ByoStreamline.Core.Sources;

/// <summary>
/// Owns an isolated temporary staging directory for extracted/downloaded DLLs and deletes it on disposal.
/// </summary>
public sealed class StagedImportSession : IDisposable
{
    public string? StagingDirectory { get; }
    public IReadOnlyList<DiscoveredDllCandidate> ValidCandidates { get; }
    public IReadOnlyList<DllVerificationResult> RejectedCandidates { get; }
    public IReadOnlyList<string> Warnings { get; }

    public StagedImportSession(
        string? stagingDirectory,
        IReadOnlyList<DiscoveredDllCandidate> validCandidates,
        IReadOnlyList<DllVerificationResult> rejectedCandidates,
        IReadOnlyList<string> warnings)
    {
        StagingDirectory = stagingDirectory;
        ValidCandidates = validCandidates;
        RejectedCandidates = rejectedCandidates;
        Warnings = warnings;
    }

    /// <summary>
    /// Selects the highest-priority / newest verified candidate for each requested DLL.
    /// </summary>
    public IReadOnlyList<StagedDllSource> SelectBestForDlls(IEnumerable<DllDescriptor> requestedDlls)
    {
        var requestedNames = new HashSet<string>(
            requestedDlls.Select(d => d.FileName),
            StringComparer.OrdinalIgnoreCase);

        var selected = new List<StagedDllSource>();
        foreach (var group in ValidCandidates
                     .Where(c => requestedNames.Contains(c.Descriptor.FileName))
                     .GroupBy(c => c.Descriptor.FileName, StringComparer.OrdinalIgnoreCase))
        {
            var best = group
                .OrderByDescending(c => c.PathPriorityScore)
                .ThenByDescending(c => c.SortVersion)
                .First();

            selected.Add(new StagedDllSource(
                best.Descriptor,
                best.SourcePath,
                best.SourceDisplayName));
        }

        return selected;
    }

    public void Dispose()
    {
        FileSystemSecurity.TryDeleteDirectory(StagingDirectory);
    }
}

/// <summary>
/// Imports verified NVIDIA-signed x64 Streamline/DLSS DLLs from a local folder or ZIP archive.
/// Always enforces strict 10-DLL whitelisting, Zip-Slip / symlink rejection, release-path prioritization,
/// and full PE64 + Authenticode verification in isolated staging.
/// </summary>
public sealed class LocalSourceImporter
{
    private const long MaxSingleDllBytes = 512L * 1024 * 1024; // 512 MB safety cap per extracted DLL
    private readonly IDllVerifier _verifier;

    public LocalSourceImporter(IDllVerifier? verifier = null)
    {
        _verifier = verifier ?? new DllVerifier();
    }

    public Task<StagedImportSession> ImportFromDirectoryAsync(
        string folderPath,
        IEnumerable<DllDescriptor>? filterDlls = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => ImportFromDirectory(folderPath, filterDlls, cancellationToken), cancellationToken);
    }

    public Task<StagedImportSession> ImportFromZipAsync(
        string zipPath,
        IEnumerable<DllDescriptor>? filterDlls = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => ImportFromZip(zipPath, filterDlls, cancellationToken), cancellationToken);
    }

    private StagedImportSession ImportFromDirectory(
        string folderPath,
        IEnumerable<DllDescriptor>? filterDlls,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            throw new DirectoryNotFoundException($"Source directory does not exist: {folderPath}");
        }

        if (FileSystemSecurity.IsReparsePoint(folderPath))
        {
            throw new InvalidOperationException("Source directory is a symlink or reparse point and will not be scanned.");
        }

        var allowedNames = BuildFilterSet(filterDlls);
        var stagingDir = FileSystemSecurity.CreateIsolatedStagingDirectory("localfolder");
        var validCandidates = new List<DiscoveredDllCandidate>();
        var rejected = new List<DllVerificationResult>();
        var warnings = new List<string>();

        var rawMatches = new List<(DllDescriptor Descriptor, string Path, int Score)>();
        var pending = new Stack<string>();
        pending.Push(folderPath);

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var dir = pending.Pop();

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(dir, "*.dll");
            }
            catch (Exception ex)
            {
                warnings.Add($"Skipped unreadable folder '{dir}': {ex.Message}");
                continue;
            }

            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var name = Path.GetFileName(file);
                if (!DllCatalog.TryGetByFileName(name, out var descriptor) || descriptor is null)
                {
                    continue;
                }

                if (allowedNames is not null && !allowedNames.Contains(descriptor.FileName))
                {
                    continue;
                }

                var rel = Path.GetRelativePath(folderPath, file);
                var score = LocalGameScanner.ScorePathPriority(rel, descriptor);
                rawMatches.Add((descriptor, file, score));
            }

            try
            {
                foreach (var sub in Directory.EnumerateDirectories(dir))
                {
                    if (!FileSystemSecurity.IsReparsePoint(sub))
                    {
                        pending.Push(sub);
                    }
                    else
                    {
                        warnings.Add($"Skipped symlink/reparse directory: {sub}");
                    }
                }
            }
            catch
            {
                // Ignore inaccessible subdirectories.
            }
        }

        var index = 0;
        foreach (var match in rawMatches.OrderByDescending(m => m.Score))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (FileSystemSecurity.IsReparsePoint(match.Path))
            {
                warnings.Add($"Skipped symlink/reparse file: {match.Path}");
                continue;
            }

            // Copy to isolated staging first so verification & install operate on an immutable snapshot.
            var slotDir = Path.Combine(stagingDir, $"f{index++}");
            Directory.CreateDirectory(slotDir);
            var stagedPath = Path.Combine(slotDir, match.Descriptor.FileName);
            File.Copy(match.Path, stagedPath, overwrite: true);

            var verification = _verifier.Verify(stagedPath, match.Descriptor.FileName);
            if (verification.IsFullyValid)
            {
                validCandidates.Add(new DiscoveredDllCandidate(
                    Descriptor: match.Descriptor,
                    SourceDisplayName: match.Path,
                    SourcePath: stagedPath,
                    ArchiveEntryPath: null,
                    Verification: verification,
                    PathPriorityScore: match.Score));
            }
            else
            {
                rejected.Add(verification);
                FileSystemSecurity.TryDeleteDirectory(slotDir);
            }
        }

        return new StagedImportSession(stagingDir, validCandidates, rejected, warnings);
    }

    public StagedImportSession ImportFromZip(
        string zipPath,
        IEnumerable<DllDescriptor>? filterDlls = null,
        CancellationToken cancellationToken = default,
        Action<string>? onProgress = null)
    {
        if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
        {
            throw new FileNotFoundException("ZIP archive not found.", zipPath);
        }

        if (FileSystemSecurity.IsReparsePoint(zipPath))
        {
            throw new InvalidOperationException("ZIP archive path is a symlink or reparse point.");
        }

        var allowedNames = BuildFilterSet(filterDlls);
        var stagingDir = FileSystemSecurity.CreateIsolatedStagingDirectory("localzip");
        var validCandidates = new List<DiscoveredDllCandidate>();
        var rejected = new List<DllVerificationResult>();
        var warnings = new List<string>();

        onProgress?.Invoke($"Reading archive index ({Path.GetFileName(zipPath)})...");
        using var archive = ZipFile.OpenRead(zipPath);
        var matchedEntries = new List<(DllDescriptor Descriptor, ZipArchiveEntry Entry, int Score)>();

        foreach (var entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!FileSystemSecurity.IsSafeZipEntry(entry))
            {
                // Ignore directory entries silently, warn on suspicious traversal/symlink entries.
                if (!entry.FullName.EndsWith('/') && !entry.FullName.EndsWith('\\'))
                {
                    warnings.Add($"Blocked unsafe archive entry: {entry.FullName}");
                }

                continue;
            }

            var fileName = Path.GetFileName(entry.FullName.Replace('\\', '/'));
            if (!DllCatalog.TryGetByFileName(fileName, out var descriptor) || descriptor is null)
            {
                continue;
            }

            if (allowedNames is not null && !allowedNames.Contains(descriptor.FileName))
            {
                continue;
            }

            if (entry.Length <= 0 || entry.Length > MaxSingleDllBytes)
            {
                warnings.Add($"Skipped archive entry '{entry.FullName}' due to unexpected size ({entry.Length} bytes).");
                continue;
            }

            var score = LocalGameScanner.ScorePathPriority(entry.FullName, descriptor);
            matchedEntries.Add((descriptor, entry, score));
        }

        // For each DLL, extract highest-priority (release) candidates first and stop once a verified release candidate is found for SDK zips.
        var groups = matchedEntries
            .GroupBy(m => m.Descriptor.FileName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var index = 0;
        var groupIndex = 0;
        foreach (var group in groups)
        {
            groupIndex++;
            var ordered = group.OrderByDescending(m => m.Score).ToList();
            var hasNonDevCandidate = ordered.Any(m => m.Score >= 0);

            foreach (var item in ordered)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // Never pick dev/debug/non-x64 builds if a release/standard copy exists in the archive.
                if (hasNonDevCandidate && item.Score < 0)
                {
                    continue;
                }

                var slotDir = Path.Combine(stagingDir, $"z{index++}");
                Directory.CreateDirectory(slotDir);
                var stagedPath = Path.Combine(slotDir, item.Descriptor.FileName);

                onProgress?.Invoke($"Extracting {item.Descriptor.FileName} ({groupIndex}/{groups.Count})...");
                ExtractEntryWithSizeLimit(item.Entry, stagedPath, MaxSingleDllBytes, cancellationToken);

                onProgress?.Invoke($"Verifying NVIDIA signature for {item.Descriptor.FileName} ({groupIndex}/{groups.Count})...");
                var verification = _verifier.Verify(stagedPath, item.Descriptor.FileName);
                if (verification.IsFullyValid)
                {
                    validCandidates.Add(new DiscoveredDllCandidate(
                        Descriptor: item.Descriptor,
                        SourceDisplayName: $"{Path.GetFileName(zipPath)}!/{item.Entry.FullName}",
                        SourcePath: stagedPath,
                        ArchiveEntryPath: item.Entry.FullName,
                        Verification: verification,
                        PathPriorityScore: item.Score));
                    break; // Use the highest-priority valid entry for this DLL from this ZIP.
                }

                rejected.Add(verification);
                FileSystemSecurity.TryDeleteDirectory(slotDir);
            }
        }

        return new StagedImportSession(stagingDir, validCandidates, rejected, warnings);
    }

    private static HashSet<string>? BuildFilterSet(IEnumerable<DllDescriptor>? filterDlls)
    {
        if (filterDlls is null)
        {
            return null;
        }

        return new HashSet<string>(filterDlls.Select(d => d.FileName), StringComparer.OrdinalIgnoreCase);
    }

    private static void ExtractEntryWithSizeLimit(
        ZipArchiveEntry entry,
        string destinationPath,
        long maxBytes,
        CancellationToken cancellationToken)
    {
        using var source = entry.Open();
        using var dest = new FileStream(destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);

        var buffer = new byte[81920];
        long totalRead = 0;
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            totalRead += read;
            if (totalRead > maxBytes)
            {
                throw new InvalidOperationException($"Archive entry '{entry.FullName}' exceeded maximum allowed size.");
            }

            dest.Write(buffer, 0, read);
        }
    }
}
