using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EtabsMcp.Server;

/// <summary>
/// Native CSI Plugin Authoring & SDK Introspection toolset shared by both ETABS-MCP and SAFE-MCP.
/// Uses styled framework-only NativeWpf for native CSI; WPF-UI 4.3.0 is standalone-only due to the reproduced reload collision.
/// Enables AI assistants (Claude, Codex, Gemini, Antigravity, Cursor) to:
///   1. Reflect on local ETABSv1.dll / SAFEv1.dll metadata for exact zero-hallucination C# signatures.
///   2. Inspect live DatabaseTables field keys, descriptions, and units from an open .edb/.fdb model.
///   3. Browse WPF-UI 4.3.0 controls and snippets for standalone GUI authoring.
///   4. Scaffold .NET 8 CSI NativeWpf or Headless candidate (+ optional standalone launcher).
///   5. Compile via `dotnet build` and verify CSI cPluginContract, x64, .deps.json, Wpf.Ui.dll, and Private=false hygiene.
/// </summary>
public sealed partial class CsiPluginBuilderTools
{
    private static readonly Regex SafeClassName = new("^[A-Za-z][A-Za-z0-9_]*$", RegexOptions.Compiled);

    private readonly IEtabsAdapter _adapter;
    private readonly CsiProductSpec _product;

    private readonly bool _autoAttach;

    public CsiPluginBuilderTools(IEtabsAdapter adapter, CsiProductSpec product, bool autoAttach = true)
    {
        _adapter = adapter;
        _product = product;
        _autoAttach = autoAttach;
    }

    private string ApiDllName => _product.ProductName.Equals("SAFE", StringComparison.OrdinalIgnoreCase)
        ? "SAFEv1.dll"
        : "ETABSv1.dll";

    private string ApiNamespace => _product.ProductName.Equals("SAFE", StringComparison.OrdinalIgnoreCase)
        ? "SAFEv1"
        : "ETABSv1";

    private string ModelExt => _product.ProductName.Equals("SAFE", StringComparison.OrdinalIgnoreCase)
        ? ".FDB"
        : ".EDB";

    private static string Ok(object? data, string message = "") =>
        JsonSerializer.Serialize(new { status = "ok", message, data });

    private static string Err(string error, string? suggestion = null) =>
        suggestion is null
            ? JsonSerializer.Serialize(new { status = "error", error })
            : JsonSerializer.Serialize(new { status = "error", error, suggestion });

