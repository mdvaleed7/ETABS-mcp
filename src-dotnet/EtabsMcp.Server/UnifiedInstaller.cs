using System.Security.Cryptography;
namespace EtabsMcp.Server;
public static class UnifiedInstaller
{
    public sealed record Outcome(bool Success, IReadOnlyList<string> Messages);
    public static Outcome Apply(McpInstallerProfile profile, IReadOnlyList<McpClientTarget> targets, string destination, byte[]? payload)
    {
        var messages = new List<string>();
        if (targets.Count == 0 || targets.Select(t => t.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != targets.Count)
            return new(false, new[] { "Explicit distinct client selection required." });
        var changed = new List<(string Path, byte[]? Before, byte[] After)>();
        try
        {
            foreach (var target in targets)
            {
                string current = File.Exists(target.ConfigPath) ? File.ReadAllText(target.ConfigPath) : "";
                _ = (target.Format, payload is null) switch
                {
                    (McpConfigFormat.JsonMcpServers, true) => McpClientInstaller.RemoveJsonMcpServer(current, profile.ServerKey),
                    (McpConfigFormat.JsonMcpServers, false) => McpClientInstaller.UpsertJsonMcpServer(current, profile.ServerKey, destination),
                    (McpConfigFormat.CodexToml, true) => McpClientInstaller.RemoveCodexTomlServer(current, profile.ServerKey),
                    (McpConfigFormat.CodexToml, false) => McpClientInstaller.UpsertCodexTomlServer(current, profile.ServerKey, destination),
                    _ => throw new InvalidOperationException("Unsupported config format.")
                };
            }
            if (payload is not null)
            {
                var before = Read(destination);
                if (before is null || !before.AsSpan().SequenceEqual(payload))
                {
                    if (before is not null)
                    {
                        string backup = destination + ".bak." + Guid.NewGuid().ToString("N");
                        AtomicWrite(backup, before); messages.Add("Binary backup: " + backup);
                    }
                    AtomicWrite(destination, payload);
                    changed.Add((destination, before, payload));
                    if (!SHA256.HashData(File.ReadAllBytes(destination)).AsSpan().SequenceEqual(SHA256.HashData(payload)))
                        throw new IOException("Payload hash verification failed.");
                }
            }
            foreach (var target in targets)
            {
                byte[]? before = Read(target.ConfigPath);
                var outcome = payload is null ? McpClientInstaller.RemoveClient(target, profile.ServerKey)
                    : McpClientInstaller.ConfigureClient(target, destination, profile.ServerKey);
                if (!outcome.Success) throw new IOException($"{target.DisplayName}: {outcome.Error}");
                byte[]? after = Read(target.ConfigPath);
                if (after is not null && (before is null || !before.AsSpan().SequenceEqual(after)))
                    changed.Add((target.ConfigPath, before, after));
                messages.Add($"{target.DisplayName}: {outcome.Action}" + (outcome.BackupPath is null ? "" : $" (backup: {outcome.BackupPath})"));
            }
            return new(true, messages);
        }
        catch (Exception ex)
        {
            messages.Add($"FAILED: {ex.Message}");
            foreach (var change in changed.AsEnumerable().Reverse())
            {
                try
                {
                    var now = Read(change.Path);
                    if (now is null || !now.AsSpan().SequenceEqual(change.After))
                    { messages.Add($"Rollback refused concurrent edit: {change.Path}. Restore backup manually."); continue; }
                    if (change.Before is null) File.Delete(change.Path);
                    else AtomicWrite(change.Path, change.Before);
                    messages.Add($"Rolled back: {change.Path}");
                }
                catch (Exception rollback) { messages.Add($"Rollback failed: {change.Path}: {rollback.Message}. Use backup."); }
            }
            return new(false, messages);
        }
    }
    private static byte[]? Read(string path) => File.Exists(path) ? File.ReadAllBytes(path) : null;
    private static void AtomicWrite(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temp = path + ".tmp." + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) stream.Write(bytes);
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }
}
