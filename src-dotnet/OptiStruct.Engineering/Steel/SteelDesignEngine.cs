using System.Globalization;
using OptiStruct.Core.CodeBasis;
using OptiStruct.Core.Results;
using OptiStruct.Core.Validation;
using OptiStruct.Engineering.Numerical;

namespace OptiStruct.Engineering.Steel;

public sealed record SteelMemberInput(
    DesignJurisdiction Jurisdiction,
    double DepthMm,
    double FlangeWidthMm,
    double FlangeThicknessMm,
    double WebThicknessMm,
    double EffectiveLengthMajorM,
    double EffectiveLengthMinorM,
    double FyMpa,
    double ElasticModulusMpa,
    double FactoredTensionKn,
    double FactoredCompressionKn,
    double FactoredShearKn,
    double FactoredMomentMajorKnM,
    double FactoredMomentMinorKnM = 0.0);

/// <summary>
/// Independent multi-jurisdiction Steel member check engine (IS 800:2007, AISC 360-16, Eurocode 3 EN 1993-1-1).
/// Strictly separated per design code — provisions are never mixed.
/// </summary>
public sealed class SteelDesignEngine
{
    public CalculationReport CheckISectionMember(SteelMemberInput input)
    {
        var vr = new ValidationResult();
        InputValidator.RequirePositive(vr, input.DepthMm, nameof(input.DepthMm));
        InputValidator.RequirePositive(vr, input.FlangeWidthMm, nameof(input.FlangeWidthMm));
        InputValidator.RequirePositive(vr, input.FlangeThicknessMm, nameof(input.FlangeThicknessMm));
        InputValidator.RequirePositive(vr, input.WebThicknessMm, nameof(input.WebThicknessMm));
        InputValidator.RequirePositive(vr, input.EffectiveLengthMajorM, nameof(input.EffectiveLengthMajorM));
        InputValidator.RequirePositive(vr, input.EffectiveLengthMinorM, nameof(input.EffectiveLengthMinorM));
        InputValidator.RequireRange(vr, input.FyMpa, 200, 550, nameof(input.FyMpa));
        InputValidator.RequireRange(vr, input.ElasticModulusMpa, 180000, 220000, nameof(input.ElasticModulusMpa));
        InputValidator.RequireNonNegative(vr, input.FactoredTensionKn, nameof(input.FactoredTensionKn));
        InputValidator.RequireNonNegative(vr, input.FactoredCompressionKn, nameof(input.FactoredCompressionKn));
        InputValidator.RequireNonNegative(vr, input.FactoredShearKn, nameof(input.FactoredShearKn));
        InputValidator.RequireNonNegative(vr, input.FactoredMomentMajorKnM, nameof(input.FactoredMomentMajorKnM));
        InputValidator.RequireNonNegative(vr, input.FactoredMomentMinorKnM, nameof(input.FactoredMomentMinorKnM));
        vr.ThrowIfInvalid();

        var sp = StructuralMath.DoublySymmetricISection(input.DepthMm, input.FlangeWidthMm, input.FlangeThicknessMm, input.WebThicknessMm);
        double dWeb = input.DepthMm - 2.0 * input.FlangeThicknessMm;
        double avMm2 = dWeb * input.WebThicknessMm; // Welded I shear area d*tw

        return input.Jurisdiction switch
        {
            DesignJurisdiction.IS_BIS => CheckIs800(input, sp, dWeb, avMm2),
            DesignJurisdiction.US_ACI_AISC => CheckAisc360(input, sp, dWeb, avMm2),
            DesignJurisdiction.Eurocode => CheckEurocode3(input, sp, dWeb, avMm2),
            _ => throw new ArgumentOutOfRangeException(nameof(input.Jurisdiction))
        };
    }

