using System.Diagnostics;
using System.Windows;
using System.Windows.Navigation;
using ByoStreamline.App.ViewModels;
using ByoStreamline.Core.Sources;

namespace ByoStreamline.App.Views;

public partial class GitHubDownloadWindow : Window
{
    private readonly GitHubDownloadViewModel _viewModel;

    public GitHubDownloadWindow(GitHubDownloadViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;

        _viewModel.RequestClose += result =>
        {
            Dispatcher.Invoke(() =>
            {
                DialogResult = result;
                Close();
            });
        };

        // User explicitly clicked "Download & Install Official Files from NVIDIA...",
        // so fetch public release metadata automatically (zero binaries downloaded until consent).
        Loaded += async (_, _) =>
        {
            if (_viewModel.FetchReleasesCommand.CanExecute(null))
            {
                await _viewModel.FetchReleasesCommand.ExecuteAsync(null);
            }
        };

        Closed += (_, _) => _viewModel.Dispose();
    }

    private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        var url = e.Uri.AbsoluteUri;
        if (NvidiaGitHubClient.IsAllowedOfficialUrl(url))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true,
            });
        }

        e.Handled = true;
    }
}
