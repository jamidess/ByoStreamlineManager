using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using ByoStreamline.Core.Catalog;
using ByoStreamline.Core.Discovery;
using ByoStreamline.Core.Installation;
using ByoStreamline.Core.Models;

namespace ByoStreamline.App.ViewModels;

public sealed partial class GameScanDllGroupViewModel : ObservableObject
{
    public DllDescriptor Descriptor { get; }
    public string FileName => Descriptor.FileName;
    public string FeatureName { get; }
    public bool IsInSelectedPackage { get; }
    public ObservableCollection<DiscoveredDllCandidate> Candidates { get; }

    [ObservableProperty]
    private bool _isSelectedForInstall;

    [ObservableProperty]
    private DiscoveredDllCandidate? _selectedCandidate;

    public GameScanDllGroupViewModel(
        DllDescriptor descriptor,
        bool isInSelectedPackage,
        IEnumerable<DiscoveredDllCandidate> candidates)
    {
        Descriptor = descriptor;
        FeatureName = DllCatalog.GetFeature(descriptor.PrimaryFeature).ShortCode;
        IsInSelectedPackage = isInSelectedPackage;
        Candidates = new ObservableCollection<DiscoveredDllCandidate>(candidates);
        SelectedCandidate = Candidates.FirstOrDefault();
        IsSelectedForInstall = isInSelectedPackage && SelectedCandidate is not null;
    }
}

public sealed partial class GameScanViewModel : ObservableObject, IDisposable
{
    private readonly LocalGameScanner _scanner;
    private readonly PluginInstaller _installer;
    private readonly string _targetDirectory;
    private readonly HashSet<string> _selectedPackageNames;
    private CancellationTokenSource? _cts;

