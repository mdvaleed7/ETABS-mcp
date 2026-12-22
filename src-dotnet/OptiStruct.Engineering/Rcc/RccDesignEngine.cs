using System.Globalization;
using OptiStruct.Core.CodeBasis;
using OptiStruct.Core.Results;
using OptiStruct.Core.Validation;

namespace OptiStruct.Engineering.Rcc;

public enum BeamSupportCondition { SimplySupported, Continuous, Cantilever }

public sealed record RccBeamInput(
    DesignJurisdiction Jurisdiction,
    double WidthMm,
    double OverallDepthMm,
    double EffectiveCoverMm,
    double SpanM,
    double FckOrFcMpa,
    double FyMpa,
    double FactoredMomentKnM,
    double FactoredShearKn,
    BeamSupportCondition Support = BeamSupportCondition.SimplySupported,
    double BarDiameterMm = 16.0,
    double? ProvidedAstMm2 = null);

public sealed record RccColumnInput(
    DesignJurisdiction Jurisdiction,
    double WidthMm,
    double DepthMm,
    double ClearHeightM,
    double FckOrFcMpa,
    double FyMpa,
    double FactoredAxialKn,
    double FactoredMxKnM,
    double FactoredMyKnM,
    double LongitudinalSteelAreaMm2);

public sealed record PunchingShearInput(
    DesignJurisdiction Jurisdiction,
    double ColumnWidthMm,
    double ColumnDepthMm,
    double SlabEffectiveDepthMm,
    double FckOrFcMpa,
    double FactoredShearVuKn,
    double FlexuralReinforcementRatio = 0.005);

/// <summary>
/// Independent multi-jurisdiction RCC structural design engine (IS 456:2000, ACI 318-19, Eurocode 2 EN 1992-1-1).
/// Provisions are strictly isolated per jurisdiction — never mixed.
/// </summary>
public sealed class RccDesignEngine
{
    public CalculationReport DesignBeam(RccBeamInput input)
    {
        var vr = new ValidationResult();
        InputValidator.RequirePositive(vr, input.WidthMm, nameof(input.WidthMm));
        InputValidator.RequirePositive(vr, input.OverallDepthMm, nameof(input.OverallDepthMm));
        InputValidator.RequirePositive(vr, input.EffectiveCoverMm, nameof(input.EffectiveCoverMm));
        InputValidator.RequirePositive(vr, input.SpanM, nameof(input.SpanM));
        InputValidator.RequireRange(vr, input.FckOrFcMpa, 15, 100, nameof(input.FckOrFcMpa));
        InputValidator.RequireRange(vr, input.FyMpa, 250, 600, nameof(input.FyMpa));
        InputValidator.RequireNonNegative(vr, input.FactoredMomentKnM, nameof(input.FactoredMomentKnM));
        InputValidator.RequireNonNegative(vr, input.FactoredShearKn, nameof(input.FactoredShearKn));
        double d = input.OverallDepthMm - input.EffectiveCoverMm;
        if (d <= 0) vr.AddError("RCC_DEPTH", nameof(input.EffectiveCoverMm), "Effective depth d = D - cover must be positive.");
        vr.ThrowIfInvalid();

        return input.Jurisdiction switch
        {
            DesignJurisdiction.IS_BIS => DesignBeamIs456(input, d),
            DesignJurisdiction.US_ACI_AISC => DesignBeamAci318(input, d),
            DesignJurisdiction.Eurocode => DesignBeamEurocode2(input, d),
            _ => throw new ArgumentOutOfRangeException(nameof(input.Jurisdiction))
        };
    }

