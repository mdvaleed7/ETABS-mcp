using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;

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
        root.Resources["DashboardMutedTextBrush"] = highContrast ? SystemColors.GrayTextBrush : CreateBrush(dark ? "#B7C2D1" : "#5A6574");
        root.Resources["DashboardDisabledBrush"] = highContrast ? SystemColors.ControlBrush : CreateBrush(dark ? "#353D4A" : "#E2E7ED");
        root.Resources["DashboardSelectionBrush"] = highContrast ? SystemColors.HighlightBrush : CreateBrush(dark ? "#345884" : "#D8E9FF");
        root.Resources["DashboardSelectionTextBrush"] = highContrast ? SystemColors.HighlightTextBrush : CreateBrush(dark ? "#FFFFFF" : "#18293E");
        root.SetResourceReference(Control.BackgroundProperty, "DashboardBackgroundBrush");
        root.SetResourceReference(Control.ForegroundProperty, "DashboardTextBrush");
        root.SetResourceReference(TextElement.ForegroundProperty, "DashboardTextBrush");

        // Embedded immutable styles are shared only within this window. Recolor by changing
        // palette entries rather than remaking templates or affecting the vendor host.
        if (root.Resources.Contains("DashboardPrimaryButton")) return;
        using var stream = typeof(FluentThemeInjector).Assembly.GetManifestResourceStream("OptiStruct.DashboardStyles.xaml")
            ?? throw new InvalidOperationException("Embedded dashboard styles missing.");
        using var reader = System.Xml.XmlReader.Create(stream, new System.Xml.XmlReaderSettings
            { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null });
        var styles = (ResourceDictionary)XamlReader.Load(reader);
        root.Resources.MergedDictionaries.Add(styles);
    }

    private static Brush CreateBrush(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)!);
        brush.Freeze();
        return brush;
    }
}
