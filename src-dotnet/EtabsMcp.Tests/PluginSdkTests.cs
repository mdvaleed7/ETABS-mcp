using System.Diagnostics;
using System.Text.Json.Nodes;
using EtabsMcp.Server;
using Xunit;

namespace EtabsMcp.Tests;

public class PluginSdkTests : IClassFixture<SyntheticCsiApiFixture>
{
    private readonly SyntheticCsiApiFixture _syntheticApi;

    public PluginSdkTests(SyntheticCsiApiFixture syntheticApi) => _syntheticApi = syntheticApi;
    [Theory]
    [InlineData("etabs")]
    [InlineData("safe")]
    public void DevelopmentSchemaRejectsUnknownInputsAndOfflineTableReadsDoNotAttach(string product)
    {
        var fake=new FakeEtabsAdapter { IsConnected=false };
        Func<string,string?> handle = product=="safe"
            ? new SafeMcpStdioServer(new SafeToolHandlers(fake,autoAttach:false)).HandleMessage
            : new McpStdioServer(new EtabsToolHandlers(fake,autoAttach:false)).HandleMessage;
        string Send(string tool,object arguments) => handle(System.Text.Json.JsonSerializer.Serialize(new
            { jsonrpc="2.0",id=1,method="tools/call",@params=new {name=product+"_"+tool,arguments} }))!;
        Assert.Contains("-32602",Send("inspect_oapi_dll",new { library="unsupported" }));
        Assert.Contains("-32602",Send("inspect_oapi_dll",new { unexpected=true }));
        Assert.Contains("-32602",Send("scaffold_native_plugin",new { template="unknown",plugin_name="P",output_dir="unused" }));
        Assert.Contains("Automatic attachment disabled",Send("inspect_table_schema",new {table_key="X"}));
        Assert.False(fake.IsConnected);
    }

    [Theory]
    [InlineData("column reactions","JointReact")]
    [InlineData("base reactions","BaseReact")]
    [InlineData("storey drift","StoryDrifts")]
    [InlineData("current model inside a native plugin","Main")]
    [InlineData("create a design strip","GetAllTables")]
    public void SearchRanksOnlyKnownMetadata(string query,string expected)
    {
        var names=new[]{"BaseReact","GetAllFieldsInTable","GetAllTables","GetModelFilename","JointReact","Main","StoryDrifts"};
        var symbols=names.Select(n=>new CsiPluginBuilderTools.Symbol(n=="Main"?"A.cPluginContract":"A.Results","method",n,n)).ToArray();
        var index=new CsiPluginBuilderTools.ApiIndex("A",null,null,"","",[],null,symbols);
        var hits=CsiPluginBuilderTools.Search(index,query).ToArray();
        Assert.Equal(expected,hits[0].Name);
        Assert.All(hits,h=>Assert.Contains(h,symbols));
    }

    [Fact]
    public void UnavailableVersionCannotSilentlyResolveAnotherInstallation()
    {
        foreach (var product in new[] { CsiProductSpec.Etabs, CsiProductSpec.Safe })
        {
            var sdk = new CsiPluginBuilderTools(new ComEtabsAdapter(product), product);
            Assert.Null(sdk.ResolveLocalApiDllPath("v99"));
            Assert.Null(sdk.ResolveLocalApiDllPath("v24.unknown"));
            Assert.Null(sdk.ResolveLocalApiDllPath(null, "does-not-exist.dll"));
        }
    }

