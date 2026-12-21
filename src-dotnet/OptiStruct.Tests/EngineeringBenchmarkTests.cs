using OptiStruct.Core.CodeBasis;
using OptiStruct.Core.Models;
using OptiStruct.Core.Results;
using OptiStruct.Engineering.Foundation;
using OptiStruct.Engineering.Numerical;
using OptiStruct.Engineering.QA;
using OptiStruct.Engineering.Rcc;
using OptiStruct.Engineering.Seismic;
using OptiStruct.Engineering.Steel;
using Xunit;

namespace OptiStruct.Tests;

public class EngineeringBenchmarkTests
{
    [Fact]
    public void Benchmark_CantileverBeam_Timoshenko_Deflection_Matches_Hand_Solution()
    {
        // L = 3 m, b = 200 mm, d = 300 mm, E = 200 GPa, nu = 0.30, P = 10 kN, kappa = 5/6
        var sec = StructuralMath.RectangularSection(200.0, 300.0);
        Assert.Equal(0.00045, sec.IxxMm4 * 1e-12, precision: 9);

        var (bendingMm, shearMm, totalMm) = StructuralMath.CantileverTipDeflectionMm(
            loadKn: 10.0, lengthM: 3.0, eMpa: 200000.0, poissonRatio: 0.30,
            iMm4: sec.IxxMm4, areaMm2: sec.AreaMm2, shearFactor: 5.0 / 6.0);

        Assert.True(StructuralMath.WithinRelativeTolerance(bendingMm, 1.000, 0.001));
        Assert.True(StructuralMath.WithinRelativeTolerance(shearMm, 0.0078, 0.005));
        Assert.True(StructuralMath.WithinRelativeTolerance(totalMm, 1.0078, 0.001));
    }

    [Fact]
    public void Benchmark_Euler_Buckling_Load_Matches_Hand_Solution()
    {
        // Pe = pi^2 * E * I / (KL)^2; E=200000 MPa, I=4.5e8 mm^4, KL=6000 mm -> 24,674.01 kN
        double peKn = StructuralMath.EulerBucklingLoadKn(200000.0, 4.5e8, 6000.0);
        Assert.True(StructuralMath.WithinRelativeTolerance(peKn, 24674.011, 0.0001));
    }

    [Fact]
    public void RccBeam_IS456_ACI318_Eurocode2_All_Execute_And_Stay_Jurisdiction_Isolated()
    {
        var rcc = new RccDesignEngine();

        // IS 456:2000 — 300x550 (d=510), M30, Fe500, Mu=180 kN·m, Vu=140 kN
        var isReport = rcc.DesignBeam(new RccBeamInput(DesignJurisdiction.IS_BIS, 300, 550, 40, 6.0, 30, 500, 180, 140));
        Assert.All(isReport.Checks, c => Assert.Equal(DesignJurisdiction.IS_BIS, c.Reference.Jurisdiction));
        // Exact IS 456 Table 20 tau_c,max for M30 = 3.5 MPa
        var shearCheck = isReport.Checks.Single(c => c.CheckId == "RCC_B3");
        Assert.Equal(3.5, shearCheck.CapacityOrLimit, precision: 6);
        // Crack-width check honestly flagged RequiresVerification (not falsely Pass)
        Assert.Equal(CheckStatus.RequiresVerification, isReport.Checks.Single(c => c.CheckId == "RCC_B5").Status);
        Assert.Equal(CheckStatus.RequiresVerification, isReport.OverallStatus);
        // Exact hand check (IS 456 Cl. 38.1 Notes):
        // xu,max/d = 0.0035/(0.0055 + 0.87*500/200000) = 0.45602606
        // Mu,lim = 0.36*30*300*(0.45602606*510)*(510 - 0.42*0.45602606*510)/1e6 = 310.70 kN·m
        Assert.Equal(310.70, double.Parse(isReport.Outputs["Mu,lim (kN·m)"]), precision: 2);

        // ACI 318-19
        var aciReport = rcc.DesignBeam(new RccBeamInput(DesignJurisdiction.US_ACI_AISC, 300, 550, 40, 6.0, 30, 420, 180, 140));
        Assert.All(aciReport.Checks, c => Assert.Equal(DesignJurisdiction.US_ACI_AISC, c.Reference.Jurisdiction));
        Assert.Equal(CheckStatus.Pass, aciReport.OverallStatus);

        // Eurocode 2
        var ecReport = rcc.DesignBeam(new RccBeamInput(DesignJurisdiction.Eurocode, 300, 550, 40, 6.0, 30, 500, 180, 140));
        Assert.All(ecReport.Checks, c => Assert.Equal(DesignJurisdiction.Eurocode, c.Reference.Jurisdiction));
        Assert.Equal(CheckStatus.Pass, ecReport.Checks.Single(c => c.CheckId == "EC2_B1").Status);
    }

