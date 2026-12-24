using Microsoft.Win32;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;

namespace EtabsMcp.Server;

public sealed record CsiProductSpec(
    string ProductName,
    string ObjectProgId,
    string[] HelperProgIds,
    string FolderPrefix,
    string ExecutableName,
    int[] KnownMajorVersions)
{
    public static readonly CsiProductSpec Etabs = new(
        ProductName: "ETABS",
        ObjectProgId: "CSI.ETABS.API.ETABSObject",
        HelperProgIds: new[] { "ETABSv1.Helper", "CSI.ETABS.API.Helper" },
        FolderPrefix: "ETABS",
        ExecutableName: "ETABS.exe",
        KnownMajorVersions: new[] { 24, 23, 22, 21, 20, 19 });

    /// <summary>
    /// Verified against local CSI SAFE 22 installation (SAFEv1.dll + HKCR):
    /// Running COM object ProgID is CSI.SAFE.API.ETABSObject and helper ProgID is SAFEv1.Helper.
    /// </summary>
    public static readonly CsiProductSpec Safe = new(
        ProductName: "SAFE",
        ObjectProgId: "CSI.SAFE.API.ETABSObject",
        HelperProgIds: new[] { "SAFEv1.Helper", "CSI.SAFE.API.Helper" },
        FolderPrefix: "SAFE",
        ExecutableName: "SAFE.exe",
        KnownMajorVersions: new[] { 24, 23, 22, 21, 20 });
}

/// <summary>
/// Safe late-bound Windows COM adapter for CSI ETABS (v22/v23/v24) and CSI SAFE (v20–v24).
/// - Attaches to any running instance via OLE GetActiveObject or verified CSI Helper ProgIDs.
/// - Supports targeted version launch ONLY when explicitly requested, never on boot.
/// - NEVER calls ApplicationExit on Detach() or Dispose(), protecting user-owned sessions.
/// - Enforces strict identifier validation and blocks lifecycle methods in InvokeRawApi.
/// </summary>
public sealed class ComEtabsAdapter : IEtabsAdapter
{
    public const string ProgId = "CSI.ETABS.API.ETABSObject";
    public const string HelperProgId = "ETABSv1.Helper";
    public const string SafeProgId = "CSI.SAFE.API.ETABSObject";
    public const string SafeHelperProgId = "SAFEv1.Helper";

