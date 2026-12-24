using System.Globalization;
using System.Text.Json;

namespace EtabsMcp.Server;

/// <summary>
/// Full 70-tool native C# (.NET 8) ETABS MCP handler suite (all 69 Python tools + etabs_connect).
/// Verified for CSI ETABS v22, v23, and v24 COM APIs (ETABSv1.dll).
/// </summary>
public sealed partial class EtabsToolHandlers
{
    public const double Is1893DriftLimit = EtabsConstants.Is1893DriftLimit;
    public static readonly IReadOnlyDictionary<string, double[]> FramePresets = EtabsConstants.FramePresets;
    public static readonly IReadOnlyDictionary<string, double[]> AreaPresets = EtabsConstants.AreaPresets;

    private readonly IEtabsAdapter _etabs;
    private readonly bool _autoAttach;
    internal EtabsStatus GetSessionStatusForSafety() => _etabs.GetStatus();
    private readonly CsiPluginBuilderTools _pluginBuilder;

    public EtabsToolHandlers(IEtabsAdapter etabs, bool autoAttach = true)
    {
        _etabs = etabs;
        _autoAttach = autoAttach;
        _pluginBuilder = new CsiPluginBuilderTools(etabs, CsiProductSpec.Etabs, autoAttach);
    }

    private void CheckRet(object? rawRet, string methodName)
    {
        int code = Convert.ToInt32(rawRet ?? 0, CultureInfo.InvariantCulture);
        if (code != 0)
            throw new InvalidOperationException($"ETABS API error in {methodName}(): returned code {code}.");
    }

    private void EnsureConnected(bool allowLaunch = false, string? preferredVersion = null, string? programPath = null)
    {
        if (_etabs.IsConnected) return;
        if (!_autoAttach) throw new InvalidOperationException("Automatic attachment disabled; explicitly connect first.");
        bool ok = allowLaunch
            ? _etabs.ConnectOrLaunch(attachToExisting: true, preferredVersion, programPath, out string msg)
            : _etabs.AttachToRunning(out msg);
        if (!ok) throw new InvalidOperationException(msg);
    }

    private static string Ok(object? data, string message = "") =>
        JsonSerializer.Serialize(new { status = "ok", message, data });

    private static string Err(string error, string? suggestion = null) =>
        suggestion is null
            ? JsonSerializer.Serialize(new { status = "error", error })
            : JsonSerializer.Serialize(new { status = "error", error, suggestion });

    // =========================================================================
    //  1. MODEL CONTROL (7 tools: etabs_connect + 6 Python tools)
    // =========================================================================

