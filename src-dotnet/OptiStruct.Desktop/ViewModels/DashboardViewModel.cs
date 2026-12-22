using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using OptiStruct.Application.Audit;
using OptiStruct.Application.Commands;
using OptiStruct.Application.Services;
using OptiStruct.Core.CodeBasis;
using OptiStruct.Core.Models;
using OptiStruct.Core.Results;
using OptiStruct.Desktop.Infrastructure;
using OptiStruct.Engineering.Foundation;
using OptiStruct.Engineering.Rcc;
using OptiStruct.Engineering.Seismic;
using OptiStruct.Engineering.Steel;

namespace OptiStruct.Desktop.ViewModels;

public sealed record NavigationModuleItem(int Index, string Key, string Title, string Category, string Subtitle);

/// <summary>
/// Strict MVVM ViewModel for the OptiStruct ETABS WPF Dashboard.
/// Maintains isolated per-tab check collections, decoupled input bindings, command CanExecute gating,
/// and delegates all ETABS gateway calls and engineering calculations to OptiStructWorkspaceService.
/// </summary>
public sealed class DashboardViewModel : ObservableObject
{
    private readonly OptiStructWorkspaceService _workspace;

    public ObservableCollection<NavigationModuleItem> Modules { get; } = new()
    {
        new(0,  "ModelInfo",    "Model Information",          "Model",       "Connection status, stories, grids & inventory"),
        new(1,  "ModelQa",      "Model QA and Validation",    "Model",       "Pre-flight structural integrity & self-weight audit"),
        new(2,  "MatSec",       "Materials and Sections",     "Properties",  "Extracted SI materials, frame & area sections"),
        new(3,  "LoadPatterns", "Load Patterns",              "Loading",     "Inspect & create validated load patterns (with dry-run)"),
        new(4,  "LoadCombos",   "Load Cases & Combinations",  "Loading",     "Analysis cases, run status & combinations"),
        new(5,  "LoadAssign",   "Load Assignments",           "Loading",     "Assigned loads & dry-run area/frame load tools"),
        new(6,  "Seismic",      "Seismic Analysis",           "Lateral",     "IS 1893 / ASCE 7 / EC8 periods, drifts & scaling"),
        new(7,  "Modal",        "Modal Analysis",             "Lateral",     "Eigen periods, frequencies & mass participation"),
        new(8,  "RespSpec",     "Response Spectrum",          "Lateral",     "IS 1893 Table 3 damping & RSA scale factor audit"),
        new(9,  "Results",      "Structural Results",         "Results",     "Base reactions, story drifts & frame/shell results"),
        new(10, "RccDesign",    "RCC Design",                 "Design",      "Independent beam, column & punching checks (IS/ACI/EC2)"),
        new(11, "SteelDesign",  "Steel Design",               "Design",      "Independent I-section checks (IS 800 / AISC 360 / EC3)"),
        new(12, "FndDesign",    "Foundation Design",          "Design",      "Isolated/Combined/Strip/Raft bearing, punching & flexure"),
        new(13, "Reports",      "Reports and Audit Trail",    "Governance",  "Structured calculation reports & full write audit log"),
        new(14, "McpConfig",    "MCP Status & Configuration", "AI / Codex",  "Standalone optistruct-etabs-mcp setup for Codex/Claude/Gemini")
    };

    // Main Dashboard telemetry
    private NavigationModuleItem _selectedModule;
    private bool _isConnected;
    private string _connectionStatus = "Disconnected";
    private string _etabsVersion = "—";
    private string _activeModelName = "(No model connected)";
    private string _activeModelPath = "";
    private string _presentUnits = "—";
    private bool _hasCurrentSnapshot;
    private bool _modelLocked;
    private int _snapshotEpoch;
    private string _analysisStatusSummary = "Not queried";
    private string _validationStatusSummary = "Not run";
    private int _storyCount, _gridCount, _jointCount, _frameCount, _areaCount;
    private string _statusMessage = "Ready. Connect to a running CSI ETABS session or run offline engineering design modules.";
    private bool _dryRunWrites = true;
    private DesignJurisdiction _selectedJurisdiction = DesignJurisdiction.IS_BIS;