    [Theory]
    [InlineData(8, 0, "error")]
    [InlineData(0, 1, "error")]
    [InlineData(0, 0, "empty")]
    public void DistinguishUnreadableTruncatedAndEmptyTable(int rc, int records, string expected)
    {
        var fake = new FakeEtabsAdapter();
        fake.ComHandlers["DatabaseTables.GetAllFieldsInTable"] = args =>
        {
            args[1] = 3; args[2] = 1; args[3] = new[] { "Force" }; args[4] = new[] { "Force" };
            args[5] = new[] { "Axial" }; args[6] = new[] { "kN" }; args[7] = new[] { false };
            return 0;
        };
        fake.ComHandlers["DatabaseTables.GetTableForDisplayArray"] = args =>
        {
            args[3] = 3; args[4] = new[] { "Force" }; args[5] = records; args[6] = Array.Empty<string>();
            return rc;
        };
        var sdk = new CsiPluginBuilderTools(fake, CsiProductSpec.Safe);
        var data = JsonNode.Parse(sdk.InspectTableSchema("Q"))!["data"]!;
        Assert.Equal(expected, data["sample_status"]?.ToString());
        if (expected == "error") Assert.Null(data["total_display_records"]);
        Assert.Equal("not_requested", JsonNode.Parse(sdk.InspectTableSchema("Q", false))!["data"]!["sample_status"]?.ToString());
        fake.ComHandlers["DatabaseTables.GetAllFieldsInTable"] = args => { args[2] = 3; return 0; };
        Assert.Equal("error", JsonNode.Parse(sdk.InspectTableSchema("Q"))!["status"]?.ToString());
    }

    [Fact]
    public void SyntheticContract_ExactOutputAndInstalledContractAreRequiredEvenWhenOldDllExists()
    {
        var sdk = new CsiPluginBuilderTools(new FakeEtabsAdapter(), CsiProductSpec.Etabs);
        VerifyExactOutputAndContractRejection(sdk, _syntheticApi.EtabsDllPath, checkUnavailableVersion: false);
    }

    [CsiInstalledFact("ETABS")]
    public void ExactOutputAndInstalledContractAreRequiredEvenWhenOldDllExists()
    {
        using var adapter = new ComEtabsAdapter(CsiProductSpec.Etabs);
        var sdk = new CsiPluginBuilderTools(adapter, CsiProductSpec.Etabs);
        string dllPath = sdk.ResolveLocalApiDllPath()!;
        Assert.NotNull(dllPath);
        VerifyExactOutputAndContractRejection(sdk, dllPath, checkUnavailableVersion: true);
    }

    [CsiInstalledFact("ETABS")]
    public void InstalledEtabsDll_IndexRanksOnlyInstalledMembersAndRetainsByRefAndVersion() =>
        VerifyInstalledIndex(CsiProductSpec.Etabs);

    [CsiInstalledFact("SAFE")]
    public void InstalledSafeDll_IndexRanksOnlyInstalledMembersAndRetainsByRefAndVersion() =>
        VerifyInstalledIndex(CsiProductSpec.Safe);

