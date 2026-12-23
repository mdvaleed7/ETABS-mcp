using System.Text.Json;
using EtabsMcp.Server;
using Xunit;

namespace EtabsMcp.Tests;

public sealed class EngineeringModelContextTests
{
    private static FakeEtabsAdapter Fixture()
    {
        var f=new FakeEtabsAdapter{ModelFile=@"C:\QA\CONTEXT_NOT_FOR_CONSTRUCTION.EDB",ModelLocked=true};
        void Names(string p,string[] names)=>f.ComHandlers[p+".GetNameList"]=a=>{a[0]=names.Length;a[1]=(string[])names.Clone();return 0;};
        Names("PointObj",["P1","P2","P3"]);Names("FrameObj",["B1","C1"]);Names("AreaObj",[]);
        Names("LoadPatterns",["DEAD","LIVE"]);Names("LoadCases",["EQX","DL"]);Names("RespCombo",[]);
        Names("PropMaterial",["M30"]);Names("PropFrame",["B300","C400"]);Names("PropArea",[]);
        f.ComHandlers["Story.GetStories_2"]=a=>{a[0]=0d;a[1]=2;a[2]=new[]{"L2","L1"};a[3]=new[]{6d,3d};a[4]=new[]{3d,3d};return 0;};
        f.ComHandlers["Analyze.GetCaseStatus"]=a=>{a[0]=2;a[1]=new[]{"EQX","DL"};a[2]=new[]{4,1};return 0;};
        f.ComHandlers["Analyze.GetSolverOption_2"]=a=>{a[0]=1;a[1]=0;a[2]=1;a[3]="";return 0;};
        f.ComHandlers["LoadPatterns.GetLoadType"]=a=>{a[1]=(string)a[0]! == "DEAD"?1:3;return 0;};
        f.ComHandlers["LoadPatterns.GetSelfWTMultiplier"]=a=>{a[1]=(string)a[0]! == "DEAD"?1d:0d;return 0;};
        f.ComHandlers["FrameObj.GetPoints"]=a=>{a[1]="P1";a[2]=(string)a[0]! == "B1"?"P2":"P3";return 0;};
        f.ComHandlers["FrameObj.GetLabelFromName"]=a=>{a[1]=(string)a[0]!;a[2]="L1";return 0;};
        f.ComHandlers["FrameObj.GetSection"]=a=>{a[1]="B300";a[2]="";return 0;};
        f.ComHandlers["FrameObj.GetDesignOrientation"]=a=>{a[1]=(string)a[0]! == "B1"?2:1;return 0;};
        f.ComHandlers["FrameObj.GetLocalAxes"]=a=>{a[1]=0d;a[2]=false;return 0;};
        f.ComHandlers["FrameObj.GetReleases"]=a=>{a[1]=new bool[6];a[2]=new bool[6];a[3]=new double[6];a[4]=new double[6];return 0;};
        f.ComHandlers["PointObj.GetCoordCartesian"]=a=>{a[1]=(string)a[0]! == "P2"?4d:0d;a[2]=0d;a[3]=(string)a[0]! == "P3"?0d:3d;return 0;};
        f.ComHandlers["PointObj.GetRestraint"]=a=>{a[1]=new bool[6];return 0;};
        f.ComHandlers["PointObj.GetConnectivity"]=a=>{bool i=(string)a[0]! == "P1";a[1]=i?2:1;a[2]=i?new[]{2,2}:new[]{2};a[3]=i?new[]{"B1","C1"}:new[]{"B1"};a[4]=i?new[]{1,1}:new[]{2};return 0;};
        return f;
    }
    private static JsonElement Wire(FakeEtabsAdapter f,object args,McpToolProfile profile=McpToolProfile.Review)
    {
        var server=new McpStdioServer(new EtabsToolHandlers(f),profile:profile);
        var json=JsonSerializer.Serialize(new{jsonrpc="2.0",id=1,method="tools/call",@params=new{name="etabs_get_model_context",arguments=args}});
        var envelope=JsonSerializer.Deserialize<JsonElement>(server.HandleMessage(json)!);
        var result=envelope.GetProperty("result");
        return JsonSerializer.Deserialize<JsonElement>(result.GetProperty("content")[0].GetProperty("text").GetString()!);
    }
    [Fact] public void CompactSnapshotAndPerEndEvidenceNeverWrite()
    {
        var f=Fixture();var x=Wire(f,new{sample_limit=1,frame_ids=new[]{"B1"}});
        Assert.Equal("ok",x.GetProperty("status").GetString());
        var d=x.GetProperty("data");Assert.Equal("NOT_CHECKED",d.GetProperty("engineering_status").GetString());
        Assert.Equal(2,d.GetProperty("inventories").GetProperty("frames").GetProperty("count").GetInt32());
        Assert.True(d.GetProperty("inventories").GetProperty("frames").GetProperty("truncated").GetBoolean());
        var evidence=d.GetProperty("frame_end_evidence")[0];
        Assert.Equal("P1",evidence.GetProperty("I").GetProperty("Coord").GetProperty("Point").GetString());
        Assert.Equal(2,evidence.GetProperty("I").GetProperty("Connections").GetArrayLength());
        Assert.Equal("P2",evidence.GetProperty("J").GetProperty("Coord").GetProperty("Point").GetString());
        Assert.Contains("FINISHED_CASES_OBSERVED",d.GetProperty("analysis").GetProperty("readiness").GetString());
        var fp=d.GetProperty("snapshot").GetString();
        Assert.Equal("ok",Wire(f,new{sample_limit=2,frame_ids=new[]{"B1"},expected_snapshot=fp},McpToolProfile.Results).GetProperty("status").GetString());
        Assert.Empty(f.SelectionCalls);Assert.Equal(0,f.AttachCalls);Assert.Empty(f.AppliedFrameMods);
        Assert.All(f.ComCalls,c=>Assert.StartsWith("Get",c.Method));
    }
    [Fact] public void InvalidOrChangedScopeFailsClosed()
    {
        var f=Fixture();var d=Wire(f,new{}).GetProperty("data");string fp=d.GetProperty("snapshot").GetString()!;
        f.ComHandlers["FrameObj.GetNameList"]=a=>{a[0]=3;a[1]=new[]{"B1","C1","NEW"};return 0;};
        Assert.Equal("error",Wire(f,new{expected_snapshot=fp}).GetProperty("status").GetString());
        Assert.Equal("error",Wire(f,new{frame_ids=new[]{"UNKNOWN"}}).GetProperty("status").GetString());
        Assert.Equal("error",Wire(f,new{sample_limit=26}).GetProperty("status").GetString());
        Assert.Equal("error",Wire(f,new{frame_ids=new[]{"B1","B1"}}).GetProperty("status").GetString());
        Assert.Equal("error",Wire(f,new{unexpected=true}).GetProperty("status").GetString());
        f.ComHandlers["PointObj.GetNameList"]=a=>{a[0]=3;a[1]=new[]{"P1","P2"};return 0;};
        Assert.Equal("error",Wire(f,new{}).GetProperty("status").GetString());
        Assert.Empty(f.SelectionCalls);
    }
    [Fact] public void MissingUnitsUnconnectedOrChangedDuringReadRefuses()
    {
        var f=Fixture();f.IsConnected=false;
        Assert.Equal("error",Wire(f,new{}).GetProperty("status").GetString());Assert.Empty(f.ComCalls);Assert.Equal(0,f.AttachCalls);
        f.IsConnected=true; f.PresentUnits="unknown";Assert.Equal("error",Wire(f,new{}).GetProperty("status").GetString());
        f.PresentUnits="kN_m_C";f.ComHandlers["Analyze.GetSolverOption_2"]=a=>{a[0]=1;a[1]=0;a[2]=1;a[3]="";f.ModelLocked=false;return 0;};
        Assert.Equal("error",Wire(f,new{}).GetProperty("status").GetString());
        Assert.Empty(f.SelectionCalls);
    }
    [Fact] public void UnsupportedConnectivityOrIncompleteCaseResultCannotBeAccepted()
    {
        var f=Fixture();f.ComHandlers["PointObj.GetConnectivity"]=a=>{a[1]=1;a[2]=new[]{2};a[3]=new[]{"C1"};a[4]=new[]{1};return 0;};
        Assert.Equal("error",Wire(f,new{frame_ids=new[]{"B1"}}).GetProperty("status").GetString());
        f=Fixture();f.ComHandlers["Analyze.GetCaseStatus"]=a=>{a[0]=1;a[1]=new[]{"EQX"};a[2]=new[]{4};return 0;};
        Assert.Equal("NOT_CHECKED_INCOMPLETE_STATUS",Wire(f,new{}).GetProperty("data").GetProperty("analysis").GetProperty("readiness").GetString());
        f.ModelLocked=false;
        Assert.Equal("NOT_CHECKED_MODEL_UNLOCKED",Wire(f,new{}).GetProperty("data").GetProperty("analysis").GetProperty("readiness").GetString());
    }
    [Fact] public void SameRosterTargetGeometryChangeInvalidatesFrameSnapshot()
    {
        var f=Fixture();var first=Wire(f,new{frame_ids=new[]{"B1"}}).GetProperty("data").GetProperty("snapshot").GetString()!;
        f.ComHandlers["PointObj.GetCoordCartesian"]=a=>{a[1]=4.25d;a[2]=0d;a[3]=3d;return 0;};
        Assert.Equal("error",Wire(f,new{frame_ids=new[]{"B1"},expected_snapshot=first}).GetProperty("status").GetString());
        Assert.Empty(f.SelectionCalls);
    }
    [Fact] public void CompactLargeRosterKeepsOnlyBoundedSamples()
    {
        var f=Fixture();f.ComHandlers["FrameObj.GetNameList"]=a=>{a[0]=1000;a[1]=Enumerable.Range(1,1000).Select(k=>$"FRAME_{k:D4}").ToArray();return 0;};
        var context=Wire(f,new{sample_limit=8});Assert.Equal("ok",context.GetProperty("status").GetString());
        var roster=context.GetProperty("data").GetProperty("inventories").GetProperty("frames");
        Assert.Equal(1000,roster.GetProperty("count").GetInt32());Assert.Equal(8,roster.GetProperty("sample").GetArrayLength());Assert.True(roster.GetProperty("truncated").GetBoolean());
        string raw=new EtabsToolHandlers(f).GetAllFrames();int oldBytes=System.Text.Encoding.UTF8.GetByteCount(raw),newBytes=System.Text.Encoding.UTF8.GetByteCount(context.GetRawText());
        Assert.True(newBytes<oldBytes/5,$"Context {newBytes}, raw frame list {oldBytes}");
        Console.WriteLine($"Synthetic 1000-frame raw JSON {oldBytes} bytes versus compact multi-inventory context {newBytes} bytes (not provider tokens).");
    }
    private enum TypedPattern { Dead=1,Live=3 }
    private enum TypedOrientation { Column=1,Beam=2 }
    [Fact] public void TypedComEnumOutputsAreAcceptedOnlyInEnumFields()
    {
        var f=Fixture();
        f.ComHandlers["LoadPatterns.GetLoadType"]=a=>{a[1]=TypedPattern.Dead;return 0;};
        f.ComHandlers["FrameObj.GetDesignOrientation"]=a=>{a[1]=TypedOrientation.Beam;return 0;};
        Assert.Equal("ok",Wire(f,new{frame_ids=new[]{"B1"}}).GetProperty("status").GetString());
        f.ComHandlers["FrameObj.GetNameList"]=a=>{a[0]=TypedOrientation.Beam;a[1]=new[]{"B1","C1"};return 0;};
        Assert.Equal("error",Wire(f,new{}).GetProperty("status").GetString());
    }
}
