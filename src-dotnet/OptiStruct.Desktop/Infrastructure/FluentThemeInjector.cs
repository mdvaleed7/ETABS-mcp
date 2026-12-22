using System.Windows;
using System.Windows.Media;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using Wpf.Ui.Markup;

namespace OptiStruct.Desktop.Infrastructure;

/// <summary>
/// Window-scoped WPF-UI 4.3.0 theme injector safe for both standalone desktop execution
/// and in-process CSI ETABS plugin hosting (where Application.Current may be null).
/// </summary>
public static class FluentThemeInjector
{
    public static void ApplyToWindow(FrameworkElement root, ApplicationTheme theme = ApplicationTheme.Dark)
    {
        root.Resources.MergedDictionaries.Clear();
        root.Resources.MergedDictionaries.Add(new ThemesDictionary { Theme = theme });
        root.Resources.MergedDictionaries.Add(new ControlsDictionary());

        if (root is FluentWindow fw)
            fw.WindowBackdropType = WindowBackdropType.Mica;

        // Set only this window's palette; never recolor the CSI host application.
        bool dark = theme == ApplicationTheme.Dark;
        bool highContrast = SystemParameters.HighContrast;
        root.Resources["DashboardBackgroundBrush"] = highContrast ? SystemColors.WindowBrush : CreateBrush(dark ? "#171A20" : "#F5F7FA");
        root.Resources["DashboardSurfaceBrush"] = highContrast ? SystemColors.ControlBrush : CreateBrush(dark ? "#252A34" : "#FFFFFF");
        root.Resources["DashboardTextBrush"] = highContrast ? SystemColors.WindowTextBrush : CreateBrush(dark ? "#F5F7FA" : "#1A2433");
        root.Resources["DashboardBorderBrush"] = highContrast ? SystemColors.WindowTextBrush : CreateBrush(dark ? "#8492A6" : "#5D6B7C");
        root.Resources["DashboardPrimaryBrush"] = highContrast ? SystemColors.ControlBrush : CreateBrush(dark ? "#86BAFF" : "#245DAA");
        root.Resources["DashboardPrimaryTextBrush"] = highContrast ? SystemColors.ControlTextBrush : CreateBrush(dark ? "#0D2444" : "#FFFFFF");
    }

    private static Brush CreateBrush(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)!);
        brush.Freeze();
        return brush;
    }
}
