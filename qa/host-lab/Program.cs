using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
#if SAFE
using SAFEv1;
#else
using ETABSv1;
#endif

// Standalone, local, operator-run fixture. Never opened by an MCP tool or a native plugin.
internal static class Lab
{
#if SAFE
    const string Product="SAFE", Major="22", Ext=".fdb";
#else
    const string Product="ETABS", Major="24", Ext=".edb";
#endif
    const string Load="QA_UNIT", Service="QA_SERVICE";
    static readonly string Install = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        "Computers and Structures", Product+" "+Major);
    static string Folder="";
    static void Save(string name,object value) => File.WriteAllText(Path.Combine(Folder,name+".json"),JsonSerializer.Serialize(value));
    static void Require(bool ok,string context) { if(!ok) throw new InvalidOperationException(context); }
    static void Check(int rc,[CallerArgumentExpression(nameof(rc))] string? operation=null)
        => Require(rc==0,$"{operation} returned {rc}");

    [STAThread]
    static int Main(string[] args)
    {
        AssemblyLoadContext.Default.Resolving += (context,name) => name.Name==Product+"v1" ?
            context.LoadFromAssemblyPath(Path.Combine(Install,Product+"v1.dll")) : null;
        try
        {
            Require(args is ["--new",_] or ["--read",_],"Use --new empty-parent-for-new-fixture or --read existing-lab-directory.");
            Folder=Path.GetFullPath(args[1]);
            if(args[0]=="--new")
            {
                Require(!Directory.Exists(Folder) && !File.Exists(Folder) && !Folder.StartsWith(@"\\") && Folder.Length<170,
                    "Use a short, new local directory.");
                Directory.CreateDirectory(Folder);
                Create();
            }
            else Read();
            return 0;
        }
        catch(Exception e){ Console.Error.WriteLine(e);return 1; }
    }
    static string FilePath => Path.Combine(Folder,"QA_"+Product+"_SDK.mcp-copy"+Ext);
    sealed record Witness(int Pid,long Start,string Model);
    static void Verify(cSapModel m)
    {
        Require(Path.GetFullPath(m.GetModelFilename(true)).Equals(FilePath,StringComparison.OrdinalIgnoreCase)
            && m.GetPresentUnits()==eUnits.kN_m_C, $"Unexpected {m.GetModelFilename(true)} or {m.GetPresentUnits()}. Stop.");
    }
    static void Read()
    {
        var witness=JsonSerializer.Deserialize<Witness>(File.ReadAllText(Path.Combine(Folder,"instance.json")))!;
        var process=Process.GetProcessById(witness.Pid);
        Require(witness.Model==FilePath && process.StartTime.ToUniversalTime().Ticks==witness.Start &&
            process.ProcessName.Equals(Product,StringComparison.OrdinalIgnoreCase),"PID or witness mismatch.");
        cHelper h=new Helper();
        var app=h.GetObjectProcess("CSI."+Product+".API.ETABSObject",process.Id);
        var model=app.SapModel;
        Verify(model);
        Inspect(model);
        GC.KeepAlive(app);
    }
    static void Create()
    {
        string exe=Path.Combine(Install,Product+".exe");
        var existing=Process.GetProcessesByName(Product).Select(p=>p.Id).ToHashSet();
        cHelper h=new Helper();
        var started=h.CreateObject(exe) ?? throw new InvalidOperationException("CSI could not start a new instance.");
        Check(started.ApplicationStart());
        var fresh=Process.GetProcessesByName(Product).Where(p=>!existing.Contains(p.Id)).ToArray();
        Require(fresh.Length==1 && string.Equals(fresh[0].MainModule?.FileName,exe,StringComparison.OrdinalIgnoreCase),
            "No unique new CSI process. No model changes permitted.");
        var proc=fresh.Single();
        var witness=new Witness(proc.Id,proc.StartTime.ToUniversalTime().Ticks,FilePath);
        Save("instance",witness);
        Console.WriteLine(JsonSerializer.Serialize(witness));
        var app=h.GetObjectProcess("CSI."+Product+".API.ETABSObject",proc.Id);
        var m=app.SapModel;
        Require(!m.GetModelIsLocked() && string.IsNullOrWhiteSpace(m.GetModelFilename(true)) && !File.Exists(FilePath),
            "The new process is not blank. No model changes permitted.");
        Check(m.InitializeNewModel(eUnits.kN_m_C));
        Check(m.File.NewBlank());
        Check(m.File.Save(FilePath));
        Check(m.File.OpenFile(FilePath));
        Verify(m);
        Require(m.PointObj.Count()==0 && m.FrameObj.Count()==0 && m.AreaObj.Count()==0,"Unexpected existing geometry.");
        int count=0; string[] materials=[];
        Check(m.PropMaterial.GetNameList(ref count,ref materials,eMatType.Concrete));
        Require(count>0 && count==materials.Length,"Default concrete absent.");
        Check(m.PropFrame.SetRectangle("QA_RC",materials[0],0.30,0.30));
        Check(m.LoadPatterns.Add(Load,eLoadPatternType.Dead,0,true));
        Check(m.RespCombo.Add(Service,0));
        var caseType=eCNameType.LoadCase;
        Check(m.RespCombo.SetCaseList(Service,ref caseType,Load,1.0));
        string member="",start="",end="";
#if SAFE
        Check(m.PropArea.SetSlab("QA_MAT",eSlabType.Mat,eShellType.ShellThick,materials[0],0.4));
        Check(m.PropAreaSpring.SetAreaSpringProp("QA_SOIL",2000,2000,20000,0));
        double[] x=[-2,2,2,-2],y=[-2,-2,2,2],z=[0,0,0,0];
        string mat="";
        Check(m.AreaObj.AddByCoord(4,ref x,ref y,ref z,ref mat,"QA_MAT"));
        Check(m.AreaObj.SetSpringAssignment(mat,"QA_SOIL"));
        Check(m.AreaObj.SetLoadUniform(mat,Load,-5,6));
        Check(m.FrameObj.AddByCoord(0,0,0,0,0,3,ref member,"QA_RC"));
        Check(m.FrameObj.GetPoints(member,ref start,ref end));
        double[] force=[0,0,-100,0,0,0];
#else
        Check(m.FrameObj.AddByCoord(0,0,0,4,0,0,ref member,"QA_RC"));
        Check(m.FrameObj.GetPoints(member,ref start,ref end));
        bool[] fixedBase=[true,true,true,true,true,true];
        Check(m.PointObj.SetRestraint(start,ref fixedBase));
        double[] modifiers=[1,1,1,1,0.7,0.35,1,1];
        Check(m.FrameObj.SetModifiers(member,ref modifiers));
        double[] force=[0,0,-10,0,0,0];
#endif
        Check(m.PointObj.SetLoadForce(end,Load,ref force,true));
        Verify(m);
#if ETABS
        Check(m.Analyze.SetRunCaseFlag("",false,true));
#endif
        Check(m.Analyze.SetRunCaseFlag(Load,true));
        Check(m.File.Save(FilePath));
        Check(m.File.OpenFile(FilePath));
        Console.WriteLine("Synthetic fixture saved. Running "+Load);
        Verify(m);
#if ETABS
        // Explicit in-process solver only on this new fixture. Automatic selection left the case not run.
        int st=0,procType=0,runs=0,max=0,threads=0; string stiff="";
        Check(m.Analyze.GetSolverOption_3(ref st,ref procType,ref runs,ref max,ref threads,ref stiff));
        Check(m.Analyze.SetSolverOption_3(1,1,runs,max,threads,stiff));
#endif
        Check(m.Analyze.RunAnalysis());
        Verify(m);
        Require(m.GetModelIsLocked(),"Analysis did not lock the fixture.");
#if SAFE
        int design=m.DesignConcreteSlab.StartSlabDesign();
        Console.WriteLine("StartSlabDesign status "+design);
        Save("design-status",new {design});
#endif
        Inspect(m);
        GC.KeepAlive(app);
        GC.KeepAlive(started);
    }
    static void Inspect(cSapModel m)
    {
        Verify(m);
        int n=0;string[] cases=[];int[] states=[];
        Check(m.Analyze.GetCaseStatus(ref n,ref cases,ref states));
        Require(n==cases.Length && n==states.Length,"Case status truncated");
        Save("cases",new {cases,states});
        Console.WriteLine(string.Join(", ",cases.Zip(states,(a,b)=>a+"="+b)));
        var db=m.DatabaseTables;
        int nt=0;string[] keys=[],names=[];int[] types=[];bool[] empty=[];
        Check(db.GetAllTables(ref nt,ref keys,ref names,ref types,ref empty));
        Require(new[]{keys.Length,names.Length,types.Length,empty.Length}.All(k=>k==nt),"Catalog truncated.");
        string version="";double number=0;
        Check(m.GetVersion(ref version,ref number));
        Save("tables",new {version,units=m.GetPresentUnits().ToString(),keys,names,types,empty});
        foreach(var k in keys.Where(k=>k is "Soil Pressures" or "Concrete Slab Design - Punching Shear Data" or "Base Reactions"
                or "Joint Reactions" or "Frame Assignments - Property Modifiers" or "Strip Object Connectivity"))
        {
            int v=0,nf=0;string[] fk=[],fn=[],ds=[],units=[];bool[] import=[];
            int rc=db.GetAllFieldsInTable(k,ref v,ref nf,ref fk,ref fn,ref ds,ref units,ref import);
            string[] wanted=[],fields=[],values=[];int rows=0,dv=0;
            int display=db.GetTableForDisplayArray(k,ref wanted,"",ref dv,ref fields,ref rows,ref values);
            Save(k,new {version,k,v,rc,nf,fk,fn,units,import,display,dv,fields,rows,values});
            Console.WriteLine($"{k} schema={rc} rows={rows} display={display} {string.Join(",",fields??[])}");
        }
        if (!cases.Zip(states).Any(p=>p.First==Load && p.Second==4)) throw new InvalidDataException("QA_UNIT incomplete.");
        // SAFE 22.7 returned rc=1 from BaseReact with QA_UNIT selected. Check the exact table instead.
        using var result = JsonDocument.Parse(File.ReadAllText(Path.Combine(Folder,"Base Reactions.json")));
        var r=result.RootElement;
        var columns=r.GetProperty("fields").Deserialize<string[]>()!;
        var data=r.GetProperty("values").Deserialize<string[]>()!;
        int rowCount=r.GetProperty("rows").GetInt32();
        Require(r.GetProperty("display").GetInt32()==0 && rowCount>0 && data.Length==columns.Length*rowCount &&
            columns.Distinct().Count()==columns.Length,"Base Reactions unavailable or malformed.");
        string Cell(int row,string name)
        {
            int col=Array.IndexOf(columns,name);
            if(col<0) throw new InvalidDataException("Missing field "+name);
            return data[row*columns.Length+col];
        }
        var schema=r.GetProperty("fk").Deserialize<string[]>()!;
        var unitsByField=schema.Zip(r.GetProperty("units").Deserialize<string[]>()!).ToDictionary(x=>x.First,x=>x.Second);
        Require(unitsByField["FZ"]=="kN" && unitsByField["MY"]=="kN-m","Base reaction units changed.");
        int row=Enumerable.Range(0,rowCount).Single(i=>Cell(i,"OutputCase")==Load && Cell(i,"CaseType")=="LinStatic");
        double Read(string name)=>double.Parse(Cell(row,name),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture);
        Require(Read("X")==0 && Read("Y")==0 && Read("Z")==0,"Check the reference point.");
#if SAFE
        Require(Math.Abs(Read("FZ")-180)<0.01 && Math.Abs(Read("MX"))<0.01 && Math.Abs(Read("MY"))<0.01,
            "Expected 16 x 5 + 100 kN centered at (0,0).");
#else
        Require(Math.Abs(Read("FZ")-10)<0.001 && Math.Abs(Read("MY")+40)<0.001,
            "Expected +10 kN and -40 kN m about global Y.");
#endif
        Console.WriteLine($"QA_UNIT Fz = {Read("FZ")} kN, My = {Read("MY")} kN m. Base Reactions at origin.");
        Verify(m);
    }
}
