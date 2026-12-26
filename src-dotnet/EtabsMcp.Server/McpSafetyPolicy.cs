using System.Text.Json;
using System.Text.Json.Nodes;

namespace EtabsMcp.Server;

/// <summary>Startup policy; never accept capabilities from MCP tool arguments.</summary>
public sealed class McpSafetyPolicy
{
    private readonly string? _modelCopy;
    private readonly string? _pluginWorkspace;
    private readonly string? _trustedProject;
    private readonly bool _safeTargetContextOnly;

    private McpSafetyPolicy(string? modelCopy = null, string? pluginWorkspace = null, string? trustedProject = null, bool safeTargetContextOnly = false)
    {
        _modelCopy = modelCopy;
        _pluginWorkspace = pluginWorkspace;
        _trustedProject = trustedProject;
        _safeTargetContextOnly = safeTargetContextOnly;
    }

    public static McpSafetyPolicy ReadOnly { get; } = new();
    internal bool SafeTargetContextOnly => _safeTargetContextOnly;

    private static readonly HashSet<string> ReadTools = new(StringComparer.Ordinal)
    {
        "etabs_get_status",
        "etabs_get_model_context",
        "etabs_get_all_points",
        "etabs_get_all_frames",
        "etabs_get_all_areas",
        "etabs_get_stories",
        "etabs_get_grid_systems",
        "etabs_get_materials",
        "etabs_get_frame_sections",
        "etabs_get_area_sections",
        "etabs_get_load_patterns",
        "etabs_get_analysis_status",
        "etabs_get_joint_displacements",
        "etabs_get_joint_reactions",
        "etabs_get_frame_forces",
        "etabs_get_base_reactions",
        "etabs_get_modal_results",
        "etabs_get_story_drifts",
        "etabs_get_story_forces",
        "etabs_check_is1893_drift",
        "etabs_get_design_results_summary",
        "etabs_get_available_tables",
        "etabs_get_table_data",
        "etabs_get_selected",
        "etabs_inspect_table_schema",
        "etabs_get_plugin_dev_guide",
        "etabs_wpfui_list_controls",
        "etabs_wpfui_get_snippet",
        "safe_get_status",
        "safe_get_model_context",
        "safe_get_materials",
        "safe_get_slab_properties",
        "safe_get_soil_subgrades",
        "safe_get_point_springs",
        "safe_get_all_areas",
        "safe_get_all_points",
        "safe_get_analysis_status",
        "safe_check_slab_deflection",
        "safe_get_area_forces",
        "safe_check_pile_reactions",
        "safe_get_base_reactions",
        "safe_check_soil_bearing",
        "safe_check_punching_shear",
        "safe_get_slab_design_results",
        "safe_get_design_strips",
        "safe_get_tendons",
        "safe_get_available_tables",
        "safe_get_table_data",
        "safe_inspect_table_schema",
        "safe_get_plugin_dev_guide",
        "safe_wpfui_list_controls",
        "safe_wpfui_get_snippet",
    };

    private static readonly HashSet<string> ModelWrites = new(StringComparer.Ordinal)
    {
        "etabs_set_units",
        "etabs_add_point",
        "etabs_add_frame",
        "etabs_add_area",
        "etabs_delete_object",
        "etabs_set_stories",
        "etabs_set_grid_system",
        "etabs_define_material",
        "etabs_define_frame_section",
        "etabs_define_area_section",
        "etabs_define_rebar",
        "etabs_assign_frame_section",
        "etabs_assign_frame_releases",
        "etabs_assign_area_section",
        "etabs_assign_diaphragm",
        "etabs_assign_pier_label",
        "etabs_assign_spandrel_label",
        "etabs_assign_frame_stiffness_modifiers",
        "etabs_assign_area_stiffness_modifiers",
        "etabs_apply_aci_stiffness_modifiers",
        "etabs_define_load_pattern",
        "etabs_define_load_case",
        "etabs_define_load_combo",
        "etabs_assign_point_load",
        "etabs_assign_frame_load",
        "etabs_assign_area_load",
        "etabs_run_analysis",
        "etabs_set_active_dof",
        "etabs_delete_results",
        "etabs_setup_results",
        "etabs_define_modal_case",
        "etabs_define_response_spectrum",
        "etabs_set_is1893_seismic_params",
        "etabs_run_steel_design",
        "etabs_run_concrete_design",
        "etabs_set_design_code",
        "etabs_set_table_data",
        "etabs_apply_table_edits",
        "etabs_select_objects",
        "etabs_define_group",
        "etabs_add_to_group",
        "safe_set_units",
        "safe_define_material",
        "safe_define_slab_property",
        "safe_define_soil_subgrade",
        "safe_define_point_spring",
        "safe_define_line_spring",
        "safe_define_frame_section",
        "safe_add_slab_area",
        "safe_add_opening",
        "safe_add_point",
        "safe_add_frame",
        "safe_delete_object",
        "safe_assign_soil_subgrade",
        "safe_assign_point_spring",
        "safe_assign_point_restraint",
        "safe_assign_slab_modifiers",
        "safe_define_load_pattern",
        "safe_define_load_case",
        "safe_define_load_combo",
        "safe_assign_area_load",
        "safe_assign_point_load",
        "safe_assign_frame_load",
        "safe_run_analysis",
        "safe_delete_results",
        "safe_setup_results",
        "safe_run_slab_design",
        "safe_set_design_code",
        "safe_set_table_data",
        "safe_apply_table_edits",
    };

