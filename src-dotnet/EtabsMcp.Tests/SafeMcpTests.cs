using System.Text.Json;
using EtabsMcp.Server;
using Xunit;

namespace EtabsMcp.Tests;

public class SafeMcpTests
{
    [Fact]
    public void All_61_Safe_Tools_Are_Registered_With_Zero_Duplicates_And_Valid_Initialize()
    {
        var server = new SafeMcpStdioServer(new SafeToolHandlers(new FakeEtabsAdapter()));
        string? initResp = server.HandleMessage("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""");
        Assert.NotNull(initResp);
        Assert.Contains("csi-safe-mcp-dotnet", initResp);

        string? listResp = server.HandleMessage("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");
        Assert.NotNull(listResp);
        using var doc = JsonDocument.Parse(listResp);
        var names = doc.RootElement.GetProperty("result").GetProperty("tools")
            .EnumerateArray().Select(t => t.GetProperty("name").GetString()!).ToList();

        Assert.Equal(61, names.Count);
        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.Contains("safe_define_soil_subgrade", names);
        Assert.Contains("safe_define_slab_property", names);
        Assert.Contains("safe_check_soil_bearing", names);
        Assert.Contains("safe_check_punching_shear", names);
        Assert.Contains("safe_check_slab_deflection", names);
        Assert.Contains("safe_check_pile_reactions", names);
        Assert.Contains("safe_run_slab_design", names);
        Assert.Contains("safe_get_slab_design_results", names);
        Assert.Contains("safe_inspect_oapi_dll", names);
        Assert.Contains("safe_inspect_table_schema", names);
        Assert.Contains("safe_scaffold_native_plugin", names);
        Assert.Contains("safe_build_and_verify_plugin", names);
        Assert.Contains("safe_get_plugin_dev_guide", names);
        Assert.Contains("safe_wpfui_list_controls", names);
        Assert.Contains("safe_wpfui_get_snippet", names);
    }

    [Fact]
    public void Safe_ProductSpec_Uses_Verified_SAFEv1_ProgIDs_And_Never_Calls_ApplicationExit()
    {
        Assert.Equal("CSI.SAFE.API.ETABSObject", CsiProductSpec.Safe.ObjectProgId);
        Assert.Contains("SAFEv1.Helper", CsiProductSpec.Safe.HelperProgIds);
        Assert.Equal("SAFE.exe", CsiProductSpec.Safe.ExecutableName);

        var fake = new FakeEtabsAdapter { IsConnected = false, VersionString = "22.2.0", MajorVersion = 22 };
        var h = new SafeToolHandlers(fake);

        string conn = h.Connect(attachToExisting: false, launchIfNeeded: true, version: "22");
        using var doc = JsonDocument.Parse(conn);
        Assert.Equal("ok", doc.RootElement.GetProperty("status").GetString());
        Assert.Equal("CSI.SAFE.API.ETABSObject", doc.RootElement.GetProperty("data").GetProperty("prog_id").GetString());

        Assert.Contains("\"status\":\"ok\"", h.CloseModel(saveFirst: false));
        Assert.Contains("\"status\":\"error\"", h.CallRawApi("", "ApplicationExit"));
        Assert.Contains("\"status\":\"error\"", h.CallRawApi("__class__", "GetNameList"));
        fake.Dispose();
        Assert.True(fake.DetachCalled);
        Assert.False(fake.ApplicationExitCalled);
    }

