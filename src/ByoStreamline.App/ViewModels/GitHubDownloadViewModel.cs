using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ByoStreamline.Core.Catalog;
using ByoStreamline.Core.Installation;
using ByoStreamline.Core.Models;
using ByoStreamline.Core.Sources;
using ByoStreamline.Core.Verification;

namespace ByoStreamline.App.ViewModels;

public sealed partial class GitHubDownloadViewModel : ObservableObject, IDisposable
{
    private readonly NvidiaGitHubClient _client;
    private readonly PluginInstaller _installer;
    private readonly string _targetDirectory;
    private readonly IReadOnlyList<DllDescriptor> _requestedDlls;
    private CancellationTokenSource? _cts;

    public string TargetDirectory => _targetDirectory;
    public string TargetDisplayName { get; }
    public bool NeedsStreamline { get; }
    public bool NeedsDlss { get; }
    public bool UsesDlssFallback { get; }
    public bool AllowDlssSelection => NeedsDlss || UsesDlssFallback;
    public string DlssSelectorLabel { get; }
    public string RequestedDllsSummary { get; }

    public string StreamlineReleasesUrl => DllCatalog.StreamlineReleasesPageUrl;
    public string DlssReleasesUrl => DllCatalog.DlssReleasesPageUrl;
    public string StreamlineLicenseUrl => DllCatalog.StreamlineLicenseUrl;
    public string DlssLicenseUrl => DllCatalog.DlssLicenseUrl;

