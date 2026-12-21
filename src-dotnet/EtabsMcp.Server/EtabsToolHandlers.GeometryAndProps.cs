using System.Globalization;
using System.Text.Json;

namespace EtabsMcp.Server;

public sealed partial class EtabsToolHandlers
{
    // =========================================================================
    //  5. MODEL GEOMETRY (7 tools)
    // =========================================================================

    public string AddPoint(double x, double y, double z, string name = "", string csys = "Global")
    {
        try
        {
            EnsureConnected();
            object?[] args = { x, y, z, "", name, csys };
            CheckRet(_etabs.InvokeCom("PointObj", "AddCartesian", args, new[] { 3 }), "PointObj.AddCartesian");
            string assigned = Convert.ToString(args[3]) ?? name;
            return Ok(new { name = assigned, x, y, z }, $"Point '{assigned}' added at ({x}, {y}, {z}).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string AddFrame(double x1, double y1, double z1, double x2, double y2, double z2, string propName = "Default", string name = "", string csys = "Global")
    {
        try
        {
            EnsureConnected();
            object?[] args = { x1, y1, z1, x2, y2, z2, "", propName, name, csys };
            CheckRet(_etabs.InvokeCom("FrameObj", "AddByCoord", args, new[] { 6 }), "FrameObj.AddByCoord");
            string assigned = Convert.ToString(args[6]) ?? name;
            return Ok(new
            {
                name = assigned,
                start = new { x = x1, y = y1, z = z1 },
                end = new { x = x2, y = y2, z = z2 },
                section = propName
            }, $"Frame '{assigned}' added.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string AddArea(IReadOnlyList<double> xCoords, IReadOnlyList<double> yCoords, IReadOnlyList<double> zCoords, string propName = "Default", string name = "", string csys = "Global")
    {
        try
        {
            EnsureConnected();
            int n = xCoords.Count;
            if (n < 3) return Err("At least 3 corner points are required.");
            if (yCoords.Count != n || zCoords.Count != n)
                return Err("x_coords, y_coords, and z_coords must have the same length.");

            object?[] args = { n, xCoords.ToArray(), yCoords.ToArray(), zCoords.ToArray(), "", propName, name, csys };
            CheckRet(_etabs.InvokeCom("AreaObj", "AddByCoord", args, new[] { 1, 2, 3, 4 }), "AreaObj.AddByCoord");
            string assigned = Convert.ToString(args[4]) ?? name;
            return Ok(new { name = assigned, num_points = n, section = propName }, $"Area '{assigned}' added with {n} corners.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string GetAllPoints()
    {
        try
        {
            EnsureConnected();
            object?[] listArgs = { 0, Array.Empty<string>() };
            CheckRet(_etabs.InvokeCom("PointObj", "GetNameList", listArgs, new[] { 0, 1 }), "PointObj.GetNameList");
            var names = ComEtabsAdapter.ToStringArray(listArgs[1]);
            var points = new List<object>(names.Length);
            var warnings = new List<string>();
            foreach (string nm in names)
            {
                double x = 0, y = 0, z = 0;
                bool readOk = false;
                try
                {
                    object?[] cArgs = { nm, 0.0, 0.0, 0.0 };
                    CheckRet(_etabs.InvokeCom("PointObj", "GetCoordCartesian", cArgs, new[] { 1, 2, 3 }), "PointObj.GetCoordCartesian");
                    x = Convert.ToDouble(cArgs[1], CultureInfo.InvariantCulture);
                    y = Convert.ToDouble(cArgs[2], CultureInfo.InvariantCulture);
                    z = Convert.ToDouble(cArgs[3], CultureInfo.InvariantCulture);
                    readOk = true;
                }
                catch (Exception ex) { warnings.Add($"Point '{nm}': {ex.Message}"); }
                points.Add(new { name = nm, x, y, z, read_ok = readOk });
            }
            string? units = _etabs.GetStatus().PresentUnits;
            return Ok(new { units, points, warnings }, $"Found {points.Count} point(s){(warnings.Count > 0 ? $" ({warnings.Count} readback warning(s))" : "")}.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string GetAllFrames()
    {
        try
        {
            EnsureConnected();
            object?[] listArgs = { 0, Array.Empty<string>() };
            CheckRet(_etabs.InvokeCom("FrameObj", "GetNameList", listArgs, new[] { 0, 1 }), "FrameObj.GetNameList");
            var names = ComEtabsAdapter.ToStringArray(listArgs[1]);
            var frames = new List<object>(names.Length);
            var warnings = new List<string>();
            foreach (string nm in names)
            {
                string pi = "", pj = "", sec = "";
                try
                {
                    object?[] pArgs = { nm, "", "" };
                    CheckRet(_etabs.InvokeCom("FrameObj", "GetPoints", pArgs, new[] { 1, 2 }), "FrameObj.GetPoints");
                    pi = Convert.ToString(pArgs[1]) ?? "";
                    pj = Convert.ToString(pArgs[2]) ?? "";
                }
                catch (Exception ex) { warnings.Add($"Frame '{nm}' points: {ex.Message}"); }
                try
                {
                    object?[] sArgs = { nm, "", "" };
                    CheckRet(_etabs.InvokeCom("FrameObj", "GetSection", sArgs, new[] { 1, 2 }), "FrameObj.GetSection");
                    sec = Convert.ToString(sArgs[1]) ?? "";
                }
                catch (Exception ex) { warnings.Add($"Frame '{nm}' section: {ex.Message}"); }
                frames.Add(new { name = nm, point_i = pi, point_j = pj, section = sec });
            }
            return Ok(new { frames, warnings }, $"Found {frames.Count} frame(s){(warnings.Count > 0 ? $" ({warnings.Count} readback warning(s))" : "")}.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string GetAllAreas()
    {
        try
        {
            EnsureConnected();
            object?[] listArgs = { 0, Array.Empty<string>() };
            CheckRet(_etabs.InvokeCom("AreaObj", "GetNameList", listArgs, new[] { 0, 1 }), "AreaObj.GetNameList");
            var names = ComEtabsAdapter.ToStringArray(listArgs[1]);
            var areas = new List<object>(names.Length);
            var warnings = new List<string>();
            foreach (string nm in names)
            {
                string[] pts = Array.Empty<string>();
                string sec = "";
                try
                {
                    object?[] pArgs = { nm, 0, Array.Empty<string>() };
                    CheckRet(_etabs.InvokeCom("AreaObj", "GetPoints", pArgs, new[] { 1, 2 }), "AreaObj.GetPoints");
                    pts = ComEtabsAdapter.ToStringArray(pArgs[2]);
                }
                catch (Exception ex) { warnings.Add($"Area '{nm}' points: {ex.Message}"); }
                try
                {
                    object?[] sArgs = { nm, "" };
                    CheckRet(_etabs.InvokeCom("AreaObj", "GetProperty", sArgs, new[] { 1 }), "AreaObj.GetProperty");
                    sec = Convert.ToString(sArgs[1]) ?? "";
                }
                catch (Exception ex) { warnings.Add($"Area '{nm}' property: {ex.Message}"); }
                areas.Add(new { name = nm, num_points = pts.Length, points = pts, section = sec });
            }
            return Ok(new { areas, warnings }, $"Found {areas.Count} area(s){(warnings.Count > 0 ? $" ({warnings.Count} readback warning(s))" : "")}.");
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
                CheckRet(_etabs.InvokeCom("PointObj", "DeleteSpecialPoint", new object?[] { name, 0 }), "PointObj.DeleteSpecialPoint");
            else if (kind == "frame")
                CheckRet(_etabs.InvokeCom("FrameObj", "Delete", new object?[] { name, 0 }), "FrameObj.Delete");
            else if (kind == "area")
                CheckRet(_etabs.InvokeCom("AreaObj", "Delete", new object?[] { name, 0 }), "AreaObj.Delete");
            else if (kind == "link")
                CheckRet(_etabs.InvokeCom("LinkObj", "Delete", new object?[] { name, 0 }), "LinkObj.Delete");
            else
                return Err($"Unknown object type '{objectType}'.", "Use one of: point, frame, area, link.");

            return Ok(new { type = objectType, name }, $"Deleted {objectType} '{name}'.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    // =========================================================================
    //  6. PROPERTIES (7 tools)
    // =========================================================================

    public string DefineMaterial(string name, string materialType = "Concrete", string region = "United States", string standard = "", string grade = "")
    {
        try
        {
            EnsureConnected();
            if (!EtabsConstants.MaterialTypes.TryGetValue(materialType, out int code))
                return Err($"Unsupported material_type '{materialType}'.", $"Use: {string.Join(", ", EtabsConstants.MaterialTypes.Keys)}");
            CheckRet(_etabs.InvokeCom("PropMaterial", "SetMaterial", new object?[] { name, code }), "PropMaterial.SetMaterial");
            return Ok(new { name, type = materialType, region, standard, grade }, $"Material '{name}' defined as {materialType}.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string GetMaterials()
    {
        try
        {
            EnsureConnected();
            object?[] listArgs = { 0, Array.Empty<string>() };
            CheckRet(_etabs.InvokeCom("PropMaterial", "GetNameList", listArgs, new[] { 0, 1 }), "PropMaterial.GetNameList");
            var names = ComEtabsAdapter.ToStringArray(listArgs[1]);
            var mats = new List<object>(names.Length);
            var warnings = new List<string>();
            foreach (string nm in names)
            {
                string typeStr = "Unknown";
                try
                {
                    object?[] mArgs = { nm, 0, 0, "", "" };
                    CheckRet(_etabs.InvokeCom("PropMaterial", "GetMaterial", mArgs, new[] { 1, 2, 3, 4 }), "PropMaterial.GetMaterial");
                    int code = Convert.ToInt32(mArgs[1], CultureInfo.InvariantCulture);
                    typeStr = EtabsConstants.MaterialTypesReverse.GetValueOrDefault(code, "Unknown");
                }
                catch (Exception ex) { warnings.Add($"Material '{nm}': {ex.Message}"); }
                mats.Add(new { name = nm, type = typeStr });
            }
            return Ok(new { materials = mats, warnings }, $"Found {mats.Count} material(s){(warnings.Count > 0 ? $" ({warnings.Count} readback warning(s))" : "")}.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string DefineFrameSection(
        string name, string material, string shape = "Rectangular",
        double depth = 24.0, double width = 12.0,
        double flangeWidthTop = 0.0, double flangeThicknessTop = 0.0,
        double webThickness = 0.0, double flangeWidthBot = 0.0, double flangeThicknessBot = 0.0)
    {
        try
        {
            EnsureConnected();
            object? ret = shape switch
            {
                "Rectangular" => _etabs.InvokeCom("PropFrame", "SetRectangle", new object?[] { name, material, depth, width }),
                "Circular" => _etabs.InvokeCom("PropFrame", "SetCircle", new object?[] { name, material, depth }),
                "Pipe" => _etabs.InvokeCom("PropFrame", "SetPipe", new object?[] { name, material, depth, webThickness }),
                "Box" => _etabs.InvokeCom("PropFrame", "SetTube", new object?[] { name, material, depth, width, flangeThicknessTop, webThickness }),
                "I" => _etabs.InvokeCom("PropFrame", "SetISection", new object?[] { name, material, depth, flangeWidthTop, flangeThicknessTop, webThickness, flangeWidthBot, flangeThicknessBot }),
                "Tee" => _etabs.InvokeCom("PropFrame", "SetTee", new object?[] { name, material, depth, flangeWidthTop, flangeThicknessTop, webThickness }),
                "Channel" => _etabs.InvokeCom("PropFrame", "SetChannel", new object?[] { name, material, depth, flangeWidthTop, flangeThicknessTop, webThickness }),
                _ => throw new ArgumentException($"Unsupported shape '{shape}'. Use: Rectangular, Circular, I, Tee, Channel, Box, Pipe.")
            };
            CheckRet(ret, $"PropFrame.Set{shape}");
            return Ok(new { name, material, shape, depth, width }, $"Frame section '{name}' defined as {shape}.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string GetFrameSections()
    {
        try
        {
            EnsureConnected();
            object?[] args = { 0, Array.Empty<string>() };
            CheckRet(_etabs.InvokeCom("PropFrame", "GetNameList", args, new[] { 0, 1 }), "PropFrame.GetNameList");
            var names = ComEtabsAdapter.ToStringArray(args[1]);
            return Ok(names, $"Found {names.Length} frame section(s).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string DefineAreaSection(string name, string material, string sectionType = "Shell-Thin", double thickness = 8.0, int shellType = 1, string areaKind = "Slab")
    {
        try
        {
            EnsureConnected();
            int st = EtabsConstants.ShellTypes.TryGetValue(sectionType, out int mapped) ? mapped : shellType;
            if (st is not (1 or 2 or 3 or 6))
                return Err($"Unsupported ETABS eShellType '{sectionType}' (code {st}).", "Use: Shell-Thin (1), Shell-Thick (2), Membrane (3), or Shell-Layered (6).");

            if (areaKind.Equals("Wall", StringComparison.OrdinalIgnoreCase))
                CheckRet(_etabs.InvokeCom("PropArea", "SetWall", new object?[] { name, 1, st, material, thickness }), "PropArea.SetWall");
            else
                CheckRet(_etabs.InvokeCom("PropArea", "SetSlab", new object?[] { name, 0, st, material, thickness }), "PropArea.SetSlab");

            return Ok(new { name, material, area_kind = areaKind, type = sectionType, thickness }, $"Area {areaKind.ToLowerInvariant()} section '{name}' defined.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string GetAreaSections()
    {
        try
        {
            EnsureConnected();
            object?[] args = { 0, Array.Empty<string>() };
            CheckRet(_etabs.InvokeCom("PropArea", "GetNameList", args, new[] { 0, 1 }), "PropArea.GetNameList");
            var names = ComEtabsAdapter.ToStringArray(args[1]);
            return Ok(names, $"Found {names.Length} area section(s).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string DefineRebar(string name, double area, double diameter)
    {
        // Verified across ETABS v22, v23, v24 (ETABSv1.dll): cPropRebar is read-only.
        _ = (name, area, diameter);
        return Err(
            "cPropRebar in ETABS OAPI (v22/v23/v24) is read-only and does not expose SetRebar/SetProp.",
            "Define rebar sizes via ETABS UI or interactive database tables ('Rebar Sizes').");
    }

    // =========================================================================
    //  7. ASSIGNMENTS (6 tools)
    // =========================================================================

    public string AssignFrameSection(string name, string sectionName, string itemType = "Object")
    {
        try
        {
            EnsureConnected();
            int it = EtabsConstants.ItemTypes.GetValueOrDefault(itemType, 0);
            CheckRet(_etabs.InvokeCom("FrameObj", "SetSection", new object?[] { name, sectionName, it }), "FrameObj.SetSection");
            return Ok(new { name, section = sectionName }, $"Assigned section '{sectionName}' to frame '{name}'.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string AssignFrameReleases(string name, IReadOnlyList<bool>? startRelease = null, IReadOnlyList<bool>? endRelease = null, string itemType = "Object")
    {
        try
        {
            EnsureConnected();
            bool[] ii = startRelease is not null ? startRelease.ToArray() : new bool[6];
            bool[] jj = endRelease is not null ? endRelease.ToArray() : new bool[6];
            if (ii.Length != 6 || jj.Length != 6)
                return Err("Release lists must have exactly 6 boolean values [P, V2, V3, T, M2, M3].");

            double[] startVals = new double[6];
            double[] endVals = new double[6];
            int it = EtabsConstants.ItemTypes.GetValueOrDefault(itemType, 0);
            object?[] args = { name, ii, jj, startVals, endVals, it };
            CheckRet(_etabs.InvokeCom("FrameObj", "SetReleases", args, new[] { 1, 2, 3, 4 }), "FrameObj.SetReleases");
            return Ok(new { name, start_release = ii, end_release = jj }, $"End releases set for frame '{name}'.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string AssignAreaSection(string name, string sectionName, string itemType = "Object")
    {
        try
        {
            EnsureConnected();
            int it = EtabsConstants.ItemTypes.GetValueOrDefault(itemType, 0);
            CheckRet(_etabs.InvokeCom("AreaObj", "SetProperty", new object?[] { name, sectionName, it }), "AreaObj.SetProperty");
            return Ok(new { name, section = sectionName }, $"Assigned section '{sectionName}' to area '{name}'.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string AssignDiaphragm(string name, string diaphragmName)
    {
        try
        {
            EnsureConnected();
            CheckRet(_etabs.InvokeCom("AreaObj", "SetDiaphragm", new object?[] { name, diaphragmName }), "AreaObj.SetDiaphragm");
            return Ok(new { name, diaphragm = diaphragmName }, $"Diaphragm '{diaphragmName}' assigned to area '{name}'.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string AssignPierLabel(string name, string pierName, string itemType = "Object", string objectType = "Area")
    {
        try
        {
            EnsureConnected();
            int it = EtabsConstants.ItemTypes.GetValueOrDefault(itemType, 0);
            try { _etabs.InvokeCom("PierLabel", "SetPier", new object?[] { pierName }); } catch { }
            string iface = objectType.Equals("Frame", StringComparison.OrdinalIgnoreCase) ? "FrameObj" : "AreaObj";
            CheckRet(_etabs.InvokeCom(iface, "SetPier", new object?[] { name, pierName, it }), $"{iface}.SetPier");
            return Ok(new { name, pier = pierName, object_type = objectType }, $"Pier label '{pierName}' assigned to {objectType} '{name}'.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string AssignSpandrelLabel(string name, string spandrelName, string itemType = "Object", string objectType = "Area", bool isMultiStory = false)
    {
        try
        {
            EnsureConnected();
            int it = EtabsConstants.ItemTypes.GetValueOrDefault(itemType, 0);
            try { _etabs.InvokeCom("SpandrelLabel", "SetSpandrel", new object?[] { spandrelName, isMultiStory }); } catch { }
            string iface = objectType.Equals("Frame", StringComparison.OrdinalIgnoreCase) ? "FrameObj" : "AreaObj";
            CheckRet(_etabs.InvokeCom(iface, "SetSpandrel", new object?[] { name, spandrelName, it }), $"{iface}.SetSpandrel");
            return Ok(new { name, spandrel = spandrelName, object_type = objectType }, $"Spandrel label '{spandrelName}' assigned to {objectType} '{name}'.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    // =========================================================================
    //  8. STIFFNESS MODIFIERS (3 tools)
    // =========================================================================

    public string AssignFrameStiffnessModifiers(
        IReadOnlyList<string>? names = null, string? group = null, string? preset = null,
        double? area = null, double? as2 = null, double? as3 = null,
        double? torsion = null, double? m2 = null, double? m3 = null,
        double? mass = null, double? weight = null)
    {
        try
        {
            EnsureConnected();
            double[] mods;
            if (!string.IsNullOrWhiteSpace(preset))
            {
                if (!EtabsConstants.FramePresets.TryGetValue(preset, out var p))
                    return Err($"Unknown frame preset '{preset}'. Valid presets: {string.Join(", ", EtabsConstants.FramePresets.Keys)}");
                mods = (double[])p.Clone();
            }
            else
            {
                mods = new[] { 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0 };
            }
            if (area.HasValue) mods[0] = area.Value;
            if (as2.HasValue) mods[1] = as2.Value;
            if (as3.HasValue) mods[2] = as3.Value;
            if (torsion.HasValue) mods[3] = torsion.Value;
            if (m2.HasValue) mods[4] = m2.Value;
            if (m3.HasValue) mods[5] = m3.Value;
            if (mass.HasValue) mods[6] = mass.Value;
            if (weight.HasValue) mods[7] = weight.Value;

            var targets = (names is { Count: > 0 }) ? names : _etabs.GetFrameNames(group);
            int updated = 0;
            foreach (string frame in targets)
            {
                CheckRet(_etabs.SetFrameModifiers(frame, mods), $"FrameObj.SetModifiers({frame})");
                updated++;
            }
            return Ok(new { updated_count = updated, modifiers = mods }, $"Applied frame stiffness modifiers to {updated} frame(s).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string AssignAreaStiffnessModifiers(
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
                    return Err($"Unknown area preset '{preset}'. Valid presets: {string.Join(", ", EtabsConstants.AreaPresets.Keys)}");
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

            var targets = (names is { Count: > 0 }) ? names : _etabs.GetAreaNames(group);
            int updated = 0;
            foreach (string areaName in targets)
            {
                CheckRet(_etabs.SetAreaModifiers(areaName, mods), $"AreaObj.SetModifiers({areaName})");
                updated++;
            }
            return Ok(new { updated_count = updated, modifiers = mods }, $"Applied area stiffness modifiers to {updated} area(s).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string ApplyAciStiffnessModifiers(
        IReadOnlyList<string>? beamNames = null, IReadOnlyList<string>? columnNames = null,
        IReadOnlyList<string>? wallNames = null, IReadOnlyList<string>? slabNames = null,
        string beamGroup = "", string columnGroup = "", string wallGroup = "", string slabGroup = "",
        string beamPreset = "aci_beam", string columnPreset = "aci_column",
        string wallPreset = "aci_wall", string slabPreset = "aci_slab")
    {
        try
        {
            EnsureConnected();
            var summary = new Dictionary<string, object>();
            if ((beamNames is { Count: > 0 }) || !string.IsNullOrWhiteSpace(beamGroup))
                summary["beams"] = JsonDocument.Parse(AssignFrameStiffnessModifiers(beamNames, beamGroup, beamPreset)).RootElement.Clone();
            if ((columnNames is { Count: > 0 }) || !string.IsNullOrWhiteSpace(columnGroup))
                summary["columns"] = JsonDocument.Parse(AssignFrameStiffnessModifiers(columnNames, columnGroup, columnPreset)).RootElement.Clone();
            if ((wallNames is { Count: > 0 }) || !string.IsNullOrWhiteSpace(wallGroup))
                summary["walls"] = JsonDocument.Parse(AssignAreaStiffnessModifiers(wallNames, wallGroup, wallPreset)).RootElement.Clone();
            if ((slabNames is { Count: > 0 }) || !string.IsNullOrWhiteSpace(slabGroup))
                summary["slabs"] = JsonDocument.Parse(AssignAreaStiffnessModifiers(slabNames, slabGroup, slabPreset)).RootElement.Clone();

            return Ok(summary, $"Applied ACI/IS stiffness modifiers across {summary.Count} member category(ies).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }
}
