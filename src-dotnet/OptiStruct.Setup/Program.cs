using System.Reflection;
using System.Security.Cryptography;
using EtabsMcp.Server;
const string title = "OptiStruct ETABS & SAFE MCP Setup v3.0.3";
var profiles = new[] { McpInstallerProfile.Etabs, McpInstallerProfile.Safe };
string[] clientIds = ["claude", "claudecode", "codex", "gemini", "antigravity", "cursor"];
var appIds = new[]{"etabs","safe"};
void Help()
{
    Console.WriteLine(title);
    Console.WriteLine("Double-click to explicitly choose products and AI clients. Blank cancels without changes.");
    Console.WriteLine("  --install --apps etabs,safe --clients claude,codex");
    Console.WriteLine("  --uninstall --apps safe --clients codex       (registration only; leaves runtime in place)");
    Console.WriteLine("  --install --apps etabs,safe --clients all      (explicitly select every client)");
    Console.WriteLine("  --verify-isolated-install                      (install/upgrade/uninstall in a new temp folder; never your profile)");
    Console.WriteLine("  --verify-payloads                              (read-only checksum check)");
    Console.WriteLine("Clients: " + string.Join(", ",clientIds));
    Console.WriteLine("Note: Installed entries are read-only and omit --plugin-workspace and --trusted-plugin-project by design.");
    Console.WriteLine("      For plugin scaffolding/builds, start etabs-mcp.exe/safe-mcp.exe manually with those startup flags.");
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
void VerifyIsolatedInstall()
{
    var payloads = ReadPayloads();
    var root = Directory.CreateTempSubdirectory("OptiStruct-Setup-Diagnostic-");
    string path = Path.GetFullPath(root.FullName);
    string expectedParent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
    var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    if (!string.Equals(Path.GetDirectoryName(path), expectedParent, comparison) ||
        (root.Attributes & FileAttributes.ReparsePoint) != 0)
        throw new IOException("Unexpected diagnostic folder; refusing any test writes.");

    try
    {
        // No environment or real user profile paths are read for fixture targets.
        var targets = McpClientInstaller.GetDefaultTargets(Path.Combine(path, "home"), Path.Combine(path, "roaming"));
        var destinations = profiles.ToDictionary(p => p.ServerKey,
            p => Path.Combine(path, "runtimes", p.ExecutableBaseName + ".exe"));
        foreach (var profile in profiles)
        {
            var result = UnifiedInstaller.Apply(profile, targets, destinations[profile.ServerKey], payloads[profile.ServerKey]);
            if (!result.Success) throw new IOException(string.Join(Environment.NewLine, result.Messages));
            if (!File.ReadAllBytes(destinations[profile.ServerKey]).AsSpan().SequenceEqual(payloads[profile.ServerKey]) ||
                targets.Any(t => !McpClientInstaller.IsConfigured(t, profile.ServerKey)))
                throw new IOException("Self-test did not verify installed binary and registrations: " + profile.ServerKey);
            Console.WriteLine($"Verified {profile.ProductDisplayName} payload and {targets.Count} isolated registrations.");
        }

        UpgradeFixture.Seed(targets);
        var upgraded=new Dictionary<string,string>(StringComparer.Ordinal);
        var removed=new HashSet<string>(StringComparer.Ordinal);
        UpgradeFixture.Verify(targets,upgraded,removed);
        foreach(var profile in profiles)
        {
            // Exercise the same real installer transaction against pre-existing customized entries.
            var result=UnifiedInstaller.Apply(profile,targets,destinations[profile.ServerKey],payloads[profile.ServerKey]);
            if(!result.Success||!File.ReadAllBytes(destinations[profile.ServerKey]).AsSpan().SequenceEqual(payloads[profile.ServerKey]))
                throw new IOException("Fixture upgrade did not preserve exact runtime: "+profile.ServerKey);
            upgraded.Add(profile.ServerKey,destinations[profile.ServerKey]);
            UpgradeFixture.Verify(targets,upgraded,removed);
            Console.WriteLine($"Verified {profile.ProductDisplayName} upgrade retains custom args/profile, env, timeout, trust/policy and unrelated entries in {targets.Count} isolated registrations.");
        }
        foreach (var profile in profiles.Reverse())
        {
            var result = UnifiedInstaller.Apply(profile, targets, destinations[profile.ServerKey], null);
            if (!result.Success || targets.Any(t => McpClientInstaller.IsConfigured(t, profile.ServerKey)) ||
                !File.Exists(destinations[profile.ServerKey]))
                throw new IOException("Self-test did not verify scoped uninstall: " + profile.ServerKey);
            if (profile.ServerKey == McpInstallerProfile.Safe.ServerKey &&
                targets.Any(t => !McpClientInstaller.IsConfigured(t, McpInstallerProfile.Etabs.ServerKey)))
                throw new IOException("SAFE uninstall changed ETABS fixture registration.");
            removed.Add(profile.ServerKey);
            UpgradeFixture.Verify(targets,upgraded,removed);
            Console.WriteLine($"Verified {profile.ProductDisplayName} scoped registration uninstall, preserving other fixture entries.");
        }
    }
    finally
    {
        root.Refresh();
        if (root.Exists && (root.Attributes & FileAttributes.ReparsePoint) == 0)
            root.Delete(recursive: true);
    }
    Console.WriteLine("Isolated diagnostic passed; real client settings were not read or changed.");
}

try
{
    if(args.SequenceEqual(new[]{"--help"})||args.SequenceEqual(new[]{"-h"})){Help();return 0;}
    if(args.SequenceEqual(new[]{"--verify-payloads"})){ReadPayloads();return 0;}
    if(args.SequenceEqual(new[]{"--verify-isolated-install"})){VerifyIsolatedInstall();return 0;}
    var clients = McpClientInstaller.GetDefaultTargets();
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
    Console.WriteLine(ok?"Completed. Restart selected AI clients. Installed entries are read-only (plugin builds require manually starting the server with --plugin-workspace and --trusted-plugin-project).":"One or more selected products failed; see above. Unchanged products preserved.");
    if(args.Length==0){Console.Write("Press Enter to exit.");Console.ReadLine();}
    return ok?0:1;
}
catch(Exception ex){Console.Error.WriteLine(ex.Message);if(args.Length==0){Console.Write("Press Enter to exit.");Console.ReadLine();}return 1;}