    // Live model collections
    public ObservableCollection<StoryDefinition> Stories { get; } = new();
    public ObservableCollection<GridSystemDefinition> Grids { get; } = new();
    public ObservableCollection<MaterialDefinition> Materials { get; } = new();
    public ObservableCollection<FrameSectionDefinition> FrameSections { get; } = new();
    public ObservableCollection<AreaSectionDefinition> AreaSections { get; } = new();
    public ObservableCollection<LoadPatternDefinition> LoadPatterns { get; } = new();
    public ObservableCollection<LoadCaseDefinition> LoadCases { get; } = new();
    public ObservableCollection<LoadComboDefinition> LoadCombos { get; } = new();
    public ObservableCollection<ModalModeResult> ModalModes { get; } = new();
    public ObservableCollection<StoryDriftResult> StoryDrifts { get; } = new();
    public ObservableCollection<BaseReactionResult> BaseReactions { get; } = new();
    public ObservableCollection<AuditEntry> AuditEntries { get; } = new();

    // Isolated per-module verification collections (no stale cross-tab results!)
    public ObservableCollection<EngineeringCheckItem> QaChecks { get; } = new();
    public ObservableCollection<EngineeringCheckItem> SeismicChecks { get; } = new();
    public ObservableCollection<EngineeringCheckItem> RccChecks { get; } = new();
    public ObservableCollection<EngineeringCheckItem> SteelChecks { get; } = new();
    public ObservableCollection<EngineeringCheckItem> FoundationChecks { get; } = new();

    // Decoupled Load Pattern / Assignment creation inputs
    private string _newPatternName = "SDL_OPT";
    private string _newPatternType = "SuperDead";
    private string _newPatternSelfWeight = "0.0";
    private string _assignPatternName = "SDL_OPT";
    private string _assignTargetArea = "ALL_SLABS";
    private string _assignAreaValueKpa = "-1.5";
    private string _rsaZone = "III";
    private string _rsaImportance = "1.2";
    private string _rsaR = "5.0";
    private string _rsaDampingPct = "5.0";
    private string _rsaOutput = "Click 'Compute RSA Scale Factor' to evaluate IS 1893:2016 Z*I*g/(2R) with exact Table 3 damping.";

    // Independent RCC inputs
    private string _rccB = "300", _rccD = "550", _rccCover = "40", _rccSpan = "6.0", _rccFck = "30", _rccFy = "500", _rccMu = "180", _rccVu = "140";
    private BeamSupportCondition _rccSupport = BeamSupportCondition.SimplySupported;

    // Independent Steel inputs
    private string _steelD = "450", _steelBf = "200", _steelTf = "14", _steelTw = "8", _steelKlx = "6.0", _steelKly = "3.0", _steelFy = "345", _steelE = "200000", _steelT = "0", _steelP = "400", _steelV = "120", _steelMx = "210", _steelMy = "0";

    // Independent Foundation inputs
    private string _fndL = "2.6", _fndB = "2.6", _fndH = "550", _fndCover = "75", _fndCol = "0.45", _fndFck = "30", _fndFy = "500", _fndSbc = "200", _fndPserv = "950", _fndMxServ = "0", _fndMyServ = "0", _fndPult = "1425", _fndMxUlt = "0", _fndMyUlt = "0", _fndKs = "25000";

    private string _activeReportMarkdown = "# OptiStruct ETABS\n\nSelect any engineering module or run Model QA to view a traceable Markdown report here.";

    private readonly AsyncRelayCommand _disconnectCmd;
    private readonly AsyncRelayCommand _refreshCmd;
    private readonly AsyncRelayCommand _qaCmd;
    private readonly AsyncRelayCommand _createPatCmd;
    private readonly AsyncRelayCommand _assignAreaCmd;
    private readonly AsyncRelayCommand _extractResultsCmd;
    private readonly AsyncRelayCommand _seismicCmd;