    public ObservableCollection<GameLibraryLocation> Libraries { get; } = [];
    public ObservableCollection<GameScanDllGroupViewModel> DiscoveredGroups { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartScanCommand))]
    [NotifyCanExecuteChangedFor(nameof(InstallSelectedCommand))]
    private bool _isScanning;

    [ObservableProperty]
    private string _statusMessage = "Review the detected game libraries below and click \"Start Scan\" to search for verified NVIDIA-signed DLLs.";

    [ObservableProperty]
    private string? _errorMessage;

    public InstallSummary? LastInstallSummary { get; private set; }
    public event Action<bool>? RequestClose;

    public GameScanViewModel(
        LocalGameScanner scanner,
        PluginInstaller installer,
        string targetDirectory,
        IReadOnlyList<DllDescriptor> selectedPackageDlls)
    {
        _scanner = scanner;
        _installer = installer;
        _targetDirectory = targetDirectory;
        _selectedPackageNames = selectedPackageDlls
            .Select(d => d.FileName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var lib in _scanner.DiscoverInstalledGameLibraries())
        {
            Libraries.Add(lib);
        }

        if (Libraries.Count == 0)
        {
            StatusMessage = "No Steam, Epic Games, or GOG libraries were auto-detected. Click \"Add Folder...\" to add a game folder to scan.";
        }
    }

    [RelayCommand]
    private void AddCustomFolder()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Add Local Game Library Folder to Scan",
            Multiselect = false,
        };

        if (dialog.ShowDialog() == true &&
            !Libraries.Any(l => string.Equals(l.RootPath, dialog.FolderName, StringComparison.OrdinalIgnoreCase)))
        {
            Libraries.Add(new GameLibraryLocation("Custom Folder", dialog.FolderName));
            StartScanCommand.NotifyCanExecuteChanged();
        }
    }

    [RelayCommand]
    private void RemoveLibrary(GameLibraryLocation? location)
    {
        if (location is not null)
        {
            Libraries.Remove(location);
            StartScanCommand.NotifyCanExecuteChanged();
        }
    }

    private bool CanStartScan() => !IsScanning && Libraries.Count > 0;

    [RelayCommand(CanExecute = nameof(CanStartScan))]
    private async Task StartScanAsync()
    {
        ErrorMessage = null;
        DiscoveredGroups.Clear();
        IsScanning = true;
        StatusMessage = "Scanning game folders for whitelisted NVIDIA-signed x64 DLLs...";

        _cts?.Dispose();
        _cts = new CancellationTokenSource();

        var progress = new Progress<GameScanProgress>(p =>
        {
            StatusMessage = $"Scanning: {p.FilesScanned} DLL(s) checked • {p.ValidCandidatesFound} verified NVIDIA-signed found ({p.RejectedMatches} rejected)...";
        });

        try
        {
            var result = await _scanner.ScanAsync(Libraries.ToList(), progress, _cts.Token);

            foreach (var descriptor in DllCatalog.AllDlls)
            {
                var matches = result.ValidCandidates
                    .Where(c => string.Equals(c.Descriptor.FileName, descriptor.FileName, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (matches.Count > 0)
                {
                    var groupVm = new GameScanDllGroupViewModel(
                        descriptor,
                        _selectedPackageNames.Contains(descriptor.FileName),
                        matches);
                    groupVm.PropertyChanged += (_, args) =>
                    {
                        if (args.PropertyName is nameof(GameScanDllGroupViewModel.IsSelectedForInstall)
                            or nameof(GameScanDllGroupViewModel.SelectedCandidate))
                        {
                            InstallSelectedCommand.NotifyCanExecuteChanged();
                        }
                    };
                    DiscoveredGroups.Add(groupVm);
                }
            }

            InstallSelectedCommand.NotifyCanExecuteChanged();
            StatusMessage = DiscoveredGroups.Count > 0
                ? $"Scan complete: found verified versions for {DiscoveredGroups.Count} of 10 DLLs ({result.ValidCandidates.Count} total verified copies; {result.RejectedWhitelistedNameMatches} invalid/unsigned skipped)."
                : $"Scan complete: no verified NVIDIA-signed Streamline/DLSS DLLs found across {result.TotalFilesVisited} DLL files.";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Game scan cancelled.";
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            StatusMessage = "Game scan failed.";
        }
        finally
        {
            IsScanning = false;
            InstallSelectedCommand.NotifyCanExecuteChanged();
        }
    }

    private bool CanInstallSelected() =>
        !IsScanning && DiscoveredGroups.Any(g => g.IsSelectedForInstall && g.SelectedCandidate is not null);

    [RelayCommand(CanExecute = nameof(CanInstallSelected))]
    private async Task InstallSelectedAsync()
    {
        ErrorMessage = null;
        var sources = DiscoveredGroups
            .Where(g => g.IsSelectedForInstall && g.SelectedCandidate is not null)
            .Select(g => new StagedDllSource(
                g.Descriptor,
                g.SelectedCandidate!.SourcePath,
                g.SelectedCandidate.SourceDisplayName))
            .ToList();

        if (sources.Count == 0)
        {
            return;
        }

        IsScanning = true;
        StatusMessage = $"Re-verifying and installing {sources.Count} DLL(s) into target folder...";
        try
        {
            LastInstallSummary = await Task.Run(() => _installer.Install(_targetDirectory, sources));
            if (LastInstallSummary.ErrorCount > 0 || LastInstallSummary.RejectedCount > 0)
            {
                var issues = LastInstallSummary.Items
                    .Where(i => i.Outcome is InstallItemOutcome.FailedIoError or InstallItemOutcome.RejectedVerificationFailed)
                    .Select(i => $"{i.FileName}: {i.Message}");
                ErrorMessage = $"Installed {LastInstallSummary.InstalledCount}, with issues:\n" + string.Join("\n", issues);
            }
            else
            {
                RequestClose?.Invoke(true);
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsScanning = false;
        }
    }

    [RelayCommand]
    private void CancelOrClose()
    {
        if (IsScanning)
        {
            _cts?.Cancel();
            StatusMessage = "Cancelling scan...";
            return;
        }

        RequestClose?.Invoke(false);
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
    }
}
