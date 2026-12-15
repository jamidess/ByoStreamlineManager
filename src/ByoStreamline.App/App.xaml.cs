using System.Windows;
using ByoStreamline.App.ViewModels;
using ByoStreamline.App.Views;
using ByoStreamline.Core.Discovery;
using ByoStreamline.Core.Installation;
using ByoStreamline.Core.Sources;
using ByoStreamline.Core.Verification;

namespace ByoStreamline.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(
                $"An unexpected error occurred:\n\n{args.Exception.Message}",
                "BYO Streamline Manager",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            args.Handled = true;
        };

        var verifier = new DllVerifier();
        var inspector = new TargetDirectoryInspector(verifier);
        var installer = new PluginInstaller(verifier);
        var localImporter = new LocalSourceImporter(verifier);
        var gameScanner = new LocalGameScanner(verifier);

        var mainVm = new MainViewModel(verifier, inspector, installer, localImporter, gameScanner);
        var mainWindow = new MainWindow(mainVm);
        MainWindow = mainWindow;
        mainWindow.Show();
    }
}
