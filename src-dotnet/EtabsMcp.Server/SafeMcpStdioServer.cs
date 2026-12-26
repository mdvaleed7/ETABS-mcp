using System.Text.Json;
using System.Text.Json.Nodes;

namespace EtabsMcp.Server;

/// <summary>
/// Pure .NET 8 JSON-RPC 2.0 MCP stdio server for CSI SAFE (v20–v24) slab, mat/raft,
/// isolated/combined footing, pile cap, post-tensioning, soil subgrade, and punching shear workflows.
/// Exposes 61 verified CSI SAFE tools (54 slab/foundation tools + 7 native CSI SAFE plugin & WPF-UI Fluent GUI builder tools).
/// </summary>
public sealed class SafeMcpStdioServer
{
    private readonly SafeToolHandlers _h;

    private readonly McpSafetyPolicy _safety;
    private readonly McpToolProfile _profile;

    public SafeMcpStdioServer(SafeToolHandlers handlers, McpSafetyPolicy? safety = null, McpToolProfile profile = McpToolProfile.All)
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
                    instructions = _safety.SafeTargetContextOnly ? "Exact startup SAFE22 PID/FDB witness: call safe_connect, safe_get_status, safe_get_model_context only. Model and output selections are read-only; no engineering PASS." : McpContext.Instructions("safe", _profile),
                    serverInfo = new { name = "csi-safe-mcp-dotnet", version = McpRequest.ServerVersion }
                }),
                "ping" => JsonResult(id, new { }),
                "tools/list" => JsonResult(id, new { tools = _safety.SafeTargetContextOnly ? BuildToolList().Where(t => JsonSerializer.SerializeToElement(t).GetProperty("name").GetString() is "safe_connect" or "safe_get_status" or "safe_get_model_context").ToArray() : McpContext.Filter(BuildToolList(), _profile) }),
                "resources/list" => McpContext.ValidResourceList(parameters)
                    ? JsonResult(id, McpContext.ListResources("safe", _profile))
                    : JsonError(id, -32602, "Invalid resource cursor or parameters"),
                "resources/templates/list" => McpContext.ValidResourceList(parameters)
                    ? JsonResult(id, new { resourceTemplates = Array.Empty<object>() })
                    : JsonError(id, -32602, "Invalid resource cursor or parameters"),
                "resources/read" => !McpContext.ValidResourceRead(parameters)
                    ? JsonError(id, -32602, "Invalid resource parameters")
                    : McpContext.ReadResource("safe", _profile, parameters) is { } resource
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
            // Session & Model Control (7)
            "safe_connect" => _h.Connect(Bool(a, "attach_to_existing", true), Bool(a, "launch_if_needed", false), OptStr(a, "version"), OptStr(a, "program_path")),
            "safe_get_status" => _h.GetStatus(),
            "safe_get_model_context" => a.Any(k=>k.Key is not ("sample_limit" or "area_ids" or "expected_snapshot")) ? McpSafetyPolicy.ErrorPayload("Unknown SAFE context argument.") : _h.GetModelContext(Int(a,"sample_limit",12),StrList(a,"area_ids"),OptStr(a,"expected_snapshot")),
            "safe_new_model" => _h.NewModel(Str(a, "units", "kN_m_C"), Str(a, "template", "blank"), Int(a, "num_bays_x", 3), Int(a, "num_bays_y", 3), Dbl(a, "bay_width_x", 6.0), Dbl(a, "bay_width_y", 6.0), Dbl(a, "story_height", 3.5), OptStr(a, "version")),
            "safe_open_model" => _h.OpenModel(Str(a, "file_path"), OptStr(a, "version")),
            "safe_save_model" => _h.SaveModel(Str(a, "file_path")),
            "safe_close_model" => _h.CloseModel(Bool(a, "save_first", false)),
            "safe_set_units" => _h.SetUnits(Str(a, "units")),

            // Materials & Slab / Foundation / Soil / Pile Properties (10)
            "safe_define_material" => _h.DefineMaterial(Str(a, "name"), Str(a, "material_type", "Concrete"), OptDbl(a, "elastic_modulus"), OptDbl(a, "poissons_ratio"), OptDbl(a, "thermal_coeff")),
            "safe_get_materials" => _h.GetMaterials(),
            "safe_define_slab_property" => _h.DefineSlabProperty(Str(a, "name"), Str(a, "material"), Dbl(a, "thickness"), Str(a, "slab_type", "Slab"), Str(a, "shell_type", "Shell-Thick"), OptDbl(a, "overall_depth"), OptDbl(a, "stem_width_top"), OptDbl(a, "stem_width_bot"), OptDbl(a, "rib_spacing_dir1"), OptDbl(a, "rib_spacing_dir2"), Int(a, "ribs_parallel_to", 1)),
            "safe_get_slab_properties" => _h.GetSlabProperties(),
            "safe_define_soil_subgrade" => _h.DefineSoilSubgrade(Str(a, "name"), Dbl(a, "vertical_subgrade_modulus_u3"), Str(a, "nonlinear_option", "CompressionOnly"), OptDbl(a, "lateral_stiffness_u1"), OptDbl(a, "lateral_stiffness_u2"), Str(a, "notes")),
            "safe_get_soil_subgrades" => _h.GetSoilSubgrades(),
            "safe_define_point_spring" => _h.DefinePointSpring(Str(a, "name"), Dbl(a, "kz"), Dbl(a, "kx"), Dbl(a, "ky"), Dbl(a, "rx"), Dbl(a, "ry"), Dbl(a, "rz"), Str(a, "csys", "Global")),
            "safe_get_point_springs" => _h.GetPointSprings(),
            "safe_define_line_spring" => _h.DefineLineSpring(Str(a, "name"), Dbl(a, "u3_vertical"), Dbl(a, "u1_longitudinal"), Dbl(a, "u2_transverse"), Dbl(a, "r1_rotational"), Str(a, "nonlinear_option_2", "Linear"), Str(a, "nonlinear_option_3", "CompressionOnly")),
            "safe_define_frame_section" => _h.DefineFrameSection(Str(a, "name"), Str(a, "material"), Str(a, "shape", "Rectangular"), Dbl(a, "depth", 0.5), Dbl(a, "width", 0.5)),

            // Geometry, Openings, Supports, Springs & Cracked Modifiers (11)
            "safe_add_slab_area" => _h.AddSlabArea(DblList(a, "x_coords"), DblList(a, "y_coords"), OptDblList(a, "z_coords"), Str(a, "prop_name", "Default"), Str(a, "name"), OptStr(a, "soil_subgrade_prop"), Str(a, "csys", "Global")),
            "safe_add_opening" => _h.AddOpening(OptDblList(a, "x_coords"), OptDblList(a, "y_coords"), OptDblList(a, "z_coords"), Str(a, "existing_area_name"), Str(a, "name"), Str(a, "csys", "Global")),
            "safe_add_point" => _h.AddPoint(Dbl(a, "x"), Dbl(a, "y"), Dbl(a, "z"), Str(a, "name"), OptStr(a, "point_spring_prop"), Str(a, "csys", "Global")),
            "safe_add_frame" => _h.AddFrame(Dbl(a, "x1"), Dbl(a, "y1"), Dbl(a, "z1"), Dbl(a, "x2"), Dbl(a, "y2"), Dbl(a, "z2"), Str(a, "prop_name", "Default"), Str(a, "name"), Str(a, "csys", "Global")),
            "safe_get_all_areas" => _h.GetAllAreas(),
            "safe_get_all_points" => _h.GetAllPoints(),
            "safe_delete_object" => _h.DeleteObject(Str(a, "object_type"), Str(a, "name")),
            "safe_assign_soil_subgrade" => _h.AssignSoilSubgrade(Str(a, "area_name"), Str(a, "soil_subgrade_prop"), Str(a, "item_type", "Object")),
            "safe_assign_point_spring" => _h.AssignPointSpring(Str(a, "point_name"), Str(a, "point_spring_prop"), Str(a, "item_type", "Object")),
            "safe_assign_point_restraint" => _h.AssignPointRestraint(Str(a, "point_name"), Bool(a, "u1", true), Bool(a, "u2", true), Bool(a, "u3", true), Bool(a, "r1", false), Bool(a, "r2", false), Bool(a, "r3", false), Str(a, "item_type", "Object")),
            "safe_assign_slab_modifiers" => _h.AssignSlabModifiers(StrList(a, "names"), OptStr(a, "group"), OptStr(a, "preset"), OptDbl(a, "f11"), OptDbl(a, "f22"), OptDbl(a, "f12"), OptDbl(a, "m11"), OptDbl(a, "m22"), OptDbl(a, "m12"), OptDbl(a, "v13"), OptDbl(a, "v23"), OptDbl(a, "mass"), OptDbl(a, "weight")),

            // Loads & Nonlinear Uplift / Cracked Cases (6)
            "safe_define_load_pattern" => _h.DefineLoadPattern(Str(a, "name"), Str(a, "load_type", "Dead"), Dbl(a, "self_weight_multiplier")),
            "safe_define_load_case" => _h.DefineLoadCase(Str(a, "name"), Str(a, "case_type", "NonlinearStatic"), StrList(a, "load_patterns"), OptDblList(a, "scale_factors")),
            "safe_define_load_combo" => _h.DefineLoadCombo(Str(a, "name"), Int(a, "combo_type", 0), StrList(a, "load_names"), OptDblList(a, "scale_factors")),
            "safe_assign_area_load" => _h.AssignAreaLoad(Str(a, "name"), Str(a, "load_pattern"), Dbl(a, "value"), Int(a, "dir", 6), Bool(a, "replace", true), Str(a, "item_type", "Object")),
            "safe_assign_point_load" => _h.AssignPointLoad(Str(a, "name"), Str(a, "load_pattern"), Dbl(a, "f1"), Dbl(a, "f2"), Dbl(a, "f3"), Dbl(a, "m1"), Dbl(a, "m2"), Dbl(a, "m3"), Bool(a, "replace", true), Str(a, "item_type", "Object")),
            "safe_assign_frame_load" => _h.AssignFrameLoad(Str(a, "name"), Str(a, "load_pattern"), Dbl(a, "w1"), Dbl(a, "w2"), Int(a, "dir", 10), Dbl(a, "dist_1", 0.0), Dbl(a, "dist_2", 1.0), Bool(a, "rel_dist", true), Bool(a, "replace", true), Str(a, "item_type", "Object")),

            // Analysis, Slab/Foundation Design & Checks (13)
            "safe_run_analysis" => _h.RunAnalysis(),
            "safe_get_analysis_status" => _h.GetAnalysisStatus(),
            "safe_delete_results" => _h.DeleteResults(Str(a, "case_name"), Bool(a, "delete_all", true)),
            "safe_setup_results" => _h.SetupResults(StrList(a, "case_names"), StrList(a, "combo_names")),
            "safe_check_slab_deflection" => _h.CheckSlabDeflection(Str(a, "name", "ALL"), Str(a, "item_type", "Group"), OptStr(a, "case_or_combo"), OptDbl(a, "span_length"), OptDbl(a, "span_limit_divisor"), OptDbl(a, "max_allowable_deflection")),
            "safe_get_area_forces" => _h.GetAreaForces(Str(a, "name"), Str(a, "item_type", "Object"), OptStr(a, "case_or_combo"), Int(a, "max_rows", 200)),
            "safe_check_pile_reactions" => _h.CheckPileReactions(Str(a, "name", "ALL"), Str(a, "item_type", "Group"), OptStr(a, "case_or_combo"), OptDbl(a, "allowable_compression"), OptDbl(a, "allowable_tension")),
            "safe_get_base_reactions" => _h.GetBaseReactions(),
            "safe_check_soil_bearing" => _h.CheckSoilBearing(OptDbl(a, "allowable_sbc"), Str(a, "table_key_override"), Str(a, "group_name")),
            "safe_check_punching_shear" => _h.CheckPunchingShear(Dbl(a, "max_allowed_ratio", 1.0), Str(a, "table_key_override"), Str(a, "group_name")),
            "safe_run_slab_design" => _h.RunSlabDesign(),
            "safe_get_slab_design_results" => _h.GetSlabDesignResults(Int(a, "max_rows", 300)),
            "safe_get_design_strips" => _h.GetDesignStrips(),
            "safe_set_design_code" => _h.SetDesignCode(Str(a, "code_name")),
            "safe_get_tendons" => _h.GetTendons(),

            // Database Tables & Guarded Raw API (5)
            "safe_get_available_tables" => _h.GetAvailableTables(Str(a, "filter_keyword")),
            "safe_get_table_data" => _h.GetTableData(Str(a, "table_key"), Str(a, "group_name"), a["table_response"] as JsonObject),
            "safe_set_table_data" => _h.SetTableData(Str(a, "table_key"), StrList(a, "fields") ?? new(), StrGrid(a, "data_rows")),
            "safe_apply_table_edits" => _h.ApplyTableEdits(Bool(a, "fill_import_log", true)),
            "safe_call_api" => _h.CallRawApi(Str(a, "interface_path"), Str(a, "method_name"), ReadArgArray(a["arguments"])),

            // Native CSI SAFE Plugin Authoring & Merged WPF-UI (lepoco/wpfui) GUI Tools (7)
            "safe_inspect_oapi_dll" => _h.InspectOapiDll(Str(a, "type_filter", "cPlugin"), Str(a, "method_filter"), OptStr(a, "version"), OptStr(a, "dll_path"), Int(a, "max_types", 20), Int(a, "max_methods_per_type", 40), OptStr(a, "query"), Str(a, "library", "product"), Int(a, "offset", 0)),
            "safe_inspect_table_schema" => _h.InspectTableSchema(Str(a, "table_key"), Bool(a, "include_sample_rows", true), Int(a, "sample_row_count", 5)),
            "safe_scaffold_native_plugin" => _h.ScaffoldNativePlugin(Str(a, "plugin_name"), Str(a, "output_dir"), Str(a, "description"), Str(a, "ui_framework", "NativeWpf"), Bool(a, "include_standalone_launcher", true), OptStr(a, "target_version"), Bool(a, "overwrite", false), Str(a, "template", "summary")),
            "safe_build_and_verify_plugin" => _h.BuildAndVerifyPlugin(Str(a, "project_path"), Str(a, "configuration", "Release"), OptStr(a, "api_dll_path"), OptStr(a, "target_version")),
            "safe_get_plugin_dev_guide" => _h.GetPluginDevGuide(),
            "safe_wpfui_list_controls" => _h.WpfUiListControls(Str(a, "category"), Str(a, "search")),
            "safe_wpfui_get_snippet" => _h.WpfUiGetSnippet(Str(a, "pattern")),

            _ => JsonSerializer.Serialize(new { status = "error", error = $"Unknown CSI SAFE tool '{name}'." })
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

        return new[]
        {
            // Session & Model Control (7)
            T("safe_connect", "Safely attach to a running CSI SAFE v20–v24 instance (CSI.SAFE.API.ETABSObject) or optionally launch an installed SAFE version. Never closes SAFE on shutdown.", new { attach_to_existing = B, launch_if_needed = B, version = S, program_path = S }),
            T("safe_get_status", "Get CSI SAFE connection status, detected version, installed SAFE versions, active .FDB file, lock state, and units."),
            T("safe_get_model_context", "Compact observed SAFE22 model, inventories, case status, soil definitions and optional exact area corners/slab/spring evidence. Explicit connect first; no writes or design approval.", new { sample_limit=I, area_ids=AS, expected_snapshot=S }),
            T("safe_new_model", "Create a new blank or grid-only CSI SAFE model in the requested units.", new { units = S, template = S, num_bays_x = I, num_bays_y = I, bay_width_x = N, bay_width_y = N, story_height = N, version = S }),
            T("safe_open_model", "Open an existing CSI SAFE (.FDB) slab or foundation model.", new { file_path = S, version = S }, new[] { "file_path" }),
            T("safe_save_model", "Save the current CSI SAFE (.FDB) model.", new { file_path = S }),
            T("safe_close_model", "Close the current model into a blank model without exiting CSI SAFE.", new { save_first = B }),
            T("safe_set_units", "Set active CSI SAFE display units (e.g. kN_m_C, kN_mm_C, kip_ft_F).", new { units = S }, new[] { "units" }),

            // Materials & Slab / Foundation / Soil / Pile Properties (10)
            T("safe_define_material", "Define Concrete, Rebar, Steel, or Tendon material (optionally with E, nu, alpha via SetMPIsotropic).", new { name = S, material_type = S, elastic_modulus = N, poissons_ratio = N, thermal_coeff = N }, new[] { "name" }),
            T("safe_get_materials", "List all defined materials and their types in SAFE."),
            T("safe_define_slab_property", "Define Slab (0), Drop (1), Ribbed (3), Waffle (4), Mat (5), or Footing (6) section with verified SAFEv1 eSlabType & eShellType.", new { name = S, material = S, thickness = N, slab_type = S, shell_type = S, overall_depth = N, stem_width_top = N, stem_width_bot = N, rib_spacing_dir1 = N, rib_spacing_dir2 = N, ribs_parallel_to = I }, new[] { "name", "material", "thickness" }),
            T("safe_get_slab_properties", "List all defined slab, drop, mat, footing, ribbed, and waffle properties."),
            T("safe_define_soil_subgrade", "Define Winkler soil subgrade modulus ks (PropAreaSpring.SetAreaSpringProp) with verified NonlinearOption3: CompressionOnly (1, default), Linear (0), or TensionOnly (2).", new { name = S, vertical_subgrade_modulus_u3 = N, nonlinear_option = S, lateral_stiffness_u1 = N, lateral_stiffness_u2 = N, notes = S }, new[] { "name", "vertical_subgrade_modulus_u3" }),
            T("safe_get_soil_subgrades", "List all defined area soil subgrade spring properties and their U1/U2/U3 stiffness & nonlinear mode."),
            T("safe_define_point_spring", "Define a 6-DOF pile / point spring property (PropPointSpring.SetPointSpringProp).", new { name = S, kz = N, kx = N, ky = N, rx = N, ry = N, rz = N, csys = S }, new[] { "name", "kz" }),
            T("safe_get_point_springs", "List all defined point/pile spring property names."),
            T("safe_define_line_spring", "Define a line spring for grade beams, strip footings, or walls (PropLineSpring.SetLineSpringProp).", new { name = S, u3_vertical = N, u1_longitudinal = N, u2_transverse = N, r1_rotational = N, nonlinear_option_2 = S, nonlinear_option_3 = S }, new[] { "name", "u3_vertical" }),
            T("safe_define_frame_section", "Define Rectangular or Circular column, pedestal, or grade beam section.", new { name = S, material = S, shape = S, depth = N, width = N }, new[] { "name", "material" }),

            // Geometry, Openings, Supports, Springs & Cracked Modifiers (11)
            T("safe_add_slab_area", "Add a slab, mat/raft, footing, or drop panel area polygon (and optionally assign soil subgrade immediately).", new { x_coords = AN, y_coords = AN, z_coords = AN, prop_name = S, name = S, soil_subgrade_prop = S, csys = S }, new[] { "x_coords", "y_coords" }),
            T("safe_add_opening", "Add a slab/mat opening polygon or mark an existing area as an opening (AreaObj.SetOpening).", new { x_coords = AN, y_coords = AN, z_coords = AN, existing_area_name = S, name = S, csys = S }),
            T("safe_add_point", "Add a point/joint for a column, pile, or concentrated load (optionally assigning a pile spring).", new { x = N, y = N, z = N, name = S, point_spring_prop = S, csys = S }, new[] { "x", "y" }),
            T("safe_add_frame", "Add a column, pedestal, or grade beam frame element by coordinates.", new { x1 = N, y1 = N, z1 = N, x2 = N, y2 = N, z2 = N, prop_name = S, name = S, csys = S }, new[] { "x1", "y1", "z1", "x2", "y2", "z2" }),
            T("safe_get_all_areas", "List all slab/mat/footing/drop areas with section, soil subgrade assignment, opening flag, and corner points."),
            T("safe_get_all_points", "List all points with Cartesian coordinates and assigned pile/point springs."),
            T("safe_delete_object", "Delete a point, area, frame, or link object.", new { object_type = S, name = S }, new[] { "object_type", "name" }),
            T("safe_assign_soil_subgrade", "Assign a soil subgrade spring property to a mat/footing area or group.", new { area_name = S, soil_subgrade_prop = S, item_type = S }, new[] { "area_name", "soil_subgrade_prop" }),
            T("safe_assign_point_spring", "Assign a pile/point spring property to a point or group.", new { point_name = S, point_spring_prop = S, item_type = S }, new[] { "point_name", "point_spring_prop" }),
            T("safe_assign_point_restraint", "Assign 6-DOF boundary restraints [u1,u2,u3,r1,r2,r3] to a point or group.", new { point_name = S, u1 = B, u2 = B, u3 = B, r1 = B, r2 = B, r3 = B, item_type = S }, new[] { "point_name" }),
            T("safe_assign_slab_modifiers", "Apply verified 10-element cracked stiffness modifiers (aci_slab, aci_flat_slab, aci_drop_panel, aci_mat_uls, aci_mat_sls, is456_slab, is16700_slab_uls, ec2_slab_cracked).", new { names = AS, group = S, preset = S, f11 = N, f22 = N, f12 = N, m11 = N, m22 = N, m12 = N, v13 = N, v23 = N, mass = N, weight = N }),

            // Loads & Nonlinear Uplift / Cracked Cases (6)
            T("safe_define_load_pattern", "Define a load pattern (Dead, SuperDead, Live, Wind, Quake, WaterloadPressure, Buoyancy, Settlement, Creep, Shrinkage, Prestress).", new { name = S, load_type = S, self_weight_multiplier = N }, new[] { "name" }),
            T("safe_define_load_case", "Define LinearStatic, NonlinearStatic (required for compression-only soil uplift!), or Modal load case with optional load patterns & scale factors.", new { name = S, case_type = S, load_patterns = AS, scale_factors = AN }, new[] { "name" }),
            T("safe_define_load_combo", "Define a ULS strength or SLS serviceability load combination.", new { name = S, combo_type = I, load_names = AS, scale_factors = AN }, new[] { "name" }),
            T("safe_assign_area_load", "Assign uniform gravity, surcharge, or hydrostatic uplift area pressure (dir=6 Global Z, dir=10 Gravity).", new { name = S, load_pattern = S, value = N, dir = I, replace = B, item_type = S }, new[] { "name", "load_pattern", "value" }),
            T("safe_assign_point_load", "Assign column axial load and biaxial moments [f1,f2,f3,m1,m2,m3] to a slab/footing/mat joint.", new { name = S, load_pattern = S, f1 = N, f2 = N, f3 = N, m1 = N, m2 = N, m3 = N, replace = B, item_type = S }, new[] { "name", "load_pattern" }),
            T("safe_assign_frame_load", "Assign uniform or trapezoidal wall/line load to a grade beam.", new { name = S, load_pattern = S, w1 = N, w2 = N, dir = I, dist_1 = N, dist_2 = N, rel_dist = B, replace = B, item_type = S }, new[] { "name", "load_pattern", "w1", "w2" }),

            // Analysis, Slab/Foundation Design & Engineering Checks (15)
            T("safe_run_analysis", "Run CSI SAFE finite-element analysis."),
            T("safe_get_analysis_status", "Get run status of every SAFE analysis case."),
            T("safe_delete_results", "Delete SAFE analysis results and unlock the model.", new { case_name = S, delete_all = B }),
            T("safe_setup_results", "Select load cases and combinations for SAFE result extraction.", new { case_names = AS, combo_names = AS }),
            T("safe_check_slab_deflection", "Extract vertical U3 deflections/settlements, compute differential settlement, and verify against L/divisor (e.g. L/240, L/250, L/360) or max_allowable_deflection.", new { name = S, item_type = S, case_or_combo = S, span_length = N, span_limit_divisor = N, max_allowable_deflection = N }),
            T("safe_get_area_forces", "Extract shell bending moments (M11, M22, M12, MMax, MMin), membrane forces, and out-of-plane shears (V13, V23, VMax).", new { name = S, item_type = S, case_or_combo = S, max_rows = I }, new[] { "name" }),
            T("safe_check_pile_reactions", "Extract pile/support reactions and verify every pile against allowable compression and tension uplift capacities.", new { name = S, item_type = S, case_or_combo = S, allowable_compression = N, allowable_tension = N }),
            T("safe_get_base_reactions", "Extract global equilibrium base reactions (FX..MZ)."),
            T("safe_check_soil_bearing", "Extract Soil Pressures table, check peak bearing pressure against allowable SBC (allowable_sbc), and detect soil tension/uplift separation.", new { allowable_sbc = N, table_key_override = S, group_name = S }),
            T("safe_check_punching_shear", "Extract Punching Shear design table, screen every column/drop-panel punching D/C ratio against 1.0, and report FAIL or N/C locations.", new { max_allowed_ratio = N, table_key_override = S, group_name = S }),
            T("safe_run_slab_design", "Run CSI SAFE concrete slab, mat, and footing flexural & shear design (DesignConcreteSlab.StartSlabDesign)."),
            T("safe_get_slab_design_results", "Extract strip-by-strip top/bottom flexural rebar, shear rebar, governing combos, and design status (GetSummaryResultsFlexureAndShear).", new { max_rows = I }),
            T("safe_get_design_strips", "List all design strips (Layer A/B) with station coordinates and tributary widths."),
            T("safe_set_design_code", "Set the active concrete design code (e.g. 'ACI 318-19', 'Indian IS 456:2000', 'Eurocode 2-2004').", new { code_name = S }, new[] { "code_name" }),
            T("safe_get_tendons", "List all post-tensioning (PT) tendons in the SAFE slab model."),

            // Database Tables & Guarded Raw API (5)
            T("safe_get_available_tables", "List all CSI SAFE database tables (optionally filtered by keyword, e.g. 'Punching', 'Soil', 'Strip').", new { filter_keyword = S }),
            T("safe_get_table_data", "Read rows of any CSI SAFE database table.", new { table_key = S, group_name = S, table_response = new { type = "object", description = "Opt in: mode=summary for field keys/units or mode=rows for positional pages. Omit for legacy detail.", properties = new { mode = S, fields = new { type = "array", items = S }, offset = new { type = "integer" }, limit = new { type = "integer" }, snapshot = S } } }, new[] { "table_key" }),
            T("safe_set_table_data", "Stage interactive edits for a CSI SAFE database table.", new { table_key = S, fields = AS, data_rows = new { type = "array", items = AS } }, new[] { "table_key", "fields", "data_rows" }),
            T("safe_apply_table_edits", "Apply staged interactive database table edits in CSI SAFE.", new { fill_import_log = B }),
            T("safe_call_api", "Guarded escape hatch to invoke any public CSI SAFE SapModel COM method (blocks ApplicationExit and private/dunder traversal).", new { interface_path = S, method_name = S, arguments = new { type = "array" } }, new[] { "method_name" }),

            // Native CSI SAFE Plugin Authoring & Merged WPF-UI (lepoco/wpfui) GUI Tools (7)
            T("safe_inspect_oapi_dll", "Reflect on local SAFEv1.dll metadata to get exact C# signatures, parameter names, ref/out modifiers, and enum values for native CSI SAFE plugin development. Pass query for ranked API search, library=common for installed CSiAPIv1, offset and max_types to page. Version is an installed major.", new { type_filter = S, method_filter = S, version = S, dll_path = S, max_types = I, max_methods_per_type = I, query = S, library = new { type = "string", @enum = new[] { "product", "common" } }, offset = I }),
            T("safe_inspect_table_schema", "Inspect exact DatabaseTables field keys, units, importability, and sample rows from the open SAFE model to write bug-free plugin table parsers.", new { table_key = S, include_sample_rows = B, sample_row_count = I }, new[] { "table_key" }),
            T("safe_scaffold_native_plugin", "Scaffold a complete native .NET 8 CSI SAFE cPluginContract plugin using styled NativeWpf (default native candidate), WpfUi (standalone only), or Headless mode + optional standalone launcher. Requires starting the MCP server with --plugin-workspace <dir> (omitted by default installers). Note: loads, modification, design, and optimization templates are read-only model-inventory stubs only.", new { plugin_name = S, output_dir = S, description = S, ui_framework = S, include_standalone_launcher = B, target_version = S, overwrite = B, template = new { type = "string", description = "summary (model summary), foundation-results (SAFE review), results/dashboard/report (read-only Base Reactions previews), or loads/modification/design/optimization (read-only model-inventory stubs that list data only and do not generate loads, modify models, design, or optimize).", @enum = new[] { "summary", "foundation-results", "results", "dashboard", "report", "loads", "modification", "design", "optimization" } } }, new[] { "plugin_name", "output_dir" }),
            T("safe_build_and_verify_plugin", "Compile a native CSI SAFE plugin .csproj via dotnet build and verify x64 target, SAFEv1.cPluginContract, dependency isolation, .deps.json, and Private=false hygiene. Requires restarting the MCP server with --plugin-workspace <dir> and --trusted-plugin-project <csproj> (omitted by default installers) and .NET SDK 8.0.300+ (or .NET 10 SDK) for MSBuild -getResultOutputFile.", new { project_path = S, configuration = S, api_dll_path = S, target_version = S }, new[] { "project_path" }),
            T("safe_get_plugin_dev_guide", "Return verified CSI SAFE .NET 8 native WPF architecture rules, no-App.xaml theme injection, cPluginContract signatures, and OAPI pitfalls."),
            T("safe_wpfui_list_controls", "Search the merged WPF-UI (lepoco/wpfui 4.3.0) Fluent Design control catalog for building SAFE slab/foundation plugin GUIs (FluentWindow, NavigationView, NumberBox, DataGrid, InfoBar, Card, etc.).", new { category = S, search = S }),
            T("safe_wpfui_get_snippet", "Return verified WPF-UI (lepoco/wpfui 4.3.0) XAML + C# GUI snippets for standalone SAFE GUI development; native host uses NativeWpf (patterns: fluent_window_host, engineering_input_card, results_datagrid_panel, navigation_sidebar, theme_switcher).", new { pattern = S }, new[] { "pattern" })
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

    private static List<double>? OptDblList(JsonObject a, string key) =>
        a[key] is JsonArray arr ? arr.Select(x => x is null ? 0.0 : x.GetValue<double>()).ToList() : null;

    private static List<IReadOnlyList<string>> StrGrid(JsonObject a, string key)
    {
        var grid = new List<IReadOnlyList<string>>();
        if (a[key] is JsonArray rows)
            foreach (var row in rows)
                if (row is JsonArray rArr)
                    grid.Add(rArr.Select(x => x?.GetValue<string>() ?? "").ToList());
        return grid;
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
