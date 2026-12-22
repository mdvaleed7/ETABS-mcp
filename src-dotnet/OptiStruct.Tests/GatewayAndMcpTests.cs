using System.Text.Json;
using System.Text.Json.Nodes;
using EtabsMcp.Server;
using OptiStruct.Application.Audit;
using OptiStruct.Application.Commands;
using OptiStruct.Application.Services;
using OptiStruct.Core.Units;
using OptiStruct.Etabs.Gateway;
using OptiStruct.Etabs.Transport;
using OptiStruct.MCP;
using Xunit;

namespace OptiStruct.Tests;

internal sealed class MockCsiComTransport : ICsiComTransport
{
    public bool IsConnected { get; set; } = true;
    public string HostMode { get; set; } = "MockTransport";
    public bool Detached { get; private set; }
    public bool ModelLocked { get; set; }
    public EtabsUnitSystem Units { get; set; } = EtabsUnitSystem.kip_ft_F;
    public int ForceReturnCode { get; set; }
    public List<(string Path, string Method, object?[] Args, int[]? ByRef)> Calls { get; } = new();
    public Dictionary<string, Func<object?[], object?>> Handlers { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool HasMethod(string interfacePath, string methodName) =>
        Handlers.ContainsKey(string.IsNullOrEmpty(interfacePath) ? methodName : $"{interfacePath}.{methodName}");

    public bool AttachToRunning(out string message) { message = "Attached mock."; return IsConnected; }
    public bool ConnectOrLaunch(bool attachToExisting, string? preferredVersion, string? programPath, out string message) { IsConnected = true; message = "Launched mock."; return true; }
    public void AttachInProcessSapModel(object sapModel, string hostMode = "NativeCsiPlugin") { IsConnected = true; HostMode = hostMode; }
    public void Detach() { Detached = true; IsConnected = false; }
    public void Dispose() => Detach();
    public IReadOnlyList<(int MajorVersion, string ExecutablePath)> DiscoverInstalledVersions() => new[] { (22, @"C:\ETABS 22\ETABS.exe") };

    public object? Invoke(string interfacePath, string methodName, object?[] args, int[]? byRefIndices = null)
    {
        Calls.Add((interfacePath, methodName, args, byRefIndices));
        string key = string.IsNullOrEmpty(interfacePath) ? methodName : $"{interfacePath}.{methodName}";
        if (Handlers.TryGetValue(key, out var fn)) return fn(args);

        return key switch
        {
            "GetVersion" => SetVersion(args, "22.7.0", 22.7),
            "GetModelFilename" => @"C:\Models\Tower_v22.edb",
            "GetModelIsLocked" => ModelLocked,
            "GetPresentUnits" => (int)Units,
            _ => ForceReturnCode
        };
    }

    private static int SetVersion(object?[] args, string v, double n) { args[0] = v; args[1] = n; return 0; }
}

public class GatewayAndMcpTests
{
    [Fact]
    public async Task Gateway_Converts_Imperial_Model_Results_To_SI_And_Uses_Verified_eItemTypeElm()
    {
        var mock = new MockCsiComTransport { Units = EtabsUnitSystem.kip_ft_F };
        mock.Handlers["LoadCases.GetNameList"] = args => { args[0] = 2; args[1] = new[] { "EQX", "DEAD" }; return 0; };
        mock.Handlers["RespCombo.GetNameList"] = args => { args[0] = 0; args[1] = Array.Empty<string>(); return 0; };
        mock.Handlers["Results.Setup.GetCaseSelectedForOutput"] = _ => 0;
        mock.Handlers["Results.Setup.DeselectAllCasesAndCombosForOutput"] = _ => 0;
        mock.Handlers["Results.Setup.SetCaseSelectedForOutput"] = _ => 0;
        mock.Handlers["Results.JointDispl"] = args =>
        {
            args[2] = 1; args[3] = new[] { "J1" }; args[5] = new[] { "EQX" }; args[6] = new[] { "Max" };
            args[7] = new[] { 1.0 }; args[8] = new[] { 1.0 }; args[9] = new[] { 0.0 }; args[10] = new[] { 0.0 };
            args[11] = new[] { 0.0 }; args[12] = new[] { 0.0 }; args[13] = new[] { 0.0 };
            return 0;
        };
        mock.Handlers["Results.AreaForceShell"] = args =>
        {
            args[2] = 1; args[3] = new[] { "A1" }; args[4] = new[] { "E1" }; args[5] = new[] { "P1" }; args[6] = new[] { "DEAD" };
            args[9] = new[] { 1.0 }; args[10] = new[] { 0.0 }; args[11] = new[] { 0.0 };
            args[16] = new[] { 1.0 }; args[17] = new[] { 0.0 }; args[18] = new[] { 0.0 };
            args[22] = new[] { 0.0 }; args[23] = new[] { 0.0 };
            return 0;
        };

        var audit = new AuditLogger();
        using var gw = new EtabsApiGateway(mock, audit);

        var disps = await gw.GetJointDisplacementsAsync("G_DRIFT", "Group", "EQX");
        // Verified eItemTypeElm.GroupElm == 2 (NOT eItemType.Group == 1!)
        var callDisp = mock.Calls.Single(c => c.Method == "JointDispl");
        Assert.Equal(2, callDisp.Args[1]);
        // 1 ft = 304.8 mm
        Assert.Equal(304.8, disps[0].U1Mm, precision: 4);

        var shells = await gw.GetShellForcesAsync("WALLS", "SelectedObjects", "DEAD");
        // Verified eItemTypeElm.SelectionElm == 3 (NOT 2!)
        var callShell = mock.Calls.Single(c => c.Method == "AreaForceShell");
        Assert.Equal(3, callShell.Args[1]);
        // 1 kip/ft = 14.5939 kN/m; 1 kip*ft/ft = 4.44822 kN*m/m
        Assert.Equal(14.593903, shells[0].F11KnPerM, precision: 4);
        Assert.Equal(4.448222, shells[0].M11KnMPerM, precision: 4);

        // Detach must never call ApplicationExit
        await gw.DisconnectAsync("Test");
        Assert.True(mock.Detached);
        Assert.DoesNotContain(mock.Calls, c => c.Method.Equals("ApplicationExit", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Gateway_Enforces_DryRun_ModelLock_ReturnCodes_SetModifiers3Arg_And_AuditLog()
    {
        var mock = new MockCsiComTransport { Units = EtabsUnitSystem.kN_m_C, ModelLocked = true };
        var audit = new AuditLogger();
        using var gw = new EtabsApiGateway(mock, audit);

        // 1. Dry-run succeeds even when locked and performs zero mutating COM calls
        var dry = await gw.CreateLoadPatternAsync(new CreateLoadPatternCommand("SDL", "SuperDead", 0.0, DryRun: true, Actor: "MCP"));
        Assert.True(dry.Succeeded && dry.DryRun && !dry.AppliedToModel);
        Assert.DoesNotContain(mock.Calls, c => c.Method == "Add");

        // 2. Live write blocked when model is locked
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            gw.CreateLoadPatternAsync(new CreateLoadPatternCommand("SDL", "SuperDead", 0.0, DryRun: false, Actor: "MCP")));

        // 3. Unlock and execute live Frame SetModifiers -> must pass 3 args (Name, double[8], eItemType=0)
        mock.ModelLocked = false;
        var modRes = await gw.ApplyStiffnessModifiersAsync(new ApplyStiffnessModifiersCommand(
            "Frame", new[] { "B1" }, new[] { 1.0, 1.0, 1.0, 0.1, 0.35, 0.35, 1.0, 1.0 }, DryRun: false, Actor: "MCP"));
        Assert.True(modRes.Succeeded && modRes.AppliedToModel);
        var setModCall = mock.Calls.Single(c => c.Method == "SetModifiers");
        Assert.Equal(3, setModCall.Args.Length);
        Assert.Equal(0, setModCall.Args[2]);

        // 4. Audit log captured both dry-run and live write
        Assert.True(audit.GetEntries(50).Count >= 2);
        Assert.Contains("ApplyStiffnessModifiers", audit.ExportMarkdown());

        // 5. Non-zero COM return code surfaces as failure
        mock.ForceReturnCode = 42;
        var failRes = await gw.CreateLoadPatternAsync(new CreateLoadPatternCommand("BAD", "SuperDead", 0.0, DryRun: false, Actor: "MCP"));
        Assert.False(failRes.Succeeded);
        Assert.Equal(42, failRes.ApiReturnCode);
    }

    [Fact]
    public async Task McpServer_Registers_31_OptiStruct_Plus_77_Legacy_Tools_With_Strict_Schemas()
    {
        var mock = new MockCsiComTransport();
        var audit = new AuditLogger();
        using var gw = new EtabsApiGateway(mock, audit);
        var ws = new OptiStructWorkspaceService(gw, audit);
        var registry = new OptiStructToolRegistry(ws);
        var defs = registry.GetToolDefinitions();

        Assert.Equal(31, defs.Count);
        Assert.Equal(defs.Count, defs.Select(d => d.Name).Distinct().Count());
        // Every modifying tool MUST support dry_run
        Assert.All(defs.Where(d => d.Mode == OperationMode.ModifiesModel), d => Assert.True(d.SupportsDryRun));
        // Every tool MUST declare non-empty Units metadata
        Assert.All(defs, d => Assert.False(string.IsNullOrWhiteSpace(d.Units)));

        using var legacyAdapter = new SharedTransportEtabsAdapter(mock);
        var legacyServer = new McpStdioServer(new EtabsToolHandlers(legacyAdapter));
        var server = new OptiStructMcpServer(registry, legacyServer);

        string? listResp = await server.HandleMessageAsync("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");
        Assert.NotNull(listResp);
        using var listDoc = JsonDocument.Parse(listResp);
        var allNames = listDoc.RootElement.GetProperty("result").GetProperty("tools")
            .EnumerateArray().Select(t => t.GetProperty("name").GetString()!).ToList();

        Assert.Equal(108, allNames.Count);
        Assert.Equal(108, allNames.Distinct().Count());

        // Exercise offline RCC beam check through JSON-RPC
        string req = """
            {"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"optistruct_check_rcc_beam","arguments":{"jurisdiction":"IS_BIS","width_mm":300,"depth_mm":550,"cover_mm":40,"span_m":6.0,"fck_mpa":30,"fy_mpa":500,"mu_knm":180,"vu_kn":140}}}
            """;
        string? callResp = await server.HandleMessageAsync(req);
        Assert.NotNull(callResp);
        Assert.Contains("optistruct_check_rcc_beam", callResp);
        Assert.Contains("read_only", callResp);
        Assert.Contains("mm, m, kN", callResp);
        Assert.Contains("RequiresVerification", callResp);
    }

    [Fact]
    public async Task SharedTransportEtabsAdapter_Shares_Single_Connection_State_With_Gateway()
    {
        var mock = new MockCsiComTransport { IsConnected = false, Units = EtabsUnitSystem.kN_m_C };
        var audit = new AuditLogger();
        using var gw = new EtabsApiGateway(mock, audit);
        using var legacy = new SharedTransportEtabsAdapter(mock, disposeTransport: false);

        Assert.False(gw.IsConnected);
        Assert.False(legacy.IsConnected);

        await gw.ConnectAsync(new ConnectEtabsCommand(AttachToExisting: true, LaunchIfNeeded: true, Actor: "Test"));
        Assert.True(gw.IsConnected);
        Assert.True(legacy.IsConnected);
        Assert.True(legacy.GetStatus().Connected);

        legacy.Detach();
        Assert.False(gw.IsConnected);
        Assert.False(legacy.IsConnected);
    }

    [Fact]
    public async Task Gateway_Rejects_Invalid_UnitCode_And_Truncated_Or_NonFinite_Result_Arrays()
    {
        var mock = new MockCsiComTransport { Units = (EtabsUnitSystem)99 };
        using var gw = new EtabsApiGateway(mock, new AuditLogger());

        // Unrecognized unit code 99 must throw instead of silently defaulting to kN_m_C
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => gw.GetJointDisplacementsAsync("J1"));
        Assert.Contains("99", ex.Message);

        // Truncated array length < declared count must throw
        mock.Units = EtabsUnitSystem.kN_m_C;
        mock.Handlers["Results.BaseReact"] = args =>
        {
            args[0] = 2; // claims 2 rows
            args[1] = new[] { "DEAD" }; // only 1 row!
            return 0;
        };
        var truncEx = await Assert.ThrowsAsync<InvalidOperationException>(() => gw.GetBaseReactionsAsync());
        Assert.Contains("truncated", truncEx.Message, StringComparison.OrdinalIgnoreCase);

        // NaN value must throw
        mock.Handlers["Results.BaseReact"] = args =>
        {
            args[0] = 1;
            args[1] = new[] { "DEAD" }; args[2] = new[] { "Single Value" }; args[3] = new[] { 0.0 };
            args[4] = new[] { double.NaN }; args[5] = new[] { 0.0 }; args[6] = new[] { 0.0 };
            args[7] = new[] { 0.0 }; args[8] = new[] { 0.0 }; args[9] = new[] { 0.0 };
            return 0;
        };
        var nanEx = await Assert.ThrowsAsync<InvalidOperationException>(() => gw.GetBaseReactionsAsync());
        Assert.Contains("Non-finite", nanEx.Message);
    }

    [Fact]
    public async Task Gateway_LoadAssignments_Reports_Explicit_Truncation_And_Default_Reads_All()
    {
        var mock = new MockCsiComTransport { Units = EtabsUnitSystem.kN_m_C };
        mock.Handlers["PointObj.GetNameList"] = args => { args[0] = 2; args[1] = new[] { "J1", "J2" }; return 0; };
        mock.Handlers["FrameObj.GetNameList"] = args => { args[0] = 0; args[1] = Array.Empty<string>(); return 0; };
        mock.Handlers["AreaObj.GetNameList"] = args => { args[0] = 0; args[1] = Array.Empty<string>(); return 0; };
        mock.Handlers["PointObj.GetLoadForce"] = args =>
        {
            string pt = (string)args[0]!;
            args[1] = 1; args[2] = new[] { pt }; args[3] = new[] { "DEAD" }; args[5] = new[] { "Global" };
            args[6] = new[] { 0.0 }; args[7] = new[] { 0.0 }; args[8] = new[] { -10.0 };
            args[9] = new[] { 0.0 }; args[10] = new[] { 0.0 }; args[11] = new[] { 0.0 };
            return 0;
        };
        using var gw = new EtabsApiGateway(mock, new AuditLogger());

        var capped = await gw.GetLoadAssignmentsAsync(maxPerCategory: 1);
        Assert.True(capped.IsTruncated);
        Assert.Equal(2, capped.TotalJoints);
        Assert.Single(capped.JointLoads);
        Assert.NotEmpty(capped.Warnings);

        var all = await gw.GetLoadAssignmentsAsync();
        Assert.False(all.IsTruncated);
        Assert.Equal(2, all.JointLoads.Count);
        Assert.Empty(all.Warnings);
    }

    [Fact]
    public async Task Gateway_Restores_OutputSelection_Guards_Unsaved_Run_And_Reports_Partial_Modifiers()
    {
        var mock = new MockCsiComTransport { Units = EtabsUnitSystem.kN_m_C };
        var selectedCases = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "DEAD" };
        var selectedCombos = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ULS1" };

        mock.Handlers["LoadCases.GetNameList"] = args => { args[0] = 2; args[1] = new[] { "DEAD", "EQX" }; return 0; };
        mock.Handlers["RespCombo.GetNameList"] = args => { args[0] = 1; args[1] = new[] { "ULS1" }; return 0; };
        mock.Handlers["Results.Setup.GetCaseSelectedForOutput"] = args => { args[1] = selectedCases.Contains((string)args[0]!); return 0; };
        mock.Handlers["Results.Setup.GetComboSelectedForOutput"] = args => { args[1] = selectedCombos.Contains((string)args[0]!); return 0; };
        mock.Handlers["Results.Setup.DeselectAllCasesAndCombosForOutput"] = _ => { selectedCases.Clear(); selectedCombos.Clear(); return 0; };
        mock.Handlers["Results.Setup.SetCaseSelectedForOutput"] = args =>
        {
            string nm = (string)args[0]!;
            if (Convert.ToBoolean(args[1])) selectedCases.Add(nm); else selectedCases.Remove(nm);
            return 0;
        };
        mock.Handlers["Results.Setup.SetComboSelectedForOutput"] = args =>
        {
            string nm = (string)args[0]!;
            if (Convert.ToBoolean(args[1])) selectedCombos.Add(nm); else selectedCombos.Remove(nm);
            return 0;
        };
        mock.Handlers["Results.StoryDrifts"] = args => { args[0] = 0; return 0; };

        var audit = new AuditLogger();
        using var gw = new EtabsApiGateway(mock, audit);
        await gw.GetStoryDriftsAsync("EQX");

        // User's original output selection ("DEAD" + "ULS1") must be restored after scoped read
        Assert.Equal(new[] { "DEAD" }, selectedCases.ToArray());
        Assert.Equal(new[] { "ULS1" }, selectedCombos.ToArray());

        // Unsaved model must block RunAnalysisAsync without invoking Analyze.RunAnalysis
        mock.Handlers["GetModelFilename"] = _ => "";
        var unsavedRun = await gw.RunAnalysisAsync(dryRun: false, actor: "Test");
        Assert.False(unsavedRun.Succeeded);
        Assert.False(unsavedRun.AppliedToModel);
        Assert.DoesNotContain(mock.Calls, c => c.Path == "Analyze" && c.Method == "RunAnalysis");

        // Partial SetModifiers failure reports APPLIED / FAILED / NOT ATTEMPTED accurately
        mock.Handlers["FrameObj.SetModifiers"] = args => (string)args[0]! == "B2" ? 7 : 0;
        var partial = await gw.ApplyStiffnessModifiersAsync(new ApplyStiffnessModifiersCommand(
            "Frame", new[] { "B1", "B2", "B3" }, new[] { 1.0, 1.0, 1.0, 0.1, 0.35, 0.35, 1.0, 1.0 }, DryRun: false, Actor: "Test"));
        Assert.False(partial.Succeeded);
        Assert.True(partial.AppliedToModel); // B1 was modified!
        Assert.Contains(partial.PlannedOrAppliedActions, a => a.StartsWith("APPLIED:") && a.Contains("B1"));
        Assert.Contains(partial.PlannedOrAppliedActions, a => a.StartsWith("FAILED") && a.Contains("B2"));
        Assert.Contains(partial.PlannedOrAppliedActions, a => a.StartsWith("NOT ATTEMPTED:") && a.Contains("B3"));
    }

