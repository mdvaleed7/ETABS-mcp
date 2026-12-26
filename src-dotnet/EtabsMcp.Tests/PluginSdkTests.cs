using System.Text.Json;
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
        var fake = new FakeEtabsAdapter { IsConnected = false };
        Func<string, string?> handle = product == "safe"
            ? new SafeMcpStdioServer(new SafeToolHandlers(fake, autoAttach: false)).HandleMessage
            : new McpStdioServer(new EtabsToolHandlers(fake, autoAttach: false)).HandleMessage;
        string Send(string tool, object arguments) => handle(JsonSerializer.Serialize(new
        { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name = product + "_" + tool, arguments } }))!;
        Assert.Contains("-32602", Send("inspect_oapi_dll", new { library = "unsupported" }));
        Assert.Contains("-32602", Send("inspect_oapi_dll", new { unexpected = true }));
        Assert.Contains("-32602", Send("scaffold_native_plugin", new { template = "unknown", plugin_name = "P", output_dir = "unused" }));
        Assert.Contains("Automatic attachment disabled", Send("inspect_table_schema", new { table_key = "X" }));
        Assert.False(fake.IsConnected);
    }

    [Theory]
    [InlineData("column reactions", "JointReact")]
    [InlineData("base reactions", "BaseReact")]
    [InlineData("storey drift", "StoryDrifts")]
    [InlineData("current model inside a native plugin", "Main")]
    [InlineData("create a design strip", "GetAllTables")]
    public void SearchRanksOnlyKnownMetadata(string query, string expected)
    {
        var names = new[] { "BaseReact", "GetAllFieldsInTable", "GetAllTables", "GetModelFilename", "JointReact", "Main", "StoryDrifts" };
        var symbols = names.Select(n => new CsiPluginBuilderTools.Symbol(n == "Main" ? "A.cPluginContract" : "A.Results", "method", n, n)).ToArray();
        var index = new CsiPluginBuilderTools.ApiIndex("A", null, null, "", "", [], null, symbols);
        var hits = CsiPluginBuilderTools.Search(index, query).ToArray();
        Assert.Equal(expected, hits[0].Name);
        Assert.All(hits, h => Assert.Contains(h, symbols));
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

    [Theory]
    [InlineData("loads", "generates no loads")]
    [InlineData("modification", "writes no changes")]
    [InlineData("design", "performs no design checks")]
    [InlineData("optimization", "performs no optimization")]
    public void StubTemplatesAreRelabeledAsReadOnlyInventoryStartersAndExplainBuildGate(string template, string expectedPhrase)
    {
        string root = Path.Combine(Path.GetTempPath(), $"StubTemplate_{template}_{Guid.NewGuid():N}");
        try
        {
            var sdk = new CsiPluginBuilderTools(new FakeEtabsAdapter(), CsiProductSpec.Etabs);
            string json = sdk.ScaffoldNativePlugin("StubCheckPlugin", root, includeStandaloneLauncher: false, template: template);
            var doc = JsonNode.Parse(json)!;
            Assert.Equal("ok", doc["status"]?.ToString());
            var data = doc["data"]!;
            Assert.Equal("read_only_inventory_stub", data["template_kind"]?.ToString());
            Assert.True(data["is_read_only_inventory_stub"]!.GetValue<bool>());
            Assert.Contains("Read-only", data["template_scope"]!.ToString());

            var gate = data["build_gate"]!;
            Assert.True(gate["requires_server_restart"]!.GetValue<bool>());
            Assert.False(gate["included_in_default_installers"]!.GetValue<bool>());
            Assert.Contains("--plugin-workspace", gate["required_startup_flags"]!.ToJsonString());
            Assert.Contains("--trusted-plugin-project", gate["required_startup_flags"]!.ToJsonString());
            Assert.Contains("8.0.300+", gate["minimum_dotnet_sdk"]!.ToString());
            Assert.Contains("--trusted-plugin-project", data["next_steps"]!.ToJsonString());

            string reviewCs = File.ReadAllText(Path.Combine(root, "Review.cs"));
            Assert.Contains("Read-only model inventory starter", reviewCs);
            Assert.Contains(expectedPhrase, reviewCs);
            Assert.DoesNotContain("Load generation preview", reviewCs);
            Assert.DoesNotContain("Model modification preview", reviewCs);
            Assert.DoesNotContain("Structural design inputs", reviewCs);
            Assert.DoesNotContain("Optimization study", reviewCs);

            string captureCs = File.ReadAllText(Path.Combine(root, "Capture.cs"));
            Assert.Contains("\"Inventory\"", captureCs);
            Assert.Contains("Stub scope", captureCs);

            string buildJson = sdk.BuildAndVerifyPlugin(Path.Combine(root, "StubCheckPlugin.csproj"), "Release", _syntheticApi.EtabsDllPath);
            PluginBuilderTests.AssertContractBuild(buildJson, expectReadyForNative: true, expectWpfUi: false);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void SyntheticContract_Builds_Verifies_And_Runs_ModelAudit_With_SlabOpenings()
    {
        string root = Path.Combine(Path.GetTempPath(), $"ModelAuditOpenings_{Guid.NewGuid():N}");
        try
        {
            var sdk = new CsiPluginBuilderTools(new FakeEtabsAdapter(), CsiProductSpec.Etabs);
            string scaf = sdk.ScaffoldNativePlugin("AuditOpeningPlugin", root, includeStandaloneLauncher: false, template: "model-audit");
            Assert.Equal("ok", JsonNode.Parse(scaf)!["status"]?.ToString());

            string project = Path.Combine(root, "AuditOpeningPlugin.csproj");
            string buildJson = sdk.BuildAndVerifyPlugin(project, "Release", _syntheticApi.EtabsDllPath);
            PluginBuilderTests.AssertContractBuild(buildJson, expectReadyForNative: true, expectWpfUi: false);
            string builtDll = JsonNode.Parse(buildJson)!["data"]!["plugin_dll_path"]!.ToString();

            bool openingModifiersQueried = false;
            var rows = SyntheticCsiApiFixture.ExecuteCompiledReviewRead(
                builtDll,
                _syntheticApi.EtabsDllPath,
                "AuditOpeningPlugin",
                "ETABSv1",
                (iface, method, args) => (iface, method) switch
                {
                    ("cSapModel", "GetVersion") => Set(args, (0, "24.0.0"), (1, 24.0)),
                    ("cSapModel", "GetModelFilename") => @"C:\scratch\SlabWithOpening.mcp-copy.edb",
                    ("cSapModel", "GetPresentUnits") => 6, // kN_m_C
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
                        "A2" => Set(args, (1, true)),  // Slab opening!
                        "A3" => Set(args, (1, false)), // Unassigned real area
                        "A4" => 1,                     // Opening query failed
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
                        "A2" => MarkOpeningModifiersQueried(ref openingModifiersQueried),
                        _ => Set(args, (1, new double[] { 1, 1, 1, 1, 1, 1, 1, 1, 1, 1 }))
                    },
                    ("cPropArea", "GetModifiers") => Set(args, (1, new double[] { 1, 1, 1, 1, 1, 1, 1, 1, 1, 1 })),
                    _ => throw new NotSupportedException($"Unexpected CSI call: {iface}.{method}")
                });

            // Slab opening A2 must be reported as Observed opening, never Missing, and never queried for modifiers!
            var openingRow = Assert.Single(rows, r => r.Group == "Assignments" && r.Key == "Area A2");
            Assert.Equal("Observed", openingRow.State);
            Assert.Contains("Opening (no section property expected)", openingRow.Detail);
            Assert.False(openingModifiersQueried);
            Assert.DoesNotContain(rows, r => r.Group == "Modifiers" && r.Key == "Area A2");

            // Normal slab A1 is Observed with S150
            var slabRow = Assert.Single(rows, r => r.Group == "Assignments" && r.Key == "Area A1");
            Assert.Equal("Observed", slabRow.State);
            Assert.Contains("S150", slabRow.Detail);

            // Real non-opening area A3 with "None" property is still caught as Missing
            var missingRow = Assert.Single(rows, r => r.Group == "Assignments" && r.Key == "Area A3");
            Assert.Equal("Missing", missingRow.State);

            // Area A4 where GetOpening returned an error is reported honestly as Unavailable
            var errRow = Assert.Single(rows, r => r.Group == "Assignments" && r.Key == "Area A4");
            Assert.Equal("Unavailable", errRow.State);
            Assert.Contains("Opening check failed", errRow.Detail);

            // Frame F1 modifiers remain flagged for review
            var frameMod = Assert.Single(rows, r => r.Group == "Modifiers" && r.Key == "Frame F1");
            Assert.Equal("Review", frameMod.State);
            Assert.Contains("I22=0.35", frameMod.Detail);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void SyntheticContract_Builds_Verifies_And_Runs_FoundationResults_With_Openings()
    {
        string root = Path.Combine(Path.GetTempPath(), $"FoundationResultsBuild_{Guid.NewGuid():N}");
        try
        {
            var sdk = new CsiPluginBuilderTools(new FakeEtabsAdapter(), CsiProductSpec.Safe);
            string scaf = sdk.ScaffoldNativePlugin("SafeFoundationPlugin", root, includeStandaloneLauncher: false, template: "foundation-results");
            Assert.Equal("ok", JsonNode.Parse(scaf)!["status"]?.ToString());

            string project = Path.Combine(root, "SafeFoundationPlugin.csproj");
            string buildJson = sdk.BuildAndVerifyPlugin(project, "Release", _syntheticApi.SafeDllPath);
            PluginBuilderTests.AssertContractBuild(buildJson, expectReadyForNative: true, expectWpfUi: false);
            string builtDll = JsonNode.Parse(buildJson)!["data"]!["plugin_dll_path"]!.ToString();

            var rows = SyntheticCsiApiFixture.ExecuteCompiledReviewRead(
                builtDll,
                _syntheticApi.SafeDllPath,
                "SafeFoundationPlugin",
                "SAFEv1",
                (iface, method, args) => (iface, method) switch
                {
                    ("cSapModel", "GetVersion") => Set(args, (0, "22.7.0"), (1, 22.7)),
                    ("cSapModel", "GetModelFilename") => @"C:\scratch\MatWithOpening.mcp-copy.fdb",
                    ("cSapModel", "GetPresentUnits") => 6,
                    ("cSapModel", "GetModelIsLocked") => false,
                    ("cPointObj", "Count") => 4,
                    ("cFrameObj", "Count") => 0,
                    ("cAreaObj", "Count") => 2,
                    ("cLoadCases", "Count") => 1,
                    ("cAreaObj", "GetNameList") => Set(args, (0, 2), (1, new[] { "M1", "O1" })),
                    ("cAreaObj", "GetPoints") => Set(args, (1, 4), (2, new[] { "1", "2", "3", "4" })),
                    ("cAreaObj", "GetOpening") => Set(args, (1, (string)args[0]! == "O1")),
                    ("cAreaObj", "GetProperty") => Set(args, (1, "MAT400")),
                    ("cPointObj", "GetCoordCartesian") => Set(args, (1, 0.0), (2, 0.0), (3, 0.0)),
                    ("cRespCombo", "GetNameList") => Set(args, (0, 1), (1, new[] { "SLS1" })),
                    ("cAnalyze", "GetCaseStatus") => Set(args, (0, 1), (1, new[] { "DEAD" }), (2, new[] { 1 })),
                    _ => throw new NotSupportedException($"Unexpected SAFE call: {iface}.{method}")
                });

            var matRow = Assert.Single(rows, r => r.Group == "Geometry" && r.Key == "M1");
            Assert.Equal("Observed", matRow.State);
            Assert.Contains("MAT400", matRow.Detail);

            var openRow = Assert.Single(rows, r => r.Group == "Geometry" && r.Key == "O1");
            Assert.Equal("Observed", openRow.State);
            Assert.Contains("Opening (no slab property expected)", openRow.Detail);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void SyntheticContract_ExactOutputAndInstalledContractAreRequiredEvenWhenOldDllExists()
    {
        // Runs offline on every machine/CI — never silently returns early!
        var sdk = new CsiPluginBuilderTools(new FakeEtabsAdapter(), CsiProductSpec.Etabs);
        VerifyExactOutputAndContractRejection(sdk, _syntheticApi.EtabsDllPath, checkUnavailableVersion: false);
    }

    [CsiInstalledFact("ETABS")]
    public void InstalledEtabsDll_ExactOutputAndInstalledContractAreRequiredEvenWhenOldDllExists()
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
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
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

    private static int Set(object?[] args, params (int Index, object? Value)[] values)
    {
        foreach (var (index, value) in values) args[index] = value;
        return 0;
    }

    private static int MarkOpeningModifiersQueried(ref bool queried)
    {
        queried = true;
        return 1;
    }
}
