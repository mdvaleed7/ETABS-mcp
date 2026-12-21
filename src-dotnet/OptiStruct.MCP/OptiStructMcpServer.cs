using System.Text.Json;
using System.Text.Json.Nodes;
using EtabsMcp.Server;
using OptiStruct.Application.Audit;

namespace OptiStruct.MCP;

/// <summary>
/// Unified JSON-RPC 2.0 MCP stdio server for OptiStruct ETABS (zero WPF dependency).
/// Serves BOTH all 31 structured OptiStruct tools (with SI units, dry-run & audit trail)
/// AND all 77 legacy ETABS-MCP tools for 100% backward compatibility.
/// </summary>
public sealed class OptiStructMcpServer
{
    private readonly OptiStructToolRegistry _registry;
    private readonly McpStdioServer? _legacyServer;

    public OptiStructMcpServer(OptiStructToolRegistry registry, McpStdioServer? legacyServer = null)
    {
        _registry = registry;
        _legacyServer = legacyServer;
    }

    public async Task RunAsync(TextReader input, TextWriter output, CancellationToken ct = default)
    {
        while (!ct.IsCancellationRequested)
        {
            string? line = await input.ReadLineAsync(ct).ConfigureAwait(false);
            if (line is null) break;
            if (string.IsNullOrWhiteSpace(line)) continue;
            string? response = await HandleMessageAsync(line, ct).ConfigureAwait(false);
            if (response is not null)
            {
                await output.WriteLineAsync(response).ConfigureAwait(false);
                await output.FlushAsync(ct).ConfigureAwait(false);
            }
        }
    }

    public async Task<string?> HandleMessageAsync(string rawJson, CancellationToken ct = default)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(rawJson.TrimStart('\uFEFF')); }
        catch { return JsonError(null, -32700, "Parse error"); }

        if (root is not JsonObject req) return JsonError(null, -32600, "Invalid Request");
        string? method = req["method"]?.GetValue<string>();
        JsonNode? id = req["id"]?.DeepClone();
        if (id is null) return null; // notification

        return method switch
        {
            "initialize" => JsonResult(id, new
            {
                protocolVersion = "2024-11-05",
                capabilities = new { tools = new { listChanged = false } },
                serverInfo = new { name = "optistruct-etabs-mcp", version = "1.0.0" }
            }),
            "ping" => JsonResult(id, new { }),
            "tools/list" => JsonResult(id, new { tools = BuildCombinedToolList() }),
            "tools/call" => await HandleToolCallAsync(id, req["params"] as JsonObject, ct).ConfigureAwait(false),
            _ => JsonError(id, -32601, $"Method not found: {method}")
        };
    }

    public object[] BuildCombinedToolList()
    {
        var list = new List<object>();
        foreach (var t in _registry.GetToolDefinitions())
        {
            list.Add(new
            {
                name = t.Name,
                description = $"[{t.Group} | {(t.Mode == OperationMode.ReadOnly ? "READ-ONLY" : "MODIFIES MODEL")}{(t.SupportsDryRun ? " | DRY-RUN" : "")} | Units: {t.Units}] {t.Description}",
                inputSchema = t.InputSchema
            });
        }
        if (_legacyServer is not null)
            list.AddRange(McpStdioServer.BuildToolList());
        return list.ToArray();
    }

    private async Task<string> HandleToolCallAsync(JsonNode id, JsonObject? p, CancellationToken ct)
    {
        string name = p?["name"]?.GetValue<string>() ?? "";
        var args = p?["arguments"] as JsonObject ?? new JsonObject();

        if (name.StartsWith("optistruct_", StringComparison.Ordinal))
        {
            string payload = await _registry.ExecuteAsync(name, args, ct).ConfigureAwait(false);
            return JsonResult(id, new
            {
                content = new[] { new { type = "text", text = payload } },
                isError = payload.Contains("\"status\":\"error\"", StringComparison.Ordinal)
            });
        }

        if (_legacyServer is not null)
        {
            string forwarded = JsonSerializer.Serialize(new { jsonrpc = "2.0", id, method = "tools/call", @params = new { name, arguments = args } });
            return _legacyServer.HandleMessage(forwarded) ?? JsonError(id, -32603, "Legacy handler returned null.");
        }

        return JsonResult(id, new
        {
            content = new[] { new { type = "text", text = JsonSerializer.Serialize(new { status = "error", error = $"Unknown tool '{name}'." }) } },
            isError = true
        });
    }

    private static string JsonResult(JsonNode id, object result) =>
        JsonSerializer.Serialize(new { jsonrpc = "2.0", id, result });

    private static string JsonError(JsonNode? id, int code, string message) =>
        JsonSerializer.Serialize(new { jsonrpc = "2.0", id, error = new { code, message } });
}
