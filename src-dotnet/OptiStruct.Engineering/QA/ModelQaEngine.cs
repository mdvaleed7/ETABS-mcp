using OptiStruct.Core.CodeBasis;
using OptiStruct.Core.Models;
using OptiStruct.Core.Results;

namespace OptiStruct.Engineering.QA;

/// <summary>
/// Independent Structural Model Quality Assurance (QA) & Pre-Flight Validation Engine.
/// Evaluates extracted ETABS model metadata for engineering hygiene before analysis/design.
/// </summary>
public sealed class ModelQaEngine
{
    public CalculationReport AuditModel(ModelSnapshot snapshot, DesignJurisdiction jurisdiction = DesignJurisdiction.IS_BIS)
    {
        var checks = new List<EngineeringCheckItem>();
        var warnings = new List<string>(snapshot.Summary.Warnings);
        var qaRef = new CodeReference(jurisdiction, "OptiStruct QA", "1.0", "Model Integrity Gate");

        // QA-01: Story definitions valid
        bool hasStories = snapshot.Stories.Count > 0;
        bool invalidHeights = snapshot.Stories.Any(s => s.HeightM <= 0);
        checks.Add(new EngineeringCheckItem(
            "QA_STORIES", "Story Definitions & Positive Story Heights", qaRef,
            snapshot.Stories.Count, 1, "stories", hasStories && !invalidHeights ? 0.0 : 1.0,
            hasStories && !invalidHeights ? CheckStatus.Pass : CheckStatus.Fail,
            "Every story must have positive height (> 0 m).",
            invalidHeights ? "One or more stories have non-positive height." : $"{snapshot.Stories.Count} valid story definition(s)."));

        // QA-02: Structural objects present
        int totalElements = snapshot.Summary.FrameCount + snapshot.Summary.AreaCount;
        checks.Add(new EngineeringCheckItem(
            "QA_ELEMENTS", "Structural Frame & Area Inventory", qaRef,
            totalElements, 1, "elements", totalElements > 0 ? 0.0 : 1.0,
            totalElements > 0 ? CheckStatus.Pass : CheckStatus.Fail,
            $"Frames = {snapshot.Summary.FrameCount}, Areas = {snapshot.Summary.AreaCount}, Joints = {snapshot.Summary.JointCount}"));

        // QA-03: Materials & Sections defined
        bool propsOk = snapshot.Materials.Count > 0 && (snapshot.FrameSections.Count > 0 || snapshot.AreaSections.Count > 0);
        checks.Add(new EngineeringCheckItem(
            "QA_PROPS", "Material & Section Definitions", qaRef,
            snapshot.Materials.Count, 1, "materials", propsOk ? 0.0 : 1.0,
            propsOk ? CheckStatus.Pass : CheckStatus.Fail,
            $"Materials = {snapshot.Materials.Count}, Frame Sections = {snapshot.FrameSections.Count}, Area Sections = {snapshot.AreaSections.Count}"));

        // QA-04: Self-weight multiplier audit (must be exactly 1.0 total across dead patterns to avoid double-counting!)
        double totalSw = snapshot.LoadPatterns.Sum(p => p.SelfWeightMultiplier);
        CheckStatus swStatus = Math.Abs(totalSw - 1.0) <= 1e-4 ? CheckStatus.Pass
            : totalSw == 0.0 ? CheckStatus.Fail
            : CheckStatus.Warning;
        checks.Add(new EngineeringCheckItem(
            "QA_SELFWT", "Self-Weight Multiplier Sum Across Load Patterns", qaRef,
            totalSw, 1.0, "multiplier", Math.Abs(totalSw - 1.0),
            swStatus, "Sum of self-weight multipliers should normally equal 1.0 (avoid 0.0 or double-counted 2.0).",
            swStatus == CheckStatus.Warning ? $"Total self-weight multiplier = {totalSw:F2}; verify no duplicate gravity self-weight." : ""));

        // QA-05: Load cases & combinations present
        bool combosOk = snapshot.LoadCases.Count > 0 && snapshot.LoadCombos.Count > 0;
        checks.Add(new EngineeringCheckItem(
            "QA_LOADS", "Load Cases & Design Load Combinations", qaRef,
            snapshot.LoadCombos.Count, 1, "combos", combosOk ? 0.0 : 1.0,
            combosOk ? CheckStatus.Pass : CheckStatus.Warning,
            $"Patterns = {snapshot.LoadPatterns.Count}, Cases = {snapshot.LoadCases.Count}, Combos = {snapshot.LoadCombos.Count}"));

        // QA-06: Analysis execution status
        bool analyzed = snapshot.Summary.AnalyzedCaseCount > 0;
        checks.Add(new EngineeringCheckItem(
            "QA_ANALYSIS", "Analysis Results Availability", qaRef,
            snapshot.Summary.AnalyzedCaseCount, 1, "cases", analyzed ? 0.0 : 1.0,
            analyzed ? CheckStatus.Pass : CheckStatus.Warning,
            analyzed ? $"{snapshot.Summary.AnalyzedCaseCount} analyzed case(s) ready." : "No analyzed cases detected; run analysis before extracting forces/drifts."));

        var basis = new DesignBasis(jurisdiction, "OptiStruct Structural QA", "1.0", "SI (m, kN, MPa)",
            new[] { "Audits model geometry counts, materials, sections, self-weight integrity, load combinations, and analysis status." },
            new[] { "Does not replace finite-element mesh quality, support restraint, or equilibrium checks inside ETABS." });

        return new CalculationReport(
            "OptiStruct.Engineering.QA", "ETABS Structural Model QA Audit", basis, DateTimeOffset.UtcNow,
            new Dictionary<string, string>
            {
                ["Model"] = snapshot.Summary.Connection.ModelName,
                ["ETABS Version"] = snapshot.Summary.Connection.EtabsVersion,
                ["Present Units"] = snapshot.Summary.Connection.PresentUnits.ToString(),
                ["Model Locked"] = snapshot.Summary.Connection.IsModelLocked.ToString()
            },
            new Dictionary<string, string>
            {
                ["Stories / Grids"] = $"{snapshot.Stories.Count} / {snapshot.Grids.Count}",
                ["Joints / Frames / Areas"] = $"{snapshot.Summary.JointCount} / {snapshot.Summary.FrameCount} / {snapshot.Summary.AreaCount}",
                ["Total Self-Weight Multiplier"] = $"{totalSw:F2}",
                ["Analyzed Cases"] = $"{snapshot.Summary.AnalyzedCaseCount} / {snapshot.LoadCases.Count}"
            },
            checks, warnings);
    }
}
