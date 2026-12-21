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

        using var legacyAdapter = new ComEtabsAdapter();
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
