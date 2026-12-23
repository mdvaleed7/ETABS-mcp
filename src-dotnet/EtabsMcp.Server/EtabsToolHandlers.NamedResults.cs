using System.Globalization;

namespace EtabsMcp.Server;

// Named results are model evidence only, never an engineering acceptance.
// Installed ETABS24 signatures and the actual typed Helper control were verified.
public sealed partial class EtabsToolHandlers
{
    private static void RequireNativeResultOk(object? ret,string operation)
    {
        if (ret is not int rc || rc!=0)
            throw new InvalidOperationException(operation+" failed ("+(ret?.ToString()??"no return code")+").");
    }

    private EtabsStatus RequireNamedResultModel()
    {
        var status = _etabs.GetStatus();
        if (!status.Connected || status.ModelIsLocked != true ||
            string.IsNullOrWhiteSpace(status.ModelFile) || string.IsNullOrWhiteSpace(status.PresentUnits))
            throw new InvalidOperationException("A connected, identified, locked analysis model with known units is required for named result reads.");
        return status;
    }

    private void VerifyNamedResultModel(EtabsStatus expected)
    {
        var actual = RequireNamedResultModel();
        if (!string.Equals(actual.ModelFile, expected.ModelFile, StringComparison.OrdinalIgnoreCase) ||
            actual.PresentUnits != expected.PresentUnits || actual.EtabsVersion != expected.EtabsVersion ||
            actual.ConnectionMode != expected.ConnectionMode)
            throw new InvalidOperationException("ETABS model identity, units, version or connection changed during the result read.");
    }

    private (string[] Cases, string[] Combos) ReadOutputInventory()
    {
        var cases = _etabs.GetLoadCaseNames().ToArray();
        var combos = _etabs.GetLoadComboNames().ToArray();
        if (cases.Concat(combos).Any(string.IsNullOrWhiteSpace) ||
            cases.Concat(combos).Distinct(StringComparer.Ordinal).Count() != cases.Length + combos.Length)
            throw new InvalidOperationException("Missing or ambiguous ETABS load case/combination inventory.");
        return (cases, combos);
    }

    private void RequireFinishedCase(string name)
    {
        var status = ReadAnalysisStatus().Where(row => row.case_name == name).ToArray();
        if (status.Length != 1 || status[0].status_code != 4)
            throw new InvalidOperationException($"The exact ETABS case '{name}' is not Finished; result NOT CHECKED.");
    }

    private T WithVerifiedNamedOutput<T>(string name, bool isCase, Func<T> read)
    {
        (bool Selected, int ReturnCode) Get() => isCase
            ? _etabs.GetCaseSelectedForOutput(name) : _etabs.GetComboSelectedForOutput(name);
        int Set(bool value) => isCase ? _etabs.SetCaseSelectedForOutput(name, value) : _etabs.SetComboSelectedForOutput(name, value);
        var initial = Get();
        RequireNativeResultOk(initial.ReturnCode, "Read exact CSI output selection");
        if (initial.Selected)
        {
            var result=read();
            var after=Get();
            RequireNativeResultOk(after.ReturnCode,"Verify original CSI output selection");
            if(!after.Selected)throw new InvalidOperationException("Original output selection changed during read; results NOT CHECKED.");
            return result;
        }
        try
        {
            RequireNativeResultOk(Set(true), "Temporarily select exact CSI output");
            var enabled = Get();
            RequireNativeResultOk(enabled.ReturnCode, "Read back exact output selection");
            if (!enabled.Selected) throw new InvalidOperationException("Exact output selection did not become active.");
            return read();
        }
        finally
        {
            // Even failed setters can partially change native state. Do not accept output unless restored.
            RequireNativeResultOk(Set(false), "Restore prior CSI output selection");
            var restored = Get();
            RequireNativeResultOk(restored.ReturnCode, "Verify restored CSI output selection");
            if (restored.Selected) throw new InvalidOperationException("Prior CSI output selection was not restored; results NOT CHECKED.");
        }
    }

