using System.Windows;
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

        if (System.Windows.Application.Current is not null)
        {
            try { ApplicationThemeManager.Apply(theme); }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"[OptiStruct] ApplicationThemeManager.Apply({theme}) skipped: {ex.Message}"); }
        }
    }
}
