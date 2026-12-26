using System.Text.Json;
using System.Text.Json.Nodes;

namespace EtabsMcp.Server;

/// <summary>
/// Pure .NET 8 JSON-RPC 2.0 MCP stdio server (zero external NuGet dependencies).
/// Exposes all 77 verified ETABS tools (70 model/analysis/design tools + 7 native CSI plugin & WPF-UI Fluent GUI builder tools).
/// </summary>
public sealed class McpStdioServer
{
    private readonly EtabsToolHandlers _h;

    private readonly McpSafetyPolicy _safety;
    private readonly McpToolProfile _profile;

    public McpStdioServer(EtabsToolHandlers handlers, McpSafetyPolicy? safety = null, McpToolProfile profile = McpToolProfile.All)
    {
        _h = handlers;
        _safety = safety ?? McpSafetyPolicy.ReadOnly;
        _profile = profile;
    }

    public async Task RunAsync(TextReader input, TextWriter output, CancellationToken ct = default)
    {
        while (!ct.IsCancellationRequested)
        {
            string? line = await input.ReadLineAsync(ct).ConfigureAwait(false);
            if (line is null) break;
            if (string.IsNullOrWhiteSpace(line)) continue;
            string? response = HandleMessage(line);
            if (response is not null)
            {
                await output.WriteLineAsync(response).ConfigureAwait(false);
                await output.FlushAsync(ct).ConfigureAwait(false);
            }
        }
    }

