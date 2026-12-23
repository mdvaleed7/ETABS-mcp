using System.Text.Json;
using System.Text.Json.Nodes;
using Tomlyn;
using Tomlyn.Model;
using EtabsMcp.Server;

// Only used by the isolated packaged diagnostic, not normal install paths.
internal static class UpgradeFixture
{
    private static readonly string[] Keys=["etabs","csi-safe"];
    private const string JsonFixture="""
        {"marker":"preserve","mcpServers":{"etabs":{"command":"fixture-old-etabs","args":["--stdio","--no-auto-attach","--tool-profile","review"],"env":{"OPTI_QA":"etabs"},"timeout":31,"trust":false},"csi-safe":{"command":"fixture-old-safe","args":["--stdio","--no-auto-attach","--tool-profile","results"],"env":{"OPTI_QA":"safe"},"timeout":47,"trust":false},"unrelated":{"command":"fixture-unrelated","args":["preserve"]}}}
        """;
    private const string TomlFixture="""
        marker = "preserve"
        [mcp_servers.etabs]
        command = "fixture-old-etabs"
        args = ["--stdio", "--no-auto-attach", "--tool-profile", "review"]
        startup_timeout_sec = 31
        enabled = false
        [mcp_servers.etabs.env]
        OPTI_QA = "etabs"
        [mcp_servers.csi-safe]
        command = "fixture-old-safe"
        args = ["--stdio", "--no-auto-attach", "--tool-profile", "results"]
        startup_timeout_sec = 47
        enabled = false
        [mcp_servers.csi-safe.env]
        OPTI_QA = "safe"
        [mcp_servers.unrelated]
        command = "fixture-unrelated"
        args = ["preserve"]
        """;

    private static string Fixture(McpClientTarget target)=>target.Format==McpConfigFormat.CodexToml?TomlFixture:JsonFixture;
    private static string Group(McpClientTarget target)=>target.Format==McpConfigFormat.CodexToml?"mcp_servers":"mcpServers";
    private static JsonNode Parse(McpClientTarget target,string text)
    {
        if(target.Format==McpConfigFormat.CodexToml)
        {
            var toml=TomlSerializer.Deserialize<TomlTable>(text)??throw new IOException("Fixture TOML parse failed.");
            return JsonSerializer.SerializeToNode(toml)??throw new IOException("Fixture TOML model unavailable.");
        }
        return JsonNode.Parse(text)??throw new IOException("Fixture JSON parse failed.");
    }

    internal static void Seed(IReadOnlyList<McpClientTarget> targets)
    {
        foreach(var target in targets)
        {
            if(!File.Exists(target.ConfigPath))throw new IOException("Fresh fixture registration missing.");
            File.WriteAllText(target.ConfigPath,Fixture(target));
        }
    }

    internal static void Verify(IReadOnlyList<McpClientTarget> targets,IReadOnlyDictionary<string,string> upgraded,
        IReadOnlySet<string> removed)
    {
        foreach(var target in targets)
        {
            var expected=Parse(target,Fixture(target));
            var servers=expected[Group(target)] as JsonObject??throw new IOException("Fixture group unavailable.");
            foreach(var key in Keys)
            {
                if(removed.Contains(key))servers.Remove(key);
                else if(upgraded.TryGetValue(key,out var command))servers[key]!["command"]=command;
            }
            var actual=Parse(target,File.ReadAllText(target.ConfigPath));
            if(!JsonNode.DeepEquals(expected,actual))
                throw new IOException("Fixture semantic mismatch in "+target.Id+"; command, custom options or unrelated registration changed.");
        }
    }
}
