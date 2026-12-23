using System.Globalization;
using System.Text.Json;
using EtabsMcp.Server;
using Xunit;

namespace EtabsMcp.Tests;

public sealed class NamedResultsRegressionTests
{
    private const string Full="QA_X_FULL", Quarter="QA_X_QUARTER", NotRun="QA_X_NOT_RUN";
    private static readonly string[] Stories=["QA_1","QA_2","QA_3"];
    private static readonly double[] Ratios=[.004010400001456025,.009453111112324511,.011671866667394743];

    private static FakeEtabsAdapter Fixture()
    {
        var fake=new FakeEtabsAdapter{Stories=Stories,Cases=["Dead","Live","Modal",Full,Quarter,NotRun],Combos=["EXISTING"],ModelLocked=true};
        foreach(string c in fake.Cases)fake.CaseSelected[c]=true;
        fake.ComboSelected["EXISTING"]=true;
        fake.ComHandlers["Analyze.GetCaseStatus"]=a=>
        {
            a[0]=7;a[1]=fake.Cases.Append("~LLRF").ToArray();a[2]=new[]{1,1,1,4,4,1,4};return 0;
        };
        fake.ComHandlers["Results.BaseReact"]=a=>
        {
            a[0]=2;a[1]=new[]{Full,Quarter};a[2]=new[]{"Single Value","Single Value"};a[3]=new[]{0d,0d};
            a[4]=new[]{60d,15d};for(int i=5;i<=9;i++)a[i]=new[]{0d,0d};return 0;
        };
        fake.OnGetDrifts=()=>
        {
            // Evidence control requires typed BaseReact identity before typed StoryDrifts.
            Assert.Contains(fake.ComCalls,c=>c.Method=="BaseReact");
            var rows=Stories.Select((s,i)=>new StoryDriftRow(s,Full,"Single Value",0,"X",Ratios[i]))
                .Concat(Stories.Select((s,i)=>new StoryDriftRow(s,Quarter,"Single Value",0,"X",Ratios[i]/4))).ToArray();
            return new(0,rows.Length,rows);
        };
        return fake;
    }

    private static JsonElement Read(string payload)=>JsonSerializer.Deserialize<JsonElement>(payload);

