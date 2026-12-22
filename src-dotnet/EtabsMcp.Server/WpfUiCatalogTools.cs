using System.Text.Json;

namespace EtabsMcp.Server;

/// <summary>
/// Merged WPF UI (https://github.com/lepoco/wpfui, MIT License, NuGet WPF-UI 4.3.0)
/// GUI authoring toolset for standalone CSI ETABS and CSI SAFE .NET 8 tools.
/// Provides verified Fluent Design control metadata, XAML/C# engineering templates, and
/// window-level resource injection patterns for standalone only; native repeated load is not safe.
/// </summary>
public static class WpfUiCatalogTools
{
    public const string NuGetPackageId = "WPF-UI";
    public const string NuGetVersion = "4.3.0";
    public const string XamlNamespace = "http://schemas.lepo.co/wpfui/2022/xaml";
    public const string SourceRepo = "https://github.com/lepoco/wpfui";

    private sealed record WpfUiControlInfo(
        string Name,
        string Category,
        string XamlTag,
        string ClrType,
        string EngineeringUseCase,
        string[] KeyProperties,
        string MinimalXaml);

    private static readonly WpfUiControlInfo[] Catalog =
    {
        // Window & Chrome
        new("FluentWindow", "Window & Chrome", "<ui:FluentWindow>", "Wpf.Ui.Controls.FluentWindow",
            "Primary plugin host window with Windows 11 Mica/Acrylic backdrop and custom TitleBar (safe inside ETABS/SAFE via Window-level ThemesDictionary + ControlsDictionary).",
            new[] { "ExtendsContentIntoTitleBar", "WindowBackdropType (Mica|Acrylic|Tabbed|None)", "WindowCornerPreference", "Title" },
            "<ui:FluentWindow xmlns:ui=\"http://schemas.lepo.co/wpfui/2022/xaml\" ExtendsContentIntoTitleBar=\"True\" WindowBackdropType=\"Mica\" Title=\"Plugin\" />"),
        new("TitleBar", "Window & Chrome", "<ui:TitleBar>", "Wpf.Ui.Controls.TitleBar",
            "Fluent window header bar with title, icon, minimize/maximize/close buttons, and optional header actions.",
            new[] { "Title", "ShowMinimize", "ShowMaximize", "ShowClose", "Header" },
            "<ui:TitleBar Title=\"CSI Engineering Plugin\" ShowMaximize=\"True\" />"),

        // Navigation
        new("NavigationView", "Navigation", "<ui:NavigationView>", "Wpf.Ui.Controls.NavigationView",
            "Left sidebar navigation for multi-module structural plugins (Model Setup, Modifiers, Checks, Results, Reports, Settings).",
            new[] { "PaneDisplayMode (Left|LeftMinimal|LeftFluent|Top)", "IsPaneOpen", "OpenPaneLength", "MenuItems", "FooterMenuItems", "Header" },
            "<ui:NavigationView x:Name=\"RootNavigation\" PaneDisplayMode=\"Left\" OpenPaneLength=\"220\" />"),
        new("NavigationViewItem", "Navigation", "<ui:NavigationViewItem>", "Wpf.Ui.Controls.NavigationViewItem",
            "Sidebar navigation tab with Fluent SymbolIcon and TargetPageType.",
            new[] { "Content", "Icon", "TargetPageType", "NavigationCacheMode", "InfoBadge" },
            "<ui:NavigationViewItem Content=\"Punching Shear\" Icon=\"{ui:SymbolIcon Grid24}\" />"),
        new("BreadcrumbBar", "Navigation", "<ui:BreadcrumbBar>", "Wpf.Ui.Controls.BreadcrumbBar",
            "Hierarchical header path inside NavigationView (e.g. Foundation > Punching Shear > Column C12).",
            new[] { "ItemsSource", "ItemClicked" },
            "<ui:BreadcrumbBar FontSize=\"22\" FontWeight=\"SemiBold\" />"),
        new("TabView", "Navigation", "<ui:TabView>", "Wpf.Ui.Controls.TabView",
            "Document-style tabs for viewing multiple stories, load combinations, or check reports side-by-side.",
            new[] { "TabItems", "SelectedIndex", "IsAddTabButtonVisible" },
            "<ui:TabView />"),

        // Engineering Inputs
        new("NumberBox", "Engineering Inputs", "<ui:NumberBox>", "Wpf.Ui.Controls.NumberBox",
            "Validated numeric input for structural quantities (fck, fy, ks subgrade modulus, allowable SBC, span L, modifier factors) with min/max clamping and spin buttons.",
            new[] { "Value", "Minimum", "Maximum", "SmallChange", "MaxDecimalPlaces", "SpinButtonPlacementMode", "PlaceholderText" },
            "<ui:NumberBox Value=\"200\" Minimum=\"10\" Maximum=\"5000\" SmallChange=\"10\" MaxDecimalPlaces=\"2\" PlaceholderText=\"Allowable SBC (kN/m^2)\" />"),
        new("TextBox", "Engineering Inputs", "<ui:TextBox>", "Wpf.Ui.Controls.TextBox",
            "Fluent text box with placeholder, clear button, and icon for model paths, group names, or table filters.",
            new[] { "Text", "PlaceholderText", "ClearButtonEnabled", "Icon" },
            "<ui:TextBox PlaceholderText=\"Filter by story or table key...\" ClearButtonEnabled=\"True\" />"),
        new("AutoSuggestBox", "Engineering Inputs", "<ui:AutoSuggestBox>", "Wpf.Ui.Controls.AutoSuggestBox",
            "Searchable autocomplete box for picking ETABS/SAFE database tables, load combos, or section names.",
            new[] { "Text", "OriginalItemsSource", "PlaceholderText", "Icon", "SuggestionChosen" },
            "<ui:AutoSuggestBox PlaceholderText=\"Search database tables...\" />"),
        new("ToggleSwitch", "Engineering Inputs", "<ui:ToggleSwitch>", "Wpf.Ui.Controls.ToggleSwitch",
            "Boolean switch for ULS/SLS modes, compression-only soil uplift, cracked modifiers, or Light/Dark theme toggle.",
            new[] { "IsChecked", "OnContent", "OffContent", "Checked", "Unchecked" },
            "<ui:ToggleSwitch IsChecked=\"True\" OnContent=\"Dark Theme\" OffContent=\"Light Theme\" />"),
        new("Button", "Engineering Inputs", "<ui:Button>", "Wpf.Ui.Controls.Button",
            "Fluent action button with semantic Appearance (Primary, Secondary, Success, Caution, Danger) and SymbolIcon.",
            new[] { "Content", "Appearance", "Icon", "IsEnabled", "Click" },
            "<ui:Button Content=\"Run Check\" Appearance=\"Primary\" Icon=\"{ui:SymbolIcon Play24}\" />"),
        new("DropDownButton", "Engineering Inputs", "<ui:DropDownButton>", "Wpf.Ui.Controls.DropDownButton",
            "Action button with flyout menu (e.g., Export Report -> CSV / Excel / DOCX / HTML).",
            new[] { "Content", "Icon", "Flyout" },
            "<ui:DropDownButton Content=\"Export\" Icon=\"{ui:SymbolIcon ArrowExport24}\" />"),
        new("SplitButton", "Engineering Inputs", "<ui:SplitButton>", "Wpf.Ui.Controls.SplitButton",
            "Primary action + dropdown alternatives (e.g. Apply Modifiers -> ULS / SLS / Reset).",
            new[] { "Content", "Appearance", "Flyout", "Click" },
            "<ui:SplitButton Content=\"Apply Modifiers\" Appearance=\"Primary\" />"),

        // Tables & Lists
        new("DataGrid", "Tables & Lists", "<ui:DataGrid>", "Wpf.Ui.Controls.DataGrid",
            "Fluent-styled engineering data grid for story drifts, punching shear ratios, soil pressures, rebar areas, and member schedules.",
            new[] { "ItemsSource", "AutoGenerateColumns", "IsReadOnly", "CanUserSortColumns", "SelectionMode" },
            "<ui:DataGrid AutoGenerateColumns=\"True\" IsReadOnly=\"True\" />"),
        new("TreeGrid", "Tables & Lists", "<ui:TreeGrid>", "Wpf.Ui.Controls.TreeGrid",
            "Hierarchical engineering table (e.g., Story -> Pier/Strip -> Load Combo results).",
            new[] { "ItemsSource", "Headers" },
            "<ui:TreeGrid />"),
        new("ListView", "Tables & Lists", "<ui:ListView>", "Wpf.Ui.Controls.ListView",
            "Compact selectable list for load cases, load combinations, stories, or design strips.",
            new[] { "ItemsSource", "SelectionMode", "SelectedItem" },
            "<ui:ListView SelectionMode=\"Extended\" />"),

        // Layout & Cards
        new("Card", "Layout & Cards", "<ui:Card>", "Wpf.Ui.Controls.Card",
            "Clean Fluent container card for KPI summaries (Max Drift, Peak Bearing Pressure, Max Punching D/C) or grouped input sections.",
            new[] { "Padding", "Margin", "Content" },
            "<ui:Card Padding=\"14\"><StackPanel><ui:TextBlock Text=\"Peak Soil Pressure\" Appearance=\"Secondary\" /><ui:TextBlock Text=\"184.5 kPa\" FontTypography=\"Subtitle\" /></StackPanel></ui:Card>"),
        new("CardControl", "Layout & Cards", "<ui:CardControl>", "Wpf.Ui.Controls.CardControl",
            "Settings row card with left icon, title/description header, and right-aligned input control (ComboBox, NumberBox, ToggleSwitch).",
            new[] { "Header", "Icon", "Content" },
            "<ui:CardControl Icon=\"{ui:SymbolIcon Options24}\" Header=\"Design Code\"><ComboBox Width=\"180\" /></ui:CardControl>"),
        new("CardExpander", "Layout & Cards", "<ui:CardExpander>", "Wpf.Ui.Controls.CardExpander",
            "Collapsible settings/check section (e.g. Advanced Seismic Options, Cracking Modifiers, Soil Parameters).",
            new[] { "Header", "Icon", "IsExpanded", "Content" },
            "<ui:CardExpander Header=\"Cracked Section Modifiers\" Icon=\"{ui:SymbolIcon Wrench24}\" IsExpanded=\"False\" />"),
        new("CardAction", "Layout & Cards", "<ui:CardAction>", "Wpf.Ui.Controls.CardAction",
            "Clickable workflow card with chevron (e.g. dashboard shortcut to Run Punching Check or Export Schedule).",
            new[] { "Icon", "IsChevronVisible", "Click", "Content" },
            "<ui:CardAction Icon=\"{ui:SymbolIcon Calculator24}\" Content=\"Run Slab & Foundation Check\" />"),

        // Status, Alerts & Dialogs
        new("InfoBar", "Status & Alerts", "<ui:InfoBar>", "Wpf.Ui.Controls.InfoBar",
            "Inline status banner with Severity (Informational, Success, Warning, Error) for PASS/FAIL engineering summaries and model lock warnings.",
            new[] { "Title", "Message", "Severity", "IsOpen", "IsClosable" },
            "<ui:InfoBar Title=\"Punching Shear\" Message=\"All 24 columns PASS (max D/C = 0.86 <= 1.00)\" Severity=\"Success\" IsOpen=\"True\" IsClosable=\"False\" />"),
        new("InfoBadge", "Status & Alerts", "<ui:InfoBadge>", "Wpf.Ui.Controls.InfoBadge",
            "Compact count/status badge (e.g. failure count badge on a NavigationViewItem).",
            new[] { "Value", "Severity (Attention|Informational|Success|Caution|Critical)" },
            "<ui:InfoBadge Value=\"2\" Severity=\"Critical\" />"),
        new("ProgressRing", "Status & Alerts", "<ui:ProgressRing>", "Wpf.Ui.Controls.ProgressRing",
            "Indeterminate or determinate busy spinner while extracting ETABS/SAFE tables or running checks.",
            new[] { "IsIndeterminate", "Progress", "Width", "Height" },
            "<ui:ProgressRing IsIndeterminate=\"True\" Width=\"24\" Height=\"24\" />"),
        new("Snackbar", "Status & Alerts", "<ui:Snackbar>", "Wpf.Ui.Controls.Snackbar",
            "Non-blocking toast notification inside FluentWindow after saving CSV/Excel or applying modifiers.",
            new[] { "Title", "Content", "Appearance", "Timeout" },
            "<ui:SnackbarPresenter x:Name=\"SnackbarPresenter\" />"),
        new("ContentDialog", "Status & Alerts", "<ui:ContentDialog>", "Wpf.Ui.Controls.ContentDialog",
            "In-window Fluent confirmation dialog (e.g. confirm before modifying model or unlocking results).",
            new[] { "Title", "Content", "PrimaryButtonText", "CloseButtonText" },
            "<ContentPresenter x:Name=\"RootContentDialog\" />"),

        // Typography & Icons
        new("TextBlock", "Icons & Theme", "<ui:TextBlock>", "Wpf.Ui.Controls.TextBlock",
            "Fluent typography text block supporting FontTypography (Caption, Body, BodyStrong, Subtitle, Title, TitleLarge) and Appearance.",
            new[] { "Text", "FontTypography", "Appearance (Primary|Secondary|Tertiary)" },
            "<ui:TextBlock Text=\"Model Overview\" FontTypography=\"Title\" />"),
        new("SymbolIcon", "Icons & Theme", "<ui:SymbolIcon>", "Wpf.Ui.Controls.SymbolIcon",
            "Built-in Fluent System Icons (e.g. Home24, Building24, Calculator24, Play24, Table24, CheckmarkCircle24, Warning24, Settings24, ArrowExport24, WeatherMoon24).",
            new[] { "Symbol", "Filled", "FontSize" },
            "<ui:SymbolIcon Symbol=\"Building24\" />")
    };

