using System.Text;
using EtabsMcp.Server;

// Standalone CSI SAFE MCP Server & Installer (safe-mcp.exe)
// - Double-click / --install: installs to %LOCALAPPDATA%\CSI-SAFE-MCP\safe-mcp.exe
//   and registers "csi-safe" across Claude Desktop, Claude Code, Codex CLI, Gemini CLI, Antigravity & Cursor.
// - Piped stdin / --stdio: speaks pure JSON-RPC 2.0 MCP over stdio for CSI SAFE v20-v24 slab & foundation design.
var profile = McpInstallerProfile.Safe;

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
    Console.WriteLine("safe-mcp (.NET 10) — Native C# CSI SAFE Slab & Foundation MCP Server & Installer");
    Console.WriteLine("  (no args, piped stdin)   Run CSI SAFE MCP JSON-RPC 2.0 server over stdio");
    Console.WriteLine("  (double-click / --install) Launch interactive installer for Claude, Codex, Gemini, Antigravity & Cursor");
    Console.WriteLine("  --install --all          Install binary to %LOCALAPPDATA%\\CSI-SAFE-MCP and register 'csi-safe' in all clients");
    Console.WriteLine("  --install --clients a,b  Register specific clients (claude,claudecode,codex,gemini,antigravity,cursor)");
    Console.WriteLine("  --tool-profile all|review|results  Optional fixed tool scope; default all.");
    Console.WriteLine("  --no-auto-attach          Disable implicit attachment; explicit connect required.");
    Console.WriteLine("  Exact SAFE witness: --safe-target-pid PID --safe-target-start-ticks TICKS --safe-target-model FDB --safe-target-sha256 HASH --safe-target-units UNITS --safe-target-locked true|false (requires --no-auto-attach; context/status only).");
    Console.WriteLine("  --write-model-copy PATH    Permit model writes only in a manually opened *.mcp-copy.fdb.");
    Console.WriteLine("  --plugin-workspace PATH    Allow scaffolding into new folders in a dedicated workspace.");
    Console.WriteLine("  --trusted-plugin-project PATH  Approve one fully reviewed .csproj for build.");
    Console.WriteLine("  --status                 Show current installation and client registration status");
    Console.WriteLine("  --uninstall [--all]      Remove 'csi-safe' entry from selected client configs (with .bak backups)");
    return 0;
}

if (!forceStdio && (hasFlag || (!Console.IsInputRedirected && args.Length == 0)))
{
    return McpClientInstaller.RunInteractiveWizard(args, profile);
}

SafeSessionTarget? safeTarget;
McpSafetyPolicy safety;
McpToolProfile toolProfile;
try { safeTarget = SafeSessionTarget.Parse(args, true); toolProfile = McpContext.ParseProfile(args); safety = McpSafetyPolicy.FromArguments(args, safe: true); }
catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
{
    Console.Error.WriteLine($"Invalid MCP safety configuration: {ex.Message}");
    return 2;
}

var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
Console.InputEncoding = utf8NoBom;
Console.OutputEncoding = utf8NoBom;

using var safeAdapter = ComEtabsAdapter.CreateSafe(safeTarget);
// Best-effort attach to a running CSI SAFE instance (never spawns a surprise window or calls ApplicationExit).
if (!noAutoAttach) safeAdapter.AttachToRunning(out _);
var server = new SafeMcpStdioServer(new SafeToolHandlers(safeAdapter, autoAttach: !noAutoAttach), safety, toolProfile);
await server.RunAsync(Console.In, Console.Out);
return 0;