    [Fact]
    public void RccColumn_Flags_Biaxial_Moments_As_RequiresVerification_And_Checks_Axial_Capacity()
    {
        var rcc = new RccDesignEngine();
        // IS 456 pure axial short column: 400x400, Asc = 2400 (1.5%), M30, Fe500
        // Pu,cap = (0.40*30*(160000-2400) + 0.67*500*2400)/1000 = 1891.2 + 804.0 = 2695.2 kN
        var axialOnly = rcc.CheckShortColumn(new RccColumnInput(DesignJurisdiction.IS_BIS, 400, 400, 3.0, 30, 500, 2000, 0, 0, 2400));
        Assert.Equal(2695.2, axialOnly.Checks.Single(c => c.CheckId == "COL_1").CapacityOrLimit, precision: 2);
        Assert.Equal(CheckStatus.Pass, axialOnly.OverallStatus);

        var biaxial = rcc.CheckShortColumn(new RccColumnInput(DesignJurisdiction.IS_BIS, 400, 400, 3.0, 30, 500, 2000, 120, 60, 2400));
        Assert.Equal(CheckStatus.RequiresVerification, biaxial.OverallStatus);
    }

    [Fact]
    public void Steel_Member_Checks_IS800_AISC360_And_EC3_Match_Hand_Values()
    {
        var steel = new SteelDesignEngine();
        // Welded I: D=450, bf=200, tf=14, tw=8, KLx=6m, KLy=3m, Fy=345 MPa
        var isRes = steel.CheckISectionMember(new SteelMemberInput(DesignJurisdiction.IS_BIS, 450, 200, 14, 8, 6.0, 3.0, 345, 200000, 0, 400, 120, 180));
        Assert.All(isRes.Checks, c => Assert.Equal(DesignJurisdiction.IS_BIS, c.Reference.Jurisdiction));
        // Shear area Av = d*tw = (450-28)*8 = 3376 mm² -> Vd = 3376*(345/sqrt(3))/(1.10*1000) = 611.33 kN
        Assert.True(StructuralMath.WithinRelativeTolerance(isRes.Checks.Single(c => c.CheckId == "IS800_4").CapacityOrLimit, 611.33, 0.005));

        var aiscRes = steel.CheckISectionMember(new SteelMemberInput(DesignJurisdiction.US_ACI_AISC, 450, 200, 14, 8, 6.0, 3.0, 345, 200000, 0, 400, 120, 180));
        Assert.All(aiscRes.Checks, c => Assert.Equal(DesignJurisdiction.US_ACI_AISC, c.Reference.Jurisdiction));
        Assert.Equal(CheckStatus.Pass, aiscRes.OverallStatus);

        var ec3Res = steel.CheckISectionMember(new SteelMemberInput(DesignJurisdiction.Eurocode, 450, 200, 14, 8, 6.0, 3.0, 345, 200000, 0, 400, 120, 180));
        Assert.All(ec3Res.Checks, c => Assert.Equal(DesignJurisdiction.Eurocode, c.Reference.Jurisdiction));
        Assert.Equal(CheckStatus.Pass, ec3Res.OverallStatus);
    }

    [Fact]
    public void Foundation_Isolated_Footing_Detects_Uplift_And_Missing_Subgrade_Modulus()
    {
        var fnd = new FoundationDesignEngine();
        // Safe footing with ks supplied -> q_avg = 950/(2.6*2.6) = 140.53 kPa, s = 140.53/25000*1000 = 5.62 mm
        var ok = fnd.DesignFooting(new FootingDesignInput(
            DesignJurisdiction.IS_BIS, FootingType.Isolated, 2.6, 2.6, 550, 75, 0.45, 0.45, 30, 500, 200,
            950, 0, 0, 1425, 0, 0, SubgradeModulusKnPerM3: 25000));
        Assert.Equal(CheckStatus.Pass, ok.Checks.Single(c => c.CheckId == "FND_1").Status);
        Assert.Equal(CheckStatus.Pass, ok.Checks.Single(c => c.CheckId == "FND_2").Status);
        Assert.True(StructuralMath.WithinRelativeTolerance(ok.Checks.Single(c => c.CheckId == "FND_SETTLE").Demand, 5.621, 0.005));

        // High eccentricity causes uplift -> FND_2 FAIL; no ks -> FND_SETTLE RequiresVerification
        var uplift = fnd.DesignFooting(new FootingDesignInput(
            DesignJurisdiction.IS_BIS, FootingType.Isolated, 2.0, 2.0, 500, 75, 0.40, 0.40, 25, 500, 200,
            400, 300, 0, 600, 450, 0, SubgradeModulusKnPerM3: null));
        Assert.Equal(CheckStatus.Fail, uplift.Checks.Single(c => c.CheckId == "FND_2").Status);
        Assert.Equal(CheckStatus.RequiresVerification, uplift.Checks.Single(c => c.CheckId == "FND_SETTLE").Status);
    }