    private static CalculationReport DesignBeamIs456(RccBeamInput inp, double d)
    {
        double b = inp.WidthMm;
        double fck = inp.FckOrFcMpa;
        double fy = inp.FyMpa;
        double muNmm = inp.FactoredMomentKnM * 1e6;
        double vuN = inp.FactoredShearKn * 1e3;

        // IS 456:2000 Cl. 38.1 Notes: xu,max / d = 0.0035 / (0.0055 + 0.87*fy/Es)
        const double es = 200000.0;
        double xuMaxOverD = 0.0035 / (0.0055 + 0.87 * fy / es);
        double muLimNmm = 0.36 * fck * b * (xuMaxOverD * d) * (d - 0.42 * xuMaxOverD * d);
        double muLimKnM = muLimNmm / 1e6;

        bool doublyRequired = muNmm > muLimNmm;
        double astReq;
        bool astReqValid = true;
        if (!doublyRequired)
        {
            double disc = 1.0 - (4.6 * muNmm) / (fck * b * d * d);
            if (disc >= 0)
                astReq = (0.5 * fck / fy) * (1.0 - Math.Sqrt(disc)) * b * d;
            else
            {
                astReq = double.NaN;
                astReqValid = false;
            }
        }
        else
        {
            astReq = (0.36 * fck * b * xuMaxOverD * d) / (0.87 * fy) + (muNmm - muLimNmm) / (0.87 * fy * Math.Max(d - inp.EffectiveCoverMm, 1.0));
        }

        double astMin = 0.85 * b * d / fy; // Cl. 26.5.1.1(a)
        double astMax = 0.04 * b * inp.OverallDepthMm; // Cl. 26.5.1.1(b)
        double astDesign = astReqValid ? Math.Max(astReq, astMin) : astMax;
        double astUsed = inp.ProvidedAstMm2.HasValue ? Math.Max(inp.ProvidedAstMm2.Value, astMin) : astDesign;
        double pt = Math.Clamp(100.0 * astUsed / (b * d), 0.15, 3.0);

        // Shear: IS 456 Cl. 40.1, Table 19 & Table 20 (exact Table 20 tau_c,max interpolation)
        double tauV = vuN / (b * d);
        double beta = Math.Max(1.0, 0.8 * fck / (6.89 * pt));
        double tauC = 0.85 * Math.Sqrt(0.8 * fck) * (Math.Sqrt(1.0 + 5.0 * beta) - 1.0) / (6.0 * beta);
        ReadOnlySpan<(double X, double Y)> table20 = stackalloc (double, double)[]
        {
            (15.0, 2.5), (20.0, 2.8), (25.0, 3.1), (30.0, 3.5), (35.0, 3.7), (40.0, 4.0)
        };
        double tauCMax = OptiStruct.Engineering.Numerical.StructuralMath.PiecewiseLinear(fck, table20);
        double vusKn = Math.Max(0.0, (tauV - tauC) * b * d / 1000.0);

        // Development length: IS 456 Cl. 26.2.1 (deformed bars 1.6x Table 26.2.1.1)
        double tauBdPlain = fck switch { < 25 => 1.2, < 30 => 1.4, < 35 => 1.5, < 40 => 1.7, _ => 1.9 };
        double tauBd = 1.6 * tauBdPlain;
        double ldMm = inp.BarDiameterMm * (0.87 * fy) / (4.0 * tauBd);

        // Span/depth basic limit: IS 456 Cl. 23.2.1
        double basicLd = inp.Support switch
        {
            BeamSupportCondition.Cantilever => 7.0,
            BeamSupportCondition.Continuous => 26.0,
            _ => 20.0
        };
        double actualLd = (inp.SpanM * 1000.0) / d;

        var cFlex = new CodeReference(DesignJurisdiction.IS_BIS, "IS 456", "2000", "Cl. 38.1 / Annex G");
        var cSteel = new CodeReference(DesignJurisdiction.IS_BIS, "IS 456", "2000", "Cl. 26.5.1.1");
        var cShear = new CodeReference(DesignJurisdiction.IS_BIS, "IS 456", "2000", "Cl. 40.1 / Table 19 & 20");
        var cDefl = new CodeReference(DesignJurisdiction.IS_BIS, "IS 456", "2000", "Cl. 23.2.1");
        var cCrack = new CodeReference(DesignJurisdiction.IS_BIS, "IS 456", "2000", "Cl. 43 / Annex F", IsVerified: false, VerificationNote: "Detailed crack-width calculation requires bar spacing and service moment inputs.");
        DesignBasis.EnsureSingleJurisdiction(DesignJurisdiction.IS_BIS, cFlex, cSteel, cShear, cDefl, cCrack);

        var checks = new List<EngineeringCheckItem>
        {
            new("RCC_B1", "Singly-Reinforced Flexural Limit (Mu / Mu,lim)", cFlex, inp.FactoredMomentKnM, muLimKnM, "kN·m",
                muLimKnM > 0 ? inp.FactoredMomentKnM / muLimKnM : 999.0,
                (!astReqValid || (doublyRequired && astDesign > astMax)) ? CheckStatus.Fail : (doublyRequired ? CheckStatus.Warning : CheckStatus.Pass),
                "Mu,lim = 0.36*fck*b*xu,max*(d - 0.42*xu,max)",
                !astReqValid ? "Section fails singly-reinforced discriminant; increase depth/concrete grade."
                    : doublyRequired ? (astDesign > astMax ? "Doubly-reinforced tension steel exceeds 4% bD limit; increase section size." : "Mu > Mu,lim: Doubly-reinforced section or deeper beam required.")
                    : "Singly-reinforced section adequate."),
            new("RCC_B2", "Maximum Tension Steel Cap (Ast <= 4% bD)", cSteel, astDesign, astMax, "mm²",
                astDesign / astMax, astDesign <= astMax ? CheckStatus.Pass : CheckStatus.Fail,
                "Ast,max = 0.04 * b * D"),
            new("RCC_B3", "Maximum Shear Stress Cap (tau_v <= tau_c,max)", cShear, tauV, tauCMax, "MPa",
                tauV / tauCMax, tauV <= tauCMax ? CheckStatus.Pass : CheckStatus.Fail,
                "tau_v = Vu / (b * d) <= tau_c,max",
                vusKn > 0 ? $"Shear reinforcement required for Vus = {vusKn:F2} kN (tau_c = {tauC:F3} MPa)." : $"Minimum stirrups govern (tau_v <= tau_c = {tauC:F3} MPa)."),
            new("RCC_B4", "Basic Span-to-Effective-Depth Ratio (L/d)", cDefl, actualLd, basicLd, "ratio",
                actualLd / basicLd, actualLd <= basicLd ? CheckStatus.Pass : CheckStatus.Warning,
                "L/d <= basic limit (modify by Fig. 4 tension steel factor in detailed check)"),
            new("RCC_B5", "Serviceability Crack-Width Check", cCrack, 0, 0.30, "mm", 0, CheckStatus.RequiresVerification,
                "IS 456 Annex F crack width", "Supply unfactored service moment and bar spacing to evaluate Annex F crack width.")
        };

        var basis = new DesignBasis(
            DesignJurisdiction.IS_BIS, "IS 456", "2000", "SI (mm, kN, kN·m, MPa)",
            new[] { "Rectangular stress block per IS 456 Cl. 38.1.", "Deformed HYSD reinforcement (1.6x bond stress factor).", "Unfactored serviceability crack-width deferred pending bar layout." },
            new[] { "Does not check torsion, deep beams (L/D < 2), or IS 13920 ductile detailing." });

        return new CalculationReport(
            "OptiStruct.Engineering.Rcc", "RCC Rectangular Beam Design (IS 456:2000)", basis, DateTimeOffset.UtcNow,
            new Dictionary<string, string>
            {
                ["b x D (mm)"] = $"{b:F0} x {inp.OverallDepthMm:F0} (d = {d:F1} mm)",
                ["Span (m)"] = inp.SpanM.ToString("F2", CultureInfo.InvariantCulture),
                ["Materials"] = $"M{fck:F0} / Fe{fy:F0}",
                ["Mu (kN·m)"] = inp.FactoredMomentKnM.ToString("F2", CultureInfo.InvariantCulture),
                ["Vu (kN)"] = inp.FactoredShearKn.ToString("F2", CultureInfo.InvariantCulture)
            },
            new Dictionary<string, string>
            {
                ["Mu,lim (kN·m)"] = muLimKnM.ToString("F2", CultureInfo.InvariantCulture),
                ["Ast,req (mm²)"] = astReqValid ? astReq.ToString("F1", CultureInfo.InvariantCulture) : "Exceeds singly-reinforced limit",
                ["Ast,min (mm²)"] = astMin.ToString("F1", CultureInfo.InvariantCulture),
                ["Ast,design (mm²)"] = astReqValid ? astDesign.ToString("F1", CultureInfo.InvariantCulture) : "Exceeds singly-reinforced limit",
                ["tau_v / tau_c / tau_c,max (MPa)"] = $"{tauV:F3} / {tauC:F3} / {tauCMax:F3}",
                ["Vus (kN)"] = vusKn.ToString("F2", CultureInfo.InvariantCulture),
                ["Development Length Ld (mm)"] = ldMm.ToString("F0", CultureInfo.InvariantCulture)
            },
            checks,
            doublyRequired ? new[] { "Factored moment exceeds singly-reinforced limit Mu,lim." } : Array.Empty<string>());
    }

