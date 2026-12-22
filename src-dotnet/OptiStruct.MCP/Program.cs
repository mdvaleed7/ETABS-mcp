using System.Text;
using EtabsMcp.Server;
using OptiStruct.Application.Audit;
using OptiStruct.Application.Services;
using OptiStruct.Etabs.Gateway;
using OptiStruct.Etabs.Transport;
using OptiStruct.MCP;

if (args.Any(a => a.Equals("--help", StringComparison.OrdinalIgnoreCase) || a.Equals("-h", StringComparison.OrdinalIgnoreCase)))
{
    Console.WriteLine("optistruct-etabs-mcp (.NET 8) — OptiStruct ETABS Unified MCP Server (Zero WPF Dependency)");
    Console.WriteLine("  --stdio (or piped stdin)  Run JSON-RPC 2.0 MCP server exposing 31 OptiStruct + 77 legacy ETABS tools");
    Console.WriteLine("  --list-tools              Print all registered tool names and operation modes");
    return 0;
}

McpSafetyPolicy safety;
try { safety = McpSafetyPolicy.FromArguments(args, safe: false); }
catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
{
    Console.Error.WriteLine($"Invalid MCP safety configuration: {ex.Message}");
    return 2;
}

string auditFile = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "OptiStruct.ETABS", "mcp-audit-log.jsonl");

var audit = new AuditLogger(auditFile);
using var transport = new WindowsEtabsComTransport();
using var gateway = new EtabsApiGateway(transport, audit);
var workspace = new OptiStructWorkspaceService(gateway, audit);
var registry = new OptiStructToolRegistry(workspace);

// Single shared COM handle & lock across BOTH OptiStruct and legacy etabs_* MCP tools
using var legacyAdapter = new SharedTransportEtabsAdapter(transport, disposeTransport: false);
var legacyServer = new McpStdioServer(new EtabsToolHandlers(legacyAdapter), safety);
var server = new OptiStructMcpServer(registry, legacyServer, safety, legacyAdapter.GetStatus);

if (args.Any(a => a.Equals("--list-tools", StringComparison.OrdinalIgnoreCase)))
{
    foreach (var t in registry.GetToolDefinitions())
        Console.WriteLine($"{t.Name,-44} | {t.Group,-18} | {t.Mode,-13} | DryRun={t.SupportsDryRun}");
    Console.WriteLine($"Total OptiStruct tools: {registry.GetToolDefinitions().Count} (+ {McpStdioServer.BuildToolList().Length} legacy ETABS tools)");
    return 0;
}

// Best-effort attach on startup without ever spawning or closing ETABS (single transport!)
transport.AttachToRunning(out _);

var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
Console.InputEncoding = utf8NoBom;
Console.OutputEncoding = utf8NoBom;

await server.RunAsync(Console.In, Console.Out);
return 0;
