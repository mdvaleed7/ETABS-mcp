using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using EtabsMcp.Server;
using Xunit;

namespace EtabsMcp.Tests;

/// <summary>
/// Explicitly skips real vendor-DLL tests when CSI ETABS or SAFE is not installed,
/// instead of silently returning early and reporting a misleading green PASS.
/// </summary>
public sealed class CsiInstalledFactAttribute : FactAttribute
{
    public CsiInstalledFactAttribute(string product)
    {
        var spec = product.Equals("SAFE", StringComparison.OrdinalIgnoreCase)
            ? CsiProductSpec.Safe
            : CsiProductSpec.Etabs;
        using var adapter = new ComEtabsAdapter(spec);
        var builder = new CsiPluginBuilderTools(adapter, spec);
        if (builder.ResolveLocalApiDllPath() is null)
        {
            string dll = spec.ProductName.Equals("SAFE", StringComparison.OrdinalIgnoreCase) ? "SAFEv1.dll" : "ETABSv1.dll";
            Skip = $"Installed CSI {spec.ProductName} API DLL ({dll}) not found on this machine; real vendor-DLL verification skipped (offline synthetic-contract build tests still run).";
        }
    }
}

/// <summary>
/// Compiles minimal synthetic ETABSv1.dll and SAFEv1.dll reference assemblies with the verified
/// CSI interface signatures so plugin build, contract verification, and template review tests
/// execute genuinely on CI runners without licensed CSI software installed.
/// </summary>
public sealed class SyntheticCsiApiFixture : IDisposable
{
    private readonly string _rootDir;
    public string EtabsDllPath { get; }
    public string SafeDllPath { get; }

