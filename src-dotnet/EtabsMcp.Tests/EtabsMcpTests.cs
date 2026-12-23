using System.Text.Json;
using EtabsMcp.Server;
using Xunit;

namespace EtabsMcp.Tests;

internal sealed class FakeEtabsAdapter : IEtabsAdapter
{
    public bool IsConnected { get; set; } = true;
    public bool ModelLocked { get; set; }
    public string ModelFile {get;set;} = "Sample.edb";
    public string PresentUnits {get;set;} = "kN_m_C";
    public bool DetachCalled { get; private set; }
    public int AttachCalls {get; private set;}
    public bool ApplicationExitCalled { get; private set; }
    public string VersionString { get; set; } = "24.0.0";
    public int MajorVersion { get; set; } = 24;
    public Dictionary<string, double[]> AppliedFrameMods { get; } = new();
    public Dictionary<string, double[]> AppliedAreaMods { get; } = new();
    public List<(string Kind, string Name, bool Selected)> SelectionCalls { get; } = new();
    public List<(string Path, string Method, object?[] Args)> ComCalls { get; } = new();
    public Dictionary<string, Func<object?[], object?>> ComHandlers { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> SupportedMethods { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        "GridSys.SetGridSysCartesian_1"
    };

    public string[] Stories { get; set; } = { "L1", "L2" };
    public string[] Frames { get; set; } = { "B1", "B2" };
    public string[] Areas { get; set; } = { "W1", "S1" };
    public string[] Cases { get; set; } = { "EQX" };
    public string[] Combos { get; set; } = { "EQY" };
    public Dictionary<string, bool> CaseSelected { get; } = new() { ["EQX"] = false };
    public Dictionary<string, bool> ComboSelected { get; } = new() { ["EQY"] = true };
    public Func<string, bool, int>? OnSetCaseSelected { get; set; }
    public Func<StoryDriftTableResult>? OnGetDrifts { get; set; }

    public bool AttachToRunning(out string message) { AttachCalls++; message = $"Attached to ETABS {VersionString}"; return IsConnected; }
    public bool ConnectOrLaunch(bool attachToExisting, string? preferredVersion, string? programPath, out string message)
    {
        if (!string.IsNullOrWhiteSpace(preferredVersion) && int.TryParse(preferredVersion.TrimStart('v', 'V'), out int v))
        {
            MajorVersion = v;
            VersionString = $"{v}.1.0";
        }
        IsConnected = true;
        message = $"Connected to ETABS {VersionString}";
        return true;
    }

    public void Detach() { DetachCalled = true; IsConnected = false; }
    public void Dispose() => Detach();

    public IReadOnlyList<InstalledEtabsInfo> DiscoverInstalledVersions() => new[]
    {
        new InstalledEtabsInfo(24, @"C:\Program Files\Computers and Structures\ETABS 24\ETABS.exe"),
        new InstalledEtabsInfo(23, @"C:\Program Files\Computers and Structures\ETABS 23\ETABS.exe"),
        new InstalledEtabsInfo(22, @"C:\Program Files\Computers and Structures\ETABS 22\ETABS.exe"),
    };

    public EtabsStatus GetStatus() => new(
        IsConnected, ModelFile, ModelLocked, VersionString, MajorVersion,
        "AttachedToExisting", PresentUnits, DiscoverInstalledVersions());

    public IReadOnlyList<string> GetStoryNames() => Stories;
    public IReadOnlyList<string> GetFrameNames(string? groupName = null) => Frames;
    public IReadOnlyList<string> GetAreaNames(string? groupName = null) => Areas;

    public int SetFrameModifiers(string name, double[] modifiers8)
    {
        if (modifiers8.Length != 8) throw new ArgumentException("Expected 8 frame modifiers");
        AppliedFrameMods[name] = (double[])modifiers8.Clone();
        return 0;
    }

    public int SetAreaModifiers(string name, double[] modifiers10)
    {
        if (modifiers10.Length != 10) throw new ArgumentException("Expected 10 area modifiers");
        AppliedAreaMods[name] = (double[])modifiers10.Clone();
        return 0;
    }

    public IReadOnlyList<string> GetLoadCaseNames() => Cases;
    public IReadOnlyList<string> GetLoadComboNames() => Combos;

    public (bool Selected, int ReturnCode) GetCaseSelectedForOutput(string name) => (CaseSelected.GetValueOrDefault(name), 0);
    public (bool Selected, int ReturnCode) GetComboSelectedForOutput(string name) => (ComboSelected.GetValueOrDefault(name), 0);

    public int SetCaseSelectedForOutput(string name, bool selected)
    {
        SelectionCalls.Add(("Case", name, selected));
        if (OnSetCaseSelected is not null) return OnSetCaseSelected(name, selected);
        CaseSelected[name] = selected;
        return 0;
    }

    public int SetComboSelectedForOutput(string name, bool selected)
    {
        SelectionCalls.Add(("Combo", name, selected));
        ComboSelected[name] = selected;
        return 0;
    }

    public StoryDriftTableResult GetStoryDrifts()
    {
        if (OnGetDrifts is not null) return OnGetDrifts();
        return new StoryDriftTableResult(0, 5, new[]
        {
            new StoryDriftRow("L1", "EQX", "Max", 1, "X", 12.0 / 3000.0),
            new StoryDriftRow("L2", "EQX", "Min", 2, "X", -12.0003 / 3000.0),
            new StoryDriftRow("L1", "EQY", "Max", 1, "Y", 6.0 / 3000.0),
            new StoryDriftRow("L2", "EQY", "Max", 2, "Y", 0.0),
            new StoryDriftRow("L1", "OTHER", "", 0, "X", 0.1)
        });
    }

    public bool HasComMethod(string interfacePath, string methodName) =>
        SupportedMethods.Contains(string.IsNullOrEmpty(interfacePath) ? methodName : $"{interfacePath}.{methodName}");

    public object? InvokeCom(string interfacePath, string methodName, object?[] args, int[]? byRefIndices = null)
    {
        ComCalls.Add((interfacePath, methodName, args));
        string key = string.IsNullOrEmpty(interfacePath) ? methodName : $"{interfacePath}.{methodName}";
        if (ComHandlers.TryGetValue(key, out var fn)) return fn(args);
        return 0;
    }

    public object? InvokeRawApi(string interfacePath, string methodName, object?[] arguments)
    {
        ComEtabsAdapter.ValidateRawApiTarget(interfacePath, methodName);
        if (methodName.Equals("ApplicationExit", StringComparison.OrdinalIgnoreCase)) ApplicationExitCalled = true;
        return new object[] { interfacePath, methodName, arguments.Length };
    }
}

public class EtabsMcpTests
{
    [Fact]
    public void All_78_Tools_Are_Registered_With_Zero_Duplicates_And_Full_Python_Parity()
    {
        var server = new McpStdioServer(new EtabsToolHandlers(new FakeEtabsAdapter()));
        string? resp = server.HandleMessage("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");
        Assert.NotNull(resp);

        using var doc = JsonDocument.Parse(resp);
        var names = doc.RootElement.GetProperty("result").GetProperty("tools")
            .EnumerateArray().Select(t => t.GetProperty("name").GetString()!).ToList();

        Assert.Equal(78, names.Count);
        Assert.Equal(names.Count, names.Distinct().Count());

        // Spot-check every single module is represented
        string[] requiredTools =
        {
            "etabs_connect", "etabs_get_status", "etabs_get_model_context", "etabs_new_model", "etabs_open_model", "etabs_save_model", "etabs_close_model", "etabs_set_units",
            "etabs_add_point", "etabs_add_frame", "etabs_add_area", "etabs_get_all_points", "etabs_get_all_frames", "etabs_get_all_areas", "etabs_delete_object",
            "etabs_get_stories", "etabs_set_stories", "etabs_get_grid_systems", "etabs_set_grid_system",
            "etabs_define_material", "etabs_get_materials", "etabs_define_frame_section", "etabs_get_frame_sections", "etabs_define_area_section", "etabs_get_area_sections", "etabs_define_rebar",
            "etabs_assign_frame_section", "etabs_assign_frame_releases", "etabs_assign_area_section", "etabs_assign_diaphragm", "etabs_assign_pier_label", "etabs_assign_spandrel_label",
            "etabs_assign_frame_stiffness_modifiers", "etabs_assign_area_stiffness_modifiers", "etabs_apply_aci_stiffness_modifiers",
            "etabs_define_load_pattern", "etabs_get_load_patterns", "etabs_define_load_case", "etabs_define_load_combo", "etabs_assign_point_load", "etabs_assign_frame_load", "etabs_assign_area_load",
            "etabs_run_analysis", "etabs_get_analysis_status", "etabs_set_active_dof", "etabs_delete_results",
            "etabs_setup_results", "etabs_get_joint_displacements", "etabs_get_joint_reactions", "etabs_get_frame_forces", "etabs_get_base_reactions",
            "etabs_define_modal_case", "etabs_define_response_spectrum", "etabs_get_modal_results", "etabs_get_story_drifts", "etabs_get_story_forces", "etabs_set_is1893_seismic_params", "etabs_check_is1893_drift",
            "etabs_run_steel_design", "etabs_run_concrete_design", "etabs_get_design_results_summary", "etabs_set_design_code",
            "etabs_get_available_tables", "etabs_get_table_data", "etabs_set_table_data", "etabs_apply_table_edits",
            "etabs_select_objects", "etabs_get_selected", "etabs_define_group", "etabs_add_to_group",
            "etabs_call_api",
            "etabs_inspect_oapi_dll", "etabs_inspect_table_schema", "etabs_scaffold_native_plugin", "etabs_build_and_verify_plugin", "etabs_get_plugin_dev_guide",
            "etabs_wpfui_list_controls", "etabs_wpfui_get_snippet"
        };
        foreach (string expected in requiredTools)
            Assert.Contains(expected, names);
    }

