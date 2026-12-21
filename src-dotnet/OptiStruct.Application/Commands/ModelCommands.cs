namespace OptiStruct.Application.Commands;

public sealed record ConnectEtabsCommand(
    bool AttachToExisting = true,
    bool LaunchIfNeeded = false,
    string? PreferredVersion = null,
    string? ProgramPath = null,
    string Actor = "Application");

public sealed record CreateLoadPatternCommand(
    string Name,
    string PatternType,
    double SelfWeightMultiplier = 0.0,
    bool DryRun = false,
    string Actor = "Application");

public sealed record AssignFrameLoadCommand(
    string FrameOrGroupName,
    string LoadPattern,
    double W1KnPerM,
    double W2KnPerM,
    int Direction = 10,
    double RelDist1 = 0.0,
    double RelDist2 = 1.0,
    bool Replace = true,
    string ItemType = "Object",
    bool DryRun = false,
    string Actor = "Application");

public sealed record AssignAreaLoadCommand(
    string AreaOrGroupName,
    string LoadPattern,
    double ValueKpa,
    int Direction = 10,
    bool Replace = true,
    string ItemType = "Object",
    bool DryRun = false,
    string Actor = "Application");

public sealed record AssignPointLoadCommand(
    string JointOrGroupName,
    string LoadPattern,
    double F1Kn, double F2Kn, double F3Kn,
    double M1KnM = 0.0, double M2KnM = 0.0, double M3KnM = 0.0,
    bool Replace = true,
    string ItemType = "Object",
    bool DryRun = false,
    string Actor = "Application");

public sealed record CreateLoadComboCommand(
    string Name,
    int ComboType,
    IReadOnlyList<(string CaseName, double ScaleFactor)> Terms,
    bool DryRun = false,
    string Actor = "Application");

public sealed record ApplyStiffnessModifiersCommand(
    string MemberKind, // "Frame" or "Area"
    IReadOnlyList<string> TargetNames,
    double[] Modifiers,
    bool DryRun = false,
    string Actor = "Application");

public sealed record ModificationResult(
    bool Succeeded,
    bool DryRun,
    bool AppliedToModel,
    string Operation,
    string Units,
    string Summary,
    IReadOnlyList<string> PlannedOrAppliedActions,
    string AuditEntryId,
    int? ApiReturnCode = null);