    // Match the independently verified native Helper sequence: typed BaseReact first,
    // then typed StoryDrifts. BaseReact is only exact result-identity evidence here;
    // no numerical force or engineering acceptance is inferred from it.
    private void RequireTypedBaseEvidence(string name)
    {
        object?[] args = { 0, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<double>(),
            Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(),
            Array.Empty<double>(), Array.Empty<double>(), 0.0, 0.0, 0.0 };
        RequireNativeResultOk(_etabs.InvokeCom("Results", "BaseReact", args, [0,1,2,3,4,5,6,7,8,9,10,11,12]), "Results.BaseReact");
        int n = Convert.ToInt32(args[0], CultureInfo.InvariantCulture);
        var cases = ComEtabsAdapter.ToStringArray(args[1]);
        var types = ComEtabsAdapter.ToStringArray(args[2]);
        var steps = ComEtabsAdapter.ToDoubleArray(args[3]);
        if (n <= 0 || cases.Length != n || types.Length != n || steps.Length != n ||
            cases.Any(string.IsNullOrWhiteSpace) || steps.Any(x => !double.IsFinite(x)) ||
            !cases.Contains(name, StringComparer.Ordinal))
            throw new InvalidOperationException("Exact named typed base-reaction identity not available; drift NOT CHECKED.");
        foreach (var index in Enumerable.Range(4,6))
        {
            var values = ComEtabsAdapter.ToDoubleArray(args[index]);
            if (values.Length != n || values.Any(x => !double.IsFinite(x)))
                throw new InvalidOperationException("Incomplete/nonfinite typed base reaction; drift NOT CHECKED.");
        }
    }

    private List<StoryDriftRow> ReadNamedStoryDrifts(IReadOnlyDictionary<string,string> requests)
    {
        var model = RequireNamedResultModel();
        var inventory = ReadOutputInventory();
        var storyNames = _etabs.GetStoryNames();
        var stories = storyNames.ToHashSet(StringComparer.Ordinal);
        if (stories.Count == 0 || stories.Count != storyNames.Count || stories.Any(string.IsNullOrWhiteSpace))
            throw new InvalidOperationException("Missing or ambiguous model stories.");
        var accepted = new List<StoryDriftRow>();
        foreach (var group in requests.GroupBy(kv => kv.Value, StringComparer.Ordinal))
        {
            string name = group.Key;
            bool isCase = inventory.Cases.Contains(name, StringComparer.Ordinal);
            if (!isCase && !inventory.Combos.Contains(name, StringComparer.Ordinal))
                throw new InvalidOperationException($"Output '{name}' not found.");
            if (isCase) RequireFinishedCase(name);
            var directions = group.Select(kv => kv.Key.ToUpperInvariant()).ToHashSet(StringComparer.Ordinal);
            var rows = WithVerifiedNamedOutput(name, isCase, () =>
            {
                RequireTypedBaseEvidence(name);
                var table = _etabs.GetStoryDrifts();
                RequireNativeResultOk(table.ReturnCode, "Results.StoryDrifts");
                if (table.DeclaredCount <= 0 || table.Rows.Count != table.DeclaredCount)
                    throw new InvalidOperationException("Empty or inconsistent StoryDrifts output.");
                var selected = new List<StoryDriftRow>();
                var missing = stories.SelectMany(s => directions.Select(d => (s,d))).ToHashSet();
                var rowKeys = new HashSet<(string,string,string,double)>();
                foreach (var row in table.Rows.Where(r => r.LoadCase == name))
                {
                    var direction = row.Direction.ToUpperInvariant();
                    if (!directions.Contains(direction)) continue;
                    if (!stories.Contains(row.Story) || !double.IsFinite(row.DriftRatio) || !double.IsFinite(row.StepNum) ||
                        !rowKeys.Add((row.Story,direction,row.StepType,row.StepNum)))
                        throw new InvalidOperationException("Unknown story, duplicate step identity, or nonfinite exact drift row.");
                    missing.Remove((row.Story,direction));
                    selected.Add(row);
                }
                if (missing.Count != 0)
                    throw new InvalidOperationException($"Missing drift results for {missing.Count} exact story/case/direction pair(s).");
                return selected;
            });
            VerifyNamedResultModel(model);
            if (isCase) RequireFinishedCase(name);
            accepted.AddRange(rows);
        }
        return accepted;
    }