    private static string Ok(object? data, string message = "") =>
        JsonSerializer.Serialize(new { status = "ok", message, data, native_host_compatible = false, native_host_warning = "WPF-UI 4.3.0 metadata collision reproduced on second isolated load. Catalog/snippets for standalone only; use NativeWpf scaffold for CSI." });

    private static string Err(string error, string? suggestion = null) =>
        suggestion is null
            ? JsonSerializer.Serialize(new { status = "error", error })
            : JsonSerializer.Serialize(new { status = "error", error, suggestion });

    public static string ListControls(string categoryFilter = "", string searchQuery = "")
    {
        var matches = Catalog.Where(c =>
            (string.IsNullOrWhiteSpace(categoryFilter) || c.Category.Contains(categoryFilter, StringComparison.OrdinalIgnoreCase)) &&
            (string.IsNullOrWhiteSpace(searchQuery) ||
             c.Name.Contains(searchQuery, StringComparison.OrdinalIgnoreCase) ||
             c.EngineeringUseCase.Contains(searchQuery, StringComparison.OrdinalIgnoreCase) ||
             c.Category.Contains(searchQuery, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        var categories = Catalog.Select(c => c.Category).Distinct().ToList();
        return Ok(new
        {
            library = "WPF UI (lepoco/wpfui)",
            source_repo = SourceRepo,
            nuget_package = NuGetPackageId,
            nuget_version = NuGetVersion,
            xaml_namespace = XamlNamespace,
            available_categories = categories,
            total_controls = matches.Count,
            controls = matches.Select(c => new
            {
                name = c.Name,
                category = c.Category,
                xaml_tag = c.XamlTag,
                clr_type = c.ClrType,
                engineering_use_case = c.EngineeringUseCase,
                key_properties = c.KeyProperties,
                minimal_xaml = c.MinimalXaml
            })
        }, $"Returned {matches.Count} WPF-UI ({NuGetVersion}) Fluent control(s).");
    }

    public static string GetSnippet(string patternName, string productName = "ETABS")
    {
        string key = (patternName ?? "").Trim().ToLowerInvariant();
        string apiNs = productName.Equals("SAFE", StringComparison.OrdinalIgnoreCase) ? "SAFEv1" : "ETABSv1";

        return key switch
        {
            "fluent_window_host" or "window" or "host" => Ok(new
            {
                pattern = "fluent_window_host",
                library = $"{NuGetPackageId} {NuGetVersion}",
                why_needed = $"Standalone {productName} design can scope ThemesDictionary + ControlsDictionary to the FluentWindow. Resource scoping does not solve native-host metadata collision on reload.",
                csharp_theme_helper = """
using System.Windows;
using Wpf.Ui.Appearance;
using Wpf.Ui.Markup;

public static class PluginTheme
{
    public static void ApplyTo(FrameworkElement root, ApplicationTheme theme = ApplicationTheme.Dark)
    {
        root.Resources.MergedDictionaries.Clear();
        root.Resources.MergedDictionaries.Add(new ThemesDictionary { Theme = theme });
        root.Resources.MergedDictionaries.Add(new ControlsDictionary());
    }
}
""",
                xaml = $$"""
<ui:FluentWindow
    x:Class="MyPlugin.MainWindow"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
    xmlns:ui="{{XamlNamespace}}"
    Title="CSI {{productName}} Engineering Plugin"
    Width="1040" Height="680"
    ExtendsContentIntoTitleBar="True"
    WindowBackdropType="Mica"
    WindowStartupLocation="CenterScreen">
    <Grid>
        <Grid.RowDefinitions>
            <RowDefinition Height="Auto" />
            <RowDefinition Height="*" />
        </Grid.RowDefinitions>
        <ui:TitleBar Grid.Row="0" Title="CSI {{productName}} Engineering Plugin" />
        <Grid Grid.Row="1" Margin="16">
            <!-- Place NavigationView or workspace layout here -->
        </Grid>
    </Grid>
</ui:FluentWindow>
""",
                lifecycle_note = $"Standalone only; do not register this WPF-UI window in CSI {productName}. The NativeWpf scaffold provides the native {apiNs}.cPluginCallback lifecycle."
            }, "Returned standalone WPF-UI FluentWindow pattern; unsafe in a reloadable CSI host."),

            "engineering_input_card" or "inputs" or "form" => Ok(new
            {
                pattern = "engineering_input_card",
                library = $"{NuGetPackageId} {NuGetVersion}",
                xaml = """
<ui:CardExpander Header="Design Parameters" Icon="{ui:SymbolIcon Wrench24}" IsExpanded="True" Margin="0,0,0,12">
    <Grid Margin="4">
        <Grid.ColumnDefinitions>
            <ColumnDefinition Width="*" />
            <ColumnDefinition Width="16" />
            <ColumnDefinition Width="*" />
        </Grid.ColumnDefinitions>
        <StackPanel Grid.Column="0">
            <ui:TextBlock Text="Design Code" FontTypography="Caption" Appearance="Secondary" Margin="0,0,0,4" />
            <ComboBox x:Name="CodeCombo" SelectedIndex="0" Margin="0,0,0,10">
                <ComboBoxItem Content="IS 456:2000 / IS 16700:2023" />
                <ComboBoxItem Content="ACI 318-19" />
                <ComboBoxItem Content="Eurocode 2 (EN 1992-1-1)" />
            </ComboBox>
            <ui:TextBlock Text="Allowable Bearing Capacity / Limit" FontTypography="Caption" Appearance="Secondary" Margin="0,0,0,4" />
            <ui:NumberBox x:Name="LimitInput" Value="200" Minimum="1" Maximum="10000" SmallChange="10" MaxDecimalPlaces="2" />
        </StackPanel>
        <StackPanel Grid.Column="2">
            <ui:ToggleSwitch x:Name="CrackedToggle" IsChecked="True" OnContent="Cracked Stiffness (ULS)" OffContent="Uncracked (SLS)" Margin="0,18,0,14" />
            <ui:Button Content="Run Engineering Check" Appearance="Primary" Icon="{ui:SymbolIcon Play24}" Click="RunCheck_Click" HorizontalAlignment="Stretch" />
        </StackPanel>
    </Grid>
</ui:CardExpander>
"""
            }, "Returned WPF-UI engineering input CardExpander snippet."),

            "results_datagrid_panel" or "results" or "table" => Ok(new
            {
                pattern = "results_datagrid_panel",
                library = $"{NuGetPackageId} {NuGetVersion}",
                xaml = """
<Grid>
    <Grid.RowDefinitions>
        <RowDefinition Height="Auto" />
        <RowDefinition Height="*" />
        <RowDefinition Height="Auto" />
    </Grid.RowDefinitions>
    <ui:InfoBar x:Name="ResultBanner" Grid.Row="0" Title="Check Status" Message="Run check to evaluate active model." Severity="Informational" IsOpen="True" IsClosable="False" Margin="0,0,0,10" />
    <ui:DataGrid x:Name="ResultsGrid" Grid.Row="1" AutoGenerateColumns="True" IsReadOnly="True" CanUserSortColumns="True" />
    <StackPanel Grid.Row="2" Orientation="Horizontal" HorizontalAlignment="Right" Margin="0,10,0,0">
        <ui:ProgressRing x:Name="BusyRing" IsIndeterminate="True" Width="22" Height="22" Visibility="Collapsed" Margin="0,0,10,0" />
        <ui:Button Content="Export CSV" Appearance="Secondary" Icon="{ui:SymbolIcon ArrowExport24}" Click="ExportCsv_Click" />
    </StackPanel>
</Grid>
"""
            }, "Returned WPF-UI engineering results DataGrid + InfoBar snippet."),

            "navigation_sidebar" or "navigation" => Ok(new
            {
                pattern = "navigation_sidebar",
                library = $"{NuGetPackageId} {NuGetVersion}",
                xaml = """
<Grid>
    <Grid.ColumnDefinitions>
        <ColumnDefinition Width="210" />
        <ColumnDefinition Width="*" />
    </Grid.ColumnDefinitions>
    <Border Grid.Column="0" Padding="8" BorderThickness="0,0,1,0" BorderBrush="{DynamicResource CardStrokeColorDefaultBrush}">
        <StackPanel>
            <ui:Button Content="Model Overview" Icon="{ui:SymbolIcon Home24}" HorizontalAlignment="Stretch" HorizontalContentAlignment="Left" Margin="0,0,0,6" Click="ShowOverview_Click" />
            <ui:Button Content="Checks &amp; Results" Icon="{ui:SymbolIcon Table24}" HorizontalAlignment="Stretch" HorizontalContentAlignment="Left" Margin="0,0,0,6" Click="ShowChecks_Click" />
            <ui:Button Content="Settings &amp; Theme" Icon="{ui:SymbolIcon Settings24}" HorizontalAlignment="Stretch" HorizontalContentAlignment="Left" Click="ShowSettings_Click" />
        </StackPanel>
    </Border>
    <ContentControl x:Name="WorkspaceHost" Grid.Column="1" Margin="16" />
</Grid>
"""
            }, "Returned WPF-UI sidebar navigation pattern."),

            "theme_switcher" or "theme" => Ok(new
            {
                pattern = "theme_switcher",
                library = $"{NuGetPackageId} {NuGetVersion}",
                csharp = """
// Safe plugin-scoped Dark/Light theme toggle without requiring Application.Current / App.xaml
private void ApplyTheme(bool dark)
{
    var theme = dark ? Wpf.Ui.Appearance.ApplicationTheme.Dark : Wpf.Ui.Appearance.ApplicationTheme.Light;
    ThemeHelper.ApplyTo(this, theme);
}
"""
            }, "Returned standalone scoped WPF-UI theme switcher."),

            _ => Err($"Unknown WPF-UI snippet pattern '{patternName}'.",
                "Available patterns: fluent_window_host, engineering_input_card, results_datagrid_panel, navigation_sidebar, theme_switcher.")
        };
    }
}