    private static CalculationReport DesignBeamAci318(RccBeamInput inp, double d)
    {
        double b = inp.WidthMm;
        double fc = inp.FckOrFcMpa;
        double fy = inp.FyMpa;
        double muNmm = inp.FactoredMomentKnM * 1e6;
        double vuN = inp.FactoredShearKn * 1e3;

        // ACI 318-19 Table 22.2.2.4.3
        double beta1 = fc <= 28.0 ? 0.85 : Math.Max(0.65, 0.85 - 0.05 * ((fc - 28.0) / 7.0));
        const double phiFlex = 0.90;
        const double phiShear = 0.75;

        // Tension-controlled limit (et >= 0.005 -> c/d <= 3/8 = 0.375)
        double aMax = beta1 * 0.375 * d;
        double phiMnMaxKnM = phiFlex * 0.85 * fc * b * aMax * (d - aMax / 2.0) / 1e6;

        double rn = muNmm / (phiFlex * b * d * d);
        double disc = 1.0 - (2.0 * rn) / (0.85 * fc);
        bool feasible = disc >= 0 && inp.FactoredMomentKnM <= phiMnMaxKnM;
        double a = disc >= 0 ? d * (1.0 - Math.Sqrt(disc)) : aMax;
        double asMin = Math.Max(0.25 * Math.Sqrt(fc) / fy, 1.4 / fy) * b * d; // Cl. 9.6.1.2
        double asReq = disc >= 0 ? (0.85 * fc * b * a) / fy : double.NaN;
        double asDesign = disc >= 0 ? Math.Max(asReq, asMin) : double.NaN;

        double vcKn = 0.17 * Math.Sqrt(fc) * b * d / 1000.0; // Cl. 22.5.5.1 (lambda=1.0 normalweight)
        double phiVcKn = phiShear * vcKn;
        double vsReqKn = Math.Max(0.0, (vuN / 1000.0 - phiVcKn) / phiShear);
        double vsMaxKn = 0.66 * Math.Sqrt(fc) * b * d / 1000.0; // Cl. 22.5.1.2

        var cFlex = new CodeReference(DesignJurisdiction.US_ACI_AISC, "ACI 318", "2019", "Cl. 22.2 / Table 21.2.2");
        var cShear = new CodeReference(DesignJurisdiction.US_ACI_AISC, "ACI 318", "2019", "Cl. 22.5.1.2 & 22.5.5.1");
        DesignBasis.EnsureSingleJurisdiction(DesignJurisdiction.US_ACI_AISC, cFlex, cShear);

        var checks = new List<EngineeringCheckItem>
        {
            new("ACI_B1", "Tension-Controlled Flexural Limit (Mu <= phi*Mn,tc)", cFlex, inp.FactoredMomentKnM, phiMnMaxKnM, "kN·m",
                inp.FactoredMomentKnM / phiMnMaxKnM,
                inp.FactoredMomentKnM <= phiMnMaxKnM ? CheckStatus.Pass : CheckStatus.Fail,
                "phi = 0.90, c/d <= 0.375, Whitney block beta1 per Table 22.2.2.4.3"),
            new("ACI_B2", "Shear Cross-Section Limit (Vs,req <= 0.66*sqrt(f'c)*bw*d)", cShear, vsReqKn, vsMaxKn, "kN",
                vsReqKn / vsMaxKn,
                vsReqKn <= vsMaxKn ? CheckStatus.Pass : CheckStatus.Fail,
                "phi*Vc = 0.75 * 0.17 * sqrt(f'c) * bw * d")
        };

        var basis = new DesignBasis(
            DesignJurisdiction.US_ACI_AISC, "ACI 318", "2019", "SI (mm, kN, kN·m, MPa)",
            new[] { "Normalweight concrete (lambda = 1.0).", "Tension-controlled flexure (phi = 0.90, et >= 0.005)." },
            new[] { "Special Moment Frame (Ch. 18) seismic detailing requires dedicated checks." });

        return new CalculationReport(
            "OptiStruct.Engineering.Rcc", "RCC Rectangular Beam Design (ACI 318-19)", basis, DateTimeOffset.UtcNow,
            new Dictionary<string, string> { ["b x D (mm)"] = $"{b:F0} x {inp.OverallDepthMm:F0}", ["f'c / fy (MPa)"] = $"{fc:F1} / {fy:F0}", ["Mu (kN·m)"] = $"{inp.FactoredMomentKnM:F2}", ["Vu (kN)"] = $"{inp.FactoredShearKn:F2}" },
            new Dictionary<string, string> { ["beta1"] = $"{beta1:F3}", ["phi*Mn,tc (kN·m)"] = $"{phiMnMaxKnM:F2}", ["As,req (mm²)"] = double.IsFinite(asReq) ? $"{asReq:F1}" : "Exceeds tension-controlled limit", ["As,min (mm²)"] = $"{asMin:F1}", ["As,design (mm²)"] = double.IsFinite(asDesign) ? $"{asDesign:F1}" : "Exceeds tension-controlled limit", ["phi*Vc (kN)"] = $"{phiVcKn:F2}", ["Vs,req (kN)"] = $"{vsReqKn:F2}" },
            checks, feasible ? Array.Empty<string>() : new[] { "Factored moment exceeds singly-reinforced tension-controlled capacity phi*Mn,tc; add compression steel or enlarge section." });
    }

