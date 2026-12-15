using Microsoft.Win32;
using ByoStreamline.Core.Models;

namespace ByoStreamline.Core.Discovery;

/// <summary>
/// Read-only informational hardware &amp; Windows HAGS probe (never restricts or blocks installation).
/// </summary>
public static class SystemInfoProbe
{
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

        return new SystemHardwareHint(
            GpuNames: gpuNames,
            HasNvidiaGpu: hasNvidia,
            HardwareAcceleratedGpuSchedulingEnabled: hagsEnabled,
            SummaryText: $"{primaryGpu}  •  {hagsText}");
    }
}
