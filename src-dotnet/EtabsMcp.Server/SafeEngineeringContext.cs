using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
namespace EtabsMcp.Server;

/// <summary>SAFE22 observed-model context; no writes, automatic attachment or result selection.</summary>
internal sealed class SafeEngineeringContext(IEtabsAdapter adapter)
{
    private const int MaxRoster=100_000,MaxName=256;
    private sealed record Identity(string ModelFile,string Version,int MajorVersion,string Mode,string Units,bool Locked);
    private sealed record AnalysisCase(string Name,int Status);
    private sealed record Pattern(string Name,int Type,double SelfWeight);
    private sealed record Spring(string Name,double U1,double U2,double U3,int NonlinearOption3,int SpringOption,string SoilProfile)
    {
        // SAFE22 native table and typed readback have disagreed for compression-only springs.
        // Raw flag values are evidence, not a verified physical mode.
        public string ModeStatus => "NOT_CHECKED_RAW_API_FLAG";
    }
    private sealed record Solver(int Type,int Process,int Runs,string StiffCase);
    private sealed record Coordinate(string Name,double X,double Y,double Z);
    private sealed record Slab(string Property,int SlabType,int ShellType,string Material,double Thickness);
    private sealed record Area(string Name,bool Opening,Coordinate[] Corners,string? Property,Slab? Slab,string? SlabReadStatus,
        string? ReportedSpringAssignment,Spring? AssignedSpring,string SpringReadStatus);
    private sealed record Capture(Identity Identity,Dictionary<string,string[]> Rosters,AnalysisCase[] Cases,Pattern[] Patterns,Spring[] SoilSprings,Solver Solver,Area[] Areas);
    internal object Read(int limit,IReadOnlyList<string>? areaIds,string? expected)
    {
        if(limit is <1 or >25)throw new ArgumentException("sample_limit must be 1..25.");
        var targets=(areaIds??[]).ToArray();
        if(targets.Length>5||targets.Any(n=>!ValidName(n))||targets.Distinct(StringComparer.Ordinal).Count()!=targets.Length)
            throw new ArgumentException("area_ids require up to five distinct exact names.");
        if(expected is not null&&(expected.Length!=64||!expected.All(Uri.IsHexDigit)))throw new ArgumentException("expected_snapshot must be 64 hexadecimal characters.");
        Array.Sort(targets,StringComparer.Ordinal);
        var a=CaptureOnce(targets);var b=CaptureOnce(targets);
        string hash=Digest(a);
        if(hash!=Digest(b))throw new InvalidOperationException("Observed SAFE context changed during capture.");
        if(expected is not null&&!expected.Equals(hash,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Observed SAFE context changed; review before reuse.");
        bool complete=a.Rosters["load_cases"].All(name=>a.Cases.Any(c=>c.Name==name));
        object Sample<T>(T[] rows)=>new{count=rows.Length,sample=rows.Take(limit).ToArray(),truncated=rows.Length>limit};
        return new
        {
            context_version="2-safe22",
            snapshot=hash,
            snapshot_scope="observed identity, named rosters, case status, solver, first 16 load pattern and soil spring definitions, requested area corners/slab/spring evidence; NOT full model revision",
            captured_utc=DateTimeOffset.UtcNow,
            model=a.Identity,
            inventories=a.Rosters.ToDictionary(r=>r.Key,r=>Sample(r.Value),StringComparer.Ordinal),
            analysis=new{readiness=!a.Identity.Locked?"NOT_CHECKED_MODEL_UNLOCKED":!complete?"NOT_CHECKED_INCOMPLETE_STATUS":
                a.Cases.Any(c=>c.Status==4)?"FINISHED_CASES_OBSERVED_EXACT_RESULT_SCOPE_REQUIRED":"NOT_CHECKED_NO_FINISHED_CASE",
                all_named_cases_represented=complete,
                status_counts=a.Cases.GroupBy(c=>c.Status).ToDictionary(g=>Status(g.Key),g=>g.Count()),
                cases=Sample(a.Cases.Select(c=>new{c.Name,c.Status,label=Status(c.Status)}).ToArray()),output_selection="NOT_READ_OR_CHANGED"},
            load_patterns=Sample(a.Patterns),load_pattern_definitions_complete=a.Patterns.Length==a.Rosters["load_patterns"].Length,
            soil_spring_definitions=Sample(a.SoilSprings),soil_definitions_complete=a.SoilSprings.Length==a.Rosters["area_springs"].Length,
            solver=a.Solver,requested_area_ids=targets,area_evidence=a.Areas,
            engineering_status="NOT_CHECKED",
            next=new[]{"Use exact assigned property and spring evidence, not default soil assumptions. ModeStatus NOT_CHECKED_RAW_API_FLAG means the numeric option is not a verified physical mode.",
                "Confirm intended ULS/SLS combinations, compression-only contact, load footprint/offset/support stiffness and strip reinforcement grade independently.",
                "Read actual mesh, soil reaction/pressure, settlement, local shear and punching separately; preserve sign and exact case/step.",
                "Scope hash cannot certify unobserved edits, provided bars, crack width, contact convergence or structural adequacy; no write authority."}
        };
    }
    private Capture CaptureOnce(string[] targets)
    {
        var before=ReadIdentity();
        var rosters=new Dictionary<string,string[]>(StringComparer.Ordinal)
        {
            ["points"]=Names("PointObj"),["areas"]=Names("AreaObj"),["materials"]=Names("PropMaterial",true),
            ["area_properties"]=Names("PropArea",true),["area_springs"]=Names("PropAreaSpring"),["point_springs"]=Names("PropPointSpring"),
            ["design_strips"]=Names("DesignConcreteSlab.DesignStrip"),["load_patterns"]=Names("LoadPatterns"),["load_cases"]=Names("LoadCases"),["load_combinations"]=Names("RespCombo")
        };
        var cases=ReadCases();var patterns=rosters["load_patterns"].Take(16).Select(ReadPattern).ToArray();
        var springs=rosters["area_springs"].Take(16).Select(ReadSpring).ToArray();
        var solver=ReadSolver();
        var areas=targets.Select(id=>ReadArea(id,rosters)).ToArray();
        if(ReadIdentity()!=before)throw new InvalidOperationException("SAFE model identity, units or lock changed during capture.");
        return new(before,rosters,cases,patterns,springs,solver,areas);
    }
    private Identity ReadIdentity()
    {
        if(!adapter.IsConnected)throw new InvalidOperationException("Explicitly connect to intended SAFE host first; no automatic attachment.");
        var s=adapter.GetStatus();
        // Only installed SAFE22 API metadata was checked for this increment. No temporary alias guessing.
        if(!s.Connected||s.MajorVersion!=22||string.IsNullOrWhiteSpace(s.EtabsVersion)||string.IsNullOrWhiteSpace(s.ConnectionMode)||
           !Path.IsPathFullyQualified(s.ModelFile)||s.ModelFile.Length>2048||
           !Path.GetExtension(s.ModelFile).Equals(".fdb",StringComparison.OrdinalIgnoreCase)||
           s.PresentUnits is null||!EtabsConstants.Units.ContainsKey(s.PresentUnits)||s.ModelIsLocked is not bool locked)
            throw new InvalidOperationException("Verified saved SAFE22 FDB identity, units and lock required. No alias/version inference.");
        return new(s.ModelFile,s.EtabsVersion,22,s.ConnectionMode,s.PresentUnits,locked);
    }
    private static bool ValidName(string? value)=>!string.IsNullOrWhiteSpace(value)&&value.Length<=MaxName&&!value.Any(char.IsControl);
    private static string N(object? value,string what)=>value is string s&&ValidName(s)?s:throw new InvalidOperationException($"Invalid {what} identity.");
    private static int I(object? value,string what)=>value is int x?x:throw new InvalidOperationException($"Invalid {what} count/code.");
    private static int E(object? value,string what)=>value is Enum e&&Enum.GetUnderlyingType(e.GetType())==typeof(int)?Convert.ToInt32(e,CultureInfo.InvariantCulture):I(value,what);
    private static double D(object? value,string what)=>value is double x&&double.IsFinite(x)?x:throw new InvalidOperationException($"Invalid {what} value.");
    private static bool B(object? value,string what)=>value is bool b?b:throw new InvalidOperationException($"Invalid {what} flag.");
    private static string Text(object? value,string what)=>value is string s&&s.Length<=MaxName&&!s.Any(char.IsControl)?s:throw new InvalidOperationException($"Invalid {what} text.");
    private static string Digest(Capture a)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(a)));
    private static string Status(int n)=>n switch{1=>"Not Run",2=>"Could Not Start",3=>"Not Finished",4=>"Finished",_=>"Unknown"};
    private object?[] Call(string iface,string method,object?[] args,params int[] refs)
    {
        if(adapter.InvokeCom(iface,method,args,refs)is not int ret||ret!=0)throw new InvalidOperationException($"SAFE read-only {iface}.{method} failed. No default inferred.");
        return args;
    }
    private string[] Names(string iface,bool filtered=false)
    {
        var args=Call(iface,"GetNameList",filtered?[0,Array.Empty<string>(),0]:[0,Array.Empty<string>()],0,1);
        return StrictNames(args[1],I(args[0],iface),iface).Order(StringComparer.Ordinal).ToArray();
    }
    private static T[] ArrayOf<T>(object? value,int n,string what)=>n>=0&&n<=MaxRoster&&value is T[] a&&a.Length==n?a:
        n==0&&value is null?[]:throw new InvalidOperationException($"Incomplete {what} evidence.");
    private static string[] StrictNames(object? value,int n,string what)
    {
        var a=ArrayOf<string>(value,n,what);if(a.Any(x=>!ValidName(x))||a.Distinct(StringComparer.Ordinal).Count()!=n)
            throw new InvalidOperationException($"Ambiguous {what} names.");return a;
    }
    private AnalysisCase[] ReadCases()
    {
        var a=Call("Analyze","GetCaseStatus",[0,Array.Empty<string>(),Array.Empty<int>()],0,1,2);
        int n=I(a[0],"case count");var names=StrictNames(a[1],n,"cases");var status=ArrayOf<int>(a[2],n,"statuses");
        if(status.Any(x=>x is <1 or >4))throw new InvalidOperationException("Unknown analysis state.");
        return names.Select((name,i)=>new AnalysisCase(name,status[i])).OrderBy(c=>c.Name,StringComparer.Ordinal).ToArray();
    }
    private Pattern ReadPattern(string name)
    {
        var t=Call("LoadPatterns","GetLoadType",[name,0],1);var w=Call("LoadPatterns","GetSelfWTMultiplier",[name,0.0],1);
        return new(name,E(t[1],"load type"),D(w[1],"self weight"));
    }
    private Solver ReadSolver()
    {
        var a=Call("Analyze","GetSolverOption_2",[0,0,0,""],0,1,2,3);
        return new(I(a[0],"solver"),I(a[1],"process"),I(a[2],"runs"),Text(a[3],"stiff case"));
    }
    private Spring ReadSpring(string name)
    {
        var a=Call("PropAreaSpring","GetAreaSpringProp",[name,0d,0d,0d,0,0,"",0d,0d,0,"",""],1,2,3,4,5,6,7,8,9,10,11);
        double u1=D(a[1],"U1"),u2=D(a[2],"U2"),u3=D(a[3],"U3");int nl=I(a[4],"nonlinear U3");
        if(u1<0||u2<0||u3<0||nl is <0 or >2)throw new InvalidOperationException("Invalid spring definition.");
        return new(name,u1,u2,u3,nl,I(a[5],"spring option"),Text(a[6],"soil profile"));
    }
    private Area ReadArea(string id,Dictionary<string,string[]> rosters)
    {
        if(!rosters["areas"].Contains(id,StringComparer.Ordinal))throw new ArgumentException("Requested SAFE area ID not in exact roster.");
        var oa=Call("AreaObj","GetOpening",[id,false],1);bool opening=B(oa[1],"opening");
        var pa=Call("AreaObj","GetPoints",[id,0,Array.Empty<string>()],1,2);int n=I(pa[1],"corner count");
        if(n<3||n>128)throw new InvalidOperationException("Unsupported corner count; use separate geometry review.");
        var corners=StrictNames(pa[2],n,"corners").Select(p=>{
            if(!rosters["points"].Contains(p,StringComparer.Ordinal))throw new InvalidOperationException("Area corner absent from point roster.");
            var a=Call("PointObj","GetCoordCartesian",[p,0d,0d,0d,"Global"],1,2,3);
            return new Coordinate(p,D(a[1],"X"),D(a[2],"Y"),D(a[3],"Z"));
        }).ToArray();
        if(opening)return new(id,true,corners,null,null,"OPENING_GEOMETRY_ONLY",null,null,"NOT_APPLICABLE_OPENING");
        var prop=Call("AreaObj","GetProperty",[id,""],1);string section=N(prop[1],"area section");
        if(!rosters["area_properties"].Contains(section,StringComparer.Ordinal))throw new InvalidOperationException("Area section absent from property roster.");
        Slab? slab=null;string slabStatus="NOT_CHECKED_GETSLAB_FAILED";
        object?[] s={section,0,0,"",0d,0,"",""};
        if(adapter.InvokeCom("PropArea","GetSlab",s,[1,2,3,4,5,6,7]) is int rc&&rc==0)
        {
            var thickness=D(s[4],"slab thickness");if(thickness<=0)throw new InvalidOperationException("Invalid slab thickness.");
            string material=N(s[3],"slab material");if(!rosters["materials"].Contains(material,StringComparer.Ordinal))throw new InvalidOperationException("Slab material absent from roster.");
            slab=new(section,E(s[1],"slab type"),E(s[2],"shell type"),material,thickness);slabStatus="OBSERVED";
        }
        // No assumed spring assignment. Empty/None reported by API stays exact text.
        var spring=Call("AreaObj","GetSpringAssignment",[id,""],1);string assigned=Text(spring[1],"spring assignment");
        Spring? definition=null;string ss="NOT_CHECKED_NO_MATCHING_SPRING_DEFINITION";
        if(rosters["area_springs"].Contains(assigned,StringComparer.Ordinal)){definition=ReadSpring(assigned);ss="OBSERVED";}
        return new(id,false,corners,section,slab,slabStatus,assigned,definition,ss);
    }
}