    private static CalculationReport DesignBeamEurocode2(RccBeamInput inp, double d)
    {
        double b = inp.WidthMm;
        double fck = inp.FckOrFcMpa;
        double fyk = inp.FyMpa;
        double mEdNmm = inp.FactoredMomentKnM * 1e6;
        double vEdN = inp.FactoredShearKn * 1e3;

        double fcd = 0.85 * fck / 1.50; // EN 1992-1-1 Cl. 3.1.6 (alpha_cc=0.85, gamma_c=1.5)
        double fyd = fyk / 1.15;
        double k = mEdNmm / (b * d * d * fck);
        const double kBal = 0.167; // x/d = 0.45 limit for singly reinforced beam
        double z = k <= kBal ? d * Math.Min(0.95, 0.5 + Math.Sqrt(Math.Max(0.0, 0.25 - k / 1.134))) : 0.82 * d;
        double asReq = mEdNmm / (fyd * z);
        double fctm = 0.30 * Math.Pow(fck, 2.0 / 3.0);
        double asMin = Math.Max(0.26 * (fctm / fyk) * b * d, 0.0013 * b * d); // Cl. 9.2.1.1
        double asDesign = Math.Max(asReq, asMin);

        double rhoL = Math.Min(asDesign / (b * d), 0.02);
        double kSize = Math.Min(2.0, 1.0 + Math.Sqrt(200.0 / d));
        double cRdc = 0.18 / 1.50;
        double vMin = 0.035 * Math.Pow(kSize, 1.5) * Math.Sqrt(fck);
        double vRdcKn = Math.Max(cRdc * kSize * Math.Pow(100.0 * rhoL * fck, 1.0 / 3.0), vMin) * b * d / 1000.0; // Cl. 6.2.2

        var cFlex = new CodeReference(DesignJurisdiction.Eurocode, "EN 1992-1-1", "2004", "Cl. 3.1.7 & 6.1");
        var cShear = new CodeReference(DesignJurisdiction.Eurocode, "EN 1992-1-1", "2004", "Cl. 6.2.2");
        DesignBasis.EnsureSingleJurisdiction(DesignJurisdiction.Eurocode, cFlex, cShear);

        var checks = new List<EngineeringCheckItem>
        {
            new("EC2_B1", "Singly-Reinforced Moment Factor (K <= K_bal = 0.167)", cFlex, k, kBal, "dimensionless",
                k / kBal, k <= kBal ? CheckStatus.Pass : CheckStatus.Warning,
                "K = MEd / (b * d^2 * fck) <= 0.167"),
            new("EC2_B2", "Concrete Shear Resistance Without Links (VEd / VRd,c)", cShear, vEdN / 1000.0, vRdcKn, "kN",
                (vEdN / 1000.0) / vRdcKn,
                (vEdN / 1000.0) <= vRdcKn ? CheckStatus.Pass : CheckStatus.Warning,
                "VRd,c per EN 1992-1-1 Eq. (6.2a)/(6.2b)",
                (vEdN / 1000.0) > vRdcKn ? "Design shear links required (VEd > VRd,c)." : "Minimum links govern.")
        };

        var ec2Warnings = new List<string>();
        if (fck > 50.0)
        {
            ec2Warnings.Add($"fck = {fck:F0} MPa exceeds 50 MPa; EN 1992-1-1 Cl. 3.1.7 reduces eta/lambda above C50/60.");
            checks.Add(new EngineeringCheckItem(
                "EC2_FCK_LIMIT", "Concrete Grade Scope (fck <= 50 MPa for standard eta/lambda)",
                cFlex with { IsVerified = false, VerificationNote = "High-strength concrete (fck > 50 MPa) requires EN 1992-1-1 Eq. (3.19)-(3.22) eta/lambda reduction." },
                fck, 50.0, "MPa", fck / 50.0, CheckStatus.RequiresVerification, "fck <= 50 MPa"));
        }

        var basis = new DesignBasis(
            DesignJurisdiction.Eurocode, "EN 1992-1-1", "2004", "SI (mm, kN, kN·m, MPa)",
            new[] { "fck <= 50 MPa, alpha_cc = 0.85, gamma_c = 1.50, gamma_s = 1.15." },
            new[] { "Check national annex alpha_cc and strut-angle cot(theta) for high shear." });

        return new CalculationReport(
            "OptiStruct.Engineering.Rcc", "RCC Rectangular Beam Design (Eurocode 2)", basis, DateTimeOffset.UtcNow,
            new Dictionary<string, string> { ["b x D (mm)"] = $"{b:F0} x {inp.OverallDepthMm:F0}", ["fck / fyk (MPa)"] = $"{fck:F0} / {fyk:F0}", ["MEd (kN·m)"] = $"{inp.FactoredMomentKnM:F2}", ["VEd (kN)"] = $"{inp.FactoredShearKn:F2}" },
            new Dictionary<string, string> { ["K"] = $"{k:F4}", ["z (mm)"] = $"{z:F1}", ["As,design (mm²)"] = $"{asDesign:F1}", ["VRd,c (kN)"] = $"{vRdcKn:F2}", ["fcd / fyd (MPa)"] = $"{fcd:F2} / {fyd:F2}" },
            checks, ec2Warnings);
    }