    [Theory]
    [InlineData("22", 22)]
    [InlineData("23", 23)]
    [InlineData("24", 24)]
    public void Connect_Supports_ETABS_v22_v23_v24_Safely_And_Never_Calls_ApplicationExit(string requestedVer, int expectedMajor)
    {
        var fake = new FakeEtabsAdapter { IsConnected = false };
        var handlers = new EtabsToolHandlers(fake);

        string json = handlers.Connect(attachToExisting: false, launchIfNeeded: true, version: requestedVer);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("ok", doc.RootElement.GetProperty("status").GetString());
        Assert.Equal(expectedMajor, doc.RootElement.GetProperty("data").GetProperty("major_version").GetInt32());

        // CloseModel resets to blank without ever exiting ETABS
        Assert.Contains("\"status\":\"ok\"", handlers.CloseModel(saveFirst: false));
        fake.Dispose();
        Assert.True(fake.DetachCalled);
        Assert.False(fake.ApplicationExitCalled);
    }

    [Fact]
    public void FrameAndAreaModifiers_Use_Exact_Official_ETABS_Indices()
    {
        var fake = new FakeEtabsAdapter();
        var handlers = new EtabsToolHandlers(fake);

        string json = handlers.AssignFrameStiffnessModifiers(names: new[] { "B1" }, preset: "is16700_beam_uls", m3: 0.40);
        using (var doc = JsonDocument.Parse(json))
            Assert.Equal("ok", doc.RootElement.GetProperty("status").GetString());
        Assert.Equal(new[] { 1.00, 1.00, 1.00, 0.10, 0.35, 0.40, 1.00, 1.00 }, fake.AppliedFrameMods["B1"]);

        string areaJson = handlers.AssignAreaStiffnessModifiers(names: new[] { "W1" }, preset: "is16700_wall_sls");
        using (var doc = JsonDocument.Parse(areaJson))
            Assert.Equal("ok", doc.RootElement.GetProperty("status").GetString());
        Assert.Equal(new[] { 0.90, 0.90, 0.90, 0.90, 0.90, 0.90, 1.00, 1.00, 1.00, 1.00 }, fake.AppliedAreaMods["W1"]);

        // One-shot ACI convenience across beams + walls
        string aciJson = handlers.ApplyAciStiffnessModifiers(beamNames: new[] { "B2" }, wallNames: new[] { "W1" });
        Assert.Contains("\"status\":\"ok\"", aciJson);
        Assert.Equal(0.35, fake.AppliedFrameMods["B2"][5]);
        Assert.Equal(0.70, fake.AppliedAreaMods["W1"][0]);
    }

