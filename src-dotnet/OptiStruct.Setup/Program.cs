using System.Reflection;
using System.Security.Cryptography;
using EtabsMcp.Server;
const string title = "OptiStruct ETABS & SAFE MCP Setup v3.0.0";
var profiles = new[] { McpInstallerProfile.Etabs, McpInstallerProfile.Safe };
var clients = McpClientInstaller.GetDefaultTargets();
var clientIds = clients.Select(c => c.Id).ToArray();
var appIds = new[]{"etabs","safe"};
void Help()
{
    Console.WriteLine(title);
    Console.WriteLine("Double-click to explicitly choose products and AI clients. Blank cancels without changes.");
    Console.WriteLine("  --install --apps etabs,safe --clients claude,codex");
    Console.WriteLine("  --uninstall --apps safe --clients codex       (registration only; leaves runtime in place)");
    Console.WriteLine("  --install --apps etabs,safe --clients all      (explicitly select every client)");
    Console.WriteLine("  --verify-payloads                              (read-only checksum check)");
    Console.WriteLine("Clients: " + string.Join(", ",clientIds));
}
string[] Select(string raw,string[] allowed,bool all)
{
    if (string.IsNullOrWhiteSpace(raw)) return Array.Empty<string>();
    string[] values=raw.Split(',',StringSplitOptions.TrimEntries).Select(x=>x.ToLowerInvariant()).ToArray();
    if(all && values.SequenceEqual(new[]{"all"}))return allowed;
    if(values.Length==0||values.Any(v=>!allowed.Contains(v))||values.Distinct().Count()!=values.Length)
        throw new ArgumentException("Invalid or repeated selection. No configuration changed.");
    return values;
}
Dictionary<string,byte[]> ReadPayloads()
{
    var a=Assembly.GetExecutingAssembly();
    using var hashStream=a.GetManifestResourceStream("OptiStruct.Payload.hashes") ?? throw new InvalidOperationException("Missing embedded payload manifest (compile-only build).");
    using var reader=new StreamReader(hashStream);
    var hashes=reader.ReadToEnd().Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)
        .Select(x=>x.Split(' ',StringSplitOptions.RemoveEmptyEntries)).ToDictionary(x=>x[1],x=>x[0],StringComparer.Ordinal);
    var result=new Dictionary<string,byte[]>();
    foreach(var profile in profiles)
    {
        string filename=profile.ExecutableBaseName+".exe";
        using var stream=a.GetManifestResourceStream("OptiStruct.Payload."+filename) ?? throw new InvalidOperationException("Missing payload "+filename);
        using var data=new MemoryStream(); stream.CopyTo(data); var bytes=data.ToArray();
        string actual=Convert.ToHexString(SHA256.HashData(bytes));
        if(!hashes.TryGetValue(filename,out var expected)||!actual.Equals(expected,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Payload hash mismatch: "+filename);
        Console.WriteLine($"{filename}: {bytes.Length} bytes SHA-256 {actual}");
        result.Add(profile.ServerKey,bytes);
    }
    return result;
}
try
{
    if(args.SequenceEqual(new[]{"--help"})||args.SequenceEqual(new[]{"-h"})){Help();return 0;}
    if(args.SequenceEqual(new[]{"--verify-payloads"})){ReadPayloads();return 0;}
    string mode;string[] apps,selected;
    if(args.Length==0)
    {
        Console.WriteLine(title);
        Console.WriteLine("Close selected AI clients before reconfiguration. No CSI analysis or application launch during setup.");
        Console.Write("Install or uninstall? [install/uninstall, blank cancels]: "); mode=(Console.ReadLine()??"").Trim().ToLowerInvariant();
        if(mode.Length==0)return 0;
        if(mode is not ("install" or "uninstall"))throw new ArgumentException("Invalid mode.");
        Console.Write("Products [etabs,safe; comma-separated; blank cancels]: "); apps=Select(Console.ReadLine()??"",appIds,false);
        if(apps.Length==0)return 0;
        Console.WriteLine("Clients: "+string.Join(", ",clientIds));
        Console.Write("Clients [comma-separated or all; blank cancels]: "); selected=Select(Console.ReadLine()??"",clientIds,true);
        if(selected.Length==0)return 0;
        Console.Write($"{mode} {string.Join(", ",apps)} for {string.Join(", ",selected)}? [yes/no]: ");
        if(!string.Equals(Console.ReadLine()?.Trim(),"yes",StringComparison.OrdinalIgnoreCase))return 0;
    }
    else
    {
        if(args.Length!=5||args[0] is not ("--install" or "--uninstall") || args[1]!="--apps" || args[3]!="--clients")
            throw new ArgumentException("Explicit --apps and --clients required; see --help.");
        mode=args[0][2..];apps=Select(args[2],appIds,false);selected=Select(args[4],clientIds,true);
        if(apps.Length==0||selected.Length==0)throw new ArgumentException("Empty selection.");
    }
    var payloads=mode=="install"?ReadPayloads():null;
    bool ok=true;
    foreach(var app in apps)
    {
        var profile=profiles[app=="etabs"?0:1];
        Console.WriteLine(profile.ProductDisplayName);
        var result=UnifiedInstaller.Apply(profile,clients.Where(c=>selected.Contains(c.Id)).ToArray(),McpClientInstaller.GetDefaultInstallPath(profile),
            payloads is null?null:payloads[profile.ServerKey]);
        foreach(string msg in result.Messages)Console.WriteLine("  "+msg);
        ok &= result.Success;
    }
    Console.WriteLine(ok?"Completed. Restart selected AI clients.":"One or more selected products failed; see above. Unchanged products preserved.");
    if(args.Length==0){Console.Write("Press Enter to exit.");Console.ReadLine();}
    return ok?0:1;
}
catch(Exception ex){Console.Error.WriteLine(ex.Message);if(args.Length==0){Console.Write("Press Enter to exit.");Console.ReadLine();}return 1;}