    public string? HandleMessage(string rawJson)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(rawJson.TrimStart('\uFEFF')); }
        catch { return JsonError(null, -32700, "Parse error"); }

        if (!McpRequest.TryReadEnvelope(root, out var method, out var id, out var parameters))
            return JsonError(null, -32600, "Invalid Request");
        if (id is null) return null; // Valid notifications do not receive responses.
        if ((parameters is not JsonObject && parameters is not JsonArray && parameters is not null) ||
            (root is JsonObject request && request.ContainsKey("params") && parameters is null))
            return JsonError(id, -32602, "Invalid params");

        try
        {
            return method switch
            {
                "initialize" => JsonResult(id, new
                {
                    protocolVersion = "2024-11-05",
                    capabilities = new { tools = new { listChanged = false }, resources = new { subscribe = false, listChanged = false } },
                    instructions = McpContext.Instructions("etabs", _profile),
                    serverInfo = new { name = "etabs-mcp-dotnet", version = McpRequest.ServerVersion }
                }),
                "ping" => JsonResult(id, new { }),
                "tools/list" => JsonResult(id, new { tools = McpContext.Filter(BuildToolList(), _profile) }),
                "resources/list" => McpContext.ValidResourceList(parameters)
                    ? JsonResult(id, McpContext.ListResources("etabs", _profile))
                    : JsonError(id, -32602, "Invalid resource cursor or parameters"),
                "resources/templates/list" => McpContext.ValidResourceList(parameters)
                    ? JsonResult(id, new { resourceTemplates = Array.Empty<object>() })
                    : JsonError(id, -32602, "Invalid resource cursor or parameters"),
                "resources/read" => !McpContext.ValidResourceRead(parameters)
                    ? JsonError(id, -32602, "Invalid resource parameters")
                    : McpContext.ReadResource("etabs", _profile, parameters) is { } resource
                        ? JsonResult(id, resource)
                        : JsonError(id, -32002, "Resource not found"),
                "tools/call" => McpRequest.ValidToolCall(parameters, ToolSchemas.Value)
                    ? HandleToolCall(id, parameters as JsonObject)
                    : JsonError(id, -32602, "Invalid tool call parameters"),
                _ => JsonError(id, -32601, $"Method not found: {method}")
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            return JsonError(id, -32603, "Internal error");
        }
    }

    private static readonly Lazy<Dictionary<string, JsonElement>> ToolSchemas =
        new(() => McpRequest.ToolSchemas(BuildToolList()));

    private string HandleToolCall(JsonNode id, JsonObject? p)
    {
        string name = p?["name"]?.GetValue<string>() ?? "";
        var a = p?["arguments"] as JsonObject ?? new JsonObject();

        string? rejection = !McpContext.ProfileAllows(name, _profile)
            ? "Tool unavailable in this startup profile. Use only the advertised tools."
            : _safety.AuthorizeLegacy(name, a, _h.GetSessionStatusForSafety);
        string payload = rejection is not null ? McpSafetyPolicy.ErrorPayload(rejection) : name switch
        {
            // Model Control (7)
            "etabs_connect" => _h.Connect(Bool(a, "attach_to_existing", true), Bool(a, "launch_if_needed", false), OptStr(a, "version"), OptStr(a, "program_path")),
            "etabs_get_status" => _h.GetStatus(),
            "etabs_get_model_context" => a.Any(k=>k.Key is not ("sample_limit" or "frame_ids" or "expected_snapshot")) ? McpSafetyPolicy.ErrorPayload("Unknown model-context argument.") : _h.GetModelContext(Int(a,"sample_limit",12),StrList(a,"frame_ids"),OptStr(a,"expected_snapshot")),
            "etabs_new_model" => _h.NewModel(Str(a, "units", "kip_ft_F"), Str(a, "template", "blank"), Int(a, "num_stories", 1), Dbl(a, "typical_story_height", 12.0), Dbl(a, "bottom_story_height", 12.0), Int(a, "num_bays_x", 1), Int(a, "num_bays_y", 1), Dbl(a, "bay_width_x", 24.0), Dbl(a, "bay_width_y", 24.0), OptStr(a, "version")),
            "etabs_open_model" => _h.OpenModel(Str(a, "file_path"), OptStr(a, "version")),
            "etabs_save_model" => _h.SaveModel(Str(a, "file_path")),
            "etabs_close_model" => _h.CloseModel(Bool(a, "save_first", false)),
            "etabs_set_units" => _h.SetUnits(Str(a, "units")),

            // Model Geometry (7)
            "etabs_add_point" => _h.AddPoint(Dbl(a, "x"), Dbl(a, "y"), Dbl(a, "z"), Str(a, "name"), Str(a, "csys", "Global")),
            "etabs_add_frame" => _h.AddFrame(Dbl(a, "x1"), Dbl(a, "y1"), Dbl(a, "z1"), Dbl(a, "x2"), Dbl(a, "y2"), Dbl(a, "z2"), Str(a, "prop_name", "Default"), Str(a, "name"), Str(a, "csys", "Global")),
            "etabs_add_area" => _h.AddArea(DblList(a, "x_coords"), DblList(a, "y_coords"), DblList(a, "z_coords"), Str(a, "prop_name", "Default"), Str(a, "name"), Str(a, "csys", "Global")),
            "etabs_get_all_points" => _h.GetAllPoints(),
            "etabs_get_all_frames" => _h.GetAllFrames(),
            "etabs_get_all_areas" => _h.GetAllAreas(),
            "etabs_delete_object" => _h.DeleteObject(Str(a, "object_type"), Str(a, "name")),

            // Stories & Grids (4)
            "etabs_get_stories" => _h.GetStories(),
            "etabs_set_stories" => _h.SetStories(StrList(a, "story_names") ?? new(), DblList(a, "story_heights"), Dbl(a, "bottom_elevation", 0.0)),
            "etabs_get_grid_systems" => _h.GetGridSystems(),
            "etabs_set_grid_system" => _h.SetGridSystem(Str(a, "name"), DblList(a, "x_spacings"), DblList(a, "y_spacings"), StrList(a, "x_grid_ids"), StrList(a, "y_grid_ids"), Dbl(a, "origin_x", 0.0), Dbl(a, "origin_y", 0.0), Dbl(a, "rotation_deg", 0.0)),

            // Properties (7)
            "etabs_define_material" => _h.DefineMaterial(Str(a, "name"), Str(a, "material_type", "Concrete"), Str(a, "region", "United States"), Str(a, "standard"), Str(a, "grade")),
            "etabs_get_materials" => _h.GetMaterials(),
            "etabs_define_frame_section" => _h.DefineFrameSection(Str(a, "name"), Str(a, "material"), Str(a, "shape", "Rectangular"), Dbl(a, "depth", 24.0), Dbl(a, "width", 12.0), Dbl(a, "flange_width_top"), Dbl(a, "flange_thickness_top"), Dbl(a, "web_thickness"), Dbl(a, "flange_width_bot"), Dbl(a, "flange_thickness_bot")),
            "etabs_get_frame_sections" => _h.GetFrameSections(),
            "etabs_define_area_section" => _h.DefineAreaSection(Str(a, "name"), Str(a, "material"), Str(a, "section_type", "Shell-Thin"), Dbl(a, "thickness", 8.0), Int(a, "shell_type", 1), Str(a, "area_kind", "Slab")),
            "etabs_get_area_sections" => _h.GetAreaSections(),
            "etabs_define_rebar" => _h.DefineRebar(Str(a, "name"), Dbl(a, "area"), Dbl(a, "diameter")),

            // Assignments (6)
            "etabs_assign_frame_section" => _h.AssignFrameSection(Str(a, "name"), Str(a, "section_name"), Str(a, "item_type", "Object")),
            "etabs_assign_frame_releases" => _h.AssignFrameReleases(Str(a, "name"), BoolList(a, "start_release"), BoolList(a, "end_release"), Str(a, "item_type", "Object")),
            "etabs_assign_area_section" => _h.AssignAreaSection(Str(a, "name"), Str(a, "section_name"), Str(a, "item_type", "Object")),
            "etabs_assign_diaphragm" => _h.AssignDiaphragm(Str(a, "name"), Str(a, "diaphragm_name")),
            "etabs_assign_pier_label" => _h.AssignPierLabel(Str(a, "name"), Str(a, "pier_name"), Str(a, "item_type", "Object"), Str(a, "object_type", "Area")),
            "etabs_assign_spandrel_label" => _h.AssignSpandrelLabel(Str(a, "name"), Str(a, "spandrel_name"), Str(a, "item_type", "Object"), Str(a, "object_type", "Area"), Bool(a, "is_multi_story", false)),

            // Stiffness Modifiers (3)
            "etabs_assign_frame_stiffness_modifiers" => _h.AssignFrameStiffnessModifiers(StrList(a, "names"), OptStr(a, "group"), OptStr(a, "preset"), OptDbl(a, "area"), OptDbl(a, "as2"), OptDbl(a, "as3"), OptDbl(a, "torsion"), OptDbl(a, "m2"), OptDbl(a, "m3"), OptDbl(a, "mass"), OptDbl(a, "weight")),
            "etabs_assign_area_stiffness_modifiers" => _h.AssignAreaStiffnessModifiers(StrList(a, "names"), OptStr(a, "group"), OptStr(a, "preset"), OptDbl(a, "f11"), OptDbl(a, "f22"), OptDbl(a, "f12"), OptDbl(a, "m11"), OptDbl(a, "m22"), OptDbl(a, "m12"), OptDbl(a, "v13"), OptDbl(a, "v23"), OptDbl(a, "mass"), OptDbl(a, "weight")),
            "etabs_apply_aci_stiffness_modifiers" => _h.ApplyAciStiffnessModifiers(StrList(a, "beam_names"), StrList(a, "column_names"), StrList(a, "wall_names"), StrList(a, "slab_names"), Str(a, "beam_group"), Str(a, "column_group"), Str(a, "wall_group"), Str(a, "slab_group"), Str(a, "beam_preset", "aci_beam"), Str(a, "column_preset", "aci_column"), Str(a, "wall_preset", "aci_wall"), Str(a, "slab_preset", "aci_slab")),

            // Loads (7)
            "etabs_define_load_pattern" => _h.DefineLoadPattern(Str(a, "name"), Str(a, "load_type", "Dead"), Dbl(a, "self_weight_multiplier", 0.0)),
            "etabs_get_load_patterns" => _h.GetLoadPatterns(),
            "etabs_define_load_case" => _h.DefineLoadCase(Str(a, "name"), Str(a, "case_type", "LinearStatic"), Str(a, "modal_case", "MODAL")),
            "etabs_define_load_combo" => _h.DefineLoadCombo(Str(a, "name"), Int(a, "combo_type", 0), StrList(a, "load_names"), DblList(a, "scale_factors")),
            "etabs_assign_point_load" => _h.AssignPointLoad(Str(a, "name"), Str(a, "load_pattern"), Dbl(a, "f1"), Dbl(a, "f2"), Dbl(a, "f3"), Dbl(a, "m1"), Dbl(a, "m2"), Dbl(a, "m3"), Bool(a, "replace", true), Str(a, "item_type", "Object")),
            "etabs_assign_frame_load" => _h.AssignFrameLoad(Str(a, "name"), Str(a, "load_pattern"), Dbl(a, "w1"), Dbl(a, "w2"), Int(a, "dir", 10), Dbl(a, "dist_1", 0.0), Dbl(a, "dist_2", 1.0), Bool(a, "rel_dist", true), Bool(a, "replace", true), Str(a, "item_type", "Object")),
            "etabs_assign_area_load" => _h.AssignAreaLoad(Str(a, "name"), Str(a, "load_pattern"), Dbl(a, "value"), Int(a, "dir", 10), Bool(a, "replace", true), Str(a, "item_type", "Object")),

            // Analysis (4)
            "etabs_run_analysis" => _h.RunAnalysis(),
            "etabs_get_analysis_status" => _h.GetAnalysisStatus(),
            "etabs_set_active_dof" => _h.SetActiveDof(Bool(a, "u1", true), Bool(a, "u2", true), Bool(a, "u3", true), Bool(a, "r1", true), Bool(a, "r2", true), Bool(a, "r3", true)),
            "etabs_delete_results" => _h.DeleteResults(Str(a, "case_name"), Bool(a, "delete_all", true)),

            // Results (5)
            "etabs_setup_results" => _h.SetupResults(StrList(a, "case_names"), StrList(a, "combo_names")),
            "etabs_get_joint_displacements" => _h.GetJointDisplacements(Str(a, "name"), Str(a, "item_type", "Object")),
            "etabs_get_joint_reactions" => _h.GetJointReactions(Str(a, "name"), Str(a, "item_type", "Object")),
            "etabs_get_frame_forces" => _h.GetFrameForces(Str(a, "name"), Str(a, "item_type", "Object")),
            "etabs_get_base_reactions" => _h.GetBaseReactions(),

            // Seismic (7)
            "etabs_define_modal_case" => _h.DefineModalCase(Str(a, "case_name", "MODAL"), Str(a, "modal_type", "Eigenvector"), Int(a, "max_modes", 12), Int(a, "min_modes", 1), Dbl(a, "shift_value", 0.0)),
            "etabs_define_response_spectrum" => _h.DefineResponseSpectrum(Str(a, "case_name"), Str(a, "modal_case", "MODAL"), Bool(a, "direction_x", true), Bool(a, "direction_y", true), Bool(a, "direction_z", false), Dbl(a, "scale_x", 1.0), Dbl(a, "scale_y", 1.0), Dbl(a, "scale_z", 1.0), Str(a, "modal_combo", "CQC"), Str(a, "dir_combo", "SRSS"), Dbl(a, "ecc_ratio", 0.05), Str(a, "func_name_x", "IS1893_X"), Str(a, "func_name_y", "IS1893_Y"), Str(a, "func_name_z")),
            "etabs_get_modal_results" => _h.GetModalResults(Str(a, "modal_case", "MODAL")),
            "etabs_get_story_drifts" => _h.GetStoryDrifts(OptStr(a, "case_or_combo") ?? Str(a, "load_case"), Str(a, "direction", "Both"), Bool(a, "check_is1893", true)),
            "etabs_get_story_forces" => _h.GetStoryForces(Str(a, "case_or_combo")),
            "etabs_set_is1893_seismic_params" => _h.SetIs1893SeismicParams(Str(a, "load_case_x"), Str(a, "load_case_y"), Str(a, "zone", "III"), Dbl(a, "importance_factor", 1.2), Dbl(a, "response_reduction", 5.0), Str(a, "soil_type", "II"), Dbl(a, "damping_ratio", 0.05), Str(a, "structure_type", "RC_frame"), Str(a, "modal_case", "MODAL"), Bool(a, "apply_scale_to_rsa", true)),
            "etabs_check_is1893_drift" => _h.CheckIs1893Drift(OptStr(a, "rsa_case_x") ?? Str(a, "load_case_x"), OptStr(a, "rsa_case_y") ?? Str(a, "load_case_y"), ReadDoubleMap(a["story_heights_m"])),

            // Design (4)
            "etabs_run_steel_design" => _h.RunSteelDesign(),
            "etabs_run_concrete_design" => _h.RunConcreteDesign(),
            "etabs_get_design_results_summary" => _h.GetDesignResultsSummary(Str(a, "design_type"), Str(a, "name"), Str(a, "item_type", "Object")),
            "etabs_set_design_code" => _h.SetDesignCode(Str(a, "design_type"), Str(a, "code_name")),

            // Database Tables (4)
            "etabs_get_available_tables" => _h.GetAvailableTables(),
            "etabs_get_table_data" => _h.GetTableData(Str(a, "table_key"), Str(a, "group_name"), a["table_response"] as JsonObject),
            "etabs_set_table_data" => _h.SetTableData(Str(a, "table_key"), StrList(a, "fields") ?? new(), StrGrid(a, "data_rows")),
            "etabs_apply_table_edits" => _h.ApplyTableEdits(Bool(a, "fill_import_log", true)),

            // Selection (4)
            "etabs_select_objects" => _h.SelectObjects(Str(a, "name"), Str(a, "object_type", "Frame"), Bool(a, "clear_previous", false)),
            "etabs_get_selected" => _h.GetSelected(),
            "etabs_define_group" => _h.DefineGroup(Str(a, "group_name"), Int(a, "color", -1), Bool(a, "specified_for_selection", true), Bool(a, "specified_for_section_cut", true), Bool(a, "specified_for_steel_design", true), Bool(a, "specified_for_concrete_design", true)),
            "etabs_add_to_group" => _h.AddToGroup(Str(a, "name"), Str(a, "group_name"), Str(a, "object_type", "Frame"), Bool(a, "remove", false)),

            // Generic API (1)
            "etabs_call_api" => _h.CallRawApi(Str(a, "interface_path"), Str(a, "method_name"), ReadArgArray(a["arguments"])),

            // Native CSI ETABS Plugin Authoring & Merged WPF-UI (lepoco/wpfui) GUI Tools (7)
            "etabs_inspect_oapi_dll" => _h.InspectOapiDll(Str(a, "type_filter", "cPlugin"), Str(a, "method_filter"), OptStr(a, "version"), OptStr(a, "dll_path"), Int(a, "max_types", 20), Int(a, "max_methods_per_type", 40), OptStr(a, "query"), Str(a, "library", "product"), Int(a, "offset")),
            "etabs_inspect_table_schema" => _h.InspectTableSchema(Str(a, "table_key"), Bool(a, "include_sample_rows", true), Int(a, "sample_row_count", 5)),
            "etabs_scaffold_native_plugin" => _h.ScaffoldNativePlugin(Str(a, "plugin_name"), Str(a, "output_dir"), Str(a, "description"), Str(a, "ui_framework", "NativeWpf"), Bool(a, "include_standalone_launcher", true), OptStr(a, "target_version"), Bool(a, "overwrite", false), Str(a, "template", "summary")),
            "etabs_build_and_verify_plugin" => _h.BuildAndVerifyPlugin(Str(a, "project_path"), Str(a, "configuration", "Release"), OptStr(a, "api_dll_path"), OptStr(a, "target_version")),
            "etabs_get_plugin_dev_guide" => _h.GetPluginDevGuide(),
            "etabs_wpfui_list_controls" => _h.WpfUiListControls(Str(a, "category"), Str(a, "search")),
            "etabs_wpfui_get_snippet" => _h.WpfUiGetSnippet(Str(a, "pattern")),

            _ => JsonSerializer.Serialize(new { status = "error", error = $"Unknown tool '{name}'." })
        };

        return JsonResult(id, new
        {
            content = new[] { new { type = "text", text = payload } },
            isError = payload.Contains("\"status\":\"error\"", StringComparison.Ordinal)
        });
    }

    public static object[] BuildToolList()
    {
        static object T(string name, string desc, object? props = null, string[]? required = null) =>
            McpRequest.IsPluginTool(name)
                ? new { name, description = desc, inputSchema = new { type = "object", properties = props ?? new { }, required = required ?? [], additionalProperties = false } }
                : required is { Length: > 0 }
                ? new { name, description = desc, inputSchema = new { type = "object", properties = props ?? new { }, required } }
                : new { name, description = desc, inputSchema = new { type = "object", properties = props ?? new { } } };

        object S = new { type = "string" };
        object N = new { type = "number" };
        object I = new { type = "integer" };
        object B = new { type = "boolean" };
        object AS = new { type = "array", items = new { type = "string" } };
        object AN = new { type = "array", items = new { type = "number" } };
        object AB = new { type = "array", items = new { type = "boolean" } };

        return new[]
        {
            // Model Control (7)
            T("etabs_connect", "Safely attach to a running CSI ETABS v22/v23/v24 instance (or optionally launch a specific installed version). Never closes ETABS on shutdown.", new { attach_to_existing = B, launch_if_needed = B, version = S, program_path = S }),
            T("etabs_get_status", "Get ETABS connection status, detected version (v22/v23/v24), installed versions, units, model filename, and lock state."),
            T("etabs_get_model_context", "Start engineering review here after explicit connect. Compact observed identity, inventory, stories, case status, solver and optional exact frame I/J evidence. No writes, no code approval. Repeat with expected_snapshot to reject changed observed context.",new {sample_limit=I,frame_ids=AS,expected_snapshot=S}),
            T("etabs_new_model", "Create a new ETABS model (blank, steel_deck, or grid_only) in the requested unit system.", new { units = S, template = S, num_stories = I, typical_story_height = N, bottom_story_height = N, num_bays_x = I, num_bays_y = I, bay_width_x = N, bay_width_y = N, version = S }),
            T("etabs_open_model", "Open an existing ETABS model (.edb) file.", new { file_path = S, version = S }, new[] { "file_path" }),
            T("etabs_save_model", "Save the current ETABS model.", new { file_path = S }),
            T("etabs_close_model", "Close the current model into a blank model without exiting ETABS.", new { save_first = B }),
            T("etabs_set_units", "Set active ETABS display units (e.g. kN_m_C, kN_mm_C, kip_ft_F).", new { units = S }, new[] { "units" }),

            // Model Geometry (7)
            T("etabs_add_point", "Add a point (joint) object by coordinates.", new { x = N, y = N, z = N, name = S, csys = S }, new[] { "x", "y", "z" }),
            T("etabs_add_frame", "Add a frame object (beam, column, brace) by start/end coordinates.", new { x1 = N, y1 = N, z1 = N, x2 = N, y2 = N, z2 = N, prop_name = S, name = S, csys = S }, new[] { "x1", "y1", "z1", "x2", "y2", "z2" }),
            T("etabs_add_area", "Add an area object (slab, wall, deck) by corner coordinates.", new { x_coords = AN, y_coords = AN, z_coords = AN, prop_name = S, name = S, csys = S }, new[] { "x_coords", "y_coords", "z_coords" }),
            T("etabs_get_all_points", "List all point objects and their Cartesian coordinates."),
            T("etabs_get_all_frames", "List all frame objects with connectivity and assigned section."),
            T("etabs_get_all_areas", "List all area objects with corner points and assigned section."),
            T("etabs_delete_object", "Delete a named point, frame, area, or link object.", new { object_type = S, name = S }, new[] { "object_type", "name" }),

            // Stories & Grids (4)
            T("etabs_get_stories", "Get all story definitions (elevations, heights, master/similar).", null),
            T("etabs_set_stories", "Define building stories from bottom to top (ETABS v22/v23/v24 SetStories_2).", new { story_names = AS, story_heights = AN, bottom_elevation = N }, new[] { "story_names", "story_heights" }),
            T("etabs_get_grid_systems", "List all grid system names in the model."),
            T("etabs_set_grid_system", "Define or modify a Cartesian grid system (SetGridSysCartesian_1).", new { name = S, x_spacings = AN, y_spacings = AN, x_grid_ids = AS, y_grid_ids = AS, origin_x = N, origin_y = N, rotation_deg = N }, new[] { "name", "x_spacings", "y_spacings" }),

            // Properties (7)
            T("etabs_define_material", "Define a material property (Concrete, Steel, Rebar, etc.).", new { name = S, material_type = S, region = S, standard = S, grade = S }, new[] { "name" }),
            T("etabs_get_materials", "List all defined materials and their types."),
            T("etabs_define_frame_section", "Define a frame section (Rectangular, Circular, I, Tee, Channel, Box, Pipe).", new { name = S, material = S, shape = S, depth = N, width = N, flange_width_top = N, flange_thickness_top = N, web_thickness = N, flange_width_bot = N, flange_thickness_bot = N }, new[] { "name", "material" }),
            T("etabs_get_frame_sections", "List all defined frame section names."),
            T("etabs_define_area_section", "Define a Slab or Wall area section (Shell-Thin=1, Shell-Thick=2, Membrane=3, Shell-Layered=6).", new { name = S, material = S, section_type = S, thickness = N, shell_type = I, area_kind = S }, new[] { "name", "material" }),
            T("etabs_get_area_sections", "List all defined area section names."),
            T("etabs_define_rebar", "Report ETABS OAPI read-only rebar definition limitation.", new { name = S, area = N, diameter = N }, new[] { "name", "area", "diameter" }),

            // Assignments (6)
            T("etabs_assign_frame_section", "Assign a frame section to a frame or group.", new { name = S, section_name = S, item_type = S }, new[] { "name", "section_name" }),
            T("etabs_assign_frame_releases", "Set 6-DOF end releases [P, V2, V3, T, M2, M3] on a frame.", new { name = S, start_release = AB, end_release = AB, item_type = S }, new[] { "name" }),
            T("etabs_assign_area_section", "Assign an area section to an area or group.", new { name = S, section_name = S, item_type = S }, new[] { "name", "section_name" }),
            T("etabs_assign_diaphragm", "Assign a diaphragm constraint to an area object.", new { name = S, diaphragm_name = S }, new[] { "name", "diaphragm_name" }),
            T("etabs_assign_pier_label", "Assign a pier label to an area (wall) or frame.", new { name = S, pier_name = S, item_type = S, object_type = S }, new[] { "name", "pier_name" }),
            T("etabs_assign_spandrel_label", "Assign a spandrel label to an area or frame.", new { name = S, spandrel_name = S, item_type = S, object_type = S, is_multi_story = B }, new[] { "name", "spandrel_name" }),

            // Stiffness Modifiers (3)
            T("etabs_assign_frame_stiffness_modifiers", "Apply verified 8-element ACI 318 / IS 456 / IS 16700 stiffness modifiers to ETABS frames.", new { names = AS, group = S, preset = S, area = N, as2 = N, as3 = N, torsion = N, m2 = N, m3 = N, mass = N, weight = N }),
            T("etabs_assign_area_stiffness_modifiers", "Apply verified 10-element ACI 318 / IS 456 / IS 16700 stiffness modifiers to ETABS walls/slabs.", new { names = AS, group = S, preset = S, f11 = N, f22 = N, f12 = N, m11 = N, m22 = N, m12 = N, v13 = N, v23 = N, mass = N, weight = N }),
            T("etabs_apply_aci_stiffness_modifiers", "One-shot ACI/IS stiffness modifiers across beams, columns, walls, and slabs.", new { beam_names = AS, column_names = AS, wall_names = AS, slab_names = AS, beam_group = S, column_group = S, wall_group = S, slab_group = S, beam_preset = S, column_preset = S, wall_preset = S, slab_preset = S }),

            // Loads (7)
            T("etabs_define_load_pattern", "Define a load pattern (Dead, Live, Wind, Quake, etc.).", new { name = S, load_type = S, self_weight_multiplier = N }, new[] { "name" }),
            T("etabs_get_load_patterns", "List all defined load patterns."),
            T("etabs_define_load_case", "Define a LinearStatic, Modal, ResponseSpectrum, or NonlinearStatic load case.", new { name = S, case_type = S, modal_case = S }, new[] { "name" }),
            T("etabs_define_load_combo", "Define a load combination with case names and scale factors.", new { name = S, combo_type = I, load_names = AS, scale_factors = AN }, new[] { "name" }),
            T("etabs_assign_point_load", "Assign point forces/moments to a joint.", new { name = S, load_pattern = S, f1 = N, f2 = N, f3 = N, m1 = N, m2 = N, m3 = N, replace = B, item_type = S }, new[] { "name", "load_pattern" }),
            T("etabs_assign_frame_load", "Assign uniform or trapezoidal distributed load to a frame.", new { name = S, load_pattern = S, w1 = N, w2 = N, dir = I, dist_1 = N, dist_2 = N, rel_dist = B, replace = B, item_type = S }, new[] { "name", "load_pattern", "w1", "w2" }),
            T("etabs_assign_area_load", "Assign uniform surface load to an area.", new { name = S, load_pattern = S, value = N, dir = I, replace = B, item_type = S }, new[] { "name", "load_pattern", "value" }),

            // Analysis (4)
            T("etabs_run_analysis", "Run structural analysis for all active load cases."),
            T("etabs_get_analysis_status", "Get run status of every analysis case."),
            T("etabs_set_active_dof", "Set active 6 DOFs for analysis.", new { u1 = B, u2 = B, u3 = B, r1 = B, r2 = B, r3 = B }),
            T("etabs_delete_results", "Delete analysis results and unlock the model.", new { case_name = S, delete_all = B }),

            // Results (5)
            T("etabs_setup_results", "Select load cases and combinations for result extraction.", new { case_names = AS, combo_names = AS }),
            T("etabs_get_joint_displacements", "Extract joint displacements (U1..R3).", new { name = S, item_type = S }, new[] { "name" }),
            T("etabs_get_joint_reactions", "Extract support reactions (F1..M3).", new { name = S, item_type = S }, new[] { "name" }),
            T("etabs_get_frame_forces", "Extract frame internal forces (P, V2, V3, T, M2, M3).", new { name = S, item_type = S }, new[] { "name" }),
            T("etabs_get_base_reactions", "Extract global base reactions."),

            // Seismic (7)
            T("etabs_define_modal_case", "Define Eigenvector or Ritz modal analysis case.", new { case_name = S, modal_type = S, max_modes = I, min_modes = I, shift_value = N }),
            T("etabs_define_response_spectrum", "Define multi-directional Response Spectrum (RSA) load case (U1/U2/U3 with 0 deg angle).", new { case_name = S, modal_case = S, direction_x = B, direction_y = B, direction_z = B, scale_x = N, scale_y = N, scale_z = N, modal_combo = S, dir_combo = S, ecc_ratio = N, func_name_x = S, func_name_y = S, func_name_z = S }, new[] { "case_name" }),
            T("etabs_get_modal_results", "Extract modal periods, frequencies, and IS 1893 90% mass participation check.", new { modal_case = S }),
            T("etabs_get_story_drifts", "Extract and strictly validate story drift ratios against 0.004h.", new { case_or_combo = S, load_case = S, direction = S, check_is1893 = B }),
            T("etabs_get_story_forces", "Extract storey shear and overturning moments from Story Forces table.", new { case_or_combo = S }),
            T("etabs_set_is1893_seismic_params", "Compute IS 1893:2016 seismic scale factor SF = Z*I*g/(2R).", new { load_case_x = S, load_case_y = S, zone = S, importance_factor = N, response_reduction = N, soil_type = S, damping_ratio = N, structure_type = S, modal_case = S, apply_scale_to_rsa = B }, new[] { "load_case_x", "load_case_y" }),
            T("etabs_check_is1893_drift", "Verify complete X and Y story drifts against IS 1893:2016 Cl. 7.11.1 (0.004h).", new { rsa_case_x = S, rsa_case_y = S, load_case_x = S, load_case_y = S, story_heights_m = new { type = "object" } }),

            // Design (4)
            T("etabs_run_steel_design", "Run steel frame design check."),
            T("etabs_run_concrete_design", "Run concrete frame design check."),
            T("etabs_get_design_results_summary", "Extract Steel or Concrete column design summary results.", new { design_type = S, name = S, item_type = S }, new[] { "design_type" }),
            T("etabs_set_design_code", "Set Steel or Concrete design code name.", new { design_type = S, code_name = S }, new[] { "design_type", "code_name" }),

            // Database Tables (4)
            T("etabs_get_available_tables", "List all ETABS database tables (key, name, import type, is_empty)."),
            T("etabs_get_table_data", "Read rows of any ETABS database table.", new { table_key = S, group_name = S, table_response = new { type = "object", description = "Opt in: mode=summary for field keys/units or mode=rows for positional pages. Omit for legacy detail.", properties = new { mode = S, fields = new { type = "array", items = S }, offset = new { type = "integer" }, limit = new { type = "integer" }, snapshot = S } } }, new[] { "table_key" }),
            T("etabs_set_table_data", "Stage interactive edits for an ETABS database table.", new { table_key = S, fields = AS, data_rows = new { type = "array", items = AS } }, new[] { "table_key", "fields", "data_rows" }),
            T("etabs_apply_table_edits", "Apply staged interactive database table edits.", new { fill_import_log = B }),

            // Selection (4)
            T("etabs_select_objects", "Select a point, frame, area, or link in the ETABS UI.", new { name = S, object_type = S, clear_previous = B }, new[] { "name" }),
            T("etabs_get_selected", "List currently selected objects in ETABS."),
            T("etabs_define_group", "Define a named ETABS group (13-arg SetGroup).", new { group_name = S, color = I, specified_for_selection = B, specified_for_section_cut = B, specified_for_steel_design = B, specified_for_concrete_design = B }, new[] { "group_name" }),
            T("etabs_add_to_group", "Add or remove an object from a named group.", new { name = S, group_name = S, object_type = S, remove = B }, new[] { "name", "group_name" }),

            // Generic API (1)
            T("etabs_call_api", "Guarded escape hatch to invoke any public ETABS SapModel COM method (blocks ApplicationExit and private/dunder traversal).", new { interface_path = S, method_name = S, arguments = new { type = "array" } }, new[] { "method_name" }),

            // Native CSI ETABS Plugin Authoring & Merged WPF-UI (lepoco/wpfui) GUI Tools (7)
            T("etabs_inspect_oapi_dll", "Reflect on local ETABSv1.dll metadata to get exact C# signatures, parameter names, ref/out modifiers, and enum values. Pass query for ranked API search, library=common for installed CSiAPIv1, offset and max_types to page. Version is an installed major.", new { type_filter = S, method_filter = S, version = S, dll_path = S, max_types = I, max_methods_per_type = I, query = S, library = new { type = "string", @enum = new[] { "product", "common" } }, offset = I }),
            T("etabs_inspect_table_schema", "Inspect exact DatabaseTables field keys, units, importability, and sample rows from the open ETABS model to write bug-free plugin table parsers.", new { table_key = S, include_sample_rows = B, sample_row_count = I }, new[] { "table_key" }),
            T("etabs_scaffold_native_plugin", "Scaffold a complete native .NET 8 CSI ETABS cPluginContract plugin using styled NativeWpf (default native candidate), WpfUi (standalone only), or Headless mode + optional standalone launcher. Requires starting the MCP server with --plugin-workspace <dir> (omitted by default installers). Note: loads, modification, design, and optimization templates are read-only model-inventory stubs only.", new { plugin_name = S, output_dir = S, description = S, ui_framework = S, include_standalone_launcher = B, target_version = S, overwrite = B, template = new { type = "string", description = "summary (model summary), model-audit (ETABS audit), results/dashboard/report (read-only Base Reactions previews), or loads/modification/design/optimization (read-only model-inventory stubs that list data only and do not generate loads, modify models, design, or optimize).", @enum = new[] { "summary", "model-audit", "results", "dashboard", "report", "loads", "modification", "design", "optimization" } } }, new[] { "plugin_name", "output_dir" }),
            T("etabs_build_and_verify_plugin", "Compile a native CSI ETABS plugin .csproj via dotnet build and verify x64 target, ETABSv1.cPluginContract, dependency isolation, .deps.json, and Private=false hygiene. Requires restarting the MCP server with --plugin-workspace <dir> and --trusted-plugin-project <csproj> (omitted by default installers) and .NET SDK 8.0.300+ (or .NET 10 SDK) for MSBuild -getResultOutputFile.", new { project_path = S, configuration = S, api_dll_path = S, target_version = S }, new[] { "project_path" }),
            T("etabs_get_plugin_dev_guide", "Return verified CSI ETABS .NET 8 native WPF architecture rules, no-App.xaml theme injection, cPluginContract signatures, and OAPI pitfalls."),
            T("etabs_wpfui_list_controls", "Search the merged WPF-UI (lepoco/wpfui 4.3.0) Fluent Design control catalog for building ETABS plugin GUIs (FluentWindow, NavigationView, NumberBox, DataGrid, InfoBar, Card, etc.).", new { category = S, search = S }),
            T("etabs_wpfui_get_snippet", "Return verified WPF-UI (lepoco/wpfui 4.3.0) XAML + C# GUI snippets for standalone ETABS GUI development; native host uses NativeWpf (patterns: fluent_window_host, engineering_input_card, results_datagrid_panel, navigation_sidebar, theme_switcher).", new { pattern = S }, new[] { "pattern" })
        };
    }

    private static string Str(JsonObject a, string key, string def = "") => a[key]?.GetValue<string>() ?? def;
    private static string? OptStr(JsonObject a, string key) => a[key]?.GetValue<string>();
    private static int Int(JsonObject a, string key, int def = 0) => a[key] is null ? def : a[key]!.GetValue<int>();
    private static double Dbl(JsonObject a, string key, double def = 0.0) => a[key] is null ? def : a[key]!.GetValue<double>();
    private static double? OptDbl(JsonObject a, string key) => a[key] is null ? null : a[key]!.GetValue<double>();
    private static bool Bool(JsonObject a, string key, bool def = false) => a[key] is null ? def : a[key]!.GetValue<bool>();

    private static List<string>? StrList(JsonObject a, string key) =>
        a[key] is JsonArray arr ? arr.Select(x => x?.GetValue<string>() ?? "").ToList() : null;

    private static List<double> DblList(JsonObject a, string key) =>
        a[key] is JsonArray arr ? arr.Select(x => x is null ? 0.0 : x.GetValue<double>()).ToList() : new List<double>();

    private static List<bool>? BoolList(JsonObject a, string key) =>
        a[key] is JsonArray arr ? arr.Select(x => x is not null && x.GetValue<bool>()).ToList() : null;

    private static List<IReadOnlyList<string>> StrGrid(JsonObject a, string key)
    {
        var grid = new List<IReadOnlyList<string>>();
        if (a[key] is JsonArray rows)
            foreach (var row in rows)
                if (row is JsonArray rArr)
                    grid.Add(rArr.Select(x => x?.GetValue<string>() ?? "").ToList());
        return grid;
    }

    private static Dictionary<string, double>? ReadDoubleMap(JsonNode? n)
    {
        if (n is not JsonObject obj) return null;
        var map = new Dictionary<string, double>();
        foreach (var kv in obj)
            if (kv.Value is not null) map[kv.Key] = kv.Value.GetValue<double>();
        return map;
    }

    private static object?[] ReadArgArray(JsonNode? n)
    {
        if (n is not JsonArray arr) return Array.Empty<object?>();
        return arr.Select<JsonNode?, object?>(x => x switch
        {
            null => null,
            JsonValue v when v.TryGetValue(out bool b) => b,
            JsonValue v when v.TryGetValue(out long l) => l,
            JsonValue v when v.TryGetValue(out double d) => d,
            JsonValue v when v.TryGetValue(out string? s) => s,
            _ => x.ToJsonString()
        }).ToArray();
    }

    private static string JsonResult(JsonNode id, object result) =>
        JsonSerializer.Serialize(new { jsonrpc = "2.0", id, result });

    private static string JsonError(JsonNode? id, int code, string message) =>
        JsonSerializer.Serialize(new { jsonrpc = "2.0", id, error = new { code, message } });
}