    private static readonly Regex SafeIdent = new("^[A-Za-z][A-Za-z0-9_]*$", RegexOptions.Compiled);
    private static readonly HashSet<string> BlockedMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        "ApplicationExit", "ApplicationStart", "Hide", "Unhide"
    };

    private readonly CsiProductSpec _product;
    private readonly SafeSessionTarget? _safeTarget;
    private SafeProcessIdentity? _boundSafeProcess;
    private readonly object _comSync = new();
    private object? _etabsObject;
    private object? _sapModel;
    private Type? _sapModelInterface;
    private string _connectionMode = "Disconnected";
    private string? _detectedVersion;
    private int? _detectedMajorVersion;

    public ComEtabsAdapter(CsiProductSpec? product = null, SafeSessionTarget? safeTarget = null) { _product = product ?? CsiProductSpec.Etabs; _safeTarget = safeTarget; }

    public static ComEtabsAdapter CreateSafe(SafeSessionTarget? target = null) => new(CsiProductSpec.Safe, target);

    public CsiProductSpec Product => _product;
    public bool IsConnected { get { lock (_comSync) return _sapModel is not null; } }

    [SupportedOSPlatform("windows")]
    [DllImport("ole32.dll", CharSet = CharSet.Unicode)]
    private static extern int CLSIDFromProgID(string lpszProgID, out Guid pclsid);

    [SupportedOSPlatform("windows")]
    [DllImport("oleaut32.dll")]
    private static extern int GetActiveObject(ref Guid rclsid, IntPtr pvReserved, [MarshalAs(UnmanagedType.IUnknown)] out object ppunk);

    public IReadOnlyList<InstalledEtabsInfo> DiscoverInstalledVersions()
    {
        var list = new List<InstalledEtabsInfo>();
        if (!OperatingSystem.IsWindows()) return list;

        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string[] roots = string.IsNullOrWhiteSpace(pf)
            ? new[] { @"C:\Program Files\Computers and Structures" }
            : new[] { Path.Combine(pf, "Computers and Structures") };

        foreach (int ver in _product.KnownMajorVersions)
        {
            foreach (string root in roots)
            {
                string exe = Path.Combine(root, $"{_product.FolderPrefix} {ver}", _product.ExecutableName);
                if (File.Exists(exe))
                {
                    list.Add(new InstalledEtabsInfo(ver, exe));
                    break;
                }
            }
        }
        return list;
    }

    [SupportedOSPlatform("windows")]
    private (Type? Type, string? ProgId) ResolveHelperType()
    {
        foreach (string candidate in _product.HelperProgIds)
        {
            Type? t = Type.GetTypeFromProgID(candidate);
            if (t is not null) return (t, candidate);
        }
        return (null, null);
    }

    public bool AttachToRunning(out string message)
    {
        lock (_comSync)
        {
            if (_sapModel is not null)
            {
                try { ValidateSafeTarget(); } catch(Exception ex) { Detach(); message=ex.Message; return false; }
                message = $"Already connected to {_product.ProductName} ({_detectedVersion ?? "active session"}).";
                return true;
            }
            if (!OperatingSystem.IsWindows())
            {
                message = $"{_product.ProductName} COM automation is only available on Windows.";
                return false;
            }

            if (_product == CsiProductSpec.Safe) return AttachVerifiedSafeProcess(out message);
            string? bindingFailure = null;
            // Strategy 1: Direct OLE GetActiveObject on verified CSI running object ProgID
            try
            {
                int hrClsid = CLSIDFromProgID(_product.ObjectProgId, out Guid clsid);
                if (hrClsid == 0)
                {
                    int hrObj = GetActiveObject(ref clsid, IntPtr.Zero, out object obj);
                    if (hrObj == 0 && obj is not null)
                    {
                        if (BindEtabsObject(obj, "AttachedToExisting", out message)) return true;
                        bindingFailure = message;
                    }
                }
            }
            catch
            {
                // Fall through to CSI Helper
            }

            // Strategy 2: Verified CSI Helper.GetObject(ObjectProgId)
            try
            {
                var (helperType, _) = ResolveHelperType();
                if (helperType is not null)
                {
                    object? helper = Activator.CreateInstance(helperType);
                    if (helper is not null)
                    {
                        try
                        {
                            object? obj = helperType.InvokeMember("GetObject", BindingFlags.InvokeMethod, null, helper, new object[] { _product.ObjectProgId });
                            if (obj is not null)
                            {
                                if (BindEtabsObject(obj, "AttachedViaHelper", out message)) return true;
                                bindingFailure = bindingFailure is null ? message : $"{bindingFailure}; {message}";
                            }
                        }
                        finally
                        {
                            if (Marshal.IsComObject(helper)) Marshal.ReleaseComObject(helper);
                        }
                    }
                }
            }
            catch
            {
                // No active instance found
            }

            if (bindingFailure is not null)
            {
                message = bindingFailure;
                return false;
            }
            string verList = string.Join("/", _product.KnownMajorVersions.Take(3).Select(v => $"v{v}"));
            message = $"No running {_product.ProductName} ({verList}) instance found. Start {_product.ProductName} or call connect with launch_if_needed=true.";
            return false;
        }
    }

    [SupportedOSPlatform("windows")]
    private bool AttachVerifiedSafeProcess(out string message)
    {
        try
        {
            int pid = _safeTarget?.ProcessId ?? SafeProcessIdentity.UniquePid(SafeProcessIdentity.VisiblePids());
            var witness = SafeProcessIdentity.Read(pid);
            if (!DiscoverInstalledVersions().Any(v => string.Equals(v.ExecutablePath,witness.Exe,StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("SAFE executable does not match an installed CSI product path.");
            if (_safeTarget is not null)
            {
                if (witness.StartUtcTicks != _safeTarget.StartUtcTicks ||
                    !string.Equals(Path.GetFileName(Path.GetDirectoryName(witness.Exe)), "SAFE 22",StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Exact SAFE22 PID or process-start identity mismatch.");
                _safeTarget.VerifyFile();
            }
            // Use the installed assembly already selected by the verified process.
            // Activating the COM ProgID from a framework-dependent .NET 10 app may fail to start its runtime.
            var api=Assembly.LoadFrom(Path.Combine(Path.GetDirectoryName(witness.Exe)!,"SAFEv1.dll"));
            var helperType=api.GetType("SAFEv1.Helper",throwOnError:true)!;
            var helper = Activator.CreateInstance(helperType) ?? throw new InvalidOperationException("SAFE Helper unavailable.");
            object? obj;
            try
            {
                // Installed publisher SAFEv1.cHelper.GetObjectProcess(string,int), never GetObject/ROT fallback.
                var contract=api.GetType("SAFEv1.cHelper",throwOnError:true)!;
                var method=contract.GetMethod("GetObjectProcess",new[]{typeof(string),typeof(int)})
                    ?? throw new MissingMethodException("SAFEv1.cHelper","GetObjectProcess");
                obj=method.Invoke(helper,new object[]{_product.ObjectProgId,pid});
            }
            finally { if(Marshal.IsComObject(helper))Marshal.ReleaseComObject(helper); }
            if(obj is null)throw new InvalidOperationException("SAFE PID-specific helper returned no object.");
            if(!BindEtabsObject(obj,$"AttachedToExistingPid:{pid}",out message))return false;
            _boundSafeProcess=witness;
            ValidateSafeTarget();
            if(_safeTarget is null && SafeProcessIdentity.UniquePid(SafeProcessIdentity.VisiblePids())!=pid)
                throw new InvalidOperationException("SAFE process roster changed during attachment.");
            return true;
        }
        catch(Exception ex)
        {
            Detach();
            message=$"SAFE exact attachment refused: {DescribeDispatchFailure(ex)} No fallback or launch.";
            return false;
        }
    }

    public void ValidateSafeTarget()
    {
        lock(_comSync)
        {
            if(_product!=CsiProductSpec.Safe || _boundSafeProcess is null)return;
            if(SafeProcessIdentity.Read(_boundSafeProcess.Pid)!=_boundSafeProcess)
                throw new InvalidOperationException("SAFE process identity changed.");
            if(_safeTarget is not null)
            {
                _safeTarget.VerifyStatus(GetStatus());
                _safeTarget.VerifyFile();
            }
        }
    }

    public bool ConnectOrLaunch(bool attachToExisting, string? preferredVersion, string? programPath, out string message)
    {
        lock (_comSync)
        {
            if (_safeTarget is not null) return AttachToRunning(out message);
            if (attachToExisting && AttachToRunning(out message))
        {
            if (!string.IsNullOrWhiteSpace(preferredVersion) &&
                int.TryParse(preferredVersion.Trim().TrimStart('v', 'V'), out int wantVer) &&
                _detectedMajorVersion.HasValue && _detectedMajorVersion.Value != wantVer)
            {
                message = $"Attached to running {_product.ProductName} v{_detectedMajorVersion.Value} ({_detectedVersion}). " +
                          $"Note: requested v{wantVer}; pass attach_to_existing=false to launch {_product.ProductName} {wantVer} separately.";
            }
            return true;
        }

        if (!OperatingSystem.IsWindows())
        {
            message = $"{_product.ProductName} COM automation is only available on Windows.";
            return false;
        }

        string? resolvedExe = ResolveExecutablePath(preferredVersion, programPath);
        if (string.IsNullOrEmpty(resolvedExe))
        {
            var installed = DiscoverInstalledVersions();
            string avail = installed.Count > 0
                ? string.Join(", ", installed.Select(v => $"v{v.MajorVersion}"))
                : "none detected";
            message = $"Could not locate {_product.ProductName} executable (requested: {preferredVersion ?? programPath ?? "latest installed"}; installed: {avail}).";
            return false;
        }

        try
        {
            var (helperType, helperProgId) = ResolveHelperType();
            if (helperType is null)
                throw new InvalidOperationException($"None of the CSI Helper ProgIDs ({string.Join(", ", _product.HelperProgIds)}) are registered. Run {_product.ProductName} once as administrator to register COM.");
            object helper = Activator.CreateInstance(helperType)
                ?? throw new InvalidOperationException($"Failed to instantiate {helperProgId}.");

            object? etabsObj;
            try
            {
                // Official CSI multi-version launch: CreateObject(FullPathToExe) targets exact installed version!
                etabsObj = helperType.InvokeMember("CreateObject", BindingFlags.InvokeMethod, null, helper, new object[] { resolvedExe });
                if (etabsObj is null)
                    etabsObj = helperType.InvokeMember("CreateObjectProgID", BindingFlags.InvokeMethod, null, helper, new object[] { _product.ObjectProgId });
            }
            finally
            {
                if (Marshal.IsComObject(helper)) Marshal.ReleaseComObject(helper);
            }

            if (etabsObj is null)
            {
                message = $"CSI Helper failed to create {_product.ProductName} COM object for '{resolvedExe}'.";
                return false;
            }

            int startRet = Convert.ToInt32(etabsObj.GetType().InvokeMember("ApplicationStart", BindingFlags.InvokeMethod, null, etabsObj, null));
            if (startRet != 0)
            {
                if (Marshal.IsComObject(etabsObj)) Marshal.ReleaseComObject(etabsObj);
                message = $"{_product.ProductName} ApplicationStart() returned non-zero code {startRet}.";
                return false;
            }

            return BindEtabsObject(etabsObj, $"Launched ({Path.GetFileName(Path.GetDirectoryName(resolvedExe))})", out message);
        }
        catch (Exception ex)
        {
            Detach();
            message = $"Failed to launch {_product.ProductName} from '{resolvedExe}': {ex.Message}";
            return false;
        }
        }
    }

    private string? ResolveExecutablePath(string? preferredVersion, string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath) && File.Exists(explicitPath))
            return Path.GetFullPath(explicitPath);

        var installed = DiscoverInstalledVersions();
        if (!string.IsNullOrWhiteSpace(preferredVersion))
        {
            string digits = preferredVersion.Trim().TrimStart('v', 'V');
            if (int.TryParse(digits, out int ver))
            {
                var exact = installed.FirstOrDefault(i => i.MajorVersion == ver);
                if (exact is not null) return exact.ExecutablePath;
                return null;
            }
        }
        return installed.FirstOrDefault()?.ExecutablePath;
    }

    private bool BindEtabsObject(object etabsObj, string mode, out string message)
    {
        try
        {
            _etabsObject = etabsObj;
            object? sm = null;
            Exception? dispatchError = null;
            Type? modelInterface = null;
            try
            {
                sm = etabsObj.GetType().InvokeMember("SapModel", BindingFlags.GetProperty, null, etabsObj, null);
            }
            catch (Exception ex) when (IsPublisherProduct && OperatingSystem.IsWindows())
            {
                dispatchError = ex;
            }

            if (sm is null && IsPublisherProduct && OperatingSystem.IsWindows())
            {
                try
                {
                    var accessor = ResolvePublisherModelAccessor();
                    sm = accessor.GetValue(etabsObj);
                    modelInterface = accessor.PropertyType;
                }
                catch (Exception ex)
                {
                    string original = dispatchError is null ? "null SapModel" : DescribeDispatchFailure(dispatchError);
                    throw new InvalidOperationException($"Late-bound getter: {original}; typed {_product.ProductName} getter: {DescribeDispatchFailure(ex)}.", ex);
                }
            }

            if (sm is null)
                throw new InvalidOperationException($"{_product.ProductName} SapModel property returned null.");
            _sapModelInterface = modelInterface;
            _sapModel = sm;
            _connectionMode = mode;
            QueryVersionInfo();
            message = $"Connected to {_product.ProductName} {(_detectedVersion ?? "active instance")} ({mode}).";
            return true;
        }
        catch (Exception ex)
        {
            Detach();
            message = $"Failed to bind {_product.ProductName} SapModel ({mode}): {DescribeDispatchFailure(ex)}";
            return false;
        }
    }

    private bool IsPublisherProduct => _product == CsiProductSpec.Safe || _product == CsiProductSpec.Etabs;

    [SupportedOSPlatform("windows")]
    private PropertyInfo ResolvePublisherModelAccessor()
    {
        // Only use the installed publisher DLL beside the product-specific registered executable.
        string apiNamespace = _product == CsiProductSpec.Safe ? "SAFEv1" : "ETABSv1";
        using var progId = Registry.ClassesRoot.OpenSubKey($@"{_product.ObjectProgId}\CLSID");
        string clsid = progId?.GetValue(null) as string
            ?? throw new InvalidOperationException($"{_product.ProductName} COM ProgID is not registered.");
        using var server = Registry.ClassesRoot.OpenSubKey($@"CLSID\{clsid}\LocalServer32");
        string executable = (server?.GetValue(null) as string)?.Trim().Trim('"')
            ?? throw new InvalidOperationException($"{_product.ProductName} COM LocalServer32 is not registered.");
        if (!Path.IsPathFullyQualified(executable) ||
            !string.Equals(Path.GetFileName(executable), _product.ExecutableName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Registered {_product.ProductName} LocalServer32 is not a matching executable path.");
        string assemblyPath = Path.Combine(Path.GetDirectoryName(executable)!, apiNamespace + ".dll");
        return Assembly.LoadFrom(assemblyPath).GetType(apiNamespace + ".cOAPI", throwOnError: true)!
            .GetProperty("SapModel") ?? throw new MissingMemberException(apiNamespace + ".cOAPI", "SapModel");
    }

    private static string DescribeDispatchFailure(Exception error)
    {
        var root = error.GetBaseException();
        return ReferenceEquals(error, root)
            ? $"{root.Message} (0x{root.HResult:X8})"
            : $"{error.Message} Root cause: {root.Message} (0x{root.HResult:X8})";
    }

    private void QueryVersionInfo()
    {
        _detectedVersion = null;
        _detectedMajorVersion = null;
        if (_sapModel is null) return;
        try
        {
            object?[] args = { "", 0.0 };
            int ret = Convert.ToInt32(InvokeCom("", "GetVersion", args, new[] { 0, 1 }));
            if (ret == 0)
            {
                string verStr = Convert.ToString(args[0]) ?? "";
                double verNum = Convert.ToDouble(args[1], CultureInfo.InvariantCulture);
                _detectedVersion = !string.IsNullOrWhiteSpace(verStr) ? verStr : verNum.ToString("0.##", CultureInfo.InvariantCulture);
                int maj = (int)Math.Floor(verNum);
                if (maj <= 0 && !string.IsNullOrWhiteSpace(verStr))
                {
                    var m = Regex.Match(verStr, @"\b(\d{2})\.");
                    if (m.Success) maj = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                }
                if (maj > 0) _detectedMajorVersion = maj;
            }
        }
        catch
        {
            // Non-fatal if GetVersion is unavailable on a specific build
        }
    }

    public void Detach()
    {
        lock (_comSync)
        {
            // Intentionally release COM references ONLY; NEVER call ApplicationExit.
            if (OperatingSystem.IsWindows())
            {
                if (_sapModel is not null && Marshal.IsComObject(_sapModel))
                    Marshal.ReleaseComObject(_sapModel);
                if (_etabsObject is not null && Marshal.IsComObject(_etabsObject))
                    Marshal.ReleaseComObject(_etabsObject);
            }
            _boundSafeProcess = null;
            _sapModel = null;
            _sapModelInterface = null;
            _etabsObject = null;
            _connectionMode = "Disconnected";
            _detectedVersion = null;
            _detectedMajorVersion = null;
        }
    }

    public void Dispose() => Detach();

    private object RequireSapModel()
    {
        if (_sapModel is null)
            throw new InvalidOperationException($"Not connected to {_product.ProductName}. Start {_product.ProductName} and call get_status or connect.");
        return _sapModel;
    }

    private (object Target, Type? Interface) GetSubInterface(object root, string path)
    {
        Type? currentInterface = _sapModelInterface;
        if (string.IsNullOrEmpty(path)) return (root, currentInterface);
        object current = root;
        foreach (string segment in path.Split('.'))
        {
            if (!SafeIdent.IsMatch(segment))
                throw new ArgumentException($"Invalid interface path segment '{segment}'.");
            if (currentInterface is not null)
            {
                var property = currentInterface.GetProperty(segment)
                    ?? throw new MissingMemberException(currentInterface.FullName, segment);
                current = property.GetValue(current)
                    ?? throw new InvalidOperationException($"Interface '{segment}' returned null.");
                currentInterface = property.PropertyType;
            }
            else
            {
                current = current.GetType().InvokeMember(segment, BindingFlags.GetProperty, null, current, null)
                    ?? throw new InvalidOperationException($"Interface '{segment}' returned null.");
            }
        }
        return (current, currentInterface);
    }

    public EtabsStatus GetStatus()
    {
        lock (_comSync)
        {
            var installed = DiscoverInstalledVersions();
            if (_sapModel is null)
                return new EtabsStatus(false, "(not connected)", null, null, null, _connectionMode, null, installed,
                    $"Not attached to a running {_product.ProductName} instance (supports {string.Join(", ", _product.KnownMajorVersions.Take(3).Select(v => $"v{v}"))}).");
            try
            {
                if (_detectedVersion is null) QueryVersionInfo();
                string file = Convert.ToString(InvokeCom("", "GetModelFilename", new object?[] { true })) ?? "(unsaved)";
                if (_product == CsiProductSpec.Etabs && EtabsSavedModelPath.IsWorkingAlias(file))
                {
                    string? basename = Convert.ToString(InvokeCom("", "GetModelFilename", new object?[] { false }));
                    string? directory = Convert.ToString(InvokeCom("", "GetModelFilepath", Array.Empty<object?>()));
                    file = EtabsSavedModelPath.Corroborate(file, basename, directory);
                }
                bool locked = Convert.ToBoolean(InvokeCom("", "GetModelIsLocked", Array.Empty<object?>()));
                string? unitsName = null;
                try
                {
                    int uCode = Convert.ToInt32(InvokeCom("", "GetPresentUnits", Array.Empty<object?>()));
                    unitsName = EtabsConstants.UnitsReverse.GetValueOrDefault(uCode, uCode.ToString(CultureInfo.InvariantCulture));
                }
                catch { /* optional */ }

                return new EtabsStatus(
                    true,
                    string.IsNullOrWhiteSpace(file) ? "(unsaved)" : file,
                    locked,
                    _detectedVersion,
                    _detectedMajorVersion,
                    _connectionMode,
                    unitsName,
                    installed);
            }
            catch (Exception ex)
            {
                return new EtabsStatus(true, "(unable to query)", null, _detectedVersion, _detectedMajorVersion, _connectionMode, null, installed, DescribeDispatchFailure(ex));
            }
        }
    }

    public object? InvokeCom(string interfacePath, string methodName, object?[] args, int[]? byRefIndices = null)
    {
        lock (_comSync)
        {
            var (target, typedInterface) = GetSubInterface(RequireSapModel(), interfacePath);
            if (typedInterface is not null)
                return InvokeTyped(typedInterface, target, methodName, args);
            if (byRefIndices is { Length: > 0 } && args.Length > 0)
            {
                var mods = new ParameterModifier(args.Length);
                foreach (int idx in byRefIndices)
                    if (idx >= 0 && idx < args.Length) mods[idx] = true;
                return target.GetType().InvokeMember(methodName, BindingFlags.InvokeMethod, null, target, args, new[] { mods }, null, null);
            }
            return target.GetType().InvokeMember(methodName, BindingFlags.InvokeMethod, null, target, args.Length == 0 ? null : args);
        }
    }

    private static object? InvokeTyped(Type typedInterface, object target, string methodName, object?[] args)
    {
        var namedMethods = typedInterface.GetMethods().Where(m =>
            m.Name.Equals(methodName, StringComparison.OrdinalIgnoreCase)).ToArray();
        var methods = namedMethods.Where(m => m.GetParameters().Length == args.Length).ToArray();
        if (methods.Length == 0)
        {
            methods = namedMethods.Where(m =>
            {
                var parameters = m.GetParameters();
                return parameters.Length > args.Length &&
                    parameters.Skip(args.Length).All(p => p.IsOptional && p.HasDefaultValue && !p.ParameterType.IsByRef);
            }).ToArray();
        }
        if (methods.Length == 0)
            throw new MissingMethodException(typedInterface.FullName, methodName);
        if (methods.Length != 1)
            throw new AmbiguousMatchException($"CSI method {methodName} has multiple signatures compatible with {args.Length} parameters.");
        var method = methods[0];
        var parameterTypes = method.GetParameters();
        var invocationArguments = new object?[parameterTypes.Length];
        Array.Copy(args, invocationArguments, args.Length);
        for (int i = args.Length; i < invocationArguments.Length; i++)
            invocationArguments[i] = parameterTypes[i].DefaultValue;
        for (int i = 0; i < invocationArguments.Length; i++)
        {
            Type type = parameterTypes[i].ParameterType;
            if (type.IsByRef) type = type.GetElementType()!;
            if (type.IsEnum && invocationArguments[i] is object number && !type.IsInstanceOfType(number))
                invocationArguments[i] = Enum.ToObject(type, number);
        }
        var result = method.Invoke(target, invocationArguments);
        for (int i = 0; i < args.Length; i++)
            if (parameterTypes[i].ParameterType.IsByRef)
                args[i] = invocationArguments[i];
        return result;
    }

    public bool HasComMethod(string interfacePath, string methodName)
    {
        lock (_comSync)
        {
            try
            {
                var (target, typedInterface) = GetSubInterface(RequireSapModel(), interfacePath);
                if (typedInterface is not null)
                    return typedInterface.GetMethods().Any(m => m.Name.Equals(methodName, StringComparison.OrdinalIgnoreCase));
                if (target.GetType().GetMethod(methodName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase) is not null)
                    return true;
                if (OperatingSystem.IsWindows() && Marshal.IsComObject(target))
                {
                    // Probe COM IDispatch via GetIDsOfNames instead of blindly returning true.
                    IntPtr pDisp = Marshal.GetIDispatchForObject(target);
                    try
                    {
                        return TryGetDispId(pDisp, methodName);
                    }
                    finally
                    {
                        Marshal.Release(pDisp);
                    }
                }
                return false;
            }
            catch
            {
                return false;
            }
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool TryGetDispId(IntPtr pDisp, string methodName)
    {
        // IDispatch vtable slot 5 is GetIDsOfNames(REFIID, LPOLESTR*, UINT, LCID, DISPID*)
        IntPtr vtable = Marshal.ReadIntPtr(pDisp);
        IntPtr fnPtr = Marshal.ReadIntPtr(vtable, 5 * IntPtr.Size);
        var getIds = Marshal.GetDelegateForFunctionPointer<GetIdsOfNamesDelegate>(fnPtr);
        Guid iidNull = Guid.Empty;
        string[] names = { methodName };
        int[] dispIds = { -1 };
        int hr = getIds(pDisp, ref iidNull, names, 1, 0x0409, dispIds);
        return hr == 0 && dispIds[0] != -1;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetIdsOfNamesDelegate(
        IntPtr pDisp,
        ref Guid riid,
        [MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr)] string[] rgszNames,
        uint cNames,
        uint lcid,
        [Out, MarshalAs(UnmanagedType.LPArray)] int[] rgDispId);

    public IReadOnlyList<string> GetStoryNames()
    {
        // Try v22/v23/v24 Story.GetStories_2 first, fallback to Story.GetNameList
        try
        {
            object?[] args = { 0.0, 0, Array.Empty<string>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<bool>(), Array.Empty<string>(), Array.Empty<bool>(), Array.Empty<double>(), Array.Empty<int>() };
            int ret = Convert.ToInt32(InvokeCom("Story", "GetStories_2", args, new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 }));
            if (ret == 0 && args[2] is string[] names && names.Length > 0)
                return names;
        }
        catch
        {
            // Fall through to Story.GetNameList
        }
        object?[] fallbackArgs = { 0, Array.Empty<string>() };
        int fbRet = Convert.ToInt32(InvokeCom("Story", "GetNameList", fallbackArgs, new[] { 0, 1 }));
        if (fbRet != 0) throw new InvalidOperationException($"Story.GetNameList failed with code {fbRet}.");
        return fallbackArgs[1] as string[] ?? Array.Empty<string>();
    }

    public IReadOnlyList<string> GetFrameNames(string? groupName = null) => GetNamedObjects(groupName, "FrameObj", 2);
    public IReadOnlyList<string> GetAreaNames(string? groupName = null) => GetNamedObjects(groupName, "AreaObj", 5);

    private IReadOnlyList<string> GetNamedObjects(string? groupName, string interfaceName, int expectedObjType)
    {
        if (!string.IsNullOrWhiteSpace(groupName))
        {
            object?[] gArgs = { groupName, 0, Array.Empty<int>(), Array.Empty<string>() };
            int gRet = Convert.ToInt32(InvokeCom("GroupDef", "GetAssignments", gArgs, new[] { 1, 2, 3 }));
            if (gRet != 0) throw new InvalidOperationException($"GroupDef.GetAssignments({groupName}) failed with code {gRet}.");
            int cnt = Convert.ToInt32(gArgs[1]);
            int[] types = ToIntArray(gArgs[2]);
            string[] names = ToStringArray(gArgs[3]);
            var list = new List<string>();
            for (int i = 0; i < Math.Min(cnt, Math.Min(types.Length, names.Length)); i++)
                if (types[i] == expectedObjType) list.Add(names[i]);
            return list;
        }
        object?[] args = { 0, Array.Empty<string>() };
        int ret = Convert.ToInt32(InvokeCom(interfaceName, "GetNameList", args, new[] { 0, 1 }));
        if (ret != 0) throw new InvalidOperationException($"{interfaceName}.GetNameList failed with code {ret}.");
        return ToStringArray(args[1]);
    }

    public int SetFrameModifiers(string name, double[] modifiers8)
    {
        if (modifiers8.Length != 8)
            throw new ArgumentException($"FrameObj.SetModifiers requires 8 elements, got {modifiers8.Length}.");
        object?[] args = { name, modifiers8, 0 };
        return Convert.ToInt32(InvokeCom("FrameObj", "SetModifiers", args, new[] { 1 }));
    }

    public int SetAreaModifiers(string name, double[] modifiers10)
    {
        if (modifiers10.Length != 10)
            throw new ArgumentException($"AreaObj.SetModifiers requires 10 elements, got {modifiers10.Length}.");
        object?[] args = { name, modifiers10, 0 };
        return Convert.ToInt32(InvokeCom("AreaObj", "SetModifiers", args, new[] { 1 }));
    }

    public IReadOnlyList<string> GetLoadCaseNames() => ReadOutputNameList("LoadCases");
    public IReadOnlyList<string> GetLoadComboNames() => ReadOutputNameList("RespCombo");

    private IReadOnlyList<string> ReadOutputNameList(string iface)
    {
        object?[] args={0,Array.Empty<string>()};
        var rc=InvokeCom(iface,"GetNameList",args,[0,1]);
        return ValidateOutputNameList(rc,args,iface);
    }

    // A verified zero inventory, never a failed display getter, proves no combinations exist.
    // Null arrays are accepted only with an explicit successful zero count.
    public static string[] ValidateOutputNameList(object? returnCode,object?[] args,string iface)
    {
        if(returnCode is not int rc || rc!=0 || args.Length!=2 || args[0] is not int count || count<0)
            throw new InvalidOperationException($"{iface}.GetNameList failed or count unavailable.");
        if(count==0 && args[1] is null)return [];
        if(args[1] is not string[] names || names.Length!=count ||
            names.Any(string.IsNullOrWhiteSpace) || names.Distinct(StringComparer.Ordinal).Count()!=count)
            throw new InvalidOperationException($"{iface}.GetNameList returned incomplete or ambiguous inventory.");
        return (string[])names.Clone();
    }

    public (bool Selected, int ReturnCode) GetCaseSelectedForOutput(string name) => GetSelected("GetCaseSelectedForOutput", name);
    public (bool Selected, int ReturnCode) GetComboSelectedForOutput(string name) => GetSelected("GetComboSelectedForOutput", name);

    private (bool Selected, int ReturnCode) GetSelected(string method, string name)
    {
        object?[] args = { name, false };
        int ret = Convert.ToInt32(InvokeCom("Results.Setup", method, args, new[] { 1 }));
        return (Convert.ToBoolean(args[1]), ret);
    }

    public int SetCaseSelectedForOutput(string name, bool selected) =>
        Convert.ToInt32(InvokeCom("Results.Setup", "SetCaseSelectedForOutput", new object?[] { name, selected }));

    public int SetComboSelectedForOutput(string name, bool selected) =>
        Convert.ToInt32(InvokeCom("Results.Setup", "SetComboSelectedForOutput", new object?[] { name, selected }));

    public StoryDriftTableResult GetStoryDrifts()
    {
        object?[] args =
        {
            0, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<double>(),
            Array.Empty<string>(), Array.Empty<double>(), Array.Empty<string>(),
            Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>()
        };
        int ret = Convert.ToInt32(InvokeCom("Results", "StoryDrifts", args, new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }));
        int n = Convert.ToInt32(args[0]);
        var stories = ToStringArray(args[1]);
        var cases = ToStringArray(args[2]);
        var stepTypes = ToStringArray(args[3]);
        var stepNums = ToDoubleArray(args[4]);
        var dirs = ToStringArray(args[5]);
        var ratios = ToDoubleArray(args[6]);
        var labels = ToStringArray(args[7]);
        var xs = ToDoubleArray(args[8]);
        var ys = ToDoubleArray(args[9]);
        var zs = ToDoubleArray(args[10]);

        int minLen = new[] { stories.Length, cases.Length, stepTypes.Length, stepNums.Length, dirs.Length, ratios.Length }.Min();
        var rows = new List<StoryDriftRow>(minLen);
        for (int i = 0; i < minLen; i++)
        {
            rows.Add(new StoryDriftRow(
                stories[i], cases[i], stepTypes[i], stepNums[i], dirs[i], ratios[i],
                i < labels.Length ? labels[i] : "",
                i < xs.Length ? xs[i] : 0,
                i < ys.Length ? ys[i] : 0,
                i < zs.Length ? zs[i] : 0));
        }
        return new StoryDriftTableResult(ret, n, rows);
    }

    public static void ValidateRawApiTarget(string interfacePath, string methodName)
    {
        if (string.IsNullOrWhiteSpace(methodName) || !SafeIdent.IsMatch(methodName))
            throw new ArgumentException($"Invalid method name '{methodName}'. Only public alphanumeric COM identifiers are allowed.");
        if (BlockedMethods.Contains(methodName))
            throw new InvalidOperationException($"Method '{methodName}' is blocked in etabs_call_api to protect user-owned ETABS sessions.");
        if (!string.IsNullOrEmpty(interfacePath))
        {
            foreach (string seg in interfacePath.Split('.'))
            {
                if (!SafeIdent.IsMatch(seg))
                    throw new ArgumentException($"Invalid interface path segment '{seg}'. Private/dunder traversal is not allowed.");
            }
        }
    }

    public object? InvokeRawApi(string interfacePath, string methodName, object?[] arguments)
    {
        ValidateRawApiTarget(interfacePath, methodName);
        return InvokeCom(interfacePath, methodName, arguments);
    }

    public static string[] ToStringArray(object? raw) => OptiStruct.Core.Interop.ComValueHelpers.ToStringArray(raw);

    public static double[] ToDoubleArray(object? raw) => OptiStruct.Core.Interop.ComValueHelpers.ToDoubleArray(raw);

    public static int[] ToIntArray(object? raw) => OptiStruct.Core.Interop.ComValueHelpers.ToIntArray(raw);

    public static bool[] ToBoolArray(object? raw) => OptiStruct.Core.Interop.ComValueHelpers.ToBoolArray(raw);
}