    internal static bool IsReviewRead(string name) => ReadTools.Contains(name);

    public static bool IsClassified(string name) => ReadTools.Contains(name) || ModelWrites.Contains(name) ||
        name is "etabs_new_model" or "etabs_open_model" or "etabs_save_model" or "etabs_close_model" or "safe_new_model" or "safe_open_model" or "safe_save_model" or "safe_close_model" or "etabs_connect" or "etabs_call_api" or "etabs_inspect_oapi_dll" or "etabs_scaffold_native_plugin" or "etabs_build_and_verify_plugin" or "safe_connect" or "safe_call_api" or "safe_inspect_oapi_dll" or "safe_scaffold_native_plugin" or "safe_build_and_verify_plugin";

    public static McpSafetyPolicy FromArguments(string[] args, bool safe)
    {
        string? model = null, workspace = null, project = null;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i++)
        {
            string option = args[i].ToLowerInvariant();
            if (option is not ("--write-model-copy" or "--plugin-workspace" or "--trusted-plugin-project"))
                continue;
            if (!seen.Add(option) || ++i >= args.Length)
                throw new ArgumentException($"Provide exactly one path for {option}.");
            string path = CanonicalLocalPath(args[i]);
            switch (option)
            {
                case "--write-model-copy":
                    string suffix = safe ? ".mcp-copy.fdb" : ".mcp-copy.edb";
                    if (!path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                        throw new ArgumentException($"Use a separate existing model copy named *{suffix}.");
                    model = path;
                    break;
                case "--plugin-workspace":
                    if (!Directory.Exists(path) || Directory.GetParent(path) is null)
                        throw new ArgumentException("The plugin workspace must be a dedicated existing folder.");
                    workspace = path;
                    break;
                case "--trusted-plugin-project":
                    if (!Path.GetExtension(path).Equals(".csproj", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                        throw new ArgumentException("The trusted plugin project must be an existing .csproj.");
                    project = path;
                    break;
            }
        }
        if (project is not null && (workspace is null || !Inside(workspace, project)))
            throw new ArgumentException("The reviewed plugin project must be inside the explicitly configured plugin workspace.");
        return new McpSafetyPolicy(model, workspace, project, SafeSessionTarget.Parse(args,safe) is not null);
    }

    public string? AuthorizeLegacy(string name, JsonObject arguments, Func<EtabsStatus> status)
    {
        if (_safeTargetContextOnly && name is not ("safe_connect" or "safe_get_status" or "safe_get_model_context")) return "Exact SAFE witness startup is context/status only; no model or output selection operations.";
        if (!IsClassified(name)) return $"Unknown or unclassified tool '{name}'.";
        if (name is "etabs_new_model" or "safe_new_model" or "etabs_open_model" or "safe_open_model" or
            "etabs_save_model" or "safe_save_model" or "etabs_close_model" or "safe_close_model")
            return "Open, create, save and close model files yourself in the CSI desktop application. MCP may not switch or save models.";
        if (name is "etabs_connect" or "safe_connect")
            return Flag(arguments, "launch_if_needed") || !Flag(arguments, "attach_to_existing", defaultValue: true) ||
                !string.IsNullOrWhiteSpace(StringArg(arguments, "program_path"))
                ? "MCP may only attach to a running CSI application. Launch it yourself." : null;
        if (name is "etabs_call_api" or "safe_call_api")
            return AllowRawRead(arguments) ? null : "Raw CSI calls are restricted to the explicitly allowed read-only metadata methods.";
        if (name is "etabs_inspect_oapi_dll" or "safe_inspect_oapi_dll")
            return !string.IsNullOrWhiteSpace(StringArg(arguments, "dll_path"))
                ? "Use the installed vendor API DLL. Caller-supplied assemblies are not loaded." : null;

        if (name is "etabs_scaffold_native_plugin" or "safe_scaffold_native_plugin")
            return AuthorizeScaffold(arguments);
        if (name is "etabs_build_and_verify_plugin" or "safe_build_and_verify_plugin")
            return AuthorizeBuild(arguments);
        if (ModelWrites.Contains(name)) return AuthorizeWrite(status);
        return null;
    }

    public string? AuthorizeWrite(Func<EtabsStatus> status)
    {
        if (_modelCopy is null)
            return "Model mutation is disabled. To opt in, start a separate server with --write-model-copy and manually open that dedicated copy.";
        try
        {
            _ = CanonicalLocalPath(_modelCopy);
            if (!File.Exists(_modelCopy)) return "The approved model copy no longer exists.";
            var model = status();
            if (!model.Connected || model.ModelIsLocked is not false || string.IsNullOrWhiteSpace(model.ModelFile))
                return "A connected, unlocked approved model copy is required.";
            string current = CanonicalLocalPath(model.ModelFile);
            return current.Equals(_modelCopy, StringComparison.OrdinalIgnoreCase)
                ? null : "CSI is not showing the approved model copy. No changes were made.";
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return "Could not verify the approved local model copy. No changes were made.";
        }
    }

    private string? AuthorizeScaffold(JsonObject args)
    {
        if (_pluginWorkspace is null || Flag(args, "overwrite"))
            return "Scaffolding requires starting the MCP server with --plugin-workspace <dir> (default installers omit it) and may not overwrite existing content.";
        try
        {
            string target = CanonicalLocalPath(StringArg(args, "output_dir"));
            return Inside(_pluginWorkspace, target) && !Directory.Exists(target) && !File.Exists(target)
                ? null : "Create scaffolds only in a new directory inside the approved workspace.";
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return "Scaffold output must be a normal local path inside the approved workspace.";
        }
    }

    private string? AuthorizeBuild(JsonObject args)
    {
        if (_pluginWorkspace is null || _trustedProject is null ||
            !string.IsNullOrWhiteSpace(StringArg(args, "api_dll_path")))
            return "Plugin build is disabled unless the MCP server is restarted with --plugin-workspace <dir> and --trusted-plugin-project <csproj> after reviewing the project (default installers omit both flags). Use the installed vendor DLL.";
        try
        {
            string target = CanonicalLocalPath(StringArg(args, "project_path"));
            return target.Equals(_trustedProject, StringComparison.OrdinalIgnoreCase) && Inside(_pluginWorkspace, target) && File.Exists(target)
                ? null : "Only the exact reviewed .csproj is approved for build.";
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return "Could not verify the reviewed local project path.";
        }
    }

    private static bool AllowRawRead(JsonObject args)
    {
        if (!string.IsNullOrEmpty(StringArg(args, "interface_path"))) return false;
        string? method = StringArg(args, "method_name");
        var parameters = args["arguments"] as JsonArray;
        if (string.Equals(method, "GetModelFilename", StringComparison.OrdinalIgnoreCase))
            return parameters is { Count: 1 } && parameters[0] is JsonValue flag && flag.TryGetValue<bool>(out _);
        return (parameters is null or { Count: 0 }) &&
            (string.Equals(method, "GetPresentUnits", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(method, "GetModelIsLocked", StringComparison.OrdinalIgnoreCase));
    }

    private static bool Flag(JsonObject args, string name, bool defaultValue = false) =>
        args[name] is JsonValue node && node.TryGetValue<bool>(out var value) ? value : defaultValue;
    private static string? StringArg(JsonObject args, string name) =>
        args[name] is JsonValue node && node.TryGetValue<string>(out var value) ? value : null;

    private static bool Inside(string root, string path)
    {
        string relative = Path.GetRelativePath(root, path);
        return relative is not ("." or "..") && !Path.IsPathRooted(relative) &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private static string CanonicalLocalPath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || !Path.IsPathFullyQualified(raw) ||
            (OperatingSystem.IsWindows() && (raw.Length < 3 || raw[1] != ':' || raw[2] is not ('\\' or '/'))))
            throw new ArgumentException("An absolute local path is required.");
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(raw));
        if (OperatingSystem.IsWindows() && full.AsSpan(2).Contains(':'))
            throw new ArgumentException("Alternate data streams are not permitted.");
        for (string? part = full; part is not null; part = Path.GetDirectoryName(part))
        {
            try
            {
                if ((File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0)
                    throw new ArgumentException("Symlinks and reparse points are not permitted.");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        return full;
    }

    public static string ErrorPayload(string message) =>
        JsonSerializer.Serialize(new { status = "error", error = message });
}
