using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using ByoStreamline.Core.Catalog;
using ByoStreamline.Core.Models;
using ByoStreamline.Core.Verification;

namespace ByoStreamline.Core.Discovery;

public sealed record GameScanProgress(
    string CurrentLocation,
    int FilesScanned,
    int ValidCandidatesFound,
    int RejectedMatches);

public sealed record GameScanResult(
    IReadOnlyList<GameLibraryLocation> ScannedLibraries,
    IReadOnlyList<DiscoveredDllCandidate> ValidCandidates,
    int TotalFilesVisited,
    int RejectedWhitelistedNameMatches);

/// <summary>
/// User-initiated scanner for common local game installation roots (Steam, Epic Games, GOG, or custom folders).
/// Never runs automatically; only collects verified NVIDIA-signed x64 binaries matching the 10-DLL whitelist.
/// </summary>
public sealed partial class LocalGameScanner
{
    private readonly IDllVerifier _verifier;

    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex SteamLibraryPathRegex();

    public LocalGameScanner(IDllVerifier? verifier = null)
    {
        _verifier = verifier ?? new DllVerifier();
    }

    /// <summary>
    /// Discovers existing Steam, Epic Games, and GOG install folders from standard Windows registry and manifest files.
    /// </summary>
    public IReadOnlyList<GameLibraryLocation> DiscoverInstalledGameLibraries()
    {
        var results = new List<GameLibraryLocation>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(string store, string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            try
            {
                var full = Path.GetFullPath(path.Trim()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (Directory.Exists(full) && !FileSystemSecurity.IsReparsePoint(full) && seen.Add(full))
                {
                    results.Add(new GameLibraryLocation(store, full));
                }
            }
            catch
            {
                // Ignore malformed paths.
            }
        }

        DiscoverSteamLibraries(TryAdd);
        DiscoverEpicGames(TryAdd);
        DiscoverGogGames(TryAdd);

        return results;
    }

    public Task<GameScanResult> ScanAsync(
        IEnumerable<GameLibraryLocation> libraries,
        IProgress<GameScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => ScanInternal(libraries.ToList(), progress, cancellationToken), cancellationToken);
    }

    private GameScanResult ScanInternal(
        List<GameLibraryLocation> libraries,
        IProgress<GameScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        var candidates = new List<DiscoveredDllCandidate>();
        var visitedFiles = 0;
        var rejectedMatches = 0;
        var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var library in libraries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Directory.Exists(library.RootPath) || FileSystemSecurity.IsReparsePoint(library.RootPath))
            {
                continue;
            }

            var pendingDirs = new Stack<string>();
            pendingDirs.Push(library.RootPath);