    private static CalculationReport CheckIs800(SteelMemberInput inp, SectionProperties sp, double dWeb, double avMm2)
    {
        const double gm0 = 1.10;
        double eps = Math.Sqrt(250.0 / inp.FyMpa);
        double outstandRatio = (0.5 * (inp.FlangeWidthMm - inp.WebThicknessMm)) / inp.FlangeThicknessMm;
        double webRatio = dWeb / inp.WebThicknessMm;

        // IS 800:2007 Table 2 (welded I-section flange outstand & neutral-axis web)
        string secClass = (outstandRatio <= 8.4 * eps && webRatio <= 84.0 * eps) ? "Plastic (Class 1)"
            : (outstandRatio <= 9.4 * eps && webRatio <= 105.0 * eps) ? "Compact (Class 2)"
            : (outstandRatio <= 13.6 * eps && webRatio <= 126.0 * eps) ? "Semi-Compact (Class 3)"
            : "Slender (Class 4)";
        bool isSlender = secClass.StartsWith("Slender", StringComparison.Ordinal);

        double tdgKn = sp.AreaMm2 * inp.FyMpa / (gm0 * 1000.0); // Cl. 6.2
        double vdKn = avMm2 * (inp.FyMpa / Math.Sqrt(3.0)) / (gm0 * 1000.0); // Cl. 8.4.1.1

        // Compression buckling Cl. 7.1.2 (curve b major alpha=0.34, curve c minor alpha=0.49)
        double fcdMajor = PerryRobertsonFcd(inp.FyMpa, inp.ElasticModulusMpa, (inp.EffectiveLengthMajorM * 1000.0) / sp.RxMm, 0.34, gm0);
        double fcdMinor = PerryRobertsonFcd(inp.FyMpa, inp.ElasticModulusMpa, (inp.EffectiveLengthMinorM * 1000.0) / sp.RyMm, 0.49, gm0);
        double pdKn = sp.AreaMm2 * Math.Min(fcdMajor, fcdMinor) / 1000.0;

        // Flexural capacity Cl. 8.2.1.2 (laterally supported plastic/elastic modulus capped at 1.2*Ze)
        double zEffX = secClass.Contains("Semi-Compact") ? sp.ZexMm3 : Math.Min(sp.ZpxMm3, 1.2 * sp.ZexMm3);
        double zEffY = secClass.Contains("Semi-Compact") ? sp.ZeyMm3 : Math.Min(sp.ZpyMm3, 1.2 * sp.ZeyMm3);
        double mdxKnM = zEffX * inp.FyMpa / (gm0 * 1e6);
        double mdyKnM = zEffY * inp.FyMpa / (gm0 * 1e6);

        double nRatio = Math.Max(inp.FactoredTensionKn / tdgKn, inp.FactoredCompressionKn / pdKn);
        double interaction = nRatio + inp.FactoredMomentMajorKnM / mdxKnM + inp.FactoredMomentMinorKnM / mdyKnM;

        var cClass = new CodeReference(DesignJurisdiction.IS_BIS, "IS 800", "2007", "Table 2");
        var cTens = new CodeReference(DesignJurisdiction.IS_BIS, "IS 800", "2007", "Cl. 6.2");
        var cComp = new CodeReference(DesignJurisdiction.IS_BIS, "IS 800", "2007", "Cl. 7.1.2.1");
        var cFlex = new CodeReference(DesignJurisdiction.IS_BIS, "IS 800", "2007", "Cl. 8.2.1.2 & 8.4.1");
        var cInt = new CodeReference(DesignJurisdiction.IS_BIS, "IS 800", "2007", "Cl. 9.3.1 (Section Strength Screening)");
        DesignBasis.EnsureSingleJurisdiction(DesignJurisdiction.IS_BIS, cClass, cTens, cComp, cFlex, cInt);

        var checks = new List<EngineeringCheckItem>
        {
            new("IS800_1", $"Section Classification ({secClass})", cClass, outstandRatio, 13.6 * eps, "b/tf",
                outstandRatio / (13.6 * eps), isSlender ? CheckStatus.RequiresVerification : CheckStatus.Pass,
                "IS 800 Table 2 welded I outstand & web limits", isSlender ? "Class 4 slender section requires effective-width reduction." : ""),
            new("IS800_2", "Tension Yielding (T / Tdg)", cTens, inp.FactoredTensionKn, tdgKn, "kN",
                inp.FactoredTensionKn / tdgKn, inp.FactoredTensionKn <= tdgKn ? CheckStatus.Pass : CheckStatus.Fail, "Tdg = Ag*fy/gamma_m0"),
            new("IS800_3", "Compression Buckling (P / Pd)", cComp, inp.FactoredCompressionKn, pdKn, "kN",
                inp.FactoredCompressionKn / pdKn, inp.FactoredCompressionKn <= pdKn ? CheckStatus.Pass : CheckStatus.Fail, "Perry-Robertson curve b/c (gamma_m0=1.10)"),
            new("IS800_4", "Web Plastic Shear (V / Vd)", cFlex, inp.FactoredShearKn, vdKn, "kN",
                inp.FactoredShearKn / vdKn, inp.FactoredShearKn <= vdKn ? CheckStatus.Pass : CheckStatus.Fail, "Vd = d*tw*fy/(sqrt(3)*gamma_m0)"),
            new("IS800_5", "Combined Axial + Bending Interaction", cInt, interaction, 1.0, "ratio",
                interaction, isSlender ? CheckStatus.RequiresVerification : (interaction <= 1.0 ? CheckStatus.Pass : CheckStatus.Fail),
                "N/Nd + Mx/Mdx + My/Mdy <= 1.0 (verify Cl. 9.3.2.2 member stability + LTB when laterally unrestrained)")
        };

        var basis = new DesignBasis(DesignJurisdiction.IS_BIS, "IS 800", "2007", "SI (mm, kN, kN·m, MPa)",
            new[] { "Welded doubly-symmetric I-section; gamma_m0 = 1.10; shear area Av = d*tw.", "Laterally restrained bending capacity (verify LTB per Cl. 8.2.2 if unbraced)." },
            new[] { "Class 4 slender elements require effective section reduction and are flagged RequiresVerification." });

        return new CalculationReport("OptiStruct.Engineering.Steel", "Steel I-Section Member Check (IS 800:2007)", basis, DateTimeOffset.UtcNow,
            new Dictionary<string, string> { ["Section"] = $"{inp.DepthMm:F0}x{inp.FlangeWidthMm:F0} tf={inp.FlangeThicknessMm:F1} tw={inp.WebThicknessMm:F1}", ["KLx / KLy (m)"] = $"{inp.EffectiveLengthMajorM:F2} / {inp.EffectiveLengthMinorM:F2}", ["fy (MPa)"] = $"{inp.FyMpa:F0}" },
            new Dictionary<string, string> { ["Class"] = secClass, ["Tdg (kN)"] = $"{tdgKn:F1}", ["Pd (kN)"] = $"{pdKn:F1}", ["Vd (kN)"] = $"{vdKn:F1}", ["Mdx (kN·m)"] = $"{mdxKnM:F1}", ["Interaction"] = $"{interaction:F3}" },
            checks, Array.Empty<string>());
    }

