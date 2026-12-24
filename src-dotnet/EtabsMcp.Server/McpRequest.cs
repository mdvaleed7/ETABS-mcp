using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace EtabsMcp.Server;

internal static class McpRequest
{
    internal static readonly string ServerVersion = typeof(McpRequest).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
        .InformationalVersion.Split('+')[0];

    internal static bool TryReadEnvelope(JsonNode? root, out string method, out JsonNode? id, out JsonNode? parameters)
    {
        method = "";
        id = null;
        parameters = null;
        if (root is not JsonObject request ||
            !IsString(request["jsonrpc"], out string protocol) || protocol != "2.0" ||
            !IsString(request["method"], out method) || string.IsNullOrWhiteSpace(method))
            return false;

        var requestId = request["id"];
        if (request.ContainsKey("id") && !IsString(requestId, out _) &&
            !(requestId is JsonValue idValue && idValue.TryGetValue<long>(out _)))
            return false;

        id = requestId?.DeepClone();
        parameters = request["params"];
        return true;
    }

    internal static bool IsString(JsonNode? node, out string text)
    {
        text = "";
        if (node is not JsonValue value || !value.TryGetValue<string>(out var result) || result is null)
            return false;
        text = result;
        return true;
    }

    internal static Dictionary<string, JsonElement> ToolSchemas(object[] tools) =>
        JsonSerializer.SerializeToElement(tools).EnumerateArray().ToDictionary(
            tool => tool.GetProperty("name").GetString()!,
            tool => tool.GetProperty("inputSchema"), StringComparer.Ordinal);

    internal static bool ValidToolCall(JsonNode? parameters, IReadOnlyDictionary<string, JsonElement> schemas)
    {
        if (parameters is not JsonObject call || !IsString(call["name"], out var name) ||
            string.IsNullOrWhiteSpace(name) ||
            (call.ContainsKey("arguments") && call["arguments"] is not JsonObject))
            return false;
        if (!schemas.TryGetValue(name, out var schema))
            return true; // Retain the existing unknown-tool result contract.
        return MatchesSchema(call["arguments"] ?? new JsonObject(), schema);
    }

    // The seven development tools accept only documented arguments. Preserve older modelling clients.
    internal static bool IsPluginTool(string name) => name[(name.IndexOf('_') + 1)..] is
        "inspect_oapi_dll" or "inspect_table_schema" or "scaffold_native_plugin" or "build_and_verify_plugin" or
        "get_plugin_dev_guide" or "wpfui_list_controls" or "wpfui_get_snippet";

    private static bool MatchesSchema(JsonNode? node, JsonElement schema)
    {
        switch (schema.GetProperty("type").GetString())
        {
            case "object":
                if (node is not JsonObject obj) return false;
                if (schema.TryGetProperty("required", out var required) &&
                    required.EnumerateArray().Any(key => !obj.ContainsKey(key.GetString()!)))
                    return false;
                if (schema.TryGetProperty("properties", out var properties))
                    foreach (var property in obj)
                        if (properties.TryGetProperty(property.Key, out var expected)
                            ? !MatchesSchema(property.Value, expected)
                            : schema.TryGetProperty("additionalProperties", out var allowed) && allowed.ValueKind == JsonValueKind.False)
                            return false;
                return true;
            case "array":
                return node is JsonArray array &&
                    (!schema.TryGetProperty("items", out var items) ||
                        array.All(item => MatchesSchema(item, items)));
            case "string":
                return IsString(node, out var text) && (!schema.TryGetProperty("enum", out var options) ||
                    options.EnumerateArray().Any(option => option.GetString() == text));
            case "integer":
                return node is JsonValue integer && integer.TryGetValue<int>(out _);
            case "number":
                return node is JsonValue number && number.TryGetValue<double>(out double value) &&
                    double.IsFinite(value);
            case "boolean":
                return node is JsonValue boolean && boolean.TryGetValue<bool>(out _);
            default:
                return true;
        }
    }
}
