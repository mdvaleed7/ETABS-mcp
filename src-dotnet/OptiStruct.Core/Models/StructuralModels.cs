using OptiStruct.Core.Units;

namespace OptiStruct.Core.Models;

public sealed record EtabsConnectionInfo(
    bool IsConnected,
    string HostMode,
    string EtabsVersion,
    int? MajorVersion,
    string ModelName,
    string ModelFilePath,
    EtabsUnitSystem PresentUnits,
    bool IsModelLocked,
    string? StatusMessage = null);

public sealed record ModelSummary(
    EtabsConnectionInfo Connection,
    int StoryCount,
    int GridSystemCount,
    int JointCount,
    int FrameCount,
    int AreaCount,
    int MaterialCount,
    int FrameSectionCount,
    int AreaSectionCount,
    int LoadPatternCount,
    int LoadCaseCount,
    int LoadComboCount,
    int AnalyzedCaseCount,
    IReadOnlyList<string> Warnings);

public sealed record StoryDefinition(
    string Name,
    double ElevationM,
    double HeightM,
    bool IsMasterStory,
    string SimilarToStory);

public sealed record GridSystemDefinition(
    string Name,
    string GridType,
    double OriginXM,
    double OriginYM,
    double RotationDeg,
    IReadOnlyList<string> XGridIds,
    IReadOnlyList<double> XOrdinatesM,
    IReadOnlyList<string> YGridIds,
    IReadOnlyList<double> YOrdinatesM);

public sealed record MaterialDefinition(
    string Name,
    string MaterialType,
    double? ElasticModulusMpa = null,
    double? PoissonRatio = null,
    double? UnitWeightKnPerM3 = null);

public sealed record FrameSectionDefinition(
    string Name,
    string MaterialName,
    string ShapeType,
    double? DepthMm = null,
    double? WidthMm = null,
    double? FlangeThicknessMm = null,
    double? WebThicknessMm = null);

public sealed record AreaSectionDefinition(
    string Name,
    string MaterialName,
    string Category,
    string ShellType,
    double? ThicknessMm = null);

public sealed record JointNode(
    string Name,
    double XM,
    double YM,
    double ZM,
    bool[]? Restraints6 = null);

public sealed record FrameMember(
    string Name,
    string PointI,
    string PointJ,
    string SectionName,
    string? StoryName = null);

public sealed record AreaPanel(
    string Name,
    IReadOnlyList<string> CornerPoints,
    string SectionName,
    string? StoryName = null);

public sealed record LoadPatternDefinition(
    string Name,
    string PatternType,
    double SelfWeightMultiplier);

public sealed record LoadCaseDefinition(
    string Name,
    string CaseType,
    string Status);

public sealed record LoadComboItem(
    string CaseOrComboName,
    string ItemType,
    double ScaleFactor);

public sealed record LoadComboDefinition(
    string Name,
    int ComboType,
    IReadOnlyList<LoadComboItem> Items);

public sealed record JointLoadAssignment(
    string JointName,
    string LoadPattern,
    string CoordinateSystem,
    double F1Kn, double F2Kn, double F3Kn,
    double M1KnM, double M2KnM, double M3KnM);

public sealed record FrameDistributedLoadAssignment(
    string FrameName,
    string LoadPattern,
    string CoordinateSystem,
    int Direction,
    double RelDist1, double RelDist2,
    double Val1KnPerM, double Val2KnPerM);

public sealed record AreaUniformLoadAssignment(
    string AreaName,
    string LoadPattern,
    string CoordinateSystem,
    int Direction,
    double ValueKpa);

public sealed record LoadAssignmentsResult(
    IReadOnlyList<JointLoadAssignment> JointLoads,
    IReadOnlyList<FrameDistributedLoadAssignment> FrameLoads,
    IReadOnlyList<AreaUniformLoadAssignment> AreaLoads,
    int TotalJoints,
    int TotalFrames,
    int TotalAreas,
    bool IsTruncated,
    IReadOnlyList<string> Warnings);

public sealed record AnalysisCaseStatus(
    string CaseName,
    int StatusCode,
    string StatusText);

public sealed record ModalModeResult(
    int ModeNumber,
    double PeriodSeconds,
    double FrequencyHz,
    double MassUx, double MassUy, double MassUz,
    double SumUx, double SumUy, double SumUz,
    double MassRz, double SumRz);

public sealed record JointDisplacementResult(
    string JointName,
    string LoadCase,
    string StepType,
    double StepNumber,
    double U1Mm, double U2Mm, double U3Mm,
    double R1Rad, double R2Rad, double R3Rad);

public sealed record StoryDriftResult(
    string StoryName,
    string LoadCase,
    string Direction,
    string StepType,
    double StepNumber,
    double DriftRatio,
    string PointLabel = "");

public sealed record JointReactionResult(
    string JointName,
    string LoadCase,
    double F1Kn, double F2Kn, double F3Kn,
    double M1KnM, double M2KnM, double M3KnM);

public sealed record BaseReactionResult(
    string LoadCase,
    string StepType,
    double StepNumber,
    double FxKn, double FyKn, double FzKn,
    double MxKnM, double MyKnM, double MzKnM);

public sealed record FrameForceResult(
    string FrameName,
    double StationM,
    string LoadCase,
    double PKn, double V2Kn, double V3Kn,
    double TKnM, double M2KnM, double M3KnM);

public sealed record ShellForceResult(
    string AreaName,
    string ElementName,
    string PointName,
    string LoadCase,
    double F11KnPerM, double F22KnPerM, double F12KnPerM,
    double M11KnMPerM, double M22KnMPerM, double M12KnMPerM,
    double V13KnPerM, double V23KnPerM);

public sealed record ShellStressResult(
    string AreaName,
    string ElementName,
    string PointName,
    string LoadCase,
    double S11TopMpa, double S22TopMpa, double S12TopMpa,
    double S11BotMpa, double S22BotMpa, double S12BotMpa,
    double S13AvgMpa, double S23AvgMpa);

public sealed record ModelSnapshot(
    ModelSummary Summary,
    IReadOnlyList<StoryDefinition> Stories,
    IReadOnlyList<GridSystemDefinition> Grids,
    IReadOnlyList<MaterialDefinition> Materials,
    IReadOnlyList<FrameSectionDefinition> FrameSections,
    IReadOnlyList<AreaSectionDefinition> AreaSections,
    IReadOnlyList<LoadPatternDefinition> LoadPatterns,
    IReadOnlyList<LoadCaseDefinition> LoadCases,
    IReadOnlyList<LoadComboDefinition> LoadCombos);