    /// <summary>Perry-Robertson flexural buckling stress (shared mathematical form of IS 800 Cl. 7.1.2.1 &amp; EN 1993-1-1 Cl. 6.3.1.2).</summary>
    private static double PerryRobertsonFcd(double fy, double e, double klOverR, double alpha, double gammaM)
    {
        double fcc = Math.PI * Math.PI * e / (klOverR * klOverR);
        double lambda = Math.Sqrt(fy / fcc);
        double phi = 0.5 * (1.0 + alpha * (lambda - 0.2) + lambda * lambda);
        double chi = Math.Min(1.0, 1.0 / (phi + Math.Sqrt(Math.Max(0.0, phi * phi - lambda * lambda))));
        return chi * fy / gammaM;
    }

    private static CalculationReport CheckAisc360(SteelMemberInput inp, SectionProperties sp, double dWeb, double avMm2)
    {
        const double phiT = 0.90, phiC = 0.90, phiB = 0.90, phiV = 0.90;
        double klrMax = Math.Max((inp.EffectiveLengthMajorM * 1000.0) / sp.RxMm, (inp.EffectiveLengthMinorM * 1000.0) / sp.RyMm);
        double feMpa = Math.PI * Math.PI * inp.ElasticModulusMpa / (klrMax * klrMax);
        double fcrMpa = (inp.FyMpa / feMpa <= 2.25)
            ? Math.Pow(0.658, inp.FyMpa / feMpa) * inp.FyMpa
            : 0.877 * feMpa;

        double phiPnTens = phiT * inp.FyMpa * sp.AreaMm2 / 1000.0;
        double phiPnComp = phiC * fcrMpa * sp.AreaMm2 / 1000.0;
        double phiMnX = phiB * inp.FyMpa * sp.ZpxMm3 / 1e6;
        double phiMnY = phiB * inp.FyMpa * sp.ZpyMm3 / 1e6;
        double phiVn = phiV * 0.6 * inp.FyMpa * avMm2 / 1000.0;

        double prRatio = Math.Max(inp.FactoredCompressionKn / phiPnComp, inp.FactoredTensionKn / phiPnTens);
        double mRatio = inp.FactoredMomentMajorKnM / phiMnX + inp.FactoredMomentMinorKnM / phiMnY;
        // AISC 360-16 Eq. H1-1a & H1-1b
        double h1 = prRatio >= 0.2 ? prRatio + (8.0 / 9.0) * mRatio : (prRatio / 2.0) + mRatio;

        var cE3 = new CodeReference(DesignJurisdiction.US_ACI_AISC, "AISC 360", "2016", "Ch. D, E3, F2, G2 & H1");
        DesignBasis.EnsureSingleJurisdiction(DesignJurisdiction.US_ACI_AISC, cE3);

        var checks = new List<EngineeringCheckItem>
        {
            new("AISC_1", "Compression Buckling (Pr / phi*Pn, Sec. E3)", cE3, inp.FactoredCompressionKn, phiPnComp, "kN",
                inp.FactoredCompressionKn / phiPnComp, inp.FactoredCompressionKn <= phiPnComp ? CheckStatus.Pass : CheckStatus.Fail,
                "Fcr = 0.658^(Fy/Fe)*Fy or 0.877*Fe"),
            new("AISC_2", "Web Shear (Vr / phi*Vn, Sec. G2)", cE3, inp.FactoredShearKn, phiVn, "kN",
                inp.FactoredShearKn / phiVn, inp.FactoredShearKn <= phiVn ? CheckStatus.Pass : CheckStatus.Fail,
                "phi*Vn = 0.90 * 0.6*Fy*Aw (Cv1 = 1.0 compact web)"),
            new("AISC_3", "Combined Axial & Flexure (AISC Eq. H1-1a / H1-1b)", cE3, h1, 1.0, "ratio",
                h1, h1 <= 1.0 ? CheckStatus.Pass : CheckStatus.Fail,
                prRatio >= 0.2 ? "Pr/Pc + (8/9)*(Mrx/Mcx + Mry/Mcy) <= 1.0" : "Pr/(2*Pc) + Mrx/Mcx + Mry/Mcy <= 1.0")
        };

        var basis = new DesignBasis(DesignJurisdiction.US_ACI_AISC, "AISC 360", "2016", "SI (mm, kN, kN·m, MPa)",
            new[] { "LRFD resistance factors phi = 0.90.", "Compact laterally braced section (check LTB Sec. F2 if Lb > Lp)." },
            new[] { "Slender element reduction (E7) and web shear buckling Cv1 < 1.0 not applied here." });

        return new CalculationReport("OptiStruct.Engineering.Steel", "Steel I-Section Check (AISC 360-16 LRFD)", basis, DateTimeOffset.UtcNow,
            new Dictionary<string, string> { ["Section"] = $"{inp.DepthMm:F0}x{inp.FlangeWidthMm:F0}", ["KL/r max"] = $"{klrMax:F1}", ["Fy (MPa)"] = $"{inp.FyMpa:F0}" },
            new Dictionary<string, string> { ["Fcr (MPa)"] = $"{fcrMpa:F1}", ["phi*Pn (kN)"] = $"{phiPnComp:F1}", ["phi*Mnx (kN·m)"] = $"{phiMnX:F1}", ["H1 Ratio"] = $"{h1:F3}" },
            checks, Array.Empty<string>());
    }

