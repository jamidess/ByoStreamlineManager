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