            while (pendingDirs.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var dir = pendingDirs.Pop();

                IEnumerable<string> files;
                try
                {
                    files = Directory.EnumerateFiles(dir, "*.dll");
                }
                catch
                {
                    continue;
                }

                foreach (var filePath in files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    visitedFiles++;

                    if (visitedFiles % 50 == 0)
                    {
                        progress?.Report(new GameScanProgress(dir, visitedFiles, candidates.Count, rejectedMatches));
                    }

                    var fileName = Path.GetFileName(filePath);
                    if (!DllCatalog.TryGetByFileName(fileName, out var descriptor) || descriptor is null)
                    {
                        continue;
                    }

                    if (!seenFiles.Add(filePath))
                    {
                        continue;
                    }

                    var verification = _verifier.Verify(filePath, descriptor.FileName);
                    if (!verification.IsFullyValid)
                    {
                        rejectedMatches++;
                        continue;
                    }

                    var displayName = BuildGameDisplayName(library, filePath);
                    var priority = ScorePathPriority(filePath, descriptor);

                    candidates.Add(new DiscoveredDllCandidate(
                        Descriptor: descriptor,
                        SourceDisplayName: displayName,
                        SourcePath: filePath,
                        ArchiveEntryPath: null,
                        Verification: verification,
                        PathPriorityScore: priority));

                    progress?.Report(new GameScanProgress(dir, visitedFiles, candidates.Count, rejectedMatches));
                }

                try
                {
                    foreach (var subDir in Directory.EnumerateDirectories(dir))
                    {
                        if (!FileSystemSecurity.IsReparsePoint(subDir))
                        {
                            pendingDirs.Push(subDir);
                        }
                    }
                }
                catch
                {
                    // Skip inaccessible subdirectories.
                }
            }
        }

        // Sort: by DLL catalog order, then newest file version descending, then path priority descending.
        var sorted = candidates
            .OrderBy(c => c.Descriptor.FileName, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(c => c.SortVersion)
            .ThenByDescending(c => c.PathPriorityScore)
            .ThenBy(c => c.SourceDisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        progress?.Report(new GameScanProgress("Scan complete", visitedFiles, sorted.Count, rejectedMatches));

        return new GameScanResult(
            ScannedLibraries: libraries,
            ValidCandidates: sorted,
            TotalFilesVisited: visitedFiles,
            RejectedWhitelistedNameMatches: rejectedMatches);
    }

    internal static IReadOnlyList<string> ParseSteamLibraryFoldersVdf(string vdfContent)
    {
        var folders = new List<string>();
        foreach (Match match in SteamLibraryPathRegex().Matches(vdfContent))
        {
            if (match.Groups.Count < 2)
            {
                continue;
            }

            var raw = match.Groups[1].Value.Replace(@"\\", @"\").Trim();
            if (!string.IsNullOrWhiteSpace(raw))
            {
                folders.Add(raw);
            }
        }

        return folders;
    }

    internal static int ScorePathPriority(string path, DllDescriptor descriptor)
    {
        var normalized = path.Replace('\\', '/').ToLowerInvariant();
        var score = 0;

        if (normalized.EndsWith("/" + descriptor.PreferredArchiveSubPath.ToLowerInvariant(), StringComparison.Ordinal) ||
            normalized.Equals(descriptor.PreferredArchiveSubPath.ToLowerInvariant(), StringComparison.Ordinal))
        {
            score += 100;
        }
        else if (descriptor.FallbackArchiveSubPath is not null &&
                 (normalized.EndsWith("/" + descriptor.FallbackArchiveSubPath.ToLowerInvariant(), StringComparison.Ordinal) ||
                  normalized.Equals(descriptor.FallbackArchiveSubPath.ToLowerInvariant(), StringComparison.Ordinal)))
        {
            score += 80;
        }

        if (normalized.Contains("/rel/") || normalized.Contains("/release/"))
        {
            score += 30;
        }

        if (normalized.Contains("/x64/") || normalized.Contains("/win64/") || normalized.Contains("/windows_x86_64/"))
        {
            score += 20;
        }

        if (normalized.Contains("/dev/") || normalized.Contains("/development/") || normalized.Contains("/debug/"))
        {
            score -= 120;
        }

        if (normalized.Contains("/arm64") || normalized.Contains("/aarch64") || normalized.Contains("/x86/") || normalized.Contains("/win32/"))
        {
            score -= 200;
        }

        return score;
    }

    private static string BuildGameDisplayName(GameLibraryLocation library, string filePath)
    {
        try
        {
            var relative = Path.GetRelativePath(library.RootPath, filePath);
            var firstSegment = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .FirstOrDefault();

            if (!string.IsNullOrWhiteSpace(firstSegment) && !firstSegment.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            {
                return $"{library.StoreName}: {firstSegment}";
            }

            var rootLeaf = Path.GetFileName(library.RootPath);
            return string.IsNullOrWhiteSpace(rootLeaf) ? library.StoreName : $"{library.StoreName}: {rootLeaf}";
        }
        catch
        {
            return library.StoreName;
        }
    }

    private static void DiscoverSteamLibraries(Action<string, string?> add)
    {
        var steamRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void ReadSteamKey(RegistryKey root, string subKey, string valueName)
        {
            try
            {
                using var key = root.OpenSubKey(subKey);
                if (key?.GetValue(valueName) is string path && !string.IsNullOrWhiteSpace(path))
                {
                    steamRoots.Add(path.Replace('/', Path.DirectorySeparatorChar));
                }
            }
            catch
            {
                // Ignore registry errors.
            }
        }

        ReadSteamKey(Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath");
        ReadSteamKey(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath");
        ReadSteamKey(Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath");

        foreach (var steamRoot in steamRoots)
        {
            add("Steam", Path.Combine(steamRoot, "steamapps", "common"));

            var vdfPath = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdfPath))
            {
                continue;
            }

            try
            {
                var content = File.ReadAllText(vdfPath);
                foreach (var libFolder in ParseSteamLibraryFoldersVdf(content))
                {
                    add("Steam", Path.Combine(libFolder, "steamapps", "common"));
                }
            }
            catch
            {
                // Ignore VDF read errors.
            }
        }
    }

    private static void DiscoverEpicGames(Action<string, string?> add)
    {
        try
        {
            var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            var manifestsDir = Path.Combine(programData, "Epic", "EpicGamesLauncher", "Data", "Manifests");
            if (!Directory.Exists(manifestsDir))
            {
                return;
            }

            foreach (var manifestFile in Directory.EnumerateFiles(manifestsDir, "*.item"))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(manifestFile));
                    if (doc.RootElement.TryGetProperty("InstallLocation", out var locProp) &&
                        locProp.ValueKind == JsonValueKind.String)
                    {
                        add("Epic Games", locProp.GetString());
                    }
                }
                catch
                {
                    // Skip malformed manifest.
                }
            }
        }
        catch
        {
            // Ignore Epic discovery errors.
        }
    }

    private static void DiscoverGogGames(Action<string, string?> add)
    {
        string[] registryPaths =
        [
            @"SOFTWARE\WOW6432Node\GOG.com\Games",
            @"SOFTWARE\GOG.com\Games",
        ];

        foreach (var regPath in registryPaths)
        {
            try
            {
                using var gamesKey = Registry.LocalMachine.OpenSubKey(regPath);
                if (gamesKey is null)
                {
                    continue;
                }

                foreach (var gameId in gamesKey.GetSubKeyNames())
                {
                    try
                    {
                        using var gameKey = gamesKey.OpenSubKey(gameId);
                        if (gameKey?.GetValue("path") is string installPath)
                        {
                            add("GOG", installPath);
                        }
                    }
                    catch
                    {
                        // Ignore inaccessible subkeys.
                    }
                }
            }
            catch
            {
                // Ignore registry errors.
            }
        }
    }
}
