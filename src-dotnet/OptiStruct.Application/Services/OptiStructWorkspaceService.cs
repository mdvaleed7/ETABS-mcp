using System.Text;
using OptiStruct.Application.Audit;
using OptiStruct.Application.Interfaces;
using OptiStruct.Core.CodeBasis;
using OptiStruct.Core.Results;
using OptiStruct.Engineering.Foundation;
using OptiStruct.Engineering.QA;
using OptiStruct.Engineering.Rcc;
using OptiStruct.Engineering.Seismic;
using OptiStruct.Engineering.Steel;

namespace OptiStruct.Application.Services;

/// <summary>
/// Shared application use-case orchestrator used by BOTH OptiStruct.Desktop (WPF MVVM)
/// and OptiStruct.MCP (AI agent server), keeping MCP completely independent of WPF.
/// </summary>
public sealed class OptiStructWorkspaceService
{
    public IEtabsGateway Gateway { get; }
    public IAuditLogger Audit { get; }
    public ModelQaEngine QaEngine { get; } = new();
    public RccDesignEngine RccEngine { get; } = new();
    public SteelDesignEngine SteelEngine { get; } = new();
    public FoundationDesignEngine FoundationEngine { get; } = new();
    public SeismicDesignEngine SeismicEngine { get; } = new();

    public OptiStructWorkspaceService(IEtabsGateway gateway, IAuditLogger audit)
    {
        Gateway = gateway;
        Audit = audit;
    }

    public async Task<CalculationReport> RunModelQaAsync(
        DesignJurisdiction jurisdiction = DesignJurisdiction.IS_BIS,
        string actor = "Application",
        CancellationToken ct = default)
    {
        var snapshot = await Gateway.CaptureModelSnapshotAsync(ct).ConfigureAwait(false);
        var report = QaEngine.AuditModel(snapshot, jurisdiction);
        Audit.Record(actor, "RunModelQa", OperationMode.ReadOnly, false, true,
            $"jurisdiction={jurisdiction}", $"QA Overall={report.OverallStatus}, checks={report.Checks.Count}");
        return report;
    }

    public async Task<CalculationReport> RunSeismicAuditFromModelAsync(
        DesignJurisdiction jurisdiction,
        string structuralSystem,
        string modalCase,
        string driftCaseOrCombo,
        double baseDimXM = 20.0,
        double baseDimYM = 20.0,
        string actor = "Application",
        CancellationToken ct = default)
    {
        var stories = await Gateway.GetStoriesAsync(ct).ConfigureAwait(false);
        double totalH = stories.Count > 0 ? Math.Max(stories.Sum(s => s.HeightM), 1.0) : 10.0;
        var modes = await Gateway.GetModalResultsAsync(modalCase, ct).ConfigureAwait(false);
        var drifts = await Gateway.GetStoryDriftsAsync(driftCaseOrCombo, ct).ConfigureAwait(false);

        var report = SeismicEngine.EvaluateSeismicPerformance(new SeismicCheckInput(
            jurisdiction, totalH, baseDimXM, baseDimYM, structuralSystem, modes, drifts));

        Audit.Record(actor, "RunSeismicAudit", OperationMode.ReadOnly, false, true,
            $"code={jurisdiction}, modal={modalCase}, drift={driftCaseOrCombo}",
            $"Seismic Overall={report.OverallStatus}, modes={modes.Count}, drifts={drifts.Count}");
        return report;
    }

    public static string FormatCalculationReportMarkdown(CalculationReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# {report.CalculationTitle}");
        sb.AppendLine();
        sb.AppendLine($"- **Module:** `{report.ModuleName}`");
        sb.AppendLine($"- **Standard:** `{report.Basis.PrimaryCode}:{report.Basis.Edition}` (`{report.Basis.Jurisdiction}`)");
        sb.AppendLine($"- **Units:** {report.Basis.UnitConvention}");
        sb.AppendLine($"- **Overall Status:** **{report.OverallStatus}** (Max D/C = `{report.MaxUtilization:F3}`)");
        sb.AppendLine($"- **Computed (UTC):** `{report.ComputedAtUtc:yyyy-MM-dd HH:mm:ss}Z`");
        sb.AppendLine();

        sb.AppendLine("## Inputs");
        foreach (var kv in report.Inputs) sb.AppendLine($"- **{kv.Key}:** {kv.Value}");
        sb.AppendLine();

        sb.AppendLine("## Key Outputs");
        foreach (var kv in report.Outputs) sb.AppendLine($"- **{kv.Key}:** {kv.Value}");
        sb.AppendLine();

        sb.AppendLine("## Verification Checks");
        sb.AppendLine("| ID | Check | Clause | Demand | Capacity / Limit | Units | Ratio | Status |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|");
        foreach (var c in report.Checks)
            sb.AppendLine($"| `{c.CheckId}` | {c.Name} | {c.Reference} | {c.Demand:G5} | {c.CapacityOrLimit:G5} | {c.Units} | {c.UtilizationRatio:F3} | **{c.Status}** |");
        sb.AppendLine();

        if (report.Basis.Assumptions.Count > 0)
        {
            sb.AppendLine("## Assumptions");
            foreach (var a in report.Basis.Assumptions) sb.AppendLine($"- {a}");
            sb.AppendLine();
        }
        if (report.Basis.Limitations.Count > 0)
        {
            sb.AppendLine("## Limitations");
            foreach (var l in report.Basis.Limitations) sb.AppendLine($"- {l}");
            sb.AppendLine();
        }
        if (report.Warnings.Count > 0)
        {
            sb.AppendLine("## Warnings");
            foreach (var w in report.Warnings) sb.AppendLine($"- {w}");
            sb.AppendLine();
        }
        sb.AppendLine($"> {report.Disclaimer}");
        return sb.ToString();
    }
}
