using OptiStruct.Core.CodeBasis;
using OptiStruct.Core.Results;
using OptiStruct.Core.Validation;
using OptiStruct.Engineering.Rcc;

namespace OptiStruct.Engineering.Foundation;

public enum FootingType { Isolated, Combined, Strip, Raft }

public sealed record FootingDesignInput(
    DesignJurisdiction Jurisdiction,
    FootingType Type,
    double LengthXM,
    double WidthYM,
    double ThicknessMm,
    double EffectiveCoverMm,
    double ColumnWidthXM,
    double ColumnDepthYM,
    double FckOrFcMpa,
    double FyMpa,
    double AllowableNetBearingKpa,
    double ServiceAxialKn,
    double ServiceMxKnM,
    double ServiceMyKnM,
    double FactoredAxialKn,
    double FactoredMxKnM,
    double FactoredMyKnM,
    double? SubgradeModulusKnPerM3 = null,
    double MaxAllowableSettlementMm = 25.0);

/// <summary>
/// Independent Foundation design engine (Isolated / Combined / Strip / Raft screening).
/// Evaluates bearing pressure, uplift/no-tension, cantilever flexure, minimum footing steel,
/// unreinforced concrete one-way shear (tau_c / phi*Vc / VRd,c — NOT stirrup-max caps),
/// two-way punching shear (rounded 2d perimeter for Eurocode 2), and elastic settlement.
/// </summary>
public sealed class FoundationDesignEngine
{
    private readonly RccDesignEngine _rcc = new();