    public DashboardViewModel(OptiStructWorkspaceService workspace)
    {
        _workspace = workspace;
        _selectedModule = Modules[0];

        ConnectCommand = new AsyncRelayCommand(ConnectAsync, onError: HandleModelReadError);
        _disconnectCmd = new AsyncRelayCommand(DisconnectAsync, () => IsConnected, HandleModelReadError);
        _refreshCmd = new AsyncRelayCommand(RefreshAllModelDataAsync, () => IsConnected, HandleModelReadError);
        _qaCmd = new AsyncRelayCommand(RunModelQaAsync, () => HasCurrentSnapshot, HandleModelReadError);
        _createPatCmd = new AsyncRelayCommand(CreateLoadPatternAsync, CanAttemptModelWrite, HandleError);
        _assignAreaCmd = new AsyncRelayCommand(AssignAreaLoadAsync, CanAttemptModelWrite, HandleError);
        _extractResultsCmd = new AsyncRelayCommand(ExtractModalAndResultsAsync, () => HasCurrentSnapshot, HandleModelReadError);

        DisconnectCommand = _disconnectCmd;
        RefreshModelCommand = _refreshCmd;
        RunModelQaCommand = _qaCmd;
        CreateLoadPatternCommand = _createPatCmd;
        AssignAreaLoadCommand = _assignAreaCmd;
        ExtractResultsCommand = _extractResultsCmd;

        _seismicCmd = new AsyncRelayCommand(RunSeismicCheckAsync, () => HasCurrentSnapshot && Stories.Count > 0 && ModalModes.Count > 0 && StoryDrifts.Count > 0, HandleError);
        RunSeismicCheckCommand = _seismicCmd;
        ComputeRsaCommand = new SyncRelayCommand(ComputeRsaScale, onError: HandleError);
        RunRccBeamCommand = new SyncRelayCommand(RunRccBeamDesign, onError: HandleError);
        RunSteelCheckCommand = new SyncRelayCommand(RunSteelCheck, onError: HandleError);
        RunFootingCheckCommand = new SyncRelayCommand(RunFoundationCheck, onError: HandleError);
        RefreshAuditCommand = new SyncRelayCommand(RefreshAuditLog, onError: HandleError);

        _isConnected = _workspace.Gateway.IsConnected;
        RefreshAuditLog();
    }

    public ICommand ConnectCommand { get; }
    public ICommand DisconnectCommand { get; }
    public ICommand RefreshModelCommand { get; }
    public ICommand RunModelQaCommand { get; }
    public ICommand CreateLoadPatternCommand { get; }
    public ICommand AssignAreaLoadCommand { get; }
    public ICommand ExtractResultsCommand { get; }
    public ICommand RunSeismicCheckCommand { get; }
    public ICommand ComputeRsaCommand { get; }
    public ICommand RunRccBeamCommand { get; }
    public ICommand RunSteelCheckCommand { get; }
    public ICommand RunFootingCheckCommand { get; }
    public ICommand RefreshAuditCommand { get; }

    public IReadOnlyList<DesignJurisdiction> Jurisdictions { get; } = Enum.GetValues<DesignJurisdiction>();
    public IReadOnlyList<BeamSupportCondition> BeamSupports { get; } = Enum.GetValues<BeamSupportCondition>();

    public NavigationModuleItem SelectedModule
    {
        get => _selectedModule;
        set { if (SetProperty(ref _selectedModule, value)) RaisePropertyChanged(nameof(SelectedModuleIndex)); }
    }

    public int SelectedModuleIndex
    {
        get => _selectedModule.Index;
        set { if (value >= 0 && value < Modules.Count) SelectedModule = Modules[value]; }
    }

    public bool IsConnected
    {
        get => _isConnected;
        set
        {
            if (SetProperty(ref _isConnected, value))
            {
                _disconnectCmd.RaiseCanExecuteChanged();
                _refreshCmd.RaiseCanExecuteChanged();
                _qaCmd.RaiseCanExecuteChanged();
                _createPatCmd.RaiseCanExecuteChanged();
                _assignAreaCmd.RaiseCanExecuteChanged();
                _extractResultsCmd.RaiseCanExecuteChanged();
            }
        }
    }

    public string ConnectionStatus { get => _connectionStatus; set => SetProperty(ref _connectionStatus, value); }
    public string EtabsVersion { get => _etabsVersion; set => SetProperty(ref _etabsVersion, value); }
    public string ActiveModelName { get => _activeModelName; set => SetProperty(ref _activeModelName, value); }
    public string ActiveModelPath { get => _activeModelPath; set => SetProperty(ref _activeModelPath, value); }
    public string PresentUnits { get => _presentUnits; set => SetProperty(ref _presentUnits, value); }
    public string AnalysisStatusSummary { get => _analysisStatusSummary; set => SetProperty(ref _analysisStatusSummary, value); }
    public string ValidationStatusSummary { get => _validationStatusSummary; set => SetProperty(ref _validationStatusSummary, value); }
    public int StoryCount { get => _storyCount; set => SetProperty(ref _storyCount, value); }
    public int GridCount { get => _gridCount; set => SetProperty(ref _gridCount, value); }
    public int JointCount { get => _jointCount; set => SetProperty(ref _jointCount, value); }
    public int FrameCount { get => _frameCount; set => SetProperty(ref _frameCount, value); }
    public int AreaCount { get => _areaCount; set => SetProperty(ref _areaCount, value); }
    public string InventoryText => HasCurrentSnapshot ? $"{StoryCount} St | {GridCount} Gr" : "Unavailable";
    public string InventoryDetails => HasCurrentSnapshot ? $"{JointCount} J | {FrameCount} F | {AreaCount} A" : "No verified counts";
    public string StatusMessage { get => _statusMessage; set => SetProperty(ref _statusMessage, value); }
    public bool DryRunWrites
    {
        get => _dryRunWrites;
        set { if (SetProperty(ref _dryRunWrites, value)) NotifyModelCommands(); }
    }

