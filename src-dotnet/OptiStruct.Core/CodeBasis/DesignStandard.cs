namespace OptiStruct.Core.CodeBasis;

/// <summary>
/// Strictly separated structural engineering jurisdictions.
/// Provisions from different jurisdictions must NEVER be mixed inside a single calculation.
/// </summary>
public enum DesignJurisdiction
{
    IS_BIS,
    US_ACI_AISC,
    Eurocode
}

/// <summary>
/// Traceable code clause citation attached to every calculation and check.
/// </summary>
public sealed record CodeReference(
    DesignJurisdiction Jurisdiction,
    string StandardName,
    string Edition,
    string Clause,
    bool IsVerified = true,
    string? VerificationNote = null)
{
    public override string ToString() => $"{StandardName}:{Edition} {Clause}";
}

/// <summary>
/// Explicit engineering code basis with strict single-jurisdiction enforcement.
/// </summary>
public sealed record DesignBasis(
    DesignJurisdiction Jurisdiction,
    string PrimaryCode,
    string Edition,
    string UnitConvention,
    IReadOnlyList<string> Assumptions,
    IReadOnlyList<string> Limitations)
{
    public static void EnsureSingleJurisdiction(DesignJurisdiction expected, params CodeReference[] references)
    {
        foreach (var r in references)
        {
            if (r.Jurisdiction != expected)
            {
                throw new InvalidOperationException(
                    $"Jurisdiction mixing blocked: expected {expected} but encountered {r.Jurisdiction} ({r}). " +
                    "Do not mix provisions across IS/BIS, ACI/AISC, and Eurocodes without explicit engineering justification.");
            }
        }
    }
}
