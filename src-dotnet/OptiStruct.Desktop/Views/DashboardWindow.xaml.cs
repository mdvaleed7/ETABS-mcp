using System.Windows;
using OptiStruct.Desktop.Infrastructure;
using OptiStruct.Desktop.ViewModels;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace OptiStruct.Desktop.Views;

/// <summary>
/// Thin MVVM View shell — contains zero ETABS API calls and zero engineering calculations.
/// </summary>
public partial class DashboardWindow : FluentWindow
{
    private readonly DashboardViewModel _viewModel;
    private bool _initializing = true;

    public DashboardWindow(DashboardViewModel viewModel)
    {
        _viewModel = viewModel;
        FluentThemeInjector.ApplyToWindow(this, ApplicationTheme.Dark);
        InitializeComponent();
        DataContext = _viewModel;
        _initializing = false;

        Loaded += async (_, _) => await _viewModel.InitializeIfConnectedAsync().ConfigureAwait(true);
    }

    private void OnThemeToggled(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        var theme = ThemeToggle.IsChecked == true ? ApplicationTheme.Dark : ApplicationTheme.Light;
        FluentThemeInjector.ApplyToWindow(this, theme);
    }
}
