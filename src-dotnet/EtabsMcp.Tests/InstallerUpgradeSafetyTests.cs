using System.Text.Json.Nodes;
using EtabsMcp.Server;
using Tomlyn;
using Tomlyn.Model;
using Xunit;

namespace EtabsMcp.Tests;

public sealed class InstallerUpgradeSafetyTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("OptiStruct-Upgrade-QA-");

    [Fact]
    public void JsonUpgradePreservesArgumentsEnvironmentAndClientPolicy()
    {
        const string original = """
        {"mcpServers":{"etabs":{"command":"old","args":["--stdio","--no-auto-attach"],"env":{"A":"fixture"},"timeout":30,"trust":false},"unrelated":{"command":"other"}}}
        """;
        var updated = JsonNode.Parse(McpClientInstaller.UpsertJsonMcpServer(original, "etabs", "new"))!["mcpServers"]!;
        var old = JsonNode.Parse(original)!["mcpServers"]!;
        Assert.Equal("new", updated["etabs"]!["command"]!.GetValue<string>());
        foreach(string key in new[]{"args","env","timeout","trust"})
            Assert.True(JsonNode.DeepEquals(old["etabs"]![key], updated["etabs"]![key]));
        Assert.True(JsonNode.DeepEquals(old["unrelated"], updated["unrelated"]));
    }

    [Fact]
    public void TomlUpgradePreservesQuotedTableWithNestedPolicyAndMultilineUnrelatedData()
    {
        const string original = """"
        note = """
        [mcp_servers.etabs]
        command = "literal, not a table"
        """
        [mcp_servers."etabs"]
        command = "old" # keep command note
        args = ["--stdio", "--no-auto-attach"]
        startup_timeout_sec = 15
        enabled = false
        [mcp_servers."etabs".env]
        TEST = "fixture"
        [mcp_servers.other]
        command = "unchanged"
        """";
        string text = McpClientInstaller.UpsertCodexTomlServer(original, "etabs", @"C:\Temp\ETABS test.exe");
        var parsed = TomlSerializer.Deserialize<TomlTable>(text)!;
        var servers = (TomlTable)parsed["mcp_servers"]!;
        var entry = (TomlTable)servers["etabs"]!;
        Assert.Equal(@"C:\Temp\ETABS test.exe", entry["command"]);
        Assert.Equal(new object?[]{"--stdio","--no-auto-attach"}, ((TomlArray)entry["args"]!).ToArray());
        Assert.Equal(15L, entry["startup_timeout_sec"]);
        Assert.Equal(false, entry["enabled"]);
        Assert.Equal("fixture", ((TomlTable)entry["env"]!)["TEST"]);
        Assert.Equal("unchanged", ((TomlTable)servers["other"]!)["command"]);
        Assert.Contains("literal, not a table", Assert.IsType<string>(parsed["note"]));
        Assert.Contains("keep command note", text);
    }

    [Fact]
    public void InlineTomlIsPreservedAndScopedUninstallKeepsOtherServer()
    {
        const string inline = "mcp_servers = { etabs = { command = 'old', args = ['--no-auto-attach'] }, other = { command = 'other' } }";
        string merged = McpClientInstaller.UpsertCodexTomlServer(inline, "csi-safe", "safe");
        var parsed = TomlSerializer.Deserialize<TomlTable>(merged)!;
        var servers = (TomlTable)parsed["mcp_servers"]!;
        Assert.Equal(3, servers.Count);
        Assert.Equal("safe", ((TomlTable)servers["csi-safe"]!)["command"]);
        var result = TomlSerializer.Deserialize<TomlTable>(McpClientInstaller.RemoveCodexTomlServer(merged,"csi-safe"))!;
        var remaining = (TomlTable)result["mcp_servers"]!;
        Assert.Equal(2, remaining.Count);
        Assert.Equal("old", ((TomlTable)remaining["etabs"]!)["command"]);
        Assert.Equal("other", ((TomlTable)remaining["other"]!)["command"]);
    }

    [Theory]
    [InlineData("mcp_servers = [1, 2]")]
    [InlineData("[mcp_servers.etabs]\ncommand = 'one'\ncommand = 'two'")]
    [InlineData("[mcp_servers.etabs]\nurl = 'https://example.invalid'")]
    public void UnsupportedTomlRefusesAllChanges(string original)
    {
        string f = Path.Combine(root.FullName, "config.toml");
        File.WriteAllText(f, original);
        string dst = Path.Combine(root.FullName, "bin","etabs-mcp.exe");
        var selected = new McpClientTarget("codex","Codex",f,McpConfigFormat.CodexToml);
        var result = UnifiedInstaller.Apply(McpInstallerProfile.Etabs, [selected], dst, [1,2,3]);
        Assert.False(result.Success);
        Assert.Equal(original,File.ReadAllText(f));
        Assert.False(File.Exists(dst));
        Assert.Single(Directory.GetFiles(root.FullName));
    }

    [Fact]
    public void ExplicitCodexHomeChangesOnlyCodexTarget()
    {
        string home = Path.Combine(root.FullName,"fixture-home");
        string roaming = Path.Combine(root.FullName,"roaming");
        string relocated = Path.Combine(root.FullName,"relocated-codex");
        var originals = McpClientInstaller.GetDefaultTargets(home,roaming);
        var changed = McpClientInstaller.GetDefaultTargets(home,roaming,relocated);
        Assert.Equal(Path.Combine(relocated,"config.toml"),changed.Single(t=>t.Id=="codex").ConfigPath);
        Assert.Equal(originals.Where(t=>t.Id!="codex"),changed.Where(t=>t.Id!="codex"));
        Assert.Throws<InvalidOperationException>(()=>McpClientInstaller.GetDefaultTargets(home,roaming,"relative-codex"));
    }

    public void Dispose() => root.Delete(recursive:true);
}
