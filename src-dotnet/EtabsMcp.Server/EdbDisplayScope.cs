namespace EtabsMcp.Server;

// DatabaseTables display scope is distinct API surface from Results.Setup.
// Because installed CSI versions may couple state, capture and verify both.
internal sealed class EdbDisplayScope : IDisposable
{
    private readonly IEtabsAdapter _adapter;
    private readonly string[] _originalCases, _originalCombos;
    private readonly (string Name,bool IsCase,bool Selected)[] _originalResultFlags;
    private readonly bool _emptyComboRoster;
    private bool _changed;

    private EdbDisplayScope(IEtabsAdapter adapter,string[] cases,string[] combos)
    {
        _adapter=adapter;
        _emptyComboRoster=combos.Length==0;
        _originalCases=ReadDisplay(true);
        _originalCombos=ReadDisplay(false);
        if (_originalCases.Any(c=>!cases.Contains(c,StringComparer.Ordinal)) ||
            _originalCombos.Any(c=>!combos.Contains(c,StringComparer.Ordinal)))
            throw new InvalidOperationException("Display selection includes unknown cases/combos; cannot safely restore.");
        _originalResultFlags=cases.Select(n=>(n,true,ReadResultFlag(n,true)))
            .Concat(combos.Select(n=>(n,false,ReadResultFlag(n,false)))).ToArray();
    }

    internal static EdbDisplayScope Select(IEtabsAdapter adapter,string[] cases,string[] combos,string name,bool isCase)
    {
        var scope=new EdbDisplayScope(adapter,cases,combos);
        try
        {
            string[] desiredCases=isCase?[name]:[];
            string[] desiredCombos=isCase?[]:[name];
            if (!Equal(scope._originalCases,desiredCases))
            {
                scope._changed=true; // Setters can fail after altering vendor state.
                scope.WriteDisplay(true,desiredCases);
            }
            if (!Equal(scope.ReadDisplay(false),desiredCombos))
            {
                scope._changed=true;
                scope.WriteDisplay(false,desiredCombos);
            }
            scope.VerifySelected(name,isCase);
            return scope;
        }
        catch { scope.Dispose(); throw; }
    }

    internal void VerifySelected(string name,bool isCase)
    {
        if (!Equal(ReadDisplay(true),isCase?[name]:[]) || !Equal(ReadDisplay(false),isCase?[]:[name]))
            throw new InvalidOperationException("DatabaseTables display selection did not match exact named case/combination.");
    }

    private static bool Equal(string[] a,string[] b) =>
        a.Length==b.Length && a.ToHashSet(StringComparer.Ordinal).SetEquals(b);

    private static void RequireOk(object? ret,string operation)
    {
        if (ret is not int rc || rc!=0)
            throw new InvalidOperationException(operation+" failed ("+(ret?.ToString()??"no return code")+").");
    }

    private string[] ReadDisplay(bool isCase)
    {
        if(!isCase && _emptyComboRoster)
        {
            // ETABS24 returns rc1 for display combo selection in the proven
            // no-combination fixture. Do NOT call it or interpret any error.
            // Re-read verified inventory each time; external changes fail closed.
            if(_adapter.GetLoadComboNames().Count!=0)
                throw new InvalidOperationException("Combination inventory changed during the result read.");
            return [];
        }
        string method=isCase?"GetLoadCasesSelectedForDisplay":"GetLoadCombinationsSelectedForDisplay";
        object?[] args={0,Array.Empty<string>()};
        RequireOk(_adapter.InvokeCom("DatabaseTables",method,args,[0,1]),method);
        if(args[0] is not int count || args[1] is not string[] values || count<0 ||
            count!=values.Length || values.Any(string.IsNullOrWhiteSpace) ||
            values.Distinct(StringComparer.Ordinal).Count()!=values.Length)
            throw new InvalidOperationException("DatabaseTables display selection snapshot malformed.");
        return (string[])values.Clone();
    }

    private void WriteDisplay(bool isCase,string[] values)
    {
        if(!isCase && _emptyComboRoster)
            throw new InvalidOperationException("No combination roster exists; combination display setter prohibited.");
        string method=isCase?"SetLoadCasesSelectedForDisplay":"SetLoadCombinationsSelectedForDisplay";
        object?[] args={(string[])values.Clone()};
        RequireOk(_adapter.InvokeCom("DatabaseTables",method,args,[0]),method);
    }

    private bool ReadResultFlag(string name,bool isCase)
    {
        var(selected,rc)=isCase?_adapter.GetCaseSelectedForOutput(name):_adapter.GetComboSelectedForOutput(name);
        RequireOk(rc,"Snapshot named Results.Setup flag");
        return selected;
    }

    public void Dispose()
    {
        if (!_changed)
        {
            if(!Equal(ReadDisplay(true),_originalCases)||!Equal(ReadDisplay(false),_originalCombos)||
                _originalResultFlags.Any(f=>ReadResultFlag(f.Name,f.IsCase)!=f.Selected))
                throw new InvalidOperationException("Output selection changed during read; results NOT CHECKED.");
            return;
        }
        _changed=false;
        var failures=new List<string>();
        void Attempt(Action action,string label)
        {
            try{action();}catch{failures.Add(label);}
        }
        Attempt(()=> {if(!Equal(ReadDisplay(true),_originalCases))WriteDisplay(true,_originalCases);},"display cases");
        Attempt(()=> {if(!Equal(ReadDisplay(false),_originalCombos))WriteDisplay(false,_originalCombos);},"display combinations");
        foreach(var flag in _originalResultFlags)
            Attempt(()=>
            {
                if(ReadResultFlag(flag.Name,flag.IsCase)==flag.Selected)return;
                int rc=flag.IsCase?_adapter.SetCaseSelectedForOutput(flag.Name,flag.Selected):_adapter.SetComboSelectedForOutput(flag.Name,flag.Selected);
                RequireOk(rc,"Restore Results.Setup flag");
            },"result flag "+flag.Name);
        Attempt(()=> {if(!Equal(ReadDisplay(true),_originalCases)||!Equal(ReadDisplay(false),_originalCombos))
            throw new InvalidOperationException();},"display readback");
        Attempt(()=> {if(_originalResultFlags.Any(f=>ReadResultFlag(f.Name,f.IsCase)!=f.Selected))
            throw new InvalidOperationException();},"result flag readback");
        if(failures.Count>0)throw new InvalidOperationException("Output restoration unverified: "+string.Join(", ",failures)+". Results NOT CHECKED.");
    }
}
