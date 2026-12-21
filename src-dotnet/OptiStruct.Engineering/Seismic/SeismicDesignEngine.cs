using System.Globalization;
using OptiStruct.Core.CodeBasis;
using OptiStruct.Core.Models;
using OptiStruct.Core.Results;
using OptiStruct.Core.Validation;
using OptiStruct.Engineering.Numerical;

namespace OptiStruct.Engineering.Seismic;

public sealed record SeismicCheckInput(
    DesignJurisdiction Jurisdiction,
    double BuildingHeightM,
    double BaseDimensionXM,
    double BaseDimensionYM,
    string StructuralSystem,
    IReadOnlyList<ModalModeResult> Modes,
    IReadOnlyList<StoryDriftResult> Drifts,
    double StaticBaseShearXKn = 0.0,
    double DynamicBaseShearXKn = 0.0,
    double StaticBaseShearYKn = 0.0,
    double DynamicBaseShearYKn = 0.0,
    double? MaxTorsionalEdgeDispMm = null,
    double? MinOrAvgEdgeDispMm = null,
    double? MaxPDeltaTheta = null);

/// <summary>
/// Independent multi-jurisdiction Seismic evaluation engine:
/// - IS 1893 (Part 1):2016 & IS 16700:2023
/// - ASCE 7-22
/// - Eurocode 8 (EN 1998-1:2004)
/// Strictly isolated per jurisdiction.
/// </summary>
public sealed class SeismicDesignEngine
{
    public static double EmpiricalPeriodSeconds(DesignJurisdiction jurisdiction, double heightM, double baseDimM, string structuralSystem)
    {
        if (heightM <= 0) throw new ArgumentOutOfRangeException(nameof(heightM));
        string sys = structuralSystem.Trim().ToUpperInvariant();
        return jurisdiction switch
        {
            // IS 1893 (Part 1):2016 Cl. 7.6.2
            DesignJurisdiction.IS_BIS => sys switch
            {
                "RC_MRF" => 0.075 * Math.Pow(heightM, 0.75),
                "STEEL_MRF" => 0.085 * Math.Pow(heightM, 0.75),
                _ => baseDimM > 0 ? 0.09 * heightM / Math.Sqrt(baseDimM) : 0.075 * Math.Pow(heightM, 0.75)
            },
            // ASCE 7-22 Table 12.8-2 (metric Ct * h^x)
            DesignJurisdiction.US_ACI_AISC => sys switch
            {
                "RC_MRF" => 0.0466 * Math.Pow(heightM, 0.90),
                "STEEL_MRF" => 0.0724 * Math.Pow(heightM, 0.80),
                "STEEL_EBF" => 0.0731 * Math.Pow(heightM, 0.75),
                _ => 0.0488 * Math.Pow(heightM, 0.75)
            },
            // EN 1998-1:2004 Cl. 4.3.3.2.2 (Eq. 4.6)
            DesignJurisdiction.Eurocode => sys switch
            {
                "RC_MRF" => 0.075 * Math.Pow(heightM, 0.75),
                "STEEL_MRF" => 0.085 * Math.Pow(heightM, 0.75),
                _ => 0.050 * Math.Pow(heightM, 0.75)
            },
            _ => throw new ArgumentOutOfRangeException(nameof(jurisdiction))
        };
    }

    /// <summary>IS 1893 (Part 1):2016 Table 3 exact piecewise-linear damping multiplying factor.</summary>
    public static double Is1893DampingFactor(double dampingPercent)
    {
        ReadOnlySpan<(double X, double Y)> table = stackalloc (double, double)[]
        {
            (0.0, 3.20), (2.0, 1.40), (5.0, 1.00), (7.0, 0.90),
            (10.0, 0.80), (15.0, 0.70), (20.0, 0.60), (25.0, 0.55), (30.0, 0.50)
        };
        return StructuralMath.PiecewiseLinear(dampingPercent, table);
    }

