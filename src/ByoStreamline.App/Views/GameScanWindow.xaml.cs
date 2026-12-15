using System.Windows;
using ByoStreamline.App.ViewModels;

namespace ByoStreamline.App.Views;

public partial class GameScanWindow : Window
{
    private readonly GameScanViewModel _viewModel;

    public GameScanWindow(GameScanViewModel viewModel)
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
}
