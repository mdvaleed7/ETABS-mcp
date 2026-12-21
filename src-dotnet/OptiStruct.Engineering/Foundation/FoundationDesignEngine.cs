using System.Globalization;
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
/// Evaluates bearing pressure, uplift/no-tension, one-way shear, two-way punching shear, cantilever flexure,
/// and elastic settlement (flagged RequiresVerification when geotechnical ks is omitted).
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

        // One-way shear at distance d from column face (governing overhang)
        double dM = dMm / 1000.0;
        double overhangX = Math.Max(0.0, (input.LengthXM - input.ColumnWidthXM) / 2.0);
        double overhangY = Math.Max(0.0, (input.WidthYM - input.ColumnDepthYM) / 2.0);
        double maxOverhangM = Math.Max(overhangX, overhangY);
        double shearArmM = Math.Max(0.0, maxOverhangM - dM);
        double vuOneWayKnPerM = qMaxUlt * shearArmM;

        // Cantilever bending moment at column face (per meter strip)
        double muCantileverKnMPerM = 0.5 * qMaxUlt * maxOverhangM * maxOverhangM;

        // Punching shear check via RccDesignEngine (strictly same jurisdiction!)
        double c1Mm = input.ColumnWidthXM * 1000.0;
        double c2Mm = input.ColumnDepthYM * 1000.0;
        double punchedAreaM2 = input.Jurisdiction == DesignJurisdiction.Eurocode
            ? (input.ColumnWidthXM + 4.0 * dM) * (input.ColumnDepthYM + 4.0 * dM)
            : (input.ColumnWidthXM + dM) * (input.ColumnDepthYM + dM);
        double netPunchVuKn = Math.Max(0.0, input.FactoredAxialKn - (input.FactoredAxialKn / areaM2) * Math.Min(punchedAreaM2, areaM2));

        var punchReport = _rcc.CheckPunchingShear(new PunchingShearInput(
            input.Jurisdiction, c1Mm, c2Mm, dMm, input.FckOrFcMpa, netPunchVuKn));

        var stripBeam = _rcc.DesignBeam(new RccBeamInput(
            input.Jurisdiction, 1000.0, input.ThicknessMm, input.EffectiveCoverMm,
            Math.Max(maxOverhangM, 0.25), input.FckOrFcMpa, input.FyMpa,
            muCantileverKnMPerM, vuOneWayKnPerM, BeamSupportCondition.Cantilever));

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
                qMinService < 0 ? $"Tension/uplift detected ({qMinService:F1} kPa); cracked-base pressure redistribution required." : "Full base in compression.")
        };

        checks.AddRange(punchReport.Checks);
        checks.Add(stripBeam.Checks.First(c => c.CheckId.EndsWith("_B3", StringComparison.Ordinal) || c.CheckId.EndsWith("_B2", StringComparison.Ordinal)));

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

        var basis = new DesignBasis(input.Jurisdiction, codeRef.StandardName, codeRef.Edition, "SI (m, mm, kN, kN·m, kPa, MPa)",
            new[] { $"Footing type: {input.Type}; rigid-plate linear bearing pressure distribution.", "Structural shear/flexure evaluated per meter width using conservative q_max,ult." },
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
                ["One-Way Vu (kN/m)"] = $"{vuOneWayKnPerM:F2}",
                ["Cantilever Mu (kN·m/m)"] = $"{muCantileverKnMPerM:F2}",
                ["Net Punching Vu (kN)"] = $"{netPunchVuKn:F1}",
                ["Elastic Settlement (mm)"] = settlementMm.HasValue ? $"{settlementMm.Value:F2}" : "Requires ks"
            },
            checks,
            input.Type is FootingType.Combined or FootingType.Raft
                ? new[] { $"{input.Type} foundation screening uses rigid-plate equilibrium; run flexible Winkler FEA for final reinforcement." }
                : Array.Empty<string>());
    }
}
