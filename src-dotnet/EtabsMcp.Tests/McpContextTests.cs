using System.Text;
using System.Text.Json;
using EtabsMcp.Server;
using Xunit;
using Xunit.Abstractions;

namespace EtabsMcp.Tests;

public sealed class McpContextTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProfilesPreserveDefaultAndEnforceAdvertisedScope(bool safe)
    {
        var adapter = new FakeEtabsAdapter();
        var product = safe ? "safe" : "etabs";
        Func<string, string?> Server(McpToolProfile profile) => safe
            ? new SafeMcpStdioServer(new SafeToolHandlers(adapter), profile: profile).HandleMessage
            : new McpStdioServer(new EtabsToolHandlers(adapter), profile: profile).HandleMessage;
        string Request(string method, object parameters) => JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method, @params = parameters });
        var list = Request("tools/list", new { });
        string all = Server(McpToolProfile.All)(list)!;
        string review = Server(McpToolProfile.Review)(list)!;
        string results = Server(McpToolProfile.Results)(list)!;
        JsonElement[] Tools(string payload) => JsonSerializer.Deserialize<JsonElement>(payload).GetProperty("result").GetProperty("tools").EnumerateArray().ToArray();
        string[] Names(string payload) => Tools(payload).Select(t => t.GetProperty("name").GetString()!).ToArray();
        Assert.Equal(safe ? 62 : 78, Names(all).Length);
        Assert.Equal(Names(all).Length, Names(all).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(Names(review).Length, Names(review).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(Names(results).Length, Names(results).Distinct(StringComparer.Ordinal).Count());
        Assert.All(Names(results), n => Assert.Contains(n, Names(review)));
        Assert.All(Names(review), n => Assert.Contains(n, Names(all)));
        Assert.Contains(product + "_connect", Names(results));
        Assert.Contains(product + "_get_status", Names(results));
        Assert.Contains(product + "_get_table_data", Names(results));
        Assert.DoesNotContain(product + "_delete_object", Names(review));
        Assert.DoesNotContain(product + "_call_api", Names(results));
        Assert.DoesNotContain(product + "_scaffold_native_plugin", Names(review));
        Assert.True(Encoding.UTF8.GetByteCount(review) < Encoding.UTF8.GetByteCount(all) * .60);
        Assert.True(Encoding.UTF8.GetByteCount(results) < Encoding.UTF8.GetByteCount(all) * .45);
        foreach (var profile in new[] { McpToolProfile.Review, McpToolProfile.Results })
        {
            var handle = Server(profile);
            var blocked = JsonSerializer.Deserialize<JsonElement>(handle(Request("tools/call", new { name = product+"_delete_object", arguments = new { name="P1", object_type="Point" } }))!);
            Assert.True(blocked.GetProperty("result").GetProperty("isError").GetBoolean());
            Assert.Contains("startup profile", blocked.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString());
            var status = JsonSerializer.Deserialize<JsonElement>(handle(Request("tools/call", new { name = product+"_get_status", arguments = new { } }))!);
            Assert.False(status.GetProperty("result").GetProperty("isError").GetBoolean());
            var blockedLaunch = JsonSerializer.Deserialize<JsonElement>(handle(Request("tools/call", new { name = product+"_connect", arguments = new { launch_if_needed=true } }))!);
            Assert.True(blockedLaunch.GetProperty("result").GetProperty("isError").GetBoolean());
            Assert.DoesNotContain("startup profile", blockedLaunch.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString());
        }
        Assert.Empty(adapter.ComCalls);
        output.WriteLine($"{product}: full {Names(all).Length} tools / {Encoding.UTF8.GetByteCount(all)} bytes; review {Names(review).Length} / {Encoding.UTF8.GetByteCount(review)}; results {Names(results).Length} / {Encoding.UTF8.GetByteCount(results)}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResourcesAreStaticOnDemandAndStrict(bool safe)
    {
        var adapter = new FakeEtabsAdapter();
        var product = safe ? "safe" : "etabs";
        Func<string,string?> handle = safe
            ? new SafeMcpStdioServer(new SafeToolHandlers(adapter), profile: McpToolProfile.Results).HandleMessage
            : new McpStdioServer(new EtabsToolHandlers(adapter), profile: McpToolProfile.Results).HandleMessage;
        JsonElement Call(string method, object parameters) => JsonSerializer.Deserialize<JsonElement>(handle(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method, @params = parameters }))!);
        var init = Call("initialize", new { }).GetProperty("result");
        Assert.False(init.GetProperty("capabilities").GetProperty("resources").GetProperty("subscribe").GetBoolean());
        Assert.Contains("profile=results", init.GetProperty("instructions").GetString());
        var list = Call("resources/list", new { }).GetProperty("result").GetProperty("resources");
        Assert.Equal(3, list.GetArrayLength());
        if(!safe)
        {
            var workflow=Call("resources/read",new {uri="optistruct://etabs/workflow"}).GetProperty("result").GetProperty("contents")[0].GetProperty("text").GetString();
            Assert.Contains("Modeling preflight",workflow);
            Assert.Contains("dry-run",workflow);
            Assert.Contains("read back",workflow);
            Assert.Contains("NOT_CHECKED",workflow);
            Assert.Contains("no solve or unlock without authorization",workflow);
        }
        foreach (var item in list.EnumerateArray())
        {
            var uri = item.GetProperty("uri").GetString();
            var resource = Call("resources/read", new { uri }).GetProperty("result").GetProperty("contents")[0];
            Assert.Equal(uri, resource.GetProperty("uri").GetString());
            Assert.Equal("text/plain", resource.GetProperty("mimeType").GetString());
            Assert.NotEmpty(resource.GetProperty("text").GetString()!);
        }
        Assert.Equal(-32002, Call("resources/read", new { uri = "file:///C:/Windows/System.ini" }).GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(-32002, Call("resources/read", new { uri = "optistruct://" + (safe ? "etabs" : "safe") + "/workflow" }).GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(-32602, Call("resources/read", new { uri = 3 }).GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(-32602, Call("resources/list", new { cursor = "unknown" }).GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(0, Call("resources/templates/list", new { }).GetProperty("result").GetProperty("resourceTemplates").GetArrayLength());
        Assert.Empty(adapter.ComCalls);
    }

    [Fact]
    public void ParseToolProfilesIsExplicit()
    {
        Assert.Equal(McpToolProfile.All, McpContext.ParseProfile([]));
        Assert.Equal(McpToolProfile.Review, McpContext.ParseProfile(["--stdio", "--tool-profile", "review"]));
        Assert.Equal(McpToolProfile.Results, McpContext.ParseProfile(["--tool-profile", "results"]));
        Assert.Throws<ArgumentException>(() => McpContext.ParseProfile(["--tool-profile"]));
        Assert.Throws<ArgumentException>(() => McpContext.ParseProfile(["--tool-profile", "review", "--tool-profile", "all"]));
        Assert.Throws<ArgumentException>(() => McpContext.ParseProfile(["--tool-profile", "anything"]));
    }
}
