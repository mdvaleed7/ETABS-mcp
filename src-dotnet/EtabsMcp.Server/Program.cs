using System.Text;
using EtabsMcp.Server;

// Mode routing:
// 1. --safe flag switches etabs-mcp.exe into CSI SAFE mode (or use standalone safe-mcp.exe).
// 2. Explicit CLI flags (--install, --uninstall, --status, --help) OR human double-click
//    (non-redirected console with no args) -> launch the interactive installer/configurator.
// 3. Stdio MCP server mode (--stdio or launched by Claude/Codex/Gemini/Cursor with stdin redirected)
//    -> speak pure JSON-RPC 2.0 over stdin/stdout.
bool safeMode = args.Any(a => a.Equals("--safe", StringComparison.OrdinalIgnoreCase));
var profile = safeMode ? McpInstallerProfile.Safe : McpInstallerProfile.Etabs;

bool hasFlag = args.Any(a =>
    a.Equals("--install", StringComparison.OrdinalIgnoreCase) ||
    a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase) ||
    a.Equals("--status", StringComparison.OrdinalIgnoreCase) ||
    a.Equals("--all", StringComparison.OrdinalIgnoreCase) ||
    a.Equals("--clients", StringComparison.OrdinalIgnoreCase));

bool noAutoAttach = args.Any(a => a.Equals("--no-auto-attach", StringComparison.OrdinalIgnoreCase));
bool forceStdio = args.Any(a => a.Equals("--stdio", StringComparison.OrdinalIgnoreCase));
bool wantHelp = args.Any(a => a.Equals("--help", StringComparison.OrdinalIgnoreCase) || a.Equals("-h", StringComparison.OrdinalIgnoreCase));

if (wantHelp)
{
    Console.WriteLine($"{profile.ExecutableBaseName} (.NET 10) — {profile.DisplayTitle}");
    Console.WriteLine("  (no args, piped stdin)   Run MCP JSON-RPC 2.0 server over stdio");
    Console.WriteLine("  --tool-profile all|review|results  Optional fixed tool scope; default all.");
    Console.WriteLine("  --no-auto-attach          Disable implicit attachment; explicit connect required.");
    Console.WriteLine("  Exact SAFE witness: --safe-target-pid PID --safe-target-start-ticks TICKS --safe-target-model FDB --safe-target-sha256 HASH --safe-target-units UNITS --safe-target-locked true|false (requires --no-auto-attach; context/status only).");
    Console.WriteLine("  --write-model-copy PATH    Permit model writes only in a manually opened *.mcp-copy.edb/.fdb.");
    Console.WriteLine("  --plugin-workspace PATH    Allow scaffolding into new folders in a dedicated workspace.");
    Console.WriteLine("  --trusted-plugin-project PATH  Approve one fully reviewed .csproj for build.");
    Console.WriteLine("  --safe                   Run in CSI SAFE (slab & foundation) mode");
    Console.WriteLine("  (double-click / --install) Launch interactive installer for Claude, Codex, Gemini, Antigravity & Cursor");
    Console.WriteLine($"  --install --all          Install binary to %LOCALAPPDATA%\\{profile.InstallFolderName} and register all clients");
    Console.WriteLine("  --install --clients a,b  Register specific clients (claude,claudecode,codex,gemini,antigravity,cursor)");
    Console.WriteLine("  --status                 Show current installation and client registration status");
    Console.WriteLine($"  --uninstall [--all]      Remove '{profile.ServerKey}' entry from selected client configs (with .bak backups)");
    return 0;
}

if (!forceStdio && (hasFlag || (!Console.IsInputRedirected && args.Length == 0)))
{
    if (safeMode)
    {
        Console.Error.WriteLine("Use standalone safe-mcp.exe to install, uninstall or inspect the CSI SAFE registration.");
        return 1;
    }

    return McpClientInstaller.RunInteractiveWizard(args, profile);
}

SafeSessionTarget? safeTarget;
McpSafetyPolicy safety;
McpToolProfile toolProfile;
try { safeTarget = SafeSessionTarget.Parse(args, safeMode); toolProfile = McpContext.ParseProfile(args); safety = McpSafetyPolicy.FromArguments(args, safe: safeMode); }
catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
{
    Console.Error.WriteLine($"Invalid MCP safety configuration: {ex.Message}");
    return 2;
}

var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
Console.InputEncoding = utf8NoBom;
Console.OutputEncoding = utf8NoBom;

if (safeMode)
{
    using var safeAdapter = ComEtabsAdapter.CreateSafe(safeTarget);
    if (!noAutoAttach) safeAdapter.AttachToRunning(out _);
    var safeServer = new SafeMcpStdioServer(new SafeToolHandlers(safeAdapter, autoAttach: !noAutoAttach), safety, toolProfile);
    await safeServer.RunAsync(Console.In, Console.Out);
    return 0;
}

using var adapter = new ComEtabsAdapter();
// Best-effort attach to a running ETABS instance (never spawns a surprise window or exits on close).
if (!noAutoAttach) adapter.AttachToRunning(out _);
var handlers = new EtabsToolHandlers(adapter, autoAttach: !noAutoAttach);
var server = new McpStdioServer(handlers, safety, toolProfile);
await server.RunAsync(Console.In, Console.Out);
return 0;
