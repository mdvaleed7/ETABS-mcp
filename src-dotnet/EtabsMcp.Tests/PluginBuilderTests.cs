using System.Text.Json;
using EtabsMcp.Server;
using Xunit;

namespace EtabsMcp.Tests;

public class PluginBuilderTests
{
    [Fact]
    public void WpfUi_Catalog_Snippets_TableSchema_And_DevGuide_Work_For_Etabs_And_Safe()
    {
        var fake = new FakeEtabsAdapter();
        fake.ComHandlers["DatabaseTables.GetAllFieldsInTable"] = args =>
        {
            args[1] = 1;
            args[2] = 3;
            args[3] = new[] { "Story", "Point", "Ratio" };
            args[4] = new[] { "Story", "Point", "Punching Ratio" };
            args[5] = new[] { "Story name", "Column point", "D/C ratio" };
            args[6] = new[] { "", "", "Unitless" };
            args[7] = new[] { false, false, false };
            return 0;
        };
        fake.ComHandlers["DatabaseTables.GetTableForDisplayArray"] = args =>
        {
            args[4] = new[] { "Story", "Point", "Ratio" };
            args[5] = 1;
            args[6] = new[] { "BASE", "C1", "0.84" };
            return 0;
        };

        var safeHandlers = new SafeToolHandlers(fake);
        string schema = safeHandlers.InspectTableSchema("Concrete Slab Design - Punching Shear");
        using (var doc = JsonDocument.Parse(schema))
        {
            Assert.Equal("ok", doc.RootElement.GetProperty("status").GetString());
            var data = doc.RootElement.GetProperty("data");
            Assert.Equal(3, data.GetProperty("field_count").GetInt32());
            Assert.Equal(1, data.GetProperty("total_display_records").GetInt32());
        }

        // Merged WPF-UI (lepoco/wpfui 4.3.0) controls & snippets
        string controls = safeHandlers.WpfUiListControls(searchQuery: "NumberBox");
        Assert.Contains("\"status\":\"ok\"", controls);
        Assert.Contains("Wpf.Ui.Controls.NumberBox", controls);
        Assert.Contains("http://schemas.lepo.co/wpfui/2022/xaml", controls);

        string snippet = safeHandlers.WpfUiGetSnippet("fluent_window_host");
        Assert.Contains("\"status\":\"ok\"", snippet);
        Assert.Contains("ThemesDictionary", snippet);
        Assert.Contains("ControlsDictionary", snippet);
        Assert.Contains("FluentWindow", snippet);
        Assert.Contains("\"native_host_compatible\":false", snippet);
        Assert.Contains("standalone only", snippet);

        string safeGuide = safeHandlers.GetPluginDevGuide();
        Assert.Contains("SAFEv1.dll", safeGuide);
        Assert.Contains("lepoco/wpfui", safeGuide);
        Assert.Contains("WinForms (removed)", safeGuide);

        var etabsHandlers = new EtabsToolHandlers(fake);
        string etabsGuide = etabsHandlers.GetPluginDevGuide();
        Assert.Contains("ETABSv1.dll", etabsGuide);
        Assert.Contains("WPF-UI 4.3.0", etabsGuide);
        Assert.Contains("FluentWindow", etabsHandlers.WpfUiListControls("Window"));
    }

