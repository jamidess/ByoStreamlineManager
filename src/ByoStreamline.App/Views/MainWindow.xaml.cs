using System.Windows;
using System.Windows.Input;
using ByoStreamline.App.ViewModels;

namespace ByoStreamline.App.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
    }

    private void TargetDirectoryBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _ = _viewModel.RefreshStatusAsync();
        }
    }

    private void TargetDirectoryBox_LostFocus(object sender, RoutedEventArgs e)
    {
        _ = _viewModel.RefreshStatusAsync();
    }
}
