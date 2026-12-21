using OptiStruct.Application.Commands;
using OptiStruct.Core.Models;

namespace OptiStruct.Application.Interfaces;

/// <summary>
/// Thread-safe, unit-normalized, audit-logged gateway to CSI ETABS.
/// Shared by OptiStruct.Desktop, OptiStruct.CsiPlugin, and OptiStruct.MCP.
/// </summary>
public interface IEtabsGateway : IDisposable
{
    bool IsConnected { get; }

    Task<EtabsConnectionInfo> ConnectAsync(ConnectEtabsCommand command, CancellationToken ct = default);
    Task<EtabsConnectionInfo> DisconnectAsync(string actor = "Application", CancellationToken ct = default);
    Task<EtabsConnectionInfo> GetConnectionStatusAsync(CancellationToken ct = default);
    Task<ModelSummary> GetModelSummaryAsync(CancellationToken ct = default);
    Task<ModelSnapshot> CaptureModelSnapshotAsync(CancellationToken ct = default);

    Task<IReadOnlyList<StoryDefinition>> GetStoriesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<GridSystemDefinition>> GetGridSystemsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<MaterialDefinition>> GetMaterialsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<FrameSectionDefinition>> GetFrameSectionsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<AreaSectionDefinition>> GetAreaSectionsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<JointNode>> GetJointsAsync(int maxCount = 500, CancellationToken ct = default);
    Task<IReadOnlyList<FrameMember>> GetFramesAsync(int maxCount = 500, CancellationToken ct = default);
    Task<IReadOnlyList<AreaPanel>> GetAreasAsync(int maxCount = 500, CancellationToken ct = default);

    Task<IReadOnlyList<LoadPatternDefinition>> GetLoadPatternsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<LoadCaseDefinition>> GetLoadCasesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<LoadComboDefinition>> GetLoadCombosAsync(CancellationToken ct = default);
    Task<(IReadOnlyList<JointLoadAssignment> JointLoads, IReadOnlyList<FrameDistributedLoadAssignment> FrameLoads, IReadOnlyList<AreaUniformLoadAssignment> AreaLoads)>
        GetLoadAssignmentsAsync(string? filterPattern = null, CancellationToken ct = default);

    // Analysis & Results (converted to canonical SI units!)
    Task<ModificationResult> RunAnalysisAsync(bool dryRun = false, string actor = "Application", CancellationToken ct = default);
    Task<IReadOnlyList<AnalysisCaseStatus>> GetAnalysisStatusAsync(CancellationToken ct = default);
    Task<IReadOnlyList<ModalModeResult>> GetModalResultsAsync(string modalCase = "MODAL", CancellationToken ct = default);
    Task<IReadOnlyList<JointDisplacementResult>> GetJointDisplacementsAsync(string name, string itemTypeElm = "Object", string? caseOrCombo = null, CancellationToken ct = default);
    Task<IReadOnlyList<StoryDriftResult>> GetStoryDriftsAsync(string? caseOrCombo = null, CancellationToken ct = default);
    Task<IReadOnlyList<JointReactionResult>> GetJointReactionsAsync(string name, string itemTypeElm = "Object", string? caseOrCombo = null, CancellationToken ct = default);
    Task<IReadOnlyList<BaseReactionResult>> GetBaseReactionsAsync(string? caseOrCombo = null, CancellationToken ct = default);
    Task<IReadOnlyList<FrameForceResult>> GetFrameForcesAsync(string name, string itemTypeElm = "Object", string? caseOrCombo = null, CancellationToken ct = default);
    Task<IReadOnlyList<ShellForceResult>> GetShellForcesAsync(string name, string itemTypeElm = "Object", string? caseOrCombo = null, CancellationToken ct = default);
    Task<IReadOnlyList<ShellStressResult>> GetShellStressesAsync(string name, string itemTypeElm = "Object", string? caseOrCombo = null, CancellationToken ct = default);

    // Controlled Modifications with Dry-Run Preview & Audit Trail
    Task<ModificationResult> CreateLoadPatternAsync(CreateLoadPatternCommand command, CancellationToken ct = default);
    Task<ModificationResult> AssignFrameLoadAsync(AssignFrameLoadCommand command, CancellationToken ct = default);
    Task<ModificationResult> AssignAreaLoadAsync(AssignAreaLoadCommand command, CancellationToken ct = default);
    Task<ModificationResult> AssignPointLoadAsync(AssignPointLoadCommand command, CancellationToken ct = default);
    Task<ModificationResult> CreateLoadComboAsync(CreateLoadComboCommand command, CancellationToken ct = default);
    Task<ModificationResult> ApplyStiffnessModifiersAsync(ApplyStiffnessModifiersCommand command, CancellationToken ct = default);
}