    [Fact]
    public void ScaffoldNativePlugin_Preserves_Explicit_Standalone_WpfUi_And_Rejects_Removed_WinForms_And_RawWpf()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"CsiWpfUiScaffoldTest_{Guid.NewGuid():N}");
        try
        {
            var safeHandlers = new SafeToolHandlers(new FakeEtabsAdapter());

            // Reject invalid C# class identifier
            Assert.Contains("\"status\":\"error\"", safeHandlers.ScaffoldNativePlugin("123-Bad Name!", tempRoot));

            // Legacy WinForms and raw WPF MUST be rejected (removed for GUI)
            string wfErr = safeHandlers.ScaffoldNativePlugin("RaftAuditPlugin", tempRoot, uiFramework: "WinForms");
            Assert.Contains("\"status\":\"error\"", wfErr);
            Assert.Contains("WpfUi", wfErr);

            string rawWpfErr = safeHandlers.ScaffoldNativePlugin("RaftAuditPlugin", tempRoot, uiFramework: "WPF");
            Assert.Contains("\"status\":\"error\"", rawWpfErr);
            Assert.Contains("WpfUi", rawWpfErr);

            // Explicit WpfUi remains available for standalone design, not native launch.
            string res = safeHandlers.ScaffoldNativePlugin("RaftAuditPlugin", tempRoot, "Automated raft punching & soil checks", uiFramework: "WpfUi");
            using (var doc = JsonDocument.Parse(res))
            {
                Assert.Equal("ok", doc.RootElement.GetProperty("status").GetString());
                Assert.Equal("WpfUi", doc.RootElement.GetProperty("data").GetProperty("ui_framework").GetString());
            }

            string csproj = File.ReadAllText(Path.Combine(tempRoot, "RaftAuditPlugin.csproj"));
            Assert.Contains("<TargetFramework>net8.0-windows</TargetFramework>", csproj);
            Assert.Contains("<UseWPF>true</UseWPF>", csproj);
            Assert.DoesNotContain("UseWindowsForms", csproj);
            Assert.Contains("PackageReference Include=\"WPF-UI\" Version=\"4.3.0\"", csproj);
            Assert.Contains("<EnableDynamicLoading>true</EnableDynamicLoading>", csproj);
            Assert.Contains("<CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>", csproj);
            Assert.Contains("<PlatformTarget>x64</PlatformTarget>", csproj);
            Assert.Contains("<Private>false</Private>", csproj);

            string xaml = File.ReadAllText(Path.Combine(tempRoot, "MainWindow.xaml"));
            Assert.Contains("http://schemas.lepo.co/wpfui/2022/xaml", xaml);
            Assert.Contains("<ui:FluentWindow", xaml);
            Assert.Contains("<ui:TitleBar", xaml);
            Assert.Contains("<ui:InfoBar", xaml);
            Assert.Contains("<ui:DataGrid", xaml);
            Assert.Contains("AutomationProperties.Name=\"Read-only model summary\"", xaml);
            Assert.Contains("IsEnabled=\"False\"", xaml);
            Assert.Contains("AutoGenerateColumns=\"False\"", xaml);
            string windowCs = File.ReadAllText(Path.Combine(tempRoot, "MainWindow.xaml.cs"));
            Assert.Contains("await Dispatcher.Yield(DispatcherPriority.Background)", windowCs);
            Assert.Contains("SummaryGrid.ItemsSource = null", windowCs);
            Assert.DoesNotContain("Analysis Results Present", windowCs);
            Assert.Contains("Could not write CSV", windowCs);

            string themeCs = File.ReadAllText(Path.Combine(tempRoot, "ThemeHelper.cs"));
            Assert.Contains("ThemesDictionary", themeCs);
            Assert.Contains("ControlsDictionary", themeCs);

            string cPlugin = File.ReadAllText(Path.Combine(tempRoot, "cPlugin.cs"));
            Assert.Contains("public class cPlugin : cPluginContract", cPlugin);
            Assert.Contains("public void Main(ref cSapModel SapModel, ref cPluginCallback ISapPlugin)", cPlugin);
            Assert.Contains("public int Info(ref string Text)", cPlugin);
            Assert.Contains("native repeat-load is blocked", cPlugin);

            Assert.True(File.Exists(Path.Combine(tempRoot, "PluginEngine.cs")));
            Assert.True(File.Exists(Path.Combine(tempRoot, "MainWindow.xaml.cs")));
            Assert.True(File.Exists(Path.Combine(tempRoot, "Launcher", "RaftAuditPlugin.Launcher.csproj")));
            Assert.False(File.Exists(Path.Combine(tempRoot, "MainForm.cs")));

            // Refuse overwrite unless explicitly requested; cross-framework migrations require a fresh directory.
            Assert.Contains("\"status\":\"error\"", safeHandlers.ScaffoldNativePlugin("RaftAuditPlugin", tempRoot, overwrite: false));
            Assert.Contains("\"status\":\"error\"", safeHandlers.ScaffoldNativePlugin("RaftAuditPlugin", tempRoot, uiFramework: "Headless", overwrite: true));
            Assert.Contains("\"status\":\"ok\"", safeHandlers.ScaffoldNativePlugin("RaftAuditPlugin", Path.Combine(tempRoot,"Headless"), uiFramework: "Headless"));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void RealLocalCsiDlls_Inspect_Scaffold_Build_And_Verify_WpfUi_Native_Plugins_When_Installed()
    {
        // Live end-to-end compilation & CSI cPluginContract + WPF-UI 4.3.0 verification whenever local ETABS or SAFE DLLs exist.
        var targets = new (CsiProductSpec Product, string Name)[]
        {
            (CsiProductSpec.Etabs, "VerifyEtabsWpfUiPlugin"),
            (CsiProductSpec.Safe,  "VerifySafeWpfUiPlugin")
        };

        foreach (var (product, pluginName) in targets)
        {
            using var adapter = new ComEtabsAdapter(product);
            var builder = new CsiPluginBuilderTools(adapter, product);
            string? dllPath = builder.ResolveLocalApiDllPath();
            if (dllPath is null) continue; // CI runner without CSI installed

            // 1. Live DLL reflection check
            string reflectJson = builder.InspectOapiDll(typeFilter: "cPlugin");
            using (var doc = JsonDocument.Parse(reflectJson))
            {
                Assert.Equal("ok", doc.RootElement.GetProperty("status").GetString());
                Assert.Contains("cPluginContract", reflectJson);
                Assert.Contains("cPluginCallback", reflectJson);
            }

            // 2. Scaffold pure WPF-UI 4.3.0 plugin + real dotnet build (XAML + NuGet WPF-UI) + contract reflection verification
            string tempDir = Path.Combine(Path.GetTempPath(), $"CsiWpfUiBuild_{pluginName}_{Guid.NewGuid():N}");
            try
            {
                string scafJson = builder.ScaffoldNativePlugin(pluginName, tempDir, $"Automated {product.ProductName} WPF-UI plugin verification", "WpfUi", includeStandaloneLauncher: true);
                Assert.Contains("\"status\":\"ok\"", scafJson);

                string csproj = Path.Combine(tempDir, $"{pluginName}.csproj");
                string buildJson = builder.BuildAndVerifyPlugin(csproj, "Release", dllPath);
                using var doc = JsonDocument.Parse(buildJson);
                Assert.True(doc.RootElement.GetProperty("status").GetString() == "ok", $"{pluginName}: {buildJson}");
                var data = doc.RootElement.GetProperty("data");
                Assert.True(data.GetProperty("build_succeeded").GetBoolean());
                Assert.False(data.GetProperty("ready_for_csi_tools_menu").GetBoolean());
                Assert.False(data.GetProperty("native_host_runtime_verified").GetBoolean());

                var cv = data.GetProperty("contract_verification");
                Assert.True(cv.GetProperty("HasCPluginClass").GetBoolean());
                Assert.True(cv.GetProperty("HasCPluginContract").GetBoolean());
                Assert.True(cv.GetProperty("HasMainMethod").GetBoolean());
                Assert.True(cv.GetProperty("HasInfoMethod").GetBoolean());
                Assert.True(cv.GetProperty("HasDepsJson").GetBoolean());
                Assert.True(cv.GetProperty("Is64BitCompatible").GetBoolean());
                Assert.True(cv.GetProperty("HasWpfUiDeployed").GetBoolean());
                Assert.False(cv.GetProperty("RedistributedProprietaryCsiDll").GetBoolean());
                Assert.True(File.Exists(data.GetProperty("plugin_dll_path").GetString()!));
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void DefaultNativeWpf_Scaffolds_Styled_Framework_Only_And_Verifies_Actual_Contracts()
    {
        foreach (var (product,name) in new[] { (CsiProductSpec.Etabs,"EtabsNativeWpfCheck"), (CsiProductSpec.Safe,"SafeNativeWpfCheck") })
        {
            var root=Path.Combine(Path.GetTempPath(), $"NativeWpf_{Guid.NewGuid():N}");
            try
            {
                using var adapter=new ComEtabsAdapter(product);
                var builder=new CsiPluginBuilderTools(adapter,product);
                var json=builder.ScaffoldNativePlugin(name,root);
                using var doc=JsonDocument.Parse(json);
                Assert.Equal("ok",doc.RootElement.GetProperty("status").GetString());
                var d=doc.RootElement.GetProperty("data");
                Assert.Equal("NativeWpf",d.GetProperty("ui_framework").GetString());
                Assert.False(d.GetProperty("native_host_reload_verified").GetBoolean());
                string project=Path.Combine(root,name+".csproj");
                string csproj=File.ReadAllText(project);
                Assert.Contains("<UseWPF>true</UseWPF>",csproj);
                Assert.DoesNotContain("PackageReference Include=\"WPF-UI\"",csproj);
                string window=File.ReadAllText(Path.Combine(root,"MainWindow.cs"));
                Assert.Contains("class MainWindow : Window",window);
                Assert.Contains("WindowStartupLocation.CenterScreen",window);
                Assert.Contains("SystemParameters.HighContrast",window);
                Assert.Contains("_grid.ItemsSource = null",window);
                Assert.Contains("Dispatcher.Yield",window);
                Assert.DoesNotContain("DependencyProperty.Register",window);
                Assert.DoesNotContain("OverrideMetadata",window);
                Assert.DoesNotContain("Wpf.Ui",window);
                Assert.DoesNotContain("new Application()",window);
                string entry=File.ReadAllText(Path.Combine(root,"cPlugin.cs"));
                Assert.Contains("Interlocked.Exchange",entry);
                Assert.Contains("finally { Complete(1); }",entry);
                Assert.Contains("window.Show()",entry);
                Assert.DoesNotContain("ApplicationExit",entry);
                Assert.False(File.Exists(Path.Combine(root,"MainWindow.xaml")));
                Assert.Contains("\"status\":\"error\"",builder.ScaffoldNativePlugin(name,root,uiFramework:"WpfUi",overwrite:true));
                var dll=builder.ResolveLocalApiDllPath();
                if(dll is null) continue;
                var build=builder.BuildAndVerifyPlugin(project,"Release",dll);
                using var bd=JsonDocument.Parse(build);
                Assert.True(bd.RootElement.GetProperty("status").GetString()=="ok",build);
                var data=bd.RootElement.GetProperty("data");
                Assert.True(data.GetProperty("ready_for_csi_tools_menu").GetBoolean(),build);
                Assert.False(data.GetProperty("native_host_runtime_verified").GetBoolean());
                Assert.False(data.GetProperty("contract_verification").GetProperty("HasWpfUiDeployed").GetBoolean());
                Assert.False(data.GetProperty("contract_verification").GetProperty("RedistributedProprietaryCsiDll").GetBoolean());
            }
            finally
            {
                if(Directory.Exists(root)) Directory.Delete(root,recursive:true);
            }
        }
    }
}
