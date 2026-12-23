using System.Globalization;
using System.Text.RegularExpressions;
using EtabsMcp.Server;
using OptiStruct.Etabs.Transport;

namespace OptiStruct.MCP;

/// <summary>
/// Adapts the single shared, lock-serialized ICsiComTransport instance to the legacy IEtabsAdapter contract
/// so OptiStruct MCP tools and legacy etabs_* tools share ONE COM handle, ONE connection state, and ONE lock.
/// </summary>
public sealed class SharedTransportEtabsAdapter : IEtabsAdapter
{
    private readonly ICsiComTransport _transport;
    private readonly bool _disposeTransport;

    public SharedTransportEtabsAdapter(ICsiComTransport transport, bool disposeTransport = false)
    {
        _transport = transport;
        _disposeTransport = disposeTransport;
    }

    public bool IsConnected => _transport.IsConnected;
    public bool AttachToRunning(out string message) => _transport.AttachToRunning(out message);
    public bool ConnectOrLaunch(bool attachToExisting, string? preferredVersion, string? programPath, out string message) =>
        _transport.ConnectOrLaunch(attachToExisting, preferredVersion, programPath, out message);
    public void Detach() => _transport.Detach();

    public void Dispose()
    {
        if (_disposeTransport) _transport.Dispose();
    }

    public IReadOnlyList<InstalledEtabsInfo> DiscoverInstalledVersions() =>
        _transport.DiscoverInstalledVersions().Select(v => new InstalledEtabsInfo(v.MajorVersion, v.ExecutablePath)).ToList();

    public EtabsStatus GetStatus()
    {
        var installed = DiscoverInstalledVersions();
        if (!_transport.IsConnected)
            return new EtabsStatus(false, "(not connected)", null, null, null, _transport.HostMode, null, installed, "Not connected to ETABS.");
        try
        {
            string ver = "";
            int? major = null;
            object?[] vArgs = { "", 0.0 };
            if (Convert.ToInt32(_transport.Invoke("", "GetVersion", vArgs, new[] { 0, 1 }), CultureInfo.InvariantCulture) == 0)
            {
                ver = Convert.ToString(vArgs[0]) ?? "";
                double num = Convert.ToDouble(vArgs[1], CultureInfo.InvariantCulture);
                int maj = (int)Math.Floor(num);
                if (maj <= 0)
                {
                    var m = Regex.Match(ver, @"\b(\d{2})\.");
                    if (m.Success) maj = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                }
                if (maj > 0) major = maj;
            }
            string file = Convert.ToString(_transport.Invoke("", "GetModelFilename", new object?[] { true })) ?? "(unsaved)";
            if (EtabsSavedModelPath.IsWorkingAlias(file))
            {
                string? basename = Convert.ToString(_transport.Invoke("", "GetModelFilename", new object?[] { false }));
                string? directory = Convert.ToString(_transport.Invoke("", "GetModelFilepath", Array.Empty<object?>()));
                file = EtabsSavedModelPath.Corroborate(file, basename, directory);
            }
            bool locked = Convert.ToBoolean(_transport.Invoke("", "GetModelIsLocked", Array.Empty<object?>()), CultureInfo.InvariantCulture);
            int uCode = Convert.ToInt32(_transport.Invoke("", "GetPresentUnits", Array.Empty<object?>()), CultureInfo.InvariantCulture);
            string units = EtabsConstants.UnitsReverse.GetValueOrDefault(uCode, $"Unknown({uCode})");
            return new EtabsStatus(true, string.IsNullOrWhiteSpace(file) ? "(unsaved)" : file, locked, ver, major, _transport.HostMode, units, installed);
        }
        catch (Exception ex)
        {
            return new EtabsStatus(true, "(unable to query)", null, null, null, _transport.HostMode, null, installed, ex.Message);
        }
    }

