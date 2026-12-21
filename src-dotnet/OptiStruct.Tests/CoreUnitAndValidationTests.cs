using OptiStruct.Core.CodeBasis;
using OptiStruct.Core.Units;
using OptiStruct.Core.Validation;
using Xunit;

namespace OptiStruct.Tests;

public class CoreUnitAndValidationTests
{
    [Theory]
    [InlineData(EtabsUnitSystem.kN_m_C, 3.0, 3.0)]
    [InlineData(EtabsUnitSystem.kN_mm_C, 3000.0, 3.0)]
    [InlineData(EtabsUnitSystem.kN_cm_C, 300.0, 3.0)]
    [InlineData(EtabsUnitSystem.kip_ft_F, 1.0, 0.3048)]
    [InlineData(EtabsUnitSystem.lb_in_F, 12.0, 0.3048)]
    public void LengthToMeters_Converts_All_Etabs_Unit_Systems_Accurately(EtabsUnitSystem units, double input, double expectedM)
    {
        double actual = UnitConverter.LengthToMeters(input, units);
        Assert.Equal(expectedM, actual, precision: 9);
        Assert.Equal(input, UnitConverter.MetersToUnit(actual, units), precision: 6);
    }

    [Theory]
    [InlineData(EtabsUnitSystem.kN_m_C, 10.0, 10.0)]
    [InlineData(EtabsUnitSystem.N_mm_C, 10000.0, 10.0)]
    [InlineData(EtabsUnitSystem.kip_ft_F, 1.0, 4.4482216152605)]
    [InlineData(EtabsUnitSystem.lb_in_F, 1000.0, 4.4482216152605)]
    [InlineData(EtabsUnitSystem.Ton_m_C, 1.0, 9.80665)]
    public void ForceToKn_Converts_Accurately_And_RoundTrips(EtabsUnitSystem units, double input, double expectedKn)
    {
        double actual = UnitConverter.ForceToKn(input, units);
        Assert.Equal(expectedKn, actual, precision: 9);
        Assert.Equal(input, UnitConverter.KnToUnit(actual, units), precision: 6);
    }

    [Fact]
    public void Stress_Pressure_LineLoad_Moment_Conversions_Match_Hand_Values()
    {
        // 1 kip/ft = 4.4482216152605 / 0.3048 = 14.593902937 kN/m
        Assert.Equal(14.593903, UnitConverter.LineLoadToKnPerM(1.0, EtabsUnitSystem.kip_ft_F), precision: 5);
        // 1 kip*ft = 4.4482216152605 * 0.3048 = 1.355817948 kN*m
        Assert.Equal(1.355818, UnitConverter.MomentToKnM(1.0, EtabsUnitSystem.kip_ft_F), precision: 5);
        // 200,000,000 kN/m² = 200,000 MPa (steel E)
        Assert.Equal(200000.0, UnitConverter.StressToMpa(200_000_000.0, EtabsUnitSystem.kN_m_C), precision: 6);
        // 100 N/mm² = 100 MPa
        Assert.Equal(100.0, UnitConverter.StressToMpa(100.0, EtabsUnitSystem.N_mm_C), precision: 6);
        // 50 kN/m² = 50 kPa -> roundtrip kN_mm_C
        double inKnMm = UnitConverter.KpaToUnit(50.0, EtabsUnitSystem.kN_mm_C);
        Assert.Equal(50.0, UnitConverter.PressureToKpa(inKnMm, EtabsUnitSystem.kN_mm_C), precision: 9);
    }

    [Fact]
    public void DesignBasis_Blocks_Cross_Jurisdiction_Mixing()
    {
        var isRef = new CodeReference(DesignJurisdiction.IS_BIS, "IS 456", "2000", "Cl. 38.1");
        var aciRef = new CodeReference(DesignJurisdiction.US_ACI_AISC, "ACI 318", "2019", "Cl. 22.2");

        DesignBasis.EnsureSingleJurisdiction(DesignJurisdiction.IS_BIS, isRef);
        Assert.Throws<InvalidOperationException>(() =>
            DesignBasis.EnsureSingleJurisdiction(DesignJurisdiction.IS_BIS, isRef, aciRef));
    }

    [Fact]
    public void InputValidator_Rejects_NaN_Negative_And_Blank()
    {
        var vr = new ValidationResult();
        InputValidator.RequirePositive(vr, double.NaN, "Width");
        InputValidator.RequireNonNegative(vr, -1.0, "Load");
        InputValidator.RequireRange(vr, 50.0, 10.0, 40.0, "fck");
        InputValidator.RequireNotBlank(vr, "  ", "Name");

        Assert.False(vr.IsValid);
        Assert.Equal(4, vr.Issues.Count);
        Assert.Throws<ArgumentException>(() => vr.ThrowIfInvalid());
    }
}
