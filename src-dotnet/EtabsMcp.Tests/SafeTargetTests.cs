using System.Security.Cryptography;
using System.Text.Json.Nodes;
using EtabsMcp.Server;
using Xunit;
namespace EtabsMcp.Tests;

public sealed class SafeTargetTests
{
    private static string[] Args(string file) => new[]{"--stdio","--no-auto-attach","--safe-target-pid","36940","--safe-target-start-ticks","639335307302780728","--safe-target-model",file,"--safe-target-sha256",new string('A',64),"--safe-target-units","kN_m_C","--safe-target-locked","true"};
    [Fact]
    public void CompleteStartupGuardOnly()
    {
        var args=Args(Path.GetFullPath("witness.fdb"));
        var t=SafeSessionTarget.Parse(args,true)!;
        Assert.Equal(36940,t.ProcessId);
        Assert.True(t.Locked);
        Assert.Throws<ArgumentException>(()=>SafeSessionTarget.Parse(args,false));
        Assert.Throws<ArgumentException>(()=>SafeSessionTarget.Parse(args.Skip(1).Skip(1).ToArray(),true));
        Assert.Throws<ArgumentException>(()=>SafeSessionTarget.Parse(args.Take(args.Length-2).ToArray(),true));
        Assert.Throws<ArgumentException>(()=>SafeSessionTarget.Parse(args.Concat(new[]{"--safe-target-pid","1"}).ToArray(),true));
        Assert.Throws<ArgumentException>(()=>SafeSessionTarget.Parse(args.Concat(new[]{"--write-model-copy","bad"}).ToArray(),true));
        Assert.Throws<ArgumentException>(()=>SafeSessionTarget.Parse(args.Concat(new[]{"--plugin-workspace","bad"}).ToArray(),true));
        Assert.Null(SafeSessionTarget.Parse(new[]{"--stdio","--no-auto-attach"},true));
    }
    [Fact]
    public void TargetPolicyNoSelectionOrWrites()
    {
        var p=McpSafetyPolicy.FromArguments(Args(Path.GetFullPath("witness.fdb")),true);
        Func<EtabsStatus> never=()=>throw new Exception("No status query expected");
        var server=new SafeMcpStdioServer(new SafeToolHandlers(new FakeEtabsAdapter(),autoAttach:false),p);
        var list=JsonNode.Parse(server.HandleMessage("""{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""")!)!["result"]!["tools"]!.AsArray();
        Assert.Equal(new[]{"safe_connect","safe_get_status","safe_get_model_context"},list.Select(x=>x!["name"]!.GetValue<string>()));
        Assert.Null(p.AuthorizeLegacy("safe_connect",new JsonObject(),never));
        Assert.Null(p.AuthorizeLegacy("safe_get_model_context",new JsonObject(),never));
        Assert.Null(p.AuthorizeLegacy("safe_get_status",new JsonObject(),never));
        foreach(string method in new[]{"safe_setup_results","safe_run_analysis","safe_call_api","safe_new_model","safe_get_table_data","safe_build_and_verify_plugin"})
            Assert.NotNull(p.AuthorizeLegacy(method,new JsonObject(),never));
        Assert.NotNull(p.AuthorizeLegacy("safe_connect",new JsonObject{{"launch_if_needed",true}},never));
    }
    [Fact]
    public void ExactSavedFingerprintAndIdentityRejectMismatch()
    {
        string file=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".fdb");
        try
        {
            File.WriteAllText(file,"disposable offline fixture, not CSI model");
            var t=SafeSessionTarget.Parse(Args(file),true)! with {Sha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))};
            t.VerifyFile();
            var s=new EtabsStatus(true,file,true,"22.7",22,"AttachedToExistingPid:36940","kN_m_C");
            t.VerifyStatus(s);
            Assert.Throws<InvalidOperationException>(()=>t.VerifyStatus(s with{ModelFile=Path.ChangeExtension(file,"$sf")}));
            Assert.Throws<InvalidOperationException>(()=>t.VerifyStatus(s with{MajorVersion=23}));
            Assert.Throws<InvalidOperationException>(()=>t.VerifyStatus(s with{PresentUnits="N_mm_C"}));
            Assert.Throws<InvalidOperationException>(()=>t.VerifyStatus(s with{ModelIsLocked=false}));
            File.AppendAllText(file,"stale");
            Assert.Throws<InvalidOperationException>(t.VerifyFile);
        }
        finally{File.Delete(file);}
    }
    [Fact]
    public void LegacySelectionRequiresUniqueRoster()
    {
        Assert.Equal(7,SafeProcessIdentity.UniquePid(new[]{7}));
        Assert.Throws<InvalidOperationException>(()=>SafeProcessIdentity.UniquePid(Array.Empty<int>()));
        Assert.Throws<InvalidOperationException>(()=>SafeProcessIdentity.UniquePid(new[]{7,8}));
    }
}