    public IReadOnlyList<string> GetStoryNames()
    {
        object?[] args = { 0.0, 0, Array.Empty<string>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<bool>(), Array.Empty<string>(), Array.Empty<bool>(), Array.Empty<double>(), Array.Empty<int>() };
        if (Convert.ToInt32(_transport.Invoke("Story", "GetStories_2", args, Enumerable.Range(0, 10).ToArray()), CultureInfo.InvariantCulture) == 0 &&
            args[2] is string[] names && names.Length > 0)
            return names;

        object?[] fb = { 0, Array.Empty<string>() };
        int ret = Convert.ToInt32(_transport.Invoke("Story", "GetNameList", fb, new[] { 0, 1 }), CultureInfo.InvariantCulture);
        if (ret != 0) throw new InvalidOperationException($"Story.GetNameList failed with code {ret}.");
        return ComEtabsAdapter.ToStringArray(fb[1]);
    }

    public IReadOnlyList<string> GetFrameNames(string? groupName = null) => GetNamedObjects(groupName, "FrameObj", 2);
    public IReadOnlyList<string> GetAreaNames(string? groupName = null) => GetNamedObjects(groupName, "AreaObj", 5);

    private IReadOnlyList<string> GetNamedObjects(string? groupName, string iface, int expectedType)
    {
        if (!string.IsNullOrWhiteSpace(groupName))
        {
            object?[] gArgs = { groupName, 0, Array.Empty<int>(), Array.Empty<string>() };
            int gRet = Convert.ToInt32(_transport.Invoke("GroupDef", "GetAssignments", gArgs, new[] { 1, 2, 3 }), CultureInfo.InvariantCulture);
            if (gRet != 0) throw new InvalidOperationException($"GroupDef.GetAssignments({groupName}) failed with code {gRet}.");
            int cnt = Convert.ToInt32(gArgs[1], CultureInfo.InvariantCulture);
            var types = ComEtabsAdapter.ToIntArray(gArgs[2]);
            var names = ComEtabsAdapter.ToStringArray(gArgs[3]);
            var list = new List<string>();
            for (int i = 0; i < Math.Min(cnt, Math.Min(types.Length, names.Length)); i++)
                if (types[i] == expectedType) list.Add(names[i]);
            return list;
        }
        object?[] args = { 0, Array.Empty<string>() };
        int ret = Convert.ToInt32(_transport.Invoke(iface, "GetNameList", args, new[] { 0, 1 }), CultureInfo.InvariantCulture);
        if (ret != 0) throw new InvalidOperationException($"{iface}.GetNameList failed with code {ret}.");
        return ComEtabsAdapter.ToStringArray(args[1]);
    }

    public int SetFrameModifiers(string name, double[] modifiers8)
    {
        if (modifiers8.Length != 8) throw new ArgumentException($"FrameObj.SetModifiers requires 8 elements, got {modifiers8.Length}.");
        return Convert.ToInt32(_transport.Invoke("FrameObj", "SetModifiers", new object?[] { name, modifiers8, 0 }, new[] { 1 }), CultureInfo.InvariantCulture);
    }

    public int SetAreaModifiers(string name, double[] modifiers10)
    {
        if (modifiers10.Length != 10) throw new ArgumentException($"AreaObj.SetModifiers requires 10 elements, got {modifiers10.Length}.");
        return Convert.ToInt32(_transport.Invoke("AreaObj", "SetModifiers", new object?[] { name, modifiers10, 0 }, new[] { 1 }), CultureInfo.InvariantCulture);
    }

    public IReadOnlyList<string> GetLoadCaseNames() => ReadOutputNameList("LoadCases");
    public IReadOnlyList<string> GetLoadComboNames() => ReadOutputNameList("RespCombo");

    private IReadOnlyList<string> ReadOutputNameList(string iface)
    {
        object?[] args={0,Array.Empty<string>()};
        var rc=_transport.Invoke(iface,"GetNameList",args,[0,1]);
        return ComEtabsAdapter.ValidateOutputNameList(rc,args,iface);
    }