    [Fact]
    public void Slab_Mat_Footing_SoilSubgrade_And_PileSpring_Use_Verified_SAFEv1_Enums_And_Signatures()
    {
        var fake = new FakeEtabsAdapter();
        fake.ComHandlers["AreaObj.AddByCoord"] = args => { args[4] = "MAT1"; return 0; };
        fake.ComHandlers["PointObj.AddCartesian"] = args => { args[3] = "P1"; return 0; };
        var h = new SafeToolHandlers(fake);

        // Verified SAFEv1.dll eSlabType: Mat = 5, Footing = 6, Drop = 1, Waffle = 4; eShellType: ShellThick = 2
        Assert.Contains("\"status\":\"ok\"", h.DefineSlabProperty("RAFT800", "M35", 0.80, slabType: "Mat", shellType: "Shell-Thick"));
        Assert.Contains(fake.ComCalls, c => c.Path == "PropArea" && c.Method == "SetSlab" && (int)c.Args[1]! == 5 && (int)c.Args[2]! == 2);

        Assert.Contains("\"status\":\"ok\"", h.DefineSlabProperty("FTG500", "M30", 0.50, slabType: "Footing", shellType: "Shell-Thick"));
        Assert.Contains(fake.ComCalls, c => c.Path == "PropArea" && c.Method == "SetSlab" && (int)c.Args[1]! == 6);

        Assert.Contains("\"status\":\"ok\"", h.DefineSlabProperty("WAF450", "M30", 0.10, slabType: "Waffle", overallDepth: 0.45, ribSpacingDir1: 0.90, ribSpacingDir2: 0.90));
        Assert.Contains(fake.ComCalls, c => c.Path == "PropArea" && c.Method == "SetSlabWaffle" && c.Args.Length == 7);

        // Verified CSI OAPI NonlinearOption3: 1 = CompressionOnly (critical for soil!), 0 = Linear, 2 = TensionOnly
        Assert.Contains("\"status\":\"ok\"", h.DefineSoilSubgrade("SOIL_25000", 25000.0, nonlinearOption: "CompressionOnly"));
        Assert.Contains(fake.ComCalls, c =>
            c.Path == "PropAreaSpring" && c.Method == "SetAreaSpringProp" &&
            Math.Abs((double)c.Args[3]! - 25000.0) < 1e-6 && (int)c.Args[4]! == 1);

        // 6-DOF Pile Point Spring (SpringOption = 1)
        Assert.Contains("\"status\":\"ok\"", h.DefinePointSpring("PILE_600", kz: 180000.0, kx: 15000.0, ky: 15000.0));
        Assert.Contains(fake.ComCalls, c => c.Path == "PropPointSpring" && c.Method == "SetPointSpringProp" && (int)c.Args[1]! == 1);

        // Line spring for grade beam (NonlinearOption3 = 1 CompressionOnly)
        Assert.Contains("\"status\":\"ok\"", h.DefineLineSpring("GB_SOIL", u3Vertical: 15000.0));
        Assert.Contains(fake.ComCalls, c => c.Path == "PropLineSpring" && c.Method == "SetLineSpringProp" && (int)c.Args[6]! == 1);

        // Add mat area + auto soil spring assignment + opening + nonlinear uplift case + 10-element mat modifiers
        Assert.Contains("\"MAT1\"", h.AddSlabArea(new[] { 0.0, 12, 12, 0 }, new[] { 0.0, 0, 12, 12 }, propName: "RAFT800", soilSubgradeProp: "SOIL_25000"));
        Assert.Contains(fake.ComCalls, c => c.Path == "AreaObj" && c.Method == "SetSpringAssignment" && (string)c.Args[1]! == "SOIL_25000");

        Assert.Contains("\"status\":\"ok\"", h.AddOpening(existingAreaName: "OPEN1"));
        Assert.Contains(fake.ComCalls, c => c.Path == "AreaObj" && c.Method == "SetOpening" && (bool)c.Args[1]!);

        Assert.Contains("\"status\":\"ok\"", h.DefineLoadCase("SLS_UPLIFT", "NonlinearStatic", new[] { "DEAD", "LIVE" }, new[] { 1.0, 1.0 }));
        Assert.Contains(fake.ComCalls, c => c.Path == "LoadCases.StaticNonlinear" && c.Method == "SetLoads");

        Assert.Contains("\"status\":\"ok\"", h.AssignSlabModifiers(names: new[] { "MAT1" }, preset: "aci_mat_uls"));
        Assert.Equal(new[] { 1.0, 1.0, 1.0, 0.5, 0.5, 0.5, 1.0, 1.0, 1.0, 1.0 }, fake.AppliedAreaMods["MAT1"]);
    }

