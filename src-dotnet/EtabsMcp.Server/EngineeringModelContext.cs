using System.Security.Cryptography;
using System.Text.Json;

namespace EtabsMcp.Server;

/// <summary>Bounded read-only observed context. No auto-attach, writes, result-selection changes or cached model assumptions.</summary>
internal sealed class EngineeringModelContext(IEtabsAdapter adapter)
{
    private const int MaxRoster=100_000, MaxName=256, MaxFrameIds=5, MaxConnections=40;
    private sealed record Identity(string ModelFile,string Version,int Major,string Mode,string Units,bool Locked);
    private sealed record Story(string Name,double Elevation,double Height);
    private sealed record Case(string Name,int Status);
    private sealed record Pattern(string Name,int Type,double SelfWeight);
    private sealed record Solver(int Type,int Process,int Runs,string StiffCase);
    private sealed record Coordinate(string Point,double X,double Y,double Z);
    private sealed record Connection(int Type,string Name,int NativePointNumber,string Detail);
    private sealed record End(Coordinate Coord,bool[] Restraints,Connection[] Connections);
    private sealed record Frame(string Name,string Label,string Story,string Section,int Orientation,double LocalAxisDegrees,bool AdvancedAxes,
        bool[] ReleasesI,bool[] ReleasesJ,double[] SpringsI,double[] SpringsJ,End I,End J);
    private sealed record Capture(Identity Identity,Dictionary<string,string[]> Rosters,Story[] Stories,double BaseElevation,
        Case[] Cases,Pattern[] Patterns,Solver Solver,Frame[] Frames);

