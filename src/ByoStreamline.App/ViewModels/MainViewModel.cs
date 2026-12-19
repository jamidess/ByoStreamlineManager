using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using ByoStreamline.App.Converters;
using ByoStreamline.App.Views;
using ByoStreamline.Core.Catalog;
using ByoStreamline.Core.Discovery;
using ByoStreamline.Core.Installation;
using ByoStreamline.Core.Models;
using ByoStreamline.Core.Sources;
using ByoStreamline.Core.Verification;

namespace ByoStreamline.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly IDllVerifier _verifier;
    private readonly TargetDirectoryInspector _inspector;
    private readonly PluginInstaller _installer;
    private readonly LocalSourceImporter _localImporter;
    private readonly LocalGameScanner _gameScanner;

    private bool _suppressPresetUpdates;
    private bool _userHasChosenSelection;
    private TargetDirectoryStatus? _lastDirectoryStatus;

    public ObservableCollection<TargetCardViewModel> TargetCards { get; } = [];
    public ObservableCollection<DllRowViewModel> DllRows { get; } = [];
    public ObservableCollection<FeatureBadgeViewModel> FeatureBadges { get; } = [];

    [ObservableProperty]
    private string _targetDirectory = string.Empty;

    [ObservableProperty]
    private bool _isCustomTargetSelected;

    [ObservableProperty]
    private string _selectedTargetDisplayName = string.Empty;

    [ObservableProperty]
    private string _hardwareHintText = "Detecting graphics card...";

    [ObservableProperty]
    private bool _includeDlssSr = true;

    [ObservableProperty]
    private bool _includeDlssRr = true;

    [ObservableProperty]
    private bool _includeReflex = true;

    [ObservableProperty]
    private bool _includeDlssFg;

    [ObservableProperty]
    private bool _isReflexLockedByFg;

    [ObservableProperty]
    private bool _isRtx4050Selected;

    [ObservableProperty]
    private bool _isRtx2030Selected = true;

    [ObservableProperty]
    private bool _isGtxSelected;

    [ObservableProperty]
    private bool _isCustomFeatureSelection;

    [ObservableProperty]
    private bool _isRtx4050Recommended;

    [ObservableProperty]
    private bool _isRtx2030Recommended;

    [ObservableProperty]
    private bool _isGtxRecommended;

    [ObservableProperty]
    private bool _isTechnicalDetailsExpanded;

    [ObservableProperty]
    private string _technicalDetailsHeader = "Technical Details & Advanced (0 / 10 verified • DLL list, signatures & custom options)";

    [ObservableProperty]
    private string _selectedPackageSummary = string.Empty;

    [ObservableProperty]
    private OverallBannerKind _overallStatusKind = OverallBannerKind.NotInstalled;

    [ObservableProperty]
    private string _overallStatusIcon = "i";

    [ObservableProperty]
    private string _overallStatusTitle = "Checking installed plugins...";

    [ObservableProperty]
    private string _overallStatusSubtitle = "Follow Steps 1–3 below to install official NVIDIA-signed plugins.";

    [ObservableProperty]
    private string _primaryDownloadButtonText = "Download & Install Official Files from NVIDIA...";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UninstallPluginsCommand))]
    private bool _hasInstalledDlls;

    [ObservableProperty]
    private bool _hasReparsePointWarning;

    [ObservableProperty]
    private string _reparsePointWarningText = string.Empty;

    [ObservableProperty]
    private bool _hasUnexpectedJsonWarning;

    [ObservableProperty]
    private string _unexpectedJsonWarningText = string.Empty;

    [ObservableProperty]
    private bool _hasLockedDllsWarning;

    [ObservableProperty]
    private string _lockedDllsWarningText = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UninstallPluginsCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = "Ready. Follow Steps 1–3 above to install verified NVIDIA plugins.";

    public MainViewModel(
        IDllVerifier verifier,
        TargetDirectoryInspector inspector,
        PluginInstaller installer,
        LocalSourceImporter localImporter,
        LocalGameScanner gameScanner)
    {
        _verifier = verifier;
        _inspector = inspector;
        _installer = installer;
        _localImporter = localImporter;
        _gameScanner = gameScanner;

        LoadInitialState();
    }

    private void LoadInitialState()
    {
        var detectedPresets = TargetPresetDetector.DetectPresets();
        TargetDirectory = TargetPresetDetector.GetRecommendedDefaultTarget(detectedPresets);
        RebuildTargetCards(detectedPresets);
        UpdatePackageSelectionSummary();

        // Read-only local registry hardware hint on background thread (zero network).
        _ = Task.Run(SystemInfoProbe.Probe).ContinueWith(
            t =>
            {
                if (t.Status == TaskStatus.RanToCompletion)
                {
                    Application.Current?.Dispatcher.Invoke(() => ApplyHardwareHint(t.Result));
                }
            },
            TaskScheduler.Default);

        _ = RefreshStatusAsync();
    }

    private void RebuildTargetCards(IReadOnlyList<TargetPreset> presets)
    {
        var current = NormalizePathSafe(TargetDirectory);
        TargetCards.Clear();

        var matchedAnyPreset = false;
        foreach (var preset in presets)
        {
            var isMatch = string.Equals(NormalizePathSafe(preset.Path), current, StringComparison.OrdinalIgnoreCase);
            if (isMatch)
            {
                matchedAnyPreset = true;
            }

            var subtitle = preset.DirectoryExists
                ? "Plugin folder found"
                : preset.ParentAppDetected
                    ? "App detected (ready)"
                    : "Will create folder";

            TargetCards.Add(new TargetCardViewModel(
                label: preset.Label,
                path: preset.Path,
                subtitle: subtitle,
                isCustomPicker: false,
                isDetected: preset.ParentAppDetected || preset.DirectoryExists,
                directoryExists: preset.DirectoryExists,
                isSelected: isMatch));
        }

        TargetCards.Add(new TargetCardViewModel(
            label: "Custom Folder...",
            path: matchedAnyPreset ? string.Empty : TargetDirectory,
            subtitle: matchedAnyPreset ? "Pick any other app" : "Custom path selected",
            isCustomPicker: true,
            isDetected: !matchedAnyPreset,
            directoryExists: !matchedAnyPreset && Directory.Exists(TargetDirectory),
            isSelected: !matchedAnyPreset));

        var selectedPreset = presets.FirstOrDefault(p =>
            string.Equals(NormalizePathSafe(p.Path), current, StringComparison.OrdinalIgnoreCase));
        IsCustomTargetSelected = selectedPreset is null;
        SelectedTargetDisplayName = selectedPreset?.Label ?? TargetDirectory;
    }

    private void ApplyHardwareHint(SystemHardwareHint hint)
    {
        HardwareHintText = hint.SummaryText;
        IsRtx4050Recommended = hint.RecommendedPreset == FeaturePreset.Rtx4050Full;
        IsRtx2030Recommended = hint.RecommendedPreset == FeaturePreset.Rtx2030Recommended;
        IsGtxRecommended = hint.RecommendedPreset == FeaturePreset.ReflexOnly;

        // Auto-select the matching GPU package at startup unless the user has already picked one.
        if (!_userHasChosenSelection && hint.RecommendedPreset.HasValue)
        {
            ApplyFeaturePresetInternal(hint.RecommendedPreset.Value, markUserChoice: false);
        }
    }

    partial void OnIncludeDlssSrChanged(bool value) => OnFeatureSelectionChanged();
    partial void OnIncludeDlssRrChanged(bool value) => OnFeatureSelectionChanged();
    partial void OnIncludeReflexChanged(bool value)
    {
        if (IncludeDlssFg && !value)
        {
            IncludeReflex = true;
            return;
        }

        OnFeatureSelectionChanged();
    }

    partial void OnIncludeDlssFgChanged(bool value)
    {
        IsReflexLockedByFg = value;
        if (value && !IncludeReflex)
        {
            IncludeReflex = true;
        }

        OnFeatureSelectionChanged();
    }

    partial void OnIsRtx4050SelectedChanged(bool value)
    {
        if (value && !_suppressPresetUpdates)
        {
            ApplyFeaturePresetInternal(FeaturePreset.Rtx4050Full, markUserChoice: true);
        }
    }

    partial void OnIsRtx2030SelectedChanged(bool value)
    {
        if (value && !_suppressPresetUpdates)
        {
            ApplyFeaturePresetInternal(FeaturePreset.Rtx2030Recommended, markUserChoice: true);
        }
    }

    partial void OnIsGtxSelectedChanged(bool value)
    {
        if (value && !_suppressPresetUpdates)
        {
            ApplyFeaturePresetInternal(FeaturePreset.ReflexOnly, markUserChoice: true);
        }
    }

    private void OnFeatureSelectionChanged()
    {
        if (_suppressPresetUpdates)
        {
            return;
        }

        _userHasChosenSelection = true;
        SyncPresetRadioState();
        UpdatePackageSelectionSummary();
        UpdateRowSelectionFlags();
        UpdateOverallStatusBanner();
    }

    private void SyncPresetRadioState()
    {
        var matching = DllCatalog.DetectMatchingPreset(GetSelectedFeatures());
        var previous = _suppressPresetUpdates;
        _suppressPresetUpdates = true;
        try
        {
            IsRtx4050Selected = matching == FeaturePreset.Rtx4050Full;
            IsRtx2030Selected = matching == FeaturePreset.Rtx2030Recommended;
            IsGtxSelected = matching == FeaturePreset.ReflexOnly;
            IsCustomFeatureSelection = matching is FeaturePreset.Custom or FeaturePreset.DlssSuperResolutionOnly;
        }
        finally
        {
            _suppressPresetUpdates = previous;
        }
    }

    public IReadOnlyList<FeatureId> GetSelectedFeatures()
    {
        var list = new List<FeatureId> { FeatureId.Base };
        if (IncludeDlssSr) list.Add(FeatureId.DlssSuperResolution);
        if (IncludeDlssRr) list.Add(FeatureId.DlssRayReconstruction);
        if (IncludeReflex) list.Add(FeatureId.Reflex);
        if (IncludeDlssFg) list.Add(FeatureId.DlssFrameGeneration);
        return list;
    }

    public IReadOnlyList<DllDescriptor> GetSelectedDllDescriptors() =>
        DllCatalog.ResolveRequiredDlls(GetSelectedFeatures());

    private void UpdatePackageSelectionSummary()
    {
        var dlls = GetSelectedDllDescriptors();
        var matching = DllCatalog.DetectMatchingPreset(GetSelectedFeatures());

        SelectedPackageSummary = matching switch
        {
            FeaturePreset.Rtx4050Full => $"GeForce RTX 40 / 50 ({dlls.Count} files)",
            FeaturePreset.Rtx2030Recommended => $"GeForce RTX 20 / 30 ({dlls.Count} files)",
            FeaturePreset.ReflexOnly => $"GeForce GTX ({dlls.Count} files)",
            FeaturePreset.DlssSuperResolutionOnly => $"Custom: DLSS SR / DLAA only ({dlls.Count} files)",
            _ => $"Custom selection ({dlls.Count} files)",
        };
    }

    private void UpdateRowSelectionFlags()
    {
        var selectedNames = GetSelectedDllDescriptors()
            .Select(d => d.FileName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < DllRows.Count; i++)
        {
            var row = DllRows[i];
            var isSelected = selectedNames.Contains(row.FileName);
            if (row.IsSelectedInPackage != isSelected)
            {
                DllRows[i] = row with { IsSelectedInPackage = isSelected };
            }
        }
    }

    [RelayCommand]
    private void SelectTargetCard(TargetCardViewModel? card)
    {
        if (card is null)
        {
            return;
        }

        if (card.IsCustomPicker)
        {
            BrowseTargetFolder();
            return;
        }

        TargetDirectory = card.Path;
        _ = RefreshStatusAsync();
    }

    [RelayCommand]
    private void ApplyFeaturePreset(string? presetKey)
    {
        var preset = presetKey switch
        {
            "RTX2030" => FeaturePreset.Rtx2030Recommended,
            "RTX4050" => FeaturePreset.Rtx4050Full,
            "SR" => FeaturePreset.DlssSuperResolutionOnly,
            "REFLEX" => FeaturePreset.ReflexOnly,
            _ => FeaturePreset.Rtx2030Recommended,
        };

        ApplyFeaturePresetInternal(preset, markUserChoice: true);
    }

    private void ApplyFeaturePresetInternal(FeaturePreset preset, bool markUserChoice)
    {
        if (markUserChoice)
        {
            _userHasChosenSelection = true;
        }

        var features = DllCatalog.GetPresetFeatures(preset);
        _suppressPresetUpdates = true;
        try
        {
            IncludeDlssSr = features.Contains(FeatureId.DlssSuperResolution);
            IncludeDlssRr = features.Contains(FeatureId.DlssRayReconstruction);
            IncludeReflex = features.Contains(FeatureId.Reflex);
            IncludeDlssFg = features.Contains(FeatureId.DlssFrameGeneration);
            IsReflexLockedByFg = IncludeDlssFg;
        }
        finally
        {
            _suppressPresetUpdates = false;
        }

        SyncPresetRadioState();
        UpdatePackageSelectionSummary();
        UpdateRowSelectionFlags();
        UpdateOverallStatusBanner();
    }

    [RelayCommand]
    private void BrowseTargetFolder()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select Target Streamline / DLSS Plugin Folder",
            Multiselect = false,
        };

        if (!string.IsNullOrWhiteSpace(TargetDirectory) && Directory.Exists(TargetDirectory))
        {
            dialog.InitialDirectory = TargetDirectory;
        }

        if (dialog.ShowDialog() == true)
        {
            TargetDirectory = dialog.FolderName;
            _ = RefreshStatusAsync();
        }
        else
        {
            // Keep previously selected card checked if user cancelled the folder dialog.
            RebuildTargetCards(TargetPresetDetector.DetectPresets());
        }
    }

    [RelayCommand]
    private void OpenTargetFolder()
    {
        if (!FileSystemSecurity.TryValidateTargetDirectoryPath(TargetDirectory, out var normalized, out var error))
        {
            MessageBox.Show(error ?? "Invalid target directory path.", "Open Folder", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!Directory.Exists(normalized))
        {
            var answer = MessageBox.Show(
                $"The target folder does not exist yet:\n\n{normalized}\n\nCreate it now?",
                "Create Target Folder",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (answer != MessageBoxResult.Yes)
            {
                return;
            }

            try
            {
                FileSystemSecurity.EnsureSafeTargetDirectory(normalized);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Cannot Create Folder", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = normalized,
            UseShellExecute = true,
        });
    }

    [RelayCommand]
    public async Task RefreshStatusAsync()
    {
        var target = TargetDirectory;
        IsBusy = true;
        try
        {
            var status = await Task.Run(() => _inspector.Inspect(target));
            ApplyDirectoryStatus(status);
            RebuildTargetCards(TargetPresetDetector.DetectPresets());
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error checking target folder: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ImportFromFolderAsync()
    {
        if (!ValidateTargetDirectoryBeforeWrite(out var normalizedTarget))
        {
            return;
        }

        var dialog = new OpenFolderDialog
        {
            Title = "Select Local Folder Containing Official NVIDIA Streamline / DLSS DLLs",
            Multiselect = false,
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var selectedDlls = GetSelectedDllDescriptors();
        var selectedNames = selectedDlls.Select(d => d.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);

        IsBusy = true;
        StatusMessage = $"Checking and verifying DLLs in {dialog.FolderName}...";
        try
        {
            using var session = await _localImporter.ImportFromDirectoryAsync(dialog.FolderName, selectedDlls);
            await InstallFromSessionAsync(normalizedTarget, session, selectedDlls, selectedNames, "local folder");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Folder import failed: {ex.Message}";
            MessageBox.Show(ex.Message, "Import From Folder Failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsBusy = false;
            await RefreshStatusAsync();
        }
    }

    [RelayCommand]
    private async Task ImportFromZipAsync()
    {
        if (!ValidateTargetDirectoryBeforeWrite(out var normalizedTarget))
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Select Local Streamline / DLSS ZIP Archive",
            Filter = "ZIP Archives (*.zip)|*.zip",
            CheckFileExists = true,
            Multiselect = false,
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var selectedDlls = GetSelectedDllDescriptors();
        var selectedNames = selectedDlls.Select(d => d.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);

        IsBusy = true;
        StatusMessage = $"Extracting and verifying {Path.GetFileName(dialog.FileName)}...";
        try
        {
            using var session = await _localImporter.ImportFromZipAsync(dialog.FileName, selectedDlls);
            await InstallFromSessionAsync(normalizedTarget, session, selectedDlls, selectedNames, Path.GetFileName(dialog.FileName));
        }
        catch (Exception ex)
        {
            StatusMessage = $"ZIP import failed: {ex.Message}";
            MessageBox.Show(ex.Message, "Import From ZIP Failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsBusy = false;
            await RefreshStatusAsync();
        }
    }

    [RelayCommand]
    private async Task OpenGameScanDialogAsync()
    {
        if (!ValidateTargetDirectoryBeforeWrite(out var normalizedTarget))
        {
            return;
        }

        var selectedDlls = GetSelectedDllDescriptors();
        var vm = new GameScanViewModel(_gameScanner, _installer, normalizedTarget, selectedDlls);
        var window = new GameScanWindow(vm)
        {
            Owner = Application.Current.MainWindow,
        };

        if (window.ShowDialog() == true && vm.LastInstallSummary is not null)
        {
            StatusMessage = FormatInstallSummary(vm.LastInstallSummary, "installed games");
            await RefreshStatusAsync();
        }
    }

    [RelayCommand]
    private async Task OpenGitHubDownloadDialogAsync()
    {
        if (!ValidateTargetDirectoryBeforeWrite(out var normalizedTarget))
        {
            return;
        }

        var selectedDlls = GetSelectedDllDescriptors();
        var vm = new GitHubDownloadViewModel(_verifier, _installer, normalizedTarget, SelectedTargetDisplayName, selectedDlls);
        var window = new GitHubDownloadWindow(vm)
        {
            Owner = Application.Current.MainWindow,
        };

        if (window.ShowDialog() == true && vm.LastInstallSummary is not null)
        {
            StatusMessage = FormatInstallSummary(vm.LastInstallSummary, "NVIDIA GitHub releases");
            await RefreshStatusAsync();
        }
    }

    private bool CanUninstallPlugins() => !IsBusy && HasInstalledDlls;

    [RelayCommand(CanExecute = nameof(CanUninstallPlugins))]
    private async Task UninstallPluginsAsync()
    {
        if (!FileSystemSecurity.TryValidateTargetDirectoryPath(TargetDirectory, out var normalizedTarget, out var error))
        {
            MessageBox.Show(error ?? "Invalid target folder.", "Remove Plugins", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var confirm = MessageBox.Show(
            $"Remove all installed Streamline / DLSS plugin DLLs from:\n\n{normalizedTarget}\n\nOther files in the folder will NOT be touched.",
            "Confirm Remove Plugins",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var summary = await Task.Run(() => _installer.Uninstall(normalizedTarget));
            if (summary.Errors.Count > 0)
            {
                StatusMessage = $"Removed {summary.RemovedFiles.Count} file(s) with {summary.Errors.Count} error(s).";
                MessageBox.Show(
                    $"Removed {summary.RemovedFiles.Count} file(s).\n\nErrors:\n• " + string.Join("\n• ", summary.Errors),
                    "Remove Completed With Warnings",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
            else if (summary.RemovedFiles.Count == 0)
            {
                StatusMessage = "No installed Streamline / DLSS DLLs were found to remove.";
            }
            else
            {
                StatusMessage = $"Cleanly removed {summary.RemovedFiles.Count} plugin DLL(s).";
            }
        }
        finally
        {
            IsBusy = false;
            await RefreshStatusAsync();
        }
    }

    private async Task InstallFromSessionAsync(
        string normalizedTarget,
        StagedImportSession session,
        IReadOnlyList<DllDescriptor> selectedDlls,
        HashSet<string> selectedNames,
        string sourceLabel)
    {
        var chosen = session.SelectBestForDlls(selectedDlls);
        if (chosen.Count == 0)
        {
            var reason = session.RejectedCandidates.Count > 0
                ? $"Found {session.RejectedCandidates.Count} matching filename(s), but ALL failed security verification (PE64 / Authenticode NVIDIA Corporation)."
                : "No valid NVIDIA-signed x64 DLLs matching your selected graphics card package were found in that source.";

            StatusMessage = reason;
            MessageBox.Show(reason, "No Verified Files Found", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var summary = await Task.Run(() => _installer.Install(normalizedTarget, chosen, selectedNames));
        StatusMessage = FormatInstallSummary(summary, sourceLabel);

        var failedItems = summary.Items
            .Where(i => i.Outcome is InstallItemOutcome.RejectedVerificationFailed or InstallItemOutcome.FailedIoError)
            .ToList();

        var missingFromSource = selectedDlls
            .Where(d => !chosen.Any(c => string.Equals(c.Descriptor.FileName, d.FileName, StringComparison.OrdinalIgnoreCase)))
            .Select(d => d.FileName)
            .ToList();

        if (failedItems.Count > 0 || missingFromSource.Count > 0)
        {
            var lines = new List<string>
            {
                $"Installed {summary.InstalledCount} verified file(s) from {sourceLabel}.",
            };

            if (missingFromSource.Count > 0)
            {
                lines.Add($"\nNot found in this source ({missingFromSource.Count}):\n• " + string.Join("\n• ", missingFromSource));
            }

            if (failedItems.Count > 0)
            {
                lines.Add("\nRejected or failed:\n• " + string.Join("\n• ", failedItems.Select(f => $"{f.FileName}: {f.Message}")));
            }

            if (session.RejectedCandidates.Count > 0)
            {
                lines.Add($"\n({session.RejectedCandidates.Count} unverified/unsigned matching file(s) in source were blocked.)");
            }

            MessageBox.Show(
                string.Join("\n", lines),
                "Import Summary",
                MessageBoxButton.OK,
                failedItems.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
        }
    }

    private bool ValidateTargetDirectoryBeforeWrite(out string normalizedTarget)
    {
        if (!FileSystemSecurity.TryValidateTargetDirectoryPath(TargetDirectory, out normalizedTarget, out var error))
        {
            MessageBox.Show(
                error ?? "Please select a valid target folder in Step 1.",
                "Invalid Target Folder",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return false;
        }

        return true;
    }

    private void ApplyDirectoryStatus(TargetDirectoryStatus status)
    {
        _lastDirectoryStatus = status;

        HasReparsePointWarning = status.DirectoryHasReparsePointWarning;
        ReparsePointWarningText = status.DirectoryHasReparsePointWarning
            ? "Security warning: The selected folder (or a parent folder) is a symbolic link or junction. Installation is blocked for safety."
            : string.Empty;

        HasUnexpectedJsonWarning = status.UnexpectedJsonFiles.Count > 0;
        UnexpectedJsonWarningText = status.UnexpectedJsonFiles.Count > 0
            ? $"Warning: Unexpected .json file(s) found ({string.Join(", ", status.UnexpectedJsonFiles)}). Wildfire rejects .json override files."
            : string.Empty;

        HasLockedDllsWarning = status.LockedDlls.Count > 0;
        LockedDllsWarningText = status.LockedDlls.Count > 0
            ? $"Application is currently running: {status.LockedDlls.Count} plugin file(s) are in use. Close Wildfire (or the target app) before updating or removing plugins."
            : string.Empty;

        var selectedNames = GetSelectedDllDescriptors()
            .Select(d => d.FileName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        DllRows.Clear();
        foreach (var dll in status.DllStatuses)
        {
            var featureGroup = DllCatalog.GetFeature(dll.Descriptor.PrimaryFeature);
            var stateLabel = dll.State switch
            {
                InstalledDllState.InstalledValid => "Installed",
                InstalledDllState.InstalledInvalid => "Invalid",
                _ => "Missing",
            };

            var archDisplay = dll.State == InstalledDllState.Missing
                ? "—"
                : dll.Verification?.PeResult.ArchitectureLabel ?? "Unknown";

            DllRows.Add(new DllRowViewModel(
                Descriptor: dll.Descriptor,
                FileName: dll.Descriptor.FileName,
                FeatureGroupName: featureGroup.ShortCode,
                RoleDescription: dll.Descriptor.RoleDescription,
                IsSelectedInPackage: selectedNames.Contains(dll.Descriptor.FileName),
                State: dll.State,
                StateLabel: stateLabel,
                VersionDisplay: dll.VersionDisplay,
                SignatureDisplay: dll.SignatureDisplay,
                SignatureTooltip: BuildSignatureTooltip(dll),
                ArchitectureDisplay: archDisplay));
        }

        FeatureBadges.Clear();
        foreach (var readiness in status.FeatureReadinessList)
        {
            var tooltip = readiness.IsComplete
                ? $"{readiness.Feature.DisplayName} — All required verified DLLs are installed ({readiness.Feature.GpuRequirement})."
                : $"{readiness.Feature.DisplayName} — Missing or invalid: {string.Join(", ", readiness.MissingOrInvalidDlls)}";

            FeatureBadges.Add(new FeatureBadgeViewModel(
                FeatureId: readiness.Feature.Id,
                ShortCode: readiness.Feature.ShortCode,
                DisplayName: readiness.Feature.DisplayName,
                GpuRequirement: readiness.Feature.GpuRequirement,
                IsComplete: readiness.IsComplete,
                StatusText: readiness.IsComplete ? "Ready" : "Missing",
                Tooltip: tooltip));
        }

        HasInstalledDlls = status.InstalledValidCount > 0 || status.InstalledInvalidCount > 0;

        TechnicalDetailsHeader = status.InstalledInvalidCount > 0
            ? $"Technical Details & Advanced  •  {status.InstalledValidCount} / 10 verified ({status.InstalledInvalidCount} invalid)"
            : $"Technical Details & Advanced  •  {status.InstalledValidCount} / 10 verified (DLL list, signatures & custom options)";

        UpdateOverallStatusBanner();
    }

    private void UpdateOverallStatusBanner()
    {
        if (_lastDirectoryStatus is null)
        {
            return;
        }

        var status = _lastDirectoryStatus;
        var selectedDlls = GetSelectedDllDescriptors();
        var selectedNames = selectedDlls.Select(d => d.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var installedForSelection = status.DllStatuses
            .Count(d => selectedNames.Contains(d.Descriptor.FileName) && d.State == InstalledDllState.InstalledValid);
        var invalidCount = status.InstalledInvalidCount;

        if (invalidCount > 0)
        {
            OverallStatusKind = OverallBannerKind.Error;
            OverallStatusIcon = "!";
            OverallStatusTitle = $"Verification failed for {invalidCount} file(s)";
            OverallStatusSubtitle = "One or more DLLs in this folder did not pass NVIDIA signature checks. Re-install in Step 3 or expand Technical Details below.";
            PrimaryDownloadButtonText = "Re-download & Repair Official Files from NVIDIA...";
        }
        else if (installedForSelection >= selectedDlls.Count && selectedDlls.Count > 0)
        {
            OverallStatusKind = OverallBannerKind.Ready;
            OverallStatusIcon = "✓";
            OverallStatusTitle = "Installed & Verified — Ready to use";
            OverallStatusSubtitle = $"All {selectedDlls.Count} official NVIDIA-signed files for {SelectedPackageSummary} are installed and verified.";
            PrimaryDownloadButtonText = "Update / Re-download Official Files from NVIDIA...";
        }
        else if (installedForSelection > 0 || status.InstalledValidCount > 0)
        {
            OverallStatusKind = OverallBannerKind.Partial;
            OverallStatusIcon = "…";
            OverallStatusTitle = $"Partially installed ({installedForSelection} of {selectedDlls.Count} files ready)";
            OverallStatusSubtitle = "Click the blue button in Step 3 below to download and install the remaining verified NVIDIA files.";
            PrimaryDownloadButtonText = "Download & Install Missing Files from NVIDIA...";
        }
        else
        {
            OverallStatusKind = OverallBannerKind.NotInstalled;
            OverallStatusIcon = "i";
            OverallStatusTitle = "Not installed yet";
            OverallStatusSubtitle = "Just verify Steps 1 & 2 below, then click the blue button in Step 3 to install official NVIDIA files.";
            PrimaryDownloadButtonText = "Download & Install Official Files from NVIDIA...";
        }
    }

    private static string BuildSignatureTooltip(InstalledDllStatus status)
    {
        if (status.State == InstalledDllState.Missing || status.Verification is null)
        {
            return $"{status.Descriptor.FileName} is not currently present in the target folder.";
        }

        var sig = status.Verification.SignatureResult;
        var lines = new List<string>
        {
            $"File: {status.ExpectedPath}",
            $"Version: {status.VersionDisplay}",
            $"PE Architecture: {status.Verification.PeResult.ArchitectureLabel}",
            $"Signature: {sig.SummaryMessage}",
        };

        if (!string.IsNullOrWhiteSpace(sig.LeafSubjectDistinguishedName))
        {
            lines.Add($"Subject: {sig.LeafSubjectDistinguishedName}");
        }

        if (!string.IsNullOrWhiteSpace(sig.IssuerName))
        {
            lines.Add($"Issuer: {sig.IssuerName}");
        }

        if (!string.IsNullOrWhiteSpace(sig.Thumbprint))
        {
            lines.Add($"Thumbprint: {sig.Thumbprint}");
        }

        if (status.IsLockedByRunningProcess)
        {
            lines.Add("Status: Locked by a running application (close the target app, e.g. Wildfire, before updating or removing).");
        }

        return string.Join("\n", lines);
    }

    private static string FormatInstallSummary(InstallSummary summary, string sourceLabel)
    {
        if (summary.AllSucceeded)
        {
            return $"Done! Installed {summary.InstalledCount} verified NVIDIA-signed file(s) from {sourceLabel}.";
        }

        return $"Installed {summary.InstalledCount} file(s), rejected {summary.RejectedCount}, errors {summary.ErrorCount} ({sourceLabel}).";
    }

    private static string NormalizePathSafe(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        try
        {
            return Path.GetFullPath(path.Trim()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch
        {
            return path.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
    }
}
