using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;

namespace OptiStruct.Etabs.Transport;

/// <summary>
/// Low-level serialized COM transport contract. Enables 100% deterministic unit testing of
/// EtabsApiGateway without requiring a live ETABS process, while backing production runs with
/// either Windows COM automation or an in-process native CSI plugin cSapModel handle.
/// </summary>
public interface ICsiComTransport : IDisposable
{
    bool IsConnected { get; }
    string HostMode { get; }
    bool AttachToRunning(out string message);
    bool ConnectOrLaunch(bool attachToExisting, string? preferredVersion, string? programPath, out string message);
    void AttachInProcessSapModel(object sapModel, string hostMode = "NativeCsiPlugin");
    void Detach();
    object? Invoke(string interfacePath, string methodName, object?[] args, int[]? byRefIndices = null);
    bool HasMethod(string interfacePath, string methodName);
    IReadOnlyList<(int MajorVersion, string ExecutablePath)> DiscoverInstalledVersions();
}

/// <summary>
/// Thread-safe Windows COM transport for CSI ETABS 22.7 / 23 / 24.
/// - Serializes ALL COM calls through a dedicated lock to prevent concurrent STA corruption.
/// - NEVER calls ApplicationExit on Detach() or Dispose().
/// - Supports attaching to running ETABS, targeted launch, or binding an in-process plugin cSapModel.
/// </summary>
public sealed class WindowsEtabsComTransport : ICsiComTransport
{
    private const string ObjectProgId = "CSI.ETABS.API.ETABSObject";
    private static readonly string[] HelperProgIds = { "ETABSv1.Helper", "CSI.ETABS.API.Helper" };
    private static readonly int[] KnownVersions = { 24, 23, 22, 21, 20 };
    private static readonly Regex SafeSegment = new("^[A-Za-z][A-Za-z0-9_]*$", RegexOptions.Compiled);

    private readonly object _sync = new();
    private object? _etabsObject;
    private object? _sapModel;
    private Type? _sapModelContract;
    private bool _ownsComHandle;
    private string _hostMode = "Disconnected";

    public bool IsConnected { get { lock (_sync) return _sapModel is not null; } }
    public string HostMode { get { lock (_sync) return _hostMode; } }

    [SupportedOSPlatform("windows")]
    [DllImport("ole32.dll", CharSet = CharSet.Unicode)]
    private static extern int CLSIDFromProgID(string lpszProgID, out Guid pclsid);

    [SupportedOSPlatform("windows")]
    [DllImport("oleaut32.dll")]
    private static extern int GetActiveObject(ref Guid rclsid, IntPtr pvReserved, [MarshalAs(UnmanagedType.IUnknown)] out object ppunk);

    public IReadOnlyList<(int MajorVersion, string ExecutablePath)> DiscoverInstalledVersions()
    {
        var found = new List<(int, string)>();
        if (!OperatingSystem.IsWindows()) return found;
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string root = string.IsNullOrWhiteSpace(pf)
            ? @"C:\Program Files\Computers and Structures"
            : Path.Combine(pf, "Computers and Structures");

        foreach (int v in KnownVersions)
        {
            string exe = Path.Combine(root, $"ETABS {v}", "ETABS.exe");
            if (File.Exists(exe)) found.Add((v, exe));
        }
        return found;
    }

    public void AttachInProcessSapModel(object sapModel, string hostMode = "NativeCsiPlugin")
        => AttachInProcessSapModel(sapModel, null, hostMode);

    // Native CSI entry passes its exact imported interface type. The vendor runtime class may
    // implement all members explicitly and therefore cannot be used for late-bound reflection.
    public void AttachInProcessSapModel(object sapModel, Type? contract, string hostMode = "NativeCsiPlugin")
    {
        ArgumentNullException.ThrowIfNull(sapModel);
        if (contract is not null && (!contract.IsInterface || !contract.IsInstanceOfType(sapModel)))
            throw new ArgumentException("Supplied CSI model does not implement the requested interface contract.", nameof(contract));
        lock (_sync)
        {
            DetachInternal();
            _sapModel = sapModel;
            _sapModelContract = contract;
            _ownsComHandle = false; // Host ETABS owns the SapModel lifetime!
            _hostMode = hostMode;
        }
    }

