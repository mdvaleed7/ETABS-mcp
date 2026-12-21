using OptiStruct.Core.CodeBasis;

namespace OptiStruct.Core.Results;

public enum CheckStatus
{
    Pass,
    Fail,
    Warning,
    NotChecked,
    RequiresVerification,
    NotApplicable
}

public sealed record EngineeringCheckItem(
    string CheckId,
    string Name,
    CodeReference Reference,
    double Demand,
    double CapacityOrLimit,
    string Units,
    double UtilizationRatio,
    CheckStatus Status,
    string FormulaOrBasis,
    string Notes = "");

/// <summary>
/// Transparent, auditable engineering calculation result.
/// Never marks unverified or incomplete checks as Pass.
/// </summary>
public sealed record CalculationReport(
    string ModuleName,
    string CalculationTitle,
    DesignBasis Basis,
    DateTimeOffset ComputedAtUtc,
    IReadOnlyDictionary<string, string> Inputs,
    IReadOnlyDictionary<string, string> Outputs,
    IReadOnlyList<EngineeringCheckItem> Checks,
    IReadOnlyList<string> Warnings,
    string Disclaimer = "Independent structural engineering calculation output. Final design acceptance requires qualified Engineer-of-Record review.")
{
    public CheckStatus OverallStatus
    {
        get
        {
            if (Checks.Count == 0) return CheckStatus.NotChecked;
            if (Checks.Any(c => c.Status == CheckStatus.Fail)) return CheckStatus.Fail;
            if (Checks.Any(c => c.Status == CheckStatus.RequiresVerification)) return CheckStatus.RequiresVerification;
            if (Checks.Any(c => c.Status == CheckStatus.NotChecked)) return CheckStatus.NotChecked;
            if (Checks.Any(c => c.Status == CheckStatus.Warning)) return CheckStatus.Warning;
            return CheckStatus.Pass;
        }
    }

    public double MaxUtilization => Checks.Count == 0 ? 0.0 : Checks.Max(c => c.UtilizationRatio);
}
