using System.Text.Json;

namespace OptiStruct.Application.Audit;

public enum OperationMode
{
    ReadOnly,
    ModifiesModel
}

public sealed record AuditEntry(
    string EntryId,
    DateTimeOffset TimestampUtc,
    string Actor,
    string Operation,
    OperationMode Mode,
    bool DryRun,
    bool Succeeded,
    string ParametersSummary,
    string ResultSummary,
    int? ApiReturnCode = null);

public interface IAuditLogger
{
    AuditEntry Record(
        string actor,
        string operation,
        OperationMode mode,
        bool dryRun,
        bool succeeded,
        string parametersSummary,
        string resultSummary,
        int? apiReturnCode = null);

    IReadOnlyList<AuditEntry> GetEntries(int maxCount = 200);
    string ExportJson();
    string ExportMarkdown();
}

/// <summary>
/// Thread-safe audit trail recording every read/write/dry-run operation across Desktop, CSI Plugin, and MCP.
/// Optionally appends JSONL lines to a local log file when configured.
/// </summary>
public sealed class AuditLogger : IAuditLogger
{
    private readonly object _gate = new();
    private readonly List<AuditEntry> _entries = new();
    private readonly string? _jsonlFilePath;

    public AuditLogger(string? jsonlFilePath = null) => _jsonlFilePath = jsonlFilePath;

    public AuditEntry Record(
        string actor,
        string operation,
        OperationMode mode,
        bool dryRun,
        bool succeeded,
        string parametersSummary,
        string resultSummary,
        int? apiReturnCode = null)
    {
        var entry = new AuditEntry(
            EntryId: Guid.NewGuid().ToString("N")[..10],
            TimestampUtc: DateTimeOffset.UtcNow,
            Actor: actor,
            Operation: operation,
            Mode: mode,
            DryRun: dryRun,
            Succeeded: succeeded,
            ParametersSummary: parametersSummary,
            ResultSummary: resultSummary,
            ApiReturnCode: apiReturnCode);

        lock (_gate)
        {
            _entries.Add(entry);
            if (!string.IsNullOrWhiteSpace(_jsonlFilePath))
            {
                try
                {
                    string? dir = Path.GetDirectoryName(_jsonlFilePath);
                    if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
                    File.AppendAllText(_jsonlFilePath, JsonSerializer.Serialize(entry) + Environment.NewLine);
                }
                catch { /* Non-fatal if file log is unwritable */ }
            }
        }
        return entry;
    }

    public IReadOnlyList<AuditEntry> GetEntries(int maxCount = 200)
    {
        lock (_gate)
        {
            int skip = Math.Max(0, _entries.Count - Math.Max(1, maxCount));
            return _entries.Skip(skip).Reverse().ToList();
        }
    }

    public string ExportJson()
    {
        lock (_gate)
        {
            return JsonSerializer.Serialize(_entries, new JsonSerializerOptions { WriteIndented = true });
        }
    }

    public string ExportMarkdown()
    {
        var list = GetEntries(500);
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("# OptiStruct ETABS — Operation Audit Trail");
        sb.AppendLine();
        sb.AppendLine("| Time (UTC) | ID | Actor | Operation | Mode | DryRun | Status | Summary |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|");
        foreach (var e in list)
        {
            sb.AppendLine($"| {e.TimestampUtc:yyyy-MM-dd HH:mm:ss} | `{e.EntryId}` | {e.Actor} | `{e.Operation}` | {e.Mode} | {e.DryRun} | {(e.Succeeded ? "OK" : "FAIL")} | {e.ResultSummary.Replace("|", "\\|")} |");
        }
        return sb.ToString();
    }
}
