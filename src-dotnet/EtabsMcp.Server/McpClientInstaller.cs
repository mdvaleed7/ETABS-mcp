using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Tomlyn;
using Tomlyn.Model;
using Tomlyn.Serialization;

namespace EtabsMcp.Server;

public enum McpConfigFormat { JsonMcpServers, CodexToml }

public sealed record McpClientTarget(
    string Id,
    string DisplayName,
    string ConfigPath,
    McpConfigFormat Format);

public sealed record InstallOperationResult(
    McpClientTarget Target,
    bool Success,
    string Action,
    string? BackupPath,
    string? Error = null);

public sealed record McpInstallerProfile(
    string ServerKey,
    string DisplayTitle,
    string ProductDisplayName,
    string InstallFolderName,
    string ExecutableBaseName,
    string ExpectedServerInfoName,
    string ExpectedProbeToolName)
{
    public static readonly McpInstallerProfile Etabs = new(
        ServerKey: "etabs",
        DisplayTitle: "ETABS-MCP (.NET 10) — Native C# CSI ETABS MCP Server & Installer",
        ProductDisplayName: "CSI ETABS (v22/v23/v24)",
        InstallFolderName: "ETABS-MCP",
        ExecutableBaseName: "etabs-mcp",
        ExpectedServerInfoName: "etabs-mcp-dotnet",
        ExpectedProbeToolName: "etabs_check_is1893_drift");

    public static readonly McpInstallerProfile Safe = new(
        ServerKey: "csi-safe",
        DisplayTitle: "SAFE-MCP (.NET 10) — Native C# CSI SAFE Slab & Foundation MCP Server & Installer",
        ProductDisplayName: "CSI SAFE (v20–v24)",
        InstallFolderName: "CSI-SAFE-MCP",
        ExecutableBaseName: "safe-mcp",
        ExpectedServerInfoName: "csi-safe-mcp-dotnet",
        ExpectedProbeToolName: "safe_check_punching_shear");
}

/// <summary>
/// Safe, idempotent, backup-first installer/configurator that installs etabs-mcp.exe or safe-mcp.exe
/// into %LOCALAPPDATA% and registers it in Claude Desktop, Claude Code, OpenAI Codex CLI, Gemini CLI,
/// Google Antigravity, and Cursor without clobbering existing MCP servers.
/// </summary>
public static class McpClientInstaller
{
    public const string ServerKey = "etabs";
    public const string SafeServerKey = "csi-safe";

    public static string GetDefaultInstallPath() => GetDefaultInstallPath(McpInstallerProfile.Etabs);

