using System.Text.Json;
using EtabsMcp.Server;
using Xunit;
namespace EtabsMcp.Tests;
public sealed class SafeEngineeringContextTests
{
    private static FakeEtabsAdapter Fixture()
    {
        var f=new FakeEtabsAdapter{ModelFile=@"C:\QA\SAFE_CONTEXT_NOT_FOR_CONSTRUCTION.FDB",VersionString="22.7.0",MajorVersion=22,ModelLocked=true};
        void Names(string iface,string[] v)=>f.ComHandlers[iface+".GetNameList"]=a=>{a[0]=v.Length;a[1]=(string[])v.Clone();return 0;};
        Names("PointObj",["A","B","C","D"]);Names("AreaObj",["MAT","VOID"]);Names("PropMaterial",["M30"]);
        Names("PropArea",["RAFT","PAD"]);Names("PropAreaSpring",["SOIL"]);Names("PropPointSpring",[]);
        Names("DesignConcreteSlab.DesignStrip",["A1","B1"]);Names("LoadPatterns",["DL","LL"]);Names("LoadCases",["SLS","ULS"]);Names("RespCombo",[]);
        f.ComHandlers["Analyze.GetCaseStatus"]=a=>{a[0]=2;a[1]=new[]{"ULS","SLS"};a[2]=new[]{4,1};return 0;};
        f.ComHandlers["Analyze.GetSolverOption_2"]=a=>{a[0]=1;a[1]=0;a[2]=1;a[3]="";return 0;};
        f.ComHandlers["LoadPatterns.GetLoadType"]=a=>{a[1]=1;return 0;};
        f.ComHandlers["LoadPatterns.GetSelfWTMultiplier"]=a=>{a[1]=1d;return 0;};
        f.ComHandlers["PropAreaSpring.GetAreaSpringProp"]=a=>{a[1]=0d;a[2]=0d;a[3]=25000d;a[4]=1;a[5]=1;a[6]="";return 0;};
        f.ComHandlers["AreaObj.GetOpening"]=a=>{a[1]=(string)a[0]! == "VOID";return 0;};
        f.ComHandlers["AreaObj.GetPoints"]=a=>{a[1]=4;a[2]=new[]{"A","B","C","D"};return 0;};
        f.ComHandlers["PointObj.GetCoordCartesian"]=a=>{var p=(string)a[0]!;a[1]=p is "B" or "C"?4d:0d;a[2]=p is "C" or "D"?3d:0d;a[3]=0d;return 0;};
        f.ComHandlers["AreaObj.GetProperty"]=a=>{a[1]="RAFT";return 0;};
        f.ComHandlers["PropArea.GetSlab"]=a=>{a[1]=5;a[2]=2;a[3]="M30";a[4]=.65d;return 0;};
        f.ComHandlers["AreaObj.GetSpringAssignment"]=a=>{a[1]="SOIL";return 0;};
        return f;
    }
    static JsonElement Wire(FakeEtabsAdapter f,object args,McpToolProfile profile=McpToolProfile.Review)
    {
        var s=new SafeMcpStdioServer(new SafeToolHandlers(f),profile:profile);
        var msg=JsonSerializer.Serialize(new{jsonrpc="2.0",id=1,method="tools/call",@params=new{name="safe_get_model_context",arguments=args}});
        return JsonSerializer.Deserialize<JsonElement>(JsonSerializer.Deserialize<JsonElement>(s.HandleMessage(msg)!).GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!);
    }
    [Fact] public void ExactAreaAndSoilDefinitionWithOpeningNoCapacityClaim()
    {
        var f=Fixture();var d=Wire(f,new{area_ids=new[]{"VOID","MAT"},sample_limit=1}).GetProperty("data");
        Assert.Equal("NOT_CHECKED",d.GetProperty("engineering_status").GetString());
        Assert.Equal(2,d.GetProperty("inventories").GetProperty("design_strips").GetProperty("count").GetInt32());
        var a=d.GetProperty("area_evidence")[0];var o=d.GetProperty("area_evidence")[1];
        Assert.Equal("MAT",a.GetProperty("Name").GetString());Assert.Equal(.65,a.GetProperty("Slab").GetProperty("Thickness").GetDouble());
        Assert.Equal(25000,a.GetProperty("AssignedSpring").GetProperty("U3").GetDouble());Assert.Equal(1,a.GetProperty("AssignedSpring").GetProperty("NonlinearOption3").GetInt32());
        Assert.Equal("VOID",o.GetProperty("Name").GetString());Assert.True(o.GetProperty("Opening").GetBoolean());
        Assert.Equal(JsonValueKind.Null,o.GetProperty("Slab").ValueKind);
        Assert.Equal("ok",Wire(f,new{area_ids=new[]{"MAT","VOID"},sample_limit=4,expected_snapshot=d.GetProperty("snapshot").GetString()},McpToolProfile.Results).GetProperty("status").GetString());
        Assert.Empty(f.SelectionCalls);Assert.Equal(0,f.AttachCalls);Assert.All(f.ComCalls,x=>Assert.StartsWith("Get",x.Method));
    }
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void RawSpringOptionNeverCertifiesMode(int raw)
    {
        var f=Fixture();
        f.ComHandlers["PropAreaSpring.GetAreaSpringProp"]=a=>{a[1]=0d;a[2]=0d;a[3]=20000d;a[4]=raw;a[5]=1;a[6]="";return 0;};
        var d=Wire(f,new{area_ids=new[]{"MAT"},sample_limit=1}).GetProperty("data");
        Assert.Equal("2-safe22",d.GetProperty("context_version").GetString());
        var definition=d.GetProperty("soil_spring_definitions").GetProperty("sample")[0];
        var assigned=d.GetProperty("area_evidence")[0].GetProperty("AssignedSpring");
        foreach(var s in new[]{definition,assigned})
        {
            Assert.Equal(raw,s.GetProperty("NonlinearOption3").GetInt32());
            Assert.Equal("NOT_CHECKED_RAW_API_FLAG",s.GetProperty("ModeStatus").GetString());
            Assert.False(s.TryGetProperty("PhysicalMode",out _));
        }
        Assert.Equal("NOT_CHECKED",d.GetProperty("engineering_status").GetString());
        var hash=d.GetProperty("snapshot").GetString();
        Assert.Equal("ok",Wire(f,new{area_ids=new[]{"MAT"},sample_limit=2,expected_snapshot=hash}).GetProperty("status").GetString());
        Assert.Empty(f.SelectionCalls);Assert.Equal(0,f.AttachCalls);Assert.All(f.ComCalls,x=>Assert.StartsWith("Get",x.Method));
    }
    [Fact] public void StaleSpringAndBadCornersFailClosed()
    {
        var f=Fixture();var hash=Wire(f,new{area_ids=new[]{"MAT"}}).GetProperty("data").GetProperty("snapshot").GetString();
        f.ComHandlers["PropAreaSpring.GetAreaSpringProp"]=a=>{a[1]=0d;a[2]=0d;a[3]=30000d;a[4]=0;a[5]=1;a[6]="";return 0;};
        Assert.Equal("error",Wire(f,new{area_ids=new[]{"MAT"},expected_snapshot=hash}).GetProperty("status").GetString());
        f.ComHandlers["AreaObj.GetPoints"]=a=>{a[1]=4;a[2]=new[]{"A","B","C"};return 0;};
        Assert.Equal("error",Wire(f,new{area_ids=new[]{"MAT"}}).GetProperty("status").GetString());
        Assert.Equal("error",Wire(f,new{area_ids=new[]{"MISSING"}}).GetProperty("status").GetString());
    }
    [Fact] public void MissingOrDifferentProductCannotProduceContext()
    {
        var f=Fixture();f.IsConnected=false;
        Assert.Equal("error",Wire(f,new{}).GetProperty("status").GetString());Assert.Empty(f.ComCalls);Assert.Equal(0,f.AttachCalls);
        f.IsConnected=true;f.ModelFile=@"C:\QA\OTHER.EDB";
        Assert.Equal("error",Wire(f,new{}).GetProperty("status").GetString());
        f.ModelFile=@"C:\QA\SAFE.FDB";f.MajorVersion=24;Assert.Equal("error",Wire(f,new{}).GetProperty("status").GetString());
        f.MajorVersion=22;f.PresentUnits="";Assert.Equal("error",Wire(f,new{}).GetProperty("status").GetString());
    }
    [Fact] public void FailedSpringCannotBecomeCompressionOnlyAndUndesignedIsUnknown()
    {
        var f=Fixture();f.ComHandlers["AreaObj.GetSpringAssignment"]=a=>1;
        Assert.Equal("error",Wire(f,new{area_ids=new[]{"MAT"}}).GetProperty("status").GetString());
        f=Fixture();f.ComHandlers["AreaObj.GetSpringAssignment"]=a=>{a[1]="None";return 0;};
        var d=Wire(f,new{area_ids=new[]{"MAT"}}).GetProperty("data").GetProperty("area_evidence")[0];
        Assert.Equal("None",d.GetProperty("ReportedSpringAssignment").GetString());Assert.Equal(JsonValueKind.Null,d.GetProperty("AssignedSpring").ValueKind);
        Assert.StartsWith("NOT_CHECKED",d.GetProperty("SpringReadStatus").GetString());
        f.ComHandlers["PropArea.GetSlab"]=a=>1;
        d=Wire(f,new{area_ids=new[]{"MAT"}}).GetProperty("data").GetProperty("area_evidence")[0];
        Assert.Equal(JsonValueKind.Null,d.GetProperty("Slab").ValueKind);Assert.Equal("NOT_CHECKED_GETSLAB_FAILED",d.GetProperty("SlabReadStatus").GetString());
    }
}