    public bool AttachToRunning(out string message)
    {
        lock (_sync)
        {
            if (_sapModel is not null)
            {
                message = $"Already connected ({_hostMode}).";
                return true;
            }
            if (!OperatingSystem.IsWindows())
            {
                message = "CSI ETABS COM automation requires Windows x64.";
                return false;
            }

            try
            {
                if (CLSIDFromProgID(ObjectProgId, out Guid clsid) == 0 &&
                    GetActiveObject(ref clsid, IntPtr.Zero, out object obj) == 0 && obj is not null)
                {
                    return BindComObject(obj, "AttachedViaROT", out message);
                }
            }
            catch { /* Fall through to Helper */ }

            try
            {
                foreach (string progId in HelperProgIds)
                {
                    Type? helperType = Type.GetTypeFromProgID(progId);
                    if (helperType is null) continue;
                    object? helper = Activator.CreateInstance(helperType);
                    if (helper is null) continue;
                    try
                    {
                        object? obj = helperType.InvokeMember("GetObject", BindingFlags.InvokeMethod, null, helper, new object[] { ObjectProgId });
                        if (obj is not null)
                            return BindComObject(obj, "AttachedViaHelper", out message);
                    }
                    finally
                    {
                        if (Marshal.IsComObject(helper)) Marshal.ReleaseComObject(helper);
                    }
                }
            }
            catch { }

            message = "No running CSI ETABS (v22/v23/v24) instance found. Start ETABS or request launch_if_needed=true.";
            return false;
        }
    }

    public bool ConnectOrLaunch(bool attachToExisting, string? preferredVersion, string? programPath, out string message)
    {
        lock (_sync)
        {
            if (attachToExisting && AttachToRunning(out message))
                return true;

            if (!OperatingSystem.IsWindows())
            {
                message = "CSI ETABS COM automation requires Windows x64.";
                return false;
            }

            string? exe = ResolveExe(preferredVersion, programPath);
            if (string.IsNullOrWhiteSpace(exe))
            {
                var inst = DiscoverInstalledVersions();
                string avail = inst.Count > 0 ? string.Join(", ", inst.Select(x => $"v{x.MajorVersion}")) : "none";
                message = $"Requested ETABS executable not found (requested={preferredVersion ?? programPath ?? "latest"}, installed={avail}).";
                return false;
            }

            try
            {
                Type? helperType = HelperProgIds.Select(Type.GetTypeFromProgID).FirstOrDefault(t => t is not null);
                if (helperType is null)
                {
                    message = "ETABSv1.Helper COM ProgID is not registered. Launch ETABS once to register COM.";
                    return false;
                }
                object helper = Activator.CreateInstance(helperType)!;
                object? obj;
                try
                {
                    obj = helperType.InvokeMember("CreateObject", BindingFlags.InvokeMethod, null, helper, new object[] { exe });
                }
                finally
                {
                    if (Marshal.IsComObject(helper)) Marshal.ReleaseComObject(helper);
                }

                if (obj is null)
                {
                    message = $"ETABSv1.Helper.CreateObject('{exe}') returned null.";
                    return false;
                }

                int ret = Convert.ToInt32(obj.GetType().InvokeMember("ApplicationStart", BindingFlags.InvokeMethod, null, obj, null), CultureInfo.InvariantCulture);
                if (ret != 0)
                {
                    if (Marshal.IsComObject(obj)) Marshal.ReleaseComObject(obj);
                    message = $"ETABS ApplicationStart() failed with code {ret}.";
                    return false;
                }

                return BindComObject(obj, $"Launched ({Path.GetFileName(Path.GetDirectoryName(exe))})", out message);
            }
            catch (Exception ex)
            {
                DetachInternal();
                message = $"Failed to launch ETABS from '{exe}': {ex.Message}";
                return false;
            }
        }
    }