    public bool HasCurrentSnapshot
    {
        get => _hasCurrentSnapshot;
        private set { if (SetProperty(ref _hasCurrentSnapshot, value)) { NotifyModelCommands(); RaisePropertyChanged(nameof(InventoryText)); RaisePropertyChanged(nameof(InventoryDetails)); } }
    }

    public bool CanEnableLiveWrites => HasCurrentSnapshot && !_modelLocked && !string.IsNullOrWhiteSpace(ActiveModelPath);
    private bool CanAttemptModelWrite() => HasCurrentSnapshot && (DryRunWrites || CanEnableLiveWrites);

    private void NotifyModelCommands()
    {
        RaisePropertyChanged(nameof(CanEnableLiveWrites));
        _qaCmd.RaiseCanExecuteChanged();
        _extractResultsCmd.RaiseCanExecuteChanged();
        _seismicCmd.RaiseCanExecuteChanged();
        _createPatCmd.RaiseCanExecuteChanged();
        _assignAreaCmd.RaiseCanExecuteChanged();
    }
    public DesignJurisdiction SelectedJurisdiction { get => _selectedJurisdiction; set => SetProperty(ref _selectedJurisdiction, value); }

    public string NewPatternName { get => _newPatternName; set => SetProperty(ref _newPatternName, value); }
    public string NewPatternType { get => _newPatternType; set => SetProperty(ref _newPatternType, value); }
    public string NewPatternSelfWeight { get => _newPatternSelfWeight; set => SetProperty(ref _newPatternSelfWeight, value); }
    public string AssignPatternName { get => _assignPatternName; set => SetProperty(ref _assignPatternName, value); }
    public string AssignTargetArea { get => _assignTargetArea; set => SetProperty(ref _assignTargetArea, value); }
    public string AssignAreaValueKpa { get => _assignAreaValueKpa; set => SetProperty(ref _assignAreaValueKpa, value); }
    public string RsaZone { get => _rsaZone; set => SetProperty(ref _rsaZone, value); }
    public string RsaImportance { get => _rsaImportance; set => SetProperty(ref _rsaImportance, value); }
    public string RsaR { get => _rsaR; set => SetProperty(ref _rsaR, value); }
    public string RsaDampingPct { get => _rsaDampingPct; set => SetProperty(ref _rsaDampingPct, value); }
    public string RsaOutput { get => _rsaOutput; set => SetProperty(ref _rsaOutput, value); }

    public string RccB { get => _rccB; set => SetProperty(ref _rccB, value); }
    public string RccD { get => _rccD; set => SetProperty(ref _rccD, value); }
    public string RccCover { get => _rccCover; set => SetProperty(ref _rccCover, value); }
    public string RccSpan { get => _rccSpan; set => SetProperty(ref _rccSpan, value); }
    public string RccFck { get => _rccFck; set => SetProperty(ref _rccFck, value); }
    public string RccFy { get => _rccFy; set => SetProperty(ref _rccFy, value); }
    public string RccMu { get => _rccMu; set => SetProperty(ref _rccMu, value); }
    public string RccVu { get => _rccVu; set => SetProperty(ref _rccVu, value); }
    public BeamSupportCondition RccSupport { get => _rccSupport; set => SetProperty(ref _rccSupport, value); }

    public string SteelD { get => _steelD; set => SetProperty(ref _steelD, value); }
    public string SteelBf { get => _steelBf; set => SetProperty(ref _steelBf, value); }
    public string SteelTf { get => _steelTf; set => SetProperty(ref _steelTf, value); }
    public string SteelTw { get => _steelTw; set => SetProperty(ref _steelTw, value); }
    public string SteelKlx { get => _steelKlx; set => SetProperty(ref _steelKlx, value); }
    public string SteelKly { get => _steelKly; set => SetProperty(ref _steelKly, value); }
    public string SteelFy { get => _steelFy; set => SetProperty(ref _steelFy, value); }
    public string SteelE { get => _steelE; set => SetProperty(ref _steelE, value); }
    public string SteelT { get => _steelT; set => SetProperty(ref _steelT, value); }
    public string SteelP { get => _steelP; set => SetProperty(ref _steelP, value); }
    public string SteelV { get => _steelV; set => SetProperty(ref _steelV, value); }
    public string SteelMx { get => _steelMx; set => SetProperty(ref _steelMx, value); }
    public string SteelMy { get => _steelMy; set => SetProperty(ref _steelMy, value); }