    public SyntheticCsiApiFixture()
    {
        _rootDir = Path.Combine(Path.GetTempPath(), $"SyntheticCsiApi_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_rootDir);
        EtabsDllPath = CompileContractAssembly("ETABSv1", "24.0.0.0");
        SafeDllPath = CompileContractAssembly("SAFEv1", "22.7.0.0");
    }

    private string CompileContractAssembly(string ns, string version)
    {
        string projDir = Path.Combine(_rootDir, ns);
        Directory.CreateDirectory(projDir);
        string csproj = Path.Combine(projDir, $"{ns}.csproj");
        File.WriteAllText(csproj, $"""
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <AssemblyName>{ns}</AssemblyName>
    <RootNamespace>{ns}</RootNamespace>
    <Version>{version}</Version>
    <FileVersion>{version}</FileVersion>
    <Nullable>disable</Nullable>
    <ImplicitUsings>disable</ImplicitUsings>
  </PropertyGroup>
</Project>
""");
        File.WriteAllText(Path.Combine(projDir, "Contracts.cs"), $$"""
namespace {{ns}}
{
    public enum eUnits
    {
        lb_in_F = 1,
        lb_ft_F = 2,
        kip_in_F = 3,
        kip_ft_F = 4,
        kN_mm_C = 5,
        kN_m_C = 6,
        kgf_mm_C = 7,
        kgf_m_C = 8,
        N_mm_C = 9,
        N_m_C = 10,
        Ton_mm_C = 11,
        Ton_m_C = 12,
        kN_cm_C = 13,
        kgf_cm_C = 14,
        N_cm_C = 15,
        Ton_cm_C = 16
    }

    public interface cPluginCallback
    {
        void Finish(int iError);
    }

    public interface cPluginContract
    {
        int Info(ref string Text);
        void Main(ref cSapModel SapModel, ref cPluginCallback ISapPlugin);
    }

    public interface cOAPI
    {
        cSapModel SapModel { get; }
    }

    public interface cHelper
    {
        cOAPI GetObject(string TypeName);
    }

    public class Helper : cHelper
    {
        public cOAPI GetObject(string TypeName) => null;
    }

    public interface cPointObj
    {
        int Count();
        int GetCoordCartesian(string Name, ref double x, ref double y, ref double z, string CSys = "Global");
    }

    public interface cFrameObj
    {
        int Count();
        int GetNameList(ref int NumberNames, ref string[] MyName);
        int GetLabelFromName(string Name, ref string Label, ref string Story);
        int GetSection(string Name, ref string PropName, ref string SAuto);
        int GetModifiers(string Name, ref double[] Value);
    }

    public interface cAreaObj
    {
        int Count();
        int GetNameList(ref int NumberNames, ref string[] MyName);
        int GetLabelFromName(string Name, ref string Label, ref string Story);
        int GetOpening(string Name, ref bool IsOpening);
        int GetProperty(string Name, ref string PropName);
        int GetModifiers(string Name, ref double[] Value);
        int GetPoints(string Name, ref int NumberPoints, ref string[] Point);
    }

    public interface cPropFrame
    {
        int GetModifiers(string Name, ref double[] Value);
    }

    public interface cPropArea
    {
        int GetModifiers(string Name, ref double[] Value);
    }

    public interface cStory
    {
        int GetNameList(ref int NumberNames, ref string[] MyName);
    }

    public interface cLoadCases
    {
        int Count();
    }

    public interface cRespCombo
    {
        int GetNameList(ref int NumberNames, ref string[] MyName);
    }

    public interface cAnalyze
    {
        int GetCaseStatus(ref int NumberItems, ref string[] CaseName, ref int[] Status);
    }

    public interface cDatabaseTables
    {
        int GetAllFieldsInTable(string TableKey, ref int TableVersion, ref int NumberFields,
            ref string[] FieldKey, ref string[] FieldName, ref string[] Description,
            ref string[] UnitsString, ref bool[] IsImportable);
        int GetTableForDisplayArray(string TableKey, ref string[] FieldKeyList, string GroupName,
            ref int TableVersion, ref string[] FieldsKeysIncluded, ref int NumberRecords,
            ref string[] TableData);
    }

    public interface cSapModel
    {
        int GetVersion(ref string Version, ref double MyVersionNumber);
        string GetModelFilename(bool IncludePath = true);
        eUnits GetPresentUnits();
        bool GetModelIsLocked();
        cPointObj PointObj { get; }
        cFrameObj FrameObj { get; }
        cAreaObj AreaObj { get; }
        cLoadCases LoadCases { get; }
        cDatabaseTables DatabaseTables { get; }
        cStory Story { get; }
        cPropFrame PropFrame { get; }
        cPropArea PropArea { get; }
        cRespCombo RespCombo { get; }
        cAnalyze Analyze { get; }
    }
}
""");
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = projDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string key in new[]
        {
            "MSBuildSDKsPath", "MSBUILD_EXE_PATH", "MSBuildExtensionsPath",
            "DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR", "DOTNET_MSBUILD_SDK_RESOLVER_SDKS_DIR", "DOTNET_MSBUILD_SDK_RESOLVER_SDKS_VER"
        })
            psi.Environment.Remove(key);
        psi.ArgumentList.Add("build");
        psi.ArgumentList.Add(csproj);
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("Release");
        psi.ArgumentList.Add("--nologo");

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start dotnet build for synthetic CSI API.");
        var stdout = proc.StandardOutput.ReadToEndAsync();
        var stderr = proc.StandardError.ReadToEndAsync();
        if (!proc.WaitForExit(120_000))
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException($"Synthetic {ns} build timed out.");
        }
        Task.WaitAll(stdout, stderr);
        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"Synthetic {ns} build failed ({proc.ExitCode}):\n{stdout.Result}\n{stderr.Result}");

        string dll = Path.Combine(projDir, "bin", "Release", "net8.0", $"{ns}.dll");
        if (!File.Exists(dll))
            throw new FileNotFoundException($"Expected synthetic API DLL at {dll}.");
        return dll;
    }

    public sealed record ReviewRowResult(string Group, string Key, string Detail, string State);

    /// <summary>
    /// Loads a freshly compiled review template plugin DLL in a collectible AssemblyLoadContext
    /// against the synthetic CSI API DLL and executes Review.Read(cSapModel) with a DispatchProxy mock.
    /// </summary>
    public static ReviewRowResult[] ExecuteCompiledReviewRead(
        string builtPluginDll,
        string syntheticApiDll,
        string pluginNamespace,
        string apiNamespace,
        Func<string, string, object?[], object?> invoke)
    {
        string outDir = Path.GetDirectoryName(builtPluginDll)!;
        var alc = new ReviewTestLoadContext(outDir, syntheticApiDll);
        using var apiStream = new MemoryStream(File.ReadAllBytes(syntheticApiDll));
        Assembly apiAsm = alc.LoadFromStream(apiStream);
        using var pluginStream = new MemoryStream(File.ReadAllBytes(builtPluginDll));
        Assembly pluginAsm = alc.LoadFromStream(pluginStream);

        Type sapModelType = apiAsm.GetType($"{apiNamespace}.cSapModel", throwOnError: true)!;
        object sapModelProxy = CreateInterfaceProxy(sapModelType, apiAsm, apiNamespace, invoke);

        Type reviewType = pluginAsm.GetType($"{pluginNamespace}.Review", throwOnError: true)!;
        MethodInfo readMethod = reviewType.GetMethod("Read", BindingFlags.Public | BindingFlags.Static)!;
        object snapshot = readMethod.Invoke(null, [sapModelProxy])!;
        var rows = (Array)snapshot.GetType().GetProperty("Rows")!.GetValue(snapshot)!;

        var output = new ReviewRowResult[rows.Length];
        for (int i = 0; i < rows.Length; i++)
        {
            object row = rows.GetValue(i)!;
            Type rt = row.GetType();
            output[i] = new ReviewRowResult(
                (string)rt.GetProperty("Group")!.GetValue(row)!,
                (string)rt.GetProperty("Key")!.GetValue(row)!,
                (string)rt.GetProperty("Detail")!.GetValue(row)!,
                (string)rt.GetProperty("State")!.GetValue(row)!);
        }
        return output;
    }

    private static object CreateInterfaceProxy(
        Type interfaceType,
        Assembly apiAsm,
        string apiNamespace,
        Func<string, string, object?[], object?> invoke)
    {
        var proxy = (CsiDispatchProxy)DispatchProxy.Create(interfaceType, typeof(CsiDispatchProxy));
        proxy.Configure(interfaceType.Name, apiAsm, apiNamespace, invoke);
        return proxy;
    }

    public class CsiDispatchProxy : DispatchProxy
    {
        private string _iface = "";
        private Assembly _apiAsm = null!;
        private string _apiNs = "";
        private Func<string, string, object?[], object?> _invoke = null!;

        internal void Configure(string iface, Assembly apiAsm, string apiNs, Func<string, string, object?[], object?> invoke)
        {
            _iface = iface;
            _apiAsm = apiAsm;
            _apiNs = apiNs;
            _invoke = invoke;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(targetMethod);
            object?[] callArgs = args ?? [];
            if (targetMethod.IsSpecialName && targetMethod.Name.StartsWith("get_", StringComparison.Ordinal) &&
                targetMethod.ReturnType.IsInterface)
            {
                return CreateInterfaceProxy(targetMethod.ReturnType, _apiAsm, _apiNs, _invoke);
            }

            object? result = _invoke(_iface, targetMethod.Name, callArgs);
            if (targetMethod.ReturnType.IsEnum && result is int enumVal)
                return Enum.ToObject(targetMethod.ReturnType, enumVal);
            return result;
        }
    }

    private sealed class ReviewTestLoadContext : AssemblyLoadContext
    {
        private readonly string _pluginDir;
        private readonly string _apiDllPath;
        private readonly string _apiAsmName;

        public ReviewTestLoadContext(string pluginDir, string apiDllPath)
            : base($"ReviewExec_{Guid.NewGuid():N}", isCollectible: false)
        {
            _pluginDir = pluginDir;
            _apiDllPath = apiDllPath;
            _apiAsmName = Path.GetFileNameWithoutExtension(apiDllPath);
        }

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (string.Equals(assemblyName.Name, _apiAsmName, StringComparison.OrdinalIgnoreCase))
            {
                using var ms = new MemoryStream(File.ReadAllBytes(_apiDllPath));
                return LoadFromStream(ms);
            }
            string candidate = Path.Combine(_pluginDir, (assemblyName.Name ?? "") + ".dll");
            if (!File.Exists(candidate)) return null;
            using var local = new MemoryStream(File.ReadAllBytes(candidate));
            return LoadFromStream(local);
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_rootDir))
        {
            try { Directory.Delete(_rootDir, recursive: true); } catch { }
        }
    }
}