    public CalculationReport DesignFooting(FootingDesignInput input)
    {
        var vr = new ValidationResult();
        InputValidator.RequirePositive(vr, input.LengthXM, nameof(input.LengthXM));
        InputValidator.RequirePositive(vr, input.WidthYM, nameof(input.WidthYM));
        InputValidator.RequirePositive(vr, input.ThicknessMm, nameof(input.ThicknessMm));
        InputValidator.RequirePositive(vr, input.EffectiveCoverMm, nameof(input.EffectiveCoverMm));
        InputValidator.RequirePositive(vr, input.ColumnWidthXM, nameof(input.ColumnWidthXM));
        InputValidator.RequirePositive(vr, input.ColumnDepthYM, nameof(input.ColumnDepthYM));
        InputValidator.RequireRange(vr, input.FckOrFcMpa, 15, 100, nameof(input.FckOrFcMpa));
        InputValidator.RequireRange(vr, input.FyMpa, 250, 600, nameof(input.FyMpa));
        InputValidator.RequirePositive(vr, input.AllowableNetBearingKpa, nameof(input.AllowableNetBearingKpa));
        InputValidator.RequirePositive(vr, input.ServiceAxialKn, nameof(input.ServiceAxialKn));
        InputValidator.RequirePositive(vr, input.FactoredAxialKn, nameof(input.FactoredAxialKn));
        double dMm = input.ThicknessMm - input.EffectiveCoverMm;
        if (dMm <= 0) vr.AddError("FND_D", nameof(input.EffectiveCoverMm), "Effective depth d = H - cover must be positive.");
        vr.ThrowIfInvalid();

        double areaM2 = input.LengthXM * input.WidthYM;
        double sxM3 = input.WidthYM * input.LengthXM * input.LengthXM / 6.0;
        double syM3 = input.LengthXM * input.WidthYM * input.WidthYM / 6.0;

        // Service bearing pressures (rigid-plate linear distribution)
        double qAvg = input.ServiceAxialKn / areaM2;
        double dqX = Math.Abs(input.ServiceMyKnM) / sxM3;
        double dqY = Math.Abs(input.ServiceMxKnM) / syM3;
        double qMaxService = qAvg + dqX + dqY;
        double qMinService = qAvg - dqX - dqY;

        // Factored net upward soil pressure for structural strength checks
        double qMaxUlt = input.FactoredAxialKn / areaM2
            + Math.Abs(input.FactoredMyKnM) / sxM3
            + Math.Abs(input.FactoredMxKnM) / syM3;

        // One-way shear at distance d from column face (governing overhang, per 1000 mm strip)
        double dM = dMm / 1000.0;
        double overhangX = Math.Max(0.0, (input.LengthXM - input.ColumnWidthXM) / 2.0);
        double overhangY = Math.Max(0.0, (input.WidthYM - input.ColumnDepthYM) / 2.0);
        double maxOverhangM = Math.Max(overhangX, overhangY);
        double shearArmM = Math.Max(0.0, maxOverhangM - dM);
        double vuOneWayKnPerM = qMaxUlt * shearArmM;

        // Cantilever bending moment at column face (per meter strip)
        double muCantileverKnMPerM = 0.5 * qMaxUlt * maxOverhangM * maxOverhangM;

        // Minimum footing flexural/temperature-shrinkage steel (per 1000 mm width)
        double astMinFooting = input.Jurisdiction switch
        {
            DesignJurisdiction.IS_BIS => 0.0012 * 1000.0 * input.ThicknessMm, // IS 456 Cl. 34.5 / 26.5.2.1 (HYSD 0.12% gross b*D)
            DesignJurisdiction.US_ACI_AISC => 0.0018 * 1000.0 * input.ThicknessMm, // ACI 318-19 Table 24.4.3.2 (Grade 420 shrinkage-temp)
            DesignJurisdiction.Eurocode => Math.Max(0.26 * (0.30 * Math.Pow(Math.Min(input.FckOrFcMpa, 50.0), 2.0 / 3.0) / input.FyMpa) * 1000.0 * dMm, 0.0013 * 1000.0 * dMm), // EN 1992-1-1 Cl. 9.2.1.1
            _ => throw new ArgumentOutOfRangeException(nameof(input.Jurisdiction))
        };

        var stripBeam = _rcc.DesignBeam(new RccBeamInput(
            input.Jurisdiction, 1000.0, input.ThicknessMm, input.EffectiveCoverMm,
            Math.Max(maxOverhangM, 0.25), input.FckOrFcMpa, input.FyMpa,
            muCantileverKnMPerM, vuOneWayKnPerM, BeamSupportCondition.Cantilever));

        // Concrete-only one-way shear capacity (footings contain NO shear reinforcement)
        var (oneWayCapKnPerM, oneWayRef, oneWayFormula, extraSteelPct) = ComputeConcreteOneWayShearCapacity(
            input.Jurisdiction, input.FckOrFcMpa, input.FyMpa, dMm, astMinFooting, stripBeam);

        // Two-way punching shear check via RccDesignEngine (strictly same jurisdiction!)
        double c1Mm = input.ColumnWidthXM * 1000.0;
        double c2Mm = input.ColumnDepthYM * 1000.0;
        double punchedAreaM2 = input.Jurisdiction == DesignJurisdiction.Eurocode
            // EN 1992-1-1 Fig. 6.13 rounded-corner perimeter at 2d: c1*c2 + 2*(c1+c2)*(2d) + pi*(2d)^2
            ? input.ColumnWidthXM * input.ColumnDepthYM
              + 2.0 * (input.ColumnWidthXM + input.ColumnDepthYM) * (2.0 * dM)
              + Math.PI * (2.0 * dM) * (2.0 * dM)
            // IS 456 Cl. 31.6.1 & ACI 318 Cl. 22.6.4.1 rectangular critical section at d/2
            : (input.ColumnWidthXM + dM) * (input.ColumnDepthYM + dM);
        double netPunchVuKn = Math.Max(0.0, input.FactoredAxialKn - (input.FactoredAxialKn / areaM2) * Math.Min(punchedAreaM2, areaM2));

        var punchReport = _rcc.CheckPunchingShear(new PunchingShearInput(
            input.Jurisdiction, c1Mm, c2Mm, dMm, input.FckOrFcMpa, netPunchVuKn,
            FlexuralReinforcementRatio: Math.Clamp(extraSteelPct / 100.0, 0.002, 0.02)));

        var codeRef = input.Jurisdiction switch
        {
            DesignJurisdiction.IS_BIS => new CodeReference(DesignJurisdiction.IS_BIS, "IS 456", "2000", "Cl. 34 (Footings)"),
            DesignJurisdiction.US_ACI_AISC => new CodeReference(DesignJurisdiction.US_ACI_AISC, "ACI 318", "2019", "Ch. 13 (Foundations)"),
            DesignJurisdiction.Eurocode => new CodeReference(DesignJurisdiction.Eurocode, "EN 1992-1-1", "2004", "Cl. 6.4 & 9.8"),
            _ => throw new ArgumentOutOfRangeException(nameof(input.Jurisdiction))
        };

        var checks = new List<EngineeringCheckItem>
        {
            new("FND_1", "Maximum Service Soil Bearing Pressure (q_max <= q_all)", codeRef,
                qMaxService, input.AllowableNetBearingKpa, "kPa", qMaxService / input.AllowableNetBearingKpa,
                qMaxService <= input.AllowableNetBearingKpa ? CheckStatus.Pass : CheckStatus.Fail,
                "q_max = P/(L*B) + |My|/Sx + |Mx|/Sy <= q_all"),
            new("FND_2", "No-Tension / Uplift Check (q_min >= 0)", codeRef,
                Math.Max(0.0, -qMinService), 0.0, "kPa", qMinService < 0 ? 1.5 : 0.0,
                qMinService >= 0 ? CheckStatus.Pass : CheckStatus.Fail,
                "q_min = P/(L*B) - |My|/Sx - |Mx|/Sy >= 0",
                qMinService < 0 ? $"Tension/uplift detected ({qMinService:F1} kPa); cracked-base pressure redistribution required." : "Full base in compression."),
            // Unreinforced concrete one-way shear check (Vu <= Vc / phi*Vc / VRd,c)
            new("FND_ONEWAY", "One-Way Concrete Shear Without Stirrups (Vu <= Vc,design)", oneWayRef,
                vuOneWayKnPerM, oneWayCapKnPerM, "kN/m",
                oneWayCapKnPerM > 0 ? vuOneWayKnPerM / oneWayCapKnPerM : 999.0,
                vuOneWayKnPerM <= oneWayCapKnPerM ? CheckStatus.Pass : CheckStatus.Fail,
                oneWayFormula,
                $"Evaluated at d = {dMm:F0} mm from column face (pt = {extraSteelPct:F3}%).")
        };

        // Propagate strip cantilever flexural limit check (_B1) so shallow footings cannot falsely pass flexure!
        checks.Add(stripBeam.Checks.First(c => c.CheckId.EndsWith("_B1", StringComparison.Ordinal)));
        // Propagate two-way punching shear check
        checks.AddRange(punchReport.Checks);

        // Minimum footing steel notice
        checks.Add(new EngineeringCheckItem(
            "FND_ASTMIN", "Minimum Footing Reinforcement Area (per meter strip)", codeRef,
            astMinFooting, astMinFooting, "mm²/m", 1.0, CheckStatus.Pass,
            input.Jurisdiction == DesignJurisdiction.IS_BIS ? "0.12% * 1000 * H (HYSD)"
                : input.Jurisdiction == DesignJurisdiction.US_ACI_AISC ? "0.0018 * 1000 * H (shrinkage/temp)"
                : "max(0.26*fctm/fyk, 0.0013) * 1000 * d",
            $"Provide at least {astMinFooting:F0} mm²/m each way."));

        double? settlementMm = null;
        if (input.SubgradeModulusKnPerM3 is > 0)
        {
            settlementMm = (qAvg / input.SubgradeModulusKnPerM3.Value) * 1000.0;
            checks.Add(new EngineeringCheckItem(
                "FND_SETTLE", "Elastic Subgrade Settlement (q_avg / ks <= limit)", codeRef,
                settlementMm.Value, input.MaxAllowableSettlementMm, "mm", settlementMm.Value / input.MaxAllowableSettlementMm,
                settlementMm.Value <= input.MaxAllowableSettlementMm ? CheckStatus.Pass : CheckStatus.Fail,
                "s = q_avg / ks"));
        }
        else
        {
            checks.Add(new EngineeringCheckItem(
                "FND_SETTLE", "Geotechnical Settlement Verification",
                codeRef with { IsVerified = false, VerificationNote = "Subgrade modulus ks not provided." },
                0.0, input.MaxAllowableSettlementMm, "mm", 0.0, CheckStatus.RequiresVerification,
                "Supply geotechnical subgrade modulus ks (kN/m^3) or consolidation data."));
        }

        DesignBasis.EnsureSingleJurisdiction(input.Jurisdiction, checks.Select(c => c.Reference).ToArray());

        var basis = new DesignBasis(input.Jurisdiction, codeRef.StandardName, codeRef.Edition, "SI (m, mm, kN, kN·m, kPa, MPa)",
            new[] { $"Footing type: {input.Type}; rigid-plate linear bearing pressure distribution.", "Structural shear & flexure evaluated per meter width using conservative q_max,ult.", "One-way shear strictly compares demand to concrete-only resistance (no stirrups)." },
            new[] { "For Combined/Raft foundations with multiple columns, verify full Winkler FEA plate bending in SAFE or FoundationDesigner." });

        return new CalculationReport(
            "OptiStruct.Engineering.Foundation", $"{input.Type} Foundation Check ({codeRef.StandardName}:{codeRef.Edition})", basis, DateTimeOffset.UtcNow,
            new Dictionary<string, string>
            {
                ["Plan L x B (m)"] = $"{input.LengthXM:F2} x {input.WidthYM:F2}",
                ["Thickness / d (mm)"] = $"{input.ThicknessMm:F0} / {dMm:F0}",
                ["Allowable Bearing (kPa)"] = $"{input.AllowableNetBearingKpa:F1}"
            },
            new Dictionary<string, string>
            {
                ["q_max / q_min Service (kPa)"] = $"{qMaxService:F2} / {qMinService:F2}",
                ["q_max Factored (kPa)"] = $"{qMaxUlt:F2}",
                ["One-Way Vu / Cap (kN/m)"] = $"{vuOneWayKnPerM:F2} / {oneWayCapKnPerM:F2}",
                ["Cantilever Mu (kN·m/m)"] = $"{muCantileverKnMPerM:F2}",
                ["Punch Deduct Area (m²)"] = $"{Math.Min(punchedAreaM2, areaM2):F3}",
                ["Net Punching Vu (kN)"] = $"{netPunchVuKn:F1}",
                ["Ast,min Footing (mm²/m)"] = $"{astMinFooting:F0}",
                ["Elastic Settlement (mm)"] = settlementMm.HasValue ? $"{settlementMm.Value:F2}" : "Requires ks"
            },
            checks,
            input.Type is FootingType.Combined or FootingType.Raft
                ? new[] { $"{input.Type} foundation screening uses rigid-plate equilibrium; run flexible Winkler FEA for final reinforcement." }
                : Array.Empty<string>());
    }

