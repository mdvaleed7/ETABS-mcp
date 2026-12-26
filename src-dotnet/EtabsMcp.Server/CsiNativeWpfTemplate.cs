namespace EtabsMcp.Server;

// The native host may reload private assemblies in new AssemblyLoadContexts.
// Use framework controls only; no plugin-global Application, dependency-property
// registration, compiled BAML pack-URI lookup or third-party theme metadata.
public sealed partial class CsiPluginBuilderTools
{
    private string BuildNativeWpfEntry(string name, string desc) => $$"""
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using {{ApiNamespace}};

namespace {{name}};

public class cPlugin : cPluginContract
{
    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    internal static bool TryAttachVerifiedOwner(Window window)
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        IntPtr owner = process.MainWindowHandle;
        if (owner == IntPtr.Zero || !IsWindow(owner) || !IsWindowVisible(owner))
            return false;
        if (GetWindowThreadProcessId(owner, out uint ownerPid) == 0 || ownerPid != (uint)process.Id)
            return false;
        new System.Windows.Interop.WindowInteropHelper(window).Owner = owner;
        window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        return true;
    }

    public int Info(ref string Text)
    {
        Text = "{{EscapeCSharp(name)}} - {{EscapeCSharp(desc)}}";
        return 0;
    }

    public void Main(ref cSapModel SapModel, ref cPluginCallback ISapPlugin)
    {
        var callback = ISapPlugin;
        int finished = 0;
        void Complete(int code)
        {
            if (Interlocked.Exchange(ref finished, 1) != 0) return;
            try { callback?.Finish(code); }
            catch (Exception ex) { System.Diagnostics.Trace.TraceError("CSI callback failed: {0}", ex); }
        }

        try
        {
            if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
                throw new InvalidOperationException("CSI native WPF plugin requires the owning STA thread.");
            var window = new MainWindow(SapModel, Complete);
            TryAttachVerifiedOwner(window);
            window.Show();
        }
        catch (Exception ex)
        {
            // Include inner exceptions and type/stack details, unlike ex.Message alone.
            try { MessageBox.Show("Plugin startup error:\n" + ex, "{{EscapeCSharp(name)}}", MessageBoxButton.OK, MessageBoxImage.Error); }
            finally { Complete(1); }
        }
    }
}
""";