    public CalculationReport CheckShortColumn(RccColumnInput input)
    {
        var vr = new ValidationResult();
        InputValidator.RequirePositive(vr, input.WidthMm, nameof(input.WidthMm));
        InputValidator.RequirePositive(vr, input.DepthMm, nameof(input.DepthMm));
        InputValidator.RequirePositive(vr, input.ClearHeightM, nameof(input.ClearHeightM));
        InputValidator.RequireRange(vr, input.FckOrFcMpa, 15, 100, nameof(input.FckOrFcMpa));
        InputValidator.RequireRange(vr, input.FyMpa, 250, 600, nameof(input.FyMpa));
        InputValidator.RequireNonNegative(vr, input.FactoredAxialKn, nameof(input.FactoredAxialKn));
        InputValidator.RequirePositive(vr, input.LongitudinalSteelAreaMm2, nameof(input.LongitudinalSteelAreaMm2));
        vr.ThrowIfInvalid();

        double ag = input.WidthMm * input.DepthMm;
        double ac = Math.Max(0.0, ag - input.LongitudinalSteelAreaMm2);
        double rho = input.LongitudinalSteelAreaMm2 / ag;
        double slenderness = (input.ClearHeightM * 1000.0) / Math.Min(input.WidthMm, input.DepthMm);

        (double puCapKn, double rhoMin, double rhoMax, CodeReference codeRef, string formula) = input.Jurisdiction switch
        {
            DesignJurisdiction.IS_BIS => (
                (0.40 * input.FckOrFcMpa * ac + 0.67 * input.FyMpa * input.LongitudinalSteelAreaMm2) / 1000.0,
                0.008, 0.04,
                new CodeReference(DesignJurisdiction.IS_BIS, "IS 456", "2000", "Cl. 39.3 & 26.5.3.1"),
                "Pu = 0.40*fck*Ac + 0.67*fy*Asc (short axially loaded column, e_min <= 0.05*D)"),
            DesignJurisdiction.US_ACI_AISC => (
                0.80 * 0.65 * (0.85 * input.FckOrFcMpa * ac + input.FyMpa * input.LongitudinalSteelAreaMm2) / 1000.0,
                0.01, 0.08,
                new CodeReference(DesignJurisdiction.US_ACI_AISC, "ACI 318", "2019", "Cl. 22.4.2.2 & 10.6.1.1"),
                "phi*Pn,max = 0.80 * 0.65 * [0.85*f'c*(Ag - Ast) + fy*Ast] (tied column)"),
            DesignJurisdiction.Eurocode => (
                ((0.85 * input.FckOrFcMpa / 1.50) * ac + (input.FyMpa / 1.15) * input.LongitudinalSteelAreaMm2) / 1000.0,
                0.002, 0.04,
                new CodeReference(DesignJurisdiction.Eurocode, "EN 1992-1-1", "2004", "Cl. 6.1 & 9.5.2"),
                "NRd,0 = fcd*Ac + fyd*As (pure axial resistance upper bound)"),
            _ => throw new ArgumentOutOfRangeException(nameof(input.Jurisdiction))
        };

        bool hasBiaxialMoment = Math.Abs(input.FactoredMxKnM) > 1e-6 || Math.Abs(input.FactoredMyKnM) > 1e-6;
        var checks = new List<EngineeringCheckItem>
        {
            new("COL_1", "Axial Load Capacity Screening (Pu / Pu,cap)", codeRef, input.FactoredAxialKn, puCapKn, "kN",
                input.FactoredAxialKn / puCapKn,
                input.FactoredAxialKn <= puCapKn ? CheckStatus.Pass : CheckStatus.Fail, formula),
            new("COL_2", "Longitudinal Reinforcement Ratio Limits", codeRef, rho * 100.0, rhoMax * 100.0, "%",
                rho / rhoMax,
                rho >= rhoMin && rho <= rhoMax ? CheckStatus.Pass : CheckStatus.Fail,
                $"Limits: {rhoMin * 100.0:F1}% <= rho <= {rhoMax * 100.0:F1}%"),
            new("COL_3", "Short-Column Slenderness Screening (L/b_min <= 12)", codeRef, slenderness, 12.0, "ratio",
                slenderness / 12.0,
                slenderness <= 12.0 ? CheckStatus.Pass : CheckStatus.Warning,
                "Slender columns require second-order P-Delta / moment magnification analysis.")
        };

        if (hasBiaxialMoment)
        {
            checks.Add(new EngineeringCheckItem(
                "COL_4", "Biaxial P-M-M Interaction Surface Verification",
                codeRef with { IsVerified = false, VerificationNote = "Exact strain-compatibility P-Mx-My fiber/Bresler check required when design moments are nonzero." },
                Math.Sqrt(input.FactoredMxKnM * input.FactoredMxKnM + input.FactoredMyKnM * input.FactoredMyKnM), 0.0, "kN·m", 0.0,
                CheckStatus.RequiresVerification, "Biaxial interaction requires exact bar coordinate layout."));
        }

        var basis = new DesignBasis(input.Jurisdiction, codeRef.StandardName, codeRef.Edition, "SI (mm, kN, kN·m, MPa)",
            new[] { "Short-column axial screening with explicit steel ratio and slenderness bounds." },
            new[] { "When moments are nonzero, full P-M-M fiber interaction is explicitly flagged RequiresVerification." });

        return new CalculationReport(
            "OptiStruct.Engineering.Rcc", $"RCC Column Screening ({codeRef.StandardName}:{codeRef.Edition})", basis, DateTimeOffset.UtcNow,
            new Dictionary<string, string> { ["Section (mm)"] = $"{input.WidthMm:F0} x {input.DepthMm:F0}", ["Pu (kN)"] = $"{input.FactoredAxialKn:F1}", ["Ast (mm²)"] = $"{input.LongitudinalSteelAreaMm2:F1} ({rho * 100:F2}%)" },
            new Dictionary<string, string> { ["Axial Capacity (kN)"] = $"{puCapKn:F1}", ["Slenderness L/b"] = $"{slenderness:F2}", ["Axial Utilization"] = $"{input.FactoredAxialKn / puCapKn:F3}" },
            checks, Array.Empty<string>());
    }