    [Fact]
    public void Seismic_Table3_Damping_Interpolation_And_Performance_Audit_Match_IS1893()
    {
        // IS 1893:2016 Table 3: 0% -> 3.20, 2% -> 1.40, 3.5% -> 1.20 (midpoint), 5% -> 1.00, 7% -> 0.90, 10% -> 0.80
        Assert.Equal(3.20, SeismicDesignEngine.Is1893DampingFactor(0.0), 6);
        Assert.Equal(1.40, SeismicDesignEngine.Is1893DampingFactor(2.0), 6);
        Assert.Equal(1.20, SeismicDesignEngine.Is1893DampingFactor(3.5), 6);
        Assert.Equal(1.00, SeismicDesignEngine.Is1893DampingFactor(5.0), 6);
        Assert.Equal(0.90, SeismicDesignEngine.Is1893DampingFactor(7.0), 6);
        Assert.Equal(0.80, SeismicDesignEngine.Is1893DampingFactor(10.0), 6);

        var eng = new SeismicDesignEngine();
        var modes = new[] { new ModalModeResult(1, 0.85, 1.176, 0.92, 0.91, 0, 0.92, 0.91, 0, 0.05, 0.05) };
        var drifts = new[] { new StoryDriftResult("L1", "EQX", "X", "Max", 1, 0.0045) };

        var report = eng.EvaluateSeismicPerformance(new SeismicCheckInput(
            DesignJurisdiction.IS_BIS, 30.0, 20.0, 20.0, "RC_MRF", modes, drifts));
        Assert.Equal(CheckStatus.Pass, report.Checks.Single(c => c.CheckId == "SEIS_MODAL").Status);
        Assert.Equal(CheckStatus.Fail, report.Checks.Single(c => c.CheckId == "SEIS_DRIFT").Status);
    }

    [Fact]
    public void ModelQaEngine_Flags_Double_Counted_SelfWeight_And_Zero_Analyzed_Cases()
    {
        var qa = new ModelQaEngine();
        var conn = new EtabsConnectionInfo(true, "Mock", "22.7.0", 22, "Test.edb", "C:\\Test.edb", Core.Units.EtabsUnitSystem.kN_m_C, false);
        var summary = new ModelSummary(conn, 2, 1, 8, 8, 2, 2, 2, 1, 2, 2, 4, 0, Array.Empty<string>());
        var snap = new ModelSnapshot(
            summary,
            new[] { new StoryDefinition("S1", 3.5, 3.5, true, ""), new StoryDefinition("S2", 7.0, 3.5, false, "S1") },
            new[] { new GridSystemDefinition("G1", "Cartesian", 0, 0, 0, new[] { "A", "B" }, new[] { 0.0, 6.0 }, new[] { "1", "2" }, new[] { 0.0, 6.0 }) },
            new[] { new MaterialDefinition("M30", "Concrete", 27386, 0.2, 25), new MaterialDefinition("Fe500", "Rebar", 200000, 0.3, 78.5) },
            new[] { new FrameSectionDefinition("B300x500", "M30", "Rectangular", 500, 300) },
            new[] { new AreaSectionDefinition("S150", "M30", "Slab", "Shell-Thin", 150) },
            new[] { new LoadPatternDefinition("DEAD", "Dead", 1.0), new LoadPatternDefinition("DEAD2", "Dead", 1.0) }, // Sum = 2.0!
            new[] { new LoadCaseDefinition("DEAD", "LinearStatic", "Not Run") },
            new[] { new LoadComboDefinition("ULS1", 0, new[] { new LoadComboItem("DEAD", "LoadCase", 1.5) }) });

        var report = qa.AuditModel(snap);
        Assert.Equal(CheckStatus.Warning, report.Checks.Single(c => c.CheckId == "QA_SELFWT").Status);
        Assert.Equal(CheckStatus.Warning, report.Checks.Single(c => c.CheckId == "QA_ANALYSIS").Status);
    }
}
