using System.Text.RegularExpressions;
using Microsoft.Win32;
using ByoStreamline.Core.Catalog;
using ByoStreamline.Core.Models;

namespace ByoStreamline.Core.Discovery;

/// <summary>
/// Read-only informational hardware &amp; Windows HAGS probe (never restricts or blocks installation).
/// Also suggests the matching GPU package tier (RTX 40/50, RTX 20/30, or GTX) for simpler onboarding.
/// </summary>
public static partial class SystemInfoProbe
{
    [GeneratedRegex(@"\bRTX\s*(?:[4-9]0[1-9]0|(?:PRO\s*)?\d{3,4}\s*(?:Ada|Blackwell))\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex Rtx4050Regex();

    [GeneratedRegex(@"\b(?:RTX\s*(?:[23]0[1-9]0|A\d{3,4}|[3-8]000)|TITAN\s*RTX)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex Rtx2030Regex();

    [GeneratedRegex(@"\b(?:GTX\s*(?:9\d{2}|10\d{2}|16\d{2})|TITAN\s*(?:X|Xp|V))\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex GtxReflexRegex();

    public static FeaturePreset? DetectRecommendedPreset(IEnumerable<string> gpuNames)
    {
        FeaturePreset? best = null;

        foreach (var rawName in gpuNames)
        {
            if (string.IsNullOrWhiteSpace(rawName))
            {
                continue;
            }

            if (Rtx4050Regex().IsMatch(rawName))
            {
                return FeaturePreset.Rtx4050Full;
            }

            if (Rtx2030Regex().IsMatch(rawName))
            {
                best = FeaturePreset.Rtx2030Recommended;
            }
            else if (best is null && GtxReflexRegex().IsMatch(rawName))
            {
                best = FeaturePreset.ReflexOnly;
            }
        }

        return best;
    }

    public static SystemHardwareHint Probe()
    {
        var gpuNames = new List<string>();
        bool? hagsEnabled = null;

        try
        {
            using var displayClassKey = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");

            if (displayClassKey is not null)
            {
                foreach (var subKeyName in displayClassKey.GetSubKeyNames())
                {
                    if (subKeyName.Length != 4 || !subKeyName.All(char.IsDigit))
                    {
                        continue;
                    }

                    try
                    {
                        using var adapterKey = displayClassKey.OpenSubKey(subKeyName);
                        var desc = adapterKey?.GetValue("DriverDesc") as string;
                        if (!string.IsNullOrWhiteSpace(desc) &&
                            !gpuNames.Contains(desc, StringComparer.OrdinalIgnoreCase))
                        {
                            gpuNames.Add(desc.Trim());
                        }
                    }
                    catch
                    {
                        // Ignore inaccessible subkeys.
                    }
                }
            }
        }
        catch
        {
            // Ignore registry access failures.
        }

        try
        {
            using var gfxKey = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers");
            if (gfxKey?.GetValue("HwSchMode") is int hwSchMode)
            {
                // Windows HwSchMode: 2 = Enabled, 1 = Disabled.
                hagsEnabled = hwSchMode == 2;
            }
        }
        catch
        {
            // Ignore registry access failures.
        }

        var hasNvidia = gpuNames.Any(g => g.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase));
        var primaryGpu = gpuNames.FirstOrDefault(g => g.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase))
                         ?? gpuNames.FirstOrDefault()
                         ?? "GPU not detected";

        var hagsText = hagsEnabled switch
        {
            true => "Windows HAGS: Enabled",
            false => "Windows HAGS: Disabled (required for Frame Generation)",
            null => "Windows HAGS: Unknown",
        };

        var recommendedPreset = DetectRecommendedPreset(gpuNames);

        return new SystemHardwareHint(
            GpuNames: gpuNames,
            HasNvidiaGpu: hasNvidia,
            HardwareAcceleratedGpuSchedulingEnabled: hagsEnabled,
            SummaryText: $"{primaryGpu}  •  {hagsText}",
            RecommendedPreset: recommendedPreset);
    }
}
