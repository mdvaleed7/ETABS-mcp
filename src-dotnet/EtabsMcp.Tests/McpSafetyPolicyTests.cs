using System.Text.Json;
using System.Text.Json.Nodes;
using EtabsMcp.Server;
using Xunit;

namespace EtabsMcp.Tests;

public sealed class McpSafetyPolicyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DefaultAllowsInspectionButNoMutationLaunchOrBuild(bool safe)
    {
        var adapter = new FakeEtabsAdapter();
        var etabs = new McpStdioServer(new EtabsToolHandlers(adapter));
        var slab = new SafeMcpStdioServer(new SafeToolHandlers(adapter));
        string prefix = safe ? "safe" : "etabs";
        var tools = safe ? SafeMcpStdioServer.BuildToolList() : McpStdioServer.BuildToolList();
        var definitions = JsonSerializer.SerializeToElement(tools);
        Assert.Equal(safe ? 62 : 78, definitions.GetArrayLength());
        foreach (var tool in definitions.EnumerateArray())
            Assert.True(McpSafetyPolicy.IsClassified(tool.GetProperty("name").GetString()!));
        bool Invoke(string name, object parameters)
        {
            string raw = JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method = "tools/call",
                @params = new { name = $"{prefix}_{name}", arguments = parameters } });
            string? response = safe ? slab.HandleMessage(raw) : etabs.HandleMessage(raw);
            using var parsed = JsonDocument.Parse(response!);
            return parsed.RootElement.GetProperty("result").GetProperty("isError").GetBoolean();
        }
        Assert.False(Invoke("get_status", new { }));
        Assert.True(Invoke("delete_object", new { name = "P1", object_type = "Point" }));
        Assert.True(Invoke("new_model", new { }));
        Assert.True(Invoke("connect", new { launch_if_needed = true }));
        Assert.True(Invoke("call_api", new { interface_path = "PointObj", method_name = "GetNameList" }));
        Assert.True(Invoke("scaffold_native_plugin", new { plugin_name = "Test", output_dir = Path.GetTempPath() }));
        Assert.True(Invoke("build_and_verify_plugin", new { project_path = "untrusted.csproj" }));
        Assert.Empty(adapter.ComCalls);
        Assert.False(Invoke("call_api", new { method_name = "GetPresentUnits" }));
    }

    [Fact]
    public void StartupBoundCopyAndProjectAreSeparateAndExact()
    {
        var folder = Directory.CreateTempSubdirectory("mcp-policy-test-");
        try
        {
            string model = Path.Combine(folder.FullName, "fixture.mcp-copy.fdb");
            string project = Path.Combine(folder.FullName, "Reviewed.csproj");
            File.WriteAllText(model, "fixture only");
            File.WriteAllText(project, "<Project />");
            var policy = McpSafetyPolicy.FromArguments(new[]
                { "--write-model-copy", model, "--plugin-workspace", folder.FullName, "--trusted-plugin-project", project }, safe: true);
            EtabsStatus Status(string path, bool locked = false) => new(true, path, locked);
            Assert.Null(policy.AuthorizeWrite(() => Status(model)));
            Assert.NotNull(policy.AuthorizeWrite(() => Status(model, true)));
            Assert.NotNull(policy.AuthorizeWrite(() => Status(Path.Combine(folder.FullName, "project.fdb"))));
            Assert.NotNull(policy.AuthorizeLegacy("safe_save_model", new JsonObject(), () => Status(model)));
            Assert.Null(policy.AuthorizeLegacy("safe_build_and_verify_plugin",
                new JsonObject { ["project_path"] = project }, () => Status(model)));
            Assert.NotNull(policy.AuthorizeLegacy("safe_build_and_verify_plugin",
                new JsonObject { ["project_path"] = project, ["api_dll_path"] = "unknown.dll" }, () => Status(model)));
            Assert.NotNull(policy.AuthorizeLegacy("safe_build_and_verify_plugin",
                new JsonObject { ["project_path"] = Path.Combine(folder.FullName, "Different.csproj") }, () => Status(model)));
            Assert.Null(policy.AuthorizeLegacy("safe_scaffold_native_plugin",
                new JsonObject { ["output_dir"] = Path.Combine(folder.FullName, "new") }, () => Status(model)));
            Assert.NotNull(policy.AuthorizeLegacy("safe_scaffold_native_plugin",
                new JsonObject { ["output_dir"] = Path.Combine(folder.FullName, "..", "outside") }, () => Status(model)));
        }
        finally { folder.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BuildRejectionAndScaffoldNextStepsExplainReviewAndRestartWithBothFlags(bool safe)
    {
        string prefix = safe ? "safe" : "etabs";
        var spec = safe ? CsiProductSpec.Safe : CsiProductSpec.Etabs;
        string? rejection = McpSafetyPolicy.ReadOnly.AuthorizeLegacy(
            $"{prefix}_build_and_verify_plugin",
            new JsonObject { ["project_path"] = @"C:\scratch\Demo\Demo.csproj" },
            () => new EtabsStatus(false, "", false));
        Assert.NotNull(rejection);
        Assert.Contains("review", rejection, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("restart", rejection, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("--plugin-workspace", rejection, StringComparison.Ordinal);
        Assert.Contains("--trusted-plugin-project", rejection, StringComparison.Ordinal);

        string root = Path.Combine(Path.GetTempPath(), $"GateMsg_{prefix}_{Guid.NewGuid():N}");
        try
        {
            var builder = new CsiPluginBuilderTools(new FakeEtabsAdapter(), spec);
            string json = builder.ScaffoldNativePlugin("GateDemo", root, includeStandaloneLauncher: false);
            using var doc = JsonDocument.Parse(json);
            Assert.Equal("ok", doc.RootElement.GetProperty("status").GetString());
            string nextSteps = doc.RootElement.GetProperty("data").GetProperty("next_steps").GetRawText();
            Assert.Contains("review", nextSteps, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("restart", nextSteps, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("--plugin-workspace", nextSteps, StringComparison.Ordinal);
            Assert.Contains("--trusted-plugin-project", nextSteps, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