    public string Connect(bool attachToExisting = true, bool launchIfNeeded = false, string? version = null, string? programPath = null)
    {
        try
        {
            bool ok;
            string msg;
            if (launchIfNeeded)
                ok = _etabs.ConnectOrLaunch(attachToExisting, version, programPath, out msg);
            else
                ok = _etabs.AttachToRunning(out msg);

            var st = _etabs.GetStatus();
            if (!ok)
                return Err(msg, "Start ETABS v22, v23, or v24, or pass launch_if_needed=true with optional version='24'|'23'|'22'.");

            return Ok(new
            {
                connected = st.Connected,
                etabs_version = st.EtabsVersion,
                major_version = st.MajorVersion,
                connection_mode = st.ConnectionMode,
                model_file = st.ModelFile,
                model_is_locked = st.ModelIsLocked,
                present_units = st.PresentUnits,
                installed_versions = st.InstalledVersions?.Select(v => new { version = v.MajorVersion, path = v.ExecutablePath }),
                session_safety = "Detach-only on shutdown (never calls ApplicationExit)."
            }, msg);
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string GetStatus()
    {
        if (_autoAttach && !_etabs.IsConnected) _etabs.AttachToRunning(out _);
        var st = _etabs.GetStatus();
        return Ok(new
        {
            connected = st.Connected,
            etabs_version = st.EtabsVersion,
            major_version = st.MajorVersion,
            supported_versions = "ETABS v22, v23, v24 (v19+ COM compatible)",
            connection_mode = st.ConnectionMode,
            model_file = st.ModelFile,
            model_is_locked = st.ModelIsLocked,
            present_units = st.PresentUnits,
            installed_versions = st.InstalledVersions?.Select(v => new { version = v.MajorVersion, path = v.ExecutablePath }),
            message = st.Message
        }, st.Connected ? $"Connected to ETABS {st.EtabsVersion ?? ""}." : "Not connected to ETABS.");
    }

    public string NewModel(
        string units = "kip_ft_F", string template = "blank",
        int numStories = 1, double typicalStoryHeight = 12.0, double bottomStoryHeight = 12.0,
        int numBaysX = 1, int numBaysY = 1, double bayWidthX = 24.0, double bayWidthY = 24.0,
        string? version = null)
    {
        try
        {
            EnsureConnected(allowLaunch: true, preferredVersion: version);
            int unitVal = EtabsConstants.Units.GetValueOrDefault(units, 4);
            CheckRet(_etabs.InvokeCom("", "InitializeNewModel", new object?[] { unitVal }), "InitializeNewModel");

            string tpl = template.Trim().ToLowerInvariant();
            if (tpl == "steel_deck")
                CheckRet(_etabs.InvokeCom("File", "NewSteelDeck", new object?[] { numStories, typicalStoryHeight, bottomStoryHeight, numBaysX, numBaysY, bayWidthX, bayWidthY }), "File.NewSteelDeck");
            else if (tpl == "grid_only")
                CheckRet(_etabs.InvokeCom("File", "NewGridOnly", new object?[] { numStories, typicalStoryHeight, bottomStoryHeight, numBaysX, numBaysY, bayWidthX, bayWidthY }), "File.NewGridOnly");
            else
                CheckRet(_etabs.InvokeCom("File", "NewBlank", Array.Empty<object?>()), "File.NewBlank");

            return Ok(new { template, units }, $"New {template} model created with units {units}.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string OpenModel(string filePath, string? version = null)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(filePath)) return Err("file_path is required.");
            EnsureConnected(allowLaunch: true, preferredVersion: version);
            CheckRet(_etabs.InvokeCom("File", "OpenFile", new object?[] { filePath }), "File.OpenFile");
            return Ok(new { file_path = filePath }, $"Opened model: {filePath}");
        }
        catch (Exception ex) { return Err(ex.Message, "Check that the file path exists and is a valid .edb file."); }
    }

    public string SaveModel(string filePath = "")
    {
        try
        {
            EnsureConnected();
            if (!string.IsNullOrWhiteSpace(filePath))
                CheckRet(_etabs.InvokeCom("File", "Save", new object?[] { filePath }), "File.Save");
            else
                CheckRet(_etabs.InvokeCom("File", "Save", Array.Empty<object?>()), "File.Save");

            string savedPath = Convert.ToString(_etabs.InvokeCom("", "GetModelFilename", new object?[] { true })) ?? filePath;
            return Ok(new { saved_to = savedPath }, $"Model saved to: {savedPath}");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string CloseModel(bool saveFirst = false)
    {
        try
        {
            EnsureConnected();
            if (saveFirst)
                CheckRet(_etabs.InvokeCom("File", "Save", Array.Empty<object?>()), "File.Save");
            CheckRet(_etabs.InvokeCom("", "InitializeNewModel", Array.Empty<object?>()), "InitializeNewModel");
            CheckRet(_etabs.InvokeCom("File", "NewBlank", Array.Empty<object?>()), "File.NewBlank");
            return Ok(new { saved_first = saveFirst }, "Model closed (blank model active; ETABS left running).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string SetUnits(string units)
    {
        try
        {
            EnsureConnected();
            if (!EtabsConstants.Units.TryGetValue(units, out int code))
                return Err($"Unknown unit system '{units}'.", $"Valid units: {string.Join(", ", EtabsConstants.Units.Keys)}");
            CheckRet(_etabs.InvokeCom("", "SetPresentUnits", new object?[] { code }), "SetPresentUnits");
            return Ok(new { units, code }, $"Units set to {units}.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    // =========================================================================
    //  2. STORIES & GRIDS (4 tools)
    // =========================================================================

    public string GetStories()
    {
        try
        {
            EnsureConnected();
            object?[] args = { 0.0, 0, Array.Empty<string>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<bool>(), Array.Empty<string>(), Array.Empty<bool>(), Array.Empty<double>(), Array.Empty<int>() };
            CheckRet(_etabs.InvokeCom("Story", "GetStories_2", args, new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 }), "Story.GetStories_2");

            double baseElev = Convert.ToDouble(args[0], CultureInfo.InvariantCulture);
            int num = Convert.ToInt32(args[1], CultureInfo.InvariantCulture);
            var names = ComEtabsAdapter.ToStringArray(args[2]);
            var elevs = ComEtabsAdapter.ToDoubleArray(args[3]);
            var heights = ComEtabsAdapter.ToDoubleArray(args[4]);
            var isMaster = ComEtabsAdapter.ToBoolArray(args[5]);
            var similarTo = ComEtabsAdapter.ToStringArray(args[6]);

            var stories = new List<object>(num);
            for (int i = 0; i < num; i++)
            {
                stories.Add(new
                {
                    name = i < names.Length ? names[i] : "",
                    elevation = i < elevs.Length ? elevs[i] : 0.0,
                    height = i < heights.Length ? heights[i] : 0.0,
                    is_master = i < isMaster.Length ? isMaster[i] : true,
                    similar_to = i < similarTo.Length ? similarTo[i] : ""
                });
            }
            return Ok(new { base_elevation = baseElev, stories }, $"Found {num} stories (base elevation {baseElev}).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string SetStories(IReadOnlyList<string> storyNames, IReadOnlyList<double> storyHeights, double bottomElevation = 0.0)
    {
        try
        {
            EnsureConnected();
            int n = storyNames.Count;
            if (n == 0 || storyHeights.Count != n)
                return Err("story_names and story_heights must be non-empty lists of equal length.");

            string[] namesArr = storyNames.ToArray();
            double[] htsArr = storyHeights.ToArray();
            bool[] isMaster = Enumerable.Repeat(true, n).ToArray();
            string[] simTo = Enumerable.Repeat("", n).ToArray();
            bool[] splice = new bool[n];
            double[] spliceHt = new double[n];
            int[] colors = new int[n];

            object?[] args = { bottomElevation, n, namesArr, htsArr, isMaster, simTo, splice, spliceHt, colors };
            CheckRet(_etabs.InvokeCom("Story", "SetStories_2", args, new[] { 2, 3, 4, 5, 6, 7, 8 }), "Story.SetStories_2");

            return Ok(new
            {
                base_elevation = bottomElevation,
                stories = Enumerable.Range(0, n).Select(i => new { name = namesArr[i], height = htsArr[i] })
            }, $"Defined {n} stories.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string GetGridSystems()
    {
        try
        {
            EnsureConnected();
            object?[] args = { 0, Array.Empty<string>() };
            CheckRet(_etabs.InvokeCom("GridSys", "GetNameList", args, new[] { 0, 1 }), "GridSys.GetNameList");
            var names = ComEtabsAdapter.ToStringArray(args[1]);
            return Ok(names, $"Found {names.Length} grid system(s).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string SetGridSystem(
        string name, IReadOnlyList<double> xSpacings, IReadOnlyList<double> ySpacings,
        IReadOnlyList<string>? xGridIds = null, IReadOnlyList<string>? yGridIds = null,
        double originX = 0.0, double originY = 0.0, double rotationDeg = 0.0)
    {
        try
        {
            EnsureConnected();
            int nx = xSpacings.Count + 1;
            int ny = ySpacings.Count + 1;
            string[] xIds = xGridIds is { Count: > 0 }
                ? xGridIds.ToArray()
                : Enumerable.Range(0, nx).Select(i => i < 26 ? ((char)('A' + i)).ToString() : $"X{i + 1}").ToArray();
            string[] yIds = yGridIds is { Count: > 0 }
                ? yGridIds.ToArray()
                : Enumerable.Range(1, ny).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToArray();

            if (xIds.Length != nx || yIds.Length != ny)
                return Err("x_grid_ids must have len(x_spacings)+1 entries, and y_grid_ids len(y_spacings)+1.");

            var xOrds = new double[nx];
            for (int i = 0; i < xSpacings.Count; i++) xOrds[i + 1] = xOrds[i] + xSpacings[i];
            var yOrds = new double[ny];
            for (int i = 0; i < ySpacings.Count; i++) yOrds[i + 1] = yOrds[i] + ySpacings[i];

            if (_etabs.HasComMethod("GridSys", "SetGridSysCartesian_1"))
            {
                object?[] args =
                {
                    name, originX, originY, rotationDeg,
                    true, "", "", 1.25, 8421504,
                    nx, xIds, xOrds, Enumerable.Repeat(true, nx).ToArray(), Enumerable.Repeat("End", nx).ToArray(),
                    ny, yIds, yOrds, Enumerable.Repeat(true, ny).ToArray(), Enumerable.Repeat("Start", ny).ToArray(),
                    0, Array.Empty<string>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<bool>(), Array.Empty<string>(),
                    0, Array.Empty<string>(), Array.Empty<double>(), Array.Empty<bool>()
                };
                CheckRet(_etabs.InvokeCom("GridSys", "SetGridSysCartesian_1", args,
                    new[] { 10, 11, 12, 13, 15, 16, 17, 18, 20, 21, 22, 23, 24, 25, 26, 28, 29, 30 }),
                    "GridSys.SetGridSysCartesian_1");
            }
            else
            {
                CheckRet(_etabs.InvokeCom("GridSys", "SetGridSys", new object?[] { name, originX, originY, rotationDeg }), "GridSys.SetGridSys");
            }

            return Ok(new { name, x_lines = nx, y_lines = ny, x_ords = xOrds, y_ords = yOrds }, $"Grid system '{name}' defined with {nx}x{ny} lines.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    // =========================================================================
    //  3. SELECTION & GROUPS (4 tools)
    // =========================================================================

    public string SelectObjects(string name, string objectType = "Frame", bool clearPrevious = false)
    {
        try
        {
            EnsureConnected();
            if (clearPrevious) CheckRet(_etabs.InvokeCom("Select", "ClearSelection", Array.Empty<object?>()), "Select.ClearSelection");
            string iface = ResolveObjectInterface(objectType);
            CheckRet(_etabs.InvokeCom(iface, "SetSelected", new object?[] { name, true }), $"{iface}.SetSelected");
            return Ok(new { name, object_type = objectType }, $"Selected {objectType} '{name}'.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string GetSelected()
    {
        try
        {
            EnsureConnected();
            object?[] args = { 0, Array.Empty<int>(), Array.Empty<string>() };
            CheckRet(_etabs.InvokeCom("Select", "GetSelected", args, new[] { 0, 1, 2 }), "Select.GetSelected");
            int num = Convert.ToInt32(args[0], CultureInfo.InvariantCulture);
            var types = ComEtabsAdapter.ToIntArray(args[1]);
            var names = ComEtabsAdapter.ToStringArray(args[2]);
            var selected = new List<object>(num);
            for (int i = 0; i < num; i++)
            {
                selected.Add(new
                {
                    type = i < types.Length ? EtabsConstants.ObjectTypeNames.GetValueOrDefault(types[i], "Unknown") : "Unknown",
                    name = i < names.Length ? names[i] : ""
                });
            }
            return Ok(selected, $"Found {num} selected object(s).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string DefineGroup(
        string groupName, int color = -1,
        bool specifiedForSelection = true, bool specifiedForSectionCut = true,
        bool specifiedForSteelDesign = true, bool specifiedForConcreteDesign = true)
    {
        try
        {
            EnsureConnected();
            object?[] args =
            {
                groupName, color, specifiedForSelection, specifiedForSectionCut,
                specifiedForSteelDesign, specifiedForConcreteDesign,
                false, false, true, false, true, true, true
            };
            CheckRet(_etabs.InvokeCom("GroupDef", "SetGroup", args), "GroupDef.SetGroup");
            return Ok(new { name = groupName }, $"Group '{groupName}' defined.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string AddToGroup(string name, string groupName, string objectType = "Frame", bool remove = false)
    {
        try
        {
            EnsureConnected();
            string iface = ResolveObjectInterface(objectType);
            CheckRet(_etabs.InvokeCom(iface, "SetGroupAssign", new object?[] { name, groupName, remove }), $"{iface}.SetGroupAssign");
            return Ok(new { name, group = groupName }, $"{(remove ? "Removed from" : "Added to")} group '{groupName}': {objectType} '{name}'.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    // =========================================================================
    //  4. GENERIC API ESCAPE HATCH (1 tool)
    // =========================================================================

    public string CallRawApi(string interfacePath, string methodName, object?[]? arguments = null)
    {
        try
        {
            ComEtabsAdapter.ValidateRawApiTarget(interfacePath, methodName);
            EnsureConnected();
            var raw = _etabs.InvokeRawApi(interfacePath, methodName, arguments ?? Array.Empty<object?>());
            return Ok(new { raw_return = raw }, $"Called {(string.IsNullOrEmpty(interfacePath) ? "SapModel" : interfacePath)}.{methodName} successfully.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    // =========================================================================
    //  4B. NATIVE CSI ETABS PLUGIN AUTHORING & SDK INTROSPECTION (5 tools)
    // =========================================================================

    public string InspectOapiDll(string typeFilter = "cPlugin", string methodFilter = "", string? version = null, string? dllPath = null, int maxTypes = 20, int maxMethodsPerType = 40, string? query = null, string library = "product", int offset = 0) =>
        _pluginBuilder.InspectOapiDll(typeFilter, methodFilter, version, dllPath, maxTypes, maxMethodsPerType, query, library, offset);

    public string InspectTableSchema(string tableKey, bool includeSampleRows = true, int sampleRowCount = 5) =>
        _pluginBuilder.InspectTableSchema(tableKey, includeSampleRows, sampleRowCount);

    public string ScaffoldNativePlugin(string pluginName, string outputDir, string description = "", string uiFramework = "NativeWpf", bool includeStandaloneLauncher = true, string? targetVersion = null, bool overwrite = false, string template = "summary") =>
        _pluginBuilder.ScaffoldNativePlugin(pluginName, outputDir, description, uiFramework, includeStandaloneLauncher, targetVersion, overwrite, template);

    public string BuildAndVerifyPlugin(string projectPath, string configuration = "Release", string? apiDllPath = null, string? targetVersion = null) =>
        _pluginBuilder.BuildAndVerifyPlugin(projectPath, configuration, apiDllPath, targetVersion);

    public string GetPluginDevGuide() => _pluginBuilder.GetPluginDevGuide();

    public string WpfUiListControls(string categoryFilter = "", string searchQuery = "") =>
        WpfUiCatalogTools.ListControls(categoryFilter, searchQuery);

    public string WpfUiGetSnippet(string patternName) =>
        WpfUiCatalogTools.GetSnippet(patternName, "ETABS");

    private static string ResolveObjectInterface(string objectType) => objectType.Trim().ToLowerInvariant() switch
    {
        "point" => "PointObj",
        "frame" => "FrameObj",
        "area" => "AreaObj",
        "link" => "LinkObj",
        _ => throw new ArgumentException($"Unknown object type '{objectType}'. Use: Point, Frame, Area, or Link.")
    };
}
