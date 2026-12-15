using ByoStreamline.Core.Models;

namespace ByoStreamline.Core.Discovery;

/// <summary>
/// Auto-detects well-known BYO Streamline plugin target directories and environment overrides.
/// </summary>
public static class TargetPresetDetector
{
    public const string WildfireEnvVarName = "WILDFIRE_STREAMLINE_PLUGIN_DIR";

    public static IReadOnlyList<TargetPreset> DetectPresets(
        string? localAppDataOverride = null,
        string? wildfireEnvVarOverride = null)
    {
        var presets = new List<TargetPreset>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var envPath = wildfireEnvVarOverride ?? Environment.GetEnvironmentVariable(WildfireEnvVarName);
        if (!string.IsNullOrWhiteSpace(envPath))
        {
            var trimmed = envPath.Trim();
            var normalized = TryNormalize(trimmed);
            if (seenPaths.Add(normalized))
            {
                presets.Add(new TargetPreset(
                    Label: "Environment Override (WILDFIRE_STREAMLINE_PLUGIN_DIR)",
                    Path: normalized,
                    SourceHint: $"%{WildfireEnvVarName}%",
                    DirectoryExists: Directory.Exists(normalized),
                    ParentAppDetected: true));
            }
        }

        var localAppData = localAppDataOverride ??
                           Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            AddWildfirePreset(
                presets,
                seenPaths,
                localAppData,
                appFolderName: "WildfireOS_x64",
                label: "Wildfire OpenSim Beta",
                sourceHint: @"%LOCALAPPDATA%\WildfireOS_x64\plugins\streamline\");

            AddWildfirePreset(
                presets,
                seenPaths,
                localAppData,
                appFolderName: "Wildfire_x64",
                label: "Wildfire Standard",
                sourceHint: @"%LOCALAPPDATA%\Wildfire_x64\plugins\streamline\");
        }

        return presets;
    }

    public static string GetRecommendedDefaultTarget(IReadOnlyList<TargetPreset> presets)
    {
        // Priority: 1. Explicit env var, 2. Existing plugin folder, 3. Detected parent app folder, 4. First preset.
        var envPreset = presets.FirstOrDefault(p => p.SourceHint.Contains(WildfireEnvVarName, StringComparison.OrdinalIgnoreCase));
        if (envPreset is not null)
        {
            return envPreset.Path;
        }

        var existing = presets.FirstOrDefault(p => p.DirectoryExists);
        if (existing is not null)
        {
            return existing.Path;
        }

        var parentDetected = presets.FirstOrDefault(p => p.ParentAppDetected);
        if (parentDetected is not null)
        {
            return parentDetected.Path;
        }

        return presets.Count > 0 ? presets[0].Path : string.Empty;
    }

    private static void AddWildfirePreset(
        List<TargetPreset> presets,
        HashSet<string> seenPaths,
        string localAppData,
        string appFolderName,
        string label,
        string sourceHint)
    {
        var appRoot = Path.Combine(localAppData, appFolderName);
        var pluginDir = TryNormalize(Path.Combine(appRoot, "plugins", "streamline"));
        if (!seenPaths.Add(pluginDir))
        {
            return;
        }

        presets.Add(new TargetPreset(
            Label: label,
            Path: pluginDir,
            SourceHint: sourceHint,
            DirectoryExists: Directory.Exists(pluginDir),
            ParentAppDetected: Directory.Exists(appRoot)));
    }

    private static string TryNormalize(string path)
    {
        try
        {
            return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch
        {
            return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
    }
}