    public string FndL { get => _fndL; set => SetProperty(ref _fndL, value); }
    public string FndB { get => _fndB; set => SetProperty(ref _fndB, value); }
    public string FndH { get => _fndH; set => SetProperty(ref _fndH, value); }
    public string FndCover { get => _fndCover; set => SetProperty(ref _fndCover, value); }
    public string FndCol { get => _fndCol; set => SetProperty(ref _fndCol, value); }
    public string FndFck { get => _fndFck; set => SetProperty(ref _fndFck, value); }
    public string FndFy { get => _fndFy; set => SetProperty(ref _fndFy, value); }
    public string FndSbc { get => _fndSbc; set => SetProperty(ref _fndSbc, value); }
    public string FndPserv { get => _fndPserv; set => SetProperty(ref _fndPserv, value); }
    public string FndMxServ { get => _fndMxServ; set => SetProperty(ref _fndMxServ, value); }
    public string FndMyServ { get => _fndMyServ; set => SetProperty(ref _fndMyServ, value); }
    public string FndPult { get => _fndPult; set => SetProperty(ref _fndPult, value); }
    public string FndMxUlt { get => _fndMxUlt; set => SetProperty(ref _fndMxUlt, value); }
    public string FndMyUlt { get => _fndMyUlt; set => SetProperty(ref _fndMyUlt, value); }
    public string FndKs { get => _fndKs; set => SetProperty(ref _fndKs, value); }

    public string ActiveReportMarkdown { get => _activeReportMarkdown; set => SetProperty(ref _activeReportMarkdown, value); }

    public string McpConfigSnippet
    {
        get
        {
            string localExe = Path.Combine(AppContext.BaseDirectory, "optistruct-etabs-mcp.exe");
            string cmdPath = File.Exists(localExe) ? localExe.Replace("\\", "\\\\") : "C:\\\\Path\\\\To\\\\optistruct-etabs-mcp.exe";
            string status = File.Exists(localExe) ? "Detected beside Desktop app" : "Not found beside app — publish OptiStruct.MCP first";
            return $$"""
                // Status: {{status}}
                {
                  "mcpServers": {
                    "optistruct-etabs": {
                      "command": "{{cmdPath}}",
                      "args": ["--stdio"]
                    }
                  }
                }
                """;
        }
    }

    public async Task InitializeIfConnectedAsync()
    {
        if (!_workspace.Gateway.IsConnected) return;
        try { await RefreshAllModelDataAsync().ConfigureAwait(true); }
        catch (Exception ex) { HandleModelReadError(ex); }
    }

    private async Task ConnectAsync()
    {
        InvalidateModelData();
        StatusMessage = "Connecting to CSI ETABS. Confirm the full attached model path after connection.";
        var info = await _workspace.Gateway.ConnectAsync(new ConnectEtabsCommand(AttachToExisting: true, LaunchIfNeeded: false, Actor: "Desktop")).ConfigureAwait(true);
        ApplyConnectionInfo(info);
        if (info.IsConnected) await RefreshAllModelDataAsync().ConfigureAwait(true);
        RefreshAuditLog();
    }

    private async Task DisconnectAsync()
    {
        InvalidateModelData();
        var info = await _workspace.Gateway.DisconnectAsync("Desktop").ConfigureAwait(true);
        ApplyConnectionInfo(info);
        StatusMessage = info.StatusMessage ?? "Disconnected.";
        RefreshAuditLog();
    }

    private async Task RefreshAllModelDataAsync()
    {
        InvalidateModelData();
        int epoch = _snapshotEpoch;
        StatusMessage = "Refreshing ETABS model data…";
        var snap = await _workspace.Gateway.CaptureModelSnapshotAsync().ConfigureAwait(true);
        if (epoch != _snapshotEpoch) return;
        ApplyConnectionInfo(snap.Summary.Connection);
        if (!snap.Summary.Connection.IsConnected)
            throw new InvalidOperationException("ETABS model is not connected.");
        if (snap.Summary.Warnings.Count != 0)
        {
            // The legacy gateway records warnings alongside fallback values. Do not
            // display those fallback zeros or present a partial snapshot as current.
            StatusMessage = $"Model snapshot unavailable ({snap.Summary.Warnings.Count} read warning(s)). Live writes disabled. {string.Join(" | ", snap.Summary.Warnings.Take(3))}";
            RefreshAuditLog();
            return;
        }
        StoryCount = snap.Summary.StoryCount;
        GridCount = snap.Summary.GridSystemCount;
        JointCount = snap.Summary.JointCount;
        FrameCount = snap.Summary.FrameCount;
        AreaCount = snap.Summary.AreaCount;
        AnalysisStatusSummary = $"{snap.Summary.AnalyzedCaseCount} / {snap.Summary.LoadCaseCount} cases analyzed";

        Replace(Stories, snap.Stories);
        Replace(Grids, snap.Grids);
        Replace(Materials, snap.Materials);
        Replace(FrameSections, snap.FrameSections);
        Replace(AreaSections, snap.AreaSections);
        Replace(LoadPatterns, snap.LoadPatterns);
        Replace(LoadCases, snap.LoadCases);
        Replace(LoadCombos, snap.LoadCombos);

        HasCurrentSnapshot = true;
        StatusMessage = $"Model refreshed: {snap.Summary.Connection.ModelName} ({StoryCount} stories, {FrameCount} frames, {AreaCount} areas).";
        RefreshAuditLog();
    }

