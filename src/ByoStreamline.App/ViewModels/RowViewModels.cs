using ByoStreamline.Core.Catalog;
using ByoStreamline.Core.Models;

namespace ByoStreamline.App.ViewModels;

public sealed record DllRowViewModel(
    DllDescriptor Descriptor,
    string FileName,
    string FeatureGroupName,
    string RoleDescription,
    bool IsSelectedInPackage,
    InstalledDllState State,
    string StateLabel,
    string VersionDisplay,
    string SignatureDisplay,
    string SignatureTooltip,
    string ArchitectureDisplay);

public sealed record FeatureBadgeViewModel(
    FeatureId FeatureId,
    string ShortCode,
    string DisplayName,
    string GpuRequirement,
    bool IsComplete,
    string StatusText,
    string Tooltip);