    [Fact]
    public async Task Gateway_Decodes_Circle_FrameSection_And_RespCombo_TypeOAPI()
    {
        var mock = new MockCsiComTransport { Units = EtabsUnitSystem.kN_m_C };
        mock.Handlers["PropFrame.GetNameList"] = args => { args[0] = 1; args[1] = new[] { "COL_D600" }; return 0; };
        mock.Handlers["PropFrame.GetRectangle"] = _ => 1;
        mock.Handlers["PropFrame.GetISection"] = _ => 1;
        mock.Handlers["PropFrame.GetCircle"] = args =>
        {
            args[2] = "M40";
            args[3] = 0.60; // 0.60 m = 600 mm
            return 0;
        };
        mock.Handlers["RespCombo.GetNameList"] = args => { args[0] = 1; args[1] = new[] { "ENV_ULS" }; return 0; };
        mock.Handlers["RespCombo.GetTypeOAPI"] = args => { args[1] = 1; return 0; }; // Envelope = 1
        mock.Handlers["RespCombo.GetCaseList"] = args =>
        {
            args[1] = 1; args[2] = new[] { 0 }; args[3] = new[] { "DEAD" }; args[4] = new[] { 1.5 };
            return 0;
        };

        using var gw = new EtabsApiGateway(mock, new AuditLogger());
        var sections = await gw.GetFrameSectionsAsync();
        Assert.Single(sections);
        Assert.Equal("Circular", sections[0].ShapeType);
        Assert.Equal("M40", sections[0].MaterialName);
        Assert.Equal(600.0, sections[0].DepthMm!.Value, precision: 3);

        var combos = await gw.GetLoadCombosAsync();
        Assert.Single(combos);
        Assert.Equal(1, combos[0].ComboType);
        Assert.Equal("DEAD", combos[0].Items[0].CaseOrComboName);
    }