    private string ReadNamedStoryForces(string name)
    {
        var model = RequireNamedResultModel();
        var inventory = ReadOutputInventory();
        bool isCase = inventory.Cases.Contains(name, StringComparer.Ordinal);
        if (!isCase && !inventory.Combos.Contains(name, StringComparer.Ordinal))
            throw new InvalidOperationException($"Output '{name}' not found.");
        if (isCase) RequireFinishedCase(name);
        string response;
        using (var scope = EdbDisplayScope.Select(_etabs, inventory.Cases, inventory.Combos, name, isCase))
        {
            // Direct verified table signature, reject truncated row buffers and stale case names.
            object?[] args = { "Story Forces", Array.Empty<string>(), "All", 0, Array.Empty<string>(), 0, Array.Empty<string>() };
            RequireNativeResultOk(_etabs.InvokeCom("DatabaseTables","GetTableForDisplayArray",args,[1,3,4,5,6]), "DatabaseTables.GetTableForDisplayArray");
            var fields = ComEtabsAdapter.ToStringArray(args[4]);
            var data = ComEtabsAdapter.ToStringArray(args[6]);
            int n = Convert.ToInt32(args[5],CultureInfo.InvariantCulture);
            if (n <= 0 || fields.Length == 0 || (long)n * fields.Length != data.LongLength ||
                fields.Any(string.IsNullOrWhiteSpace) || fields.Distinct(StringComparer.Ordinal).Count() != fields.Length)
                throw new InvalidOperationException("Empty, malformed or truncated Story Forces table.");
            string[] mandatory = ["Story","OutputCase","Location","P","VX","VY","T","MX","MY"];
            if (mandatory.Any(f => !fields.Contains(f,StringComparer.Ordinal)))
                throw new InvalidOperationException("Story Forces table omits required identity or force fields.");
            var displayRows = Enumerable.Range(0,n).Select(r => fields.Select((key,c)=>(key,value:data[r*fields.Length+c]))
                .ToDictionary(x=>x.key,x=>x.value,StringComparer.Ordinal)).ToArray();
            if(displayRows.Any(row=>!scope.ContainsDisplayedOutput(row["OutputCase"])))
                throw new InvalidOperationException("Table returned an output outside the verified existing display scope; results NOT CHECKED.");
            var rows=displayRows.Where(row=>row["OutputCase"]==name).ToArray();
            if(rows.Length==0)
                throw new InvalidOperationException("No exact requested case rows returned by the existing display table; results NOT CHECKED.");
            var stories = _etabs.GetStoryNames();
            if (stories.Count == 0 || stories.Any(string.IsNullOrWhiteSpace) || stories.Distinct(StringComparer.Ordinal).Count() != stories.Count ||
                rows.Any(row=>row["OutputCase"] != name || !stories.Contains(row["Story"],StringComparer.Ordinal) ||
                    row["Location"] is not ("Top" or "Bottom") ||
                    mandatory.Skip(3).Any(f=>!double.TryParse(row[f],NumberStyles.Float,CultureInfo.InvariantCulture,out var value) || !double.IsFinite(value))) ||
                stories.Any(story=>new[]{"Top","Bottom"}.Any(loc=>!rows.Any(row=>row["Story"]==story && row["Location"]==loc))))
                throw new InvalidOperationException("Incomplete, stale, or nonnumeric named Story Forces result.");
            scope.VerifySelected(name,isCase);
            response=Ok(new { table_key="Story Forces",fields,rows,model_display_units=model.PresentUnits,
                requested_case_or_combination=name,display_total_rows=n },$"Retrieved {rows.Length} verified named rows from existing 'Story Forces' display.");
        }
        VerifyNamedResultModel(model);
        if (isCase) RequireFinishedCase(name);
        return response;
    }
}