    internal object Read(int limit,IReadOnlyList<string>? requestedFrames,string? expected)
    {
        if(limit is <1 or >25)throw new ArgumentException("sample_limit must be 1..25.");
        string[] frames=(requestedFrames??[]).ToArray();
        if(frames.Length>MaxFrameIds||frames.Any(n=>!ValidName(n))||frames.Distinct(StringComparer.Ordinal).Count()!=frames.Length)
            throw new ArgumentException("frame_ids must contain at most five distinct exact object IDs.");
        if(expected is not null && (expected.Length!=64||!expected.All(Uri.IsHexDigit)))
            throw new ArgumentException("expected_snapshot must be a 64-character hexadecimal fingerprint.");
        Array.Sort(frames,StringComparer.Ordinal);
        var first=CaptureOnce(frames);var two=CaptureOnce(frames);
        string digest=Digest(first), second=Digest(two);
        if(digest!=second)throw new InvalidOperationException("Observed model context changed during capture. Retry after reviewing active model.");
        if(expected is not null&&!digest.Equals(expected,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Observed context snapshot differs. Re-read and review; do not reuse previous assumptions.");
        var statuses=first.Cases.ToDictionary(c=>c.Name,c=>c.Status,StringComparer.Ordinal);
        bool completeCaseRoster=first.Rosters["load_cases"].All(statuses.ContainsKey);
        string ResultReadiness=!first.Identity.Locked?"NOT_CHECKED_MODEL_UNLOCKED":
            !completeCaseRoster?"NOT_CHECKED_INCOMPLETE_STATUS":
            first.Cases.Any(c=>c.Status==4)?"FINISHED_CASES_OBSERVED_EXACT_RESULT_SCOPE_STILL_REQUIRED":"NOT_CHECKED_NO_FINISHED_CASE";
        object Sample<T>(T[] values)=>new {count=values.Length, sample=values.Take(limit).ToArray(), truncated=values.Length>limit};
        return new
        {
            context_version="1",
            snapshot=digest,
            snapshot_scope="observed model identity, rosters, stories, analysis status, sampled pattern definitions, solver options and requested frame end evidence; not full model revision",
            captured_utc=DateTimeOffset.UtcNow,
            model=first.Identity,
            inventories=first.Rosters.ToDictionary(k=>k.Key,k=>Sample(k.Value),StringComparer.Ordinal),
            stories=Sample(first.Stories),
            base_elevation=first.BaseElevation,
            analysis=new { readiness=ResultReadiness, status_counts=first.Cases.GroupBy(c=>c.Status).ToDictionary(g=>StatusLabel(g.Key),g=>g.Count()),
                cases=Sample(first.Cases.Select(c=>new {c.Name,c.Status,label=StatusLabel(c.Status)}).ToArray()),
                all_named_cases_represented=completeCaseRoster, output_selection="NOT_READ_OR_CHANGED" },
            load_patterns=Sample(first.Patterns),
            load_pattern_definitions_complete=first.Patterns.Length==first.Rosters["load_patterns"].Length,
            solver=first.Solver,
            requested_frame_ids=frames,
            frame_end_evidence=first.Frames,
            engineering_status="NOT_CHECKED",
            next=new[]{"Verify exact model and present units; use observed IDs, not visual labels.",
                "Choose adopted code/edition and verify load and stiffness basis; use named case/step and finished-result guards.",
                "Frame end records are topology and local-axis evidence, NOT secondary/support or release stability approval.",
                "Use exact table schema, fields and paging for detailed results; any missing status remains NOT_CHECKED.",
                "Review/apply are separate. Snapshot is not authorization and cannot prove unchanged unobserved inputs or unsaved edits."}
        };
    }

    private Capture CaptureOnce(string[] requested)
    {
        var start=ReadIdentity();
        var lists=new Dictionary<string,string[]>(StringComparer.Ordinal)
        {
            ["points"]=Names("PointObj"),["frames"]=Names("FrameObj"),["areas"]=Names("AreaObj"),
            ["load_patterns"]=Names("LoadPatterns"),["load_cases"]=Names("LoadCases"),["load_combinations"]=Names("RespCombo"),
            ["materials"]=Names("PropMaterial",true),["frame_sections"]=Names("PropFrame",true),["area_sections"]=Names("PropArea",true)
        };
        var (baseElev,stories)=ReadStories();
        var cases=Cases();
        // All names are fingerprinted; definitions of the first sixteen patterns are read
        // deterministically irrespective of display sampling limit. Do not assert omitted factors.
        var patterns=lists["load_patterns"].Take(16).Select(ReadPattern).ToArray();
        var solver=ReadSolver();
        var evidence=requested.Select(id=>{
            if(!lists["frames"].Contains(id,StringComparer.Ordinal))throw new ArgumentException("Requested frame ID not in exact model roster.");
            return ReadFrame(id,lists);
        }).ToArray();
        var finish=ReadIdentity();
        if(start!=finish)throw new InvalidOperationException("Model identity/units/lock changed during read.");
        return new(start,lists,stories,baseElev,cases,patterns,solver,evidence);
    }
    private Identity ReadIdentity()
    {
        if(!adapter.IsConnected)throw new InvalidOperationException("Explicitly connect to the intended existing ETABS model first; no automatic attachment.");
        var s=adapter.GetStatus();
        if(!s.Connected||!Path.IsPathFullyQualified(s.ModelFile)||s.ModelFile.Length>2048||
           !Path.GetExtension(s.ModelFile).Equals(".edb",StringComparison.OrdinalIgnoreCase)&&
           !EtabsSavedModelPath.IsWorkingAlias(s.ModelFile)||
           string.IsNullOrWhiteSpace(s.EtabsVersion)||s.MajorVersion is not (22 or 23 or 24)||
           string.IsNullOrWhiteSpace(s.ConnectionMode)||s.PresentUnits is null||
           !EtabsConstants.Units.ContainsKey(s.PresentUnits)||s.ModelIsLocked is not bool locked)
            throw new InvalidOperationException("Saved-model identity, supported version, lock or units not verified. Context withheld.");
        return new(s.ModelFile,s.EtabsVersion,s.MajorVersion.Value,s.ConnectionMode,s.PresentUnits,locked);
    }
    private static string Digest(Capture capture)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(capture)));
    private static bool ValidName(string? s)=>!string.IsNullOrWhiteSpace(s)&&s.Length<=MaxName&&!s.Any(char.IsControl);
    private static string Name(object? a,string what)=>a is string s&&ValidName(s)?s:throw new InvalidOperationException($"Invalid {what} identity.");
    private static int Int(object? a,string what)=>a is int i?i:throw new InvalidOperationException($"Incomplete {what} integer evidence.");
    // The verified typed CSI dispatch preserves boxed enum ByRef outputs; only
    // designated enum fields admit an int-backed enum. Count/status slots stay strict ints.
    private static int EnumCode(object? a,string what)=>a is Enum e&&Enum.GetUnderlyingType(e.GetType())==typeof(int)
        ?Convert.ToInt32(e,System.Globalization.CultureInfo.InvariantCulture):Int(a,what);
    private static double D(object? a,string what)=>a is double d&&double.IsFinite(d)?d:throw new InvalidOperationException($"Incomplete {what} numeric evidence.");
    private static bool B(object? a,string what)=>a is bool b?b:throw new InvalidOperationException($"Incomplete {what} boolean evidence.");
    private static string StatusLabel(int n)=>n switch{1=>"Not Run",2=>"Could Not Start",3=>"Not Finished",4=>"Finished",_=>"Unknown"};
    private object?[] Call(string iface,string method,object?[] args,params int[] refs)
    {
        if(adapter.InvokeCom(iface,method,args,refs)is not int rc||rc!=0)
            throw new InvalidOperationException($"Read-only {iface}.{method} failed. No default inferred.");
        return args;
    }
    private static T[] ArrayOf<T>(object? value,int n,string what)
        =>n>=0&&n<=MaxRoster&&value is T[] arr&&arr.Length==n?arr:
            n==0&&value is null?[]:throw new InvalidOperationException($"Incomplete {what} array evidence.");
    private static string[] Named(object? value,int n,string what)
    {
        var arr=ArrayOf<string>(value,n,what);
        if(arr.Any(x=>!ValidName(x))||arr.Distinct(StringComparer.Ordinal).Count()!=n)
            throw new InvalidOperationException($"Invalid or duplicate {what} names.");
        return arr;
    }
    private string[] Names(string iface,bool withFilter=false)
    {
        var a=Call(iface,"GetNameList",withFilter?[0,Array.Empty<string>(),0]:[0,Array.Empty<string>()],0,1);
        return Named(a[1],Int(a[0],iface),iface).Order(StringComparer.Ordinal).ToArray();
    }
    private (double,Story[]) ReadStories()
    {
        var a=Call("Story","GetStories_2",[0.0,0,Array.Empty<string>(),Array.Empty<double>(),Array.Empty<double>(),Array.Empty<bool>(),
            Array.Empty<string>(),Array.Empty<bool>(),Array.Empty<double>(),Array.Empty<int>()],0,1,2,3,4,5,6,7,8,9);
        int n=Int(a[1],"story count");var names=Named(a[2],n,"stories");var z=ArrayOf<double>(a[3],n,"story elevation");var h=ArrayOf<double>(a[4],n,"story height");
        if(z.Any(x=>!double.IsFinite(x))||h.Any(x=>!double.IsFinite(x)||x<0))throw new InvalidOperationException("Invalid story geometry.");
        return(D(a[0],"base elevation"),names.Select((name,i)=>new Story(name,z[i],h[i])).ToArray());
    }
    private Case[] Cases()
    {
        var a=Call("Analyze","GetCaseStatus",[0,Array.Empty<string>(),Array.Empty<int>()],0,1,2);
        int n=Int(a[0],"case count");var names=Named(a[1],n,"analysis cases");var status=ArrayOf<int>(a[2],n,"case statuses");
        if(status.Any(x=>x is <1 or >4))throw new InvalidOperationException("Unknown analysis status code.");
        return names.Select((name,i)=>new Case(name,status[i])).OrderBy(c=>c.Name,StringComparer.Ordinal).ToArray();
    }
    private Pattern ReadPattern(string name)
    {
        var type=Call("LoadPatterns","GetLoadType",[name,0],1);var weight=Call("LoadPatterns","GetSelfWTMultiplier",[name,0.0],1);
        return new(name,EnumCode(type[1],"pattern type"),D(weight[1],"self weight"));
    }
    private Solver ReadSolver()
    {
        var a=Call("Analyze","GetSolverOption_2",[0,0,0,""],0,1,2,3);
        return new(Int(a[0],"solver"),Int(a[1],"process"),Int(a[2],"parallel runs"),a[3] is string s&&s.Length<=MaxName?s:throw new InvalidOperationException("Unknown stiff case."));
    }
    private Frame ReadFrame(string id,Dictionary<string,string[]> lists)
    {
        var p=Call("FrameObj","GetPoints",[id,"",""],1,2); string i=Name(p[1],"I point"),j=Name(p[2],"J point");
        if(i==j||!lists["points"].Contains(i,StringComparer.Ordinal)||!lists["points"].Contains(j,StringComparer.Ordinal))
            throw new InvalidOperationException("Frame endpoints not verified in point roster.");
        var lab=Call("FrameObj","GetLabelFromName",[id,"",""],1,2);
        var sec=Call("FrameObj","GetSection",[id,"",""],1,2);
        var orientation=Call("FrameObj","GetDesignOrientation",[id,0],1);
        var axes=Call("FrameObj","GetLocalAxes",[id,0.0,false],1,2);
        var release=Call("FrameObj","GetReleases",[id,Array.Empty<bool>(),Array.Empty<bool>(),Array.Empty<double>(),Array.Empty<double>()],1,2,3,4);
        var ri=ArrayOf<bool>(release[1],6,"I release");var rj=ArrayOf<bool>(release[2],6,"J release");
        var si=ArrayOf<double>(release[3],6,"I springs");var sj=ArrayOf<double>(release[4],6,"J springs");
        if(si.Concat(sj).Any(x=>!double.IsFinite(x)))throw new InvalidOperationException("Invalid partial fixity.");
        return new(id,Name(lab[1],"frame label"),Name(lab[2],"story"),Name(sec[1],"section"),EnumCode(orientation[1],"orientation"),D(axes[1],"axes"),B(axes[2],"advanced axes"),
            ri,rj,si,sj,ReadEnd(i,id,lists),ReadEnd(j,id,lists));
    }
    private End ReadEnd(string point,string id,Dictionary<string,string[]> lists)
    {
        var a=Call("PointObj","GetCoordCartesian",[point,0.0,0.0,0.0,"Global"],1,2,3);
        var r=Call("PointObj","GetRestraint",[point,Array.Empty<bool>()],1);
        var c=Call("PointObj","GetConnectivity",[point,0,Array.Empty<int>(),Array.Empty<string>(),Array.Empty<int>()],1,2,3,4);
        int n=Int(c[1],"connection count");if(n<1||n>MaxConnections)throw new InvalidOperationException("Connection roster absent or exceeds 40; narrow independent review required.");
        var typ=ArrayOf<int>(c[2],n,"connection type");var names=ArrayOf<string>(c[3],n,"connection names");var nums=ArrayOf<int>(c[4],n,"connection point numbers");
        if(names.Any(x=>!ValidName(x)))throw new InvalidOperationException("Invalid connection names.");
        var connections=new List<Connection>();
        for(int k=0;k<n;k++)
        {
            string detail="UNREVIEWED_OBJECT_TYPE";
            if(typ[k]==2)
            {
                if(!lists["frames"].Contains(names[k],StringComparer.Ordinal))throw new InvalidOperationException("Unknown connected frame.");
                var fp=Call("FrameObj","GetPoints",[names[k],"",""],1,2);
                if(Name(fp[1],"connected frame I")!=point&&Name(fp[2],"connected frame J")!=point)
                    throw new InvalidOperationException("Connected frame does not share physical endpoint.");
                var o=Call("FrameObj","GetDesignOrientation",[names[k],0],1);
                detail=$"frame_orientation_code={EnumCode(o[1],"orientation")}; endpoints={fp[1]},{fp[2]}";
            }
            else if(typ[k]==5)
            {
                if(!lists["areas"].Contains(names[k],StringComparer.Ordinal))throw new InvalidOperationException("Unknown connected area.");
                var pts=Call("AreaObj","GetPoints",[names[k],0,Array.Empty<string>()],1,2);
                if(!Named(pts[2],Int(pts[1],"area corners"),"area corners").Contains(point,StringComparer.Ordinal))
                    throw new InvalidOperationException("Connected area does not share physical corner.");
                var o=Call("AreaObj","GetDesignOrientation",[names[k],0],1);
                var op=Call("AreaObj","GetOpening",[names[k],false],1);
                detail=$"area_orientation_code={EnumCode(o[1],"orientation")}; opening={B(op[1],"opening")}";
            }
            connections.Add(new(typ[k],names[k],nums[k],detail));
        }
        if(connections.Select(x=>(x.Type,x.Name,x.NativePointNumber)).Distinct().Count()!=n||
           !connections.Any(x=>x.Type==2&&x.Name==id))
            throw new InvalidOperationException("Duplicate or incomplete target frame connectivity.");
        return new(new(point,D(a[1],"X"),D(a[2],"Y"),D(a[3],"Z")),ArrayOf<bool>(r[1],6,"restraints"),
            connections.OrderBy(x=>x.Type).ThenBy(x=>x.Name,StringComparer.Ordinal).ThenBy(x=>x.NativePointNumber).ToArray());
    }
}