    [Fact]
    public void FinishedNamedDriftsScaleExactlyAndNotRunRefusesBeforeRead()
    {
        var adapter=Fixture();var h=new EtabsToolHandlers(adapter);
        foreach(var(name,factor) in new[]{(Full,1d),(Quarter,.25d)})
        {
            var r=Read(h.GetStoryDrifts(name,"X",false));
            Assert.Equal("ok",r.GetProperty("status").GetString());
            var rows=r.GetProperty("data").GetProperty("drifts").EnumerateArray().ToArray();
            Assert.Equal(3,rows.Length);
            for(int i=0;i<rows.Length;i++)
            {
                Assert.Equal(name,rows[i].GetProperty("load_case").GetString());
                Assert.Equal(Ratios[i]*factor,rows[i].GetProperty("drift_ratio").GetDouble(),12);
            }
        }
        var calls=adapter.ComCalls.Count(c=>c.Method=="BaseReact");
        Assert.Equal("error",Read(h.GetStoryDrifts(NotRun,"X",false)).GetProperty("status").GetString());
        Assert.Equal(calls,adapter.ComCalls.Count(c=>c.Method=="BaseReact"));
        Assert.Empty(adapter.SelectionCalls); // exact original flags all true, like native fixture.
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TemporaryNamedDriftSelectionRestoresAndMissingYZerosNotFabricated(bool fail)
    {
        var fake=Fixture();fake.CaseSelected[Full]=false;
        fake.OnGetDrifts=()=>fail?new StoryDriftTableResult(1,0,[]):
            new StoryDriftTableResult(0,3,Stories.Select((s,i)=>new StoryDriftRow(s,Full,"Single Value",0,"X",Ratios[i])).ToArray());
        var h=new EtabsToolHandlers(fake);
        Assert.Equal(fail?"error":"ok",Read(h.GetStoryDrifts(Full,"X",false)).GetProperty("status").GetString());
        Assert.False(fake.CaseSelected[Full]);
        Assert.All(fake.Cases.Where(c=>c!=Full),c=>Assert.True(fake.CaseSelected[c]));
        Assert.True(fake.ComboSelected["EXISTING"]);
        Assert.Equal("error",Read(h.GetStoryDrifts(Full,"Both",false)).GetProperty("status").GetString());
        Assert.False(fake.CaseSelected[Full]);
    }

    [Fact]
    public void NamedDriftRejectsMissingBaseIdentityAndUnverifiedSelection()
    {
        var fake=Fixture();fake.CaseSelected[Full]=false;
        // Native setter reports success but does not actually select.
        fake.OnSetCaseSelected=(_,_)=>0;
        Assert.Equal("error",Read(new EtabsToolHandlers(fake).GetStoryDrifts(Full,"X",false)).GetProperty("status").GetString());
        Assert.DoesNotContain(fake.ComCalls,c=>c.Method=="BaseReact");
        fake.OnSetCaseSelected=null;
        fake.ComHandlers["Results.BaseReact"]=a=>{a[0]=1;a[1]=new[]{Quarter};a[2]=new[]{"Single Value"};a[3]=new[]{0d};return 0;};
        Assert.Equal("error",Read(new EtabsToolHandlers(fake).GetStoryDrifts(Full,"X",false)).GetProperty("status").GetString());
        Assert.False(fake.CaseSelected[Full]);
    }

    private static void Display(FakeEtabsAdapter fake,bool corrupt,bool failRead,bool changeDuringRead=false)
    {
        string[] cases=[Full,Quarter], combos=fake.Combos.ToArray();
        fake.ComHandlers["DatabaseTables.GetLoadCasesSelectedForDisplay"]=a=>{a[0]=cases.Length;a[1]=(string[])cases.Clone();return 0;};
        fake.ComHandlers["DatabaseTables.GetLoadCombinationsSelectedForDisplay"]=a=>{a[0]=combos.Length;a[1]=(string[])combos.Clone();return 0;};
        fake.ComHandlers["DatabaseTables.SetLoadCasesSelectedForDisplay"]=_=>throw new InvalidOperationException("No selection setter allowed.");
        fake.ComHandlers["DatabaseTables.SetLoadCombinationsSelectedForDisplay"]=_=>throw new InvalidOperationException("No selection setter allowed.");
        fake.ComHandlers["DatabaseTables.GetTableForDisplayArray"]=a=>
        {
            if(failRead)return 1;
            a[4]=new[]{"Story","OutputCase","CaseType","Location","P","VX","VY","T","MX","MY"};
            var rows=cases.SelectMany(name=>
            {
                var scale=name==Full?4d:1d;
                string F(double d)=>(d*scale).ToString(CultureInfo.InvariantCulture);
                return Stories.SelectMany((s,i)=>new[]{
                    new[]{s,corrupt?NotRun:name,"LinStatic","Top","0",F(-new[]{15d,12.5,7.5}[i]),"0","0","0",F(-new[]{60d,22.5,0}[i])},
                    new[]{s,name,"LinStatic","Bottom","0",F(-new[]{15d,12.5,7.5}[i]),"0","0","0",F(-new[]{105d,60,22.5}[i])}
                });
            }).ToArray();
            a[5]=rows.Length;a[6]=rows.SelectMany(x=>x).ToArray();
            if(changeDuringRead)cases=[Quarter];
            return 0;
        };
    }
    [Theory]
    [InlineData(false,false)]
    [InlineData(true,false)]
    [InlineData(false,true)]
    public void StoryForcesFiltersExistingDisplayScopeWithoutMutation(bool corrupt,bool failRead)
    {
        var fake=Fixture();Display(fake,corrupt,failRead);var h=new EtabsToolHandlers(fake);
        foreach(var(name,scale) in new[]{(Full,4d),(Quarter,1d)})
        {
            var read=Read(h.GetStoryForces(name));
            Assert.Equal(!corrupt&&!failRead?"ok":"error",read.GetProperty("status").GetString());
            if(!corrupt&&!failRead)
            {
                var rows=read.GetProperty("data").GetProperty("rows").EnumerateArray().ToArray();
                Assert.Equal(6,rows.Length);
                Assert.Equal(12,read.GetProperty("data").GetProperty("display_total_rows").GetInt32());
                Assert.All(rows,row=>Assert.Equal(name,row.GetProperty("OutputCase").GetString()));
                Assert.Equal((-15*scale).ToString(CultureInfo.InvariantCulture),rows[0].GetProperty("VX").GetString());
                Assert.Equal((-105*scale).ToString(CultureInfo.InvariantCulture),rows[1].GetProperty("MY").GetString());
            }
            Assert.All(fake.Cases,c=>Assert.True(fake.CaseSelected[c]));
            Assert.True(fake.ComboSelected["EXISTING"]);
        }
        int prior=fake.ComCalls.Count(c=>c.Method=="GetTableForDisplayArray");
        Assert.Equal("error",Read(h.GetStoryForces(NotRun)).GetProperty("status").GetString());
        Assert.Equal(prior,fake.ComCalls.Count(c=>c.Method=="GetTableForDisplayArray"));
        Assert.Empty(fake.SelectionCalls);
        Assert.DoesNotContain(fake.ComCalls,c=>c.Method.StartsWith("SetLoad",StringComparison.Ordinal));
    }

    [Fact]
    public void ChangedExistingDisplayRejectsOtherwiseValidForces()
    {
        var fake=Fixture();Display(fake,false,false,true);
        Assert.Equal("error",Read(new EtabsToolHandlers(fake).GetStoryForces(Full)).GetProperty("status").GetString());
        Assert.Empty(fake.SelectionCalls);
        Assert.DoesNotContain(fake.ComCalls,c=>c.Method.StartsWith("SetLoad",StringComparison.Ordinal));
    }

    [Fact]
    public void FinishedButUndisplayedCaseRefusesBeforeAnyTableRead()
    {
        var fake=Fixture();Display(fake,false,false);
        fake.ComHandlers["DatabaseTables.GetLoadCasesSelectedForDisplay"]=a=>{a[0]=1;a[1]=new[]{Quarter};return 0;};
        var result=Read(new EtabsToolHandlers(fake).GetStoryForces(Full));
        Assert.Equal("error",result.GetProperty("status").GetString());
        Assert.Contains("Select it manually",result.GetProperty("error").GetString());
        Assert.Empty(fake.SelectionCalls);
        Assert.DoesNotContain(fake.ComCalls,c=>c.Method=="GetTableForDisplayArray" || c.Method.StartsWith("SetLoad",StringComparison.Ordinal));
    }

    [Fact]
    public void MissingOneExactStoryLocationRejectsWithoutSelectionWrites()
    {
        var fake=Fixture();Display(fake,false,false);
        fake.ComHandlers["DatabaseTables.GetTableForDisplayArray"]=a=>
        {
            a[4]=new[]{"Story","OutputCase","Location","P","VX","VY","T","MX","MY"};
            a[5]=1;a[6]=new[]{"QA_1",Full,"Top","0","-60","0","0","0","-240"};return 0;
        };
        Assert.Equal("error",Read(new EtabsToolHandlers(fake).GetStoryForces(Full)).GetProperty("status").GetString());
        Assert.Empty(fake.SelectionCalls);
        Assert.DoesNotContain(fake.ComCalls,c=>c.Method.StartsWith("SetLoad",StringComparison.Ordinal));
    }

    [Fact]
    public void VerifiedZeroComboRosterNeverCallsUnsupportedDisplayComboMethods()
    {
        var fake=Fixture();fake.Combos=[];fake.ComboSelected.Clear();Display(fake,false,false);
        fake.ComHandlers["DatabaseTables.GetLoadCombinationsSelectedForDisplay"]=_=>throw new InvalidOperationException("Getter must not be called");
        fake.ComHandlers["DatabaseTables.SetLoadCombinationsSelectedForDisplay"]=_=>throw new InvalidOperationException("Setter must not be called");
        var h=new EtabsToolHandlers(fake);
        foreach(string name in new[]{Full,Quarter})
            Assert.Equal("ok",Read(h.GetStoryForces(name)).GetProperty("status").GetString());
        Assert.Equal("error",Read(h.GetStoryForces(NotRun)).GetProperty("status").GetString());
        Assert.DoesNotContain(fake.ComCalls,c=>c.Method.Contains("CombinationsSelectedForDisplay",StringComparison.Ordinal));
        Assert.All(fake.Cases,c=>Assert.True(fake.CaseSelected[c]));
    }

    [Fact]
    public void NonemptyComboRosterDisplayErrorIsNotMasked()
    {
        var fake=Fixture();Display(fake,false,false);
        fake.ComHandlers["DatabaseTables.GetLoadCombinationsSelectedForDisplay"]=_=>1;
        Assert.Equal("error",Read(new EtabsToolHandlers(fake).GetStoryForces(Full)).GetProperty("status").GetString());
        Assert.Contains(fake.ComCalls,c=>c.Method=="GetLoadCombinationsSelectedForDisplay");
        Assert.DoesNotContain(fake.ComCalls,c=>c.Method=="SetLoadCombinationsSelectedForDisplay" || c.Method=="SetLoadCasesSelectedForDisplay" || c.Method=="GetTableForDisplayArray");
    }

    [Fact]
    public void ChangedComboInventoryStopsWithoutDisplayComboSetter()
    {
        var fake=Fixture();fake.Combos=[];Display(fake,false,false);
        fake.ComHandlers["DatabaseTables.GetLoadCasesSelectedForDisplay"]=a=>
        {
            fake.Combos=["ADDED"];a[0]=1;a[1]=new[]{Full};return 0;
        };
        Assert.Equal("error",Read(new EtabsToolHandlers(fake).GetStoryForces(Full)).GetProperty("status").GetString());
        Assert.DoesNotContain(fake.ComCalls,c=>c.Method.Contains("CombinationsSelectedForDisplay",StringComparison.Ordinal)||c.Method=="GetTableForDisplayArray");
    }

    [Fact]
    public void ZeroRosterRequiresSuccessfulNativeCountAndExactArray()
    {
        Assert.Empty(ComEtabsAdapter.ValidateOutputNameList(0,new object?[]{0,Array.Empty<string>()},"RespCombo"));
        Assert.Empty(ComEtabsAdapter.ValidateOutputNameList(0,new object?[]{0,null},"RespCombo"));
        Assert.Equal(new[]{"C1"},ComEtabsAdapter.ValidateOutputNameList(0,new object?[]{1,new[]{"C1"}},"RespCombo"));
        Assert.Throws<InvalidOperationException>(()=>ComEtabsAdapter.ValidateOutputNameList(1,new object?[]{0,Array.Empty<string>()},"RespCombo"));
        Assert.Throws<InvalidOperationException>(()=>ComEtabsAdapter.ValidateOutputNameList(null,new object?[]{0,null},"RespCombo"));
        Assert.Throws<InvalidOperationException>(()=>ComEtabsAdapter.ValidateOutputNameList(0,new object?[]{1,Array.Empty<string>()},"RespCombo"));
        Assert.Throws<InvalidOperationException>(()=>ComEtabsAdapter.ValidateOutputNameList(0,new object?[]{0,new[]{"C1"}},"RespCombo"));
        Assert.Throws<InvalidOperationException>(()=>ComEtabsAdapter.ValidateOutputNameList(0,new object?[]{2,new[]{"C1","C1"}},"RespCombo"));
        Assert.Throws<InvalidOperationException>(()=>ComEtabsAdapter.ValidateOutputNameList(0,new object?[]{1,null},"RespCombo"));
    }
}
