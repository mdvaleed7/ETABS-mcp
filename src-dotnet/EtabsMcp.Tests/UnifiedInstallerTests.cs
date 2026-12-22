using EtabsMcp.Server;
using Xunit;
namespace EtabsMcp.Tests;
public sealed class UnifiedInstallerTests : IDisposable
{
    private readonly DirectoryInfo root=Directory.CreateTempSubdirectory("OptiStructUnifiedQA-");
    [Fact]
    public void BothPayloads_AllSixClients_AndScopedUninstall()
    {
        var targets=McpClientInstaller.GetDefaultTargets(Path.Combine(root.FullName,"home"),Path.Combine(root.FullName,"roaming"));
        foreach(var t in targets)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(t.ConfigPath)!);
            File.WriteAllText(t.ConfigPath,t.Format==McpConfigFormat.CodexToml?"[mcp_servers.unrelated]\ncommand = \"original\"\n":"""{"mcpServers":{"unrelated":{"command":"original"}},"extra":true}""");
        }
        string etabs=Path.Combine(root.FullName,"ETABS-MCP","etabs-mcp.exe"),safe=Path.Combine(root.FullName,"CSI-SAFE-MCP","safe-mcp.exe");
        byte[] e=[1,2,3],s=[4,5,6];
        var one=UnifiedInstaller.Apply(McpInstallerProfile.Etabs,targets,etabs,e);
        Assert.True(one.Success,string.Join("\n",one.Messages));
        Assert.True(UnifiedInstaller.Apply(McpInstallerProfile.Safe,targets,safe,s).Success);
        Assert.Equal(e,File.ReadAllBytes(etabs)); Assert.Equal(s,File.ReadAllBytes(safe));
        foreach(var t in targets) { Assert.True(McpClientInstaller.IsConfigured(t,"etabs"));Assert.True(McpClientInstaller.IsConfigured(t,"csi-safe"));Assert.True(McpClientInstaller.IsConfigured(t,"unrelated")); }
        var chosen=targets.Single(t=>t.Id=="codex");
        Assert.True(UnifiedInstaller.Apply(McpInstallerProfile.Safe,[chosen],safe,null).Success);
        Assert.False(McpClientInstaller.IsConfigured(chosen,"csi-safe"));
        Assert.True(McpClientInstaller.IsConfigured(chosen,"etabs"));Assert.True(McpClientInstaller.IsConfigured(chosen,"unrelated"));
        Assert.All(targets.Where(t=>t!=chosen),t=>Assert.True(McpClientInstaller.IsConfigured(t,"csi-safe")));
        Assert.True(File.Exists(safe));
    }
    [Fact]
    public void InvalidConfigPreflight_NoBinaryOrRegistrationWrites()
    {
        var t=new McpClientTarget("a","a",Path.Combine(root.FullName,"bad.json"),McpConfigFormat.JsonMcpServers);
        File.WriteAllText(t.ConfigPath,"""{"mcpServers":["unexpected"]}""");
        string dst=Path.Combine(root.FullName,"setup","etabs-mcp.exe");
        Assert.False(UnifiedInstaller.Apply(McpInstallerProfile.Etabs,[t],dst,[1]).Success);
        Assert.False(File.Exists(dst));Assert.Equal("""{"mcpServers":["unexpected"]}""",File.ReadAllText(t.ConfigPath));
    }
    [Fact]
    public void FailedSecondRegistration_RollsBackFirstAndPreviousBinary()
    {
        var good=new McpClientTarget("a","a",Path.Combine(root.FullName,"good.json"),McpConfigFormat.JsonMcpServers);
        const string original="""{"mcpServers":{"unrelated":{"command":"original"}}}""";File.WriteAllText(good.ConfigPath,original);
        string obstruction=Path.Combine(root.FullName,"not-directory");File.WriteAllText(obstruction,"sentinel");
        var blocked=new McpClientTarget("b","b",Path.Combine(obstruction,"config.json"),McpConfigFormat.JsonMcpServers);
        string dst=Path.Combine(root.FullName,"etabs-mcp.exe");File.WriteAllBytes(dst,[9,8]);
        var r=UnifiedInstaller.Apply(McpInstallerProfile.Etabs,[good,blocked],dst,[1,2,3]);
        Assert.False(r.Success);
        Assert.Equal(original,File.ReadAllText(good.ConfigPath));Assert.Equal(new byte[]{9,8},File.ReadAllBytes(dst));
        Assert.Single(Directory.GetFiles(root.FullName,"etabs-mcp.exe.bak.*"));Assert.Equal("sentinel",File.ReadAllText(obstruction));
    }
    [Fact] public void EmptySelectionNeverWrites()
    {
        Assert.False(UnifiedInstaller.Apply(McpInstallerProfile.Etabs,[],Path.Combine(root.FullName,"etabs.exe"),[1]).Success);
        Assert.Empty(root.GetFileSystemInfos());
    }
    public void Dispose()=>root.Delete(true);
}