    public CalculationReport CheckPunchingShear(PunchingShearInput input)
    {
        var vr = new ValidationResult();
        InputValidator.RequirePositive(vr, input.ColumnWidthMm, nameof(input.ColumnWidthMm));
        InputValidator.RequirePositive(vr, input.ColumnDepthMm, nameof(input.ColumnDepthMm));
        InputValidator.RequirePositive(vr, input.SlabEffectiveDepthMm, nameof(input.SlabEffectiveDepthMm));
        InputValidator.RequireRange(vr, input.FckOrFcMpa, 15, 100, nameof(input.FckOrFcMpa));
        InputValidator.RequireNonNegative(vr, input.FactoredShearVuKn, nameof(input.FactoredShearVuKn));
        vr.ThrowIfInvalid();

        double c1 = input.ColumnWidthMm, c2 = input.ColumnDepthMm, d = input.SlabEffectiveDepthMm;
        double betaCol = Math.Max(c1, c2) / Math.Min(c1, c2);

        double b0Mm, capacityKn;
        CodeReference codeRef;
        string formula;
        if (input.Jurisdiction == DesignJurisdiction.IS_BIS)
        {
            b0Mm = 2.0 * ((c1 + d) + (c2 + d)); // at d/2 from column face
            double ks = Math.Min(1.0, 0.5 + 1.0 / betaCol);
            double tauC = 0.25 * Math.Sqrt(input.FckOrFcMpa);
            capacityKn = ks * tauC * b0Mm * d / 1000.0;
            codeRef = new CodeReference(DesignJurisdiction.IS_BIS, "IS 456", "2000", "Cl. 31.6.2 & 31.6.3");
            formula = "Vc = ks * 0.25 * sqrt(fck) * b0 * d at d/2 perimeter";
        }
        else if (input.Jurisdiction == DesignJurisdiction.US_ACI_AISC)
        {
            b0Mm = 2.0 * ((c1 + d) + (c2 + d)); // at d/2 from column face
            double vc1 = 0.33 * Math.Sqrt(input.FckOrFcMpa);
            double vc2 = 0.17 * (1.0 + 2.0 / betaCol) * Math.Sqrt(input.FckOrFcMpa);
            double vc3 = 0.083 * (40.0 * d / b0Mm + 2.0) * Math.Sqrt(input.FckOrFcMpa); // interior column alpha_s = 40
            double vcMpa = Math.Min(vc1, Math.Min(vc2, vc3));
            capacityKn = 0.75 * vcMpa * b0Mm * d / 1000.0;
            codeRef = new CodeReference(DesignJurisdiction.US_ACI_AISC, "ACI 318", "2019", "Cl. 22.6.5.2 (Table 22.6.5.2)");
            formula = "phi*Vc = 0.75 * min(0.33, 0.17*(1+2/beta), 0.083*(alpha_s*d/b0+2)) * sqrt(f'c) * b0 * d";
        }
        else
        {
            b0Mm = 2.0 * (c1 + c2) + 2.0 * Math.PI * (2.0 * d); // rounded perimeter at 2d per EN 1992-1-1 Fig. 6.13
            double kSize = Math.Min(2.0, 1.0 + Math.Sqrt(200.0 / d));
            double rhoL = Math.Min(Math.Max(input.FlexuralReinforcementRatio, 0.002), 0.02);
            double vMin = 0.035 * Math.Pow(kSize, 1.5) * Math.Sqrt(input.FckOrFcMpa);
            double vRdcMpa = Math.Max((0.18 / 1.50) * kSize * Math.Pow(100.0 * rhoL * input.FckOrFcMpa, 1.0 / 3.0), vMin);
            capacityKn = vRdcMpa * b0Mm * d / 1000.0;
            codeRef = new CodeReference(DesignJurisdiction.Eurocode, "EN 1992-1-1", "2004", "Cl. 6.4.2 & 6.4.4");
            formula = "VRd,c = max(CRd,c*k*(100*rho*fck)^(1/3), vmin) * u1 * d at 2d perimeter";
        }

        double ratio = input.FactoredShearVuKn / capacityKn;
        var checks = new List<EngineeringCheckItem>
        {
            new("PUNCH_1", "Two-Way Punching Shear Resistance (Concentric Interior Column)", codeRef,
                input.FactoredShearVuKn, capacityKn, "kN", ratio,
                ratio <= 1.0 ? CheckStatus.Pass : CheckStatus.Fail, formula)
        };

        var basis = new DesignBasis(input.Jurisdiction, codeRef.StandardName, codeRef.Edition, "SI (mm, kN, MPa)",
            new[] { "Concentric interior rectangular column without shear reinforcement." },
            new[] { "Unbalanced moment transfer (gamma_v / beta) and edge/corner columns require explicit eccentricity adjustment." });

        return new CalculationReport(
            "OptiStruct.Engineering.Rcc", $"Slab / Footing Punching Shear ({codeRef.StandardName}:{codeRef.Edition})", basis, DateTimeOffset.UtcNow,
            new Dictionary<string, string> { ["Column (mm)"] = $"{c1:F0} x {c2:F0}", ["d (mm)"] = $"{d:F1}", ["Vu (kN)"] = $"{input.FactoredShearVuKn:F1}" },
            new Dictionary<string, string> { ["Critical Perimeter b0 (mm)"] = $"{b0Mm:F1}", ["Design Capacity (kN)"] = $"{capacityKn:F1}", ["D/C Ratio"] = $"{ratio:F3}" },
            checks, Array.Empty<string>());
    }
}
