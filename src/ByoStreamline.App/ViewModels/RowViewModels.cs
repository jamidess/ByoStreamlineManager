using CommunityToolkit.Mvvm.ComponentModel;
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

public sealed partial class TargetCardViewModel : ObservableObject
{
    public string Label { get; }
    public string Path { get; }
    public string Subtitle { get; }
    public bool IsCustomPicker { get; }
    public bool IsDetected { get; }
    public bool DirectoryExists { get; }

    [ObservableProperty]
    private bool _isSelected;

    public TargetCardViewModel(
        string label,
        string path,
        string subtitle,
        bool isCustomPicker,
        bool isDetected,
        bool directoryExists,
        bool isSelected)
    {
        Label = label;
        Path = path;
        Subtitle = subtitle;
        IsCustomPicker = isCustomPicker;
        IsDetected = isDetected;
        DirectoryExists = directoryExists;
        _isSelected = isSelected;
    }
}