    public ObservableCollection<StreamlineReleaseInfo> StreamlineReleases { get; } = [];
    public ObservableCollection<DlssReleaseInfo> DlssReleases { get; } = [];
    public ObservableCollection<string> PlannedUrls { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartDownloadCommand))]
    private StreamlineReleaseInfo? _selectedStreamlineRelease;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartDownloadCommand))]
    private DlssReleaseInfo? _selectedDlssRelease;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartDownloadCommand))]
    private bool _userAcceptedNvidiaLicenseTerms;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartDownloadCommand))]
    [NotifyCanExecuteChangedFor(nameof(FetchReleasesCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private bool _releasesLoaded;

    [ObservableProperty]
    private string _selectedVersionsSummary = "Checking latest official NVIDIA releases...";

    [ObservableProperty]
    private double _progressPercent;

    [ObservableProperty]
    private bool _isProgressIndeterminate;

    [ObservableProperty]
    private string _statusMessage = "Loading latest official release list from NVIDIA GitHub (no files are downloaded until you accept the license below)...";

    [ObservableProperty]
    private string? _errorMessage;

    public InstallSummary? LastInstallSummary { get; private set; }
    public event Action<bool>? RequestClose;

    public GitHubDownloadViewModel(
        IDllVerifier verifier,
        PluginInstaller installer,
        string targetDirectory,
        string targetDisplayName,
        IReadOnlyList<DllDescriptor> requestedDlls)
    {
        _client = new NvidiaGitHubClient(verifier);
        _installer = installer;
        _targetDirectory = targetDirectory;
        TargetDisplayName = string.IsNullOrWhiteSpace(targetDisplayName) ? targetDirectory : targetDisplayName;
        _requestedDlls = requestedDlls;

        NeedsStreamline = requestedDlls.Any(d => d.PrimarySource == OfficialSourceRepository.Streamline);
        NeedsDlss = requestedDlls.Any(d => d.PrimarySource == OfficialSourceRepository.Dlss);
        UsesDlssFallback = requestedDlls.Any(d => d.FallbackSource == OfficialSourceRepository.Dlss);
        DlssSelectorLabel = NeedsDlss
            ? "NVIDIA/DLSS Release (lib/Windows_x86_64/rel/)"
            : UsesDlssFallback
                ? "NVIDIA/DLSS Release (fallback if nvngx_dlssg.dll is absent)"
                : "NVIDIA/DLSS Release (not needed for current selection)";
        RequestedDllsSummary = $"{requestedDlls.Count} DLL(s): " + string.Join(", ", requestedDlls.Select(d => d.FileName));
    }

    partial void OnSelectedStreamlineReleaseChanged(StreamlineReleaseInfo? value)
    {
        RefreshPlannedUrls();
        UpdateSelectedVersionsSummary();
    }

    partial void OnSelectedDlssReleaseChanged(DlssReleaseInfo? value)
    {
        RefreshPlannedUrls();
        UpdateSelectedVersionsSummary();
    }

    private void UpdateSelectedVersionsSummary()
    {
        if (!ReleasesLoaded)
        {
            SelectedVersionsSummary = "Checking latest official NVIDIA releases...";
            return;
        }

        var parts = new List<string>();
        if (NeedsStreamline && SelectedStreamlineRelease is not null)
        {
            parts.Add($"Streamline {SelectedStreamlineRelease.TagName}");
        }

        if (NeedsDlss && SelectedDlssRelease is not null)
        {
            parts.Add($"DLSS {SelectedDlssRelease.TagName}");
        }
        else if (UsesDlssFallback && SelectedDlssRelease is not null)
        {
            parts.Add($"DLSS {SelectedDlssRelease.TagName} (fallback)");
        }

        SelectedVersionsSummary = parts.Count > 0
            ? "Latest official versions selected: " + string.Join("  +  ", parts)
            : "No release selected";
    }

    private void RefreshPlannedUrls()
    {
        PlannedUrls.Clear();
        var urls = NvidiaGitHubClient.BuildPlannedSourceUrls(_requestedDlls, SelectedStreamlineRelease, SelectedDlssRelease);
        foreach (var url in urls)
        {
            PlannedUrls.Add(url);
        }
    }

    private bool CanFetchReleases() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanFetchReleases))]
    private async Task FetchReleasesAsync()
    {
        ErrorMessage = null;
        IsBusy = true;
        IsProgressIndeterminate = true;
        StatusMessage = "Querying GitHub Releases metadata from NVIDIA-RTX/Streamline and NVIDIA/DLSS...";

        _cts?.Dispose();
        _cts = new CancellationTokenSource();

        try
        {
            var catalog = await _client.FetchAvailableReleasesAsync(_cts.Token);

            StreamlineReleases.Clear();
            foreach (var r in catalog.StreamlineReleases)
            {
                StreamlineReleases.Add(r);
            }

            DlssReleases.Clear();
            foreach (var r in catalog.DlssReleases)
            {
                DlssReleases.Add(r);
            }

            SelectedStreamlineRelease = StreamlineReleases.FirstOrDefault(r => r.MeetsRecommendedMinimum)
                                        ?? StreamlineReleases.FirstOrDefault();
            SelectedDlssRelease = DlssReleases.FirstOrDefault();
            ReleasesLoaded = true;
            RefreshPlannedUrls();
            UpdateSelectedVersionsSummary();

            StatusMessage = "Ready! Check the NVIDIA license box below and click \"Download & Install\".";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Release metadata request cancelled.";
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Failed to fetch release list from GitHub: {ex.Message}";
            StatusMessage = "Could not load GitHub release list (check internet connection or GitHub API rate limit).";
        }
        finally
        {
            IsProgressIndeterminate = false;
            IsBusy = false;
        }
    }

    private bool CanStartDownload()
    {
        if (IsBusy || !UserAcceptedNvidiaLicenseTerms || !ReleasesLoaded)
        {
            return false;
        }

        if (NeedsStreamline && SelectedStreamlineRelease is null)
        {
            return false;
        }

        if (NeedsDlss && SelectedDlssRelease is null)
        {
            return false;
        }

        return true;
    }

    [RelayCommand(CanExecute = nameof(CanStartDownload))]
    private async Task StartDownloadAsync()
    {
        ErrorMessage = null;
        IsBusy = true;
        ProgressPercent = 0;
        IsProgressIndeterminate = false;

        _cts?.Dispose();
        _cts = new CancellationTokenSource();

        var progress = new Progress<DownloadProgressReport>(report =>
        {
            StatusMessage = report.TotalBytes is > 0
                ? $"{report.StageMessage} ({report.BytesReceived / (1024.0 * 1024.0):F1} / {report.TotalBytes.Value / (1024.0 * 1024.0):F1} MB)"
                : report.StageMessage;

            if (report.PercentComplete.HasValue)
            {
                IsProgressIndeterminate = false;
                ProgressPercent = report.PercentComplete.Value;
            }
            else
            {
                IsProgressIndeterminate = true;
            }
        });

        try
        {
            var plan = new GitHubDownloadPlan(
                RequestedDlls: _requestedDlls,
                StreamlineRelease: NeedsStreamline ? SelectedStreamlineRelease : null,
                DlssRelease: AllowDlssSelection ? SelectedDlssRelease : null,
                UserAcceptedNvidiaLicenseTerms: UserAcceptedNvidiaLicenseTerms);

            using var session = await _client.DownloadAndStageAsync(plan, progress, _cts.Token);

            var selectedNames = _requestedDlls.Select(d => d.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var chosen = session.SelectBestForDlls(_requestedDlls);
            if (chosen.Count == 0)
            {
                ErrorMessage = session.RejectedCandidates.Count > 0
                    ? "Downloaded files failed PE64 / Authenticode (NVIDIA Corporation) verification and were rejected."
                    : "No matching whitelisted x64 DLLs were found in the selected NVIDIA releases.";
                StatusMessage = "Download completed, but no verified DLLs could be installed.";
                return;
            }

            StatusMessage = $"Installing {chosen.Count} verified DLL(s) to target folder...";
            IsProgressIndeterminate = true;

            LastInstallSummary = await Task.Run(() => _installer.Install(_targetDirectory, chosen, selectedNames), _cts.Token);

            if (LastInstallSummary.ErrorCount > 0 || LastInstallSummary.RejectedCount > 0)
            {
                var issues = LastInstallSummary.Items
                    .Where(i => i.Outcome is InstallItemOutcome.FailedIoError or InstallItemOutcome.RejectedVerificationFailed)
                    .Select(i => $"{i.FileName}: {i.Message}");
                ErrorMessage = $"Installed {LastInstallSummary.InstalledCount}, with issues:\n" + string.Join("\n", issues);
                StatusMessage = "Finished with errors — see details above.";
            }
            else
            {
                RequestClose?.Invoke(true);
            }
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Download cancelled by user. Temporary staging files were cleaned up.";
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            StatusMessage = "Download or verification failed.";
        }
        finally
        {
            IsProgressIndeterminate = false;
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void CancelOrClose()
    {
        if (IsBusy)
        {
            _cts?.Cancel();
            StatusMessage = "Cancelling...";
            return;
        }

        RequestClose?.Invoke(false);
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _client.Dispose();
    }
}
