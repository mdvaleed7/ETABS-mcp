using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Documents;

namespace OptiStruct.Desktop.Infrastructure;

/// <summary>
/// Window-scoped framework WPF palette safe for both standalone desktop execution
/// and in-process CSI ETABS plugin hosting (where Application.Current may be null).
/// </summary>
public static class FluentThemeInjector
{
    public static void ApplyToWindow(FrameworkElement root, bool dark = true)
    {
        // Set only this window's palette; never recolor the CSI host application.
        bool highContrast = SystemParameters.HighContrast;
        root.Resources["DashboardBackgroundBrush"] = highContrast ? SystemColors.WindowBrush : CreateBrush(dark ? "#171A20" : "#F5F7FA");
        root.Resources["DashboardSurfaceBrush"] = highContrast ? SystemColors.ControlBrush : CreateBrush(dark ? "#252A34" : "#FFFFFF");
        root.Resources["DashboardTextBrush"] = highContrast ? SystemColors.WindowTextBrush : CreateBrush(dark ? "#F5F7FA" : "#1A2433");
        root.Resources["DashboardBorderBrush"] = highContrast ? SystemColors.WindowTextBrush : CreateBrush(dark ? "#8492A6" : "#5D6B7C");
        root.Resources["DashboardPrimaryBrush"] = highContrast ? SystemColors.ControlBrush : CreateBrush(dark ? "#86BAFF" : "#245DAA");
        root.Resources["DashboardPrimaryTextBrush"] = highContrast ? SystemColors.ControlTextBrush : CreateBrush(dark ? "#0D2444" : "#FFFFFF");
        // Controls with native chrome use the OS palette for readable default hover/selection states.
        // Text and panel backgrounds use the dashboard palette.
        root.SetResourceReference(Control.BackgroundProperty, "DashboardBackgroundBrush");
        root.SetResourceReference(Control.ForegroundProperty, "DashboardTextBrush");
        root.SetResourceReference(TextElement.ForegroundProperty, "DashboardTextBrush");
        // Respect the OS palette inside native controls rather than applying a global TextBlock
        // style that would override selected rows' and cells' own foreground.
        var combo = new Style(typeof(ComboBox));
        combo.Setters.Add(new Setter(Control.ForegroundProperty, SystemColors.ControlTextBrush));
        combo.Setters.Add(new Setter(Control.BackgroundProperty, SystemColors.WindowBrush));
        root.Resources[typeof(ComboBox)] = combo;
        var grid = new Style(typeof(DataGrid));
        grid.Setters.Add(new Setter(Control.ForegroundProperty, SystemColors.ControlTextBrush));
        grid.Setters.Add(new Setter(Control.BackgroundProperty, SystemColors.WindowBrush));
        root.Resources[typeof(DataGrid)] = grid;
        var tab = new Style(typeof(TabControl));
        tab.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("DashboardBackgroundBrush")));
        root.Resources[typeof(TabControl)] = tab;
        var list = new Style(typeof(ListBox));
        list.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("DashboardTextBrush")));
        root.Resources[typeof(ListBox)] = list;
    }

    private static Brush CreateBrush(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)!);
        brush.Freeze();
        return brush;
    }
}
