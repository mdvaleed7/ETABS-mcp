using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using OptiStruct.Application.Audit;
using OptiStruct.Application.Commands;
using OptiStruct.Application.Services;
using OptiStruct.Core.CodeBasis;
using OptiStruct.Engineering.Foundation;
using OptiStruct.Engineering.Rcc;
using OptiStruct.Engineering.Seismic;
using OptiStruct.Engineering.Steel;

namespace OptiStruct.MCP;

public sealed record McpToolMetadata(
    string Name,
    string Group,
    string Description,
    OperationMode Mode,
    bool SupportsDryRun,
    string Units,
    object InputSchema);

/// <summary>
/// Strict, schema-validated tool registry for OptiStruct ETABS MCP.
/// Every tool declares read-only vs modifies-model classification, explicit units,
/// validated JSON schema, dry-run preview support for writes, and unified audit logging.
/// </summary>
public sealed class OptiStructToolRegistry
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly OptiStructWorkspaceService _ws;

    public OptiStructToolRegistry(OptiStructWorkspaceService workspace) => _ws = workspace;

    public IReadOnlyList<McpToolMetadata> GetToolDefinitions()
    {
        object S = new { type = "string" };
        object N = new { type = "number" };
        object I = new { type = "integer" };
        object B = new { type = "boolean" };
        object AS = new { type = "array", items = new { type = "string" } };
        object AN = new { type = "array", items = new { type = "number" } };

        static object Schema(object? props = null, string[]? required = null) =>
            required is { Length: > 0 }
                ? new { type = "object", properties = props ?? new { }, required, additionalProperties = false }
                : new { type = "object", properties = props ?? new { }, additionalProperties = false };

        return new List<McpToolMetadata>
        {
            // 1. Connection (4)
            new("optistruct_connect", "Connection", "Attach safely to a running CSI ETABS (v22.7/23/24) instance or optionally launch one. Never exits ETABS on shutdown.", OperationMode.ReadOnly, false, "N/A",
                Schema(new { attach_to_existing = B, launch_if_needed = B, version = S, program_path = S })),
            new("optistruct_disconnect", "Connection", "Detach cleanly from ETABS without closing the user's ETABS process.", OperationMode.ReadOnly, false, "N/A", Schema()),
            new("optistruct_get_connection_status", "Connection", "Get ETABS connection status, version, model filename, active units, and lock state.", OperationMode.ReadOnly, false, "ETABS display units", Schema()),
            new("optistruct_get_model_info", "Connection", "Get complete active ETABS model inventory (stories, grids, joints, frames, areas, materials, sections, load cases, analysis count).", OperationMode.ReadOnly, false, "SI + display units", Schema()),

            // 2. Model Inspection (9)
            new("optistruct_get_stories", "Model Inspection", "Read story elevations, heights, and master/similar definitions in SI meters.", OperationMode.ReadOnly, false, "m", Schema()),
            new("optistruct_get_grids", "Model Inspection", "Read Cartesian/cylindrical grid systems and ordinates in SI meters.", OperationMode.ReadOnly, false, "m, deg", Schema()),
            new("optistruct_get_materials", "Model Inspection", "Read defined materials with isotropic elastic modulus (MPa), Poisson's ratio, and unit weight (kN/m^3).", OperationMode.ReadOnly, false, "MPa, kN/m^3", Schema()),
            new("optistruct_get_frame_sections", "Model Inspection", "Read defined frame sections and dimensions in millimeters.", OperationMode.ReadOnly, false, "mm", Schema()),
            new("optistruct_get_area_sections", "Model Inspection", "Read defined slab/wall area sections, shell types, and thicknesses in millimeters.", OperationMode.ReadOnly, false, "mm", Schema()),
            new("optistruct_get_structural_objects", "Model Inspection", "Read joints (m), frames (connectivity + section), and areas (corner joints + section).", OperationMode.ReadOnly, false, "m",
                Schema(new { max_per_category = I })),
            new("optistruct_get_load_patterns", "Model Inspection", "Read defined load patterns, pattern types, and self-weight multipliers.", OperationMode.ReadOnly, false, "dimensionless", Schema()),
            new("optistruct_get_load_cases_and_combos", "Model Inspection", "Read all load cases (with run status) and load combinations (with constituent terms and scale factors).", OperationMode.ReadOnly, false, "dimensionless", Schema()),
            new("optistruct_get_load_assignments", "Model Inspection", "Read assigned joint forces (kN, kN·m), frame distributed loads (kN/m), and uniform area loads (kN/m^2) with explicit truncation & warning reporting.", OperationMode.ReadOnly, false, "kN, kN·m, kN/m, kN/m^2",
                Schema(new { filter_pattern = S, max_per_category = I })),

            // 3. Analysis & Results (7)
            new("optistruct_run_analysis", "Analysis", "Execute ETABS structural analysis (supports dry_run preview and logs to audit trail).", OperationMode.ModifiesModel, true, "N/A",
                Schema(new { dry_run = B })),
            new("optistruct_get_modal_results", "Analysis", "Extract modal periods (s), frequencies (Hz), and UX/UY/UZ/RZ participating mass ratios.", OperationMode.ReadOnly, false, "s, Hz, ratio",
                Schema(new { modal_case = S })),
            new("optistruct_get_displacements", "Analysis", "Extract joint displacements (mm, rad) using verified eItemTypeElm.", OperationMode.ReadOnly, false, "mm, rad",
                Schema(new { name = S, item_type_elm = S, case_or_combo = S }, new[] { "name" })),
            new("optistruct_get_story_drifts", "Analysis", "Extract story drift ratios (dimensionless rad).", OperationMode.ReadOnly, false, "rad (drift/height)",
                Schema(new { case_or_combo = S })),
            new("optistruct_get_reactions", "Analysis", "Extract global base reactions and/or named joint support reactions in kN and kN·m.", OperationMode.ReadOnly, false, "kN, kN·m",
                Schema(new { joint_name = S, item_type_elm = S, case_or_combo = S })),
            new("optistruct_get_frame_forces", "Analysis", "Extract frame internal forces (P, V2, V3 in kN; T, M2, M3 in kN·m) at stations (m).", OperationMode.ReadOnly, false, "m, kN, kN·m",
                Schema(new { name = S, item_type_elm = S, case_or_combo = S }, new[] { "name" })),
            new("optistruct_get_shell_forces_and_stresses", "Analysis", "Extract shell element forces (kN/m, kN·m/m) and top/bottom/shear stresses (MPa) via AreaForceShell & AreaStressShell.", OperationMode.ReadOnly, false, "kN/m, kN·m/m, MPa",
                Schema(new { name = S, item_type_elm = S, case_or_combo = S, include_stresses = B }, new[] { "name" })),

            // 4. Controlled Model Modifications (4 — ALL dry_run capable + lock-guarded + audit logged)
            new("optistruct_create_load_pattern", "Model Modification", "Create a validated ETABS load pattern (blocks locked models, supports dry_run preview, writes audit log).", OperationMode.ModifiesModel, true, "dimensionless",
                Schema(new { name = S, pattern_type = S, self_weight_multiplier = N, dry_run = B }, new[] { "name", "pattern_type" })),
            new("optistruct_assign_loads", "Model Modification", "Assign SI point (kN), frame distributed (kN/m), or uniform area (kN/m^2) loads with automatic unit conversion, lock guard, dry_run preview, and audit log.", OperationMode.ModifiesModel, true, "kN, kN/m, kN/m^2",
                Schema(new { target_type = S, target_name = S, load_pattern = S, value = N, value2 = N, f1 = N, f2 = N, f3 = N, direction = I, replace = B, item_type = S, dry_run = B }, new[] { "target_type", "target_name", "load_pattern" })),
            new("optistruct_create_load_combo", "Model Modification", "Create a validated ETABS load combination with dry_run preview and audit trail.", OperationMode.ModifiesModel, true, "dimensionless",
                Schema(new { name = S, combo_type = I, load_names = AS, scale_factors = AN, dry_run = B }, new[] { "name", "load_names", "scale_factors" })),
            new("optistruct_modify_stiffness_modifiers", "Model Modification", "Apply validated 8-element frame or 10-element area stiffness modifiers with dry_run preview and audit trail.", OperationMode.ModifiesModel, true, "dimensionless",
                Schema(new { member_kind = S, target_names = AS, modifiers = AN, dry_run = B }, new[] { "member_kind", "target_names", "modifiers" })),

            // 5. Engineering & Governance (7)
            new("optistruct_run_model_qa", "Engineering", "Run independent pre-flight Structural Model QA audit on the active ETABS model.", OperationMode.ReadOnly, false, "SI",
                Schema(new { jurisdiction = S })),
            new("optistruct_check_rcc_beam", "Engineering", "Independent RCC rectangular beam flexure, shear, deflection & development length check (strictly isolated IS 456 / ACI 318 / EC2).", OperationMode.ReadOnly, false, "mm, m, kN, kN·m, MPa",
                Schema(new { jurisdiction = S, width_mm = N, depth_mm = N, cover_mm = N, span_m = N, fck_mpa = N, fy_mpa = N, mu_knm = N, vu_kn = N, support = S }, new[] { "width_mm", "depth_mm", "cover_mm", "span_m", "fck_mpa", "fy_mpa", "mu_knm", "vu_kn" })),
            new("optistruct_check_rcc_column", "Engineering", "Independent RCC short column axial & reinforcement ratio screening (IS 456 / ACI 318 / EC2).", OperationMode.ReadOnly, false, "mm, m, kN, kN·m, MPa",
                Schema(new { jurisdiction = S, width_mm = N, depth_mm = N, clear_height_m = N, fck_mpa = N, fy_mpa = N, pu_kn = N, mx_knm = N, my_knm = N, ast_mm2 = N }, new[] { "width_mm", "depth_mm", "clear_height_m", "fck_mpa", "fy_mpa", "pu_kn", "ast_mm2" })),
            new("optistruct_check_steel_member", "Engineering", "Independent Steel I-section classification, tension, buckling, shear & interaction check (IS 800 / AISC 360 / EC3).", OperationMode.ReadOnly, false, "mm, m, kN, kN·m, MPa",
                Schema(new { jurisdiction = S, depth_mm = N, flange_width_mm = N, flange_thickness_mm = N, web_thickness_mm = N, klx_m = N, kly_m = N, fy_mpa = N, tension_kn = N, compression_kn = N, shear_kn = N, mx_knm = N, my_knm = N }, new[] { "depth_mm", "flange_width_mm", "flange_thickness_mm", "web_thickness_mm", "klx_m", "kly_m", "fy_mpa" })),
            new("optistruct_check_footing", "Engineering", "Independent Isolated/Combined/Strip/Raft footing bearing, uplift, punching, one-way shear & settlement check (IS 456 / ACI 318 / EC2).", OperationMode.ReadOnly, false, "m, mm, kN, kN·m, kPa, MPa",
                Schema(new { jurisdiction = S, footing_type = S, length_m = N, width_m = N, thickness_mm = N, cover_mm = N, col_x_m = N, col_y_m = N, fck_mpa = N, fy_mpa = N, allowable_bearing_kpa = N, p_service_kn = N, mx_service_knm = N, my_service_knm = N, p_factored_kn = N, mx_factored_knm = N, my_factored_knm = N, subgrade_ks_kn_m3 = N }, new[] { "length_m", "width_m", "thickness_mm", "col_x_m", "col_y_m", "allowable_bearing_kpa", "p_service_kn", "p_factored_kn" })),
            new("optistruct_check_seismic", "Engineering", "Run multi-code Seismic audit (periods, 90% modal participation, drifts, scaling, torsion, P-Delta) from the active ETABS model.", OperationMode.ReadOnly, false, "m, s, rad, kN",
                Schema(new { jurisdiction = S, structural_system = S, modal_case = S, drift_case = S, base_dim_x_m = N, base_dim_y_m = N })),
            new("optistruct_get_audit_report", "Engineering", "Retrieve the structured audit trail of all OptiStruct operations in JSON or Markdown.", OperationMode.ReadOnly, false, "N/A",
                Schema(new { format = S, max_entries = I }))
        };
    }

    public async Task<string> ExecuteAsync(string toolName, JsonObject args, CancellationToken ct = default)
    {
        var meta = GetToolDefinitions().FirstOrDefault(t => t.Name.Equals(toolName, StringComparison.Ordinal));
        if (meta is null)
            return Err(toolName, OperationMode.ReadOnly, "N/A", $"Unknown OptiStruct MCP tool '{toolName}'.");

        try
        {
            object? data = toolName switch
            {
                "optistruct_connect" => await _ws.Gateway.ConnectAsync(new ConnectEtabsCommand(
                    Bool(args, "attach_to_existing", true), Bool(args, "launch_if_needed", false),
                    OptStr(args, "version"), OptStr(args, "program_path"), "MCP"), ct),
                "optistruct_disconnect" => await _ws.Gateway.DisconnectAsync("MCP", ct),
                "optistruct_get_connection_status" => await _ws.Gateway.GetConnectionStatusAsync(ct),
                "optistruct_get_model_info" => await _ws.Gateway.GetModelSummaryAsync(ct),

                "optistruct_get_stories" => await _ws.Gateway.GetStoriesAsync(ct),
                "optistruct_get_grids" => await _ws.Gateway.GetGridSystemsAsync(ct),
                "optistruct_get_materials" => await _ws.Gateway.GetMaterialsAsync(ct),
                "optistruct_get_frame_sections" => await _ws.Gateway.GetFrameSectionsAsync(ct),
                "optistruct_get_area_sections" => await _ws.Gateway.GetAreaSectionsAsync(ct),
                "optistruct_get_structural_objects" => await ReadStructuralObjectsAsync(Int(args, "max_per_category", 500), ct),
                "optistruct_get_load_patterns" => await _ws.Gateway.GetLoadPatternsAsync(ct),
                "optistruct_get_load_cases_and_combos" => new
                {
                    load_cases = await _ws.Gateway.GetLoadCasesAsync(ct),
                    load_combos = await _ws.Gateway.GetLoadCombosAsync(ct)
                },
                "optistruct_get_load_assignments" => await _ws.Gateway.GetLoadAssignmentsAsync(OptStr(args, "filter_pattern"), Int(args, "max_per_category", 0), ct),

                "optistruct_run_analysis" => await _ws.Gateway.RunAnalysisAsync(Bool(args, "dry_run", false), "MCP", ct),
                "optistruct_get_modal_results" => await _ws.Gateway.GetModalResultsAsync(Str(args, "modal_case", "MODAL"), ct),
                "optistruct_get_displacements" => await _ws.Gateway.GetJointDisplacementsAsync(Str(args, "name"), Str(args, "item_type_elm", "Object"), OptStr(args, "case_or_combo"), ct),
                "optistruct_get_story_drifts" => await _ws.Gateway.GetStoryDriftsAsync(OptStr(args, "case_or_combo"), ct),
                "optistruct_get_reactions" => await ReadReactionsAsync(OptStr(args, "joint_name"), Str(args, "item_type_elm", "Object"), OptStr(args, "case_or_combo"), ct),
                "optistruct_get_frame_forces" => await _ws.Gateway.GetFrameForcesAsync(Str(args, "name"), Str(args, "item_type_elm", "Object"), OptStr(args, "case_or_combo"), ct),
                "optistruct_get_shell_forces_and_stresses" => await ReadShellResultsAsync(Str(args, "name"), Str(args, "item_type_elm", "Object"), OptStr(args, "case_or_combo"), Bool(args, "include_stresses", true), ct),

                "optistruct_create_load_pattern" => await _ws.Gateway.CreateLoadPatternAsync(new CreateLoadPatternCommand(
                    Str(args, "name"), Str(args, "pattern_type", "SuperDead"), Dbl(args, "self_weight_multiplier", 0.0), Bool(args, "dry_run", false), "MCP"), ct),
                "optistruct_assign_loads" => await ExecuteAssignLoadsAsync(args, ct),
                "optistruct_create_load_combo" => await ExecuteCreateComboAsync(args, ct),
                "optistruct_modify_stiffness_modifiers" => await _ws.Gateway.ApplyStiffnessModifiersAsync(new ApplyStiffnessModifiersCommand(
                    Str(args, "member_kind"), StrList(args, "target_names"), DblList(args, "modifiers").ToArray(), Bool(args, "dry_run", false), "MCP"), ct),

                "optistruct_run_model_qa" => await _ws.RunModelQaAsync(ParseJurisdiction(OptStr(args, "jurisdiction")), "MCP", ct),
                "optistruct_check_rcc_beam" => _ws.RccEngine.DesignBeam(new RccBeamInput(
                    ParseJurisdiction(OptStr(args, "jurisdiction")),
                    Dbl(args, "width_mm"), Dbl(args, "depth_mm"), Dbl(args, "cover_mm"), Dbl(args, "span_m"),
                    Dbl(args, "fck_mpa"), Dbl(args, "fy_mpa"), Dbl(args, "mu_knm"), Dbl(args, "vu_kn"),
                    Enum.TryParse<BeamSupportCondition>(Str(args, "support", "SimplySupported"), true, out var sup) ? sup : BeamSupportCondition.SimplySupported)),
                "optistruct_check_rcc_column" => _ws.RccEngine.CheckShortColumn(new RccColumnInput(
                    ParseJurisdiction(OptStr(args, "jurisdiction")),
                    Dbl(args, "width_mm"), Dbl(args, "depth_mm"), Dbl(args, "clear_height_m"),
                    Dbl(args, "fck_mpa"), Dbl(args, "fy_mpa"), Dbl(args, "pu_kn"),
                    Dbl(args, "mx_knm", 0), Dbl(args, "my_knm", 0), Dbl(args, "ast_mm2"))),
                "optistruct_check_steel_member" => _ws.SteelEngine.CheckISectionMember(new SteelMemberInput(
                    ParseJurisdiction(OptStr(args, "jurisdiction")),
                    Dbl(args, "depth_mm"), Dbl(args, "flange_width_mm"), Dbl(args, "flange_thickness_mm"), Dbl(args, "web_thickness_mm"),
                    Dbl(args, "klx_m"), Dbl(args, "kly_m"), Dbl(args, "fy_mpa"), 200000.0,
                    Dbl(args, "tension_kn", 0), Dbl(args, "compression_kn", 0), Dbl(args, "shear_kn", 0),
                    Dbl(args, "mx_knm", 0), Dbl(args, "my_knm", 0))),
                "optistruct_check_footing" => _ws.FoundationEngine.DesignFooting(new FootingDesignInput(
                    ParseJurisdiction(OptStr(args, "jurisdiction")),
                    Enum.TryParse<FootingType>(Str(args, "footing_type", "Isolated"), true, out var ft) ? ft : FootingType.Isolated,
                    Dbl(args, "length_m"), Dbl(args, "width_m"), Dbl(args, "thickness_mm"), Dbl(args, "cover_mm", 75.0),
                    Dbl(args, "col_x_m"), Dbl(args, "col_y_m"), Dbl(args, "fck_mpa", 30.0), Dbl(args, "fy_mpa", 500.0),
                    Dbl(args, "allowable_bearing_kpa"),
                    Dbl(args, "p_service_kn"), Dbl(args, "mx_service_knm", 0), Dbl(args, "my_service_knm", 0),
                    Dbl(args, "p_factored_kn"), Dbl(args, "mx_factored_knm", 0), Dbl(args, "my_factored_knm", 0),
                    OptDbl(args, "subgrade_ks_kn_m3"))),
                "optistruct_check_seismic" => await _ws.RunSeismicAuditFromModelAsync(
                    ParseJurisdiction(OptStr(args, "jurisdiction")),
                    Str(args, "structural_system", "RC_MRF"),
                    Str(args, "modal_case", "MODAL"),
                    Str(args, "drift_case", ""),
                    Dbl(args, "base_dim_x_m", 20.0), Dbl(args, "base_dim_y_m", 20.0), "MCP", ct),
                "optistruct_get_audit_report" => Str(args, "format", "json").Equals("markdown", StringComparison.OrdinalIgnoreCase)
                    ? (object)new { format = "markdown", report = _ws.Audit.ExportMarkdown() }
                    : new { format = "json", entries = _ws.Audit.GetEntries(Int(args, "max_entries", 100)) },
                _ => throw new InvalidOperationException($"Unhandled tool '{toolName}'.")
            };

            return JsonSerializer.Serialize(new
            {
                status = "ok",
                tool = toolName,
                operation_mode = meta.Mode == OperationMode.ReadOnly ? "read_only" : "modifies_model",
                supports_dry_run = meta.SupportsDryRun,
                units = meta.Units,
                data
            }, JsonOpts);
        }
        catch (Exception ex)
        {
            return Err(toolName, meta.Mode, meta.Units, ex.Message);
        }
    }

    private async Task<object> ReadStructuralObjectsAsync(int maxPerCategory, CancellationToken ct)
    {
        var summary = await _ws.Gateway.GetModelSummaryAsync(ct);
        var joints = await _ws.Gateway.GetJointsAsync(maxPerCategory, ct);
        var frames = await _ws.Gateway.GetFramesAsync(maxPerCategory, ct);
        var areas = await _ws.Gateway.GetAreasAsync(maxPerCategory, ct);
        return new
        {
            joints,
            frames,
            areas,
            totals = new { joints = summary.JointCount, frames = summary.FrameCount, areas = summary.AreaCount },
            truncated = new
            {
                joints = joints.Count < summary.JointCount,
                frames = frames.Count < summary.FrameCount,
                areas = areas.Count < summary.AreaCount
            }
        };
    }

    private async Task<object> ReadReactionsAsync(string? jointName, string itemTypeElm, string? caseOrCombo, CancellationToken ct)
    {
        var baseReact = await _ws.Gateway.GetBaseReactionsAsync(caseOrCombo, ct);
        object? jointReact = !string.IsNullOrWhiteSpace(jointName)
            ? await _ws.Gateway.GetJointReactionsAsync(jointName, itemTypeElm, caseOrCombo, ct)
            : null;
        return new { base_reactions = baseReact, joint_reactions = jointReact };
    }

    private async Task<object> ReadShellResultsAsync(string name, string itemTypeElm, string? caseOrCombo, bool includeStresses, CancellationToken ct)
    {
        var forces = await _ws.Gateway.GetShellForcesAsync(name, itemTypeElm, caseOrCombo, ct);
        object? stresses = includeStresses ? await _ws.Gateway.GetShellStressesAsync(name, itemTypeElm, caseOrCombo, ct) : null;
        return new { shell_forces = forces, shell_stresses = stresses };
    }

    private Task<ModificationResult> ExecuteAssignLoadsAsync(JsonObject args, CancellationToken ct)
    {
        string targetType = Str(args, "target_type").Trim().ToLowerInvariant();
        string targetName = Str(args, "target_name");
        string pat = Str(args, "load_pattern");
        bool replace = Bool(args, "replace", true);
        string itemType = Str(args, "item_type", "Object");
        bool dryRun = Bool(args, "dry_run", false);

        return targetType switch
        {
            "area" => _ws.Gateway.AssignAreaLoadAsync(new AssignAreaLoadCommand(targetName, pat, Dbl(args, "value"), Int(args, "direction", 10), replace, itemType, dryRun, "MCP"), ct),
            "frame" => _ws.Gateway.AssignFrameLoadAsync(new AssignFrameLoadCommand(targetName, pat, Dbl(args, "value"), OptDbl(args, "value2") ?? Dbl(args, "value"), Int(args, "direction", 10), 0.0, 1.0, replace, itemType, dryRun, "MCP"), ct),
            "point" or "joint" => _ws.Gateway.AssignPointLoadAsync(new AssignPointLoadCommand(targetName, pat, Dbl(args, "f1"), Dbl(args, "f2"), Dbl(args, "f3", Dbl(args, "value")), 0, 0, 0, replace, itemType, dryRun, "MCP"), ct),
            _ => throw new ArgumentException($"target_type must be 'point', 'frame', or 'area' (got '{targetType}').")
        };
    }

    private Task<ModificationResult> ExecuteCreateComboAsync(JsonObject args, CancellationToken ct)
    {
        var names = StrList(args, "load_names");
        var sfs = DblList(args, "scale_factors");
        if (names.Count != sfs.Count) throw new ArgumentException("load_names and scale_factors must have equal lengths.");
        var terms = names.Zip(sfs, (n, s) => (n, s)).ToList();
        return _ws.Gateway.CreateLoadComboAsync(new CreateLoadComboCommand(Str(args, "name"), Int(args, "combo_type", 0), terms, Bool(args, "dry_run", false), "MCP"), ct);
    }

    private static DesignJurisdiction ParseJurisdiction(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return DesignJurisdiction.IS_BIS;
        string s = text.Trim().ToUpperInvariant();
        if (s.Contains("ACI") || s.Contains("AISC") || s.Contains("ASCE") || s.Contains("US")) return DesignJurisdiction.US_ACI_AISC;
        if (s.Contains("EC") || s.Contains("EURO")) return DesignJurisdiction.Eurocode;
        return DesignJurisdiction.IS_BIS;
    }

    private static string Err(string tool, OperationMode mode, string units, string msg) =>
        JsonSerializer.Serialize(new
        {
            status = "error",
            tool,
            operation_mode = mode == OperationMode.ReadOnly ? "read_only" : "modifies_model",
            units,
            error = msg
        });

    private static string Str(JsonObject a, string k, string def = "") => a[k]?.GetValue<string>() ?? def;
    private static string? OptStr(JsonObject a, string k) => a[k]?.GetValue<string>();
    private static int Int(JsonObject a, string k, int def = 0) => a[k] is null ? def : a[k]!.GetValue<int>();
    private static double Dbl(JsonObject a, string k, double def = 0.0) => a[k] is null ? def : a[k]!.GetValue<double>();
    private static double? OptDbl(JsonObject a, string k) => a[k] is null ? null : a[k]!.GetValue<double>();
    private static bool Bool(JsonObject a, string k, bool def = false) => a[k] is null ? def : a[k]!.GetValue<bool>();
    private static List<string> StrList(JsonObject a, string k) => a[k] is JsonArray arr ? arr.Select(x => x?.GetValue<string>() ?? "").ToList() : new();
    private static List<double> DblList(JsonObject a, string k) => a[k] is JsonArray arr ? arr.Select(x => x is null ? 0.0 : x.GetValue<double>()).ToList() : new();
}