    private string BuildNativeWpfWindow(string name) => $$"""
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using {{ApiNamespace}};

namespace {{name}};

public sealed class MainWindow : Window
{
    private readonly Func<ModelSummary> _readSummary;
    private readonly Action<int>? _complete;
    private readonly Button _refresh = new() { Content = "Refresh Model", Padding = new Thickness(16, 9, 16, 9), MinHeight = 38 };
    private readonly Button _export = new() { Content = "Export CSV", Padding = new Thickness(16, 9, 16, 9), MinHeight = 38, IsEnabled = false };
    private readonly CheckBox _dark = new() { Content = "Dark appearance", IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(6) };
    private readonly Border _banner = new() { CornerRadius = new CornerRadius(5), Padding = new Thickness(12), Margin = new Thickness(0, 0, 0, 12) };
    private readonly TextBlock _statusTitle = new() { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _statusMessage = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
    private readonly TextBlock[] _values = new TextBlock[4];
    private readonly DataGrid _grid = new() { AutoGenerateColumns = false, IsReadOnly = true, CanUserSortColumns = true, CanUserAddRows = false, CanUserDeleteRows = false, HeadersVisibility = DataGridHeadersVisibility.Column };
    private List<PropertyRow> _rows = new();
    private bool _closed;
    private bool _busy;
    private string _statusKind = "info";

    public MainWindow(cSapModel sapModel, Action<int>? complete)
        : this(new PluginEngine(sapModel).CollectModelSummary, complete) { }

    // This overload supports an offscreen fake-model regression; it never attaches to CSI.
    internal MainWindow(Func<ModelSummary> readSummary, Action<int>? complete)
    {
        _readSummary = readSummary ?? throw new ArgumentNullException(nameof(readSummary));
        _complete = complete;
        Title = "{{EscapeCSharp(name)}} - CSI {{_product.ProductName}}";
        Width = 980; Height = 640; MinWidth = 430; MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI"); FontSize = 14;
        UseLayoutRounding = true;

        var grid = new Grid { Margin = new Thickness(16) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Content = grid;

        var toolbar = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        _refresh.Margin = new Thickness(0, 0, 8, 4);
        _export.Margin = new Thickness(0, 0, 12, 4);
        _dark.Margin = new Thickness(0, 0, 0, 4);
        AutomationProperties.SetName(_refresh, "Refresh active model summary");
        AutomationProperties.SetName(_export, "Export model summary to CSV");
        toolbar.Children.Add(_refresh); toolbar.Children.Add(_export); toolbar.Children.Add(_dark);
        grid.Children.Add(toolbar);

        var status = new StackPanel();
        status.Children.Add(_statusTitle); status.Children.Add(_statusMessage);
        _banner.Child = status;
        AutomationProperties.SetLiveSetting(_banner, AutomationLiveSetting.Polite);
        Grid.SetRow(_banner, 1); grid.Children.Add(_banner);

        var cards = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 6) };
        string[] labels = { "Points / Joints", "Frames", "Areas / Slabs", "Load Cases" };
        for (int i = 0; i < labels.Length; i++)
        {
            var card = new Border { Padding = new Thickness(10), Margin = new Thickness(0, 0, 6, 6), CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1) };
            card.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            var stack = new StackPanel();
            var label = new TextBlock { Text = labels[i], FontSize = 12 };
            var value = new TextBlock { Text = "-", FontSize = 22, FontWeight = FontWeights.SemiBold };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            value.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            _values[i] = value; stack.Children.Add(label); stack.Children.Add(value);
            card.Child = stack; cards.Children.Add(card);
        }
        Grid.SetRow(cards, 2); grid.Children.Add(cards);

        _grid.Columns.Add(new DataGridTextColumn { Header = "Property", Binding = new Binding("Property"), Width = new DataGridLength(165) });
        _grid.Columns.Add(new DataGridTextColumn { Header = "Value", Binding = new Binding("Value"), Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 120,
            ElementStyle = new Style(typeof(TextBlock)) { Setters = { new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap), new Setter(TextBlock.PaddingProperty, new Thickness(5, 4, 5, 4)) } } });
        AutomationProperties.SetName(_grid, "Read-only model summary");
        _grid.SetResourceReference(Control.BackgroundProperty, "SurfaceBrush");
        _grid.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        _grid.SetResourceReference(Control.BorderBrushProperty, "BorderBrush");
        _grid.SetResourceReference(DataGrid.RowBackgroundProperty, "SurfaceBrush");
        _grid.SetResourceReference(DataGrid.AlternatingRowBackgroundProperty, "BackgroundBrush");
        _grid.SetResourceReference(DataGrid.HorizontalGridLinesBrushProperty, "BorderBrush");
        _grid.GridLinesVisibility = DataGridGridLinesVisibility.Horizontal;
        _grid.MinHeight = 100;
        Grid.SetRow(_grid, 3); grid.Children.Add(_grid);

        SetResourceReference(BackgroundProperty, "BackgroundBrush");
        SetResourceReference(ForegroundProperty, "TextBrush");
        _refresh.SetResourceReference(Control.BackgroundProperty, "PrimaryBrush");
        _refresh.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        _export.SetResourceReference(Control.BackgroundProperty, "SurfaceBrush");
        _export.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        _dark.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        _refresh.SetResourceReference(Control.BorderBrushProperty, "BorderBrush");
        _export.SetResourceReference(Control.BorderBrushProperty, "BorderBrush");
        // Override default data-grid/header/selection colours only in this window.
        var headerStyle = new Style(typeof(DataGridColumnHeader));
        headerStyle.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("SurfaceBrush")));
        headerStyle.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("TextBrush")));
        headerStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8)));
        _grid.ColumnHeaderStyle = headerStyle;
        var cellStyle = new Style(typeof(DataGridCell));
        cellStyle.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("TextBrush")));
        var selected = new Trigger { Property = DataGridCell.IsSelectedProperty, Value = true };
        selected.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("PrimaryBrush")));
        selected.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("PrimaryTextBrush")));
        cellStyle.Triggers.Add(selected);
        _grid.CellStyle = cellStyle;
        var rowStyle = new Style(typeof(DataGridRow));
        rowStyle.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("TextBrush")));
        _grid.RowStyle = rowStyle;

        ApplyTheme(true);
        SetStatus("info", "Reading active model", "Read-only CSI query.");
        _dark.Checked += (_, _) => ApplyTheme(true);
        _dark.Unchecked += (_, _) => ApplyTheme(false);
        _refresh.Click += async (_, _) => await LoadSummaryAsync();
        _export.Click += (_, _) => ExportCsv();
        Loaded += async (_, _) => await LoadSummaryAsync();
        Closed += (_, _) =>
        {
            _closed = true;
            _complete?.Invoke(0);
        };
    }

    private static Brush ColorBrush(string hex) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)!);
    private void ApplyTheme(bool dark)
    {
        bool hc = SystemParameters.HighContrast;
        Resources["BackgroundBrush"] = hc ? SystemColors.WindowBrush : ColorBrush(dark ? "#171A20" : "#F5F7FA");
        Resources["SurfaceBrush"] = hc ? SystemColors.ControlBrush : ColorBrush(dark ? "#252A34" : "#FFFFFF");
        Resources["TextBrush"] = hc ? SystemColors.WindowTextBrush : ColorBrush(dark ? "#F5F7FA" : "#1A2433");
        Resources["BorderBrush"] = hc ? SystemColors.WindowTextBrush : ColorBrush(dark ? "#8492A6" : "#5D6B7C");
        Resources["PrimaryBrush"] = hc ? SystemColors.HighlightBrush : ColorBrush(dark ? "#86BAFF" : "#245DAA");
        Resources["PrimaryTextBrush"] = hc ? SystemColors.HighlightTextBrush : ColorBrush(dark ? "#0D2444" : "#FFFFFF");
        RefreshStatusColors();
    }
    private void RefreshStatusColors()
    {
        bool dark = _dark.IsChecked == true;
        bool hc = SystemParameters.HighContrast;
        string color = _statusKind switch
        {
            "error" => dark ? "#582629" : "#FDE8E8",
            "success" => dark ? "#244736" : "#DDF5E3",
            "warning" => dark ? "#564123" : "#FFF0CB",
            _ => dark ? "#263B55" : "#E6EFFA"
        };
        _banner.Background = hc ? SystemColors.ControlBrush : ColorBrush(color);
        _statusTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        _statusMessage.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
    }
    private void SetStatus(string kind, string title, string message)
    {
        _statusKind = kind; _statusTitle.Text = title; _statusMessage.Text = message;
        RefreshStatusColors();
    }
    private async Task LoadSummaryAsync()
    {
        if (_busy || _closed) return;
        _busy = true; _refresh.IsEnabled = false; _export.IsEnabled = false;
        _rows = new(); _grid.ItemsSource = null;
        foreach (var v in _values) v.Text = "-";
        SetStatus("info", "Reading active model", "Read-only CSI query. In-progress CSI calls cannot be cancelled.");
        try
        {
            await Dispatcher.Yield(DispatcherPriority.Background);
            if (_closed) return;
            var s = _readSummary();
            _values[0].Text = s.PointCount.ToString(); _values[1].Text = s.FrameCount.ToString();
            _values[2].Text = s.AreaCount.ToString(); _values[3].Text = s.LoadCaseCount.ToString();
            _rows = new()
            {
                new("CSI {{_product.ProductName}} Version", s.ProgramVersion), new("Active Model", s.ModelFile),
                new("Present Units", s.PresentUnits), new("Model Locked", s.IsLocked ? "Yes" : "No"),
                new("Points / Joints", s.PointCount.ToString()), new("Frames", s.FrameCount.ToString()),
                new("Areas / Slabs", s.AreaCount.ToString()), new("Load Cases", s.LoadCaseCount.ToString())
            };
            _grid.ItemsSource = _rows; _export.IsEnabled = true;
            SetStatus("success", $"Connected to CSI {{_product.ProductName}} {s.ProgramVersion}", $"Read-only | Units: {s.PresentUnits} | Full model path in the table.");
        }
        catch (Exception ex)
        {
            SetStatus("error", "Could not read CSI model", ex.ToString());
        }
        finally { _busy = false; if (!_closed) _refresh.IsEnabled = true; }
    }
    private void ExportCsv()
    {
        if (!_export.IsEnabled || _rows.Count == 0) return;
        var dlg = new SaveFileDialog { Filter = "CSV files (*.csv)|*.csv", FileName = "{{EscapeCSharp(name)}}_Summary.csv", DefaultExt = ".csv", AddExtension = true };
        if (dlg.ShowDialog(this) != true) return;
        if (!string.Equals(Path.GetExtension(dlg.FileName), ".csv", StringComparison.OrdinalIgnoreCase))
        {
            SetStatus("warning", "CSV export not saved", "Choose a filename ending in .csv."); return;
        }
        try
        {
            var sb = new StringBuilder("Property,Value" + Environment.NewLine);
            foreach (var row in _rows)
                sb.AppendLine($"\"{row.Property.Replace("\"", "\"\"")}\",\"{row.Value.Replace("\"", "\"\"")}\"");
            File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { SetStatus("error", "Could not write CSV", ex.Message); return; }
        SetStatus("success", "Exported CSV", dlg.FileName);
    }
}
""";
}