    [Fact]
    public void SharedCsiOapiConstants_And_ComValueHelpers_Are_SingleSource_And_Verified()
    {
        Assert.Same(OptiStruct.Core.Interop.CsiOapiConstants.LoadPatternTypes, EtabsConstants.LoadPatternTypes);
        Assert.Same(OptiStruct.Core.Interop.CsiOapiConstants.MaterialTypes, EtabsConstants.MaterialTypes);
        Assert.Same(OptiStruct.Core.Interop.CsiOapiConstants.ShellTypes, EtabsConstants.ShellTypes);
        Assert.Equal(39, OptiStruct.Core.Interop.CsiOapiConstants.LoadPatternTypes["Construction"]);
        Assert.Equal(9, OptiStruct.Core.Interop.CsiOapiConstants.MaterialTypes["Soil"]);
        Assert.Equal("Buoyancy", OptiStruct.Core.Interop.CsiOapiConstants.LoadPatternTypesReverse[36]);
        Assert.Equal(new[] { "A", "B" }, ComEtabsAdapter.ToStringArray(new object[] { "A", "B" }));
        Assert.Equal(new[] { 1.5, 2.5 }, ComEtabsAdapter.ToDoubleArray(new object[] { "1.5", 2.5 }));
        Assert.Equal(2, OptiStruct.Core.Interop.ComValueHelpers.ParseItemTypeElm("Group"));
        Assert.Equal(3, OptiStruct.Core.Interop.ComValueHelpers.ParseItemTypeElm("SelectionElm"));
        Assert.Equal(2, OptiStruct.Core.Interop.ComValueHelpers.ParseItemType("Selected"));
    }

    [Fact]
    public async Task LiveEtabsIntegration_Guarded_By_Environment_Variable()
    {
        // Mock tests are strictly separated from live ETABS COM integration tests.
        // Set OPTISTRUCT_RUN_LIVE_ETABS=1 on a Windows x64 host with ETABS 22.7/23/24 open to exercise live COM.
        if (!string.Equals(Environment.GetEnvironmentVariable("OPTISTRUCT_RUN_LIVE_ETABS"), "1", StringComparison.Ordinal))
            return;

        var audit = new AuditLogger();
        using var transport = new WindowsEtabsComTransport();
        using var gw = new EtabsApiGateway(transport, audit);
        var info = await gw.ConnectAsync(new ConnectEtabsCommand(AttachToExisting: true, LaunchIfNeeded: false, Actor: "LiveIntegrationTest"));
        Assert.True(info.IsConnected, info.StatusMessage);
        var summary = await gw.GetModelSummaryAsync();
        Assert.True(summary.StoryCount >= 0);
        await gw.DisconnectAsync("LiveIntegrationTest");
    }
}
