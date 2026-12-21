namespace OptiStruct.Core.Units;

/// <summary>
/// Verified CSI ETABS eUnits enumeration values (reflected from ETABSv1.dll v1.0.0.0 / ETABS 22-24).
/// </summary>
public enum EtabsUnitSystem
{
    lb_in_F = 1,
    lb_ft_F = 2,
    kip_in_F = 3,
    kip_ft_F = 4,
    kN_mm_C = 5,
    kN_m_C = 6,
    kgf_mm_C = 7,
    kgf_m_C = 8,
    N_mm_C = 9,
    N_m_C = 10,
    Ton_mm_C = 11,
    Ton_m_C = 12,
    kN_cm_C = 13,
    kgf_cm_C = 14,
    N_cm_C = 15,
    Ton_cm_C = 16
}

public readonly record struct Quantity(double Value, string Unit)
{
    public override string ToString() => $"{Value:G6} {Unit}";
}

/// <summary>
/// Centralized, deterministic unit conversion engine between CSI ETABS display units and canonical SI units
/// (Force: kN, Length: m / mm, Moment: kN·m, Stress: MPa = N/mm², Pressure: kPa = kN/m²).
/// </summary>
public static class UnitConverter
{
    public const double GravityMps2 = 9.80665;
    private const double LbfToKn = 0.0044482216152605;
    private const double KipToKn = 4.4482216152605;
    private const double KgfToKn = 0.00980665;
    private const double TonfToKn = 9.80665;
    private const double InchToM = 0.0254;
    private const double FootToM = 0.3048;

    public static bool TryParseUnitSystem(string? text, out EtabsUnitSystem unitSystem)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            unitSystem = EtabsUnitSystem.kN_m_C;
            return false;
        }
        return Enum.TryParse(text.Trim(), ignoreCase: true, out unitSystem) && Enum.IsDefined(unitSystem);
    }

    /// <summary>Factor multiplying a force value in <paramref name="units"/> to obtain kN.</summary>
    public static double ForceToKnFactor(EtabsUnitSystem units) => units switch
    {
        EtabsUnitSystem.lb_in_F or EtabsUnitSystem.lb_ft_F => LbfToKn,
        EtabsUnitSystem.kip_in_F or EtabsUnitSystem.kip_ft_F => KipToKn,
        EtabsUnitSystem.kN_mm_C or EtabsUnitSystem.kN_m_C or EtabsUnitSystem.kN_cm_C => 1.0,
        EtabsUnitSystem.kgf_mm_C or EtabsUnitSystem.kgf_m_C or EtabsUnitSystem.kgf_cm_C => KgfToKn,
        EtabsUnitSystem.N_mm_C or EtabsUnitSystem.N_m_C or EtabsUnitSystem.N_cm_C => 0.001,
        EtabsUnitSystem.Ton_mm_C or EtabsUnitSystem.Ton_m_C or EtabsUnitSystem.Ton_cm_C => TonfToKn,
        _ => throw new ArgumentOutOfRangeException(nameof(units), units, "Unsupported ETABS unit system.")
    };

    /// <summary>Factor multiplying a length value in <paramref name="units"/> to obtain meters (m).</summary>
    public static double LengthToMetersFactor(EtabsUnitSystem units) => units switch
    {
        EtabsUnitSystem.lb_in_F or EtabsUnitSystem.kip_in_F => InchToM,
        EtabsUnitSystem.lb_ft_F or EtabsUnitSystem.kip_ft_F => FootToM,
        EtabsUnitSystem.kN_mm_C or EtabsUnitSystem.kgf_mm_C or EtabsUnitSystem.N_mm_C or EtabsUnitSystem.Ton_mm_C => 0.001,
        EtabsUnitSystem.kN_cm_C or EtabsUnitSystem.kgf_cm_C or EtabsUnitSystem.N_cm_C or EtabsUnitSystem.Ton_cm_C => 0.01,
        EtabsUnitSystem.kN_m_C or EtabsUnitSystem.kgf_m_C or EtabsUnitSystem.N_m_C or EtabsUnitSystem.Ton_m_C => 1.0,
        _ => throw new ArgumentOutOfRangeException(nameof(units), units, "Unsupported ETABS unit system.")
    };

    public static double LengthToMeters(double value, EtabsUnitSystem from) => value * LengthToMetersFactor(from);
    public static double MetersToUnit(double meters, EtabsUnitSystem to) => meters / LengthToMetersFactor(to);
    public static double LengthToMillimeters(double value, EtabsUnitSystem from) => LengthToMeters(value, from) * 1000.0;
    public static double MillimetersToUnit(double mm, EtabsUnitSystem to) => (mm / 1000.0) / LengthToMetersFactor(to);

    public static double ForceToKn(double value, EtabsUnitSystem from) => value * ForceToKnFactor(from);
    public static double KnToUnit(double kn, EtabsUnitSystem to) => kn / ForceToKnFactor(to);

    public static double MomentToKnM(double value, EtabsUnitSystem from) =>
        value * ForceToKnFactor(from) * LengthToMetersFactor(from);

    public static double KnMToUnit(double knm, EtabsUnitSystem to) =>
        knm / (ForceToKnFactor(to) * LengthToMetersFactor(to));

    /// <summary>Converts stress (F/L²) in <paramref name="from"/> units to MPa (= N/mm² = 1000 kN/m²).</summary>
    public static double StressToMpa(double value, EtabsUnitSystem from)
    {
        double fKn = ForceToKnFactor(from);
        double lM = LengthToMetersFactor(from);
        double kpa = value * fKn / (lM * lM);
        return kpa / 1000.0;
    }

    /// <summary>Converts pressure/area load (F/L²) in <paramref name="from"/> units to kN/m² (kPa).</summary>
    public static double PressureToKpa(double value, EtabsUnitSystem from)
    {
        double fKn = ForceToKnFactor(from);
        double lM = LengthToMetersFactor(from);
        return value * fKn / (lM * lM);
    }

    public static double KpaToUnit(double kpa, EtabsUnitSystem to)
    {
        double fKn = ForceToKnFactor(to);
        double lM = LengthToMetersFactor(to);
        return kpa * (lM * lM) / fKn;
    }

    /// <summary>Converts distributed line load (F/L) to kN/m.</summary>
    public static double LineLoadToKnPerM(double value, EtabsUnitSystem from) =>
        value * ForceToKnFactor(from) / LengthToMetersFactor(from);

    public static double KnPerMToUnit(double knPerM, EtabsUnitSystem to) =>
        knPerM * LengthToMetersFactor(to) / ForceToKnFactor(to);

    /// <summary>Converts unit weight (F/L³) to kN/m³.</summary>
    public static double UnitWeightToKnPerM3(double value, EtabsUnitSystem from)
    {
        double lM = LengthToMetersFactor(from);
        return value * ForceToKnFactor(from) / (lM * lM * lM);
    }
}
