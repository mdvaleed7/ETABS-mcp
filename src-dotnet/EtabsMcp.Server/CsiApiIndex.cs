using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EtabsMcp.Server;

// Value data only. No MethodInfo or Type escapes the collectible vendor context.
public sealed partial class CsiPluginBuilderTools
{
    public sealed record Argument(string Name, string Type, string Direction, bool Optional, string? Default);
    public sealed record Symbol(string Type, string Kind, string Name, string Signature,
        string? Returns = null, Argument[]? Parameters = null);
    public sealed record ApiIndex(string Assembly, string? FileVersion, string? HostVersion, string Sha256,
        string Framework, string[] Dependencies, string? HelpFile, Symbol[] Symbols);
    private readonly Dictionary<string, (long Timestamp, ApiIndex Index)> _catalog = new(StringComparer.OrdinalIgnoreCase);

    public ApiIndex ReadApiIndex(string? version = null, string library = "product")
    {
        string path = ResolveLocalApiDllPath(version) ??
            throw new FileNotFoundException($"No installed {_product.ProductName} API for requested version '{version}'.");
        string root = Path.GetDirectoryName(path)!;
        if (library == "common") path = Path.Combine(root, "CSiAPIv1.dll");
        else if (library != "product") throw new ArgumentException("library must be product or common.");
        if (!File.Exists(path)) throw new FileNotFoundException("Selected vendor API is not installed.");
        long stamp = File.GetLastWriteTimeUtc(path).Ticks;
        if (_catalog.TryGetValue(path, out var old) && stamp == old.Timestamp) return old.Index;
        var context = new AssemblyLoadContext("CSI metadata", true);
        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            using var input = new MemoryStream(bytes);
            var asm = context.LoadFromStream(input);
            var symbols = new List<Symbol>();
            foreach (var t in asm.GetExportedTypes().OrderBy(t => t.FullName, StringComparer.Ordinal))
            {
                string type = t.FullName!;
                symbols.Add(new(type, t.IsEnum ? "enum" : t.IsInterface ? "interface" : "class", t.Name, type));
                if (t.IsEnum)
                {
                    foreach (var name in Enum.GetNames(t))
                        symbols.Add(new(type, "value", name, $"{t.Name}.{name} = {Enum.Format(t, Enum.Parse(t, name), "D")}"));
                    continue;
                }
                const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
                foreach (var p in t.GetProperties(flags))
                    symbols.Add(new(type, "property", p.Name, $"{FormatTypeName(p.PropertyType)} {p.Name} {{ {(p.CanRead ? "get; " : "")}{(p.CanWrite ? "set; " : "")}}}", FormatTypeName(p.PropertyType)));
                foreach (var m in t.GetMethods(flags).Where(m => !m.IsSpecialName))
                    symbols.Add(new(type, "method", m.Name, FormatCSharpSignature(m), FormatTypeName(m.ReturnType),
                        m.GetParameters().Select(p => new Argument(p.Name!, FormatTypeName(p.ParameterType),
                            Direction(p).Trim(), p.IsOptional, DefaultText(p))).ToArray()));
            }
            string host = Path.Combine(root, _product.ProductName + ".exe");
            var index = new ApiIndex(asm.FullName!, FileVersionInfo.GetVersionInfo(path).FileVersion,
                File.Exists(host) ? FileVersionInfo.GetVersionInfo(host).FileVersion : null,
                Convert.ToHexString(SHA256.HashData(bytes)), asm.GetCustomAttribute<System.Runtime.Versioning.TargetFrameworkAttribute>()?.FrameworkName ?? "unknown",
                asm.GetReferencedAssemblies().Select(a => a.FullName).ToArray(),
                Directory.EnumerateFiles(root, "CSI API *.chm").Select(Path.GetFileName).FirstOrDefault(), symbols.ToArray());
            _catalog[path] = (stamp, index);
            return index;
        }
        finally { context.Unload(); }
    }

    private static string Direction(ParameterInfo p) => !p.ParameterType.IsByRef ? "" : p.IsOut && !p.IsIn ? "out " : p.IsIn && !p.IsOut ? "in " : "ref ";
    private static string? DefaultText(ParameterInfo p)
    {
        if (!p.HasDefaultValue) return null;
        if (p.ParameterType.IsEnum && p.DefaultValue is { } value)
            return Enum.GetName(p.ParameterType, value) is { } item ? $"{p.ParameterType.Name}.{item}" : $"({p.ParameterType.Name}){value}";
        return p.DefaultValue is string s ? JsonSerializer.Serialize(s) : FormatDefaultValue(p.DefaultValue);
    }

    private static readonly (string Terms, string[] Members)[] Lookup =
    [
        ("react", ["JointReact","BaseReact","BaseReactWithCentroid"]),
        ("drift", ["StoryDrifts","JointDrifts"]),
        ("shell", ["AreaForceShell","AreaJointForceShell","AreaStressShell"]),
        ("modifier", ["SetModifiers","GetModifiers"]),
        ("stiffness", ["SetModifiers","GetModifiers"]),
        ("punch", ["GetTableForDisplayArray","GetAllFieldsInTable","GetAllTables"]),
        ("soil", ["GetTableForDisplayArray","GetAllFieldsInTable","GetAllTables"]),
        ("strip", ["GetAllTables","GetAllFieldsInTable","GetTableForDisplayArray","SetTableForEditingArray","ApplyEditedTables"]),
        ("plugin", ["Main","cPluginContract","cPluginCallback","Finish","Info","GetModelFilename"]),
        ("current model", ["Main","GetModelFilename","SapModel"])
    ];

    public static IEnumerable<Symbol> Search(ApiIndex index, string query)
    {
        string q = query.Trim().ToLowerInvariant().Replace("storey","story");
        if (q.Length is 0 or > 180) throw new ArgumentException("query requires 1–180 characters.");
        var hints = Lookup.Where(x => q.Contains(x.Terms, StringComparison.Ordinal)).SelectMany(x => x.Members).Distinct().ToArray();
        string[] words = Regex.Matches(q, "[a-z0-9_]{3,}").Select(m => m.Value.TrimEnd('s'))
            .Where(w => w.Length >= 3 && w is not ("how" or "the" or "return" or "which" or "for" or "api" or "retrieve" or "from" or "what" or "method" or "inside" or "obtain")).Distinct().ToArray();
        int Score(Symbol s)
        {
            string key = $"{s.Type}.{s.Name}".ToLowerInvariant();
            if (key.EndsWith("." + q, StringComparison.Ordinal) || key == q) return 1000;
            int rank = Array.IndexOf(hints, s.Name);
            int score = rank < 0 ? 0 : 150 - 5 * rank;
            if (rank >= 0 && s.Name == "Main" && s.Type.EndsWith(".cPluginContract",StringComparison.Ordinal)) score += 20;
            if (rank >= 0 && q.Contains("base") && s.Name == "BaseReact") score += 20;
            if (rank >= 0 && q.Contains("column") && s.Name == "JointReact") score += 20;
            if (rank >= 0 && q.Contains("frame") && s.Type.EndsWith(".cFrameObj",StringComparison.Ordinal)) score += 12;
            if (rank >= 0 && q.Contains("area") && s.Type.EndsWith(".cAreaObj",StringComparison.Ordinal)) score += 12;
            if (s.Name.Contains(q, StringComparison.OrdinalIgnoreCase)) score += 200;
            if (s.Kind == "method" && q.Contains("assign") && s.Name.StartsWith("Set", StringComparison.Ordinal) && score > 0) score += 10;
            return score + words.Count(w => key.Contains(w, StringComparison.Ordinal));
        }
        return index.Symbols.Select(s => (s, score:Score(s))).Where(x => x.score > 0)
            .OrderByDescending(x => x.score).ThenBy(x => x.s.Type, StringComparer.Ordinal).ThenBy(x => x.s.Signature, StringComparer.Ordinal).Select(x => x.s);
    }

    private string SearchApi(string query, string? version, string library, int offset, int take)
    {
        var index = ReadApiIndex(version, library);
        var hits = Search(index, query).ToArray();
        if (offset < 0 || offset > 100000) return Err("Invalid offset.");
        take = Math.Clamp(take, 1, 20);
        var page = hits.Skip(offset).Take(take).ToArray();
        string q = query.ToLowerInvariant();
        string? note = q.Contains("strip")
            ? "Table discovery is a lead only. A connectivity table or generic importer does not establish support for creating strips."
            : q.Contains("punch") || q.Contains("soil")
            ? "Check the live catalog, version, units and selected cases. Verify design completion separately before displaying ratios."
            : q.Contains("column") && q.Contains("react")
            ? "A support joint reaction differs from a column end force. Check point support, axes, case, step and end station."
            : q.Contains("plugin") || q.Contains("current model")
            ? "Use the model passed by reference to Main. Do not reconnect or exit the host."
            : null;
        return Ok(new
        {
            product = _product.ProductName, library, index.Assembly, index.HostVersion, index.FileVersion, index.Framework,
            index.Sha256, index.Dependencies, index.HelpFile, total = hits.Length, offset,
            next_offset = offset + page.Length < hits.Length ? offset + page.Length : (int?)null,
            hits = page, note, evidence = "DLL signature verified only. Ranked candidates may include table access methods. Verify host support, schema, output selection, signs and units.",
            examples = "Use the matching plugin template or SDK examples. Native Main receives the host model. Do not reconnect."
        });
    }
}
