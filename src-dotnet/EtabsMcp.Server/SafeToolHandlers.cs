using System.Globalization;
using System.Text.Json;

namespace EtabsMcp.Server;

/// <summary>
/// Native C# (.NET 8) CSI SAFE MCP tool handlers for concrete slab, flat slab, post-tensioned slab,
/// mat/raft foundation, isolated/combined footing, pile cap, and soil-structure interaction workflows.
/// Every COM signature and enum value is verified directly against CSI SAFE 22 (SAFEv1.dll) and official CSI OAPI docs.
/// </summary>
public sealed partial class SafeToolHandlers
{
    private readonly IEtabsAdapter _safe;
    private readonly bool _autoAttach;
    internal EtabsStatus GetSessionStatusForSafety() => _safe.GetStatus();
    private readonly CsiPluginBuilderTools _pluginBuilder;

    public SafeToolHandlers(IEtabsAdapter safeAdapter, bool autoAttach = true)
    {
        _safe = safeAdapter;
        _autoAttach = autoAttach;
        _pluginBuilder = new CsiPluginBuilderTools(safeAdapter, CsiProductSpec.Safe, autoAttach);
    }

    private void CheckRet(object? rawRet, string methodName)
    {
        int code = Convert.ToInt32(rawRet ?? 0, CultureInfo.InvariantCulture);
        if (code != 0)
            throw new InvalidOperationException($"CSI SAFE API error in {methodName}(): returned code {code}.");
    }

    private void EnsureConnected(bool allowLaunch = false, string? preferredVersion = null, string? programPath = null)
    {
        if (_safe.IsConnected) return;
        if (!_autoAttach) throw new InvalidOperationException("Automatic attachment disabled; explicitly connect first.");
        bool ok = allowLaunch
            ? _safe.ConnectOrLaunch(attachToExisting: true, preferredVersion, programPath, out string msg)
            : _safe.AttachToRunning(out msg);
        if (!ok) throw new InvalidOperationException(msg);
    }

    private static string Ok(object? data, string message = "") =>
        JsonSerializer.Serialize(new { status = "ok", message, data });

    private static string Err(string error, string? suggestion = null) =>
        suggestion is null
            ? JsonSerializer.Serialize(new { status = "error", error })
            : JsonSerializer.Serialize(new { status = "error", error, suggestion });

    // =========================================================================
    //  1. SESSION & MODEL CONTROL (7 tools)
    // =========================================================================