    public CalculationReport EvaluateSeismicPerformance(SeismicCheckInput input)
    {
        var vr = new ValidationResult();
        InputValidator.RequirePositive(vr, input.BuildingHeightM, nameof(input.BuildingHeightM));
        vr.ThrowIfInvalid();

        double taX = EmpiricalPeriodSeconds(input.Jurisdiction, input.BuildingHeightM, input.BaseDimensionXM, input.StructuralSystem);
        double taY = EmpiricalPeriodSeconds(input.Jurisdiction, input.BuildingHeightM, input.BaseDimensionYM, input.StructuralSystem);

        var checks = new List<EngineeringCheckItem>();
        var warnings = new List<string>();

        (string std, string ed, double driftLimit, double torsionLimit, double pDeltaMax) = input.Jurisdiction switch
        {
            DesignJurisdiction.IS_BIS => ("IS 1893 (Part 1)", "2016", 0.004, 1.50, 0.10),
            DesignJurisdiction.US_ACI_AISC => ("ASCE 7", "2022", 0.020, 1.20, 0.10),
            DesignJurisdiction.Eurocode => ("EN 1998-1", "2004", 0.005, 1.20, 0.10),
            _ => throw new ArgumentOutOfRangeException(nameof(input.Jurisdiction))
        };

        // 1. Modal Mass Participation (>= 90% in X and Y)
        var cModal = new CodeReference(input.Jurisdiction, std, ed, input.Jurisdiction switch
        {
            DesignJurisdiction.IS_BIS => "Cl. 7.7.5.2 (90% Mass Participation)",
            DesignJurisdiction.US_ACI_AISC => "Cl. 12.9.1.1 (90% Mass Participation)",
            _ => "Cl. 4.3.3.3.1 (90% Mass Participation)"
        });

        double sumUx = input.Modes.Count > 0 ? input.Modes.Max(m => m.SumUx) : 0.0;
        double sumUy = input.Modes.Count > 0 ? input.Modes.Max(m => m.SumUy) : 0.0;
        double minSum = Math.Min(sumUx, sumUy);
        double t1 = input.Modes.Count > 0 ? input.Modes[0].PeriodSeconds : 0.0;

        if (input.Modes.Count > 0)
        {
            checks.Add(new EngineeringCheckItem(
                "SEIS_MODAL", "Cumulative Modal Mass Participation (>= 90% X & Y)", cModal,
                minSum * 100.0, 90.0, "%", minSum > 0 ? 90.0 / (minSum * 100.0) : 999.0,
                minSum >= 0.90 ? CheckStatus.Pass : CheckStatus.Fail,
                $"SumUX = {sumUx * 100:F1}%, SumUY = {sumUy * 100:F1}%, T1 = {t1:F3} s"));
        }
        else
        {
            checks.Add(new EngineeringCheckItem("SEIS_MODAL", "Modal Mass Participation", cModal, 0, 90.0, "%", 0, CheckStatus.NotChecked, "No modal results supplied."));
        }

        // 2. Story Drift Check
        var cDrift = new CodeReference(input.Jurisdiction, std, ed, input.Jurisdiction switch
        {
            DesignJurisdiction.IS_BIS => "Cl. 7.11.1 (0.004h)",
            DesignJurisdiction.US_ACI_AISC => "Table 12.12-1 (Risk Cat II)",
            _ => "Cl. 4.4.3.2 (Damage Limitation)"
        });

        double maxDrift = input.Drifts.Count > 0 ? input.Drifts.Max(d => Math.Abs(d.DriftRatio)) : 0.0;
        if (input.Drifts.Count > 0)
        {
            checks.Add(new EngineeringCheckItem(
                "SEIS_DRIFT", "Maximum Inter-Story Drift Ratio", cDrift,
                maxDrift, driftLimit, "rad", maxDrift / driftLimit,
                maxDrift <= driftLimit ? CheckStatus.Pass : CheckStatus.Fail,
                $"Max |drift| = {maxDrift:F5} <= {driftLimit:F4}"));
        }
        else
        {
            checks.Add(new EngineeringCheckItem("SEIS_DRIFT", "Inter-Story Drift Ratio", cDrift, 0, driftLimit, "rad", 0, CheckStatus.NotChecked, "No story drift rows supplied."));
        }

        // 3. Base Shear Scaling Check (VB / Vb)
        if (input.StaticBaseShearXKn > 0 && input.DynamicBaseShearXKn > 0)
        {
            double sfX = input.StaticBaseShearXKn / input.DynamicBaseShearXKn;
            var cScale = new CodeReference(input.Jurisdiction, std, ed, input.Jurisdiction == DesignJurisdiction.IS_BIS ? "Cl. 7.7.3" : "Cl. 12.9.1.4");
            checks.Add(new EngineeringCheckItem(
                "SEIS_SCALEX", "Dynamic-to-Static Base Shear Ratio (X)", cScale,
                sfX, 1.0, "factor", sfX,
                sfX <= 1.0 ? CheckStatus.Pass : CheckStatus.Warning,
                "Scale RSA X by V_static / V_dynamic when > 1.0",
                sfX > 1.0 ? $"Multiply RSA X scale factor by {sfX:F3}." : "Dynamic base shear meets static floor."));
        }

        // 4. Torsional Irregularity
        if (input.MaxTorsionalEdgeDispMm.HasValue && input.MinOrAvgEdgeDispMm is > 0)
        {
            double ratio = input.MaxTorsionalEdgeDispMm.Value / input.MinOrAvgEdgeDispMm.Value;
            var cTor = new CodeReference(input.Jurisdiction, std, ed, input.Jurisdiction == DesignJurisdiction.IS_BIS ? "Table 5 (Delta_max/Delta_min)" : "Table 12.3-1 (Delta_max/Delta_avg)");
            checks.Add(new EngineeringCheckItem(
                "SEIS_TORSION", "Plan Torsional Regularity Ratio", cTor,
                ratio, torsionLimit, "ratio", ratio / torsionLimit,
                ratio <= torsionLimit ? CheckStatus.Pass : CheckStatus.Fail,
                $"Ratio = {ratio:F3} vs limit {torsionLimit:F2}"));
        }

        // 5. P-Delta Stability Coefficient
        if (input.MaxPDeltaTheta.HasValue)
        {
            double th = input.MaxPDeltaTheta.Value;
            var cPd = new CodeReference(input.Jurisdiction, std, ed, "P-Delta Stability Coefficient (theta)");
            checks.Add(new EngineeringCheckItem(
                "SEIS_PDELTA", "P-Delta Stability Coefficient (theta <= 0.10 negligible)", cPd,
                th, pDeltaMax, "dimensionless", th / pDeltaMax,
                th <= 0.10 ? CheckStatus.Pass : (th <= 0.20 ? CheckStatus.Warning : CheckStatus.Fail),
                "theta = P * Delta / (V * h)",
                th > 0.20 ? "theta > 0.20: Structural redesign / stiffening required." : th > 0.10 ? "Second-order P-Delta amplification required." : "P-Delta negligible."));
        }

        DesignBasis.EnsureSingleJurisdiction(input.Jurisdiction, checks.Select(c => c.Reference).ToArray());

        var basis = new DesignBasis(input.Jurisdiction, std, ed, "SI (m, mm, kN, s, rad)",
            new[] { "Seismic evaluation strictly isolated to selected standard.", "Verify load case elastic vs inelastic drift scaling factor (Cd/Ie for ASCE 7, q*nu for EC8)." },
            new[] { "Does not replace full 3D modal response-spectrum / time-history verification." });

        return new CalculationReport(
            "OptiStruct.Engineering.Seismic", $"Seismic Performance Audit ({std}:{ed})", basis, DateTimeOffset.UtcNow,
            new Dictionary<string, string> { ["Height H (m)"] = $"{input.BuildingHeightM:F2}", ["System"] = input.StructuralSystem, ["Modes Supplied"] = $"{input.Modes.Count}", ["Drift Rows"] = $"{input.Drifts.Count}" },
            new Dictionary<string, string> { ["Empirical Ta,X / Ta,Y (s)"] = $"{taX:F3} / {taY:F3}", ["Analytical T1 (s)"] = $"{t1:F3}", ["SumUX / SumUY (%)"] = $"{sumUx * 100:F1}% / {sumUy * 100:F1}%", ["Max Drift Ratio"] = $"{maxDrift:F5}" },
            checks, warnings);
    }
}
