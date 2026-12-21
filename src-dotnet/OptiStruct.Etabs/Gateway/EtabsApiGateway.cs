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
/// - Checks every CSI API integer return code (0 = success).
/// - Normalizes all numerical reads/writes through UnitConverter to canonical SI units.
/// - Supports Dry-Run previews, model-lock guards, and mandatory AuditLogger entries on every write.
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
        try
        {
            object?[] vArgs = { "", 0.0 };
            if (ToInt(_transport.Invoke("", "GetVersion", vArgs, new[] { 0, 1 })) == 0)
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
        }
        catch { }

        string fullPath = Convert.ToString(_transport.Invoke("", "GetModelFilename", new object?[] { true })) ?? "";
        string fileName = string.IsNullOrWhiteSpace(fullPath) ? "(Unsaved Model)" : Path.GetFileName(fullPath);
        bool locked = Convert.ToBoolean(_transport.Invoke("", "GetModelIsLocked", Array.Empty<object?>()), CultureInfo.InvariantCulture);
        var units = GetPresentUnits();

        return new EtabsConnectionInfo(true, _transport.HostMode, verStr, major, fileName, fullPath, units, locked, statusNote ?? "Connected.");
    }

    private EtabsUnitSystem GetPresentUnits()
    {
        int code = ToInt(_transport.Invoke("", "GetPresentUnits", Array.Empty<object?>()));
        return Enum.IsDefined(typeof(EtabsUnitSystem), code) ? (EtabsUnitSystem)code : EtabsUnitSystem.kN_m_C;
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

        return new ModelSnapshot(
            summary,
            await GetStoriesAsync(ct).ConfigureAwait(false),
            await GetGridSystemsAsync(ct).ConfigureAwait(false),
            await GetMaterialsAsync(ct).ConfigureAwait(false),
            await GetFrameSectionsAsync(ct).ConfigureAwait(false),
            await GetAreaSectionsAsync(ct).ConfigureAwait(false),
            await GetLoadPatternsAsync(ct).ConfigureAwait(false),
            await GetLoadCasesAsync(ct).ConfigureAwait(false),
            await GetLoadCombosAsync(ct).ConfigureAwait(false));
    }

    public Task<IReadOnlyList<StoryDefinition>> GetStoriesAsync(CancellationToken ct = default)
    {
        var units = GetPresentUnits();
        object?[] args = { 0.0, 0, Array.Empty<string>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<bool>(), Array.Empty<string>(), Array.Empty<bool>(), Array.Empty<double>(), Array.Empty<int>() };
        CheckRet(_transport.Invoke("Story", "GetStories_2", args, new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 }), "Story.GetStories_2");

        int n = ToInt(args[1]);
        var names = ToStrings(args[2]);
        var elevs = ToDoubles(args[3]);
        var hts = ToDoubles(args[4]);
        var masters = ToBools(args[5]);
        var sim = ToStrings(args[6]);

        var list = new List<StoryDefinition>(n);
        for (int i = 0; i < n; i++)
        {
            list.Add(new StoryDefinition(
                i < names.Length ? names[i] : "",
                UnitConverter.LengthToMeters(i < elevs.Length ? elevs[i] : 0.0, units),
                UnitConverter.LengthToMeters(i < hts.Length ? hts[i] : 0.0, units),
                i < masters.Length && masters[i],
                i < sim.Length ? sim[i] : ""));
        }
        return Task.FromResult<IReadOnlyList<StoryDefinition>>(list);
    }

    public Task<IReadOnlyList<GridSystemDefinition>> GetGridSystemsAsync(CancellationToken ct = default)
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
            catch
            {
                list.Add(new GridSystemDefinition(name, "Unknown", 0, 0, 0, Array.Empty<string>(), Array.Empty<double>(), Array.Empty<string>(), Array.Empty<double>()));
            }
        }
        return Task.FromResult<IReadOnlyList<GridSystemDefinition>>(list);
    }

    public Task<IReadOnlyList<MaterialDefinition>> GetMaterialsAsync(CancellationToken ct = default)
    {
        var units = GetPresentUnits();
        var names = GetNameList("PropMaterial");
        var list = new List<MaterialDefinition>(names.Length);
        foreach (string name in names)
        {
            string mType = "Unknown";
            double? eMpa = null, nu = null, gamma = null;
            object?[] mArgs = { name, 0, 0, "", "" };
            if (ToInt(_transport.Invoke("PropMaterial", "GetMaterial", mArgs, new[] { 1, 2, 3, 4 })) == 0)
                mType = MaterialTypeNames.GetValueOrDefault(ToInt(mArgs[1]), "Unknown");

            try
            {
                object?[] isoArgs = { name, 0.0, 0.0, 0.0, 0.0, 0.0 };
                if (ToInt(_transport.Invoke("PropMaterial", "GetMPIsotropic", isoArgs, new[] { 1, 2, 3, 4 })) == 0)
                {
                    eMpa = UnitConverter.StressToMpa(ToDouble(isoArgs[1]), units);
                    nu = ToDouble(isoArgs[2]);
                }
            }
            catch { }

            try
            {
                object?[] wArgs = { name, 0.0, 0.0, 0.0 };
                if (ToInt(_transport.Invoke("PropMaterial", "GetWeightAndMass", wArgs, new[] { 1, 2 })) == 0)
                    gamma = UnitConverter.UnitWeightToKnPerM3(ToDouble(wArgs[1]), units);
            }
            catch { }

            list.Add(new MaterialDefinition(name, mType, eMpa, nu, gamma));
        }
        return Task.FromResult<IReadOnlyList<MaterialDefinition>>(list);
    }

    public Task<IReadOnlyList<FrameSectionDefinition>> GetFrameSectionsAsync(CancellationToken ct = default)
    {
        var units = GetPresentUnits();
        var names = GetNameList("PropFrame");
        var list = new List<FrameSectionDefinition>(names.Length);
        foreach (string name in names)
        {
            try
            {
                object?[] rArgs = { name, "", "", 0.0, 0.0, 0, "", "" };
                if (ToInt(_transport.Invoke("PropFrame", "GetRectangle", rArgs, new[] { 1, 2, 3, 4, 5, 6, 7 })) == 0)
                {
                    list.Add(new FrameSectionDefinition(name, Convert.ToString(rArgs[2]) ?? "", "Rectangular",
                        UnitConverter.LengthToMillimeters(ToDouble(rArgs[3]), units),
                        UnitConverter.LengthToMillimeters(ToDouble(rArgs[4]), units)));
                    continue;
                }
            }
            catch { }

            try
            {
                object?[] iArgs = { name, "", "", 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0, "", "" };
                if (ToInt(_transport.Invoke("PropFrame", "GetISection", iArgs, Enumerable.Range(1, 11).ToArray())) == 0)
                {
                    list.Add(new FrameSectionDefinition(name, Convert.ToString(iArgs[2]) ?? "", "I-Section",
                        UnitConverter.LengthToMillimeters(ToDouble(iArgs[3]), units),
                        UnitConverter.LengthToMillimeters(ToDouble(iArgs[4]), units),
                        UnitConverter.LengthToMillimeters(ToDouble(iArgs[5]), units),
                        UnitConverter.LengthToMillimeters(ToDouble(iArgs[6]), units)));
                    continue;
                }
            }
            catch { }

            list.Add(new FrameSectionDefinition(name, "", "Other"));
        }
        return Task.FromResult<IReadOnlyList<FrameSectionDefinition>>(list);
    }

    public Task<IReadOnlyList<AreaSectionDefinition>> GetAreaSectionsAsync(CancellationToken ct = default)
    {
        var units = GetPresentUnits();
        var names = GetNameList("PropArea");
        var list = new List<AreaSectionDefinition>(names.Length);
        foreach (string name in names)
        {
            try
            {
                object?[] sArgs = { name, 0, 0, "", 0.0, 0, "", "" };
                if (ToInt(_transport.Invoke("PropArea", "GetSlab", sArgs, new[] { 1, 2, 3, 4, 5, 6, 7 })) == 0)
                {
                    list.Add(new AreaSectionDefinition(name, Convert.ToString(sArgs[3]) ?? "", "Slab",
                        ShellTypeNames.GetValueOrDefault(ToInt(sArgs[2]), "Shell"),
                        UnitConverter.LengthToMillimeters(ToDouble(sArgs[4]), units)));
                    continue;
                }
            }
            catch { }

            try
            {
                object?[] wArgs = { name, 0, 0, "", 0.0, 0, "", "" };
                if (ToInt(_transport.Invoke("PropArea", "GetWall", wArgs, new[] { 1, 2, 3, 4, 5, 6, 7 })) == 0)
                {
                    list.Add(new AreaSectionDefinition(name, Convert.ToString(wArgs[3]) ?? "", "Wall",
                        ShellTypeNames.GetValueOrDefault(ToInt(wArgs[2]), "Shell"),
                        UnitConverter.LengthToMillimeters(ToDouble(wArgs[4]), units)));
                    continue;
                }
            }
            catch { }

            list.Add(new AreaSectionDefinition(name, "", "Area", "Unknown"));
        }
        return Task.FromResult<IReadOnlyList<AreaSectionDefinition>>(list);
    }

    public Task<IReadOnlyList<JointNode>> GetJointsAsync(int maxCount = 500, CancellationToken ct = default)
    {
        var units = GetPresentUnits();
        var names = GetNameList("PointObj").Take(Math.Max(1, maxCount)).ToArray();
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
            catch { }
            list.Add(new JointNode(name,
                UnitConverter.LengthToMeters(ToDouble(cArgs[1]), units),
                UnitConverter.LengthToMeters(ToDouble(cArgs[2]), units),
                UnitConverter.LengthToMeters(ToDouble(cArgs[3]), units), rest));
        }
        return Task.FromResult<IReadOnlyList<JointNode>>(list);
    }

    public Task<IReadOnlyList<FrameMember>> GetFramesAsync(int maxCount = 500, CancellationToken ct = default)
    {
        var names = GetNameList("FrameObj").Take(Math.Max(1, maxCount)).ToArray();
        var list = new List<FrameMember>(names.Length);
        foreach (string name in names)
        {
            object?[] pArgs = { name, "", "" };
            CheckRet(_transport.Invoke("FrameObj", "GetPoints", pArgs, new[] { 1, 2 }), $"FrameObj.GetPoints({name})");
            object?[] sArgs = { name, "", "" };
            CheckRet(_transport.Invoke("FrameObj", "GetSection", sArgs, new[] { 1, 2 }), $"FrameObj.GetSection({name})");
            list.Add(new FrameMember(name, Convert.ToString(pArgs[1]) ?? "", Convert.ToString(pArgs[2]) ?? "", Convert.ToString(sArgs[1]) ?? ""));
        }
        return Task.FromResult<IReadOnlyList<FrameMember>>(list);
    }

    public Task<IReadOnlyList<AreaPanel>> GetAreasAsync(int maxCount = 500, CancellationToken ct = default)
    {
        var names = GetNameList("AreaObj").Take(Math.Max(1, maxCount)).ToArray();
        var list = new List<AreaPanel>(names.Length);
        foreach (string name in names)
        {
            object?[] pArgs = { name, 0, Array.Empty<string>() };
            CheckRet(_transport.Invoke("AreaObj", "GetPoints", pArgs, new[] { 1, 2 }), $"AreaObj.GetPoints({name})");
            object?[] sArgs = { name, "" };
            CheckRet(_transport.Invoke("AreaObj", "GetProperty", sArgs, new[] { 1 }), $"AreaObj.GetProperty({name})");
            list.Add(new AreaPanel(name, ToStrings(pArgs[2]), Convert.ToString(sArgs[1]) ?? ""));
        }
        return Task.FromResult<IReadOnlyList<AreaPanel>>(list);
    }

    public Task<IReadOnlyList<LoadPatternDefinition>> GetLoadPatternsAsync(CancellationToken ct = default)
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
                if (ToInt(_transport.Invoke("LoadPatterns", "GetLoadType", tArgs, new[] { 1 })) == 0)
                    pType = LoadPatternTypeReverse.GetValueOrDefault(ToInt(tArgs[1]), $"Code_{ToInt(tArgs[1])}");
            }
            catch { }
            try
            {
                object?[] sArgs = { name, 0.0 };
                if (ToInt(_transport.Invoke("LoadPatterns", "GetSelfWTMultiplier", sArgs, new[] { 1 })) == 0)
                    sw = ToDouble(sArgs[1]);
            }
            catch { }
            list.Add(new LoadPatternDefinition(name, pType, sw));
        }
        return Task.FromResult<IReadOnlyList<LoadPatternDefinition>>(list);
    }

    public async Task<IReadOnlyList<LoadCaseDefinition>> GetLoadCasesAsync(CancellationToken ct = default)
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
                if (ToInt(_transport.Invoke("LoadCases", "GetTypeOAPI_1", args, new[] { 1, 2, 3, 4, 5 })) == 0)
                    cType = CaseTypeNames.GetValueOrDefault(ToInt(args[1]), $"Code_{ToInt(args[1])}");
            }
            catch { }
            list.Add(new LoadCaseDefinition(name, cType, statusMap.GetValueOrDefault(name, "Not Run")));
        }
        return list;
    }

    public Task<IReadOnlyList<LoadComboDefinition>> GetLoadCombosAsync(CancellationToken ct = default)
    {
        var names = GetNameList("RespCombo");
        var list = new List<LoadComboDefinition>(names.Length);
        foreach (string name in names)
        {
            var items = new List<LoadComboItem>();
            try
            {
                object?[] args = { name, 0, Array.Empty<int>(), Array.Empty<string>(), Array.Empty<double>() };
                if (ToInt(_transport.Invoke("RespCombo", "GetCaseList", args, new[] { 1, 2, 3, 4 })) == 0)
                {
                    int n = ToInt(args[1]);
                    var types = ToInts(args[2]);
                    var cNames = ToStrings(args[3]);
                    var sfs = ToDoubles(args[4]);
                    for (int i = 0; i < n; i++)
                        items.Add(new LoadComboItem(i < cNames.Length ? cNames[i] : "", (i < types.Length && types[i] == 1) ? "LoadCombo" : "LoadCase", i < sfs.Length ? sfs[i] : 0.0));
                }
            }
            catch { }
            list.Add(new LoadComboDefinition(name, 0, items));
        }
        return Task.FromResult<IReadOnlyList<LoadComboDefinition>>(list);
    }

    public Task<(IReadOnlyList<JointLoadAssignment> JointLoads, IReadOnlyList<FrameDistributedLoadAssignment> FrameLoads, IReadOnlyList<AreaUniformLoadAssignment> AreaLoads)>
        GetLoadAssignmentsAsync(string? filterPattern = null, CancellationToken ct = default)
    {
        var units = GetPresentUnits();
        var jLoads = new List<JointLoadAssignment>();
        var fLoads = new List<FrameDistributedLoadAssignment>();
        var aLoads = new List<AreaUniformLoadAssignment>();

        // Readback verified via ETABSv1.dll GetLoadForce / GetLoadDistributed / GetLoadUniform with eItemType=Group("All") or per-object
        foreach (string pt in GetNameList("PointObj").Take(250))
        {
            object?[] args = { pt, 0, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<int>(), Array.Empty<string>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), 0 };
            if (ToInt(_transport.Invoke("PointObj", "GetLoadForce", args, Enumerable.Range(1, 11).ToArray())) == 0)
            {
                int n = ToInt(args[1]);
                var pNames = ToStrings(args[2]); var pats = ToStrings(args[3]); var csys = ToStrings(args[5]);
                var f1 = ToDoubles(args[6]); var f2 = ToDoubles(args[7]); var f3 = ToDoubles(args[8]);
                var m1 = ToDoubles(args[9]); var m2 = ToDoubles(args[10]); var m3 = ToDoubles(args[11]);
                for (int i = 0; i < n; i++)
                {
                    if (!string.IsNullOrWhiteSpace(filterPattern) && !pats[i].Equals(filterPattern, StringComparison.OrdinalIgnoreCase)) continue;
                    jLoads.Add(new JointLoadAssignment(pNames[i], pats[i], csys[i],
                        UnitConverter.ForceToKn(f1[i], units), UnitConverter.ForceToKn(f2[i], units), UnitConverter.ForceToKn(f3[i], units),
                        UnitConverter.MomentToKnM(m1[i], units), UnitConverter.MomentToKnM(m2[i], units), UnitConverter.MomentToKnM(m3[i], units)));
                }
            }
        }

        foreach (string fr in GetNameList("FrameObj").Take(250))
        {
            object?[] args = { fr, 0, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<int>(), Array.Empty<string>(), Array.Empty<int>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), 0 };
            if (ToInt(_transport.Invoke("FrameObj", "GetLoadDistributed", args, Enumerable.Range(1, 12).ToArray())) == 0)
            {
                int n = ToInt(args[1]);
                var fNames = ToStrings(args[2]); var pats = ToStrings(args[3]); var csys = ToStrings(args[5]);
                var dirs = ToInts(args[6]); var rd1 = ToDoubles(args[7]); var rd2 = ToDoubles(args[8]);
                var v1 = ToDoubles(args[11]); var v2 = ToDoubles(args[12]);
                for (int i = 0; i < n; i++)
                {
                    if (!string.IsNullOrWhiteSpace(filterPattern) && !pats[i].Equals(filterPattern, StringComparison.OrdinalIgnoreCase)) continue;
                    fLoads.Add(new FrameDistributedLoadAssignment(fNames[i], pats[i], csys[i], dirs[i], rd1[i], rd2[i],
                        UnitConverter.LineLoadToKnPerM(v1[i], units), UnitConverter.LineLoadToKnPerM(v2[i], units)));
                }
            }
        }

        foreach (string ar in GetNameList("AreaObj").Take(250))
        {
            object?[] args = { ar, 0, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<int>(), Array.Empty<double>(), 0 };
            if (ToInt(_transport.Invoke("AreaObj", "GetLoadUniform", args, Enumerable.Range(1, 6).ToArray())) == 0)
            {
                int n = ToInt(args[1]);
                var aNames = ToStrings(args[2]); var pats = ToStrings(args[3]); var csys = ToStrings(args[4]);
                var dirs = ToInts(args[5]); var vals = ToDoubles(args[6]);
                for (int i = 0; i < n; i++)
                {
                    if (!string.IsNullOrWhiteSpace(filterPattern) && !pats[i].Equals(filterPattern, StringComparison.OrdinalIgnoreCase)) continue;
                    aLoads.Add(new AreaUniformLoadAssignment(aNames[i], pats[i], csys[i], dirs[i], UnitConverter.PressureToKpa(vals[i], units)));
                }
            }
        }

        return Task.FromResult<(IReadOnlyList<JointLoadAssignment>, IReadOnlyList<FrameDistributedLoadAssignment>, IReadOnlyList<AreaUniformLoadAssignment>)>((jLoads, fLoads, aLoads));
    }

    public Task<ModificationResult> RunAnalysisAsync(bool dryRun = false, string actor = "Application", CancellationToken ct = default)
    {
        var actions = new[] { "Execute Analyze.RunAnalysis() on all active analysis cases in the open saved ETABS model." };
        if (dryRun)
        {
            var e = _audit.Record(actor, "RunAnalysis", OperationMode.ModifiesModel, true, true, "dry_run=true", "Dry-run preview only.");
            return Task.FromResult(new ModificationResult(true, true, false, "RunAnalysis", "SI", "Dry-run: analysis not executed.", actions, e.EntryId));
        }

        int ret = ToInt(_transport.Invoke("Analyze", "RunAnalysis", Array.Empty<object?>()));
        bool ok = ret == 0;
        var entry = _audit.Record(actor, "RunAnalysis", OperationMode.ModifiesModel, false, ok, "dry_run=false",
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
        var list = new List<AnalysisCaseStatus>(n);
        for (int i = 0; i < n; i++)
        {
            int code = i < stats.Length ? stats[i] : 0;
            list.Add(new AnalysisCaseStatus(i < names.Length ? names[i] : "", code, AnalysisStatusNames.GetValueOrDefault(code, "Unknown")));
        }
        return Task.FromResult<IReadOnlyList<AnalysisCaseStatus>>(list);
    }

    public Task<IReadOnlyList<ModalModeResult>> GetModalResultsAsync(string modalCase = "MODAL", CancellationToken ct = default)
    {
        SelectOutputCaseOrCombo(modalCase);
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

        var list = new List<ModalModeResult>(n);
        for (int i = 0; i < n; i++)
        {
            double t = per[i];
            list.Add(new ModalModeResult(i + 1, t, t > 0 ? 1.0 / t : 0.0, ux[i], uy[i], uz[i], sux[i], suy[i], suz[i], rz[i], srz[i]));
        }
        return Task.FromResult<IReadOnlyList<ModalModeResult>>(list);
    }

    public Task<IReadOnlyList<JointDisplacementResult>> GetJointDisplacementsAsync(string name, string itemTypeElm = "Object", string? caseOrCombo = null, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(caseOrCombo)) SelectOutputCaseOrCombo(caseOrCombo);
        var units = GetPresentUnits();
        int it = ParseItemTypeElm(itemTypeElm);
        object?[] args = { name, it, 0, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>() };
        CheckRet(_transport.Invoke("Results", "JointDispl", args, Enumerable.Range(2, 12).ToArray()), "Results.JointDispl");
        int n = ToInt(args[2]);
        var obj = ToStrings(args[3]); var lc = ToStrings(args[5]); var st = ToStrings(args[6]); var sn = ToDoubles(args[7]);
        var u1 = ToDoubles(args[8]); var u2 = ToDoubles(args[9]); var u3 = ToDoubles(args[10]);
        var r1 = ToDoubles(args[11]); var r2 = ToDoubles(args[12]); var r3 = ToDoubles(args[13]);

        var list = new List<JointDisplacementResult>(n);
        for (int i = 0; i < n; i++)
        {
            list.Add(new JointDisplacementResult(obj[i], lc[i], st[i], sn[i],
                UnitConverter.LengthToMillimeters(u1[i], units),
                UnitConverter.LengthToMillimeters(u2[i], units),
                UnitConverter.LengthToMillimeters(u3[i], units),
                r1[i], r2[i], r3[i]));
        }
        return Task.FromResult<IReadOnlyList<JointDisplacementResult>>(list);
    }

    public Task<IReadOnlyList<StoryDriftResult>> GetStoryDriftsAsync(string? caseOrCombo = null, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(caseOrCombo)) SelectOutputCaseOrCombo(caseOrCombo);
        object?[] args = { 0, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<double>(), Array.Empty<string>(), Array.Empty<double>(), Array.Empty<string>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>() };
        CheckRet(_transport.Invoke("Results", "StoryDrifts", args, Enumerable.Range(0, 11).ToArray()), "Results.StoryDrifts");
        int n = ToInt(args[0]);
        var stories = ToStrings(args[1]); var cases = ToStrings(args[2]); var st = ToStrings(args[3]);
        var sn = ToDoubles(args[4]); var dirs = ToStrings(args[5]); var ratios = ToDoubles(args[6]); var labels = ToStrings(args[7]);

        var list = new List<StoryDriftResult>(n);
        for (int i = 0; i < n; i++)
            list.Add(new StoryDriftResult(stories[i], cases[i], dirs[i], st[i], sn[i], ratios[i], i < labels.Length ? labels[i] : ""));
        return Task.FromResult<IReadOnlyList<StoryDriftResult>>(list);
    }

    public Task<IReadOnlyList<JointReactionResult>> GetJointReactionsAsync(string name, string itemTypeElm = "Object", string? caseOrCombo = null, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(caseOrCombo)) SelectOutputCaseOrCombo(caseOrCombo);
        var units = GetPresentUnits();
        int it = ParseItemTypeElm(itemTypeElm);
        object?[] args = { name, it, 0, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>() };
        CheckRet(_transport.Invoke("Results", "JointReact", args, Enumerable.Range(2, 12).ToArray()), "Results.JointReact");
        int n = ToInt(args[2]);
        var obj = ToStrings(args[3]); var lc = ToStrings(args[5]);
        var f1 = ToDoubles(args[8]); var f2 = ToDoubles(args[9]); var f3 = ToDoubles(args[10]);
        var m1 = ToDoubles(args[11]); var m2 = ToDoubles(args[12]); var m3 = ToDoubles(args[13]);

        var list = new List<JointReactionResult>(n);
        for (int i = 0; i < n; i++)
        {
            list.Add(new JointReactionResult(obj[i], lc[i],
                UnitConverter.ForceToKn(f1[i], units), UnitConverter.ForceToKn(f2[i], units), UnitConverter.ForceToKn(f3[i], units),
                UnitConverter.MomentToKnM(m1[i], units), UnitConverter.MomentToKnM(m2[i], units), UnitConverter.MomentToKnM(m3[i], units)));
        }
        return Task.FromResult<IReadOnlyList<JointReactionResult>>(list);
    }

    public Task<IReadOnlyList<BaseReactionResult>> GetBaseReactionsAsync(string? caseOrCombo = null, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(caseOrCombo)) SelectOutputCaseOrCombo(caseOrCombo);
        var units = GetPresentUnits();
        object?[] args = { 0, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), 0.0, 0.0, 0.0 };
        CheckRet(_transport.Invoke("Results", "BaseReact", args, Enumerable.Range(0, 13).ToArray()), "Results.BaseReact");
        int n = ToInt(args[0]);
        var lc = ToStrings(args[1]); var st = ToStrings(args[2]); var sn = ToDoubles(args[3]);
        var fx = ToDoubles(args[4]); var fy = ToDoubles(args[5]); var fz = ToDoubles(args[6]);
        var mx = ToDoubles(args[7]); var my = ToDoubles(args[8]); var mz = ToDoubles(args[9]);

        var list = new List<BaseReactionResult>(n);
        for (int i = 0; i < n; i++)
        {
            list.Add(new BaseReactionResult(lc[i], st[i], sn[i],
                UnitConverter.ForceToKn(fx[i], units), UnitConverter.ForceToKn(fy[i], units), UnitConverter.ForceToKn(fz[i], units),
                UnitConverter.MomentToKnM(mx[i], units), UnitConverter.MomentToKnM(my[i], units), UnitConverter.MomentToKnM(mz[i], units)));
        }
        return Task.FromResult<IReadOnlyList<BaseReactionResult>>(list);
    }

    public Task<IReadOnlyList<FrameForceResult>> GetFrameForcesAsync(string name, string itemTypeElm = "Object", string? caseOrCombo = null, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(caseOrCombo)) SelectOutputCaseOrCombo(caseOrCombo);
        var units = GetPresentUnits();
        int it = ParseItemTypeElm(itemTypeElm);
        object?[] args = { name, it, 0, Array.Empty<string>(), Array.Empty<double>(), Array.Empty<string>(), Array.Empty<double>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>() };
        CheckRet(_transport.Invoke("Results", "FrameForce", args, Enumerable.Range(2, 14).ToArray()), "Results.FrameForce");
        int n = ToInt(args[2]);
        var obj = ToStrings(args[3]); var sta = ToDoubles(args[4]); var lc = ToStrings(args[7]);
        var p = ToDoubles(args[10]); var v2 = ToDoubles(args[11]); var v3 = ToDoubles(args[12]);
        var t = ToDoubles(args[13]); var m2 = ToDoubles(args[14]); var m3 = ToDoubles(args[15]);

        var list = new List<FrameForceResult>(n);
        for (int i = 0; i < n; i++)
        {
            list.Add(new FrameForceResult(obj[i], UnitConverter.LengthToMeters(sta[i], units), lc[i],
                UnitConverter.ForceToKn(p[i], units), UnitConverter.ForceToKn(v2[i], units), UnitConverter.ForceToKn(v3[i], units),
                UnitConverter.MomentToKnM(t[i], units), UnitConverter.MomentToKnM(m2[i], units), UnitConverter.MomentToKnM(m3[i], units)));
        }
        return Task.FromResult<IReadOnlyList<FrameForceResult>>(list);
    }

    public Task<IReadOnlyList<ShellForceResult>> GetShellForcesAsync(string name, string itemTypeElm = "Object", string? caseOrCombo = null, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(caseOrCombo)) SelectOutputCaseOrCombo(caseOrCombo);
        var units = GetPresentUnits();
        int it = ParseItemTypeElm(itemTypeElm);
        // Verified 26-arg signature: AreaForceShell(Name, ItemTypeElm, NumberResults, Obj, Elm, PointElm, LoadCase, StepType, StepNum, F11..FVM, M11..MAngle, V13..VAngle)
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

        // Moment per unit width = F*L / L = Force (kN·m/m = kN)
        var list = new List<ShellForceResult>(n);
        for (int i = 0; i < n; i++)
        {
            list.Add(new ShellForceResult(obj[i], elm[i], pt[i], lc[i],
                UnitConverter.LineLoadToKnPerM(f11[i], units), UnitConverter.LineLoadToKnPerM(f22[i], units), UnitConverter.LineLoadToKnPerM(f12[i], units),
                UnitConverter.ForceToKn(m11[i], units), UnitConverter.ForceToKn(m22[i], units), UnitConverter.ForceToKn(m12[i], units),
                UnitConverter.LineLoadToKnPerM(v13[i], units), UnitConverter.LineLoadToKnPerM(v23[i], units)));
        }
        return Task.FromResult<IReadOnlyList<ShellForceResult>>(list);
    }

    public Task<IReadOnlyList<ShellStressResult>> GetShellStressesAsync(string name, string itemTypeElm = "Object", string? caseOrCombo = null, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(caseOrCombo)) SelectOutputCaseOrCombo(caseOrCombo);
        var units = GetPresentUnits();
        int it = ParseItemTypeElm(itemTypeElm);
        // Verified 27-arg signature: AreaStressShell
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

        var list = new List<ShellStressResult>(n);
        for (int i = 0; i < n; i++)
        {
            list.Add(new ShellStressResult(obj[i], elm[i], pt[i], lc[i],
                UnitConverter.StressToMpa(s11t[i], units), UnitConverter.StressToMpa(s22t[i], units), UnitConverter.StressToMpa(s12t[i], units),
                UnitConverter.StressToMpa(s11b[i], units), UnitConverter.StressToMpa(s22b[i], units), UnitConverter.StressToMpa(s12b[i], units),
                UnitConverter.StressToMpa(s13[i], units), UnitConverter.StressToMpa(s23[i], units)));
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
        var actions = cmd.TargetNames.Select(n => $"{iface}.SetModifiers('{n}', [{string.Join(", ", cmd.Modifiers.Select(m => m.ToString("F2", CultureInfo.InvariantCulture)))}])").ToList();

        if (cmd.DryRun)
        {
            var e = _audit.Record(cmd.Actor, "ApplyStiffnessModifiers", OperationMode.ModifiesModel, true, true, $"{cmd.MemberKind} x{cmd.TargetNames.Count}", "Dry-run preview.");
            return Task.FromResult(new ModificationResult(true, true, false, "ApplyStiffnessModifiers", "dimensionless", $"Dry-run: would update {cmd.TargetNames.Count} {cmd.MemberKind}(s).", actions, e.EntryId));
        }

        EnsureModelUnlocked();
        int updated = 0, lastRet = 0;
        foreach (string target in cmd.TargetNames)
        {
            // Verified ETABSv1.dll signature: SetModifiers(Name, ref Value[], eItemType ItemType = Objects(0))
            lastRet = ToInt(_transport.Invoke(iface, "SetModifiers", new object?[] { target, (double[])cmd.Modifiers.Clone(), 0 }, new[] { 1 }));
            if (lastRet != 0) break;
            updated++;
        }
        bool ok = lastRet == 0 && updated == cmd.TargetNames.Count;
        var entry = _audit.Record(cmd.Actor, "ApplyStiffnessModifiers", OperationMode.ModifiesModel, false, ok,
            $"{cmd.MemberKind} x{cmd.TargetNames.Count}", ok ? $"Updated {updated} {cmd.MemberKind}(s)." : $"Stopped at {updated}/{cmd.TargetNames.Count} (ret={lastRet}).", lastRet);
        return Task.FromResult(new ModificationResult(ok, false, updated > 0, "ApplyStiffnessModifiers", "dimensionless", entry.ResultSummary, actions, entry.EntryId, lastRet));
    }

    private void EnsureModelUnlocked()
    {
        bool locked = Convert.ToBoolean(_transport.Invoke("", "GetModelIsLocked", Array.Empty<object?>()), CultureInfo.InvariantCulture);
        if (locked)
            throw new InvalidOperationException("ETABS model is LOCKED. Review analysis results and unlock manually in ETABS before modifying the model.");
    }

    private void SelectOutputCaseOrCombo(string caseOrCombo)
    {
        CheckRet(_transport.Invoke("Results.Setup", "DeselectAllCasesAndCombosForOutput", Array.Empty<object?>()), "Results.Setup.DeselectAll");
        int rc = ToInt(_transport.Invoke("Results.Setup", "SetCaseSelectedForOutput", new object?[] { caseOrCombo, true }));
        if (rc != 0)
        {
            int rCombo = ToInt(_transport.Invoke("Results.Setup", "SetComboSelectedForOutput", new object?[] { caseOrCombo, true }));
            if (rCombo != 0)
                throw new InvalidOperationException($"Could not select '{caseOrCombo}' for output (case ret={rc}, combo ret={rCombo}).");
        }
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