    [Fact]
    public void Geometry_Properties_Stories_Grids_And_Selection_Use_Verified_ETABSv1_Signatures()
    {
        var fake = new FakeEtabsAdapter();
        fake.ComHandlers["AreaObj.AddByCoord"] = args => { args[4] = "A10"; return 0; };
        fake.ComHandlers["DatabaseTables.GetAllTables"] = args =>
        {
            args[0] = 1; args[1] = new[] { "Story Forces" }; args[2] = new[] { "Story Forces" };
            args[3] = new[] { 1 }; args[4] = new[] { false };
            return 0;
        };
        fake.ComHandlers["DatabaseTables.GetTableForDisplayArray"] = args =>
        {
            args[4] = new[] { "Story", "VX" }; args[5] = 2; args[6] = new[] { "S2", "100", "S1", "250" };
            return 0;
        };
        fake.ComHandlers["Results.ModalParticipatingMassRatios"] = args =>
        {
            args[0] = 2; args[4] = new[] { 1.25, 0.40 };
            args[5] = new[] { 0.75, 0.20 }; args[6] = new[] { 0.01, 0.91 }; args[7] = new[] { 0.0, 0.0 };
            args[8] = new[] { 0.75, 0.95 }; args[9] = new[] { 0.01, 0.92 }; args[10] = new[] { 0.0, 0.0 };
            args[11] = new[] { 0.0, 0.0 }; args[12] = new[] { 0.0, 0.0 }; args[13] = new[] { 0.0, 0.0 };
            return 0;
        };
        // Simulate ETABS v24 omitting SetModalComb / SetDirComb
        fake.ComHandlers["LoadCases.ResponseSpectrum.SetModalComb"] = _ => throw new MissingMethodException();
        fake.ComHandlers["LoadCases.ResponseSpectrum.SetDirComb"] = _ => throw new MissingMethodException();

        var h = new EtabsToolHandlers(fake);

        Assert.Contains("\"A10\"", h.AddArea(new[] { 0.0, 4, 4, 0 }, new[] { 0.0, 0, 4, 4 }, new[] { 3.0, 3, 3, 3 }, "S150"));
        Assert.Contains("\"status\":\"ok\"", h.DeleteObject("Point", "P1"));
        Assert.Contains(fake.ComCalls, c => c.Path == "PointObj" && c.Method == "DeleteSpecialPoint");

        // Membrane eShellType MUST be 3 (not 5!)
        Assert.Contains("\"status\":\"ok\"", h.DefineAreaSection("S150", "M30", "Membrane", 0.15, areaKind: "Slab"));
        Assert.Contains(fake.ComCalls, c => c.Path == "PropArea" && c.Method == "SetSlab" && (int)c.Args[2]! == 3);
        Assert.Contains("read-only", h.DefineRebar("T16", 201.0, 16.0));

        // SetStories_2 (9 args), SetGridSysCartesian_1 (31 args), SetGroup (13 args)
        Assert.Contains("\"status\":\"ok\"", h.SetStories(new[] { "S1", "S2" }, new[] { 3.5, 3.5 }));
        Assert.Contains(fake.ComCalls, c => c.Method == "SetStories_2" && c.Args.Length == 9);
        Assert.Contains("\"status\":\"ok\"", h.SetGridSystem("G1", new[] { 6.0, 6.0 }, new[] { 5.0 }));
        Assert.Contains(fake.ComCalls, c => c.Method == "SetGridSysCartesian_1" && c.Args.Length == 31);
        Assert.Contains("\"status\":\"ok\"", h.DefineGroup("CORE"));
        Assert.Contains(fake.ComCalls, c => c.Method == "SetGroup" && c.Args.Length == 13);

        // Response spectrum on ETABS v24: U1/U2 with 0 deg angle + graceful note on SetModalComb
        string rsa = h.DefineResponseSpectrum("RSXY", scaleX: 0.157, scaleY: 0.157);
        Assert.Contains("\"status\":\"ok\"", rsa);
        var setLoads = fake.ComCalls.Single(c => c.Method == "SetLoads");
        Assert.Equal(new[] { "U1", "U2" }, (string[])setLoads.Args[2]!);
        Assert.Equal(new[] { 0.0, 0.0 }, (double[])setLoads.Args[6]!);

        // Modal 90% mass check + IS 1893 Zone IV scale factor + Database table rows
        fake.Cases = fake.Cases.Append("MODAL").ToArray();
        string modal = h.GetModalResults("MODAL");
        Assert.Contains("\"pass\":true", modal);
        string is1893 = h.SetIs1893SeismicParams("EQX", "EQY", zone: "IV", importanceFactor: 1.2, responseReduction: 5.0);
        Assert.Contains("0.2824", is1893); // 0.24 * 1.2 * 9.80665 / 10 = 0.2824
        Assert.Contains("250", h.GetTableData("Story Forces"));
        Assert.Contains("Story Forces", h.GetAvailableTables());
    }

