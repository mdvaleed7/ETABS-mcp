namespace EtabsMcp.Server;

// Read-only snapshot of actual DatabaseTables display scope and Results.Setup.
// Native ETABS24 failed to restore display cases after a temporary write.
// Never call a selection setter; require the operator's existing display scope.
internal sealed class EdbDisplayScope : IDisposable
{
    private readonly IEtabsAdapter _adapter;
    private readonly string[] _cases, _combos, _displayCases, _displayCombos;
    private readonly (string Name,bool IsCase,bool Selected)[] _originalResultFlags;

    private EdbDisplayScope(IEtabsAdapter adapter,string[] cases,string[] combos)
    {
        _adapter=adapter;
        _cases=(string[])cases.Clone();
        _combos=(string[])combos.Clone();
        VerifyInventory();
        _displayCases=ReadDisplay(true);
        _displayCombos=ReadDisplay(false);
        if (_displayCases.Any(c=>!cases.Contains(c,StringComparer.Ordinal)) ||
            _displayCombos.Any(c=>!combos.Contains(c,StringComparer.Ordinal)))
            throw new InvalidOperationException("Display selection includes unknown cases/combos; results NOT CHECKED.");
        _originalResultFlags=cases.Select(n=>(n,true,ReadResultFlag(n,true)))
            .Concat(combos.Select(n=>(n,false,ReadResultFlag(n,false)))).ToArray();
    }

    internal static EdbDisplayScope Select(IEtabsAdapter adapter,string[] cases,string[] combos,string name,bool isCase)
    {
        var scope=new EdbDisplayScope(adapter,cases,combos);
        scope.VerifySelected(name,isCase);
        return scope;
    }

    internal bool ContainsDisplayedOutput(string name) =>
        _displayCases.Contains(name,StringComparer.Ordinal)||_displayCombos.Contains(name,StringComparer.Ordinal);

    internal void VerifySelected(string name,bool isCase)
    {
        VerifyUnchanged();
        if (!(isCase?_displayCases:_displayCombos).Contains(name,StringComparer.Ordinal))
            throw new InvalidOperationException("Requested exact output is not in the existing ETABS DatabaseTables display selection. Select it manually in ETABS and retry; results NOT CHECKED. MCP did not change selections.");
    }

    private static bool Equal(string[] a,string[] b) =>
        a.Length==b.Length && a.Distinct(StringComparer.Ordinal).Count()==a.Length &&
        b.Distinct(StringComparer.Ordinal).Count()==b.Length && a.ToHashSet(StringComparer.Ordinal).SetEquals(b);

    private static void RequireOk(object? ret,string operation)
    {
        if (ret is not int rc || rc!=0)
            throw new InvalidOperationException(operation+" failed ("+(ret?.ToString()??"no return code")+").");
    }

    private void VerifyInventory()
    {
        if(!Equal(_adapter.GetLoadCaseNames().ToArray(),_cases)||
            !Equal(_adapter.GetLoadComboNames().ToArray(),_combos))
            throw new InvalidOperationException("Output case/combination inventory changed during table query; results NOT CHECKED.");
    }

    private string[] ReadDisplay(bool isCase)
    {
        if(!isCase && _combos.Length==0)
        {
            // Successful exact zero inventory, NOT a failed display getter,
            // establishes that no combo can be selected.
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

    private bool ReadResultFlag(string name,bool isCase)
    {
        var(selected,rc)=isCase?_adapter.GetCaseSelectedForOutput(name):_adapter.GetComboSelectedForOutput(name);
        RequireOk(rc,"Snapshot named Results.Setup flag");
        return selected;
    }

    private void VerifyUnchanged()
    {
        VerifyInventory();
        if(!Equal(ReadDisplay(true),_displayCases)||!Equal(ReadDisplay(false),_displayCombos)||
            _originalResultFlags.Any(f=>ReadResultFlag(f.Name,f.IsCase)!=f.Selected))
            throw new InvalidOperationException("ETABS output selection changed during read; results NOT CHECKED. MCP did not write selections; check the current application state.");
    }

    // No restoring setter is used. A changed or unreadable state throws, including on table read failure.
    public void Dispose()=>VerifyUnchanged();
}
