namespace EtabsMcp.Server;

/// <summary>Temporarily changes named CSI output flags and restores every touched flag on success or failure.</summary>
internal sealed class CsiOutputScope : IDisposable
{
    private readonly IEtabsAdapter _adapter;
    private readonly Stack<(string Name, bool IsCase, bool WasSelected)> _undo = new();

    private CsiOutputScope(IEtabsAdapter adapter) => _adapter = adapter;

    internal static CsiOutputScope? Select(IEtabsAdapter adapter, string? name, bool requireCase = false)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            if (requireCase) throw new ArgumentException("An output case name is required.");
            return null;
        }

        var scope = new CsiOutputScope(adapter);
        var cases = adapter.GetLoadCaseNames();
        var combos = adapter.GetLoadComboNames();
        var caseMatches = cases.Count(n => n.Equals(name, StringComparison.Ordinal));
        var comboMatches = combos.Count(n => n.Equals(name, StringComparison.Ordinal));
        if (caseMatches + comboMatches != 1 || (requireCase && caseMatches != 1))
            throw new InvalidOperationException($"Output case/combination '{name}' is missing or ambiguous.");

        var snapshot = new List<(string Name, bool IsCase, bool WasSelected)>();
        foreach (var (names, isCase) in new[] { (cases, true), (combos, false) })
        {
            if (names.Any(string.IsNullOrWhiteSpace) || names.Distinct(StringComparer.Ordinal).Count() != names.Count)
                throw new InvalidOperationException("CSI returned an incomplete or ambiguous case/combination inventory.");
            foreach (string item in names)
            {
                var (selected, rc) = isCase
                    ? adapter.GetCaseSelectedForOutput(item)
                    : adapter.GetComboSelectedForOutput(item);
                if (rc != 0) throw new InvalidOperationException($"Could not snapshot CSI output selection for '{item}' (code {rc}).");
                snapshot.Add((item, isCase, selected));
            }
        }

        try
        {
            foreach (var item in snapshot)
            {
                bool selected = item.Name.Equals(name, StringComparison.Ordinal);
                if (selected == item.WasSelected) continue;
                // Register undo before the COM call: CSI can return an error after a partial change.
                scope._undo.Push(item);
                scope.Set(item.Name, item.IsCase, selected);
            }
            return scope;
        }
        catch
        {
            scope.Dispose();
            throw;
        }
    }

    private void Set(string name, bool isCase, bool selected)
    {
        int rc = isCase
            ? _adapter.SetCaseSelectedForOutput(name, selected)
            : _adapter.SetComboSelectedForOutput(name, selected);
        if (rc != 0)
            throw new InvalidOperationException($"CSI output selection for '{name}' returned code {rc}.");
    }

    public void Dispose()
    {
        var failures = new List<string>();
        while (_undo.TryPop(out var item))
        {
            try { Set(item.Name, item.IsCase, item.WasSelected); }
            catch (Exception) { failures.Add(item.Name); }
        }
        if (failures.Count > 0)
            throw new InvalidOperationException("CSI output selection could not be restored for: " +
                string.Join(", ", failures) + ". Verify the application output selections before continuing.");
    }
}