    private async Task RunModelQaAsync()
    {
        int epoch = _snapshotEpoch;
        var report = await _workspace.RunModelQaAsync(SelectedJurisdiction, "Desktop").ConfigureAwait(true);
        if (epoch != _snapshotEpoch) return;
        Replace(QaChecks, report.Checks);
        ActiveReportMarkdown = OptiStructWorkspaceService.FormatCalculationReportMarkdown(report);
        ValidationStatusSummary = $"{report.OverallStatus} ({report.Checks.Count(c => c.Status == CheckStatus.Pass)}/{report.Checks.Count} pass)";
        StatusMessage = $"Model QA completed: {ValidationStatusSummary}.";
        RefreshAuditLog();
    }

    private async Task CreateLoadPatternAsync()
    {
        double sw = ParseDouble(NewPatternSelfWeight, "Self Weight");
        bool dryRun = DryRunWrites;
        await VerifyWriteTargetAsync(dryRun).ConfigureAwait(true);
        var res = await _workspace.Gateway.CreateLoadPatternAsync(new CreateLoadPatternCommand(
            NewPatternName, NewPatternType, sw, DryRun: dryRun, Actor: "Desktop")).ConfigureAwait(true);
        await PresentModificationStatusAsync(res).ConfigureAwait(true);
        ActiveReportMarkdown = $"# Load Pattern Operation ({res.AuditEntryId})\n\n- **DryRun:** {res.DryRun}\n- **Summary:** {res.Summary}\n\n" +
                               string.Join("\n", res.PlannedOrAppliedActions.Select(a => $"- `{a}`"));
        RefreshAuditLog();
    }

    private async Task AssignAreaLoadAsync()
    {
        double val = ParseDouble(AssignAreaValueKpa, "Area Load (kPa)");
        bool dryRun = DryRunWrites;
        await VerifyWriteTargetAsync(dryRun).ConfigureAwait(true);
        var res = await _workspace.Gateway.AssignAreaLoadAsync(new AssignAreaLoadCommand(
            AssignTargetArea, AssignPatternName, val, DryRun: dryRun, Actor: "Desktop")).ConfigureAwait(true);
        await PresentModificationStatusAsync(res).ConfigureAwait(true);
        ActiveReportMarkdown = $"# Area Load Assignment ({res.AuditEntryId})\n\n- **Units:** {res.Units}\n- **DryRun:** {res.DryRun}\n\n" +
                               string.Join("\n", res.PlannedOrAppliedActions.Select(a => $"- `{a}`"));
        RefreshAuditLog();
    }

    private async Task ExtractModalAndResultsAsync()
    {
        int epoch = _snapshotEpoch;
        var modes = await _workspace.Gateway.GetModalResultsAsync("MODAL").ConfigureAwait(true);
        var drifts = await _workspace.Gateway.GetStoryDriftsAsync().ConfigureAwait(true);
        var reactions = await _workspace.Gateway.GetBaseReactionsAsync().ConfigureAwait(true);
        if (epoch != _snapshotEpoch) return;
        Replace(ModalModes, modes);
        Replace(StoryDrifts, drifts);
        Replace(BaseReactions, reactions);
        _seismicCmd.RaiseCanExecuteChanged();
        StatusMessage = $"Extracted {modes.Count} modes, {drifts.Count} drift rows, and {reactions.Count} base reaction rows (SI).";
        RefreshAuditLog();
    }

