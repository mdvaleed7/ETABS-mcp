using System.Text.Json;
using EtabsMcp.Server;
using Xunit;

namespace EtabsMcp.Tests;

public sealed class McpProtocolTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidRequestsReportErrorsWithoutStoppingTransport(bool safe)
    {
        var adapter = new FakeEtabsAdapter();
        var etabs = new McpStdioServer(new EtabsToolHandlers(adapter));
        var safeServer = new SafeMcpStdioServer(new SafeToolHandlers(adapter));
        string prefix = safe ? "safe" : "etabs";
        using var input = new StringReader(string.Join("\n", new[]
        {
            "{",
            """{"jsonrpc":"2.0","method":1}""",
            """{"jsonrpc":"1.0","method":"ping","id":1}""",
            """{"jsonrpc":"2.0","method":"ping","id":null}""",
            """{"jsonrpc":"2.0","method":"notifications/initialized"}""",
            """{"jsonrpc":"2.0","method":"tools/call","id":2,"params":{"name":3}}""",
            """{"jsonrpc":"2.0","method":"tools/call","id":3,"params":{"name":"PREFIX_new_model","arguments":{"num_bays_x":"2"}}}""".Replace("PREFIX", prefix, StringComparison.Ordinal),
            """{"jsonrpc":"2.0","method":"tools/call","id":4,"params":{"name":"PREFIX_open_model","arguments":{}}}""".Replace("PREFIX", prefix, StringComparison.Ordinal),
            """{"jsonrpc":"2.0","method":"unrecognized","id":"unknown"}""",
            """{"jsonrpc":"2.0","method":"ping","id":"after-errors"}""",
            """{"jsonrpc":"2.0","method":"initialize","id":5,"params":{}}""",
            """{"jsonrpc":"2.0","method":"tools/list","id":6}""",
        }));
        using var output = new StringWriter();
        if (safe) await safeServer.RunAsync(input, output);
        else await etabs.RunAsync(input, output);

        var replies = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonSerializer.Deserialize<JsonElement>(line)).ToArray();
        Assert.Equal(11, replies.Length);
        Assert.Equal(new[] { -32700, -32600, -32600, -32600, -32602, -32602, -32602, -32601 },
            replies.Take(8).Select(reply => reply.GetProperty("error").GetProperty("code").GetInt32()).ToArray());
        Assert.Equal("after-errors", replies[8].GetProperty("id").GetString());
        Assert.True(replies[8].TryGetProperty("result", out _));
        Assert.Equal("2.1.0", replies[9].GetProperty("result").GetProperty("serverInfo").GetProperty("version").GetString());
        Assert.Equal(safe ? 61 : 77, replies[10].GetProperty("result").GetProperty("tools").GetArrayLength());
    }
}