    private static CalculationReport CheckEurocode3(SteelMemberInput inp, SectionProperties sp, double dWeb, double avMm2)
    {
        const double gm0 = 1.00, gm1 = 1.00;
        // EN 1993-1-1 Table 6.2 welded I-sections: tf <= 40 mm -> y-y curve b (0.34), z-z curve c (0.49); tf > 40 mm -> y-y curve c (0.49), z-z curve d (0.76)
        double alphaMajor = inp.FlangeThicknessMm <= 40.0 ? 0.34 : 0.49;
        double alphaMinor = inp.FlangeThicknessMm <= 40.0 ? 0.49 : 0.76;
        string curveLabel = inp.FlangeThicknessMm <= 40.0 ? "curves b/c (tf <= 40 mm)" : "curves c/d (tf > 40 mm)";
        double nbMaj = sp.AreaMm2 * PerryRobertsonFcd(inp.FyMpa, inp.ElasticModulusMpa, (inp.EffectiveLengthMajorM * 1000.0) / sp.RxMm, alphaMajor, gm1) / 1000.0;
        double nbMin = sp.AreaMm2 * PerryRobertsonFcd(inp.FyMpa, inp.ElasticModulusMpa, (inp.EffectiveLengthMinorM * 1000.0) / sp.RyMm, alphaMinor, gm1) / 1000.0;
        double nbRd = Math.Min(nbMaj, nbMin);
        double nplRd = sp.AreaMm2 * inp.FyMpa / (gm0 * 1000.0);
        double vplRd = avMm2 * (inp.FyMpa / Math.Sqrt(3.0)) / (gm0 * 1000.0);
        double mplX = sp.ZpxMm3 * inp.FyMpa / (gm0 * 1e6);
        double mplY = sp.ZpyMm3 * inp.FyMpa / (gm0 * 1e6);
        double util = Math.Max(inp.FactoredTensionKn / nplRd, inp.FactoredCompressionKn / nbRd)
            + inp.FactoredMomentMajorKnM / mplX + inp.FactoredMomentMinorKnM / mplY;

        var cEc3 = new CodeReference(DesignJurisdiction.Eurocode, "EN 1993-1-1", "2005", "Cl. 6.2 & 6.3.1");
        DesignBasis.EnsureSingleJurisdiction(DesignJurisdiction.Eurocode, cEc3);

        var checks = new List<EngineeringCheckItem>
        {
            new("EC3_1", "Compression Buckling (NEd / Nb,Rd)", cEc3, inp.FactoredCompressionKn, nbRd, "kN",
                inp.FactoredCompressionKn / nbRd, inp.FactoredCompressionKn <= nbRd ? CheckStatus.Pass : CheckStatus.Fail,
                $"EN 1993-1-1 Table 6.2 & Cl. 6.3.1.2 {curveLabel}, gamma_M1 = 1.00"),
            new("EC3_2", "Plastic Shear (VEd / Vpl,Rd)", cEc3, inp.FactoredShearKn, vplRd, "kN",
                inp.FactoredShearKn / vplRd, inp.FactoredShearKn <= vplRd ? CheckStatus.Pass : CheckStatus.Fail,
                "Vpl,Rd = Av*(fy/sqrt(3))/gamma_M0"),
            new("EC3_3", "Linear Interaction Screening (N/Nb,Rd + My/Mpl,y + Mz/Mpl,z)", cEc3, util, 1.0, "ratio",
                util, util <= 1.0 ? CheckStatus.Pass : CheckStatus.Fail, "Conservative linear interaction envelope")
        };

        var basis = new DesignBasis(DesignJurisdiction.Eurocode, "EN 1993-1-1", "2005", "SI (mm, kN, kN·m, MPa)",
            new[] { "Recommended Eurocode partial factors gamma_M0 = 1.00, gamma_M1 = 1.00." },
            new[] { "Verify National Annex gamma_M factors and Annex A/B k_ij interaction factors for unbraced beam-columns." });

        var ec3Warnings = inp.FactoredTensionKn > 0 && inp.FactoredCompressionKn > 0
            ? new[] { "Both tension and compression are nonzero; envelope check uses governing axial term separately." }
            : Array.Empty<string>();
        return new CalculationReport("OptiStruct.Engineering.Steel", "Steel I-Section Check (Eurocode 3)", basis, DateTimeOffset.UtcNow,
            new Dictionary<string, string> { ["Section"] = $"{inp.DepthMm:F0}x{inp.FlangeWidthMm:F0} tf={inp.FlangeThicknessMm:F1}", ["fy (MPa)"] = $"{inp.FyMpa:F0}", ["Buckling Curves"] = curveLabel },
            new Dictionary<string, string> { ["Nb,Rd (kN)"] = $"{nbRd:F1}", ["Vpl,Rd (kN)"] = $"{vplRd:F1}", ["Mpl,Rd,x (kN·m)"] = $"{mplX:F1}", ["Interaction"] = $"{util:F3}" },
            checks, ec3Warnings);
    }
}
