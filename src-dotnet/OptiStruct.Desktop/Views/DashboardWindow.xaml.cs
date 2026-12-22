using System.Windows;
using System.Windows.Threading;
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
        Rect workArea = SystemParameters.WorkArea;
        if (workArea.Width > 0 && workArea.Height > 0)
        {
            Width = Math.Min(Width, Math.Max(MinWidth, workArea.Width - 24));
            Height = Math.Min(Height, Math.Max(MinHeight, workArea.Height - 24));
        }
        _initializing = false;

        Loaded += async (_, _) =>
        {
            // Allow the shell to paint first without moving CSI COM calls off its UI apartment.
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.Background);
            if (IsLoaded) await _viewModel.InitializeIfConnectedAsync().ConfigureAwait(true);
        };
    }

    private void OnThemeToggled(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        var theme = ThemeToggle.IsChecked == true ? ApplicationTheme.Dark : ApplicationTheme.Light;
        FluentThemeInjector.ApplyToWindow(this, theme);
    }
}