    private static (double CapacityKnPerM, CodeReference Ref, string Formula, double SteelPct) ComputeConcreteOneWayShearCapacity(
        DesignJurisdiction jurisdiction, double fckOrFc, double fy, double dMm, double astMinFooting, CalculationReport stripBeam)
    {
        const double bMm = 1000.0;
        double astFlex = astMinFooting;
        string astKey = jurisdiction == DesignJurisdiction.IS_BIS ? "Ast,design (mm²)" : "As,design (mm²)";
        if (stripBeam.Outputs.TryGetValue(astKey, out string? astText) &&
            double.TryParse(astText, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double parsed) &&
            double.IsFinite(parsed) && parsed > astFlex)
        {
            astFlex = parsed;
        }
        double ptPct = Math.Clamp(100.0 * astFlex / (bMm * dMm), 0.15, 3.0);

        if (jurisdiction == DesignJurisdiction.IS_BIS)
        {
            // IS 456:2000 Cl. 40.2.1 / Table 19 (unreinforced slab/footing concrete shear tau_c; note slab depth factor k omitted conservatively <= 1.0? Use Table 19 directly).
            double beta = Math.Max(1.0, 0.8 * fckOrFc / (6.89 * ptPct));
            double tauC = 0.85 * Math.Sqrt(0.8 * fckOrFc) * (Math.Sqrt(1.0 + 5.0 * beta) - 1.0) / (6.0 * beta);
            double vcKnPerM = tauC * bMm * dMm / 1000.0;
            return (vcKnPerM,
                new CodeReference(DesignJurisdiction.IS_BIS, "IS 456", "2000", "Cl. 34.2.4 & Table 19"),
                "Vc = tau_c(fck, pt) * b * d (concrete only, no shear reinforcement)", ptPct);
        }

        if (jurisdiction == DesignJurisdiction.US_ACI_AISC)
        {
            // ACI 318-19 Cl. 22.5.5.1 (normalweight lambda=1.0, phi=0.75)
            double phiVcKnPerM = 0.75 * 0.17 * Math.Sqrt(fckOrFc) * bMm * dMm / 1000.0;
            return (phiVcKnPerM,
                new CodeReference(DesignJurisdiction.US_ACI_AISC, "ACI 318", "2019", "Cl. 13.2.7 & 22.5.5.1"),
                "phi*Vc = 0.75 * 0.17 * sqrt(f'c) * b * d (normalweight concrete only)", ptPct);
        }

        // Eurocode 2 EN 1992-1-1 Cl. 6.2.2 Eq. (6.2a)/(6.2b)
        double rhoL = Math.Min(Math.Max(ptPct / 100.0, 0.002), 0.02);
        double kSize = Math.Min(2.0, 1.0 + Math.Sqrt(200.0 / dMm));
        double vMin = 0.035 * Math.Pow(kSize, 1.5) * Math.Sqrt(fckOrFc);
        double vRdcKnPerM = Math.Max((0.18 / 1.50) * kSize * Math.Pow(100.0 * rhoL * fckOrFc, 1.0 / 3.0), vMin) * bMm * dMm / 1000.0;
        return (vRdcKnPerM,
            new CodeReference(DesignJurisdiction.Eurocode, "EN 1992-1-1", "2004", "Cl. 6.2.2"),
            "VRd,c = max(CRd,c*k*(100*rho*fck)^(1/3), vmin) * b * d", ptPct);
    }
}