    private async Task RunSeismicCheckAsync()
    {
        double h = Stories.Sum(s => s.HeightM);
        if (!double.IsFinite(h) || h <= 0) throw new InvalidOperationException("Valid model story heights are required.");
        var report = _workspace.SeismicEngine.EvaluateSeismicPerformance(new SeismicCheckInput(
            SelectedJurisdiction, h, 20.0, 20.0, "RC_MRF", ModalModes.ToList(), StoryDrifts.ToList()));
        Replace(SeismicChecks, report.Checks);
        ActiveReportMarkdown = OptiStructWorkspaceService.FormatCalculationReportMarkdown(report);
        StatusMessage = $"Seismic audit ({SelectedJurisdiction}): {report.OverallStatus}.";
        await Task.CompletedTask;
    }

    private void ComputeRsaScale()
    {
        double z = RsaZone.Trim().ToUpperInvariant() switch { "II" => 0.10, "III" => 0.16, "IV" => 0.24, "V" => 0.36, _ => 0.16 };
        double imp = ParseDouble(RsaImportance, "Importance I");
        double r = ParseDouble(RsaR, "Response Reduction R");
        double damp = ParseDouble(RsaDampingPct, "Damping %");
        double df = SeismicDesignEngine.Is1893DampingFactor(damp);
        double sf = (z * imp * 9.80665 / (2.0 * r)) * df;
        RsaOutput = $"IS 1893:2016 Zone {RsaZone}: Z={z:F2}, I={imp:F2}, R={r:F2}, Damping={damp:F1}% (Table 3 factor={df:F3}) -> Scale Factor = {sf:F4} m/s² (kN-m-C)";
        StatusMessage = RsaOutput;
    }

    private void RunRccBeamDesign()
    {
        var report = _workspace.RccEngine.DesignBeam(new RccBeamInput(
            SelectedJurisdiction,
            ParseDouble(RccB, "Width b"), ParseDouble(RccD, "Depth D"), ParseDouble(RccCover, "Cover"),
            ParseDouble(RccSpan, "Span"), ParseDouble(RccFck, "fck/f'c"), ParseDouble(RccFy, "fy"),
            ParseDouble(RccMu, "Mu"), ParseDouble(RccVu, "Vu"), RccSupport));
        Replace(RccChecks, report.Checks);
        ActiveReportMarkdown = OptiStructWorkspaceService.FormatCalculationReportMarkdown(report);
        StatusMessage = $"RCC Beam Check ({SelectedJurisdiction}): {report.OverallStatus} (Max D/C = {report.MaxUtilization:F3}).";
    }

    private void RunSteelCheck()
    {
        var report = _workspace.SteelEngine.CheckISectionMember(new SteelMemberInput(
            SelectedJurisdiction,
            ParseDouble(SteelD, "Depth"), ParseDouble(SteelBf, "Flange Width"), ParseDouble(SteelTf, "Flange Thk"), ParseDouble(SteelTw, "Web Thk"),
            ParseDouble(SteelKlx, "KLx"), ParseDouble(SteelKly, "KLy"), ParseDouble(SteelFy, "Fy"), ParseDouble(SteelE, "Modulus E"),
            ParseDouble(SteelT, "Tension"), ParseDouble(SteelP, "Compression"), ParseDouble(SteelV, "Shear"),
            ParseDouble(SteelMx, "Moment Mx"), ParseDouble(SteelMy, "Moment My")));
        Replace(SteelChecks, report.Checks);
        ActiveReportMarkdown = OptiStructWorkspaceService.FormatCalculationReportMarkdown(report);
        StatusMessage = $"Steel Member Check ({SelectedJurisdiction}): {report.OverallStatus} (Max D/C = {report.MaxUtilization:F3}).";
    }

    private void RunFoundationCheck()
    {
        double? ks = double.TryParse(FndKs, NumberStyles.Float, CultureInfo.InvariantCulture, out double kVal) && kVal > 0 ? kVal : null;
        double col = ParseDouble(FndCol, "Column Width");
        var report = _workspace.FoundationEngine.DesignFooting(new FootingDesignInput(
            SelectedJurisdiction, FootingType.Isolated,
            ParseDouble(FndL, "Length L"), ParseDouble(FndB, "Width B"), ParseDouble(FndH, "Thickness H"),
            ParseDouble(FndCover, "Effective Cover"), col, col,
            ParseDouble(FndFck, "Concrete fck/f'c"), ParseDouble(FndFy, "Steel fy"),
            ParseDouble(FndSbc, "Allowable Bearing"),
            ParseDouble(FndPserv, "Service P"), ParseDouble(FndMxServ, "Service Mx"), ParseDouble(FndMyServ, "Service My"),
            ParseDouble(FndPult, "Factored P"), ParseDouble(FndMxUlt, "Factored Mx"), ParseDouble(FndMyUlt, "Factored My"), ks));
        Replace(FoundationChecks, report.Checks);
        ActiveReportMarkdown = OptiStructWorkspaceService.FormatCalculationReportMarkdown(report);
        StatusMessage = $"Foundation Check ({SelectedJurisdiction}): {report.OverallStatus} (Max D/C = {report.MaxUtilization:F3}).";
    }