    public string Connect(bool attachToExisting = true, bool launchIfNeeded = false, string? version = null, string? programPath = null)
    {
        try
        {
            bool ok;
            string msg;
            if (launchIfNeeded)
                ok = _safe.ConnectOrLaunch(attachToExisting, version, programPath, out msg);
            else
                ok = _safe.AttachToRunning(out msg);

            var st = _safe.GetStatus();
            if (!ok)
                return Err(msg, "Start CSI SAFE (v20–v24), or pass launch_if_needed=true with optional version='22'|'23'|'24'.");

            return Ok(new
            {
                product = "CSI SAFE",
                prog_id = ComEtabsAdapter.SafeProgId,
                helper_prog_id = ComEtabsAdapter.SafeHelperProgId,
                connected = st.Connected,
                safe_version = st.EtabsVersion,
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
        if (_autoAttach && !_safe.IsConnected) _safe.AttachToRunning(out _);
        try { (_safe as ComEtabsAdapter)?.ValidateSafeTarget(); } catch(Exception ex) { return Err(ex.Message); }
        var st = _safe.GetStatus();
        return Ok(new
        {
            product = "CSI SAFE",
            prog_id = ComEtabsAdapter.SafeProgId,
            connected = st.Connected,
            safe_version = st.EtabsVersion,
            major_version = st.MajorVersion,
            supported_versions = "CSI SAFE v20, v21, v22, v23, v24 (SAFEv1.dll OAPI)",
            connection_mode = st.ConnectionMode,
            model_file = st.ModelFile,
            model_is_locked = st.ModelIsLocked,
            present_units = st.PresentUnits,
            installed_versions = st.InstalledVersions?.Select(v => new { version = v.MajorVersion, path = v.ExecutablePath }),
            message = st.Message
        }, st.Connected ? $"Connected to CSI SAFE {st.EtabsVersion ?? ""}." : "Not connected to CSI SAFE.");
    }

    public string NewModel(
        string units = "kN_m_C", string template = "blank",
        int numBaysX = 3, int numBaysY = 3, double bayWidthX = 6.0, double bayWidthY = 6.0,
        double storyHeight = 3.5, string? version = null)
    {
        try
        {
            EnsureConnected(allowLaunch: true, preferredVersion: version);
            if (!EtabsConstants.Units.TryGetValue(units, out int unitVal))
                return Err($"Unknown unit system '{units}'.", $"Valid units: {string.Join(", ", EtabsConstants.Units.Keys)}");
            CheckRet(_safe.InvokeCom("", "InitializeNewModel", new object?[] { unitVal }), "InitializeNewModel");

            if (template.Equals("grid_only", StringComparison.OrdinalIgnoreCase))
            {
                CheckRet(_safe.InvokeCom("File", "NewGridOnly",
                    new object?[] { 1, storyHeight, storyHeight, numBaysX + 1, numBaysY + 1, bayWidthX, bayWidthY }),
                    "File.NewGridOnly");
            }
            else
            {
                CheckRet(_safe.InvokeCom("File", "NewBlank", Array.Empty<object?>()), "File.NewBlank");
            }
            return Ok(new { template, units }, $"New CSI SAFE {template} model created with units {units}.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string OpenModel(string filePath, string? version = null)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(filePath)) return Err("file_path is required.");
            EnsureConnected(allowLaunch: true, preferredVersion: version);
            CheckRet(_safe.InvokeCom("File", "OpenFile", new object?[] { filePath }), "File.OpenFile");
            return Ok(new { file_path = filePath }, $"Opened CSI SAFE model: {filePath}");
        }
        catch (Exception ex) { return Err(ex.Message, "Verify the file path exists and is a valid .FDB model."); }
    }

    public string SaveModel(string filePath = "")
    {
        try
        {
            EnsureConnected();
            if (!string.IsNullOrWhiteSpace(filePath))
                CheckRet(_safe.InvokeCom("File", "Save", new object?[] { filePath }), "File.Save");
            else
                CheckRet(_safe.InvokeCom("File", "Save", Array.Empty<object?>()), "File.Save");

            string savedPath = Convert.ToString(_safe.InvokeCom("", "GetModelFilename", new object?[] { true })) ?? filePath;
            return Ok(new { saved_to = savedPath }, $"CSI SAFE model saved to: {savedPath}");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string CloseModel(bool saveFirst = false)
    {
        try
        {
            EnsureConnected();
            if (saveFirst)
                CheckRet(_safe.InvokeCom("File", "Save", Array.Empty<object?>()), "File.Save");
            CheckRet(_safe.InvokeCom("", "InitializeNewModel", Array.Empty<object?>()), "InitializeNewModel");
            CheckRet(_safe.InvokeCom("File", "NewBlank", Array.Empty<object?>()), "File.NewBlank");
            return Ok(new { saved_first = saveFirst }, "Model closed (blank model active; CSI SAFE left running).");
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
            CheckRet(_safe.InvokeCom("", "SetPresentUnits", new object?[] { code }), "SetPresentUnits");
            return Ok(new { units, code }, $"CSI SAFE units set to {units}.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    // =========================================================================
    //  2. MATERIALS & SLAB / FOUNDATION / SOIL / PILE PROPERTIES (10 tools)
    // =========================================================================

    public string DefineMaterial(
        string name, string materialType = "Concrete",
        double? elasticModulus = null, double? poissonsRatio = null, double? thermalCoeff = null)
    {
        try
        {
            EnsureConnected();
            if (!EtabsConstants.MaterialTypes.TryGetValue(materialType, out int code))
                return Err($"Unsupported material_type '{materialType}'.", $"Use: {string.Join(", ", EtabsConstants.MaterialTypes.Keys)}");

            CheckRet(_safe.InvokeCom("PropMaterial", "SetMaterial", new object?[] { name, code }), "PropMaterial.SetMaterial");

            if (elasticModulus.HasValue)
            {
                double u = poissonsRatio ?? (materialType.Equals("Concrete", StringComparison.OrdinalIgnoreCase) ? 0.20 : 0.30);
                double a = thermalCoeff ?? 1.0e-5;
                // Verified SAFEv1.dll: PropMaterial.SetMPIsotropic(Name, E, U, A, Temp=0)
                CheckRet(_safe.InvokeCom("PropMaterial", "SetMPIsotropic", new object?[] { name, elasticModulus.Value, u, a, 0.0 }),
                    "PropMaterial.SetMPIsotropic");
            }
            return Ok(new { name, type = materialType, elastic_modulus = elasticModulus, poissons_ratio = poissonsRatio },
                $"Material '{name}' ({materialType}) defined.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string GetMaterials()
    {
        try
        {
            EnsureConnected();
            object?[] listArgs = { 0, Array.Empty<string>() };
            CheckRet(_safe.InvokeCom("PropMaterial", "GetNameList", listArgs, new[] { 0, 1 }), "PropMaterial.GetNameList");
            var names = ComEtabsAdapter.ToStringArray(listArgs[1]);
            var mats = new List<object>(names.Length);
            foreach (string nm in names)
            {
                string typeStr = "Unknown";
                try
                {
                    object?[] mArgs = { nm, 0, 0, "", "" };
                    CheckRet(_safe.InvokeCom("PropMaterial", "GetMaterial", mArgs, new[] { 1, 2, 3, 4 }), "PropMaterial.GetMaterial");
                    int code = Convert.ToInt32(mArgs[1], CultureInfo.InvariantCulture);
                    typeStr = EtabsConstants.MaterialTypesReverse.GetValueOrDefault(code, "Unknown");
                }
                catch { }
                mats.Add(new { name = nm, type = typeStr });
            }
            return Ok(mats, $"Found {mats.Count} material(s).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    /// <summary>
    /// Defines a CSI SAFE concrete slab, drop panel, mat/raft, footing, ribbed, or waffle section.
    /// Verified against SAFEv1.dll: PropArea.SetSlab(Name, eSlabType, eShellType, MatProp, Thickness),
    /// SetSlabRibbed, and SetSlabWaffle.
    /// </summary>
    public string DefineSlabProperty(
        string name, string material, double thickness,
        string slabType = "Slab", string shellType = "Shell-Thick",
        double? overallDepth = null, double? stemWidthTop = null, double? stemWidthBot = null,
        double? ribSpacingDir1 = null, double? ribSpacingDir2 = null, int ribsParallelTo = 1)
    {
        try
        {
            EnsureConnected();
            if (thickness <= 0) return Err("thickness must be positive.");
            if (!EtabsConstants.SlabTypes.TryGetValue(slabType, out int slabCode))
                return Err($"Unsupported slab_type '{slabType}'.", "Use: Slab, Drop, Mat, Footing, Ribbed, Waffle (or Stiff).");
            if (!EtabsConstants.ShellTypes.TryGetValue(shellType, out int shellCode))
                return Err($"Unsupported shell_type '{shellType}'.", "Use: Shell-Thin (1), Shell-Thick (2), Membrane (3), or Shell-Layered (6).");

            CheckRet(_safe.InvokeCom("PropArea", "SetSlab", new object?[] { name, slabCode, shellCode, material, thickness }),
                "PropArea.SetSlab");

            if (slabCode == 3 && overallDepth.HasValue && ribSpacingDir1.HasValue)
            {
                double swt = stemWidthTop ?? 0.15;
                double swb = stemWidthBot ?? swt;
                CheckRet(_safe.InvokeCom("PropArea", "SetSlabRibbed",
                    new object?[] { name, overallDepth.Value, thickness, swt, swb, ribSpacingDir1.Value, ribsParallelTo }),
                    "PropArea.SetSlabRibbed");
            }
            else if (slabCode == 4 && overallDepth.HasValue && ribSpacingDir1.HasValue)
            {
                double swt = stemWidthTop ?? 0.15;
                double swb = stemWidthBot ?? swt;
                double s2 = ribSpacingDir2 ?? ribSpacingDir1.Value;
                CheckRet(_safe.InvokeCom("PropArea", "SetSlabWaffle",
                    new object?[] { name, overallDepth.Value, thickness, swt, swb, ribSpacingDir1.Value, s2 }),
                    "PropArea.SetSlabWaffle");
            }

            string? note = slabCode == 2
                ? "CSI SAFEv1.dll marks eSlabType.Stiff_DO_NOT_USE = 2; verify stiff column-head zone in SAFE UI."
                : null;
            return Ok(new
            {
                name, material, slab_type = EtabsConstants.SlabTypesReverse[slabCode],
                slab_type_enum = slabCode, shell_type = EtabsConstants.ShellTypesReverse[shellCode],
                thickness, note
            }, $"SAFE {EtabsConstants.SlabTypesReverse[slabCode]} property '{name}' (t={thickness}) defined.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string GetSlabProperties()
    {
        try
        {
            EnsureConnected();
            object?[] listArgs = { 0, Array.Empty<string>(), 0 };
            CheckRet(_safe.InvokeCom("PropArea", "GetNameList", listArgs, new[] { 0, 1 }), "PropArea.GetNameList");
            var names = ComEtabsAdapter.ToStringArray(listArgs[1]);
            var props = new List<object>(names.Length);
            foreach (string nm in names)
            {
                try
                {
                    object?[] sArgs = { nm, 0, 0, "", 0.0, 0, "", "" };
                    int ret = Convert.ToInt32(_safe.InvokeCom("PropArea", "GetSlab", sArgs, new[] { 1, 2, 3, 4, 5, 6, 7 }), CultureInfo.InvariantCulture);
                    if (ret == 0)
                    {
                        int st = Convert.ToInt32(sArgs[1], CultureInfo.InvariantCulture);
                        int sh = Convert.ToInt32(sArgs[2], CultureInfo.InvariantCulture);
                        props.Add(new
                        {
                            name = nm,
                            slab_type = EtabsConstants.SlabTypesReverse.GetValueOrDefault(st, st.ToString(CultureInfo.InvariantCulture)),
                            shell_type = EtabsConstants.ShellTypesReverse.GetValueOrDefault(sh, sh.ToString(CultureInfo.InvariantCulture)),
                            material = Convert.ToString(sArgs[3]) ?? "",
                            thickness = Convert.ToDouble(sArgs[4], CultureInfo.InvariantCulture)
                        });
                        continue;
                    }
                }
                catch { }
                props.Add(new { name = nm, slab_type = "NonSlabOrWall" });
            }
            return Ok(props, $"Found {props.Count} area/slab property(ies).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    /// <summary>
    /// Defines soil subgrade modulus (Winkler area spring) for mats, rafts, and footings.
    /// Verified against SAFEv1.dll + CSI docs:
    /// PropAreaSpring.SetAreaSpringProp(Name, U1, U2, U3, NonlinearOption3)
    /// where NonlinearOption3: 0 = Linear, 1 = CompressionOnly (default for soil!), 2 = TensionOnly.
    /// </summary>
    public string DefineSoilSubgrade(
        string name, double verticalSubgradeModulusU3,
        string nonlinearOption = "CompressionOnly",
        double? lateralStiffnessU1 = null, double? lateralStiffnessU2 = null,
        string notes = "")
    {
        try
        {
            EnsureConnected();
            if (verticalSubgradeModulusU3 <= 0)
                return Err("vertical_subgrade_modulus_u3 (ks) must be positive (e.g. 12000 to 50000 kN/m^3).");
            if (!EtabsConstants.SpringNonlinearOptions.TryGetValue(nonlinearOption, out int nlCode))
                return Err($"Unknown nonlinear_option '{nonlinearOption}'.", "Use: CompressionOnly (1, recommended for soil), Linear (0), or TensionOnly (2).");

            // Standard geotechnical practice: default horizontal subgrade friction = 10% of ks if omitted (prevents rigid-body sliding instability)
            double u1 = lateralStiffnessU1 ?? (0.10 * verticalSubgradeModulusU3);
            double u2 = lateralStiffnessU2 ?? (0.10 * verticalSubgradeModulusU3);

            object?[] args = { name, u1, u2, verticalSubgradeModulusU3, nlCode, 1, "", 0.0, 0.0, 0, notes, "" };
            CheckRet(_safe.InvokeCom("PropAreaSpring", "SetAreaSpringProp", args), "PropAreaSpring.SetAreaSpringProp");

            return Ok(new
            {
                name, u1_lateral = u1, u2_lateral = u2, u3_vertical_ks = verticalSubgradeModulusU3,
                nonlinear_option = EtabsConstants.SpringNonlinearOptionsReverse[nlCode],
                nonlinear_option_code = nlCode
            }, $"Soil subgrade '{name}' defined (ks={verticalSubgradeModulusU3}, {EtabsConstants.SpringNonlinearOptionsReverse[nlCode]}).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string GetSoilSubgrades()
    {
        try
        {
            EnsureConnected();
            object?[] listArgs = { 0, Array.Empty<string>() };
            CheckRet(_safe.InvokeCom("PropAreaSpring", "GetNameList", listArgs, new[] { 0, 1 }), "PropAreaSpring.GetNameList");
            var names = ComEtabsAdapter.ToStringArray(listArgs[1]);
            var springs = new List<object>(names.Length);
            foreach (string nm in names)
            {
                try
                {
                    object?[] sArgs = { nm, 0.0, 0.0, 0.0, 0, 0, "", 0.0, 0.0, 0, "", "" };
                    CheckRet(_safe.InvokeCom("PropAreaSpring", "GetAreaSpringProp", sArgs, new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 }),
                        "PropAreaSpring.GetAreaSpringProp");
                    int nl = Convert.ToInt32(sArgs[4], CultureInfo.InvariantCulture);
                    springs.Add(new
                    {
                        name = nm,
                        u1 = Convert.ToDouble(sArgs[1], CultureInfo.InvariantCulture),
                        u2 = Convert.ToDouble(sArgs[2], CultureInfo.InvariantCulture),
                        u3_ks = Convert.ToDouble(sArgs[3], CultureInfo.InvariantCulture),
                        nonlinear_option = EtabsConstants.SpringNonlinearOptionsReverse.GetValueOrDefault(nl, nl.ToString(CultureInfo.InvariantCulture))
                    });
                }
                catch { springs.Add(new { name = nm }); }
            }
            return Ok(springs, $"Found {springs.Count} area soil subgrade spring(s).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    /// <summary>
    /// Defines a 6-DOF pile / point spring property (PropPointSpring.SetPointSpringProp, SpringOption=1).
    /// k = [U1, U2, U3, R1, R2, R3] in [F/L] and [F*L/rad].
    /// </summary>
    public string DefinePointSpring(
        string name, double kz, double kx = 0.0, double ky = 0.0,
        double rx = 0.0, double ry = 0.0, double rz = 0.0, string csys = "Global")
    {
        try
        {
            EnsureConnected();
            if (kz < 0 || kx < 0 || ky < 0 || rx < 0 || ry < 0 || rz < 0)
                return Err("Spring stiffness values must be non-negative.");
            double[] k = { kx, ky, kz, rx, ry, rz };
            object?[] args = { name, 1, k, csys, "", "", 0.0, 0, "", "" };
            CheckRet(_safe.InvokeCom("PropPointSpring", "SetPointSpringProp", args, new[] { 2 }), "PropPointSpring.SetPointSpringProp");
            return Ok(new { name, k_dof = new { kx, ky, kz, rx, ry, rz }, csys }, $"Point/pile spring '{name}' defined (Kz={kz}).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string GetPointSprings()
    {
        try
        {
            EnsureConnected();
            object?[] listArgs = { 0, Array.Empty<string>() };
            CheckRet(_safe.InvokeCom("PropPointSpring", "GetNameList", listArgs, new[] { 0, 1 }), "PropPointSpring.GetNameList");
            var names = ComEtabsAdapter.ToStringArray(listArgs[1]);
            return Ok(names, $"Found {names.Length} point/pile spring property(ies).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    /// <summary>
    /// Defines a line spring property for grade beams, strip footings, or foundation walls.
    /// Verified against SAFEv1.dll: PropLineSpring.SetLineSpringProp(Name, U1, U2, U3, R1, NonlinearOption2, NonlinearOption3).
    /// </summary>
    public string DefineLineSpring(
        string name, double u3Vertical, double u1Longitudinal = 0.0, double u2Transverse = 0.0, double r1Rotational = 0.0,
        string nonlinearOption2 = "Linear", string nonlinearOption3 = "CompressionOnly")
    {
        try
        {
            EnsureConnected();
            if (!EtabsConstants.SpringNonlinearOptions.TryGetValue(nonlinearOption2, out int nl2))
                return Err($"Unknown nonlinear_option_2 '{nonlinearOption2}'.");
            if (!EtabsConstants.SpringNonlinearOptions.TryGetValue(nonlinearOption3, out int nl3))
                return Err($"Unknown nonlinear_option_3 '{nonlinearOption3}'.");

            object?[] args = { name, u1Longitudinal, u2Transverse, u3Vertical, r1Rotational, nl2, nl3, 0, "", "" };
            CheckRet(_safe.InvokeCom("PropLineSpring", "SetLineSpringProp", args), "PropLineSpring.SetLineSpringProp");
            return Ok(new
            {
                name, u1 = u1Longitudinal, u2 = u2Transverse, u3 = u3Vertical, r1 = r1Rotational,
                nonlinear_option_2 = EtabsConstants.SpringNonlinearOptionsReverse[nl2],
                nonlinear_option_3 = EtabsConstants.SpringNonlinearOptionsReverse[nl3]
            }, $"Line spring '{name}' defined.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string DefineFrameSection(
        string name, string material, string shape = "Rectangular",
        double depth = 0.5, double width = 0.5)
    {
        try
        {
            EnsureConnected();
            object? ret = shape.Trim().ToLowerInvariant() switch
            {
                "rectangular" or "rect" => _safe.InvokeCom("PropFrame", "SetRectangle", new object?[] { name, material, depth, width }),
                "circular" or "circle" => _safe.InvokeCom("PropFrame", "SetCircle", new object?[] { name, material, depth }),
                _ => throw new ArgumentException($"Unsupported shape '{shape}'. Use Rectangular or Circular for columns/grade beams.")
            };
            CheckRet(ret, $"PropFrame.Set{shape}");
            return Ok(new { name, material, shape, depth, width }, $"Column/beam section '{name}' defined.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    // =========================================================================
    //  3. GEOMETRY, SUPPORTS, SPRINGS & CRACKED MODIFIERS (11 tools)
    // =========================================================================

    public string AddSlabArea(
        IReadOnlyList<double> xCoords, IReadOnlyList<double> yCoords, IReadOnlyList<double>? zCoords = null,
        string propName = "Default", string name = "", string? soilSubgradeProp = null, string csys = "Global")
    {
        try
        {
            EnsureConnected();
            int n = xCoords.Count;
            if (n < 3) return Err("At least 3 corner coordinates are required for a slab/mat/footing polygon.");
            if (yCoords.Count != n) return Err("x_coords and y_coords must have equal length.");
            double[] zs = zCoords is { Count: > 0 } ? zCoords.ToArray() : new double[n];
            if (zs.Length != n) return Err("z_coords must match x_coords length when provided.");

            object?[] args = { n, xCoords.ToArray(), yCoords.ToArray(), zs, "", propName, name, csys };
            CheckRet(_safe.InvokeCom("AreaObj", "AddByCoord", args, new[] { 1, 2, 3, 4 }), "AreaObj.AddByCoord");
            string assigned = Convert.ToString(args[4]) ?? name;

            if (!string.IsNullOrWhiteSpace(soilSubgradeProp))
                CheckRet(_safe.InvokeCom("AreaObj", "SetSpringAssignment", new object?[] { assigned, soilSubgradeProp, 0 }),
                    "AreaObj.SetSpringAssignment");

            return Ok(new { name = assigned, num_points = n, section = propName, soil_subgrade = soilSubgradeProp },
                $"Slab/foundation area '{assigned}' added.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string AddOpening(
        IReadOnlyList<double>? xCoords = null, IReadOnlyList<double>? yCoords = null, IReadOnlyList<double>? zCoords = null,
        string existingAreaName = "", string name = "", string csys = "Global")
    {
        try
        {
            EnsureConnected();
            string targetName = existingAreaName;
            if (string.IsNullOrWhiteSpace(targetName))
            {
                if (xCoords is null || yCoords is null || xCoords.Count < 3 || yCoords.Count != xCoords.Count)
                    return Err("Provide either existing_area_name or polygon x_coords/y_coords (at least 3 vertices).");
                double[] zs = zCoords is { Count: > 0 } ? zCoords.ToArray() : new double[xCoords.Count];
                object?[] addArgs = { xCoords.Count, xCoords.ToArray(), yCoords.ToArray(), zs, "", "None", name, csys };
                CheckRet(_safe.InvokeCom("AreaObj", "AddByCoord", addArgs, new[] { 1, 2, 3, 4 }), "AreaObj.AddByCoord");
                targetName = Convert.ToString(addArgs[4]) ?? name;
            }
            CheckRet(_safe.InvokeCom("AreaObj", "SetOpening", new object?[] { targetName, true, 0 }), "AreaObj.SetOpening");
            return Ok(new { name = targetName, is_opening = true }, $"Opening '{targetName}' created.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string AddPoint(double x, double y, double z = 0.0, string name = "", string? pointSpringProp = null, string csys = "Global")
    {
        try
        {
            EnsureConnected();
            object?[] args = { x, y, z, "", name, csys };
            CheckRet(_safe.InvokeCom("PointObj", "AddCartesian", args, new[] { 3 }), "PointObj.AddCartesian");
            string assigned = Convert.ToString(args[3]) ?? name;
            if (!string.IsNullOrWhiteSpace(pointSpringProp))
                CheckRet(_safe.InvokeCom("PointObj", "SetSpringAssignment", new object?[] { assigned, pointSpringProp, 0 }),
                    "PointObj.SetSpringAssignment");
            return Ok(new { name = assigned, x, y, z, point_spring = pointSpringProp }, $"Point '{assigned}' added.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string AddFrame(double x1, double y1, double z1, double x2, double y2, double z2, string propName = "Default", string name = "", string csys = "Global")
    {
        try
        {
            EnsureConnected();
            object?[] args = { x1, y1, z1, x2, y2, z2, "", propName, name, csys };
            CheckRet(_safe.InvokeCom("FrameObj", "AddByCoord", args, new[] { 6 }), "FrameObj.AddByCoord");
            string assigned = Convert.ToString(args[6]) ?? name;
            return Ok(new { name = assigned, section = propName }, $"Frame (column/grade beam) '{assigned}' added.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string GetAllAreas()
    {
        try
        {
            EnsureConnected();
            object?[] listArgs = { 0, Array.Empty<string>() };
            CheckRet(_safe.InvokeCom("AreaObj", "GetNameList", listArgs, new[] { 0, 1 }), "AreaObj.GetNameList");
            var names = ComEtabsAdapter.ToStringArray(listArgs[1]);
            var areas = new List<object>(names.Length);
            foreach (string nm in names)
            {
                string prop = "", spring = "";
                bool isOpening = false;
                string[] pts = Array.Empty<string>();
                try
                {
                    object?[] pArgs = { nm, 0, Array.Empty<string>() };
                    if (Convert.ToInt32(_safe.InvokeCom("AreaObj", "GetPoints", pArgs, new[] { 1, 2 }), CultureInfo.InvariantCulture) == 0)
                        pts = ComEtabsAdapter.ToStringArray(pArgs[2]);
                }
                catch { }
                try
                {
                    object?[] sArgs = { nm, "" };
                    if (Convert.ToInt32(_safe.InvokeCom("AreaObj", "GetProperty", sArgs, new[] { 1 }), CultureInfo.InvariantCulture) == 0)
                        prop = Convert.ToString(sArgs[1]) ?? "";
                }
                catch { }
                try
                {
                    object?[] spArgs = { nm, "" };
                    if (Convert.ToInt32(_safe.InvokeCom("AreaObj", "GetSpringAssignment", spArgs, new[] { 1 }), CultureInfo.InvariantCulture) == 0)
                        spring = Convert.ToString(spArgs[1]) ?? "";
                }
                catch { }
                try
                {
                    object?[] oArgs = { nm, false };
                    if (Convert.ToInt32(_safe.InvokeCom("AreaObj", "GetOpening", oArgs, new[] { 1 }), CultureInfo.InvariantCulture) == 0)
                        isOpening = Convert.ToBoolean(oArgs[1], CultureInfo.InvariantCulture);
                }
                catch { }
                areas.Add(new { name = nm, section = prop, soil_subgrade = spring, is_opening = isOpening, num_points = pts.Length, points = pts });
            }
            return Ok(areas, $"Found {areas.Count} slab/foundation area(s).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string GetAllPoints()
    {
        try
        {
            EnsureConnected();
            object?[] listArgs = { 0, Array.Empty<string>() };
            CheckRet(_safe.InvokeCom("PointObj", "GetNameList", listArgs, new[] { 0, 1 }), "PointObj.GetNameList");
            var names = ComEtabsAdapter.ToStringArray(listArgs[1]);
            var points = new List<object>(names.Length);
            foreach (string nm in names)
            {
                double x = 0, y = 0, z = 0;
                string spring = "";
                try
                {
                    object?[] cArgs = { nm, 0.0, 0.0, 0.0 };
                    CheckRet(_safe.InvokeCom("PointObj", "GetCoordCartesian", cArgs, new[] { 1, 2, 3 }), "PointObj.GetCoordCartesian");
                    x = Convert.ToDouble(cArgs[1], CultureInfo.InvariantCulture);
                    y = Convert.ToDouble(cArgs[2], CultureInfo.InvariantCulture);
                    z = Convert.ToDouble(cArgs[3], CultureInfo.InvariantCulture);
                }
                catch { }
                try
                {
                    object?[] spArgs = { nm, "" };
                    if (Convert.ToInt32(_safe.InvokeCom("PointObj", "GetSpringAssignment", spArgs, new[] { 1 }), CultureInfo.InvariantCulture) == 0)
                        spring = Convert.ToString(spArgs[1]) ?? "";
                }
                catch { }
                points.Add(new { name = nm, x, y, z, point_spring = spring });
            }
            return Ok(points, $"Found {points.Count} point(s).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string DeleteObject(string objectType, string name)
    {
        try
        {
            EnsureConnected();
            string kind = objectType.Trim().ToLowerInvariant();
            if (kind == "point")
                CheckRet(_safe.InvokeCom("PointObj", "DeleteSpecialPoint", new object?[] { name, 0 }), "PointObj.DeleteSpecialPoint");
            else if (kind == "area")
                CheckRet(_safe.InvokeCom("AreaObj", "Delete", new object?[] { name, 0 }), "AreaObj.Delete");
            else if (kind == "frame")
                CheckRet(_safe.InvokeCom("FrameObj", "Delete", new object?[] { name, 0 }), "FrameObj.Delete");
            else if (kind == "link")
                CheckRet(_safe.InvokeCom("LinkObj", "Delete", new object?[] { name, 0 }), "LinkObj.Delete");
            else
                return Err($"Unknown object_type '{objectType}'.", "Use: point, area, frame, or link.");
            return Ok(new { object_type = objectType, name }, $"Deleted {objectType} '{name}'.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string AssignSoilSubgrade(string areaName, string soilSubgradeProp, string itemType = "Object")
    {
        try
        {
            EnsureConnected();
            int it = EtabsConstants.ItemTypes.GetValueOrDefault(itemType, 0);
            CheckRet(_safe.InvokeCom("AreaObj", "SetSpringAssignment", new object?[] { areaName, soilSubgradeProp, it }),
                "AreaObj.SetSpringAssignment");
            return Ok(new { area = areaName, soil_subgrade = soilSubgradeProp, item_type = itemType },
                $"Soil subgrade '{soilSubgradeProp}' assigned to '{areaName}'.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string AssignPointSpring(string pointName, string pointSpringProp, string itemType = "Object")
    {
        try
        {
            EnsureConnected();
            int it = EtabsConstants.ItemTypes.GetValueOrDefault(itemType, 0);
            CheckRet(_safe.InvokeCom("PointObj", "SetSpringAssignment", new object?[] { pointName, pointSpringProp, it }),
                "PointObj.SetSpringAssignment");
            return Ok(new { point = pointName, point_spring = pointSpringProp, item_type = itemType },
                $"Point/pile spring '{pointSpringProp}' assigned to '{pointName}'.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string AssignPointRestraint(
        string pointName,
        bool u1 = true, bool u2 = true, bool u3 = true,
        bool r1 = false, bool r2 = false, bool r3 = false,
        string itemType = "Object")
    {
        try
        {
            EnsureConnected();
            int it = EtabsConstants.ItemTypes.GetValueOrDefault(itemType, 0);
            bool[] val = { u1, u2, u3, r1, r2, r3 };
            object?[] args = { pointName, val, it };
            CheckRet(_safe.InvokeCom("PointObj", "SetRestraint", args, new[] { 1 }), "PointObj.SetRestraint");
            return Ok(new { point = pointName, restraint = val, item_type = itemType }, $"Restraint assigned to point '{pointName}'.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string AssignSlabModifiers(
        IReadOnlyList<string>? names = null, string? group = null, string? preset = null,
        double? f11 = null, double? f22 = null, double? f12 = null,
        double? m11 = null, double? m22 = null, double? m12 = null,
        double? v13 = null, double? v23 = null, double? mass = null, double? weight = null)
    {
        try
        {
            EnsureConnected();
            double[] mods;
            if (!string.IsNullOrWhiteSpace(preset))
            {
                if (!EtabsConstants.AreaPresets.TryGetValue(preset, out var p))
                    return Err($"Unknown slab/mat preset '{preset}'.", $"Valid presets: {string.Join(", ", EtabsConstants.AreaPresets.Keys)}");
                mods = (double[])p.Clone();
            }
            else
            {
                mods = new[] { 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0 };
            }
            if (f11.HasValue) mods[0] = f11.Value;
            if (f22.HasValue) mods[1] = f22.Value;
            if (f12.HasValue) mods[2] = f12.Value;
            if (m11.HasValue) mods[3] = m11.Value;
            if (m22.HasValue) mods[4] = m22.Value;
            if (m12.HasValue) mods[5] = m12.Value;
            if (v13.HasValue) mods[6] = v13.Value;
            if (v23.HasValue) mods[7] = v23.Value;
            if (mass.HasValue) mods[8] = mass.Value;
            if (weight.HasValue) mods[9] = weight.Value;

            var targets = (names is { Count: > 0 }) ? names : _safe.GetAreaNames(group);
            int updated = 0;
            foreach (string areaName in targets)
            {
                CheckRet(_safe.SetAreaModifiers(areaName, mods), $"AreaObj.SetModifiers({areaName})");
                updated++;
            }
            return Ok(new { updated_count = updated, modifiers = mods, preset }, $"Applied 10-element stiffness modifiers to {updated} slab/mat area(s).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    // =========================================================================
    //  4. LOADS & NONLINEAR UPLIFT / CRACKED CASES (6 tools)
    // =========================================================================

    public string DefineLoadPattern(string name, string loadType = "Dead", double selfWeightMultiplier = 0.0)
    {
        try
        {
            EnsureConnected();
            if (!EtabsConstants.LoadPatternTypes.TryGetValue(loadType, out int code))
                return Err($"Unknown load_type '{loadType}'.", "Use: Dead, SuperDead, Live, Wind, Quake, WaterloadPressure, Buoyancy, Settlement, Creep, Shrinkage, Prestress, etc.");
            CheckRet(_safe.InvokeCom("LoadPatterns", "Add", new object?[] { name, code, selfWeightMultiplier, true }), "LoadPatterns.Add");
            return Ok(new { name, load_type = loadType, self_weight_multiplier = selfWeightMultiplier }, $"Load pattern '{name}' defined.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    /// <summary>
    /// Defines a LinearStatic, NonlinearStatic (essential for compression-only soil uplift in mats/footings!), or Modal case.
    /// Optionally assigns load patterns + scale factors directly to the case.
    /// </summary>
    public string DefineLoadCase(
        string name, string caseType = "NonlinearStatic",
        IReadOnlyList<string>? loadPatterns = null, IReadOnlyList<double>? scaleFactors = null)
    {
        try
        {
            EnsureConnected();
            string ct = caseType.Trim();
            if (ct.Equals("LinearStatic", StringComparison.OrdinalIgnoreCase))
            {
                CheckRet(_safe.InvokeCom("LoadCases.StaticLinear", "SetCase", new object?[] { name }), "LoadCases.StaticLinear.SetCase");
                if (loadPatterns is { Count: > 0 })
                {
                    var sfs = scaleFactors is { Count: > 0 } ? scaleFactors.ToArray() : Enumerable.Repeat(1.0, loadPatterns.Count).ToArray();
                    if (sfs.Length != loadPatterns.Count) return Err("scale_factors must match load_patterns length.");
                    string[] types = Enumerable.Repeat("Load", loadPatterns.Count).ToArray();
                    object?[] lArgs = { name, loadPatterns.Count, types, loadPatterns.ToArray(), sfs };
                    CheckRet(_safe.InvokeCom("LoadCases.StaticLinear", "SetLoads", lArgs, new[] { 2, 3, 4 }), "LoadCases.StaticLinear.SetLoads");
                }
            }
            else if (ct.Equals("NonlinearStatic", StringComparison.OrdinalIgnoreCase))
            {
                CheckRet(_safe.InvokeCom("LoadCases.StaticNonlinear", "SetCase", new object?[] { name }), "LoadCases.StaticNonlinear.SetCase");
                if (loadPatterns is { Count: > 0 })
                {
                    var sfs = scaleFactors is { Count: > 0 } ? scaleFactors.ToArray() : Enumerable.Repeat(1.0, loadPatterns.Count).ToArray();
                    if (sfs.Length != loadPatterns.Count) return Err("scale_factors must match load_patterns length.");
                    string[] types = Enumerable.Repeat("Load", loadPatterns.Count).ToArray();
                    object?[] lArgs = { name, loadPatterns.Count, types, loadPatterns.ToArray(), sfs };
                    CheckRet(_safe.InvokeCom("LoadCases.StaticNonlinear", "SetLoads", lArgs, new[] { 2, 3, 4 }), "LoadCases.StaticNonlinear.SetLoads");
                }
            }
            else if (ct.Equals("Modal", StringComparison.OrdinalIgnoreCase))
            {
                CheckRet(_safe.InvokeCom("LoadCases.ModalEigen", "SetCase", new object?[] { name }), "LoadCases.ModalEigen.SetCase");
            }
            else
            {
                return Err($"Unsupported case_type '{caseType}'.", "Use: LinearStatic, NonlinearStatic (for compression-only soil uplift), or Modal.");
            }
            return Ok(new { name, case_type = ct, load_patterns = loadPatterns, scale_factors = scaleFactors },
                $"CSI SAFE load case '{name}' ({ct}) defined.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string DefineLoadCombo(string name, int comboType = 0, IReadOnlyList<string>? loadNames = null, IReadOnlyList<double>? scaleFactors = null)
    {
        try
        {
            EnsureConnected();
            var names = loadNames ?? Array.Empty<string>();
            var factors = scaleFactors ?? Array.Empty<double>();
            if (names.Count != factors.Count) return Err("load_names and scale_factors must have equal length.");
            CheckRet(_safe.InvokeCom("RespCombo", "Add", new object?[] { name, comboType }), "RespCombo.Add");
            for (int i = 0; i < names.Count; i++)
                CheckRet(_safe.InvokeCom("RespCombo", "SetCaseList", new object?[] { name, 0, names[i], factors[i] }), $"RespCombo.SetCaseList({name})");
            return Ok(new { name, combo_type = comboType, items = names.Count }, $"Load combination '{name}' defined.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string AssignAreaLoad(string name, string loadPattern, double value, int dir = 6, bool replace = true, string itemType = "Object")
    {
        try
        {
            EnsureConnected();
            int it = EtabsConstants.ItemTypes.GetValueOrDefault(itemType, 0);
            // Dir: 6 = Global Z (negative = downward, positive = hydrostatic uplift), 10 = Gravity (positive = downward)
            CheckRet(_safe.InvokeCom("AreaObj", "SetLoadUniform", new object?[] { name, loadPattern, value, dir, replace, "Global", it }),
                "AreaObj.SetLoadUniform");
            return Ok(new { name, load_pattern = loadPattern, value, dir }, $"Area load assigned to '{name}'.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string AssignPointLoad(
        string name, string loadPattern,
        double f1 = 0, double f2 = 0, double f3 = 0,
        double m1 = 0, double m2 = 0, double m3 = 0,
        bool replace = true, string itemType = "Object")
    {
        try
        {
            EnsureConnected();
            int it = EtabsConstants.ItemTypes.GetValueOrDefault(itemType, 0);
            double[] val = { f1, f2, f3, m1, m2, m3 };
            object?[] args = { name, loadPattern, val, replace, "Global", it };
            CheckRet(_safe.InvokeCom("PointObj", "SetLoadForce", args, new[] { 2 }), "PointObj.SetLoadForce");
            return Ok(new { name, load_pattern = loadPattern, forces_moments = val }, $"Point load assigned to '{name}'.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string AssignFrameLoad(
        string name, string loadPattern, double w1, double w2,
        int dir = 10, double dist1 = 0.0, double dist2 = 1.0,
        bool relDist = true, bool replace = true, string itemType = "Object")
    {
        try
        {
            EnsureConnected();
            int it = EtabsConstants.ItemTypes.GetValueOrDefault(itemType, 0);
            CheckRet(_safe.InvokeCom("FrameObj", "SetLoadDistributed",
                new object?[] { name, loadPattern, 1, dir, dist1, dist2, w1, w2, "Global", relDist, replace, it }),
                "FrameObj.SetLoadDistributed");
            return Ok(new { name, load_pattern = loadPattern, w1, w2 }, $"Distributed line load assigned to frame '{name}'.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }
}