    public static string GetDefaultInstallPath(McpInstallerProfile profile)
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
            localAppData = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string exeName = OperatingSystem.IsWindows() ? profile.ExecutableBaseName + ".exe" : profile.ExecutableBaseName;
        return Path.Combine(localAppData, profile.InstallFolderName, exeName);
    }

    public static IReadOnlyList<McpClientTarget> GetDefaultTargets()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(appData)) appData = Path.Combine(home, "AppData", "Roaming");

        return GetDefaultTargets(home, appData, Environment.GetEnvironmentVariable("CODEX_HOME"));
    }

    public static IReadOnlyList<McpClientTarget> GetDefaultTargets(string home, string appData, string? codexHome = null)
    {
        string codexFolder = Path.Combine(home, ".codex");
        if (!string.IsNullOrWhiteSpace(codexHome))
        {
            if (!Path.IsPathFullyQualified(codexHome))
                throw new InvalidOperationException("CODEX_HOME must be an absolute directory path; no configuration changed.");
            codexFolder = Path.GetFullPath(codexHome);
        }
        string antigravityConfig = Path.Combine(home, ".gemini", "config", "mcp_config.json");


        return new[]
        {
            new McpClientTarget("claude",      "Claude Desktop",     Path.Combine(appData, "Claude", "claude_desktop_config.json"), McpConfigFormat.JsonMcpServers),
            new McpClientTarget("claudecode",  "Claude Code CLI",    Path.Combine(home, ".claude.json"),                            McpConfigFormat.JsonMcpServers),
            new McpClientTarget("codex",       "OpenAI Codex CLI",   Path.Combine(codexFolder, "config.toml"),                   McpConfigFormat.CodexToml),
            new McpClientTarget("gemini",      "Gemini CLI",         Path.Combine(home, ".gemini", "settings.json"),                McpConfigFormat.JsonMcpServers),
            new McpClientTarget("antigravity", "Google Antigravity", antigravityConfig, McpConfigFormat.JsonMcpServers),
            new McpClientTarget("cursor",      "Cursor IDE",         Path.Combine(home, ".cursor", "mcp.json"),                     McpConfigFormat.JsonMcpServers),
        };
    }

    public static string InstallBinary(string sourceExecutablePath, string? destinationPath = null)
    {
        string src = Path.GetFullPath(sourceExecutablePath);
        string dst = Path.GetFullPath(destinationPath ?? GetDefaultInstallPath());
        Directory.CreateDirectory(Path.GetDirectoryName(dst)!);

        if (!string.Equals(src, dst, StringComparison.OrdinalIgnoreCase))
            File.Copy(src, dst, overwrite: true);

        return dst;
    }

    public static InstallOperationResult ConfigureClient(McpClientTarget target, string executablePath, string serverKey = ServerKey)
    {
        try
        {
            string fullExe = Path.GetFullPath(executablePath);
            string? dir = Path.GetDirectoryName(target.ConfigPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            string? backupPath = null;
            string existing = "";
            bool existed = File.Exists(target.ConfigPath);
            if (existed)
            {
                existing = File.ReadAllText(target.ConfigPath, Encoding.UTF8);
                backupPath = target.ConfigPath + $".bak.{DateTime.UtcNow:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}";
                File.Copy(target.ConfigPath, backupPath, overwrite: false);
            }

            string updated = target.Format switch
            {
                McpConfigFormat.JsonMcpServers => UpsertJsonMcpServer(existing, serverKey, fullExe),
                McpConfigFormat.CodexToml => UpsertCodexTomlServer(existing, serverKey, fullExe),
                _ => throw new NotSupportedException($"Unsupported config format: {target.Format}")
            };

            WriteConfigAtomically(target.ConfigPath, updated);
            return new InstallOperationResult(target, true, existed ? "Updated" : "Created", backupPath);
        }
        catch (Exception ex)
        {
            return new InstallOperationResult(target, false, "Failed", null, ex.Message);
        }
    }

    public static InstallOperationResult RemoveClient(McpClientTarget target, string serverKey = ServerKey)
    {
        try
        {
            if (!File.Exists(target.ConfigPath))
                return new InstallOperationResult(target, true, "Not present", null);

            string existing = File.ReadAllText(target.ConfigPath, Encoding.UTF8);
            string backupPath = target.ConfigPath + $".bak.{DateTime.UtcNow:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}";
            File.Copy(target.ConfigPath, backupPath, overwrite: false);

            string updated = target.Format switch
            {
                McpConfigFormat.JsonMcpServers => RemoveJsonMcpServer(existing, serverKey),
                McpConfigFormat.CodexToml => RemoveCodexTomlServer(existing, serverKey),
                _ => existing
            };

            WriteConfigAtomically(target.ConfigPath, updated);
            return new InstallOperationResult(target, true, "Removed", backupPath);
        }
        catch (Exception ex)
        {
            return new InstallOperationResult(target, false, "Failed", null, ex.Message);
        }
    }

    private static void WriteConfigAtomically(string path, string content)
    {
        string temporary = path + $".tmp.{Guid.NewGuid():N}";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
                writer.Write(content);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public static string UpsertJsonMcpServer(string existingJson, string serverKey, string executablePath)
    {
        JsonObject root;
        if (string.IsNullOrWhiteSpace(existingJson))
        {
            root = new JsonObject();
        }
        else
        {
            var parsed = JsonNode.Parse(existingJson, documentOptions: new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });
            root = parsed as JsonObject ?? throw new InvalidOperationException("Existing JSON config root is not a JSON object.");
        }

        if (root["mcpServers"] is not JsonObject servers)
        {
            if (root.ContainsKey("mcpServers") && root["mcpServers"] is not null)
                throw new InvalidOperationException("Existing mcpServers is not a JSON object; refusing to overwrite it.");
            servers = new JsonObject();
            root["mcpServers"] = servers;
        }

        JsonObject entry;
        if (servers.TryGetPropertyValue(serverKey, out var current))
        {
            entry = current as JsonObject ?? throw new InvalidOperationException($"Existing server '{serverKey}' is not an object.");
            if (entry.ContainsKey("url") || entry.ContainsKey("httpUrl") || entry.ContainsKey("serverUrl") ||
                (entry.TryGetPropertyValue("type", out var transport) &&
                 (transport is not JsonValue value || !value.TryGetValue<string>(out var method) || method != "stdio")))
                throw new InvalidOperationException($"Existing server '{serverKey}' is not a local stdio registration; refusing to overwrite it.");
            if (entry.ContainsKey("args") && entry["args"] is not JsonArray)
                throw new InvalidOperationException($"Existing server '{serverKey}' arguments are not an array.");
        }
        else
        {
            entry = new JsonObject { ["args"] = new JsonArray() };
            servers[serverKey] = entry;
        }

        // Upgrade the executable only: preserve arguments, environment and policy options.
        entry["command"] = executablePath;
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine;
    }

    public static string RemoveJsonMcpServer(string existingJson, string serverKey)
    {
        if (string.IsNullOrWhiteSpace(existingJson)) return existingJson;
        var parsed = JsonNode.Parse(existingJson, documentOptions: new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        });
        if (parsed is not JsonObject root)
            throw new InvalidOperationException("Existing JSON config root is not a JSON object.");
        if (root["mcpServers"] is not null && root["mcpServers"] is not JsonObject)
            throw new InvalidOperationException("Existing mcpServers is not a JSON object; refusing to overwrite it.");
        if (root["mcpServers"] is JsonObject servers)
        {
            servers.Remove(serverKey);
            return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine;
        }
        return existingJson;
    }

    public static string UpsertCodexTomlServer(string existingToml, string serverKey, string executablePath) =>
        UpdateCodexToml(existingToml, serverKey, executablePath);

    public static string RemoveCodexTomlServer(string existingToml, string serverKey) =>
        UpdateCodexToml(existingToml, serverKey, null);

    private static string UpdateCodexToml(string existingToml, string serverKey, string? executablePath)
    {
        var options = new TomlSerializerOptions { MetadataStore = new TomlMetadataStore() };
        // Parse and validate before changing a file. Real TOML permits quoted/dotted
        // keys, inline tables, nested env, comments and multiline string literals.
        var root = TomlSerializer.Deserialize<TomlTable>(existingToml, options)
            ?? throw new InvalidOperationException("Existing Codex config is not a TOML table.");
        TomlTable servers;
        if (root.TryGetValue("mcp_servers", out var existing))
            servers = existing as TomlTable ?? throw new InvalidOperationException("Existing Codex mcp_servers is not a table.");
        else
        {
            if (executablePath is null) return existingToml;
            servers = new TomlTable();
            root["mcp_servers"] = servers;
        }

        if (executablePath is null)
        {
            if (!servers.Remove(serverKey)) return existingToml;
        }
        else
        {
            TomlTable entry;
            if (servers.TryGetValue(serverKey, out var prior))
            {
                entry = prior as TomlTable ?? throw new InvalidOperationException($"Existing Codex server '{serverKey}' is not a table.");
                if (entry.ContainsKey("url") ||
                    (entry.TryGetValue("type", out var transport) && !Equals(transport, "stdio")))
                    throw new InvalidOperationException($"Existing Codex server '{serverKey}' is not local stdio; refusing to overwrite it.");
                if (entry.TryGetValue("args", out var args) && args is not TomlArray)
                    throw new InvalidOperationException($"Existing Codex server '{serverKey}' arguments are not an array.");
            }
            else
            {
                entry = new TomlTable { ["args"] = new TomlArray() };
                servers[serverKey] = entry;
            }
            entry["command"] = executablePath;
        }

        string updated = TomlSerializer.Serialize(root, options);
        // A formatting/trivia round trip must not alter any value or produce
        // malformed TOML. The unadorned serialization compares semantic models.
        var verified = TomlSerializer.Deserialize<TomlTable>(updated);
        if (verified is null || !string.Equals(TomlSerializer.Serialize(root), TomlSerializer.Serialize(verified), StringComparison.Ordinal))
            throw new InvalidOperationException("Codex config failed the round-trip safety check; no configuration changed.");
        return updated;
    }

    public static bool IsConfigured(McpClientTarget target, string serverKey = ServerKey)
    {
        if (!File.Exists(target.ConfigPath)) return false;
        try
        {
            string text = File.ReadAllText(target.ConfigPath, Encoding.UTF8);
            if (target.Format == McpConfigFormat.CodexToml)
            {
                var toml = TomlSerializer.Deserialize<TomlTable>(text);
                return toml is not null && toml.TryGetValue("mcp_servers", out var group) &&
                       group is TomlTable servers && servers.ContainsKey(serverKey);
            }
            var node = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });
            return node is JsonObject obj && obj["mcpServers"] is JsonObject s && s.ContainsKey(serverKey);
        }
        catch
        {
            return false;
        }
    }

    public static int RunInteractiveWizard(string[] args, McpInstallerProfile? profile = null, IReadOnlyList<McpClientTarget>? targets = null)
    {
        var p = profile ?? McpInstallerProfile.Etabs;
        Console.WriteLine("=========================================================================");
        Console.WriteLine($"  {p.DisplayTitle}");
        Console.WriteLine("=========================================================================");
        Console.WriteLine($"  Zero Python required | Safe COM Detach (never closes {p.ProductDisplayName})");
        Console.WriteLine();

        var allTargets = targets ?? GetDefaultTargets();
        bool statusOnly = args.Contains("--status", StringComparer.OrdinalIgnoreCase);
        bool uninstall = args.Contains("--uninstall", StringComparer.OrdinalIgnoreCase);
        bool installAll = args.Contains("--all", StringComparer.OrdinalIgnoreCase);
        string? explicitClients = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (!args[i].Equals("--clients", StringComparison.OrdinalIgnoreCase)) continue;
            if (installAll || explicitClients is not null || i + 1 >= args.Length ||
                string.IsNullOrWhiteSpace(args[i + 1]) || args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                Console.Error.WriteLine("Use either --all or a single --clients ID[,ID...] option.");
                return 1;
            }
            explicitClients = args[++i];
        }

        string installPath = GetDefaultInstallPath(p);
        Console.WriteLine($"Server key   : {p.ServerKey}");
        Console.WriteLine($"Install path : {installPath} ({(File.Exists(installPath) ? "Installed" : "Not installed yet")})");
        Console.WriteLine();
        Console.WriteLine("AI client configuration targets (files only; apps not tested):");
        for (int i = 0; i < allTargets.Count; i++)
        {
            var t = allTargets[i];
            bool exists = File.Exists(t.ConfigPath);
            bool hasKey = IsConfigured(t, p.ServerKey);
            Console.WriteLine($"  [{i + 1}] {t.DisplayName,-20} | Config: {(exists ? "Found   " : "New     ")} | {p.ServerKey}: {(hasKey ? "Registered" : "No")}");
            Console.WriteLine($"      {t.ConfigPath}");
        }
        Console.WriteLine();

        if (statusOnly) return 0;

        List<McpClientTarget> selected;
        if (installAll)
        {
            selected = allTargets.ToList();
        }
        else if (!string.IsNullOrWhiteSpace(explicitClients))
        {
            var ids = explicitClients.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            selected = allTargets.Where(t => ids.Contains(t.Id)).ToList();
            if (selected.Count == 0 || selected.Count != ids.Count)
            {
                Console.Error.WriteLine($"Unrecognized or missing client in '{explicitClients}'. Valid IDs: {string.Join(", ", allTargets.Select(t => t.Id))}");
                return 1;
            }
        }
        else
        {
            Console.Write(uninstall
                ? $"Enter client numbers to REMOVE '{p.ServerKey}' from (e.g. 1,3 or 'all', or Enter to cancel): "
                : $"Enter client numbers to CONFIGURE '{p.ServerKey}' (e.g. 1,2,3,4 or 'all', or Enter to cancel): ");
            string? input = Console.ReadLine()?.Trim();
            if (string.IsNullOrEmpty(input))
            {
                Console.WriteLine("Cancelled. No client configurations changed.");
                return 0;
            }
            if (input.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                selected = allTargets.ToList();
            }
            else
            {
                selected = new List<McpClientTarget>();
                foreach (string tok in input.Split(',', ' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!int.TryParse(tok, out int idx) || idx < 1 || idx > allTargets.Count)
                    {
                        Console.Error.WriteLine($"Invalid client number '{tok}'. No client configurations changed.");
                        return 1;
                    }
                    if (!selected.Contains(allTargets[idx - 1])) selected.Add(allTargets[idx - 1]);
                }
            }
        }

        if (selected.Count == 0) return 1;

        if (uninstall)
        {
            bool allRemoved = true;
            foreach (var t in selected)
            {
                var r = RemoveClient(t, p.ServerKey);
                allRemoved &= r.Success;
                Console.WriteLine($"  {t.DisplayName,-20}: {r.Action}{(r.Error is not null ? $" ({r.Error})" : "")}");
            }
            Console.WriteLine(allRemoved
                ? "\nUninstall complete. Restart your AI clients to apply changes."
                : "\nUninstall did not remove every selected registration. Review the errors above.");
            return allRemoved ? 0 : 1;
        }

        string? currentExe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(currentExe) || !File.Exists(currentExe))
        {
            Console.Error.WriteLine("Could not locate current executable path for installation.");
            return 1;
        }
        string installedExe = InstallBinary(currentExe, installPath);
        Console.WriteLine($"Installed binary -> {installedExe}");

        bool allOk = true;
        foreach (var t in selected)
        {
            var r = ConfigureClient(t, installedExe, p.ServerKey);
            allOk &= r.Success;
            string extra = r.BackupPath is not null ? $" (backup: {Path.GetFileName(r.BackupPath)})" : "";
            Console.WriteLine($"  {t.DisplayName,-20}: {r.Action}{extra}{(r.Error is not null ? $" ERROR: {r.Error}" : "")}");
        }

        bool selfCheck = RunProtocolSelfCheck(p);
        Console.WriteLine($"\nProtocol Self-Check : {(selfCheck ? "PASS (JSON-RPC 2.0 initialize + tools/list OK)" : "FAIL")}");
        Console.WriteLine($"Next Steps          : 1) Open {p.ProductDisplayName} with a disposable model copy.");
        Console.WriteLine("                      2) Restart only the clients you configured.");
        Console.WriteLine($"                      3) Ask the AI: \"Check {p.ProductDisplayName} connection status\".");
        Console.WriteLine("Read-only by default. Client registration is not live CSI validation. Approve any model data sharing in your AI client.");
        Console.WriteLine("Plugin build gate   : Installed entries omit --plugin-workspace and --trusted-plugin-project by design.");
        Console.WriteLine("                      To scaffold/build plugins via MCP, start a separate server with --plugin-workspace <dir>,");
        Console.WriteLine("                      review the generated project, then restart with --plugin-workspace <dir> --trusted-plugin-project <csproj>.");

        if (!Console.IsInputRedirected && !installAll && string.IsNullOrWhiteSpace(explicitClients))
        {
            Console.WriteLine("\nPress Enter to exit...");
            Console.ReadLine();
        }
        return allOk && selfCheck ? 0 : 1;
    }

    private static bool RunProtocolSelfCheck(McpInstallerProfile p)
    {
        if (p.ServerKey.Equals(SafeServerKey, StringComparison.OrdinalIgnoreCase))
        {
            using var adapter = ComEtabsAdapter.CreateSafe();
            var server = new SafeMcpStdioServer(new SafeToolHandlers(adapter));
            string? initResp = server.HandleMessage("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""");
            string? listResp = server.HandleMessage("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");
            return initResp is not null && initResp.Contains(p.ExpectedServerInfoName) && listResp is not null && listResp.Contains(p.ExpectedProbeToolName);
        }
        else
        {
            using var adapter = new ComEtabsAdapter();
            var server = new McpStdioServer(new EtabsToolHandlers(adapter));
            string? initResp = server.HandleMessage("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""");
            string? listResp = server.HandleMessage("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");
            return initResp is not null && initResp.Contains(p.ExpectedServerInfoName) && listResp is not null && listResp.Contains(p.ExpectedProbeToolName);
        }
    }
}