    public string? ResolveLocalApiDllPath(string? preferredVersion = null, string? explicitDllPath = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitDllPath))
            return File.Exists(explicitDllPath) ? Path.GetFullPath(explicitDllPath) : null;

        var installed = _adapter.DiscoverInstalledVersions();
        if (!string.IsNullOrWhiteSpace(preferredVersion))
        {
            string digits = preferredVersion.Trim();
            if (digits.StartsWith('v') || digits.StartsWith('V')) digits = digits[1..];
            if (int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int ver))
            {
                var match = installed.FirstOrDefault(i => i.MajorVersion == ver);
                if (match is not null)
                {
                    string candidate = Path.Combine(Path.GetDirectoryName(match.ExecutablePath)!, ApiDllName);
                    if (File.Exists(candidate)) return candidate;
                }
            }
            return null;
        }

        foreach (var inst in installed)
        {
            string candidate = Path.Combine(Path.GetDirectoryName(inst.ExecutablePath)!, ApiDllName);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    // =========================================================================
    //  1. LIVE DLL METADATA REFLECTION (ZERO-HALLUCINATION SIGNATURES)
    // =========================================================================

    public string InspectOapiDll(
        string typeFilter = "cPlugin",
        string methodFilter = "",
        string? version = null,
        string? dllPath = null,
        int maxTypes = 20,
        int maxMethodsPerType = 40, string? query = null, string library = "product", int offset = 0)
    {
        try
        {
            if (query != null) return SearchApi(query, version, library, offset, maxTypes);
            if (library is not ("product" or "common")) return Err("library must be product or common.");
            if (offset < 0) return Err("Negative offset.");
            string? resolvedDll = ResolveLocalApiDllPath(version, dllPath);
            if (string.IsNullOrEmpty(resolvedDll))
                return Err($"Could not locate local {ApiDllName} for CSI {_product.ProductName}.",
                    $"Verify the installed CSI {_product.ProductName} major version. No fallback was used.");
            if (library == "common") resolvedDll = Path.Combine(Path.GetDirectoryName(resolvedDll)!, "CSiAPIv1.dll");

            var alc = new AssemblyLoadContext($"CsiInspect_{Guid.NewGuid():N}", isCollectible: true);
            try
            {
                using var dllStream = new MemoryStream(File.ReadAllBytes(resolvedDll));
                Assembly asm = alc.LoadFromStream(dllStream);
                string? targetFramework = asm.GetCustomAttributesData()
                    .FirstOrDefault(a => a.AttributeType.Name == "TargetFrameworkAttribute")
                    ?.ConstructorArguments.FirstOrDefault().Value?.ToString();

                var allTypes = asm.GetExportedTypes();
                var matchedTypes = allTypes
                    .Where(t => string.IsNullOrWhiteSpace(typeFilter) ||
                                t.Name.Contains(typeFilter, StringComparison.OrdinalIgnoreCase))
                    .Where(t => string.IsNullOrWhiteSpace(methodFilter) || t.GetMembers().Any(m => m.Name.Contains(methodFilter, StringComparison.OrdinalIgnoreCase)))
                    .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                int takeTypes = Math.Clamp(maxTypes, 1, 100);
                int takeMethods = Math.Clamp(maxMethodsPerType, 1, 200);
                var results = new List<object>(Math.Min(matchedTypes.Count, takeTypes));

                foreach (var t in matchedTypes.Skip(offset).Take(takeTypes))
                {
                    if (t.IsEnum)
                    {
                        var values = Enum.GetNames(t)
                            .Select(n => new { name = n, value = Convert.ToInt64(Enum.Parse(t, n), CultureInfo.InvariantCulture) })
                            .ToList();
                        results.Add(new { name = t.Name, full_name = t.FullName, kind = "enum", values });
                    }
                    else
                    {
                        var props = t.GetProperties()
                            .Where(p => string.IsNullOrWhiteSpace(methodFilter) ||
                                        p.Name.Contains(methodFilter, StringComparison.OrdinalIgnoreCase))
                            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                            .Select(p => $"{FormatTypeName(p.PropertyType)} {p.Name}")
                            .ToList();

                        var methods = t.GetMethods()
                            .Where(m => !m.IsSpecialName &&
                                        (string.IsNullOrWhiteSpace(methodFilter) ||
                                         m.Name.Contains(methodFilter, StringComparison.OrdinalIgnoreCase)))
                            .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
                            .Take(takeMethods)
                            .Select(FormatCSharpSignature)
                            .ToList();

                        results.Add(new
                        {
                            name = t.Name,
                            full_name = t.FullName,
                            kind = t.IsInterface ? "interface" : "class",
                            properties = props,
                            methods
                        });
                    }
                }

                return Ok(new
                {
                    product = $"CSI {_product.ProductName}",
                    dll_path = resolvedDll, library, offset,
                    file_version = FileVersionInfo.GetVersionInfo(resolvedDll).FileVersion,
                    next_offset = offset + results.Count < matchedTypes.Count ? offset + results.Count : (int?)null,
                    assembly_full_name = asm.FullName,
                    target_framework = targetFramework ?? "unknown",
                    total_exported_types = allTypes.Length,
                    matched_type_count = matchedTypes.Count,
                    returned_types = results
                }, $"Inspected {Path.GetFileName(resolvedDll)}: {matchedTypes.Count} matching type(s) for filter '{typeFilter}'.");
            }
            finally
            {
                alc.Unload();
            }
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    // =========================================================================
    //  2. LIVE DATABASE TABLE SCHEMA INSPECTOR (FOR PLUGIN PARSERS)
    // =========================================================================

    public string InspectTableSchema(string tableKey, bool includeSampleRows = true, int sampleRowCount = 5)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(tableKey))
                return Err("table_key is required. Call get_available_tables first to find exact table keys.");
            if (!_adapter.IsConnected && !_autoAttach)
                return Err("Automatic attachment disabled. Explicitly connect to the intended model first.");
            if (!_adapter.IsConnected && !_adapter.AttachToRunning(out string msg))
                return Err(msg, $"Open a CSI {_product.ProductName} {ModelExt} model first to inspect live table schemas.");

            object?[] fArgs =
            {
                tableKey, 0, 0,
                Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(),
                Array.Empty<string>(), Array.Empty<bool>()
            };
            int ret = Convert.ToInt32(_adapter.InvokeCom("DatabaseTables", "GetAllFieldsInTable", fArgs, new[] { 1, 2, 3, 4, 5, 6, 7 }),
                CultureInfo.InvariantCulture);
            if (ret != 0)
                return Err($"DatabaseTables.GetAllFieldsInTable('{tableKey}') returned error code {ret}.",
                    "Verify exact table_key via get_available_tables.");

            int tableVersion = Convert.ToInt32(fArgs[1], CultureInfo.InvariantCulture);
            int numFields = Convert.ToInt32(fArgs[2], CultureInfo.InvariantCulture);
            var keys = ComEtabsAdapter.ToStringArray(fArgs[3]);
            var names = ComEtabsAdapter.ToStringArray(fArgs[4]);
            var descs = ComEtabsAdapter.ToStringArray(fArgs[5]);
            var units = ComEtabsAdapter.ToStringArray(fArgs[6]);
            var importable = ComEtabsAdapter.ToBoolArray(fArgs[7]);

            if (numFields is < 1 or > 1024 || new[] { keys.Length, names.Length, descs.Length, units.Length, importable.Length }.Any(n => n != numFields)
                || keys.Any(string.IsNullOrWhiteSpace) || keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != numFields)
                return Err("Missing, duplicate or inconsistent table metadata. Recheck the key and product version.");

            var fields = Enumerable.Range(0, numFields).Select(i => new
            {
                field_key = keys[i], field_name = names[i], description = descs[i], units = units[i],
                is_importable = importable[i],
                access = importable[i] ? "import_candidate" : "read_only",
                data_type = "unknown", required = (bool?)null
            }).ToList();

            var sampleRows = new List<Dictionary<string, string?>>();
            int? totalRecords = null;
            string sampleStatus = "not_requested";
            string? diagnostic = null;
            var host = _adapter.GetStatus();
            if (includeSampleRows && sampleRowCount > 0)
            {
                try
                {
                    object?[] dArgs = { tableKey, Array.Empty<string>(), "", 0, Array.Empty<string>(), 0, Array.Empty<string>() };
                    int dRet = Convert.ToInt32(_adapter.InvokeCom("DatabaseTables", "GetTableForDisplayArray", dArgs, new[] { 1, 3, 4, 5, 6 }),
                        CultureInfo.InvariantCulture);
                    if (dRet != 0) throw new InvalidDataException($"GetTableForDisplayArray returned {dRet}.");
                    var incFields = ComEtabsAdapter.ToStringArray(dArgs[4]);
                    int count = Convert.ToInt32(dArgs[5], CultureInfo.InvariantCulture);
                    var flat = ComEtabsAdapter.ToStringArray(dArgs[6]);
                    if (count < 0 || (count > 0 && incFields.Length == 0) ||
                        (long)count * incFields.Length != flat.Length || incFields.Any(k => !keys.Contains(k)) ||
                        incFields.Distinct(StringComparer.OrdinalIgnoreCase).Count() != incFields.Length ||
                        (dArgs[3] is int version && version != 0 && version != tableVersion))
                        throw new InvalidDataException("Display version, columns or cell count disagree with the live schema.");
                    for (int r = 0; r < Math.Min(count, Math.Clamp(sampleRowCount, 1, 25)); r++)
                    {
                        var row = new Dictionary<string, string?>();
                        for (int c = 0; c < incFields.Length; c++)
                            row[incFields[c]] = TrimOutput(flat[r * incFields.Length + c] ?? "", 512);
                        sampleRows.Add(row);
                    }
                    sampleStatus = count == 0 ? "empty" : "available";
                    totalRecords = count;
                }
                catch (Exception ex)
                {
                    sampleRows.Clear();
                    sampleStatus = "error";
                    diagnostic = TrimOutput(ex.Message, 512);
                }
            }

            return Ok(new
            {
                product = $"CSI {_product.ProductName}",
                table_key = tableKey,
                table_version = tableVersion,
                host_version = host.EtabsVersion, present_units = host.PresentUnits, locked = host.ModelIsLocked,
                sample_status = sampleStatus, sample_error = diagnostic,
                limitations = "Importable is not proof of editability. Types, mandatory fields and analysis/design prerequisites require separate vendor evidence. Display scope follows the current selection.",
                field_count = numFields,
                fields,
                total_display_records = totalRecords,
                sample_rows = sampleRows
            }, $"Inspected schema of '{tableKey}' ({numFields} field(s), sample {sampleStatus}).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    // =========================================================================
    //  3. NATIVE CSI .NET 8 WPF-UI (lepoco/wpfui) PLUGIN PROJECT SCAFFOLDER
    // =========================================================================

    /// <summary>
    /// Scaffolds styled NativeWpf or Headless native candidates; WpfUi is explicit standalone-only mode.
    /// </summary>
    public string ScaffoldNativePlugin(
        string pluginName,
        string outputDir,
        string description = "",
        string uiFramework = "NativeWpf",
        bool includeStandaloneLauncher = true,
        string? targetVersion = null,
        bool overwrite = false, string template = "summary")
    {
        try
        {
            if (string.IsNullOrWhiteSpace(pluginName) || !SafeClassName.IsMatch(pluginName.Trim()))
                return Err($"Invalid plugin_name '{pluginName}'.", "Use a valid C# identifier (letters, digits, underscore; starting with a letter), e.g. 'RaftDesignPlugin'.");
            if (string.IsNullOrWhiteSpace(outputDir))
                return Err("output_dir is required (absolute path where the C# plugin project will be created).");

            string cleanName = pluginName.Trim();
            string normalizedUi = string.IsNullOrWhiteSpace(uiFramework) ? "nativewpf" : uiFramework.Trim().ToLowerInvariant();
            string ui = normalizedUi switch
            {
                "nativewpf" or "native-wpf" => "NativeWpf",
                "wpfui" or "wpf-ui" or "fluent" or "lepoco" => "WpfUi",
                "headless" or "none" => "Headless",
                _ => throw new ArgumentException(
                    $"GUI framework '{uiFramework}' is not supported. Use 'NativeWpf' (styled framework-only WPF), 'WpfUi' (standalone only; native reload risk), or 'Headless'. WinForms and unstyled raw WPF remain unsupported.")
            };

            string? title = template switch
            {
                "summary" => cleanName,
                "model-audit" when ApiNamespace == "ETABSv1" => "ETABS Model Quality Auditor",
                "foundation-results" when ApiNamespace == "SAFEv1" => "SAFE Foundation Results Viewer",
                "dashboard" => "Engineering dashboard (read-only preview)",
                "results" => "Analysis results (read-only preview)",
                "report" => "Model report (read-only preview)",
                "loads" => "Model inventory starter (loads - lists model data only; generates no loads)",
                "modification" => "Model inventory starter (modification - lists model data only; writes no changes)",
                "design" => "Model inventory starter (design - lists model data only; performs no design checks)",
                "optimization" => "Model inventory starter (optimization - lists model data only; performs no optimization)",
                _ => null
            };
            if (title == null || (template != "summary" && ui != "NativeWpf"))
                return Err("Unknown or incompatible template. Review templates require NativeWpf and the matching CSI product.");
            if (cleanName.Length > 80 || description.Length > 600 || description.Contains("$(") || description.Contains("@(") || description.Contains("%("))
                return Err("Name or description exceeds the limit or contains MSBuild expressions.");
            string Kit(string part)
            {
                using var stream = typeof(CsiPluginBuilderTools).Assembly.GetManifestResourceStream("Kit." + part)
                    ?? throw new InvalidOperationException($"Missing SDK resource {part}.");
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd().Replace("__API__",ApiNamespace).Replace("__PRODUCT__",_product.ProductName)
                    .Replace("__TITLE__",title).Replace("__TEMPLATE__",template).Replace("__PROJECT__",cleanName);
            }

            string rootDir = Path.GetFullPath(outputDir);
            string csprojPath = Path.Combine(rootDir, $"{cleanName}.csproj");
            if (File.Exists(csprojPath) && !overwrite)
                return Err($"Project file already exists at '{csprojPath}'.", "Pass overwrite=true or choose a new output_dir.");
            if (File.Exists(csprojPath) && overwrite)
            {
                // Never silently mix old XAML/code/dependencies into a new framework.
                bool oldNative = File.Exists(Path.Combine(rootDir, "MainWindow.cs"));
                bool oldWpfUi = File.Exists(Path.Combine(rootDir, "MainWindow.xaml"));
                string oldUi = oldNative && !oldWpfUi ? "NativeWpf" : oldWpfUi && !oldNative ? "WpfUi" : !oldNative && !oldWpfUi ? "Headless" : "Unknown";
                if (oldUi != ui)
                    return Err("Changing an existing scaffold UI framework is not safe in place.", "Choose a new output_dir; preserve original files.");
            }

            string? detectedDll = ResolveLocalApiDllPath(targetVersion);
            if (!string.IsNullOrWhiteSpace(targetVersion) && detectedDll is null)
                return Err("Requested product major version is not installed. No fallback was used.");
            Directory.CreateDirectory(rootDir);
            string desc = string.IsNullOrWhiteSpace(description)
                ? $"Native CSI {_product.ProductName} (.NET 8, {ui}) structural engineering automation plugin."
                : description.Trim();

            var createdFiles = new List<string>();
            var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

            void Write(string relPath, string content)
            {
                string full = Path.Combine(rootDir, relPath);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, content, utf8NoBom);
                createdFiles.Add(full);
            }

            // 1) Main CSI cPluginContract .csproj (WPF-UI 4.3.0)
            string project = BuildPluginCsproj(cleanName, desc, ui, detectedDll);
            if (template != "summary")
                project = project.Replace("</Project>", """
  <ItemGroup>
    <Page Remove="Review.xaml" />
    <EmbeddedResource Include="Review.xaml" LogicalName="Review.xaml" />
  </ItemGroup>
</Project>
""");
            Write($"{cleanName}.csproj", project);

            // 2) cPlugin.cs — verified CSI cPluginContract entry point
            Write("cPlugin.cs", ui == "NativeWpf" ? BuildNativeWpfEntry(cleanName, desc) : BuildCPluginCs(cleanName, desc, ui));

            // 3) PluginEngine.cs — UI-independent engineering & OAPI logic
            Write("PluginEngine.cs", BuildPluginEngineCs(cleanName));

            // 4) Pure WPF-UI (lepoco/wpfui 4.3.0) Fluent GUI files
            if (ui == "WpfUi")
            {
                Write("ThemeHelper.cs", BuildThemeHelperCs(cleanName));
                Write("MainWindow.xaml", BuildWpfUiMainWindowXaml(cleanName));
                Write("MainWindow.xaml.cs", BuildWpfUiMainWindowCs(cleanName));
            }

            if (template != "summary")
            {
                Write("MainWindow.cs", Kit("Window"));
                Write("MvvmPrimitives.cs", Kit("Commands"));
                Write("Review.cs", Kit("Review"));
                Write("Review.xaml", Kit("Layout"));
                Write("Capture.cs", Kit(template switch { "model-audit" => "Audit", "foundation-results" => "Foundation", _ => "General" }));
            }
            else if (ui == "NativeWpf") Write("MainWindow.cs", BuildNativeWpfWindow(cleanName));

            // 5) Optional standalone WPF launcher for rapid debugging against a live running ETABS/SAFE window
            string? launcherCsproj = null;
            if (includeStandaloneLauncher && ui != "Headless")
            {
                launcherCsproj = Path.Combine(rootDir, "Launcher", $"{cleanName}.Launcher.csproj");
                Write(Path.Combine("Launcher", $"{cleanName}.Launcher.csproj"), BuildLauncherCsproj(cleanName, detectedDll));
                Write(Path.Combine("Launcher", "Program.cs"), BuildLauncherProgramCs(cleanName));
            }

            // 6) README.md with exact Tools -> Add/Show Plugins registration instructions
            Write("README.md", BuildPluginReadme(cleanName, desc, ui, detectedDll));

            string toolPrefix = _product.ProductName.Equals("SAFE", StringComparison.OrdinalIgnoreCase) ? "safe" : "etabs";
            string workspaceDir = Path.GetDirectoryName(rootDir) ?? rootDir;

            return Ok(new
            {
                product = $"CSI {_product.ProductName}",
                plugin_name = cleanName, template, read_only_by_default = true,
                evidence = "Scaffold only. Verify on a dedicated test model. Preview templates do not grant write access or certify a design.",
                ui_framework = ui,
                gui_library = ui == "WpfUi" ? $"{WpfUiCatalogTools.NuGetPackageId} {WpfUiCatalogTools.NuGetVersion} ({WpfUiCatalogTools.SourceRepo})" : ui == "NativeWpf" ? "Microsoft WPF framework controls (window-scoped styled native candidate; no Wpf.Ui dependency)" : "None (Headless)",
                native_host_reload_verified = false,
                native_host_warning = ui == "WpfUi" ? "WPF-UI 4.3.0 metadata collision reproduced on second AssemblyLoadContext; native entry refuses to launch. Use NativeWpf or standalone launcher." : "Native host Tools-menu repeat launch must be tested before publication.",
                output_dir = rootDir,
                plugin_csproj = csprojPath,
                launcher_csproj = launcherCsproj,
                detected_api_dll = detectedDll,
                created_files = createdFiles,
                next_steps = new[]
                {
                    ui == "WpfUi" ? "Use WPF-UI catalog/snippets for standalone views only." : ui == "Headless" ? "Headless: no GUI generated." : "Use MainWindow.cs for styled window-scoped framework controls; do not register global WPF metadata.",
                    $"Implement engineering logic in {Path.Combine(rootDir, "PluginEngine.cs")} using {toolPrefix}_inspect_oapi_dll and {toolPrefix}_inspect_table_schema for verified CSI signatures.",
                    $"Review the generated project and files, then restart the MCP server with --plugin-workspace \"{workspaceDir}\" and --trusted-plugin-project \"{csprojPath}\" (default installer entries do not pass these flags).",
                    $"After restarting with those startup flags, run {toolPrefix}_build_and_verify_plugin(project_path=\"{csprojPath}\") to compile and verify CSI cPluginContract and dependency deployment.",
                    ui == "WpfUi" ? "Do not register this WPF-UI variant in CSI; run the standalone launcher instead." : $"Test the compiled DLL in CSI {_product.ProductName} -> Tools -> Add/Show Plugins on a disposable model; repeat launch and close."
                }
            }, $"Scaffolded native CSI {_product.ProductName} .NET 8 {ui} plugin '{cleanName}' at {rootDir}. Review the project, then restart the server with --plugin-workspace and --trusted-plugin-project before building.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    // =========================================================================
    //  4. BUILD & CSI CONTRACT VERIFIER (WORKS EVEN IN CLAUDE DESKTOP!)
    // =========================================================================

    private static readonly string[] InheritedMsBuildEnvVars =
    {
        "MSBuildSDKsPath",
        "MSBUILD_EXE_PATH",
        "MSBuildExtensionsPath",
        "DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR",
        "DOTNET_MSBUILD_SDK_RESOLVER_SDKS_DIR",
        "DOTNET_MSBUILD_SDK_RESOLVER_SDKS_VER"
    };

    /// <summary>
    /// MSBuild -getResultOutputFile arrived in .NET SDK 8.0.300 (8.0.3xx feature band).
    /// Any .NET SDK >= 8.0.300 (including .NET 9 and .NET 10 SDKs) supports it.
    /// </summary>
    public static bool TryValidateBuildSdkVersion(string? rawVersion, out string? error)
    {
        string trimmed = (rawVersion ?? "").Trim();
        var m = Regex.Match(trimmed, @"^(?<maj>\d+)\.(?<min>\d+)\.(?<pat>\d+)");
        if (!m.Success ||
            !int.TryParse(m.Groups["maj"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int major) ||
            !int.TryParse(m.Groups["min"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int minor) ||
            !int.TryParse(m.Groups["pat"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int patch))
        {
            error = $"Could not parse .NET SDK version '{trimmed}'. build_and_verify_plugin uses MSBuild -getResultOutputFile, which requires .NET SDK 8.0.300+ (or .NET 10 SDK).";
            return false;
        }

        if (major > 8 || (major == 8 && (minor > 0 || patch >= 300)))
        {
            error = null;
            return true;
        }

        error = $"Detected .NET SDK '{trimmed}' is too old for MSBuild -getResultOutputFile. Install .NET SDK 8.0.300+ (or .NET 10 SDK, which is also required to build the MCP server) and ensure 'dotnet --version' selects it.";
        return false;
    }

    private static bool TryCheckBuildSdk(string workingDirectory, out string? detectedVersion, out string? error)
    {
        detectedVersion = null;
        try
        {
            var probe = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = workingDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (string key in InheritedMsBuildEnvVars) probe.Environment.Remove(key);
            probe.ArgumentList.Add("--version");

            using var proc = Process.Start(probe);
            if (proc is null)
            {
                error = "Failed to run 'dotnet --version'. Install .NET SDK 8.0.300+ (or .NET 10 SDK) for MSBuild -getResultOutputFile.";
                return false;
            }
            var outTask = proc.StandardOutput.ReadToEndAsync();
            var errTask = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(15_000))
            {
                try { proc.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                error = "'dotnet --version' timed out. Ensure .NET SDK 8.0.300+ (or .NET 10 SDK) is installed and responsive.";
                return false;
            }
            Task.WaitAll([outTask, errTask], 5_000);
            string stdout = outTask.Result.Trim();
            string stderr = errTask.Result.Trim();
            if (proc.ExitCode != 0)
            {
                string detail = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
                error = $"'dotnet --version' failed (exit {proc.ExitCode}). build_and_verify_plugin uses MSBuild -getResultOutputFile and requires .NET SDK 8.0.300+ (or .NET 10 SDK). {TrimOutput(detail, 300)}";
                return false;
            }
            detectedVersion = stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "";
            return TryValidateBuildSdkVersion(detectedVersion, out error);
        }
        catch (Exception ex)
        {
            error = $"Could not invoke 'dotnet --version' ({ex.Message}). build_and_verify_plugin uses MSBuild -getResultOutputFile and requires .NET SDK 8.0.300+ (or .NET 10 SDK).";
            return false;
        }
    }

    public string BuildAndVerifyPlugin(string projectPath, string configuration = "Release", string? apiDllPath = null, string? targetVersion = null)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(projectPath))
                return Err("project_path (.csproj) is required.");
            string fullCsproj = Path.GetFullPath(projectPath);
            if (!File.Exists(fullCsproj) || !fullCsproj.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                return Err($"Not a valid .csproj file: '{fullCsproj}'.");

            if (!configuration.Equals("Debug", StringComparison.OrdinalIgnoreCase) && !configuration.Equals("Release", StringComparison.OrdinalIgnoreCase))
                return Err("configuration must be Debug or Release.");
            string cfg = configuration.Equals("Debug", StringComparison.OrdinalIgnoreCase) ? "Debug" : "Release";
            string? resolvedDll = ResolveLocalApiDllPath(targetVersion, apiDllPath);
            if (!string.IsNullOrWhiteSpace(targetVersion) && (resolvedDll is null ||
                !string.Equals(resolvedDll, ResolveLocalApiDllPath(targetVersion), StringComparison.OrdinalIgnoreCase)))
                return Err("The requested major version and installed CSI API do not match.");

            if (resolvedDll is null) return Err($"Installed {ApiDllName} missing.");
            string projectDir = Path.GetDirectoryName(fullCsproj)!;
            if (!TryCheckBuildSdk(projectDir, out _, out string? sdkError))
                return Err(sdkError ?? "Installed .NET SDK does not meet the 8.0.300+ minimum for -getResultOutputFile.");
            var clock = Stopwatch.StartNew();
            var psi = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = projectDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (string key in InheritedMsBuildEnvVars) psi.Environment.Remove(key);
            psi.ArgumentList.Add("build");
            psi.ArgumentList.Add(fullCsproj);
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(cfg);
            psi.ArgumentList.Add("--nologo");
            if (!string.IsNullOrEmpty(resolvedDll))
                psi.ArgumentList.Add($"-p:CsiApiDllPath={resolvedDll}");

            // Ask this build for its actual output. Never select a stale DLL from another target.
            string result = Path.Combine(psi.WorkingDirectory, $".sdk-{Guid.NewGuid():N}.json");
            psi.ArgumentList.Add("-t:Build");
            psi.ArgumentList.Add("-getProperty:TargetPath,TargetFramework,PlatformTarget");
            psi.ArgumentList.Add("-getResultOutputFile:" + result);
            string builtDll, target, platform, stdout;
            object[] diagnostics;
            try
            {
                using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start 'dotnet build'.");
                var output = proc.StandardOutput.ReadToEndAsync();
                var error = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(180_000))
                {
                    try { proc.Kill(entireProcessTree:true); } catch (InvalidOperationException) { }
                    return Err("dotnet build timed out after 180 seconds.");
                }
                if (!Task.WaitAll([output,error], 5000)) return Err("Build streams did not close.");
                stdout = output.Result + "\n" + error.Result;
                diagnostics = stdout.Split('\n').Select(l => l.Trim()).Distinct()
                    .Select(l => Regex.Match(l, @"^(?<where>.*?)\s*:?\s*(?<level>error|warning)\s+(?<code>[A-Z]+\d+)\s*:\s*(?<text>.*)$",RegexOptions.IgnoreCase))
                    .Where(m => m.Success).Take(25)
                    .Select(m => (object)new { location = TrimOutput(m.Groups["where"].Value,256), severity = m.Groups["level"].Value,
                        code = m.Groups["code"].Value, message = TrimOutput(m.Groups["text"].Value,512) }).ToArray();
                if (proc.ExitCode != 0)
                    return JsonSerializer.Serialize(new { status="error", error=$"dotnet build failed with exit code {proc.ExitCode}.",
                        build_succeeded=false, diagnostics, suggestion=TrimOutput(stdout,3500), elapsed_ms=clock.ElapsedMilliseconds });
                if (!File.Exists(result)) return Err("Build returned no MSBuild TargetPath evidence. build_and_verify_plugin uses MSBuild -getResultOutputFile, which requires .NET SDK 8.0.300+ (or .NET 10 SDK).");
                using var doc = JsonDocument.Parse(File.ReadAllText(result));
                var properties = doc.RootElement.GetProperty("Properties");
                builtDll = properties.GetProperty("TargetPath").GetString()!;
                target = properties.GetProperty("TargetFramework").GetString()!;
                platform = properties.GetProperty("PlatformTarget").GetString()!;
                if (!Path.IsPathFullyQualified(builtDll) || !Path.GetExtension(builtDll).Equals(".dll", StringComparison.OrdinalIgnoreCase) ||
                    !File.Exists(builtDll) || !Path.GetFullPath(builtDll).StartsWith(psi.WorkingDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    return Err("Missing or out-of-project TargetPath. No fallback DLL was inspected.");
            }
            finally { if (File.Exists(result)) File.Delete(result); }

            bool expectsWpfUi = File.ReadAllText(fullCsproj).Contains("WPF-UI", StringComparison.OrdinalIgnoreCase);
            var verification = VerifyCompiledPluginDll(builtDll, resolvedDll, expectsWpfUi);
            bool allPass = verification.HasCPluginContract && verification.HasMainMethod && verification.HasInfoMethod &&
                           verification.HasDepsJson && verification.Is64BitCompatible && !verification.RedistributedProprietaryCsiDll &&
                           verification.TargetFramework == ".NETCoreApp,Version=v8.0" && target.StartsWith("net8.0-windows", StringComparison.OrdinalIgnoreCase) &&
                           platform.Equals("x64",StringComparison.OrdinalIgnoreCase) && verification.MissingDependencies.Length == 0 &&
                           !verification.HasWpfUiDeployed && !expectsWpfUi;

            return Ok(new
            {
                build_succeeded = true,
                plugin_dll_path = builtDll, configuration = cfg, target, platform, diagnostics, elapsed_ms = clock.ElapsedMilliseconds,
                sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(builtDll))),
                inspected_api = resolvedDll, api_version = FileVersionInfo.GetVersionInfo(resolvedDll).FileVersion,
                contract_verification = verification,
                ready_for_csi_tools_menu = allPass && !expectsWpfUi,
                native_host_runtime_verified = false,
                native_host_warning = expectsWpfUi ? "WPF-UI 4.3.0 cross-context metadata collision reproduced. Standalone only; not native-menu ready." : "Compile/contract checks only; native host repeat-launch verification required.",
                registration_steps = !allPass ? new[] { "Do not register. Review framework, contract, platform, dependencies and build diagnostics." } : new[]
                {
                    $"Open CSI {_product.ProductName} (v22/v23/v24).",
                    "Go to Tools -> Add/Show Plugins...",
                    $"Click Browse and select: {builtDll}",
                    "Verify Info, click Add, and test repeated launch/close in a disposable model. Compile checks are not native runtime proof."
                },
                build_output = TrimOutput(stdout, 1200)
            }, allPass
                ? $"Build & CSI {_product.ProductName} cPluginContract verification PASSED (runtime not tested): {builtDll}"
                : $"Build succeeded, but CSI plugin contract checks reported warnings/issues on {builtDll}.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    // =========================================================================
    //  5. VERIFIED CSI + WPF-UI PLUGIN DEVELOPMENT GUIDE
    // =========================================================================

    public string GetPluginDevGuide()
    {
        bool isSafe = _product.ProductName.Equals("SAFE", StringComparison.OrdinalIgnoreCase);
        return Ok(new
        {
            product = $"CSI {_product.ProductName}",
            api_dll = ApiDllName,
            api_namespace = ApiNamespace,
            verified_dll_target_framework = ".NETStandard,Version=v2.0",
            gui_frameworks = new
            {
                name = "NativeWpf (styled framework-only WPF) recommended for native; WPF UI for standalone only",
                reload_risk = "WPF-UI 4.3.0 metadata collision on second isolated load reproduced; native variant deliberately blocked. NativeWpf needs actual host repeat-launch verification.",
                issue = "https://github.com/lepoco/wpfui/issues/1727",
                repo = WpfUiCatalogTools.SourceRepo,
                nuget = $"{WpfUiCatalogTools.NuGetPackageId} {WpfUiCatalogTools.NuGetVersion}",
                xaml_namespace = WpfUiCatalogTools.XamlNamespace,
                removed_gui_frameworks = new[] { "WinForms (removed)", "Unstyled raw WPF (removed)" },
                no_app_xaml_rule = "Inside CSI host processes, Application.Current may be null. NativeWpf uses only window-scoped resources and framework controls, without global custom WPF metadata or compiled pack URI lookup. Standalone WpfUi uses its scoped dictionaries."
            },
            templates = new[] { "summary", isSafe ? "foundation-results" : "model-audit", "results", "dashboard", "report", "loads", "modification", "design", "optimization" },
            template_notes = "loads, modification, design, and optimization only list model data (read-only inventory starters; they do not generate loads, modify models, design members, or optimize). results, dashboard, and report are read-only previews.",
            workspace = "Start with --plugin-workspace <dir> to scaffold into a new subdirectory (default installers omit it). Review the project, then restart the server with --plugin-workspace <dir> and --trusted-plugin-project <csproj> before calling build_and_verify_plugin.",
            minimum_dotnet_sdk = "build_and_verify_plugin uses MSBuild -getResultOutputFile (minimum .NET SDK 8.0.300+; .NET 10 SDK, which is required to build the MCP server itself, also covers it).",
            discovery = "inspect_oapi_dll(query,version,library,offset) ranks installed symbols. Use product or common. Match table versions and display scope before reading rows.",
            recommended_plugin_target = "net8.0-windows (x64) with <UseWPF>true</UseWPF>, <EnableDynamicLoading>true</EnableDynamicLoading>, and <CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>",
            mandatory_plugin_contract = new
            {
                class_name = "public class cPlugin : cPluginContract",
                methods = new[]
                {
                    "public int Info(ref string Text) // returns 0",
                    $"public void Main(ref {ApiNamespace}.cSapModel SapModel, ref {ApiNamespace}.cPluginCallback ISapPlugin)"
                },
                lifecycle_rule = "Native plugin must call ISapPlugin.Finish once per invocation: 0 on successful close, 1 on startup failure. Never close the CSI application."
            },
            critical_csproj_rules = new[]
            {
                "<Platforms>x64</Platforms> and <PlatformTarget>x64</PlatformTarget> (CSI ETABS & SAFE are 64-bit only).",
                "<EnableDynamicLoading>true</EnableDynamicLoading> + <CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies> so required dependencies and .deps.json are deployed beside your plugin DLL.",
                $"<Reference Include=\"{ApiNamespace}\"><Private>false</Private></Reference> — NEVER copy/redistribute proprietary {ApiDllName}."
            },
            verified_oapi_pitfalls = isSafe
                ? new[]
                {
                    "Running COM ProgID for SAFE v20–v24 is 'CSI.SAFE.API.ETABSObject' (NOT SAFEObject); helper is 'SAFEv1.Helper'.",
                    "PropAreaSpring.SetAreaSpringProp NonlinearOption3: 0 = Linear, 1 = CompressionOnly (for soil!), 2 = TensionOnly.",
                    "eSlabType: Slab=0, Drop=1, Stiff_DO_NOT_USE=2, Ribbed=3, Waffle=4, Mat=5, Footing=6; eShellType.Membrane = 3 (NOT 5).",
                    "DesignConcreteSlab.GetSummaryResultsFlexureAndShear takes 15 ref array arguments; run StartSlabDesign() first."
                }
                : new[]
                {
                    "Running COM ProgID for ETABS v22–v24 is 'CSI.ETABS.API.ETABSObject'; helper is 'ETABSv1.Helper'.",
                    "FrameObj.SetModifiers takes 8 doubles: [Area, As2, As3, Torsion, I22, I33, Mass, Weight] (I22=index 4, I33=index 5).",
                    "AreaObj.SetModifiers takes 10 doubles: [F11, F22, F12, M11, M22, M12, V13, V23, Mass, Weight].",
                    "eShellType.Membrane = 3 (NOT 5); ResponseSpectrum.SetLoads uses 'U1'/'U2' with 0 deg angle (do not rotate U2 by 90 deg)."
                },
            recommended_ai_workflow = new[]
            {
                "1) Call inspect_oapi_dll to verify exact C# signatures on the local installed CSI DLL.",
                "2) Call inspect_table_schema on the user's open model to verify exact DatabaseTables field keys and units.",
                "3) For native use styled framework-only WPF. WPF-UI catalog and snippets apply to standalone only.",
                "4) Call scaffold_native_plugin (defaults to NativeWpf) for a .NET 8 native candidate with optional standalone launcher.",
                "5) Implement pure engineering calculations in PluginEngine.cs and use MainWindow.cs for native window controls.",
                "6) Compile and check contract, then verify repeated launch/close in the actual CSI host with a disposable model. Build checks alone are not runtime verification."
            }
        }, $"CSI {_product.ProductName} NativeWpf .NET 8 plugin development guide.");
    }

    // =========================================================================
    //  CONTRACT REFLECTION VERIFIER
    // =========================================================================

    private sealed record PluginContractReport(
        bool HasCPluginClass,
        bool HasCPluginContract,
        bool HasMainMethod,
        bool HasInfoMethod,
        bool HasDepsJson,
        bool Is64BitCompatible,
        bool HasWpfUiDeployed,
        bool RedistributedProprietaryCsiDll,
        string? PluginClassFullName,
        List<string> Warnings, string? TargetFramework, string[] Dependencies, string[] MissingDependencies);

    private PluginContractReport VerifyCompiledPluginDll(string builtDll, string? csiApiDllPath, bool expectsWpfUi)
    {
        var warnings = new List<string>();
        string outDir = Path.GetDirectoryName(builtDll)!;
        bool hasDeps = File.Exists(Path.ChangeExtension(builtDll, ".deps.json"));
        if (!hasDeps) warnings.Add("Missing .deps.json — add <EnableDynamicLoading>true</EnableDynamicLoading> to .csproj.");

        bool hasWpfUi = File.Exists(Path.Combine(outDir, "Wpf.Ui.dll"));
        if (expectsWpfUi && !hasWpfUi)
            warnings.Add("Wpf.Ui.dll was not copied to output directory — add <CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>.");

        bool redistributedCsi = new[] { "ETABSv1.dll", "SAFEv1.dll", "CSiAPIv1.dll" }.Any(n => File.Exists(Path.Combine(outDir,n)));
        if (redistributedCsi) warnings.Add($"Proprietary {ApiDllName} was copied to output directory — set <Private>false</Private> on the Reference.");

        var alc = new PluginVerifyLoadContext(outDir, csiApiDllPath);
        try
        {
            using var pluginStream = new MemoryStream(File.ReadAllBytes(builtDll));
            Assembly asm = alc.LoadFromStream(pluginStream);
            asm.ManifestModule.GetPEKind(out PortableExecutableKinds peKind, out ImageFileMachine machine);
            bool is64Ok = !peKind.HasFlag(PortableExecutableKinds.Required32Bit) && machine == ImageFileMachine.AMD64;
            string? framework = asm.GetCustomAttribute<System.Runtime.Versioning.TargetFrameworkAttribute>()?.FrameworkName;
            var refs = asm.GetReferencedAssemblies().Select(n => n.Name!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (hasDeps)
            {
                using var deps = JsonDocument.Parse(File.ReadAllText(Path.ChangeExtension(builtDll,".deps.json")));
                foreach (var target in deps.RootElement.GetProperty("targets").EnumerateObject())
                foreach (var package in target.Value.EnumerateObject())
                if (package.Value.TryGetProperty("runtime",out var runtime))
                foreach (var asset in runtime.EnumerateObject())
                    if (asset.Name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)) refs.Add(Path.GetFileNameWithoutExtension(asset.Name));
            }
            hasWpfUi |= refs.Contains("Wpf.Ui");
            if (hasWpfUi) warnings.Add("WPF-UI present or referenced. Native reload collision risk.");
            var missing = refs.Where(n => n != ApiNamespace && !n.StartsWith("System.",StringComparison.Ordinal) &&
                n is not ("System" or "mscorlib" or "netstandard" or "Microsoft.CSharp" or "PresentationFramework" or "PresentationCore" or "WindowsBase" or "System.Xaml" or "Microsoft.Win32.Primitives" or "Microsoft.Win32.Registry") &&
                !File.Exists(Path.Combine(outDir,n+".dll"))).Order().ToArray();
            foreach (var n in missing) warnings.Add($"Missing managed dependency: {n}.dll");
            if (!is64Ok) warnings.Add("Compiled DLL does not target AMD64; CSI ETABS/SAFE require x64 (<PlatformTarget>x64</PlatformTarget>).");

            Type[] loadableTypes;
            try
            {
                loadableTypes = asm.GetTypes();
            }
            catch (ReflectionTypeLoadException rtle)
            {
                loadableTypes = rtle.Types.Where(t => t is not null).Cast<Type>().ToArray();
            }

            var candidates = loadableTypes.Where(t => t.IsPublic && t.IsClass && t.Name == "cPlugin" &&
                !t.IsAbstract && !t.ContainsGenericParameters && t.GetConstructor(Type.EmptyTypes) != null).ToArray();
            var plugin = candidates.Length == 1 ? candidates[0] : null;
            if (plugin is null) warnings.Add("Expected exactly one public concrete cPlugin with a public default constructor.");
            var api = alc.LoadFromAssemblyName(AssemblyName.GetAssemblyName(csiApiDllPath!));
            var contract = api.GetType(ApiNamespace + ".cPluginContract", throwOnError:true)!;
            bool hasContract = plugin != null && contract.IsAssignableFrom(plugin);
            if (!hasContract) warnings.Add($"Missing installed {contract.FullName} implementation.");
            bool Implements(string method)
            {
                if (!hasContract) return false;
                var map = plugin!.GetInterfaceMap(contract);
                int i = Array.FindIndex(map.InterfaceMethods, m => m.Name == method);
                return i >= 0 && map.TargetMethods[i].IsPublic && map.TargetMethods[i].Name == method;
            }
            bool main = Implements("Main"), info = Implements("Info");
            if (!main || !info) warnings.Add("Implement the public Main and Info members of the installed interface implicitly.");
            return new PluginContractReport(plugin != null, hasContract, main, info, hasDeps, is64Ok, hasWpfUi, redistributedCsi,
                plugin?.FullName, warnings, framework, refs.Order().ToArray(), missing);
        }
        finally
        {
            alc.Unload();
        }
    }

    private sealed class PluginVerifyLoadContext : AssemblyLoadContext
    {
        private readonly string _pluginDir;
        private readonly string? _csiApiDllPath;

        public PluginVerifyLoadContext(string pluginDir, string? csiApiDllPath)
            : base($"Verify_{Guid.NewGuid():N}", isCollectible: true)
        {
            _pluginDir = pluginDir;
            _csiApiDllPath = csiApiDllPath;
        }

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (_csiApiDllPath is not null &&
                string.Equals(assemblyName.Name, Path.GetFileNameWithoutExtension(_csiApiDllPath), StringComparison.OrdinalIgnoreCase) &&
                File.Exists(_csiApiDllPath))
            {
                using var ms = new MemoryStream(File.ReadAllBytes(_csiApiDllPath));
                return LoadFromStream(ms);
            }

            string local = Path.Combine(_pluginDir, (assemblyName.Name ?? "") + ".dll");
            if (!File.Exists(local)) return null;
            using var localMs = new MemoryStream(File.ReadAllBytes(local));
            return LoadFromStream(localMs);
        }
    }

    // =========================================================================
    //  PURE WPF-UI (lepoco/wpfui 4.3.0) CSI PLUGIN TEMPLATE GENERATORS
    // =========================================================================

    private string BuildPluginCsproj(string name, string desc, string ui, string? detectedDll)
    {
        bool isGui = ui != "Headless";
        string wpfProps = isGui
            ? "    <UseWPF>true</UseWPF>\n    <CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>\n"
            : "";
        string wpfPkg = ui == "WpfUi"
            ? $"""

  <ItemGroup>
    <!-- WPF UI (https://github.com/lepoco/wpfui, MIT) — standalone GUI only; native host repeat-load unsupported -->
    <PackageReference Include="{WpfUiCatalogTools.NuGetPackageId}" Version="{WpfUiCatalogTools.NuGetVersion}" />
  </ItemGroup>
"""
            : "";

        var hintLines = new StringBuilder();
        hintLines.AppendLine("    <CsiApiDllPath Condition=\"'$(CsiApiDllPath)' != ''\">$(CsiApiDllPath)</CsiApiDllPath>");
        if (!string.IsNullOrEmpty(detectedDll))
            hintLines.AppendLine($"    <CsiApiDllPath Condition=\"'$(CsiApiDllPath)' == '' and Exists('{detectedDll}')\">{detectedDll}</CsiApiDllPath>");
        foreach (int ver in _product.KnownMajorVersions)
        {
            string p = $@"C:\Program Files\Computers and Structures\{_product.FolderPrefix} {ver}\{ApiDllName}";
            if (!string.Equals(p, detectedDll, StringComparison.OrdinalIgnoreCase))
                hintLines.AppendLine($"    <CsiApiDllPath Condition=\"'$(CsiApiDllPath)' == '' and Exists('{p}')\">{p}</CsiApiDllPath>");
        }

        return $"""
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0-windows</TargetFramework>
{wpfProps}    <EnableDynamicLoading>true</EnableDynamicLoading>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <Platforms>x64</Platforms>
    <PlatformTarget>x64</PlatformTarget>
    <AssemblyName>{name}</AssemblyName>
    <RootNamespace>{name}</RootNamespace>
    <Description>{EscapeXml(desc)}</Description>
    <Version>1.0.0</Version>
{hintLines.ToString().TrimEnd()}
  </PropertyGroup>{wpfPkg}

  <ItemGroup>
    <!-- Never copy/redistribute proprietary CSI {ApiDllName}; CSI loads it from its own installation directory. -->
    <Reference Include="{ApiNamespace}">
      <HintPath>$(CsiApiDllPath)</HintPath>
      <Private>false</Private>
    </Reference>
  </ItemGroup>

  <ItemGroup>
    <Compile Remove="Launcher\**\*.cs" />
    <Page Remove="Launcher\**\*.xaml" />
    <None Remove="Launcher\**" />
  </ItemGroup>
</Project>
""";
    }

    private string BuildCPluginCs(string name, string desc, string ui)
    {
        if (ui == "Headless")
        {
            return $$"""
using System;
using {{ApiNamespace}};

namespace {{name}};

/// <summary>
/// Native CSI {{_product.ProductName}} headless plugin entry point (Tools -> Add/Show Plugins).
/// </summary>
public class cPlugin : cPluginContract
{
    public int Info(ref string Text)
    {
        Text = "{{EscapeCSharp(name)}} — {{EscapeCSharp(desc)}}";
        return 0;
    }

    public void Main(ref cSapModel SapModel, ref cPluginCallback ISapPlugin)
    {
        int exitCode = 0;
        try
        {
            var engine = new PluginEngine(SapModel);
            _ = engine.CollectModelSummary();
        }
        catch
        {
            exitCode = 1;
        }
        finally
        {
            try { ISapPlugin?.Finish(exitCode); } catch { }
        }
    }
}
""";
        }

        return $$"""
using System;
using System.Windows;
using {{ApiNamespace}};

namespace {{name}};

/// <summary>
/// WPF-UI 4.3.0 compatibility entry; native host use intentionally disabled.
/// Verified against {{ApiDllName}} cPluginContract.
/// </summary>
public class cPlugin : cPluginContract
{
    public int Info(ref string Text)
    {
        Text = "{{EscapeCSharp(name)}} — {{EscapeCSharp(desc)}}";
        return 0;
    }

    public void Main(ref cSapModel SapModel, ref cPluginCallback ISapPlugin)
    {
        try
        {
            MessageBox.Show("WPF-UI 4.3.0 native repeat-load is blocked: framework TextBlock metadata is registered globally. Use NativeWpf for CSI Tools-menu testing or the standalone launcher.", "{{EscapeCSharp(name)}}", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { try { ISapPlugin?.Finish(1); } catch { } }
    }
}
""";
    }

    private string BuildPluginEngineCs(string name) => $$"""
using System;
using System.Collections.Generic;
using {{ApiNamespace}};

namespace {{name}};

public sealed record ModelSummary(
    string ProgramVersion,
    string ModelFile,
    string PresentUnits,
    bool IsLocked,
    int PointCount,
    int FrameCount,
    int AreaCount,
    int LoadCaseCount);

public sealed record PropertyRow(string Property, string Value);

/// <summary>
/// Core engineering and CSI {{_product.ProductName}} OAPI logic — strictly decoupled from WPF-UI
/// so structural calculations can be independently unit-tested and audited.
/// </summary>
public sealed class PluginEngine
{
    private readonly cSapModel _sapModel;

    public PluginEngine(cSapModel sapModel) =>
        _sapModel = sapModel ?? throw new ArgumentNullException(nameof(sapModel));

    public ModelSummary CollectModelSummary()
    {
        string ver = "";
        double verNum = 0;
        int versionStatus = _sapModel.GetVersion(ref ver, ref verNum);
        if (versionStatus != 0)
            throw new InvalidOperationException($"CSI GetVersion returned code {versionStatus}.");

        string file = _sapModel.GetModelFilename(true) ?? "(unsaved)";
        string units = _sapModel.GetPresentUnits().ToString();
        bool locked = _sapModel.GetModelIsLocked();

        int nPts = _sapModel.PointObj.Count();
        int nFrm = _sapModel.FrameObj.Count();
        int nArea = _sapModel.AreaObj.Count();
        int nCases = _sapModel.LoadCases.Count();

        return new ModelSummary(
            string.IsNullOrWhiteSpace(ver) ? verNum.ToString("0.##") : ver,
            string.IsNullOrWhiteSpace(file) ? "(unsaved)" : file,
            units, locked, nPts, nFrm, nArea, nCases);
    }

    public (string[] Fields, List<Dictionary<string, string>> Rows) ReadDatabaseTable(string tableKey, string groupName = "")
    {
        string[] fieldKeyList = Array.Empty<string>();
        int tableVersion = 0;
        string[] fieldsIncluded = Array.Empty<string>();
        int numRecords = 0;
        string[] tableData = Array.Empty<string>();

        int ret = _sapModel.DatabaseTables.GetTableForDisplayArray(
            tableKey, ref fieldKeyList, groupName, ref tableVersion,
            ref fieldsIncluded, ref numRecords, ref tableData);
        if (ret != 0)
            throw new InvalidOperationException($"DatabaseTables.GetTableForDisplayArray('{tableKey}') returned code {ret}.");

        var rows = new List<Dictionary<string, string>>(numRecords);
        if (numRecords == 0) return (fieldsIncluded, rows);
        if (fieldsIncluded.Length == 0 || (long)numRecords * fieldsIncluded.Length != tableData.LongLength)
            throw new InvalidOperationException($"CSI returned incomplete data for table '{tableKey}'.");

        for (int r = 0; r < numRecords; r++)
        {
            var dict = new Dictionary<string, string>(fieldsIncluded.Length, StringComparer.OrdinalIgnoreCase);
            for (int c = 0; c < fieldsIncluded.Length; c++)
            {
                int idx = r * fieldsIncluded.Length + c;
                if (string.IsNullOrWhiteSpace(fieldsIncluded[c]) || !dict.TryAdd(fieldsIncluded[c], tableData[idx]))
                    throw new InvalidOperationException($"CSI returned missing or duplicate field names for table '{tableKey}'.");
            }
            rows.Add(dict);
        }
        return (fieldsIncluded, rows);
    }
}
""";

    private string BuildThemeHelperCs(string name) => $$"""
using System.Windows;
using System.Windows.Media;
using Wpf.Ui.Appearance;
using Wpf.Ui.Markup;

namespace {{name}};

/// <summary>
/// Official lepoco/wpfui Window-level resource injection pattern (from Wpf.Ui.Demo.SetResources.Simple).
/// Required for native CSI ETABS/SAFE plugins where Application.Current may be null (no App.xaml).
/// </summary>
public static class ThemeHelper
{
    public static void ApplyTo(FrameworkElement root, ApplicationTheme theme = ApplicationTheme.Dark)
    {
        root.Resources.MergedDictionaries.Clear();
        root.Resources.MergedDictionaries.Add(new ThemesDictionary { Theme = theme });
        root.Resources.MergedDictionaries.Add(new ControlsDictionary());
        bool dark = theme == ApplicationTheme.Dark;
        bool highContrast = SystemParameters.HighContrast;
        root.Resources["SummaryBackgroundBrush"] = highContrast ? SystemColors.WindowBrush : CreateBrush(dark ? "#171A20" : "#F5F7FA");
        root.Resources["SummarySurfaceBrush"] = highContrast ? SystemColors.ControlBrush : CreateBrush(dark ? "#252A34" : "#FFFFFF");
        root.Resources["SummaryTextBrush"] = highContrast ? SystemColors.WindowTextBrush : CreateBrush(dark ? "#F5F7FA" : "#1A2433");
        root.Resources["SummaryBorderBrush"] = highContrast ? SystemColors.WindowTextBrush : CreateBrush(dark ? "#8492A6" : "#5D6B7C");
        root.Resources["SummaryPrimaryBrush"] = highContrast ? SystemColors.ControlBrush : CreateBrush(dark ? "#86BAFF" : "#245DAA");
        root.Resources["SummaryPrimaryTextBrush"] = highContrast ? SystemColors.ControlTextBrush : CreateBrush(dark ? "#0D2444" : "#FFFFFF");
    }

    private static Brush CreateBrush(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)!);
        brush.Freeze();
        return brush;
    }
}
""";

    private string BuildWpfUiMainWindowXaml(string name) => $$"""
<ui:FluentWindow
    x:Class="{{name}}.MainWindow"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
    xmlns:ui="{{WpfUiCatalogTools.XamlNamespace}}"
    Title="{{EscapeXml(name)}} — CSI {{_product.ProductName}}"
    Width="980"
    Height="640"
    MinWidth="430"
    MinHeight="440"
    ExtendsContentIntoTitleBar="True"
    WindowBackdropType="Mica"
    WindowStartupLocation="CenterScreen">
    <Grid Background="{DynamicResource SummaryBackgroundBrush}">
        <Grid.RowDefinitions>
            <RowDefinition Height="Auto" />
            <RowDefinition Height="*" />
        </Grid.RowDefinitions>

        <ui:TitleBar
            Grid.Row="0"
            Title="{{EscapeXml(name)}} — CSI {{_product.ProductName}} Fluent Plugin"
            ShowMaximize="True"
            ShowMinimize="True" />

        <Grid Grid.Row="1" Margin="16,8,16,16">
            <Grid.RowDefinitions>
                <RowDefinition Height="Auto" />
                <RowDefinition Height="Auto" />
                <RowDefinition Height="Auto" />
                <RowDefinition Height="*" />
            </Grid.RowDefinitions>

            <!-- Action & Theme Toolbar -->
            <WrapPanel Grid.Row="0" Margin="0,0,0,12">
                <StackPanel Orientation="Horizontal" Margin="0,0,12,4">
                    <ui:Button
                        x:Name="RefreshButton"
                        AutomationProperties.Name="Refresh active model summary"
                        Content="Refresh Model"
                        Appearance="Primary"
                        Background="{DynamicResource SummaryPrimaryBrush}"
                        Foreground="{DynamicResource SummaryPrimaryTextBrush}"
                        BorderBrush="{DynamicResource SummaryBorderBrush}"
                        Icon="{ui:SymbolIcon ArrowClockwise24}"
                        Click="RefreshButton_Click"
                        Margin="0,0,8,0" />
                    <ui:Button
                        x:Name="ExportButton"
                        AutomationProperties.Name="Export model summary to CSV"
                        IsEnabled="False"
                        Content="Export CSV"
                        Appearance="Secondary"
                        Background="{DynamicResource SummarySurfaceBrush}"
                        Foreground="{DynamicResource SummaryTextBrush}"
                        BorderBrush="{DynamicResource SummaryBorderBrush}"
                        Icon="{ui:SymbolIcon ArrowExport24}"
                        Click="ExportCsvButton_Click" />
                </StackPanel>
                <StackPanel Orientation="Horizontal" Margin="0,0,0,4">
                    <ui:ToggleSwitch
                        x:Name="ThemeToggle"
                        AutomationProperties.Name="Dark appearance"
                        IsChecked="True"
                        OnContent="Dark"
                        OffContent="Light"
                        Checked="ThemeToggle_Changed"
                        Unchecked="ThemeToggle_Changed" />
                </StackPanel>
            </WrapPanel>

            <!-- Status InfoBar -->
            <ui:InfoBar
                x:Name="StatusBanner"
                AutomationProperties.LiveSetting="Polite"
                Grid.Row="1"
                Title="CSI {{_product.ProductName}} Session"
                Message="Loading active model summary..."
                Severity="Informational"
                IsOpen="True"
                IsClosable="False"
                Margin="0,0,0,12" />

            <!-- Engineering KPI Cards -->
            <UniformGrid Grid.Row="2" Columns="2" Margin="0,0,0,12">
                <Border Padding="8,5" Margin="0,0,6,6" CornerRadius="5" Background="{DynamicResource SummarySurfaceBrush}">
                    <StackPanel>
                        <ui:TextBlock Text="Points / Joints" FontTypography="Caption" Foreground="{DynamicResource SummaryTextBrush}" />
                        <ui:TextBlock x:Name="KpiPoints" Text="—" FontTypography="Subtitle" Foreground="{DynamicResource SummaryTextBrush}" />
                    </StackPanel>
                </Border>
                <Border Padding="8,5" Margin="0,0,6,6" CornerRadius="5" Background="{DynamicResource SummarySurfaceBrush}">
                    <StackPanel>
                        <ui:TextBlock Text="Frames" FontTypography="Caption" Foreground="{DynamicResource SummaryTextBrush}" />
                        <ui:TextBlock x:Name="KpiFrames" Text="—" FontTypography="Subtitle" Foreground="{DynamicResource SummaryTextBrush}" />
                    </StackPanel>
                </Border>
                <Border Padding="8,5" Margin="0,0,6,6" CornerRadius="5" Background="{DynamicResource SummarySurfaceBrush}">
                    <StackPanel>
                        <ui:TextBlock Text="Areas / Slabs" FontTypography="Caption" Foreground="{DynamicResource SummaryTextBrush}" />
                        <ui:TextBlock x:Name="KpiAreas" Text="—" FontTypography="Subtitle" Foreground="{DynamicResource SummaryTextBrush}" />
                    </StackPanel>
                </Border>
                <Border Padding="8,5" Margin="0,0,6,6" CornerRadius="5" Background="{DynamicResource SummarySurfaceBrush}">
                    <StackPanel>
                        <ui:TextBlock Text="Load Cases" FontTypography="Caption" Foreground="{DynamicResource SummaryTextBrush}" />
                        <ui:TextBlock x:Name="KpiCases" Text="—" FontTypography="Subtitle" Foreground="{DynamicResource SummaryTextBrush}" />
                    </StackPanel>
                </Border>
            </UniformGrid>

            <!-- Engineering Summary DataGrid -->
            <ui:DataGrid
                x:Name="SummaryGrid"
                Grid.Row="3"
                AutomationProperties.Name="Read-only model summary"
                AutoGenerateColumns="False"
                IsReadOnly="True"
                CanUserSortColumns="True">
                <ui:DataGrid.Columns>
                    <DataGridTextColumn Header="Property" Binding="{Binding Property}" Width="165" />
                    <DataGridTextColumn Header="Value" Binding="{Binding Value}" Width="*" MinWidth="120" />
                </ui:DataGrid.Columns>
            </ui:DataGrid>
        </Grid>
    </Grid>
</ui:FluentWindow>
""";

    private string BuildWpfUiMainWindowCs(string name) => $$"""
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using {{ApiNamespace}};

namespace {{name}};

public partial class MainWindow : FluentWindow
{
    private readonly Func<ModelSummary> _readSummary;
    private readonly cPluginCallback? _pluginCallback;
    private List<PropertyRow> _currentRows = new();
    private bool _busy;

    public MainWindow(cSapModel sapModel, cPluginCallback? pluginCallback)
        : this(new PluginEngine(sapModel).CollectModelSummary, pluginCallback) { }

    internal MainWindow(Func<ModelSummary> readSummary, cPluginCallback? pluginCallback)
    {
        _readSummary = readSummary;
        _pluginCallback = pluginCallback;

        // Inject WPF-UI Fluent resources BEFORE InitializeComponent (works inside CSI host without App.xaml).
        ThemeHelper.ApplyTo(this, ApplicationTheme.Dark);
        InitializeComponent();

        Loaded += async (_, _) => await LoadSummaryAsync();
        Closed += (_, _) =>
        {
            try { _pluginCallback?.Finish(0); } catch { }
        };
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await LoadSummaryAsync();

    private void ThemeToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        bool dark = ThemeToggle.IsChecked == true;
        ThemeHelper.ApplyTo(this, dark ? ApplicationTheme.Dark : ApplicationTheme.Light);
    }

    private void ExportCsvButton_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Filter = "CSV files (*.csv)|*.csv",
            FileName = "{{EscapeCSharp(name)}}_Summary.csv",
            DefaultExt = ".csv",
            AddExtension = true
        };
        if (!ExportButton.IsEnabled || dlg.ShowDialog(this) != true) return;
        if (!string.Equals(Path.GetExtension(dlg.FileName), ".csv", StringComparison.OrdinalIgnoreCase))
        {
            StatusBanner.Severity = InfoBarSeverity.Warning;
            StatusBanner.Title = "CSV export not saved";
            StatusBanner.Message = "Choose a filename ending in .csv.";
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine("Property,Value");
        foreach (var row in _currentRows)
            sb.AppendLine($"\"{row.Property.Replace("\"", "\"\"")}\",\"{row.Value.Replace("\"", "\"\"")}\"");
        try { File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(false)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusBanner.Severity = InfoBarSeverity.Error;
            StatusBanner.Title = "Could not write CSV";
            StatusBanner.Message = ex.Message;
            return;
        }

        StatusBanner.Severity = InfoBarSeverity.Success;
        StatusBanner.Title = "Exported CSV";
        StatusBanner.Message = dlg.FileName;
    }

    private async Task LoadSummaryAsync()
    {
        if (_busy) return;
        _busy = true;
        RefreshButton.IsEnabled = false;
        ExportButton.IsEnabled = false;
        _currentRows = new();
        SummaryGrid.ItemsSource = null;
        KpiPoints.Text = KpiFrames.Text = KpiAreas.Text = KpiCases.Text = "-";
        StatusBanner.Severity = InfoBarSeverity.Informational;
        StatusBanner.Title = "Reading active model";
        StatusBanner.Message = "Read-only CSI query. In-progress CSI calls cannot be cancelled.";
        try
        {
            // Let WPF paint the busy state. The vendor COM call stays on its owning STA.
            await Dispatcher.Yield(DispatcherPriority.Background);
            if (!IsLoaded) return;
            var s = _readSummary();
            KpiPoints.Text = s.PointCount.ToString();
            KpiFrames.Text = s.FrameCount.ToString();
            KpiAreas.Text = s.AreaCount.ToString();
            KpiCases.Text = s.LoadCaseCount.ToString();

            _currentRows = new List<PropertyRow>
            {
                new("CSI {{_product.ProductName}} Version", s.ProgramVersion),
                new("Active Model", s.ModelFile),
                new("Present Units", s.PresentUnits),
                new("Model Locked", s.IsLocked ? "Yes" : "No"),
                new("Points / Joints", s.PointCount.ToString()),
                new("Frames", s.FrameCount.ToString()),
                new("Areas / Slabs", s.AreaCount.ToString()),
                new("Load Cases", s.LoadCaseCount.ToString())
            };
            SummaryGrid.ItemsSource = _currentRows;
            ExportButton.IsEnabled = true;

            StatusBanner.Severity = InfoBarSeverity.Success;
            StatusBanner.Title = $"Connected to CSI {{_product.ProductName}} {s.ProgramVersion}";
            StatusBanner.Message = $"Read-only | Units: {s.PresentUnits} | Full model path in the table.";
        }
        catch (Exception ex)
        {
            StatusBanner.Severity = InfoBarSeverity.Error;
            StatusBanner.Title = "Could not read CSI model";
            StatusBanner.Message = ex.Message;
        }
        finally
        {
            _busy = false;
            RefreshButton.IsEnabled = true;
        }
    }
}
""";

    private string BuildLauncherCsproj(string name, string? detectedDll)
    {
        string fallbackDll = detectedDll ?? $@"C:\Program Files\Computers and Structures\{_product.FolderPrefix} {_product.KnownMajorVersions[0]}\{ApiDllName}";
        return $"""
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net8.0-windows</TargetFramework>
    <UseWPF>true</UseWPF>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <Platforms>x64</Platforms>
    <PlatformTarget>x64</PlatformTarget>
    <CsiApiDllPath Condition="'$(CsiApiDllPath)' == ''">{fallbackDll}</CsiApiDllPath>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\{name}.csproj" AdditionalProperties="CsiApiDllPath=$(CsiApiDllPath)" />
    <Reference Include="{ApiNamespace}">
      <HintPath>$(CsiApiDllPath)</HintPath>
      <Private>false</Private>
    </Reference>
  </ItemGroup>
</Project>
""";
    }

    private string BuildLauncherProgramCs(string name) => $$"""
using System;
using System.IO;
using System.Reflection;
using System.Windows;
using {{ApiNamespace}};

namespace {{name}}.Launcher;

/// <summary>
/// Rapid-debug standalone WPF-UI launcher: attaches directly to your running CSI {{_product.ProductName}} window
/// so you can iterate on Fluent XAML and calculations without restarting {{_product.ProductName}}.
/// </summary>
internal static class Program
{
    [STAThread]
    private static void Main()
    {
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            if (e.Name is null || !e.Name.StartsWith("{{ApiNamespace}},", StringComparison.OrdinalIgnoreCase))
                return null;
            foreach (int ver in new[] { 24, 23, 22, 21, 20 })
            {
                string p = Path.Combine(@"C:\Program Files\Computers and Structures", $"{{_product.FolderPrefix}} {ver}", "{{ApiDllName}}");
                if (File.Exists(p)) return Assembly.LoadFrom(p);
            }
            return null;
        };

        RunAttached();
    }

    private static void RunAttached()
    {
        try
        {
            cHelper helper = new Helper();
            cOAPI? csiObj = helper.GetObject("{{_product.ObjectProgId}}");
            if (csiObj is null)
            {
                MessageBox.Show("No running CSI {{_product.ProductName}} instance found. Open {{_product.ProductName}} with a model first.",
                    "{{EscapeCSharp(name)}}", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var app = new Application();
            app.Run(new MainWindow(csiObj.SapModel, null));
        }
        catch (Exception ex)
        {
            MessageBox.Show("Failed to attach to CSI {{_product.ProductName}}:\n" + ex.Message,
                "{{EscapeCSharp(name)}}", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
""";

    private string BuildPluginReadme(string name, string desc, string ui, string? detectedDll) => $"""
# {name} — Native CSI {_product.ProductName} (.NET 8, {ui}) Plugin

{desc}

## Build

```powershell
dotnet build {name}.csproj -c Release
```

- Target framework: `net8.0-windows` (`x64`, `EnableDynamicLoading=true`, `CopyLocalLockFileAssemblies=true`)
- Minimum .NET SDK: `.NET SDK 8.0.300+` (or `.NET 10 SDK`) for MCP `build_and_verify_plugin` (uses MSBuild `-getResultOutputFile`)
- GUI framework: `{(ui == "WpfUi" ? $"WPF UI ({WpfUiCatalogTools.NuGetPackageId} {WpfUiCatalogTools.NuGetVersion} — {WpfUiCatalogTools.SourceRepo})" : ui == "NativeWpf" ? "Styled framework-only WPF native candidate" : "Headless")}`
- Local API DLL detected at scaffold time: `{detectedDll ?? $"(set -p:CsiApiDllPath=...\\{ApiDllName})"}`

## Native menu compatibility

{(ui == "WpfUi" ? "WARNING: WPF-UI 4.3.0 second isolated load reproduces the TextBlockMetadata collision (upstream issue #1727). Native entry deliberately reports failure; run standalone instead or regenerate with NativeWpf." : "Native candidate: compilation is not host verification. Test at least two consecutive launch/close cycles in a disposable CSI model.")}

## Register Inside CSI {_product.ProductName} (Native Menu Plugin; NativeWpf or Headless only)

1. Open **CSI {_product.ProductName}**.
2. Go to **Tools → Add/Show Plugins...**
3. Click **Browse** and select `bin\x64\Release\net8.0-windows\{name}.dll` (or `bin\Release\net8.0-windows\{name}.dll`).
4. Click **Info** to verify the plugin loads cleanly, then click **Add**.
5. Launch **{name}** directly from the **Tools** menu.

## Rapid GUI Iteration (Without Restarting {_product.ProductName})

Keep only a disposable model open in CSI {_product.ProductName} and launch the standalone WPF runner, if generated:

```powershell
dotnet run --project Launcher\{name}.Launcher.csproj
```
""";

    private static string FormatCSharpSignature(MethodInfo m)
    {
        var ps = m.GetParameters().Select(p =>
        {
            string dir = Direction(p);
            Type pt = p.ParameterType.IsByRef ? p.ParameterType.GetElementType()! : p.ParameterType;
            string def = DefaultText(p) is { } value ? $" = {value}" : "";
            return $"{dir}{FormatTypeName(pt)} {p.Name}{def}";
        });
        return $"{FormatTypeName(m.ReturnType)} {m.Name}({string.Join(", ", ps)})";
    }

    private static string FormatTypeName(Type t)
    {
        if (t.IsByRef) t = t.GetElementType()!;
        if (t.IsArray) return FormatTypeName(t.GetElementType()!) + "[" + new string(',', t.GetArrayRank() - 1) + "]";
        return t.FullName switch
        {
            "System.Void" => "void",
            "System.Int32" => "int",
            "System.Int64" => "long",
            "System.Double" => "double",
            "System.Single" => "float",
            "System.Boolean" => "bool",
            "System.String" => "string",
            "System.Object" => "object",
            _ => t.Name
        };
    }

    private static string FormatDefaultValue(object? val) => val switch
    {
        null => "null",
        string s => $"\"{s}\"",
        bool b => b ? "true" : "false",
        _ => Convert.ToString(val, CultureInfo.InvariantCulture) ?? "default"
    };

    private static string EscapeXml(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    private static string EscapeCSharp(string s) =>
        s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", " ");

    private static string TrimOutput(string s, int maxLen) =>
        s.Length <= maxLen ? s.Trim() : s[..maxLen].Trim() + "\n... [truncated]";
}