    private string? ResolveExe(string? preferredVersion, string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath) && File.Exists(explicitPath))
            return Path.GetFullPath(explicitPath);

        var installed = DiscoverInstalledVersions();
        if (!string.IsNullOrWhiteSpace(preferredVersion))
        {
            string digits = preferredVersion.Trim().TrimStart('v', 'V').Split('.')[0];
            if (int.TryParse(digits, out int ver))
                return installed.FirstOrDefault(x => x.MajorVersion == ver).ExecutablePath;
        }
        return installed.FirstOrDefault().ExecutablePath;
    }

    private bool BindComObject(object etabsObj, string mode, out string message)
    {
        try
        {
            object? sm = etabsObj.GetType().InvokeMember("SapModel", BindingFlags.GetProperty, null, etabsObj, null);
            if (sm is null)
            {
                if (OperatingSystem.IsWindows() && Marshal.IsComObject(etabsObj)) Marshal.ReleaseComObject(etabsObj);
                message = "Attached ETABS COM object had null SapModel.";
                return false;
            }
            _etabsObject = etabsObj;
            _sapModel = sm;
            _ownsComHandle = true;
            _hostMode = mode;
            message = $"Connected to ETABS ({mode}).";
            return true;
        }
        catch (Exception ex)
        {
            DetachInternal();
            message = $"Failed to bind SapModel: {ex.Message}";
            return false;
        }
    }

    public object? Invoke(string interfacePath, string methodName, object?[] args, int[]? byRefIndices = null)
    {
        if (string.IsNullOrWhiteSpace(methodName) || !SafeSegment.IsMatch(methodName))
            throw new ArgumentException($"Invalid ETABS API method identifier '{methodName}'.");

        lock (_sync)
        {
            if (_sapModel is null)
                throw new InvalidOperationException("Not connected to ETABS. Connect first.");

            var (target, contract) = ResolveTarget(interfacePath);
            if (contract is not null)
                return InvokeTyped(contract, target, methodName, args);
            if (byRefIndices is { Length: > 0 } && args.Length > 0)
            {
                var mods = new ParameterModifier(args.Length);
                foreach (int i in byRefIndices)
                    if (i >= 0 && i < args.Length) mods[i] = true;
                return target.GetType().InvokeMember(methodName, BindingFlags.InvokeMethod, null, target, args, new[] { mods }, null, null);
            }

            return target.GetType().InvokeMember(methodName, BindingFlags.InvokeMethod, null, target, args.Length == 0 ? null : args);
        }
    }

    private (object Target, Type? Contract) ResolveTarget(string interfacePath)
    {
        object target = _sapModel ?? throw new InvalidOperationException("Not connected to ETABS.");
        Type? contract = _sapModelContract;
        if (!string.IsNullOrWhiteSpace(interfacePath))
        {
            foreach (string seg in interfacePath.Split('.'))
            {
                if (!SafeSegment.IsMatch(seg))
                    throw new ArgumentException($"Invalid ETABS interface segment '{seg}'.");
                if (contract is null)
                    target = target.GetType().InvokeMember(seg, BindingFlags.GetProperty, null, target, null)
                        ?? throw new InvalidOperationException($"SapModel.{seg} returned null.");
                else
                {
                    var property = contract.GetProperty(seg, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase)
                        ?? throw new MissingMemberException(contract.FullName, seg);
                    target = property.GetValue(target) ?? throw new InvalidOperationException($"SapModel.{seg} returned null.");
                    contract = property.PropertyType;
                    if (!contract.IsInterface || !contract.IsInstanceOfType(target))
                        throw new InvalidOperationException($"SapModel.{seg} returned an incompatible typed interface.");
                }
            }
        }
        return (target, contract);
    }

    private static object? InvokeTyped(Type contract, object target, string methodName, object?[] args)
    {
        var named = contract.GetMethods().Where(m => m.Name.Equals(methodName, StringComparison.OrdinalIgnoreCase)).ToArray();
        var matches = named.Where(m => m.GetParameters().Length == args.Length).ToArray();
        if (matches.Length == 0)
            matches = named.Where(m => m.GetParameters().Length > args.Length && m.GetParameters().Skip(args.Length)
                .All(p => p.IsOptional && p.HasDefaultValue && !p.ParameterType.IsByRef)).ToArray();
        if (matches.Length == 0) throw new MissingMethodException(contract.FullName, methodName);
        if (matches.Length != 1) throw new AmbiguousMatchException($"{contract.Name}.{methodName} has multiple signatures for {args.Length} parameters.");
        var method = matches[0];
        var parameters = method.GetParameters();
        var values = new object?[parameters.Length];
        Array.Copy(args, values, args.Length);
        for (int i = args.Length; i < values.Length; i++) values[i] = parameters[i].DefaultValue;
        for (int i = 0; i < values.Length; i++)
        {
            var type = parameters[i].ParameterType;
            if (type.IsByRef) type = type.GetElementType()!;
            if (type.IsEnum && values[i] is object number && !type.IsInstanceOfType(number))
                values[i] = Enum.ToObject(type, number);
        }
        // Never fall back or retry a call once issued (particularly for modifying methods).
        object? result;
        try { result = method.Invoke(target, values); }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            throw;
        }
        for (int i = 0; i < args.Length; i++)
            if (parameters[i].ParameterType.IsByRef) args[i] = values[i];
        return result;
    }

    public bool HasMethod(string interfacePath, string methodName)
    {
        if (string.IsNullOrWhiteSpace(methodName) || !SafeSegment.IsMatch(methodName)) return false;
        lock (_sync)
        {
            if (_sapModel is null) return false;
            try
            {
                var (target, contract) = ResolveTarget(interfacePath);
                if (contract is not null)
                    return contract.GetMethods().Any(m => m.Name.Equals(methodName, StringComparison.OrdinalIgnoreCase));
                if (target.GetType().GetMethod(methodName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase) is not null)
                    return true;
                if (OperatingSystem.IsWindows() && Marshal.IsComObject(target))
                {
                    IntPtr pDisp = Marshal.GetIDispatchForObject(target);
                    try { return TryGetDispId(pDisp, methodName); }
                    finally { Marshal.Release(pDisp); }
                }
                return false;
            }
            catch { return false; }
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool TryGetDispId(IntPtr pDisp, string methodName)
    {
        IntPtr vtable = Marshal.ReadIntPtr(pDisp);
        IntPtr fnPtr = Marshal.ReadIntPtr(vtable, 5 * IntPtr.Size);
        var getIds = Marshal.GetDelegateForFunctionPointer<GetIdsOfNamesDelegate>(fnPtr);
        Guid iidNull = Guid.Empty;
        string[] names = { methodName };
        int[] dispIds = { -1 };
        return getIds(pDisp, ref iidNull, names, 1, 0x0409, dispIds) == 0 && dispIds[0] != -1;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetIdsOfNamesDelegate(
        IntPtr pDisp,
        ref Guid riid,
        [MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr)] string[] rgszNames,
        uint cNames,
        uint lcid,
        [Out, MarshalAs(UnmanagedType.LPArray)] int[] rgDispId);

    public void Detach()
    {
        lock (_sync) DetachInternal();
    }

    private void DetachInternal()
    {
        if (OperatingSystem.IsWindows() && _ownsComHandle)
        {
            if (_sapModel is not null && Marshal.IsComObject(_sapModel))
                Marshal.ReleaseComObject(_sapModel);
            if (_etabsObject is not null && Marshal.IsComObject(_etabsObject))
                Marshal.ReleaseComObject(_etabsObject);
        }
        _sapModel = null;
        _sapModelContract = null;
        _etabsObject = null;
        _ownsComHandle = false;
        _hostMode = "Disconnected";
    }

    public void Dispose() => Detach();
}
