using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("EtabsMcp.Tests")]
namespace EtabsMcp.Server;

/// <summary>Startup-only exact, read-only SAFE22 witness target; never inferred from active window.</summary>
public sealed record SafeSessionTarget(int ProcessId, long StartUtcTicks, string ModelFile, string Sha256, string Units, bool Locked)
{
    private static readonly string[] Keys = { "--safe-target-pid", "--safe-target-start-ticks", "--safe-target-model", "--safe-target-sha256", "--safe-target-units", "--safe-target-locked" };
    public static SafeSessionTarget? Parse(string[] args, bool safe)
    {
        var values = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        for (int i=0;i<args.Length;i++)
        {
            if (!args[i].StartsWith("--safe-target-",StringComparison.OrdinalIgnoreCase)) continue;
            var key=args[i];
            if(!Keys.Contains(key,StringComparer.OrdinalIgnoreCase)||i+1>=args.Length||args[i+1].StartsWith("--",StringComparison.Ordinal)||!values.TryAdd(key,args[++i]))
                throw new ArgumentException("Unknown, duplicate or missing SAFE exact target option.");
        }
        if(values.Count==0)return null;
        if(!safe||values.Count!=Keys.Length||!args.Contains("--no-auto-attach",StringComparer.OrdinalIgnoreCase)||
            args.Any(a=>a.Equals("--write-model-copy",StringComparison.OrdinalIgnoreCase)||a.Equals("--plugin-workspace",StringComparison.OrdinalIgnoreCase)||a.Equals("--trusted-plugin-project",StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Exact SAFE target requires all six fields, SAFE mode, --no-auto-attach and no write/build opt-ins.");
        if(!int.TryParse(values[Keys[0]],NumberStyles.None,CultureInfo.InvariantCulture,out int pid)||pid<=0||
           !long.TryParse(values[Keys[1]],NumberStyles.None,CultureInfo.InvariantCulture,out long ticks)||ticks<=0||ticks>DateTime.MaxValue.Ticks)
            throw new ArgumentException("Invalid SAFE PID or UTC process-start ticks.");
        string path=values[Keys[2]], hash=values[Keys[3]], units=values[Keys[4]];
        if(!Path.IsPathFullyQualified(path)||!Path.GetExtension(path).Equals(".fdb",StringComparison.OrdinalIgnoreCase)||
           hash.Length!=64||!hash.All(Uri.IsHexDigit)||!EtabsConstants.Units.ContainsKey(units)||!bool.TryParse(values[Keys[5]],out bool locked))
            throw new ArgumentException("Exact saved FDB path, SHA256, known model units and true/false lock state required.");
        return new(pid,ticks,Path.GetFullPath(path),hash.ToUpperInvariant(),units,locked);
    }
    internal void VerifyStatus(EtabsStatus s)
    {
        if(!s.Connected||s.MajorVersion!=22||!Path.IsPathFullyQualified(s.ModelFile)||
           !string.Equals(Path.GetFullPath(s.ModelFile),ModelFile,StringComparison.OrdinalIgnoreCase)||
           s.ModelIsLocked!=Locked||!string.Equals(s.PresentUnits,Units,StringComparison.Ordinal))
            throw new InvalidOperationException("Exact SAFE22 model path, units or lock identity mismatch. No context credit.");
    }
    internal void VerifyFile()
    {
        using var input=File.Open(ModelFile,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);
        if(!string.Equals(Convert.ToHexString(SHA256.HashData(input)),Sha256,StringComparison.Ordinal))
            throw new InvalidOperationException("Exact saved SAFE FDB SHA256 mismatch.");
    }
}
internal sealed record SafeProcessIdentity(int Pid,long StartUtcTicks,string Exe)
{
    internal static SafeProcessIdentity Read(int pid)
    {
        using var p=Process.GetProcessById(pid);
        var exe=p.MainModule?.FileName??throw new InvalidOperationException("SAFE executable identity unavailable.");
        if(!string.Equals(p.ProcessName,"SAFE",StringComparison.OrdinalIgnoreCase)||
           !string.Equals(Path.GetFileName(exe),"SAFE.exe",StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Requested process is not verified SAFE.exe.");
        return new(pid,p.StartTime.ToUniversalTime().Ticks,Path.GetFullPath(exe));
    }
    internal static int UniquePid(IReadOnlyList<int> pids)
    {
        if(pids.Count!=1)throw new InvalidOperationException("SAFE attachment requires exactly one visible instance or the explicit startup PID/FDB target. No active-window fallback.");
        return pids[0];
    }
    internal static int[] VisiblePids()
    {
        var processes=Process.GetProcessesByName("SAFE");
        try{return processes.Select(p=>p.Id).Order().ToArray();}
        finally{foreach(var p in processes)p.Dispose();}
    }
}
