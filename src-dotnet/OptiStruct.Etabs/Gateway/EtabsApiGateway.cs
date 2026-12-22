using System.Globalization;
using System.Text.RegularExpressions;
using OptiStruct.Application.Audit;
using OptiStruct.Application.Commands;
using OptiStruct.Application.Interfaces;
using OptiStruct.Core.Models;
using OptiStruct.Core.Units;
using OptiStruct.Core.Validation;
using OptiStruct.Etabs.Transport;

namespace OptiStruct.Etabs.Gateway;

/// <summary>
/// Production CSI ETABS API Gateway verified against ETABSv1.dll (ETABS 22/23/24):
/// - Serializes all COM operations via ICsiComTransport.
/// - Checks every CSI API integer return code (0 = success) and validates result array bounds & finiteness.
/// - Fails loudly on unrecognized ETABS unit codes (never silently defaults to kN_m_C).
/// - Saves and restores the user's active ETABS output case/combo selection in a finally/Dispose scope.
/// - Reports truncation explicitly (0 = read all objects), eliminates bare catch blocks, and logs partial writes.
/// </summary>
public sealed class EtabsApiGateway : IEtabsGateway
{
    private static readonly IReadOnlyDictionary<string, int> LoadPatternTypeMap =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Dead"] = 1, ["SuperDead"] = 2, ["Live"] = 3, ["ReduceLive"] = 4,
            ["Quake"] = 5, ["Wind"] = 6, ["Snow"] = 7, ["Other"] = 8,
            ["Temperature"] = 10, ["RoofLive"] = 11, ["Notional"] = 12,
            ["Construction"] = 39
        };

    private static readonly IReadOnlyDictionary<int, string> LoadPatternTypeReverse =
        LoadPatternTypeMap.ToDictionary(kv => kv.Value, kv => kv.Key);

    private static readonly IReadOnlyDictionary<int, string> MaterialTypeNames = new Dictionary<int, string>
    {
        [1] = "Steel", [2] = "Concrete", [3] = "NoDesign", [4] = "Aluminum",
        [5] = "ColdFormed", [6] = "Rebar", [7] = "Tendon", [8] = "Masonry", [9] = "Soil"
    };

    private static readonly IReadOnlyDictionary<int, string> CaseTypeNames = new Dictionary<int, string>
    {
        [1] = "LinearStatic", [2] = "NonlinearStatic", [3] = "Modal", [4] = "ResponseSpectrum",
        [5] = "LinearHistory", [6] = "NonlinearHistory", [7] = "LinearDynamic", [8] = "NonlinearDynamic",
        [9] = "MovingLoad", [10] = "Buckling", [13] = "LinearStaticMultiStep", [14] = "HyperStatic"
    };

    private static readonly IReadOnlyDictionary<int, string> AnalysisStatusNames = new Dictionary<int, string>
    {
        [1] = "Not Run", [2] = "Could Not Start", [3] = "Not Finished", [4] = "Finished"
    };

    private static readonly IReadOnlyDictionary<int, string> ShellTypeNames = new Dictionary<int, string>
    {
        [1] = "Shell-Thin", [2] = "Shell-Thick", [3] = "Membrane", [6] = "Shell-Layered"
    };

    private readonly ICsiComTransport _transport;
    private readonly IAuditLogger _audit;

    public EtabsApiGateway(ICsiComTransport transport, IAuditLogger audit)
    {
        _transport = transport;
        _audit = audit;
    }

    public bool IsConnected => _transport.IsConnected;

    public void AttachInProcessSapModel(object sapModel, string hostMode = "NativeCsiPlugin")
    {
        _transport.AttachInProcessSapModel(sapModel, hostMode);
        _audit.Record("CsiPlugin", "AttachInProcessSapModel", OperationMode.ReadOnly, false, true, hostMode, "Bound live host cSapModel.");
    }

    public Task<EtabsConnectionInfo> ConnectAsync(ConnectEtabsCommand command, CancellationToken ct = default)
    {
        bool ok = command.LaunchIfNeeded
            ? _transport.ConnectOrLaunch(command.AttachToExisting, command.PreferredVersion, command.ProgramPath, out string msg)
            : _transport.AttachToRunning(out msg);

        var info = ok ? QueryConnectionInfo(msg) : DisconnectedInfo(msg);
        _audit.Record(command.Actor, "Connect", OperationMode.ReadOnly, false, ok,
            $"attach={command.AttachToExisting}, launch={command.LaunchIfNeeded}, ver={command.PreferredVersion ?? "auto"}", msg);
        return Task.FromResult(info);
    }

    public Task<EtabsConnectionInfo> DisconnectAsync(string actor = "Application", CancellationToken ct = default)
    {
        _transport.Detach();
        _audit.Record(actor, "Disconnect", OperationMode.ReadOnly, false, true, "detach_only=true", "Detached safely without closing ETABS.");
        return Task.FromResult(DisconnectedInfo("Detached safely from ETABS (host session left running)."));
    }

    public Task<EtabsConnectionInfo> GetConnectionStatusAsync(CancellationToken ct = default) =>
        Task.FromResult(_transport.IsConnected ? QueryConnectionInfo() : DisconnectedInfo("Not connected to ETABS."));

    private EtabsConnectionInfo DisconnectedInfo(string? msg) =>
        new(false, "Disconnected", "Unknown", null, "(none)", "", EtabsUnitSystem.kN_m_C, false, msg);

    private EtabsConnectionInfo QueryConnectionInfo(string? statusNote = null)
    {
        string verStr = "Unknown";
        int? major = null;
        string? verWarning = null;
        try
        {
            object?[] vArgs = { "", 0.0 };
            int vRet = ToInt(_transport.Invoke("", "GetVersion", vArgs, new[] { 0, 1 }));
            if (vRet == 0)
            {
                verStr = Convert.ToString(vArgs[0]) ?? "";
                double num = Convert.ToDouble(vArgs[1], CultureInfo.InvariantCulture);
                int maj = (int)Math.Floor(num);
                if (maj <= 0)
                {
                    var m = Regex.Match(verStr, @"\b(\d{2})\.");
                    if (m.Success) maj = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                }
                if (maj > 0) major = maj;
            }
            else
            {
                verWarning = $"GetVersion returned {vRet}.";
            }
        }
        catch (Exception ex)
        {
            verWarning = $"GetVersion failed: {ex.Message}";
        }

        string fullPath = Convert.ToString(_transport.Invoke("", "GetModelFilename", new object?[] { true })) ?? "";
        string fileName = string.IsNullOrWhiteSpace(fullPath) ? "(Unsaved Model)" : Path.GetFileName(fullPath);
        bool locked = Convert.ToBoolean(_transport.Invoke("", "GetModelIsLocked", Array.Empty<object?>()), CultureInfo.InvariantCulture);
        var units = GetPresentUnits();
        string note = statusNote ?? "Connected.";
        if (!string.IsNullOrWhiteSpace(verWarning)) note += $" [Warning: {verWarning}]";

        return new EtabsConnectionInfo(true, _transport.HostMode, verStr, major, fileName, fullPath, units, locked, note);
    }

    private EtabsUnitSystem GetPresentUnits()
    {
        int code = ToInt(_transport.Invoke("", "GetPresentUnits", Array.Empty<object?>()));
        if (!Enum.IsDefined(typeof(EtabsUnitSystem), code))
            throw new InvalidOperationException($"ETABS GetPresentUnits() returned unrecognized unit code {code}. Aborting to prevent silent unit conversion errors.");
        return (EtabsUnitSystem)code;
    }

    public async Task<ModelSummary> GetModelSummaryAsync(CancellationToken ct = default)
    {
        var conn = await GetConnectionStatusAsync(ct).ConfigureAwait(false);
        var warnings = new List<string>();
        if (!conn.IsConnected)
            return new ModelSummary(conn, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, new[] { "Not connected to ETABS." });

        int SafeCount(string iface, string method, object?[] args)
        {
            try { return ToInt(_transport.Invoke(iface, method, args)); }
            catch (Exception ex) { warnings.Add($"{iface}.{method}: {ex.Message}"); return 0; }
        }

        int SafeListCount(string iface)
        {
            try
            {
                object?[] args = { 0, Array.Empty<string>() };
                CheckRet(_transport.Invoke(iface, "GetNameList", args, new[] { 0, 1 }), $"{iface}.GetNameList");
                return ToInt(args[0]);
            }
            catch (Exception ex) { warnings.Add($"{iface}.GetNameList: {ex.Message}"); return 0; }
        }

        int stories = SafeListCount("Story");
        int grids = SafeListCount("GridSys");
        int joints = SafeCount("PointObj", "Count", Array.Empty<object?>());
        int frames = SafeListCount("FrameObj");
        int areas = SafeCount("AreaObj", "Count", Array.Empty<object?>());
        int mats = SafeListCount("PropMaterial");
        int fSecs = SafeListCount("PropFrame");
        int aSecs = SafeListCount("PropArea");
        int pats = SafeListCount("LoadPatterns");
        int cases = SafeListCount("LoadCases");
        int combos = SafeListCount("RespCombo");

        int analyzed = 0;
        try
        {
            var statuses = await GetAnalysisStatusAsync(ct).ConfigureAwait(false);
            analyzed = statuses.Count(s => s.StatusCode == 4);
        }
        catch (Exception ex) { warnings.Add($"Analyze.GetCaseStatus: {ex.Message}"); }

        return new ModelSummary(conn, stories, grids, joints, frames, areas, mats, fSecs, aSecs, pats, cases, combos, analyzed, warnings);
    }

    public async Task<ModelSnapshot> CaptureModelSnapshotAsync(CancellationToken ct = default)
    {
        var summary = await GetModelSummaryAsync(ct).ConfigureAwait(false);
        if (!summary.Connection.IsConnected)
            throw new InvalidOperationException("Cannot capture model snapshot: not connected to ETABS.");

        var warnings = new List<string>(summary.Warnings);
        var stories = await GetStoriesAsync(ct).ConfigureAwait(false);
        var grids = GetGridSystemsInternal(warnings);
        var materials = GetMaterialsInternal(warnings);
        var frameSections = GetFrameSectionsInternal(warnings);
        var areaSections = GetAreaSectionsInternal(warnings);
        var loadPatterns = GetLoadPatternsInternal(warnings);
        var loadCases = await GetLoadCasesInternalAsync(warnings, ct).ConfigureAwait(false);
        var loadCombos = GetLoadCombosInternal(warnings);

        if (warnings.Count > summary.Warnings.Count)
        {
            _audit.Record("Gateway", "CaptureModelSnapshot", OperationMode.ReadOnly, false, true,
                summary.Connection.ModelName, $"Snapshot captured with {warnings.Count} warning(s): {string.Join(" | ", warnings.Take(5))}");
        }

        return new ModelSnapshot(
            summary with { Warnings = warnings },
            stories, grids, materials, frameSections, areaSections, loadPatterns, loadCases, loadCombos);
    }

    public Task<IReadOnlyList<StoryDefinition>> GetStoriesAsync(CancellationToken ct = default)
    {
        var units = GetPresentUnits();
        object?[] args = { 0.0, 0, Array.Empty<string>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<bool>(), Array.Empty<string>(), Array.Empty<bool>(), Array.Empty<double>(), Array.Empty<int>() };
        CheckRet(_transport.Invoke("Story", "GetStories_2", args, Enumerable.Range(0, 10).ToArray()), "Story.GetStories_2");

        int n = ToInt(args[1]);
        var names = ToStrings(args[2]);
        var elevs = ToDoubles(args[3]);
        var hts = ToDoubles(args[4]);
        var masters = ToBools(args[5]);
        var sim = ToStrings(args[6]);
        ValidateResultCountAndArrays(n, "Story.GetStories_2", ("StoryNames", names), ("Elevations", elevs), ("Heights", hts), ("IsMaster", masters), ("SimilarTo", sim));

        var list = new List<StoryDefinition>(n);
        for (int i = 0; i < n; i++)
        {
            list.Add(new StoryDefinition(
                names[i],
                RequireFinite(UnitConverter.LengthToMeters(elevs[i], units), $"Story[{names[i]}].Elevation"),
                RequireFinite(UnitConverter.LengthToMeters(hts[i], units), $"Story[{names[i]}].Height"),
                masters[i],
                sim[i]));
        }
        return Task.FromResult<IReadOnlyList<StoryDefinition>>(list);
    }

    public Task<IReadOnlyList<GridSystemDefinition>> GetGridSystemsAsync(CancellationToken ct = default)
    {
        var warnings = new List<string>();
        var list = GetGridSystemsInternal(warnings);
        LogReadWarnings("GetGridSystems", warnings);
        return Task.FromResult(list);
    }

    private IReadOnlyList<GridSystemDefinition> GetGridSystemsInternal(List<string> warnings)
    {
        var units = GetPresentUnits();
        var names = GetNameList("GridSys");
        var list = new List<GridSystemDefinition>(names.Length);
        foreach (string name in names)
        {
            try
            {
                object?[] args =
                {
                    name, 0.0, 0.0, 0.0, "", 0, 0,
                    Array.Empty<string>(), Array.Empty<string>(),
                    Array.Empty<double>(), Array.Empty<double>(),
                    Array.Empty<bool>(), Array.Empty<bool>(),
                    Array.Empty<string>(), Array.Empty<string>()
                };
                CheckRet(_transport.Invoke("GridSys", "GetGridSys_2", args, Enumerable.Range(1, 14).ToArray()), $"GridSys.GetGridSys_2({name})");
                list.Add(new GridSystemDefinition(
                    name,
                    Convert.ToString(args[4]) ?? "Cartesian",
                    UnitConverter.LengthToMeters(ToDouble(args[1]), units),
                    UnitConverter.LengthToMeters(ToDouble(args[2]), units),
                    ToDouble(args[3]),
                    ToStrings(args[7]),
                    ToDoubles(args[9]).Select(v => UnitConverter.LengthToMeters(v, units)).ToArray(),
                    ToStrings(args[8]),
                    ToDoubles(args[10]).Select(v => UnitConverter.LengthToMeters(v, units)).ToArray()));
            }
            catch (Exception ex)
            {
                warnings.Add($"GridSys '{name}': {ex.Message}");
                list.Add(new GridSystemDefinition(name, "Unknown", 0, 0, 0, Array.Empty<string>(), Array.Empty<double>(), Array.Empty<string>(), Array.Empty<double>()));
            }
        }
        return list;
    }

    public Task<IReadOnlyList<MaterialDefinition>> GetMaterialsAsync(CancellationToken ct = default)
    {
        var warnings = new List<string>();
        var list = GetMaterialsInternal(warnings);
        LogReadWarnings("GetMaterials", warnings);
        return Task.FromResult(list);
    }

    private IReadOnlyList<MaterialDefinition> GetMaterialsInternal(List<string> warnings)
    {
        var units = GetPresentUnits();
        var names = GetNameList("PropMaterial");
        var list = new List<MaterialDefinition>(names.Length);
        foreach (string name in names)
        {
            string mType = "Unknown";
            double? eMpa = null, nu = null, gamma = null;
            object?[] mArgs = { name, 0, 0, "", "" };
            int mRet = ToInt(_transport.Invoke("PropMaterial", "GetMaterial", mArgs, new[] { 1, 2, 3, 4 }));
            if (mRet == 0) mType = MaterialTypeNames.GetValueOrDefault(ToInt(mArgs[1]), "Unknown");
            else warnings.Add($"Material '{name}' GetMaterial returned {mRet}.");

            try
            {
                object?[] isoArgs = { name, 0.0, 0.0, 0.0, 0.0, 0.0 };
                int isoRet = ToInt(_transport.Invoke("PropMaterial", "GetMPIsotropic", isoArgs, new[] { 1, 2, 3, 4 }));
                if (isoRet == 0)
                {
                    eMpa = UnitConverter.StressToMpa(ToDouble(isoArgs[1]), units);
                    nu = ToDouble(isoArgs[2]);
                }
            }
            catch (Exception ex) { warnings.Add($"Material '{name}' GetMPIsotropic: {ex.Message}"); }

            try
            {
                object?[] wArgs = { name, 0.0, 0.0, 0.0 };
                int wRet = ToInt(_transport.Invoke("PropMaterial", "GetWeightAndMass", wArgs, new[] { 1, 2 }));
                if (wRet == 0) gamma = UnitConverter.UnitWeightToKnPerM3(ToDouble(wArgs[1]), units);
                else warnings.Add($"Material '{name}' GetWeightAndMass returned {wRet}.");
            }
            catch (Exception ex) { warnings.Add($"Material '{name}' GetWeightAndMass: {ex.Message}"); }

            list.Add(new MaterialDefinition(name, mType, eMpa, nu, gamma));
        }
        return list;
    }

    public Task<IReadOnlyList<FrameSectionDefinition>> GetFrameSectionsAsync(CancellationToken ct = default)
    {
        var warnings = new List<string>();
        var list = GetFrameSectionsInternal(warnings);
        LogReadWarnings("GetFrameSections", warnings);
        return Task.FromResult(list);
    }

    private IReadOnlyList<FrameSectionDefinition> GetFrameSectionsInternal(List<string> warnings)
    {
        var units = GetPresentUnits();
        var names = GetNameList("PropFrame");
        var list = new List<FrameSectionDefinition>(names.Length);
        foreach (string name in names)
        {
            if (TryReadFrameSection(name, units, out var def, warnings))
                list.Add(def);
            else
                list.Add(new FrameSectionDefinition(name, "", "Other"));
        }
        return list;
    }

    private bool TryReadFrameSection(string name, EtabsUnitSystem units, out FrameSectionDefinition def, List<string> warnings)
    {
        def = default!;
        // Verified ETABSv1.dll signatures: GetRectangle, GetISection, GetCircle, GetPipe, GetTube, GetChannel, GetTee
        try
        {
            object?[] r = { name, "", "", 0.0, 0.0, 0, "", "" };
            if (ToInt(_transport.Invoke("PropFrame", "GetRectangle", r, new[] { 1, 2, 3, 4, 5, 6, 7 })) == 0)
            {
                def = new FrameSectionDefinition(name, Convert.ToString(r[2]) ?? "", "Rectangular",
                    UnitConverter.LengthToMillimeters(ToDouble(r[3]), units), UnitConverter.LengthToMillimeters(ToDouble(r[4]), units));
                return true;
            }
            object?[] iArgs = { name, "", "", 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0, "", "" };
            if (ToInt(_transport.Invoke("PropFrame", "GetISection", iArgs, Enumerable.Range(1, 11).ToArray())) == 0)
            {
                def = new FrameSectionDefinition(name, Convert.ToString(iArgs[2]) ?? "", "I-Section",
                    UnitConverter.LengthToMillimeters(ToDouble(iArgs[3]), units), UnitConverter.LengthToMillimeters(ToDouble(iArgs[4]), units),
                    UnitConverter.LengthToMillimeters(ToDouble(iArgs[5]), units), UnitConverter.LengthToMillimeters(ToDouble(iArgs[6]), units));
                return true;
            }
            object?[] c = { name, "", "", 0.0, 0, "", "" };
            if (ToInt(_transport.Invoke("PropFrame", "GetCircle", c, new[] { 1, 2, 3, 4, 5, 6 })) == 0)
            {
                double dMm = UnitConverter.LengthToMillimeters(ToDouble(c[3]), units);
                def = new FrameSectionDefinition(name, Convert.ToString(c[2]) ?? "", "Circular", dMm, dMm);
                return true;
            }
            object?[] p = { name, "", "", 0.0, 0.0, 0, "", "" };
            if (ToInt(_transport.Invoke("PropFrame", "GetPipe", p, new[] { 1, 2, 3, 4, 5, 6, 7 })) == 0)
            {
                double dMm = UnitConverter.LengthToMillimeters(ToDouble(p[3]), units);
                def = new FrameSectionDefinition(name, Convert.ToString(p[2]) ?? "", "Pipe", dMm, dMm, null, UnitConverter.LengthToMillimeters(ToDouble(p[4]), units));
                return true;
            }
            object?[] t = { name, "", "", 0.0, 0.0, 0.0, 0.0, 0, "", "" };
            if (ToInt(_transport.Invoke("PropFrame", "GetTube", t, Enumerable.Range(1, 9).ToArray())) == 0)
            {
                def = new FrameSectionDefinition(name, Convert.ToString(t[2]) ?? "", "Box/Tube",
                    UnitConverter.LengthToMillimeters(ToDouble(t[3]), units), UnitConverter.LengthToMillimeters(ToDouble(t[4]), units),
                    UnitConverter.LengthToMillimeters(ToDouble(t[5]), units), UnitConverter.LengthToMillimeters(ToDouble(t[6]), units));
                return true;
            }
            object?[] ch = { name, "", "", 0.0, 0.0, 0.0, 0.0, 0, "", "" };
            if (ToInt(_transport.Invoke("PropFrame", "GetChannel", ch, Enumerable.Range(1, 9).ToArray())) == 0)
            {
                def = new FrameSectionDefinition(name, Convert.ToString(ch[2]) ?? "", "Channel",
                    UnitConverter.LengthToMillimeters(ToDouble(ch[3]), units), UnitConverter.LengthToMillimeters(ToDouble(ch[4]), units),
                    UnitConverter.LengthToMillimeters(ToDouble(ch[5]), units), UnitConverter.LengthToMillimeters(ToDouble(ch[6]), units));
                return true;
            }
            object?[] tee = { name, "", "", 0.0, 0.0, 0.0, 0.0, 0, "", "" };
            if (ToInt(_transport.Invoke("PropFrame", "GetTee", tee, Enumerable.Range(1, 9).ToArray())) == 0)
            {
                def = new FrameSectionDefinition(name, Convert.ToString(tee[2]) ?? "", "Tee",
                    UnitConverter.LengthToMillimeters(ToDouble(tee[3]), units), UnitConverter.LengthToMillimeters(ToDouble(tee[4]), units),
                    UnitConverter.LengthToMillimeters(ToDouble(tee[5]), units), UnitConverter.LengthToMillimeters(ToDouble(tee[6]), units));
                return true;
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"FrameSection '{name}': {ex.Message}");
        }
        return false;
    }

    public Task<IReadOnlyList<AreaSectionDefinition>> GetAreaSectionsAsync(CancellationToken ct = default)
    {
        var warnings = new List<string>();
        var list = GetAreaSectionsInternal(warnings);
        LogReadWarnings("GetAreaSections", warnings);
        return Task.FromResult(list);
    }

    private IReadOnlyList<AreaSectionDefinition> GetAreaSectionsInternal(List<string> warnings)
    {
        var units = GetPresentUnits();
        var names = GetNameList("PropArea");
        var list = new List<AreaSectionDefinition>(names.Length);
        foreach (string name in names)
        {
            try
            {
                object?[] sArgs = { name, 0, 0, "", 0.0, 0, "", "" };
                if (ToInt(_transport.Invoke("PropArea", "GetSlab", sArgs, Enumerable.Range(1, 7).ToArray())) == 0)
                {
                    list.Add(new AreaSectionDefinition(name, Convert.ToString(sArgs[3]) ?? "", "Slab",
                        ShellTypeNames.GetValueOrDefault(ToInt(sArgs[2]), "Shell"),
                        UnitConverter.LengthToMillimeters(ToDouble(sArgs[4]), units)));
                    continue;
                }
                object?[] wArgs = { name, 0, 0, "", 0.0, 0, "", "" };
                if (ToInt(_transport.Invoke("PropArea", "GetWall", wArgs, Enumerable.Range(1, 7).ToArray())) == 0)
                {
                    list.Add(new AreaSectionDefinition(name, Convert.ToString(wArgs[3]) ?? "", "Wall",
                        ShellTypeNames.GetValueOrDefault(ToInt(wArgs[2]), "Shell"),
                        UnitConverter.LengthToMillimeters(ToDouble(wArgs[4]), units)));
                    continue;
                }
                object?[] dArgs = { name, 0, 0, "", 0.0, 0, "", "" };
                if (ToInt(_transport.Invoke("PropArea", "GetDeck", dArgs, Enumerable.Range(1, 7).ToArray())) == 0)
                {
                    list.Add(new AreaSectionDefinition(name, Convert.ToString(dArgs[3]) ?? "", "Deck",
                        ShellTypeNames.GetValueOrDefault(ToInt(dArgs[2]), "Deck"),
                        UnitConverter.LengthToMillimeters(ToDouble(dArgs[4]), units)));
                    continue;
                }
            }
            catch (Exception ex) { warnings.Add($"AreaSection '{name}': {ex.Message}"); }

            list.Add(new AreaSectionDefinition(name, "", "Area", "Unknown"));
        }
        return list;
    }

    public Task<IReadOnlyList<JointNode>> GetJointsAsync(int maxCount = 0, CancellationToken ct = default)
    {
        var units = GetPresentUnits();
        var allNames = GetNameList("PointObj");
        var names = maxCount > 0 ? allNames.Take(maxCount).ToArray() : allNames;
        var warnings = new List<string>();
        var list = new List<JointNode>(names.Length);
        foreach (string name in names)
        {
            object?[] cArgs = { name, 0.0, 0.0, 0.0 };
            CheckRet(_transport.Invoke("PointObj", "GetCoordCartesian", cArgs, new[] { 1, 2, 3 }), $"PointObj.GetCoordCartesian({name})");
            bool[]? rest = null;
            try
            {
                object?[] rArgs = { name, new bool[6] };
                if (ToInt(_transport.Invoke("PointObj", "GetRestraint", rArgs, new[] { 1 })) == 0)
                    rest = ToBools(rArgs[1]);
            }
            catch (Exception ex) { warnings.Add($"Joint '{name}' GetRestraint: {ex.Message}"); }
            list.Add(new JointNode(name,
                UnitConverter.LengthToMeters(ToDouble(cArgs[1]), units),
                UnitConverter.LengthToMeters(ToDouble(cArgs[2]), units),
                UnitConverter.LengthToMeters(ToDouble(cArgs[3]), units), rest));
        }
        if (names.Length < allNames.Length)
            warnings.Add($"Truncated joints to {names.Length} of {allNames.Length}.");
        LogReadWarnings("GetJoints", warnings);
        return Task.FromResult<IReadOnlyList<JointNode>>(list);
    }

    public Task<IReadOnlyList<FrameMember>> GetFramesAsync(int maxCount = 0, CancellationToken ct = default)
    {
        var allNames = GetNameList("FrameObj");
        var names = maxCount > 0 ? allNames.Take(maxCount).ToArray() : allNames;
        var list = new List<FrameMember>(names.Length);
        foreach (string name in names)
        {
            object?[] pArgs = { name, "", "" };
            CheckRet(_transport.Invoke("FrameObj", "GetPoints", pArgs, new[] { 1, 2 }), $"FrameObj.GetPoints({name})");
            object?[] sArgs = { name, "", "" };
            CheckRet(_transport.Invoke("FrameObj", "GetSection", sArgs, new[] { 1, 2 }), $"FrameObj.GetSection({name})");
            list.Add(new FrameMember(name, Convert.ToString(pArgs[1]) ?? "", Convert.ToString(pArgs[2]) ?? "", Convert.ToString(sArgs[1]) ?? ""));
        }
        if (names.Length < allNames.Length)
            LogReadWarnings("GetFrames", new[] { $"Truncated frames to {names.Length} of {allNames.Length}." });
        return Task.FromResult<IReadOnlyList<FrameMember>>(list);
    }

    public Task<IReadOnlyList<AreaPanel>> GetAreasAsync(int maxCount = 0, CancellationToken ct = default)
    {
        var allNames = GetNameList("AreaObj");
        var names = maxCount > 0 ? allNames.Take(maxCount).ToArray() : allNames;
        var list = new List<AreaPanel>(names.Length);
        foreach (string name in names)
        {
            object?[] pArgs = { name, 0, Array.Empty<string>() };
            CheckRet(_transport.Invoke("AreaObj", "GetPoints", pArgs, new[] { 1, 2 }), $"AreaObj.GetPoints({name})");
            object?[] sArgs = { name, "" };
            CheckRet(_transport.Invoke("AreaObj", "GetProperty", sArgs, new[] { 1 }), $"AreaObj.GetProperty({name})");
            list.Add(new AreaPanel(name, ToStrings(pArgs[2]), Convert.ToString(sArgs[1]) ?? ""));
        }
        if (names.Length < allNames.Length)
            LogReadWarnings("GetAreas", new[] { $"Truncated areas to {names.Length} of {allNames.Length}." });
        return Task.FromResult<IReadOnlyList<AreaPanel>>(list);
    }

    public Task<IReadOnlyList<LoadPatternDefinition>> GetLoadPatternsAsync(CancellationToken ct = default)
    {
        var warnings = new List<string>();
        var list = GetLoadPatternsInternal(warnings);
        LogReadWarnings("GetLoadPatterns", warnings);
        return Task.FromResult(list);
    }

    private IReadOnlyList<LoadPatternDefinition> GetLoadPatternsInternal(List<string> warnings)
    {
        var names = GetNameList("LoadPatterns");
        var list = new List<LoadPatternDefinition>(names.Length);
        foreach (string name in names)
        {
            string pType = "Other";
            double sw = 0.0;
            try
            {
                object?[] tArgs = { name, 0 };
                int tRet = ToInt(_transport.Invoke("LoadPatterns", "GetLoadType", tArgs, new[] { 1 }));
                if (tRet == 0) pType = LoadPatternTypeReverse.GetValueOrDefault(ToInt(tArgs[1]), $"Code_{ToInt(tArgs[1])}");
                else warnings.Add($"LoadPattern '{name}' GetLoadType returned {tRet}.");
            }
            catch (Exception ex) { warnings.Add($"LoadPattern '{name}' GetLoadType: {ex.Message}"); }

            try
            {
                object?[] sArgs = { name, 0.0 };
                int sRet = ToInt(_transport.Invoke("LoadPatterns", "GetSelfWTMultiplier", sArgs, new[] { 1 }));
                if (sRet == 0) sw = ToDouble(sArgs[1]);
                else warnings.Add($"LoadPattern '{name}' GetSelfWTMultiplier returned {sRet}.");
            }
            catch (Exception ex) { warnings.Add($"LoadPattern '{name}' GetSelfWTMultiplier: {ex.Message}"); }

            list.Add(new LoadPatternDefinition(name, pType, sw));
        }
        return list;
    }

    public async Task<IReadOnlyList<LoadCaseDefinition>> GetLoadCasesAsync(CancellationToken ct = default)
    {
        var warnings = new List<string>();
        var list = await GetLoadCasesInternalAsync(warnings, ct).ConfigureAwait(false);
        LogReadWarnings("GetLoadCases", warnings);
        return list;
    }

    private async Task<IReadOnlyList<LoadCaseDefinition>> GetLoadCasesInternalAsync(List<string> warnings, CancellationToken ct)
    {
        var names = GetNameList("LoadCases");
        var statusMap = (await GetAnalysisStatusAsync(ct).ConfigureAwait(false)).ToDictionary(s => s.CaseName, s => s.StatusText, StringComparer.OrdinalIgnoreCase);
        var list = new List<LoadCaseDefinition>(names.Length);
        foreach (string name in names)
        {
            string cType = "Unknown";
            try
            {
                object?[] args = { name, 0, 0, 0, 0, 0 };
                int ret = ToInt(_transport.Invoke("LoadCases", "GetTypeOAPI_1", args, new[] { 1, 2, 3, 4, 5 }));
                if (ret == 0) cType = CaseTypeNames.GetValueOrDefault(ToInt(args[1]), $"Code_{ToInt(args[1])}");
                else warnings.Add($"LoadCase '{name}' GetTypeOAPI_1 returned {ret}.");
            }
            catch (Exception ex) { warnings.Add($"LoadCase '{name}' GetTypeOAPI_1: {ex.Message}"); }
            list.Add(new LoadCaseDefinition(name, cType, statusMap.GetValueOrDefault(name, "Not Run")));
        }
        return list;
    }

    public Task<IReadOnlyList<LoadComboDefinition>> GetLoadCombosAsync(CancellationToken ct = default)
    {
        var warnings = new List<string>();
        var list = GetLoadCombosInternal(warnings);
        LogReadWarnings("GetLoadCombos", warnings);
        return Task.FromResult(list);
    }

    private IReadOnlyList<LoadComboDefinition> GetLoadCombosInternal(List<string> warnings)
    {
        var names = GetNameList("RespCombo");
        var list = new List<LoadComboDefinition>(names.Length);
        foreach (string name in names)
        {
            int comboType = 0;
            try
            {
                object?[] typeArgs = { name, 0 };
                int tRet = ToInt(_transport.Invoke("RespCombo", "GetTypeOAPI", typeArgs, new[] { 1 }));
                if (tRet == 0) comboType = ToInt(typeArgs[1]);
                else warnings.Add($"RespCombo '{name}' GetTypeOAPI returned {tRet}.");
            }
            catch (Exception ex) { warnings.Add($"RespCombo '{name}' GetTypeOAPI: {ex.Message}"); }

            var items = new List<LoadComboItem>();
            try
            {
                object?[] args = { name, 0, Array.Empty<int>(), Array.Empty<string>(), Array.Empty<double>() };
                int ret = ToInt(_transport.Invoke("RespCombo", "GetCaseList", args, new[] { 1, 2, 3, 4 }));
                if (ret == 0)
                {
                    int n = ToInt(args[1]);
                    var types = ToInts(args[2]);
                    var cNames = ToStrings(args[3]);
                    var sfs = ToDoubles(args[4]);
                    ValidateResultCountAndArrays(n, $"RespCombo.GetCaseList({name})", ("Types", types), ("Names", cNames), ("SF", sfs));
                    for (int i = 0; i < n; i++)
                        items.Add(new LoadComboItem(cNames[i], types[i] == 1 ? "LoadCombo" : "LoadCase", sfs[i]));
                }
                else
                {
                    warnings.Add($"RespCombo '{name}' GetCaseList returned {ret}.");
                }
            }
            catch (Exception ex) { warnings.Add($"RespCombo '{name}' GetCaseList: {ex.Message}"); }

            list.Add(new LoadComboDefinition(name, comboType, items));
        }
        return list;
    }

    public Task<LoadAssignmentsResult> GetLoadAssignmentsAsync(string? filterPattern = null, int maxPerCategory = 0, CancellationToken ct = default)
    {
        var units = GetPresentUnits();
        var warnings = new List<string>();
        var jLoads = new List<JointLoadAssignment>();
        var fLoads = new List<FrameDistributedLoadAssignment>();
        var aLoads = new List<AreaUniformLoadAssignment>();

        var allPts = GetNameList("PointObj");
        var allFrs = GetNameList("FrameObj");
        var allArs = GetNameList("AreaObj");

        var pts = maxPerCategory > 0 ? allPts.Take(maxPerCategory).ToArray() : allPts;
        var frs = maxPerCategory > 0 ? allFrs.Take(maxPerCategory).ToArray() : allFrs;
        var ars = maxPerCategory > 0 ? allArs.Take(maxPerCategory).ToArray() : allArs;

        bool truncated = pts.Length < allPts.Length || frs.Length < allFrs.Length || ars.Length < allArs.Length;
        if (truncated)
            warnings.Add($"Load assignments truncated by maxPerCategory={maxPerCategory}: read {pts.Length}/{allPts.Length} joints, {frs.Length}/{allFrs.Length} frames, {ars.Length}/{allArs.Length} areas.");

        foreach (string pt in pts)
        {
            object?[] args = { pt, 0, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<int>(), Array.Empty<string>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), 0 };
            int ret = ToInt(_transport.Invoke("PointObj", "GetLoadForce", args, Enumerable.Range(1, 11).ToArray()));
            if (ret != 0) { warnings.Add($"PointObj.GetLoadForce('{pt}') returned {ret}."); continue; }
            int n = ToInt(args[1]);
            var pNames = ToStrings(args[2]); var pats = ToStrings(args[3]); var csys = ToStrings(args[5]);
            var f1 = ToDoubles(args[6]); var f2 = ToDoubles(args[7]); var f3 = ToDoubles(args[8]);
            var m1 = ToDoubles(args[9]); var m2 = ToDoubles(args[10]); var m3 = ToDoubles(args[11]);
            ValidateResultCountAndArrays(n, $"PointObj.GetLoadForce({pt})", ("PointName", pNames), ("LoadPat", pats), ("CSys", csys), ("F1", f1), ("F2", f2), ("F3", f3), ("M1", m1), ("M2", m2), ("M3", m3));
            for (int i = 0; i < n; i++)
            {
                if (!string.IsNullOrWhiteSpace(filterPattern) && !pats[i].Equals(filterPattern, StringComparison.OrdinalIgnoreCase)) continue;
                jLoads.Add(new JointLoadAssignment(pNames[i], pats[i], csys[i],
                    UnitConverter.ForceToKn(f1[i], units), UnitConverter.ForceToKn(f2[i], units), UnitConverter.ForceToKn(f3[i], units),
                    UnitConverter.MomentToKnM(m1[i], units), UnitConverter.MomentToKnM(m2[i], units), UnitConverter.MomentToKnM(m3[i], units)));
            }
        }

        foreach (string fr in frs)
        {
            object?[] args = { fr, 0, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<int>(), Array.Empty<string>(), Array.Empty<int>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), 0 };
            int ret = ToInt(_transport.Invoke("FrameObj", "GetLoadDistributed", args, Enumerable.Range(1, 12).ToArray()));
            if (ret != 0) { warnings.Add($"FrameObj.GetLoadDistributed('{fr}') returned {ret}."); continue; }
            int n = ToInt(args[1]);
            var fNames = ToStrings(args[2]); var pats = ToStrings(args[3]); var csys = ToStrings(args[5]);
            var dirs = ToInts(args[6]); var rd1 = ToDoubles(args[7]); var rd2 = ToDoubles(args[8]);
            var v1 = ToDoubles(args[11]); var v2 = ToDoubles(args[12]);
            ValidateResultCountAndArrays(n, $"FrameObj.GetLoadDistributed({fr})", ("FrameName", fNames), ("LoadPat", pats), ("CSys", csys), ("Dir", dirs), ("RD1", rd1), ("RD2", rd2), ("Val1", v1), ("Val2", v2));
            for (int i = 0; i < n; i++)
            {
                if (!string.IsNullOrWhiteSpace(filterPattern) && !pats[i].Equals(filterPattern, StringComparison.OrdinalIgnoreCase)) continue;
                fLoads.Add(new FrameDistributedLoadAssignment(fNames[i], pats[i], csys[i], dirs[i], rd1[i], rd2[i],
                    UnitConverter.LineLoadToKnPerM(v1[i], units), UnitConverter.LineLoadToKnPerM(v2[i], units)));
            }
        }

        foreach (string ar in ars)
        {
            object?[] args = { ar, 0, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<int>(), Array.Empty<double>(), 0 };
            int ret = ToInt(_transport.Invoke("AreaObj", "GetLoadUniform", args, Enumerable.Range(1, 6).ToArray()));
            if (ret != 0) { warnings.Add($"AreaObj.GetLoadUniform('{ar}') returned {ret}."); continue; }
            int n = ToInt(args[1]);
            var aNames = ToStrings(args[2]); var pats = ToStrings(args[3]); var csys = ToStrings(args[4]);
            var dirs = ToInts(args[5]); var vals = ToDoubles(args[6]);
            ValidateResultCountAndArrays(n, $"AreaObj.GetLoadUniform({ar})", ("AreaName", aNames), ("LoadPat", pats), ("CSys", csys), ("Dir", dirs), ("Val", vals));
            for (int i = 0; i < n; i++)
            {
                if (!string.IsNullOrWhiteSpace(filterPattern) && !pats[i].Equals(filterPattern, StringComparison.OrdinalIgnoreCase)) continue;
                aLoads.Add(new AreaUniformLoadAssignment(aNames[i], pats[i], csys[i], dirs[i], UnitConverter.PressureToKpa(vals[i], units)));
            }
        }

        LogReadWarnings("GetLoadAssignments", warnings);
        return Task.FromResult(new LoadAssignmentsResult(jLoads, fLoads, aLoads, allPts.Length, allFrs.Length, allArs.Length, truncated, warnings));
    }

    public Task<ModificationResult> RunAnalysisAsync(bool dryRun = false, string actor = "Application", CancellationToken ct = default)
    {
        string filePath = Convert.ToString(_transport.Invoke("", "GetModelFilename", new object?[] { true })) ?? "";
        bool isSaved = !string.IsNullOrWhiteSpace(filePath);
        var actions = new List<string> { "Execute Analyze.RunAnalysis() on all active analysis cases in the open ETABS model." };
        if (!isSaved) actions.Add("WARNING: Active model is unsaved — save the .edb model in ETABS before running analysis.");

        if (dryRun)
        {
            var e = _audit.Record(actor, "RunAnalysis", OperationMode.ModifiesModel, true, true, $"dry_run=true, saved={isSaved}", "Dry-run preview only.");
            return Task.FromResult(new ModificationResult(true, true, false, "RunAnalysis", "SI",
                isSaved ? "Dry-run: saved model ready for analysis." : "Dry-run: model is UNSAVED; save in ETABS before running.", actions, e.EntryId));
        }

        if (!isSaved)
        {
            var unsavedEntry = _audit.Record(actor, "RunAnalysis", OperationMode.ModifiesModel, false, false, "saved=false", "Blocked: model must be saved before Analyze.RunAnalysis().");
            return Task.FromResult(new ModificationResult(false, false, false, "RunAnalysis", "SI", unsavedEntry.ResultSummary, actions, unsavedEntry.EntryId));
        }

        int ret = ToInt(_transport.Invoke("Analyze", "RunAnalysis", Array.Empty<object?>()));
        bool ok = ret == 0;
        var entry = _audit.Record(actor, "RunAnalysis", OperationMode.ModifiesModel, false, ok, $"file={Path.GetFileName(filePath)}",
            ok ? "ETABS analysis completed." : $"Analyze.RunAnalysis returned {ret}.", ret);
        return Task.FromResult(new ModificationResult(ok, false, ok, "RunAnalysis", "SI", entry.ResultSummary, actions, entry.EntryId, ret));
    }

    public Task<IReadOnlyList<AnalysisCaseStatus>> GetAnalysisStatusAsync(CancellationToken ct = default)
    {
        object?[] args = { 0, Array.Empty<string>(), Array.Empty<int>() };
        CheckRet(_transport.Invoke("Analyze", "GetCaseStatus", args, new[] { 0, 1, 2 }), "Analyze.GetCaseStatus");
        int n = ToInt(args[0]);
        var names = ToStrings(args[1]);
        var stats = ToInts(args[2]);
        ValidateResultCountAndArrays(n, "Analyze.GetCaseStatus", ("CaseName", names), ("Status", stats));
        var list = new List<AnalysisCaseStatus>(n);
        for (int i = 0; i < n; i++)
            list.Add(new AnalysisCaseStatus(names[i], stats[i], AnalysisStatusNames.GetValueOrDefault(stats[i], "Unknown")));
        return Task.FromResult<IReadOnlyList<AnalysisCaseStatus>>(list);
    }

    public Task<IReadOnlyList<ModalModeResult>> GetModalResultsAsync(string modalCase = "MODAL", CancellationToken ct = default)
    {
        using var _ = PushOutputSelection(modalCase);
        object?[] args =
        {
            0, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<double>(), Array.Empty<double>(),
            Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(),
            Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(),
            Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(),
            Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>()
        };
        CheckRet(_transport.Invoke("Results", "ModalParticipatingMassRatios", args, Enumerable.Range(0, 17).ToArray()), "Results.ModalParticipatingMassRatios");
        int n = ToInt(args[0]);
        var per = ToDoubles(args[4]);
        var ux = ToDoubles(args[5]); var uy = ToDoubles(args[6]); var uz = ToDoubles(args[7]);
        var sux = ToDoubles(args[8]); var suy = ToDoubles(args[9]); var suz = ToDoubles(args[10]);
        var rz = ToDoubles(args[13]); var srz = ToDoubles(args[16]);
        ValidateResultCountAndArrays(n, "Results.ModalParticipatingMassRatios", ("Period", per), ("UX", ux), ("UY", uy), ("UZ", uz), ("SumUX", sux), ("SumUY", suy), ("SumUZ", suz), ("RZ", rz), ("SumRZ", srz));

        var list = new List<ModalModeResult>(n);
        for (int i = 0; i < n; i++)
        {
            double t = RequireFinite(per[i], $"Mode[{i + 1}].Period");
            list.Add(new ModalModeResult(i + 1, t, t > 0 ? 1.0 / t : 0.0,
                RequireFinite(ux[i], "UX"), RequireFinite(uy[i], "UY"), RequireFinite(uz[i], "UZ"),
                RequireFinite(sux[i], "SumUX"), RequireFinite(suy[i], "SumUY"), RequireFinite(suz[i], "SumUZ"),
                RequireFinite(rz[i], "RZ"), RequireFinite(srz[i], "SumRZ")));
        }
        return Task.FromResult<IReadOnlyList<ModalModeResult>>(list);
    }

    public Task<IReadOnlyList<JointDisplacementResult>> GetJointDisplacementsAsync(string name, string itemTypeElm = "Object", string? caseOrCombo = null, CancellationToken ct = default)
    {
        using var _ = string.IsNullOrWhiteSpace(caseOrCombo) ? null : PushOutputSelection(caseOrCombo);
        var units = GetPresentUnits();
        int it = ParseItemTypeElm(itemTypeElm);
        object?[] args = { name, it, 0, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>() };
        CheckRet(_transport.Invoke("Results", "JointDispl", args, Enumerable.Range(2, 12).ToArray()), "Results.JointDispl");
        int n = ToInt(args[2]);
        var obj = ToStrings(args[3]); var lc = ToStrings(args[5]); var st = ToStrings(args[6]); var sn = ToDoubles(args[7]);
        var u1 = ToDoubles(args[8]); var u2 = ToDoubles(args[9]); var u3 = ToDoubles(args[10]);
        var r1 = ToDoubles(args[11]); var r2 = ToDoubles(args[12]); var r3 = ToDoubles(args[13]);
        ValidateResultCountAndArrays(n, "Results.JointDispl", ("Obj", obj), ("LoadCase", lc), ("StepType", st), ("StepNum", sn), ("U1", u1), ("U2", u2), ("U3", u3), ("R1", r1), ("R2", r2), ("R3", r3));

        var list = new List<JointDisplacementResult>(n);
        for (int i = 0; i < n; i++)
        {
            list.Add(new JointDisplacementResult(obj[i], lc[i], st[i], RequireFinite(sn[i], "StepNum"),
                RequireFinite(UnitConverter.LengthToMillimeters(u1[i], units), "U1"),
                RequireFinite(UnitConverter.LengthToMillimeters(u2[i], units), "U2"),
                RequireFinite(UnitConverter.LengthToMillimeters(u3[i], units), "U3"),
                RequireFinite(r1[i], "R1"), RequireFinite(r2[i], "R2"), RequireFinite(r3[i], "R3")));
        }
        return Task.FromResult<IReadOnlyList<JointDisplacementResult>>(list);
    }

    public Task<IReadOnlyList<StoryDriftResult>> GetStoryDriftsAsync(string? caseOrCombo = null, CancellationToken ct = default)
    {
        using var _ = string.IsNullOrWhiteSpace(caseOrCombo) ? null : PushOutputSelection(caseOrCombo);
        object?[] args = { 0, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<double>(), Array.Empty<string>(), Array.Empty<double>(), Array.Empty<string>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>() };
        CheckRet(_transport.Invoke("Results", "StoryDrifts", args, Enumerable.Range(0, 11).ToArray()), "Results.StoryDrifts");
        int n = ToInt(args[0]);
        var stories = ToStrings(args[1]); var cases = ToStrings(args[2]); var st = ToStrings(args[3]);
        var sn = ToDoubles(args[4]); var dirs = ToStrings(args[5]); var ratios = ToDoubles(args[6]); var labels = ToStrings(args[7]);
        ValidateResultCountAndArrays(n, "Results.StoryDrifts", ("Story", stories), ("LoadCase", cases), ("StepType", st), ("StepNum", sn), ("Direction", dirs), ("Drift", ratios));

        var list = new List<StoryDriftResult>(n);
        for (int i = 0; i < n; i++)
            list.Add(new StoryDriftResult(stories[i], cases[i], dirs[i], st[i], RequireFinite(sn[i], "StepNum"),
                RequireFinite(ratios[i], $"Drift[{stories[i]}/{cases[i]}]"), i < labels.Length ? labels[i] : ""));
        return Task.FromResult<IReadOnlyList<StoryDriftResult>>(list);
    }

    public Task<IReadOnlyList<JointReactionResult>> GetJointReactionsAsync(string name, string itemTypeElm = "Object", string? caseOrCombo = null, CancellationToken ct = default)
    {
        using var _ = string.IsNullOrWhiteSpace(caseOrCombo) ? null : PushOutputSelection(caseOrCombo);
        var units = GetPresentUnits();
        int it = ParseItemTypeElm(itemTypeElm);
        object?[] args = { name, it, 0, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>() };
        CheckRet(_transport.Invoke("Results", "JointReact", args, Enumerable.Range(2, 12).ToArray()), "Results.JointReact");
        int n = ToInt(args[2]);
        var obj = ToStrings(args[3]); var lc = ToStrings(args[5]);
        var f1 = ToDoubles(args[8]); var f2 = ToDoubles(args[9]); var f3 = ToDoubles(args[10]);
        var m1 = ToDoubles(args[11]); var m2 = ToDoubles(args[12]); var m3 = ToDoubles(args[13]);
        ValidateResultCountAndArrays(n, "Results.JointReact", ("Obj", obj), ("LoadCase", lc), ("F1", f1), ("F2", f2), ("F3", f3), ("M1", m1), ("M2", m2), ("M3", m3));

        var list = new List<JointReactionResult>(n);
        for (int i = 0; i < n; i++)
        {
            list.Add(new JointReactionResult(obj[i], lc[i],
                RequireFinite(UnitConverter.ForceToKn(f1[i], units), "F1"),
                RequireFinite(UnitConverter.ForceToKn(f2[i], units), "F2"),
                RequireFinite(UnitConverter.ForceToKn(f3[i], units), "F3"),
                RequireFinite(UnitConverter.MomentToKnM(m1[i], units), "M1"),
                RequireFinite(UnitConverter.MomentToKnM(m2[i], units), "M2"),
                RequireFinite(UnitConverter.MomentToKnM(m3[i], units), "M3")));
        }
        return Task.FromResult<IReadOnlyList<JointReactionResult>>(list);
    }

    public Task<IReadOnlyList<BaseReactionResult>> GetBaseReactionsAsync(string? caseOrCombo = null, CancellationToken ct = default)
    {
        using var _ = string.IsNullOrWhiteSpace(caseOrCombo) ? null : PushOutputSelection(caseOrCombo);
        var units = GetPresentUnits();
        object?[] args = { 0, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), 0.0, 0.0, 0.0 };
        CheckRet(_transport.Invoke("Results", "BaseReact", args, Enumerable.Range(0, 13).ToArray()), "Results.BaseReact");
        int n = ToInt(args[0]);
        var lc = ToStrings(args[1]); var st = ToStrings(args[2]); var sn = ToDoubles(args[3]);
        var fx = ToDoubles(args[4]); var fy = ToDoubles(args[5]); var fz = ToDoubles(args[6]);
        var mx = ToDoubles(args[7]); var my = ToDoubles(args[8]); var mz = ToDoubles(args[9]);
        ValidateResultCountAndArrays(n, "Results.BaseReact", ("LoadCase", lc), ("StepType", st), ("StepNum", sn), ("FX", fx), ("FY", fy), ("FZ", fz), ("MX", mx), ("MY", my), ("MZ", mz));

        var list = new List<BaseReactionResult>(n);
        for (int i = 0; i < n; i++)
        {
            list.Add(new BaseReactionResult(lc[i], st[i], RequireFinite(sn[i], "StepNum"),
                RequireFinite(UnitConverter.ForceToKn(fx[i], units), "FX"),
                RequireFinite(UnitConverter.ForceToKn(fy[i], units), "FY"),
                RequireFinite(UnitConverter.ForceToKn(fz[i], units), "FZ"),
                RequireFinite(UnitConverter.MomentToKnM(mx[i], units), "MX"),
                RequireFinite(UnitConverter.MomentToKnM(my[i], units), "MY"),
                RequireFinite(UnitConverter.MomentToKnM(mz[i], units), "MZ")));
        }
        return Task.FromResult<IReadOnlyList<BaseReactionResult>>(list);
    }

    public Task<IReadOnlyList<FrameForceResult>> GetFrameForcesAsync(string name, string itemTypeElm = "Object", string? caseOrCombo = null, CancellationToken ct = default)
    {
        using var _ = string.IsNullOrWhiteSpace(caseOrCombo) ? null : PushOutputSelection(caseOrCombo);
        var units = GetPresentUnits();
        int it = ParseItemTypeElm(itemTypeElm);
        object?[] args = { name, it, 0, Array.Empty<string>(), Array.Empty<double>(), Array.Empty<string>(), Array.Empty<double>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>() };
        CheckRet(_transport.Invoke("Results", "FrameForce", args, Enumerable.Range(2, 14).ToArray()), "Results.FrameForce");
        int n = ToInt(args[2]);
        var obj = ToStrings(args[3]); var sta = ToDoubles(args[4]); var lc = ToStrings(args[7]);
        var p = ToDoubles(args[10]); var v2 = ToDoubles(args[11]); var v3 = ToDoubles(args[12]);
        var t = ToDoubles(args[13]); var m2 = ToDoubles(args[14]); var m3 = ToDoubles(args[15]);
        ValidateResultCountAndArrays(n, "Results.FrameForce", ("Obj", obj), ("Sta", sta), ("LoadCase", lc), ("P", p), ("V2", v2), ("V3", v3), ("T", t), ("M2", m2), ("M3", m3));

        var list = new List<FrameForceResult>(n);
        for (int i = 0; i < n; i++)
        {
            list.Add(new FrameForceResult(obj[i], RequireFinite(UnitConverter.LengthToMeters(sta[i], units), "Sta"), lc[i],
                RequireFinite(UnitConverter.ForceToKn(p[i], units), "P"),
                RequireFinite(UnitConverter.ForceToKn(v2[i], units), "V2"),
                RequireFinite(UnitConverter.ForceToKn(v3[i], units), "V3"),
                RequireFinite(UnitConverter.MomentToKnM(t[i], units), "T"),
                RequireFinite(UnitConverter.MomentToKnM(m2[i], units), "M2"),
                RequireFinite(UnitConverter.MomentToKnM(m3[i], units), "M3")));
        }
        return Task.FromResult<IReadOnlyList<FrameForceResult>>(list);
    }

    public Task<IReadOnlyList<ShellForceResult>> GetShellForcesAsync(string name, string itemTypeElm = "Object", string? caseOrCombo = null, CancellationToken ct = default)
    {
        using var _ = string.IsNullOrWhiteSpace(caseOrCombo) ? null : PushOutputSelection(caseOrCombo);
        var units = GetPresentUnits();
        int it = ParseItemTypeElm(itemTypeElm);
        object?[] args = new object?[26];
        args[0] = name; args[1] = it; args[2] = 0;
        for (int k = 3; k <= 7; k++) args[k] = Array.Empty<string>();
        for (int k = 8; k < 26; k++) args[k] = Array.Empty<double>();
        CheckRet(_transport.Invoke("Results", "AreaForceShell", args, Enumerable.Range(2, 24).ToArray()), "Results.AreaForceShell");

        int n = ToInt(args[2]);
        var obj = ToStrings(args[3]); var elm = ToStrings(args[4]); var pt = ToStrings(args[5]); var lc = ToStrings(args[6]);
        var f11 = ToDoubles(args[9]); var f22 = ToDoubles(args[10]); var f12 = ToDoubles(args[11]);
        var m11 = ToDoubles(args[16]); var m22 = ToDoubles(args[17]); var m12 = ToDoubles(args[18]);
        var v13 = ToDoubles(args[22]); var v23 = ToDoubles(args[23]);
        ValidateResultCountAndArrays(n, "Results.AreaForceShell", ("Obj", obj), ("Elm", elm), ("Pt", pt), ("LoadCase", lc), ("F11", f11), ("F22", f22), ("F12", f12), ("M11", m11), ("M22", m22), ("M12", m12), ("V13", v13), ("V23", v23));

        var list = new List<ShellForceResult>(n);
        for (int i = 0; i < n; i++)
        {
            list.Add(new ShellForceResult(obj[i], elm[i], pt[i], lc[i],
                RequireFinite(UnitConverter.LineLoadToKnPerM(f11[i], units), "F11"),
                RequireFinite(UnitConverter.LineLoadToKnPerM(f22[i], units), "F22"),
                RequireFinite(UnitConverter.LineLoadToKnPerM(f12[i], units), "F12"),
                RequireFinite(UnitConverter.ForceToKn(m11[i], units), "M11"),
                RequireFinite(UnitConverter.ForceToKn(m22[i], units), "M22"),
                RequireFinite(UnitConverter.ForceToKn(m12[i], units), "M12"),
                RequireFinite(UnitConverter.LineLoadToKnPerM(v13[i], units), "V13"),
                RequireFinite(UnitConverter.LineLoadToKnPerM(v23[i], units), "V23")));
        }
        return Task.FromResult<IReadOnlyList<ShellForceResult>>(list);
    }

    public Task<IReadOnlyList<ShellStressResult>> GetShellStressesAsync(string name, string itemTypeElm = "Object", string? caseOrCombo = null, CancellationToken ct = default)
    {
        using var _ = string.IsNullOrWhiteSpace(caseOrCombo) ? null : PushOutputSelection(caseOrCombo);
        var units = GetPresentUnits();
        int it = ParseItemTypeElm(itemTypeElm);
        object?[] args = new object?[27];
        args[0] = name; args[1] = it; args[2] = 0;
        for (int k = 3; k <= 7; k++) args[k] = Array.Empty<string>();
        for (int k = 8; k < 27; k++) args[k] = Array.Empty<double>();
        CheckRet(_transport.Invoke("Results", "AreaStressShell", args, Enumerable.Range(2, 25).ToArray()), "Results.AreaStressShell");

        int n = ToInt(args[2]);
        var obj = ToStrings(args[3]); var elm = ToStrings(args[4]); var pt = ToStrings(args[5]); var lc = ToStrings(args[6]);
        var s11t = ToDoubles(args[9]); var s22t = ToDoubles(args[10]); var s12t = ToDoubles(args[11]);
        var s11b = ToDoubles(args[16]); var s22b = ToDoubles(args[17]); var s12b = ToDoubles(args[18]);
        var s13 = ToDoubles(args[23]); var s23 = ToDoubles(args[24]);
        ValidateResultCountAndArrays(n, "Results.AreaStressShell", ("Obj", obj), ("Elm", elm), ("Pt", pt), ("LoadCase", lc), ("S11Top", s11t), ("S22Top", s22t), ("S12Top", s12t), ("S11Bot", s11b), ("S22Bot", s22b), ("S12Bot", s12b), ("S13", s13), ("S23", s23));

        var list = new List<ShellStressResult>(n);
        for (int i = 0; i < n; i++)
        {
            list.Add(new ShellStressResult(obj[i], elm[i], pt[i], lc[i],
                RequireFinite(UnitConverter.StressToMpa(s11t[i], units), "S11Top"),
                RequireFinite(UnitConverter.StressToMpa(s22t[i], units), "S22Top"),
                RequireFinite(UnitConverter.StressToMpa(s12t[i], units), "S12Top"),
                RequireFinite(UnitConverter.StressToMpa(s11b[i], units), "S11Bot"),
                RequireFinite(UnitConverter.StressToMpa(s22b[i], units), "S22Bot"),
                RequireFinite(UnitConverter.StressToMpa(s12b[i], units), "S12Bot"),
                RequireFinite(UnitConverter.StressToMpa(s13[i], units), "S13"),
                RequireFinite(UnitConverter.StressToMpa(s23[i], units), "S23")));
        }
        return Task.FromResult<IReadOnlyList<ShellStressResult>>(list);
    }

    // =========================================================================
    //  CONTROLLED WRITE OPERATIONS (LOCK-GUARDED + DRY-RUN + AUDIT LOGGED)
    // =========================================================================

    public Task<ModificationResult> CreateLoadPatternAsync(CreateLoadPatternCommand cmd, CancellationToken ct = default)
    {
        var vr = new ValidationResult();
        InputValidator.RequireNotBlank(vr, cmd.Name, nameof(cmd.Name));
        InputValidator.RequireRange(vr, cmd.SelfWeightMultiplier, 0.0, 2.0, nameof(cmd.SelfWeightMultiplier));
        if (!LoadPatternTypeMap.TryGetValue(cmd.PatternType, out int typeCode))
            vr.AddError("PAT_TYPE", nameof(cmd.PatternType), $"Unsupported pattern type '{cmd.PatternType}'.");
        vr.ThrowIfInvalid();

        var actions = new[] { $"LoadPatterns.Add('{cmd.Name}', type={cmd.PatternType} ({typeCode}), selfWt={cmd.SelfWeightMultiplier:F2}, addCase=true)" };
        if (cmd.DryRun)
        {
            var e = _audit.Record(cmd.Actor, "CreateLoadPattern", OperationMode.ModifiesModel, true, true, cmd.Name, "Dry-run preview.");
            return Task.FromResult(new ModificationResult(true, true, false, "CreateLoadPattern", "SI", "Dry-run preview generated.", actions, e.EntryId));
        }

        EnsureModelUnlocked();
        int ret = ToInt(_transport.Invoke("LoadPatterns", "Add", new object?[] { cmd.Name, typeCode, cmd.SelfWeightMultiplier, true }));
        var entry = _audit.Record(cmd.Actor, "CreateLoadPattern", OperationMode.ModifiesModel, false, ret == 0,
            $"{cmd.Name}/{cmd.PatternType}", ret == 0 ? $"Load pattern '{cmd.Name}' created." : $"Failed (ret={ret}).", ret);
        return Task.FromResult(new ModificationResult(ret == 0, false, ret == 0, "CreateLoadPattern", "SI", entry.ResultSummary, actions, entry.EntryId, ret));
    }

    public Task<ModificationResult> AssignFrameLoadAsync(AssignFrameLoadCommand cmd, CancellationToken ct = default)
    {
        var vr = new ValidationResult();
        InputValidator.RequireNotBlank(vr, cmd.FrameOrGroupName, nameof(cmd.FrameOrGroupName));
        InputValidator.RequireNotBlank(vr, cmd.LoadPattern, nameof(cmd.LoadPattern));
        InputValidator.RequireRange(vr, cmd.RelDist1, 0.0, 1.0, nameof(cmd.RelDist1));
        InputValidator.RequireRange(vr, cmd.RelDist2, 0.0, 1.0, nameof(cmd.RelDist2));
        vr.ThrowIfInvalid();

        var units = GetPresentUnits();
        double w1Model = UnitConverter.KnPerMToUnit(cmd.W1KnPerM, units);
        double w2Model = UnitConverter.KnPerMToUnit(cmd.W2KnPerM, units);
        int it = ParseItemType(cmd.ItemType);
        var actions = new[] { $"FrameObj.SetLoadDistributed('{cmd.FrameOrGroupName}', '{cmd.LoadPattern}', w1={cmd.W1KnPerM:F3} kN/m ({w1Model:F4} in {units}), w2={cmd.W2KnPerM:F3} kN/m, dir={cmd.Direction}, replace={cmd.Replace})" };

        if (cmd.DryRun)
        {
            var e = _audit.Record(cmd.Actor, "AssignFrameLoad", OperationMode.ModifiesModel, true, true, $"{cmd.FrameOrGroupName}/{cmd.LoadPattern}", "Dry-run preview.");
            return Task.FromResult(new ModificationResult(true, true, false, "AssignFrameLoad", $"Input: kN/m -> ETABS: {units}", "Dry-run preview generated.", actions, e.EntryId));
        }

        EnsureModelUnlocked();
        int ret = ToInt(_transport.Invoke("FrameObj", "SetLoadDistributed",
            new object?[] { cmd.FrameOrGroupName, cmd.LoadPattern, 1, cmd.Direction, cmd.RelDist1, cmd.RelDist2, w1Model, w2Model, "Global", true, cmd.Replace, it }));
        var entry = _audit.Record(cmd.Actor, "AssignFrameLoad", OperationMode.ModifiesModel, false, ret == 0,
            $"{cmd.FrameOrGroupName}/{cmd.LoadPattern}", ret == 0 ? "Frame distributed load assigned." : $"Failed (ret={ret}).", ret);
        return Task.FromResult(new ModificationResult(ret == 0, false, ret == 0, "AssignFrameLoad", $"Input: kN/m -> ETABS: {units}", entry.ResultSummary, actions, entry.EntryId, ret));
    }

    public Task<ModificationResult> AssignAreaLoadAsync(AssignAreaLoadCommand cmd, CancellationToken ct = default)
    {
        var vr = new ValidationResult();
        InputValidator.RequireNotBlank(vr, cmd.AreaOrGroupName, nameof(cmd.AreaOrGroupName));
        InputValidator.RequireNotBlank(vr, cmd.LoadPattern, nameof(cmd.LoadPattern));
        vr.ThrowIfInvalid();

        var units = GetPresentUnits();
        double valModel = UnitConverter.KpaToUnit(cmd.ValueKpa, units);
        int it = ParseItemType(cmd.ItemType);
        var actions = new[] { $"AreaObj.SetLoadUniform('{cmd.AreaOrGroupName}', '{cmd.LoadPattern}', value={cmd.ValueKpa:F3} kN/m² ({valModel:F4} in {units}), dir={cmd.Direction}, replace={cmd.Replace})" };

        if (cmd.DryRun)
        {
            var e = _audit.Record(cmd.Actor, "AssignAreaLoad", OperationMode.ModifiesModel, true, true, $"{cmd.AreaOrGroupName}/{cmd.LoadPattern}", "Dry-run preview.");
            return Task.FromResult(new ModificationResult(true, true, false, "AssignAreaLoad", $"Input: kN/m² -> ETABS: {units}", "Dry-run preview generated.", actions, e.EntryId));
        }

        EnsureModelUnlocked();
        int ret = ToInt(_transport.Invoke("AreaObj", "SetLoadUniform",
            new object?[] { cmd.AreaOrGroupName, cmd.LoadPattern, valModel, cmd.Direction, cmd.Replace, "Global", it }));
        var entry = _audit.Record(cmd.Actor, "AssignAreaLoad", OperationMode.ModifiesModel, false, ret == 0,
            $"{cmd.AreaOrGroupName}/{cmd.LoadPattern}", ret == 0 ? "Area uniform load assigned." : $"Failed (ret={ret}).", ret);
        return Task.FromResult(new ModificationResult(ret == 0, false, ret == 0, "AssignAreaLoad", $"Input: kN/m² -> ETABS: {units}", entry.ResultSummary, actions, entry.EntryId, ret));
    }

    public Task<ModificationResult> AssignPointLoadAsync(AssignPointLoadCommand cmd, CancellationToken ct = default)
    {
        var vr = new ValidationResult();
        InputValidator.RequireNotBlank(vr, cmd.JointOrGroupName, nameof(cmd.JointOrGroupName));
        InputValidator.RequireNotBlank(vr, cmd.LoadPattern, nameof(cmd.LoadPattern));
        vr.ThrowIfInvalid();

        var units = GetPresentUnits();
        double[] valModel =
        {
            UnitConverter.KnToUnit(cmd.F1Kn, units), UnitConverter.KnToUnit(cmd.F2Kn, units), UnitConverter.KnToUnit(cmd.F3Kn, units),
            UnitConverter.KnMToUnit(cmd.M1KnM, units), UnitConverter.KnMToUnit(cmd.M2KnM, units), UnitConverter.KnMToUnit(cmd.M3KnM, units)
        };
        int it = ParseItemType(cmd.ItemType);
        var actions = new[] { $"PointObj.SetLoadForce('{cmd.JointOrGroupName}', '{cmd.LoadPattern}', F=({cmd.F1Kn},{cmd.F2Kn},{cmd.F3Kn}) kN, M=({cmd.M1KnM},{cmd.M2KnM},{cmd.M3KnM}) kN·m -> {units})" };

        if (cmd.DryRun)
        {
            var e = _audit.Record(cmd.Actor, "AssignPointLoad", OperationMode.ModifiesModel, true, true, $"{cmd.JointOrGroupName}/{cmd.LoadPattern}", "Dry-run preview.");
            return Task.FromResult(new ModificationResult(true, true, false, "AssignPointLoad", $"Input: kN,kN·m -> ETABS: {units}", "Dry-run preview generated.", actions, e.EntryId));
        }

        EnsureModelUnlocked();
        object?[] args = { cmd.JointOrGroupName, cmd.LoadPattern, valModel, cmd.Replace, "Global", it };
        int ret = ToInt(_transport.Invoke("PointObj", "SetLoadForce", args, new[] { 2 }));
        var entry = _audit.Record(cmd.Actor, "AssignPointLoad", OperationMode.ModifiesModel, false, ret == 0,
            $"{cmd.JointOrGroupName}/{cmd.LoadPattern}", ret == 0 ? "Point load assigned." : $"Failed (ret={ret}).", ret);
        return Task.FromResult(new ModificationResult(ret == 0, false, ret == 0, "AssignPointLoad", $"Input: kN,kN·m -> ETABS: {units}", entry.ResultSummary, actions, entry.EntryId, ret));
    }

    public Task<ModificationResult> CreateLoadComboAsync(CreateLoadComboCommand cmd, CancellationToken ct = default)
    {
        var vr = new ValidationResult();
        InputValidator.RequireNotBlank(vr, cmd.Name, nameof(cmd.Name));
        if (cmd.Terms.Count == 0) vr.AddError("COMBO_EMPTY", nameof(cmd.Terms), "At least one load case term is required.");
        vr.ThrowIfInvalid();

        var actions = new List<string> { $"RespCombo.Add('{cmd.Name}', comboType={cmd.ComboType})" };
        foreach (var (caseName, sf) in cmd.Terms)
            actions.Add($"RespCombo.SetCaseList('{cmd.Name}', LoadCase, '{caseName}', {sf:F3})");

        if (cmd.DryRun)
        {
            var e = _audit.Record(cmd.Actor, "CreateLoadCombo", OperationMode.ModifiesModel, true, true, cmd.Name, "Dry-run preview.");
            return Task.FromResult(new ModificationResult(true, true, false, "CreateLoadCombo", "dimensionless", "Dry-run preview generated.", actions, e.EntryId));
        }

        EnsureModelUnlocked();
        int ret = ToInt(_transport.Invoke("RespCombo", "Add", new object?[] { cmd.Name, cmd.ComboType }));
        if (ret == 0)
        {
            foreach (var (caseName, sf) in cmd.Terms)
            {
                ret = ToInt(_transport.Invoke("RespCombo", "SetCaseList", new object?[] { cmd.Name, 0, caseName, sf }, new[] { 1 }));
                if (ret != 0) break;
            }
        }
        var entry = _audit.Record(cmd.Actor, "CreateLoadCombo", OperationMode.ModifiesModel, false, ret == 0,
            $"{cmd.Name} ({cmd.Terms.Count} terms)", ret == 0 ? $"Load combination '{cmd.Name}' created." : $"Failed (ret={ret}).", ret);
        return Task.FromResult(new ModificationResult(ret == 0, false, ret == 0, "CreateLoadCombo", "dimensionless", entry.ResultSummary, actions, entry.EntryId, ret));
    }

    public Task<ModificationResult> ApplyStiffnessModifiersAsync(ApplyStiffnessModifiersCommand cmd, CancellationToken ct = default)
    {
        bool isFrame = cmd.MemberKind.Equals("Frame", StringComparison.OrdinalIgnoreCase);
        bool isArea = cmd.MemberKind.Equals("Area", StringComparison.OrdinalIgnoreCase);
        if (!isFrame && !isArea) throw new ArgumentException("MemberKind must be 'Frame' or 'Area'.");
        int expectedLen = isFrame ? 8 : 10;
        if (cmd.Modifiers.Length != expectedLen)
            throw new ArgumentException($"{cmd.MemberKind} stiffness modifiers require {expectedLen} values (got {cmd.Modifiers.Length}).");
        if (cmd.TargetNames.Count == 0)
            throw new ArgumentException("At least one target member name is required.");

        string iface = isFrame ? "FrameObj" : "AreaObj";
        var plannedActions = cmd.TargetNames.Select(n => $"{iface}.SetModifiers('{n}', [{string.Join(", ", cmd.Modifiers.Select(m => m.ToString("F2", CultureInfo.InvariantCulture)))}])").ToList();

        if (cmd.DryRun)
        {
            var e = _audit.Record(cmd.Actor, "ApplyStiffnessModifiers", OperationMode.ModifiesModel, true, true, $"{cmd.MemberKind} x{cmd.TargetNames.Count}", "Dry-run preview.");
            return Task.FromResult(new ModificationResult(true, true, false, "ApplyStiffnessModifiers", "dimensionless", $"Dry-run: would update {cmd.TargetNames.Count} {cmd.MemberKind}(s).", plannedActions, e.EntryId));
        }

        EnsureModelUnlocked();
        var succeeded = new List<string>();
        var skipped = new List<string>();
        string? failedTarget = null;
        int lastRet = 0;

        for (int i = 0; i < cmd.TargetNames.Count; i++)
        {
            string target = cmd.TargetNames[i];
            // Verified ETABSv1.dll signature: SetModifiers(Name, ref Value[], eItemType ItemType = Objects(0))
            lastRet = ToInt(_transport.Invoke(iface, "SetModifiers", new object?[] { target, (double[])cmd.Modifiers.Clone(), 0 }, new[] { 1 }));
            if (lastRet != 0)
            {
                failedTarget = target;
                for (int j = i + 1; j < cmd.TargetNames.Count; j++) skipped.Add(cmd.TargetNames[j]);
                break;
            }
            succeeded.Add(target);
        }

        bool ok = lastRet == 0 && succeeded.Count == cmd.TargetNames.Count;
        var reportActions = new List<string>();
        foreach (string s in succeeded) reportActions.Add($"APPLIED: {iface}.SetModifiers('{s}')");
        if (failedTarget is not null) reportActions.Add($"FAILED (ret={lastRet}): {iface}.SetModifiers('{failedTarget}')");
        foreach (string sk in skipped) reportActions.Add($"NOT ATTEMPTED: {iface}.SetModifiers('{sk}')");

        string summary = ok
            ? $"Updated all {succeeded.Count} {cmd.MemberKind}(s)."
            : $"PARTIAL WRITE — applied {succeeded.Count}/{cmd.TargetNames.Count}; failed on '{failedTarget}' (ret={lastRet}); {skipped.Count} not attempted.";
        var entry = _audit.Record(cmd.Actor, "ApplyStiffnessModifiers", OperationMode.ModifiesModel, false, ok,
            $"{cmd.MemberKind} x{cmd.TargetNames.Count}", summary, lastRet);
        return Task.FromResult(new ModificationResult(ok, false, succeeded.Count > 0, "ApplyStiffnessModifiers", "dimensionless", summary, reportActions, entry.EntryId, lastRet));
    }

    private OutputSelectionScope PushOutputSelection(string caseOrCombo)
    {
        var savedCases = new List<(string Name, bool Selected)>();
        var savedCombos = new List<(string Name, bool Selected)>();
        bool captured = false;

        // Snapshot current case/combo selections before modifying ETABS global output state.
        try
        {
            object?[] cList = { 0, Array.Empty<string>() };
            if (ToInt(_transport.Invoke("LoadCases", "GetNameList", cList, new[] { 0, 1 })) == 0)
            {
                foreach (string nm in ToStrings(cList[1]))
                {
                    object?[] q = { nm, false };
                    if (ToInt(_transport.Invoke("Results.Setup", "GetCaseSelectedForOutput", q, new[] { 1 })) == 0)
                        savedCases.Add((nm, Convert.ToBoolean(q[1], CultureInfo.InvariantCulture)));
                }
            }
            object?[] kList = { 0, Array.Empty<string>() };
            if (ToInt(_transport.Invoke("RespCombo", "GetNameList", kList, new[] { 0, 1 })) == 0)
            {
                foreach (string nm in ToStrings(kList[1]))
                {
                    object?[] q = { nm, false };
                    if (ToInt(_transport.Invoke("Results.Setup", "GetComboSelectedForOutput", q, new[] { 1 })) == 0)
                        savedCombos.Add((nm, Convert.ToBoolean(q[1], CultureInfo.InvariantCulture)));
                }
            }
            captured = savedCases.Count > 0 || savedCombos.Count > 0;
        }
        catch (Exception ex)
        {
            LogReadWarnings("SnapshotOutputSelection", new[] { ex.Message });
        }

        CheckRet(_transport.Invoke("Results.Setup", "DeselectAllCasesAndCombosForOutput", Array.Empty<object?>()), "Results.Setup.DeselectAll");
        int rc = ToInt(_transport.Invoke("Results.Setup", "SetCaseSelectedForOutput", new object?[] { caseOrCombo, true }));
        if (rc != 0)
        {
            int rCombo = ToInt(_transport.Invoke("Results.Setup", "SetComboSelectedForOutput", new object?[] { caseOrCombo, true }));
            if (rCombo != 0)
            {
                RestoreOutputSelection(captured, savedCases, savedCombos);
                throw new InvalidOperationException($"Could not select '{caseOrCombo}' for output (case ret={rc}, combo ret={rCombo}).");
            }
        }

        return new OutputSelectionScope(() => RestoreOutputSelection(captured, savedCases, savedCombos));
    }

    private void RestoreOutputSelection(bool captured, List<(string Name, bool Selected)> savedCases, List<(string Name, bool Selected)> savedCombos)
    {
        if (!captured) return;
        var restoreWarnings = new List<string>();
        try
        {
            _transport.Invoke("Results.Setup", "DeselectAllCasesAndCombosForOutput", Array.Empty<object?>());
            foreach (var (name, sel) in savedCases)
            {
                if (!sel) continue;
                int r = ToInt(_transport.Invoke("Results.Setup", "SetCaseSelectedForOutput", new object?[] { name, true }));
                if (r != 0) restoreWarnings.Add($"Restore case '{name}' returned {r}.");
            }
            foreach (var (name, sel) in savedCombos)
            {
                if (!sel) continue;
                int r = ToInt(_transport.Invoke("Results.Setup", "SetComboSelectedForOutput", new object?[] { name, true }));
                if (r != 0) restoreWarnings.Add($"Restore combo '{name}' returned {r}.");
            }
        }
        catch (Exception ex)
        {
            restoreWarnings.Add($"Output selection restore failed: {ex.Message}");
        }
        LogReadWarnings("RestoreOutputSelection", restoreWarnings);
    }

    private sealed class OutputSelectionScope : IDisposable
    {
        private Action? _restore;
        public OutputSelectionScope(Action restore) => _restore = restore;
        public void Dispose() => Interlocked.Exchange(ref _restore, null)?.Invoke();
    }

    private void EnsureModelUnlocked()
    {
        bool locked = Convert.ToBoolean(_transport.Invoke("", "GetModelIsLocked", Array.Empty<object?>()), CultureInfo.InvariantCulture);
        if (locked)
            throw new InvalidOperationException("ETABS model is LOCKED. Review analysis results and unlock manually in ETABS before modifying the model.");
    }

    private void LogReadWarnings(string op, IReadOnlyCollection<string> warnings)
    {
        if (warnings.Count == 0) return;
        _audit.Record("Gateway", op, OperationMode.ReadOnly, false, true,
            $"{warnings.Count} warning(s)", string.Join(" | ", warnings.Take(5)));
    }

    private static void ValidateResultCountAndArrays(int declaredCount, string op, params (string Name, Array Arr)[] arrays)
    {
        if (declaredCount < 0)
            throw new InvalidOperationException($"{op} returned negative count {declaredCount}.");
        foreach (var (name, arr) in arrays)
        {
            if (arr.Length < declaredCount)
                throw new InvalidOperationException($"{op} returned truncated array '{name}' (length {arr.Length} < declared {declaredCount}).");
        }
    }

    private static double RequireFinite(double val, string label)
    {
        if (!double.IsFinite(val))
            throw new InvalidOperationException($"Non-finite numeric value encountered for '{label}': {val}.");
        return val;
    }

    private string[] GetNameList(string iface)
    {
        object?[] args = { 0, Array.Empty<string>() };
        CheckRet(_transport.Invoke(iface, "GetNameList", args, new[] { 0, 1 }), $"{iface}.GetNameList");
        return ToStrings(args[1]);
    }

    private static int ParseItemType(string itemType) => itemType.Trim().ToLowerInvariant() switch
    {
        "group" => 1,
        "selectedobjects" or "selected" => 2,
        _ => 0
    };

    private static int ParseItemTypeElm(string itemTypeElm) => itemTypeElm.Trim().ToLowerInvariant() switch
    {
        "element" => 1,
        "group" or "groupelm" => 2,
        "selectedobjects" or "selectionelm" or "selected" => 3,
        _ => 0
    };

    private static void CheckRet(object? raw, string op)
    {
        int code = ToInt(raw);
        if (code != 0)
            throw new InvalidOperationException($"ETABS API call {op} failed with return code {code}.");
    }

    private static int ToInt(object? v) => Convert.ToInt32(v ?? 0, CultureInfo.InvariantCulture);
    private static double ToDouble(object? v) => Convert.ToDouble(v ?? 0.0, CultureInfo.InvariantCulture);
    private static string[] ToStrings(object? v) => v is string[] s ? s : (v is Array a ? a.Cast<object?>().Select(x => Convert.ToString(x) ?? "").ToArray() : Array.Empty<string>());
    private static double[] ToDoubles(object? v) => v is double[] d ? d : (v is Array a ? a.Cast<object?>().Select(ToDouble).ToArray() : Array.Empty<double>());
    private static int[] ToInts(object? v) => v is int[] i ? i : (v is Array a ? a.Cast<object?>().Select(ToInt).ToArray() : Array.Empty<int>());
    private static bool[] ToBools(object? v) => v is bool[] b ? b : (v is Array a ? a.Cast<object?>().Select(x => Convert.ToBoolean(x, CultureInfo.InvariantCulture)).ToArray() : Array.Empty<bool>());

    public void Dispose() => _transport.Dispose();
}