    private void ApplyConnectionInfo(EtabsConnectionInfo info)
    {
        IsConnected = info.IsConnected;
        ConnectionStatus = info.IsConnected ? $"Connected ({info.HostMode})" : "Disconnected";
        EtabsVersion = info.IsConnected ? info.EtabsVersion : "—";
        ActiveModelName = info.IsConnected ? info.ModelName : "(No model connected)";
        ActiveModelPath = info.ModelFilePath;
        PresentUnits = info.IsConnected ? info.PresentUnits.ToString() : "—";
        _modelLocked = !info.IsConnected || info.IsModelLocked;
        if (!string.IsNullOrWhiteSpace(info.StatusMessage)) StatusMessage = info.StatusMessage;
    }

    private async Task VerifyWriteTargetAsync(bool dryRun)
    {
        if (!HasCurrentSnapshot) throw new InvalidOperationException("Refresh the current model before a load operation.");
        int epoch = _snapshotEpoch;
        string displayedPath = ActiveModelPath;
        EtabsConnectionInfo live;
        try { live = await _workspace.Gateway.GetConnectionStatusAsync().ConfigureAwait(true); }
        catch (Exception ex) { HandleModelReadError(ex); throw; }
        if (epoch != _snapshotEpoch || !live.IsConnected ||
            !string.Equals(live.ModelFilePath, displayedPath, StringComparison.OrdinalIgnoreCase))
        {
            InvalidateModelData();
            throw new InvalidOperationException("The ETABS target changed or disconnected. Refresh before retrying.");
        }
        if (!dryRun && (live.IsModelLocked || string.IsNullOrWhiteSpace(displayedPath)))
        {
            DryRunWrites = true;
            throw new InvalidOperationException("Live writes require the displayed saved, unlocked model. Dry-run has been restored.");
        }
    }

    private async Task PresentModificationStatusAsync(ModificationResult result)
    {
        string status = FormatModificationStatus(result);
        if (!result.DryRun && result.AppliedToModel && result.Succeeded)
        {
            try { await RefreshAllModelDataAsync().ConfigureAwait(true); }
            catch (Exception ex)
            {
                HandleModelReadError(ex);
                status += $" Snapshot refresh failed: {ex.Message}";
            }
        }
        StatusMessage = status;
    }

    internal static string FormatModificationStatus(ModificationResult result)
    {
        string tag = !result.Succeeded ? "FAILED" : result.DryRun ? "DRY-RUN" : result.AppliedToModel ? "APPLIED" : "NOT APPLIED";
        return $"[{tag}] {result.Summary}";
    }

    private void HandleModelReadError(Exception error)
    {
        InvalidateModelData();
        IsConnected = _workspace.Gateway.IsConnected;
        ConnectionStatus = IsConnected ? "Attached · data unavailable" : "Disconnected";
        ActiveModelName = "(Model data unavailable)";
        ActiveModelPath = "";
        EtabsVersion = "—";
        PresentUnits = "—";
        HandleError(error);
    }

    private void InvalidateModelData()
    {
        ++_snapshotEpoch;
        HasCurrentSnapshot = false;
        DryRunWrites = true;
        StoryCount = GridCount = JointCount = FrameCount = AreaCount = 0;
        AnalysisStatusSummary = "Not queried";
        ValidationStatusSummary = "Not run";
        ActiveReportMarkdown = "# No current model report";
        Stories.Clear(); Grids.Clear(); Materials.Clear(); FrameSections.Clear(); AreaSections.Clear();
        LoadPatterns.Clear(); LoadCases.Clear(); LoadCombos.Clear();
        ModalModes.Clear(); StoryDrifts.Clear(); BaseReactions.Clear(); QaChecks.Clear(); SeismicChecks.Clear();
    }

    private void RefreshAuditLog() => Replace(AuditEntries, _workspace.Audit.GetEntries(200));

    private void HandleError(Exception ex) => StatusMessage = $"Error: {ex.Message}";

    private static double ParseDouble(string text, string label)
    {
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double val) || !double.IsFinite(val))
            throw new ArgumentException($"Invalid numeric value for {label}: '{text}'.");
        return val;
    }

    private static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var item in items) target.Add(item);
    }
}