    public (bool Selected, int ReturnCode) GetCaseSelectedForOutput(string name)
    {
        object?[] args = { name, false };
        int ret = Convert.ToInt32(_transport.Invoke("Results.Setup", "GetCaseSelectedForOutput", args, new[] { 1 }), CultureInfo.InvariantCulture);
        return (Convert.ToBoolean(args[1], CultureInfo.InvariantCulture), ret);
    }

    public (bool Selected, int ReturnCode) GetComboSelectedForOutput(string name)
    {
        object?[] args = { name, false };
        int ret = Convert.ToInt32(_transport.Invoke("Results.Setup", "GetComboSelectedForOutput", args, new[] { 1 }), CultureInfo.InvariantCulture);
        return (Convert.ToBoolean(args[1], CultureInfo.InvariantCulture), ret);
    }

    public int SetCaseSelectedForOutput(string name, bool selected) =>
        Convert.ToInt32(_transport.Invoke("Results.Setup", "SetCaseSelectedForOutput", new object?[] { name, selected }), CultureInfo.InvariantCulture);

    public int SetComboSelectedForOutput(string name, bool selected) =>
        Convert.ToInt32(_transport.Invoke("Results.Setup", "SetComboSelectedForOutput", new object?[] { name, selected }), CultureInfo.InvariantCulture);

    public StoryDriftTableResult GetStoryDrifts()
    {
        object?[] args =
        {
            0, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<double>(),
            Array.Empty<string>(), Array.Empty<double>(), Array.Empty<string>(),
            Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>()
        };
        int ret = Convert.ToInt32(_transport.Invoke("Results", "StoryDrifts", args, Enumerable.Range(0, 11).ToArray()), CultureInfo.InvariantCulture);
        int n = Convert.ToInt32(args[0], CultureInfo.InvariantCulture);
        var stories = ComEtabsAdapter.ToStringArray(args[1]);
        var cases = ComEtabsAdapter.ToStringArray(args[2]);
        var stepTypes = ComEtabsAdapter.ToStringArray(args[3]);
        var stepNums = ComEtabsAdapter.ToDoubleArray(args[4]);
        var dirs = ComEtabsAdapter.ToStringArray(args[5]);
        var ratios = ComEtabsAdapter.ToDoubleArray(args[6]);
        var labels = ComEtabsAdapter.ToStringArray(args[7]);
        var xs = ComEtabsAdapter.ToDoubleArray(args[8]);
        var ys = ComEtabsAdapter.ToDoubleArray(args[9]);
        var zs = ComEtabsAdapter.ToDoubleArray(args[10]);

        int minLen = new[] { stories.Length, cases.Length, stepTypes.Length, stepNums.Length, dirs.Length, ratios.Length }.Min();
        var rows = new List<StoryDriftRow>(minLen);
        for (int i = 0; i < minLen; i++)
        {
            rows.Add(new StoryDriftRow(stories[i], cases[i], stepTypes[i], stepNums[i], dirs[i], ratios[i],
                i < labels.Length ? labels[i] : "", i < xs.Length ? xs[i] : 0, i < ys.Length ? ys[i] : 0, i < zs.Length ? zs[i] : 0));
        }
        return new StoryDriftTableResult(ret, n, rows);
    }

    public object? InvokeCom(string interfacePath, string methodName, object?[] args, int[]? byRefIndices = null) =>
        _transport.Invoke(interfacePath, methodName, args, byRefIndices);

    public bool HasComMethod(string interfacePath, string methodName) =>
        _transport.HasMethod(interfacePath, methodName);

    public object? InvokeRawApi(string interfacePath, string methodName, object?[] arguments)
    {
        ComEtabsAdapter.ValidateRawApiTarget(interfacePath, methodName);
        return _transport.Invoke(interfacePath, methodName, arguments);
    }
}
