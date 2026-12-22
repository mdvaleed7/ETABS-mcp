using System.Windows;
using System.Windows.Threading;
using OptiStruct.Desktop.Infrastructure;
using OptiStruct.Desktop.ViewModels;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Xml;

namespace OptiStruct.Desktop.Views;

/// <summary>
/// Thin MVVM View shell — contains zero ETABS API calls and zero engineering calculations.
/// </summary>
public class DashboardWindow : Window
{
    private readonly DashboardViewModel _viewModel;
    private readonly CheckBox ThemeToggle;

    public DashboardWindow(DashboardViewModel viewModel)
    {
        _viewModel = viewModel;
        Title = "OptiStruct ETABS - Structural Engineering Dashboard";
        Width = 1180; Height = 800; MinWidth = 600; MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FluentThemeInjector.ApplyToWindow(this, true);
        using var stream = typeof(DashboardWindow).Assembly.GetManifestResourceStream("OptiStruct.Dashboard.xaml")
            ?? throw new InvalidOperationException("Embedded dashboard layout missing.");
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        // Trusted embedded layout only; no global BAML/pack URI assembly resolution.
        var layout = (Grid)XamlReader.Load(reader);
        Content = layout;
        ThemeToggle = (CheckBox)layout.FindName("ThemeToggle");
        ThemeToggle.Checked += OnThemeToggled;
        ThemeToggle.Unchecked += OnThemeToggled;
        DataContext = _viewModel;
        Rect workArea = SystemParameters.WorkArea;
        if (workArea.Width > 0 && workArea.Height > 0)
        {
            Width = Math.Min(Width, Math.Max(MinWidth, workArea.Width - 24));
            Height = Math.Min(Height, Math.Max(MinHeight, workArea.Height - 24));
        }

        Loaded += async (_, _) =>
        {
            // Allow the shell to paint first without moving CSI COM calls off its UI apartment.
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.Background);
            if (IsLoaded) await _viewModel.InitializeIfConnectedAsync().ConfigureAwait(true);
        };
    }

    private void OnThemeToggled(object sender, RoutedEventArgs e)
    {
        FluentThemeInjector.ApplyToWindow(this, ThemeToggle.IsChecked == true);
    }
}
