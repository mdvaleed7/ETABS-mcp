namespace OptiStruct.Engineering.Numerical;

public sealed record SectionProperties(
    double AreaMm2,
    double IxxMm4,
    double IyyMm4,
    double ZexMm3,
    double ZeyMm3,
    double ZpxMm3,
    double ZpyMm3,
    double RxMm,
    double RyMm);

/// <summary>
/// Pure numerical mechanics and interpolation helpers (zero ETABS or UI dependencies).
/// </summary>
public static class StructuralMath
{
    public static double PiecewiseLinear(double x, ReadOnlySpan<(double X, double Y)> points)
    {
        if (points.Length == 0) throw new ArgumentException("At least one table point is required.", nameof(points));
        if (x <= points[0].X) return points[0].Y;
        if (x >= points[^1].X) return points[^1].Y;
        for (int i = 0; i < points.Length - 1; i++)
        {
            if (x <= points[i + 1].X)
            {
                double t = (x - points[i].X) / (points[i + 1].X - points[i].X);
                return points[i].Y + t * (points[i + 1].Y - points[i].Y);
            }
        }
        return points[^1].Y;
    }

    public static SectionProperties RectangularSection(double widthMm, double depthMm)
    {
        if (widthMm <= 0 || depthMm <= 0) throw new ArgumentOutOfRangeException(nameof(widthMm), "Dimensions must be positive.");
        double a = widthMm * depthMm;
        double ixx = widthMm * Math.Pow(depthMm, 3) / 12.0;
        double iyy = depthMm * Math.Pow(widthMm, 3) / 12.0;
        double zex = widthMm * depthMm * depthMm / 6.0;
        double zey = depthMm * widthMm * widthMm / 6.0;
        double zpx = widthMm * depthMm * depthMm / 4.0;
        double zpy = depthMm * widthMm * widthMm / 4.0;
        return new SectionProperties(a, ixx, iyy, zex, zey, zpx, zpy, Math.Sqrt(ixx / a), Math.Sqrt(iyy / a));
    }

    public static SectionProperties DoublySymmetricISection(double depthMm, double flangeWidthMm, double flangeThicknessMm, double webThicknessMm)
    {
        double hw = depthMm - 2.0 * flangeThicknessMm;
        if (depthMm <= 0 || flangeWidthMm <= 0 || flangeThicknessMm <= 0 || webThicknessMm <= 0 || hw <= 0)
            throw new ArgumentOutOfRangeException(nameof(depthMm), "Invalid I-section dimensions.");

        double aFlange = flangeWidthMm * flangeThicknessMm;
        double aWeb = hw * webThicknessMm;
        double area = 2.0 * aFlange + aWeb;

        double yFlange = (depthMm - flangeThicknessMm) / 2.0;
        double ixx = 2.0 * (flangeWidthMm * Math.Pow(flangeThicknessMm, 3) / 12.0 + aFlange * yFlange * yFlange)
                     + webThicknessMm * Math.Pow(hw, 3) / 12.0;
        double iyy = 2.0 * (flangeThicknessMm * Math.Pow(flangeWidthMm, 3) / 12.0)
                     + hw * Math.Pow(webThicknessMm, 3) / 12.0;

        double zex = ixx / (depthMm / 2.0);
        double zey = iyy / (flangeWidthMm / 2.0);
        double zpx = 2.0 * aFlange * yFlange + webThicknessMm * hw * hw / 4.0;
        double zpy = 2.0 * flangeThicknessMm * flangeWidthMm * flangeWidthMm / 4.0 + hw * webThicknessMm * webThicknessMm / 4.0;

        return new SectionProperties(area, ixx, iyy, zex, zey, zpx, zpy, Math.Sqrt(ixx / area), Math.Sqrt(iyy / area));
    }

    /// <summary>Euler elastic critical buckling load Pe (kN) from E (MPa), I (mm^4), KL (mm).</summary>
    public static double EulerBucklingLoadKn(double eMpa, double iMm4, double effectiveLengthMm)
    {
        if (eMpa <= 0 || iMm4 <= 0 || effectiveLengthMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(effectiveLengthMm), "E, I, and KL must be positive.");
        double peNewtons = Math.PI * Math.PI * eMpa * iMm4 / (effectiveLengthMm * effectiveLengthMm);
        return peNewtons / 1000.0;
    }

    /// <summary>
    /// Timoshenko cantilever beam tip deflection (mm) under tip load P (kN) on length L (m),
    /// E (MPa), G (MPa), I (mm^4), A (mm^2), shear correction kappa (5/6 for solid rectangle).
    /// </summary>
    public static (double BendingMm, double ShearMm, double TotalMm) CantileverTipDeflectionMm(
        double loadKn, double lengthM, double eMpa, double poissonRatio, double iMm4, double areaMm2, double shearFactor = 5.0 / 6.0)
    {
        double pN = loadKn * 1000.0;
        double lMm = lengthM * 1000.0;
        double gMpa = eMpa / (2.0 * (1.0 + poissonRatio));
        double bending = pN * Math.Pow(lMm, 3) / (3.0 * eMpa * iMm4);
        double shear = pN * lMm / (shearFactor * gMpa * areaMm2);
        return (bending, shear, bending + shear);
    }

    public static bool WithinRelativeTolerance(double actual, double reference, double relTol = 0.01, double absTol = 1e-6)
    {
        if (Math.Abs(reference) <= absTol) return Math.Abs(actual - reference) <= absTol;
        return Math.Abs(actual - reference) / Math.Abs(reference) <= relTol;
    }
}
