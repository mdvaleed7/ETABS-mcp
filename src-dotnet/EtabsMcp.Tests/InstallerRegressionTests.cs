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

    [Theory]
    [InlineData("claude")]
    [InlineData("claudecode")]
    [InlineData("codex")]
    [InlineData("gemini")]
    [InlineData("antigravity")]
    [InlineData("cursor")]
    public void BothServersPreserveDistinctSnapshotsAndScopedUninstall(string id)
    {
        var targets = McpClientInstaller.GetDefaultTargets(
            Path.Combine(_root.FullName, "home"), Path.Combine(_root.FullName, "roaming"));
        var target = Assert.Single(targets, t => t.Id == id);
        Assert.StartsWith(_root.FullName + Path.DirectorySeparatorChar, target.ConfigPath);
        Directory.CreateDirectory(Path.GetDirectoryName(target.ConfigPath)!);
        const string key = "unrelated";
        string original = target.Format == McpConfigFormat.CodexToml
            ? "[mcp_servers.unrelated]\ncommand = \"original\"\n"
            : """{"mcpServers":{"unrelated":{"command":"original"}},"unrelatedFeature":true}""";
        File.WriteAllText(target.ConfigPath, original);

        var etabs = McpClientInstaller.ConfigureClient(target, Path.Combine(_root.FullName, "etabs-mcp.exe"), "etabs");
        string afterEtabs = File.ReadAllText(target.ConfigPath);
        var safe = McpClientInstaller.ConfigureClient(target, Path.Combine(_root.FullName, "safe-mcp.exe"), "csi-safe");
        string afterSafe = File.ReadAllText(target.ConfigPath);
        Assert.True(etabs.Success, etabs.Error);
        Assert.True(safe.Success, safe.Error);
        Assert.NotNull(etabs.BackupPath);
        Assert.NotNull(safe.BackupPath);
        Assert.NotEqual(etabs.BackupPath, safe.BackupPath);
        Assert.Equal(original, File.ReadAllText(etabs.BackupPath));
        Assert.Equal(afterEtabs, File.ReadAllText(safe.BackupPath));
        Assert.True(McpClientInstaller.IsConfigured(target, key));
        Assert.True(McpClientInstaller.IsConfigured(target, "etabs"));
        Assert.True(McpClientInstaller.IsConfigured(target, "csi-safe"));

        Assert.Equal(0, McpClientInstaller.RunInteractiveWizard(
            ["--uninstall", "--clients", id], McpInstallerProfile.Safe, targets));
        Assert.False(McpClientInstaller.IsConfigured(target, "csi-safe"));
        Assert.True(McpClientInstaller.IsConfigured(target, "etabs"));
        Assert.True(McpClientInstaller.IsConfigured(target, key));
        Assert.All(targets.Where(t => t.Id != id), t => Assert.False(File.Exists(t.ConfigPath)));

        var backups = Directory.GetFiles(Path.GetDirectoryName(target.ConfigPath)!, Path.GetFileName(target.ConfigPath) + ".bak.*");
        Assert.Equal(3, backups.Length);
        string rollback = Assert.Single(backups, b => b != etabs.BackupPath && b != safe.BackupPath);
        File.Copy(rollback, target.ConfigPath, overwrite: true);
        Assert.Equal(afterSafe, File.ReadAllText(target.ConfigPath));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(target.ConfigPath)!, "*.tmp.*"));
    }

    [Theory]
    [InlineData("--install --clients")]
    [InlineData("--install --clients --all")]
    [InlineData("--install --clients codex,typo")]
    [InlineData("--install --all --clients codex")]
    [InlineData("--install --clients codex --clients cursor")]
    public void InvalidClientSelectionNeverWritesConfig(string args)
    {
        var targets = McpClientInstaller.GetDefaultTargets(_root.FullName, _root.FullName);
        Assert.Equal(1, McpClientInstaller.RunInteractiveWizard(args.Split(' '), McpInstallerProfile.Etabs, targets));
        Assert.Empty(_root.GetFileSystemInfos());
    }

    public void Dispose() => _root.Delete(recursive: true);
}