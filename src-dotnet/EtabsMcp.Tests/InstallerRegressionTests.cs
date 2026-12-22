using System.Text.Json.Nodes;
using EtabsMcp.Server;
using Xunit;

namespace EtabsMcp.Tests;

public sealed class InstallerRegressionTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("OptiStructInstallerTest-");

    [Fact]
    public void AntigravityUsesCanonicalConfigEvenWhenOldInstallerConfigExists()
    {
        string legacy = Path.Combine(_root.FullName, ".gemini", "antigravity", "mcp_config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(legacy)!);
        File.WriteAllText(legacy, """{"mcpServers":{"old":{"command":"old","args":[]}}}""");
        var target = Assert.Single(McpClientInstaller.GetDefaultTargets(_root.FullName, _root.FullName),
            t => t.Id == "antigravity");
        Assert.Equal(Path.Combine(_root.FullName, ".gemini", "config", "mcp_config.json"), target.ConfigPath);
        string original = File.ReadAllText(legacy);
        string exe = Path.Combine(_root.FullName, "safe-mcp.exe");
        Assert.True(McpClientInstaller.ConfigureClient(target, exe, "csi-safe").Success);
        var entry = JsonNode.Parse(File.ReadAllText(target.ConfigPath))!["mcpServers"]!["csi-safe"]!;
        Assert.Equal(exe, entry["command"]!.GetValue<string>());
        Assert.Empty(entry["args"]!.AsArray());
        Assert.Equal(original, File.ReadAllText(legacy));
    }

    [Theory]
    [InlineData(McpConfigFormat.JsonMcpServers)]
    [InlineData(McpConfigFormat.CodexToml)]
    public void RemovingSafeLeavesEtabsAndUnrelatedConfigIntact(McpConfigFormat format)
    {
        var target = new McpClientTarget("test", "Test", Path.Combine(_root.FullName, "config"), format);
        string original = format == McpConfigFormat.JsonMcpServers
            ? """{"mcpServers":{"unrelated":{"command":"original"}}}"""
            : "[mcp_servers.unrelated]\ncommand = \"original\"\n";
        File.WriteAllText(target.ConfigPath, original);
        Assert.True(McpClientInstaller.ConfigureClient(target, Path.Combine(_root.FullName, "safe-mcp.exe"), "csi-safe").Success);
        Assert.True(McpClientInstaller.ConfigureClient(target, Path.Combine(_root.FullName, "etabs-mcp.exe"), "etabs").Success);
        Assert.True(McpClientInstaller.IsConfigured(target, "csi-safe"));
        Assert.Equal(0, McpClientInstaller.RunInteractiveWizard(["--uninstall", "--all"], McpInstallerProfile.Safe, [target]));
        Assert.False(McpClientInstaller.IsConfigured(target, "csi-safe"));
        Assert.True(McpClientInstaller.IsConfigured(target, "etabs"));
        Assert.True(McpClientInstaller.IsConfigured(target, "unrelated"));
    }

    [Fact]
    public void UninstallFailureIsNonzeroAndDoesNotOverwriteMalformedConfig()
    {
        const string invalidJson = "{not valid JSON";
        var target = new McpClientTarget("test", "Test", Path.Combine(_root.FullName, "config.json"), McpConfigFormat.JsonMcpServers);
        File.WriteAllText(target.ConfigPath, invalidJson);
        Assert.Equal(1, McpClientInstaller.RunInteractiveWizard(["--uninstall", "--all"], McpInstallerProfile.Safe, [target]));
        Assert.Equal(invalidJson, File.ReadAllText(target.ConfigPath));
    }

    public void Dispose() => _root.Delete(recursive: true);
}