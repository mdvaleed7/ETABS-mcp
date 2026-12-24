namespace OptiStruct.Engineering.Numerical;

/// <summary>Closed-form mechanics for synthetic linear-elastic QA fixtures. No code capacity decisions.</summary>
public static class ReferenceMechanics
{
    private static void Positive(params double[] input)
    {
        if (input.Any(x => !double.IsFinite(x) || x <= 0)) throw new ArgumentOutOfRangeException(nameof(input));
    }

    // Global Z up. Horizontal cantilever extends in +X with a downward force. Small rotations, constant EI.
    public static (double FzKn, double MyKnm) Cantilever(double pKn, double lengthM)
    {
        Positive(pKn,lengthM);
        return (pKn,-pKn*lengthM);
    }

    // Pin/roller, constant line load on the full span. Maximum positive moment at midspan.
    public static (double EndKn,double MidKnm) SimpleUdl(double wKnM,double lengthM)
    {
        Positive(wKnM,lengthM);
        return (wKnM*lengthM/2,wKnM*lengthM*lengthM/8);
    }

    // Two equal continuous spans with simple exterior supports, equal EI, both fully loaded.
    public static (double OuterKn,double InteriorKn,double SupportKnm) TwoSpan(double wKnM,double lengthM)
    {
        Positive(wKnM,lengthM);
        double wL=wKnM*lengthM;
        return (3*wL/8,5*wL/4,-wL*lengthM/8);
    }

    // Rigid rectangular base and linear contact. FHWA GEC 6 section 6.6, plus biaxial superposition.
    // No-tension contact requires a new solution outside the kern. Never silently clip tensile pressure.
    public static (double MeanKpa,double MinKpa,double MaxKpa,bool FullContact) RigidBase(
        double pKn,double widthM,double lengthM,double exM=0,double eyM=0)
    {
        Positive(pKn,widthM,lengthM);
        if (!double.IsFinite(exM) || !double.IsFinite(eyM)) throw new ArgumentOutOfRangeException(nameof(exM));
        double mean=pKn/(widthM*lengthM);
        double fraction=6*(Math.Abs(exM)/widthM+Math.Abs(eyM)/lengthM);
        if (!double.IsFinite(mean) || !double.IsFinite(mean*(1+fraction))) throw new OverflowException();
        return (mean,mean*(1-fraction),mean*(1+fraction),fraction<=1);
    }

    // Full-contact uniform Winkler bed. Compression and settlement positive.
    public static double SettlementM(double pressureKpa,double subgradeKnM3)
    {
        Positive(pressureKpa,subgradeKnM3);
        return pressureKpa/subgradeKnM3;
    }

    // Undeflected axial bar or truss chord. Tensile force and extension positive.
    public static double AxialMovementMm(double forceKn,double lengthM,double eMpa,double areaMm2)
    {
        Positive(lengthM,eMpa,areaMm2);
        if (!double.IsFinite(forceKn)) throw new ArgumentOutOfRangeException(nameof(forceKn));
        return forceKn*1e6*lengthM/(eMpa*areaMm2);
    }

    public static double PeriodSeconds(double massTonnes,double lateralKnM)
    {
        Positive(massTonnes,lateralKnM);
        return 2*Math.PI*Math.Sqrt(massTonnes/lateralKnM);
    }

    // No site factors or pressure coefficients. Kinetic pressure only.
    public static double DynamicPressureKpa(double densityKgM3,double speedMS)
    {
        Positive(densityKgM3,speedMS);
        return 0.5*densityKgM3*speedMS*speedMS/1000;
    }

    // Uniform gravity transfer. No unbalanced moment, free edges or openings.
    public static double AverageShearMpa(double forceKn,double widthOrPerimeterMm,double effectiveDepthMm)
    {
        Positive(widthOrPerimeterMm,effectiveDepthMm);
        if (!double.IsFinite(forceKn)) throw new ArgumentOutOfRangeException(nameof(forceKn));
        return forceKn*1000/(widthOrPerimeterMm*effectiveDepthMm);
    }

    // Same curvature in two perfectly bonded layers. No slip, creep, cracking or inelasticity.
    public static double CompositeEiKnm2(double e1Mpa,double i1Mm4,double a1Mm2,
        double e2Mpa,double i2Mm4,double a2Mm2,double centroidGapMm)
    {
        Positive(e1Mpa,i1Mm4,a1Mm2,e2Mpa,i2Mm4,a2Mm2,centroidGapMm);
        double ea1=e1Mpa*a1Mm2,ea2=e2Mpa*a2Mm2;
        return (e1Mpa*i1Mm4+e2Mpa*i2Mm4+ea1*ea2/(ea1+ea2)*centroidGapMm*centroidGapMm)*1e-9;
    }
}