    [Fact]
    public void DriftCheck_Verifies_SignedBoundary_Restores_Selection_And_Rejects_Corrupt_Data()
    {
        var fake = new FakeEtabsAdapter { ModelLocked = true };
        fake.ComHandlers["Analyze.GetCaseStatus"] = a => { a[0]=1;a[1]=new[]{"EQX"};a[2]=new[]{4};return 0; };
        fake.ComHandlers["Results.BaseReact"] = a =>
        {
            a[0]=2;a[1]=new[]{"EQX","EQY"};a[2]=new[]{"Max","Max"};a[3]=new[]{1d,1d};
            for(int i=4;i<=9;i++)a[i]=new[]{0d,0d};
            return 0;
        };
        var handlers = new EtabsToolHandlers(fake);

        string json = handlers.CheckIs1893Drift("EQX", "EQY", new Dictionary<string, double> { ["L1"] = 3.0 });
        using (var doc = JsonDocument.Parse(json))
        {
            Assert.Equal("ok", doc.RootElement.GetProperty("status").GetString());
            var summary = doc.RootElement.GetProperty("data").GetProperty("summary");
            Assert.Equal(4, summary.GetProperty("total_checks").GetInt32());
            Assert.Equal(1, summary.GetProperty("failures").GetInt32());
            Assert.Equal("FAIL", summary.GetProperty("overall").GetString());
            Assert.Equal(0.0040001, summary.GetProperty("max_drift_ratio").GetDouble(), 10);
        }
        Assert.Equal(new[] { ("Case", "EQX", true), ("Case", "EQX", false) }, fake.SelectionCalls);

        // Non-zero return code rejects and restores selection
        fake.OnGetDrifts = () => new StoryDriftTableResult(1, 4, new[]
        {
            new StoryDriftRow("L1", "EQX", "Max", 1, "X", 0.001),
            new StoryDriftRow("L2", "EQX", "Max", 1, "X", 0.001),
            new StoryDriftRow("L1", "EQY", "Max", 1, "Y", 0.001),
            new StoryDriftRow("L2", "EQY", "Max", 1, "Y", 0.001)
        });
        Assert.Contains("\"status\":\"error\"", handlers.CheckIs1893Drift("EQX", "EQY"));
        Assert.False(fake.CaseSelected["EQX"]);

        // NaN drift rejects
        fake.OnGetDrifts = () => new StoryDriftTableResult(0, 4, new[]
        {
            new StoryDriftRow("L1", "EQX", "Max", 1, "X", 0.001),
            new StoryDriftRow("L2", "EQX", "Max", 1, "X", 0.001),
            new StoryDriftRow("L1", "EQY", "Max", 1, "Y", 0.001),
            new StoryDriftRow("L2", "EQY", "Max", 1, "Y", double.NaN)
        });
        Assert.Contains("\"status\":\"error\"", handlers.CheckIs1893Drift("EQX", "EQY"));
    }