    [Fact]
    public void Deflection_Pile_SoilBearing_PunchingShear_And_SlabDesign_Engineering_Checks_Work_Accurately()
    {
        var fake = new FakeEtabsAdapter();

        // 1. Slab deflection & differential settlement check: span = 6.0 m, L/250 = 0.024 m; max downward = 0.028 m -> FAIL
        fake.ComHandlers["Results.JointDispl"] = args =>
        {
            args[2] = 3;
            args[3] = new[] { "J1", "J2", "J3" };
            args[4] = new[] { "E1", "E2", "E3" };
            args[5] = new[] { "SLS", "SLS", "SLS" };
            args[10] = new[] { -0.010, -0.028, 0.002 }; // U3 (m): max downward 0.028, uplift 0.002, diff 0.030
            return 0;
        };
        var h = new SafeToolHandlers(fake);
        string deflJson = h.CheckSlabDeflection(spanLength: 6.0, spanLimitDivisor: 250.0);
        using (var doc = JsonDocument.Parse(deflJson))
        {
            var data = doc.RootElement.GetProperty("data");
            Assert.Equal("FAIL", data.GetProperty("check_status").GetString());
            Assert.Equal(0.028, data.GetProperty("max_downward_deflection").GetDouble(), 6);
            Assert.Equal(0.030, data.GetProperty("differential_settlement").GetDouble(), 6);
        }

        // 2. Pile reactions check: compression 1200 kN (limit 1000 -> FAIL), tension 150 kN (limit 200 -> PASS)
        fake.ComHandlers["Results.JointReact"] = args =>
        {
            args[2] = 2;
            args[3] = new[] { "PILE1", "PILE2" };
            args[5] = new[] { "ULS1", "ULS2" };
            args[8] = new[] { 0.0, 0.0 };
            args[9] = new[] { 0.0, 0.0 };
            args[10] = new[] { 1200.0, -150.0 };
            args[11] = new[] { 0.0, 0.0 };
            args[12] = new[] { 0.0, 0.0 };
            args[13] = new[] { 0.0, 0.0 };
            return 0;
        };
        string pileJson = h.CheckPileReactions(allowableCompression: 1000.0, allowableTension: 200.0);
        using (var doc = JsonDocument.Parse(pileJson))
        {
            var data = doc.RootElement.GetProperty("data");
            Assert.Equal("FAIL", data.GetProperty("overall").GetString());
            Assert.Equal(1, data.GetProperty("compression_failures").GetInt32());
            Assert.Equal(0, data.GetProperty("tension_failures").GetInt32());
            Assert.Equal(150.0, data.GetProperty("max_tension_uplift").GetDouble(), 4);
        }

        // 3. Soil bearing + Punching shear database tables
        fake.ComHandlers["DatabaseTables.GetAllTables"] = args =>
        {
            args[0] = 2;
            args[1] = new[] { "Soil Pressures", "Concrete Slab Design - Punching Shear" };
            args[2] = new[] { "Soil Pressures", "Concrete Slab Design - Punching Shear" };
            args[3] = new[] { 1, 1 };
            args[4] = new[] { false, false };
            return 0;
        };
        fake.ComHandlers["DatabaseTables.GetTableForDisplayArray"] = args =>
        {
            string key = (string)args[0]!;
            if (key == "Soil Pressures")
            {
                args[4] = new[] { "Joint", "OutputCase", "SoilPressure" };
                args[5] = 3;
                args[6] = new[] { "J1", "SLS", "-185.5", "J2", "SLS", "-220.0", "J3", "SLS", "0.0" };
            }
            else
            {
                args[4] = new[] { "Story", "Point", "Ratio" };
                args[5] = 3;
                args[6] = new[] { "BASE", "C1", "0.78", "BASE", "C2", "1.14", "BASE", "C3", "N/C" };
            }
            return 0;
        };

        string soilJson = h.CheckSoilBearing(allowableSbc: 200.0);
        using (var doc = JsonDocument.Parse(soilJson))
        {
            var data = doc.RootElement.GetProperty("data");
            Assert.Equal("FAIL", data.GetProperty("overall").GetString());
            Assert.Equal(220.0, data.GetProperty("peak_bearing_pressure").GetDouble(), 3);
            Assert.Equal(1, data.GetProperty("zero_or_tension_uplift_nodes").GetInt32());
        }

        string punchJson = h.CheckPunchingShear(maxAllowedRatio: 1.0);
        using (var doc = JsonDocument.Parse(punchJson))
        {
            var data = doc.RootElement.GetProperty("data");
            Assert.Equal("FAIL", data.GetProperty("overall").GetString());
            Assert.Equal(1.14, data.GetProperty("max_punching_ratio").GetDouble(), 3);
            Assert.Equal(1, data.GetProperty("failures").GetInt32());
            Assert.Equal(1, data.GetProperty("not_calculated").GetInt32());
        }

        // 4. Concrete slab design summary (15 ref args in SAFEv1.dll)
        fake.ComHandlers["DesignConcreteSlab.GetSummaryResultsFlexureAndShear"] = args =>
        {
            args[0] = new[] { "Story1" }; args[1] = new[] { "CSA1" }; args[2] = new[] { "Span1" };
            args[3] = new[] { "Start" }; args[4] = new[] { "ULS1" }; args[5] = new[] { -145.0 }; args[6] = new[] { 1420.0 };
            args[7] = new[] { "ULS1" }; args[8] = new[] { 82.0 }; args[9] = new[] { 780.0 };
            args[10] = new[] { "ULS1" }; args[11] = new[] { 95.0 }; args[12] = new[] { 0.0 };
            args[13] = new[] { "No Messages" }; args[14] = new[] { "A" };
            return 0;
        };
        Assert.Contains("\"status\":\"ok\"", h.RunSlabDesign());
        string slabDes = h.GetSlabDesignResults();
        Assert.Contains("CSA1", slabDes);
        Assert.Contains("1420", slabDes);
    }

    [Fact]
    public void Installer_Registers_CsiSafe_Alongside_Etabs_Without_Clobbering()
    {
        string etabsExe = @"C:\Users\Test\AppData\Local\ETABS-MCP\etabs-mcp.exe";
        string safeExe = @"C:\Users\Test\AppData\Local\CSI-SAFE-MCP\safe-mcp.exe";

        string json = McpClientInstaller.UpsertJsonMcpServer("{}", McpClientInstaller.ServerKey, etabsExe);
        json = McpClientInstaller.UpsertJsonMcpServer(json, McpClientInstaller.SafeServerKey, safeExe);
        using (var doc = JsonDocument.Parse(json))
        {
            var servers = doc.RootElement.GetProperty("mcpServers");
            Assert.Equal(etabsExe, servers.GetProperty("etabs").GetProperty("command").GetString());
            Assert.Equal(safeExe, servers.GetProperty("csi-safe").GetProperty("command").GetString());
        }

        string toml = McpClientInstaller.UpsertCodexTomlServer("", McpClientInstaller.ServerKey, etabsExe);
        toml = McpClientInstaller.UpsertCodexTomlServer(toml, McpClientInstaller.SafeServerKey, safeExe);
        Assert.Contains("[mcp_servers.etabs]", toml);
        Assert.Contains("[mcp_servers.csi-safe]", toml);
    }
}
