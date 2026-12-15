namespace ByoStreamline.Core.Catalog;

/// <summary>
/// Supported Streamline v2 / DLSS feature groups.
/// </summary>
public enum FeatureId
{
    /// <summary>Core Streamline runtime (always required).</summary>
    Base,

    /// <summary>DLSS Super Resolution &amp; DLAA.</summary>
    DlssSuperResolution,

    /// <summary>DLSS Ray Reconstruction (RR).</summary>
    DlssRayReconstruction,

    /// <summary>NVIDIA Reflex Low Latency.</summary>
    Reflex,

    /// <summary>DLSS Frame Generation (FG) — requires Base and Reflex.</summary>
    DlssFrameGeneration,
}

/// <summary>
/// Official NVIDIA upstream repository where a whitelisted DLL originates.
/// </summary>
public enum OfficialSourceRepository
{
    Streamline,
    Dlss,
}

/// <summary>
/// Built-in feature selection presets for quick setup.
/// </summary>
public enum FeaturePreset
{
    Rtx2030Recommended,
    Rtx4050Full,
    DlssSuperResolutionOnly,
    ReflexOnly,
    Custom,
}