    [Fact]
    public void SecurityGuards_Block_ApplicationExit_And_Dunder_Traversal()
    {
        var fake = new FakeEtabsAdapter();
        var handlers = new EtabsToolHandlers(fake);

        Assert.Contains("\"status\":\"error\"", handlers.CallRawApi("", "ApplicationExit"));
        Assert.Contains("\"status\":\"error\"", handlers.CallRawApi("", "ApplicationStart"));
        Assert.Contains("\"status\":\"error\"", handlers.CallRawApi("__class__", "GetNameList"));
        Assert.Contains("\"status\":\"error\"", handlers.CallRawApi("FrameObj._private", "GetNameList"));
        Assert.False(fake.ApplicationExitCalled);
        Assert.Contains("\"status\":\"ok\"", handlers.CallRawApi("FrameObj", "GetLabelFromName", new object?[] { "F1" }));
    }

    [Fact]
    public void Installer_Upserts_And_Removes_Json_And_CodexToml_Preserving_Existing_Servers()
    {
        string exe = @"C:\Users\Test\AppData\Local\ETABS-MCP\etabs-mcp.exe";
        string existingJson = """{"theme":"dark","mcpServers":{"other_tool":{"command":"node","args":["index.js"]}}}""";
        string mergedJson = McpClientInstaller.UpsertJsonMcpServer(existingJson, "etabs", exe);
        using (var doc = JsonDocument.Parse(mergedJson))
        {
            Assert.Equal("dark", doc.RootElement.GetProperty("theme").GetString());
            Assert.Equal(exe, doc.RootElement.GetProperty("mcpServers").GetProperty("etabs").GetProperty("command").GetString());
        }
        string removedJson = McpClientInstaller.RemoveJsonMcpServer(mergedJson, "etabs");
        using (var doc = JsonDocument.Parse(removedJson))
            Assert.False(doc.RootElement.GetProperty("mcpServers").TryGetProperty("etabs", out _));

        string existingToml = "model = \"gpt-5\"\n\n[mcp_servers.other]\ncommand = \"other.exe\"\nargs = []\n";
        string mergedToml = McpClientInstaller.UpsertCodexTomlServer(existingToml, "etabs", exe);
        Assert.Equal(mergedToml, McpClientInstaller.UpsertCodexTomlServer(mergedToml, "etabs", exe));
        Assert.Contains("[mcp_servers.etabs]", mergedToml);
        Assert.DoesNotContain("[mcp_servers.etabs]", McpClientInstaller.RemoveCodexTomlServer(mergedToml, "etabs"));
    }
}