    private static void VerifyExactOutputAndContractRejection(CsiPluginBuilderTools sdk, string apiDllPath, bool checkUnavailableVersion)
    {
        string root = Path.Combine(Path.GetTempPath(), "SdkEvidence-" + Guid.NewGuid().ToString("N"));
        try
        {
            string project = Path.Combine(root, "Checked.csproj");
            var first = sdk.ScaffoldNativePlugin("Checked", root, uiFramework: "Headless", includeStandaloneLauncher: false);
            Assert.Equal("ok", JsonNode.Parse(first)!["status"]?.ToString());
            if (checkUnavailableVersion)
                Assert.Equal("error", JsonNode.Parse(sdk.BuildAndVerifyPlugin(project, targetVersion: "99"))!["status"]?.ToString());
            var original = JsonNode.Parse(sdk.BuildAndVerifyPlugin(project, "Release", apiDllPath))!["data"]!;
            Assert.True(original["ready_for_csi_tools_menu"]!.GetValue<bool>());
            File.WriteAllText(project, File.ReadAllText(project).Replace("<AssemblyName>Checked", "<AssemblyName>Changed"));
            string entry = Path.Combine(root, "cPlugin.cs");
            File.WriteAllText(entry, """
                public interface cPluginContract { }
                public class cPlugin : cPluginContract
                {
                    public int Info(ref int text) => 0;
                    public void Main(ref string model, ref int callback) { }
                }
                """);
            var fake = JsonNode.Parse(sdk.BuildAndVerifyPlugin(project, "Release", apiDllPath))!["data"]!;
            Assert.EndsWith("Changed.dll", fake["plugin_dll_path"]!.ToString());
            Assert.False(fake["ready_for_csi_tools_menu"]!.GetValue<bool>());
            File.WriteAllText(entry, "class Bad { public NotAType Unknown; }");
            string failed = sdk.BuildAndVerifyPlugin(project, "Debug", apiDllPath);
            Assert.Equal("error", JsonNode.Parse(failed)!["status"]?.ToString());
            Assert.Contains("CS0246", JsonNode.Parse(failed)!["diagnostics"]!.ToJsonString());
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static void VerifyInstalledIndex(CsiProductSpec product)
    {
        using var adapter = new ComEtabsAdapter(product);
        var sdk = new CsiPluginBuilderTools(adapter, product);
        Assert.NotNull(sdk.ResolveLocalApiDllPath());
        var index = sdk.ReadApiIndex();
        var main = CsiPluginBuilderTools.Search(index, "cPluginContract.Main").First();
        Assert.Equal("void Main(ref cSapModel SapModel, ref cPluginCallback ISapPlugin)", main.Signature);
        Assert.All(main.Parameters!, p => Assert.Equal("ref", p.Direction));
        Assert.Equal(64, index.Sha256.Length);
        Assert.Equal("JointReact", CsiPluginBuilderTools.Search(index, "retrieve column reactions").First(s => s.Name == "JointReact").Name);
        Assert.Contains(CsiPluginBuilderTools.Search(index, "SAFE punching shear").Take(8), s => s.Name == "GetTableForDisplayArray");
        Assert.Contains(index.Symbols, s => s.Name == "GetModelFilename" && s.Signature.Contains("bool IncludePath = true"));
        Assert.Empty(CsiPluginBuilderTools.Search(index, "XYZZYUNKNOWN"));
    }

    [Theory]
    [InlineData("loads")]
    [InlineData("modification")]
    [InlineData("design")]
    [InlineData("optimization")]
    public void StubTemplatesSayTheyOnlyListModelDataInTitlesToolDescriptionsAndDevGuide(string template)
    {
        string root = Path.Combine(Path.GetTempPath(), $"StubRelabel_{template}_{Guid.NewGuid():N}");
        try
        {
            var sdk = new CsiPluginBuilderTools(new FakeEtabsAdapter(), CsiProductSpec.Etabs);
            string scaf = sdk.ScaffoldNativePlugin("StubCheck", root, includeStandaloneLauncher: false, template: template);
            Assert.Equal("ok", JsonNode.Parse(scaf)!["status"]?.ToString());

            string reviewCs = File.ReadAllText(Path.Combine(root, "Review.cs"));
            Assert.Contains("inventory", reviewCs, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Load generation preview", reviewCs);
            Assert.DoesNotContain("Model modification preview", reviewCs);
            Assert.DoesNotContain("Structural design inputs", reviewCs);
            Assert.DoesNotContain("Optimization study", reviewCs);

            string devGuide = sdk.GetPluginDevGuide();
            Assert.Contains("only list model data", devGuide, StringComparison.OrdinalIgnoreCase);

            foreach (var tools in new[] { McpStdioServer.BuildToolList(), SafeMcpStdioServer.BuildToolList() })
            {
                string toolsJson = System.Text.Json.JsonSerializer.Serialize(tools);
                using var doc = System.Text.Json.JsonDocument.Parse(toolsJson);
                var scaffoldTool = doc.RootElement.EnumerateArray()
                    .Single(t => t.GetProperty("name").GetString()!.EndsWith("_scaffold_native_plugin", StringComparison.Ordinal));
                string desc = scaffoldTool.GetProperty("description").GetString()!;
                Assert.Contains("only list model data", desc, StringComparison.OrdinalIgnoreCase);
                var enumValues = scaffoldTool.GetProperty("inputSchema").GetProperty("properties")
                    .GetProperty("template").GetProperty("enum").EnumerateArray()
                    .Select(e => e.GetString()).ToArray();
                Assert.Contains(template, enumValues);
            }
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ModelAuditReportsAreaOpeningAsOpeningAndKeepsCountChecks()
    {
        string root = Path.Combine(Path.GetTempPath(), $"ModelAuditOpenings_{Guid.NewGuid():N}");
        try
        {
            var sdk = new CsiPluginBuilderTools(new FakeEtabsAdapter(), CsiProductSpec.Etabs);
            string scaf = sdk.ScaffoldNativePlugin("AuditOpeningCheck", root, includeStandaloneLauncher: false, template: "model-audit");
            Assert.Equal("ok", JsonNode.Parse(scaf)!["status"]?.ToString());

            string project = Path.Combine(root, "AuditOpeningCheck.csproj");
            string buildJson = sdk.BuildAndVerifyPlugin(project, "Release", _syntheticApi.EtabsDllPath);
            var bd = JsonNode.Parse(buildJson)!;
            Assert.Equal("ok", bd["status"]?.ToString());
            Assert.True(bd["data"]!["ready_for_csi_tools_menu"]!.GetValue<bool>(), buildJson);
            string builtDll = bd["data"]!["plugin_dll_path"]!.ToString();

            bool openingModifiersQueried = false;
            var rows = SyntheticCsiApiFixture.ExecuteCompiledReviewRead(
                builtDll, _syntheticApi.EtabsDllPath, "AuditOpeningCheck", "ETABSv1",
                (iface, method, args) => (iface, method) switch
                {
                    ("cSapModel", "GetVersion") => Set(args, (0, "24.0.0"), (1, 24.0)),
                    ("cSapModel", "GetModelFilename") => @"C:\scratch\SlabOpening.mcp-copy.edb",
                    ("cSapModel", "GetPresentUnits") => 6,
                    ("cSapModel", "GetModelIsLocked") => false,
                    ("cPointObj", "Count") => 8,
                    ("cFrameObj", "Count") => 1,
                    ("cAreaObj", "Count") => 4,
                    ("cLoadCases", "Count") => 1,
                    ("cStory", "GetNameList") => Set(args, (0, 1), (1, new[] { "Story1" })),
                    ("cFrameObj", "GetNameList") => Set(args, (0, 1), (1, new[] { "F1" })),
                    ("cFrameObj", "GetLabelFromName") => Set(args, (1, "B1"), (2, "Story1")),
                    ("cFrameObj", "GetSection") => Set(args, (1, "B300x500"), (2, "")),
                    ("cFrameObj", "GetModifiers") => Set(args, (1, new double[] { 1, 1, 1, 1, 0.35, 0.35, 1, 1 })),
                    ("cPropFrame", "GetModifiers") => Set(args, (1, new double[] { 1, 1, 1, 1, 1, 1, 1, 1 })),
                    ("cAreaObj", "GetNameList") => Set(args, (0, 4), (1, new[] { "A1", "A2", "A3", "A4" })),
                    ("cAreaObj", "GetLabelFromName") => Set(args, (1, "F" + args[0]), (2, "Story1")),
                    ("cAreaObj", "GetOpening") => (string)args[0]! switch
                    {
                        "A1" => Set(args, (1, false)),
                        "A2" => Set(args, (1, true)),
                        "A3" => Set(args, (1, false)),
                        "A4" => 1,
                        _ => 1
                    },
                    ("cAreaObj", "GetProperty") => (string)args[0]! switch
                    {
                        "A1" => Set(args, (1, "S150")),
                        "A2" => Set(args, (1, "None")),
                        "A3" => Set(args, (1, "None")),
                        _ => 1
                    },
                    ("cAreaObj", "GetModifiers") => (string)args[0]! switch
                    {
                        "A2" => MarkQueried(ref openingModifiersQueried),
                        _ => Set(args, (1, new double[] { 1, 1, 1, 1, 1, 1, 1, 1, 1, 1 }))
                    },
                    ("cPropArea", "GetModifiers") => Set(args, (1, new double[] { 1, 1, 1, 1, 1, 1, 1, 1, 1, 1 })),
                    _ => throw new NotSupportedException($"Unexpected CSI call: {iface}.{method}")
                });

            var openingRow = Assert.Single(rows, r => r.Group == "Assignments" && r.Key == "Area A2");
            Assert.Equal("Opening", openingRow.State);
            Assert.DoesNotContain("Missing", openingRow.State, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Opening", openingRow.Detail, StringComparison.OrdinalIgnoreCase);
            Assert.False(openingModifiersQueried);
            Assert.DoesNotContain(rows, r => r.Group == "Modifiers" && r.Key == "Area A2");

            var slabRow = Assert.Single(rows, r => r.Group == "Assignments" && r.Key == "Area A1");
            Assert.Equal("Observed", slabRow.State);
            Assert.Contains("S150", slabRow.Detail);

            var missingRow = Assert.Single(rows, r => r.Group == "Assignments" && r.Key == "Area A3");
            Assert.Equal("Missing", missingRow.State);

            var errRow = Assert.Single(rows, r => r.Group == "Assignments" && r.Key == "Area A4");
            Assert.Equal("Unavailable", errRow.State);

            // Count checks remain enforced (AreaObj.Count != AreaObj.GetNameList.Length must throw)
            Assert.Throws<InvalidDataException>(() => SyntheticCsiApiFixture.ExecuteCompiledReviewRead(
                builtDll, _syntheticApi.EtabsDllPath, "AuditOpeningCheck", "ETABSv1",
                (iface, method, args) => (iface, method) switch
                {
                    ("cSapModel", "GetVersion") => Set(args, (0, "24.0.0"), (1, 24.0)),
                    ("cSapModel", "GetModelFilename") => @"C:\scratch\Mismatch.mcp-copy.edb",
                    ("cSapModel", "GetPresentUnits") => 6,
                    ("cSapModel", "GetModelIsLocked") => false,
                    ("cPointObj", "Count") => 4,
                    ("cFrameObj", "Count") => 0,
                    ("cAreaObj", "Count") => 2, // disagrees with 1 area returned below
                    ("cLoadCases", "Count") => 0,
                    ("cStory", "GetNameList") => Set(args, (0, 1), (1, new[] { "Story1" })),
                    ("cFrameObj", "GetNameList") => Set(args, (0, 0), (1, Array.Empty<string>())),
                    ("cAreaObj", "GetNameList") => Set(args, (0, 1), (1, new[] { "A1" })),
                    _ => throw new NotSupportedException($"Unexpected CSI call: {iface}.{method}")
                }));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static int Set(object?[] args, params (int Index, object? Value)[] values)
    {
        foreach (var (index, value) in values) args[index] = value;
        return 0;
    }

    private static int MarkQueried(ref bool queried)
    {
        queried = true;
        return 1;
    }

    [Fact]
    public void MinimumDotnetSdkForGetResultOutputFileIsDocumentedInDevGuide()
    {
        var sdk = new CsiPluginBuilderTools(new FakeEtabsAdapter(), CsiProductSpec.Etabs);
        string guide = sdk.GetPluginDevGuide();
        Assert.Contains("8.0.300", guide, StringComparison.Ordinal);
        Assert.Contains("-getResultOutputFile", guide, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("7.0.400", false)]
    [InlineData("8.0.100", false)]
    [InlineData("8.0.204", false)]
    [InlineData("", false)]
    [InlineData("not-a-version", false)]
    [InlineData("8.0.300", true)]
    [InlineData("8.0.422", true)]
    [InlineData("9.0.100", true)]
    [InlineData("10.0.405", true)]
    [InlineData("10.0.100-preview.1", true)]
    public void TryValidateBuildSdkVersionEnforces80300Minimum(string version, bool expected)
    {
        bool ok = CsiPluginBuilderTools.TryValidateBuildSdkVersion(version, out string? error);
        Assert.Equal(expected, ok);
        if (!expected)
        {
            Assert.NotNull(error);
            Assert.Contains("8.0.300", error!, StringComparison.Ordinal);
            Assert.Contains("-getResultOutputFile", error!, StringComparison.Ordinal);
        }
        else
        {
            Assert.Null(error);
        }
    }

    [Fact]
    public void BuildAndVerifyPluginFailsEarlyWhenSdkVersionIsUnavailableOrTooOld()
    {
        string root = Path.Combine(Path.GetTempPath(), $"SdkGateOld_{Guid.NewGuid():N}");
        try
        {
            var sdk = new CsiPluginBuilderTools(new FakeEtabsAdapter(), CsiProductSpec.Etabs);
            Assert.Equal("ok", JsonNode.Parse(sdk.ScaffoldNativePlugin("OldSdkCheck", root, uiFramework: "Headless", includeStandaloneLauncher: false))!["status"]?.ToString());
            // Force dotnet --version in this temp project directory to require an unsupported pre-8.0.300 SDK.
            File.WriteAllText(Path.Combine(root, "global.json"), """{"sdk":{"version":"8.0.100","rollForward":"disable"}}""");
            string project = Path.Combine(root, "OldSdkCheck.csproj");
            string result = sdk.BuildAndVerifyPlugin(project, "Release", _syntheticApi.EtabsDllPath);
            var doc = JsonNode.Parse(result)!;
            Assert.Equal("error", doc["status"]?.ToString());
            string err = doc["error"]!.ToString();
            Assert.Contains("8.0.300", err, StringComparison.Ordinal);
            Assert.Contains("-getResultOutputFile", err, StringComparison.Ordinal);
            // Verify dotnet build never ran (no bin directory produced).
            Assert.False(Directory.Exists(Path.Combine(root, "bin")));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void SummaryTemplate_ExecutesReadOnlySnapshot_AndStandaloneLauncherCompiles()
    {
        string root = Path.Combine(Path.GetTempPath(), $"SummaryAndLauncher_{Guid.NewGuid():N}");
        try
        {
            var sdk = new CsiPluginBuilderTools(new FakeEtabsAdapter(), CsiProductSpec.Etabs);
            string scaf = sdk.ScaffoldNativePlugin("SummaryCheck", root, uiFramework: "NativeWpf", includeStandaloneLauncher: true, template: "summary");
            Assert.Equal("ok", JsonNode.Parse(scaf)!["status"]?.ToString());

            string project = Path.Combine(root, "SummaryCheck.csproj");
            string buildJson = sdk.BuildAndVerifyPlugin(project, "Release", _syntheticApi.EtabsDllPath);
            var bd = JsonNode.Parse(buildJson)!;
            Assert.Equal("ok", bd["status"]?.ToString());
            Assert.True(bd["data"]!["ready_for_csi_tools_menu"]!.GetValue<bool>(), buildJson);
            string builtDll = bd["data"]!["plugin_dll_path"]!.ToString();

            // Verify standalone launcher compiles against the updated NativeWpf MainWindow
            string launcherCsproj = Path.Combine(root, "Launcher", "SummaryCheck.Launcher.csproj");
            Assert.True(File.Exists(launcherCsproj));
            var (launcherExit, launcherOut) = RunCleanDotnet(
                $"build \"{launcherCsproj}\" -c Release \"-p:CsiApiDllPath={_syntheticApi.EtabsDllPath}\" --nologo",
                Path.GetDirectoryName(launcherCsproj)!);
            Assert.True(launcherExit == 0, $"Standalone launcher build failed (exit {launcherExit}):\n{launcherOut}");

            // Execute compiled summary Review.Read on synthetic CSI data
            var rows = SyntheticCsiApiFixture.ExecuteCompiledReviewRead(
                builtDll, _syntheticApi.EtabsDllPath, "SummaryCheck", "ETABSv1",
                (iface, method, args) => (iface, method) switch
                {
                    ("cSapModel", "GetVersion") => Set(args, (0, "24.0.0"), (1, 24.0)),
                    ("cSapModel", "GetModelFilename") => @"C:\scratch\SummaryTest.mcp-copy.edb",
                    ("cSapModel", "GetPresentUnits") => 6,
                    ("cSapModel", "GetModelIsLocked") => true,
                    ("cPointObj", "Count") => 16,
                    ("cFrameObj", "Count") => 24,
                    ("cAreaObj", "Count") => 6,
                    ("cLoadCases", "Count") => 4,
                    _ => throw new NotSupportedException($"Unexpected CSI call in summary template: {iface}.{method}")
                });

            Assert.Contains(rows, r => r.Group == "Inventory" && r.Key == "Points / Joints" && r.Detail == "16" && r.State == "Observed");
            Assert.Contains(rows, r => r.Group == "Inventory" && r.Key == "Frames" && r.Detail == "24" && r.State == "Observed");
            Assert.Contains(rows, r => r.Group == "Inventory" && r.Key == "Areas / Slabs" && r.Detail == "6" && r.State == "Observed");
            Assert.Contains(rows, r => r.Group == "Inventory" && r.Key == "Load Cases" && r.Detail == "4" && r.State == "Observed");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void NativeWpfTemplates_EnforceOwnerVerificationNoTaskRunNoThirdPartyUiAndPreviewDisclaimer()
    {
        string root = Path.Combine(Path.GetTempPath(), $"NativeWpfRules_{Guid.NewGuid():N}");
        try
        {
            var etabsSdk = new CsiPluginBuilderTools(new FakeEtabsAdapter(), CsiProductSpec.Etabs);
            foreach (string template in new[] { "summary", "model-audit", "results", "dashboard", "report", "loads", "modification", "design", "optimization" })
            {
                string dir = Path.Combine(root, template);
                string scaf = etabsSdk.ScaffoldNativePlugin("GuiRuleCheck", dir, uiFramework: "NativeWpf", includeStandaloneLauncher: false, template: template);
                Assert.Equal("ok", JsonNode.Parse(scaf)!["status"]?.ToString());

                string cPlugin = File.ReadAllText(Path.Combine(dir, "cPlugin.cs"));
                Assert.Contains("TryAttachVerifiedOwner", cPlugin);
                Assert.Contains("TryEnableModelessKeyboardInterop", cPlugin);
                Assert.Contains("EnableModelessKeyboardInterop", cPlugin);
                Assert.Contains("IsWindow(", cPlugin);
                Assert.Contains("IsWindowVisible(", cPlugin);
                Assert.Contains("GetWindowThreadProcessId(", cPlugin);
                Assert.Contains("Interlocked.Exchange", cPlugin);

                string window = File.ReadAllText(Path.Combine(dir, "MainWindow.cs"));
                string review = File.ReadAllText(Path.Combine(dir, "Review.cs"));
                string capture = File.ReadAllText(Path.Combine(dir, "Capture.cs"));
                string xaml = File.ReadAllText(Path.Combine(dir, "Review.xaml"));
                string combined = window + "\n" + review + "\n" + capture + "\n" + xaml;

                Assert.Contains("XamlReader.Load", window);
                Assert.Contains("Preview only: no changes to the model", window);
                Assert.DoesNotContain("Task.Run(", combined);
                Assert.DoesNotContain("DependencyProperty.Register", combined);
                Assert.DoesNotContain("Application.Current", combined);
                Assert.DoesNotContain("pack://", combined);
                Assert.DoesNotContain("Wpf.Ui", combined);
            }
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [WindowsFact]
    public void AllTemplates_LoadOnStaThreadWithFakeData_ZeroXamlOrBindingErrors()
    {
        string repoRoot = FindRepoRoot();
        string repeatCsproj = Path.Combine(repoRoot, "qa", "native-wpf-reload", "Repeat", "Repeat.csproj");
        Assert.True(File.Exists(repeatCsproj), $"Missing STA WPF harness at '{repeatCsproj}'.");

        string root = Path.Combine(Path.GetTempPath(), $"StaWpfAllTemplates_{Guid.NewGuid():N}");
        try
        {
            var etabsSdk = new CsiPluginBuilderTools(new FakeEtabsAdapter(), CsiProductSpec.Etabs);
            var safeSdk = new CsiPluginBuilderTools(new FakeEtabsAdapter(), CsiProductSpec.Safe);

            var templates = new (CsiPluginBuilderTools Sdk, string ApiDll, string Template, string Name)[]
            {
                (etabsSdk, _syntheticApi.EtabsDllPath, "summary",            "StaEtabsSummary"),
                (etabsSdk, _syntheticApi.EtabsDllPath, "model-audit",        "StaEtabsModelAudit"),
                (etabsSdk, _syntheticApi.EtabsDllPath, "results",            "StaEtabsResults"),
                (etabsSdk, _syntheticApi.EtabsDllPath, "dashboard",          "StaEtabsDashboard"),
                (etabsSdk, _syntheticApi.EtabsDllPath, "report",             "StaEtabsReport"),
                (etabsSdk, _syntheticApi.EtabsDllPath, "loads",              "StaEtabsLoads"),
                (etabsSdk, _syntheticApi.EtabsDllPath, "modification",       "StaEtabsModification"),
                (etabsSdk, _syntheticApi.EtabsDllPath, "design",             "StaEtabsDesign"),
                (etabsSdk, _syntheticApi.EtabsDllPath, "optimization",       "StaEtabsOptimization"),
                (safeSdk,  _syntheticApi.SafeDllPath,  "foundation-results", "StaSafeFoundation")
            };

            var argPairs = new List<string>();
            foreach (var (sdk, apiDll, template, name) in templates)
            {
                string dir = Path.Combine(root, name);
                string scaf = sdk.ScaffoldNativePlugin(name, dir, uiFramework: "NativeWpf", includeStandaloneLauncher: false, template: template);
                Assert.Equal("ok", JsonNode.Parse(scaf)!["status"]?.ToString());

                string csproj = Path.Combine(dir, $"{name}.csproj");
                string build = sdk.BuildAndVerifyPlugin(csproj, "Release", apiDll);
                var bd = JsonNode.Parse(build)!;
                Assert.True(bd["status"]?.ToString() == "ok", $"Template '{template}' build failed: {build}");
                Assert.True(bd["data"]!["ready_for_csi_tools_menu"]!.GetValue<bool>(), $"Template '{template}' failed contract verification: {build}");
                string dll = bd["data"]!["plugin_dll_path"]!.ToString();
                argPairs.Add($"\"{dll}\"");
                argPairs.Add($"\"{apiDll}\"");
            }

            string repeatOut = Path.Combine(root, "repeat-bin");
            var (buildRc, buildOut) = RunCleanDotnet(
                $"build \"{repeatCsproj}\" -c Release -o \"{repeatOut}\" --nologo",
                Path.GetDirectoryName(repeatCsproj)!);
            Assert.True(buildRc == 0, $"STA WPF harness build failed (exit {buildRc}):\n{buildOut}");

            string repeatDll = Path.Combine(repeatOut, "Repeat.dll");
            Assert.True(File.Exists(repeatDll), $"Expected STA WPF harness assembly at '{repeatDll}'.");

            var psi = new ProcessStartInfo("dotnet", $"--roll-forward Major \"{repeatDll}\" {string.Join(" ", argPairs)}")
            {
                WorkingDirectory = repeatOut,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (string key in new[] { "DOTNET_ROOT", "DOTNET_ROOT(x86)", "DOTNET_HOST_PATH", "DOTNET_MULTILEVEL_LOOKUP" })
                psi.Environment.Remove(key);
            using var proc = Process.Start(psi)!;
            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();
            bool exited = proc.WaitForExit(180_000);
            if (!exited)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                Assert.Fail("STA WPF harness timed out.");
            }
            string output = stdoutTask.GetAwaiter().GetResult() + "\n" + stderrTask.GetAwaiter().GetResult();
            Assert.True(proc.ExitCode == 0, $"STA WPF harness failed (exit {proc.ExitCode}):\n{output}");
            Assert.Contains("WPF BINDING TRACE: 0 errors, 0 warnings.", output, StringComparison.Ordinal);
            foreach (var (_, _, _, name) in templates)
                Assert.Contains($"{name} cycle 3 PASS", output, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "OptiStruct.ETABS.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate OptiStruct.ETABS.sln from test output directory.");
    }

    private static (int ExitCode, string Output) RunCleanDotnet(string args, string workingDir)
    {
        var psi = new ProcessStartInfo("dotnet", args)
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string key in new[]
        {
            "MSBuildSDKsPath", "MSBUILD_EXE_PATH", "MSBuildExtensionsPath",
            "MSBuildExtensionsPath32", "DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR",
            "DOTNET_MSBUILD_SDK_RESOLVER_SDKS_VER"
        }) psi.Environment.Remove(key);

        using var proc = Process.Start(psi)!;
        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();
        proc.WaitForExit(180_000);
        return (proc.ExitCode, stdoutTask.GetAwaiter().GetResult() + "\n" + stderrTask.GetAwaiter().GetResult());
    }
}
