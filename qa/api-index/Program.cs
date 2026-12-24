using System.Text.Json;
using System.Text.RegularExpressions;
using EtabsMcp.Server;
using static EtabsMcp.Server.CsiPluginBuilderTools;

// Local SDK utility only. No live model, process attachment, or vendor file redistribution.
var json = new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };
ApiIndex Load(string path) => JsonSerializer.Deserialize<ApiIndex>(File.ReadAllText(path), json) ?? throw new InvalidDataException(path);
if (args is ["search", var input, var query])
{
    foreach (var hit in Search(Load(input), query).Take(25)) Console.WriteLine($"{hit.Type}  {hit.Signature}");
    return;
}
if (args is ["compare", var first, var second])
{
    static string Key(Symbol s) => $"{s.Type} {s.Kind} {s.Signature}";
    var a = Load(first).Symbols.Select(Key).ToHashSet();
    var b = Load(second).Symbols.Select(Key).ToHashSet();
    foreach (var x in a.Except(b).Order()) Console.WriteLine("- " + x);
    foreach (var x in b.Except(a).Order()) Console.WriteLine("+ " + x);
    return;
}
if (args is not ["export", var product, var version, var helpDir, var output] || product is not ("ETABS" or "SAFE"))
    throw new ArgumentException("export ETABS|SAFE major extracted-help-dir new-dir | search index.json \"query\" | compare first.json second.json");
var spec = product == "ETABS" ? CsiProductSpec.Etabs : CsiProductSpec.Safe;
using var adapter = new ComEtabsAdapter(spec);
var tools = new CsiPluginBuilderTools(adapter,spec);
var sdk = tools.ReadApiIndex(version);
string root = Path.GetDirectoryName(tools.ResolveLocalApiDllPath(version))!;
if (Directory.Exists(output)) throw new IOException("Use a new output directory.");
string help = Path.Combine(root,sdk.HelpFile ?? throw new FileNotFoundException("Installed API help missing."));
var topics = new Dictionary<string,List<string>>(StringComparer.Ordinal);
foreach (string f in Directory.EnumerateFiles(helpDir,"*.htm",SearchOption.AllDirectories))
{
    var title = Regex.Match(File.ReadAllText(f), @"<title>([\w.]+) (?:Interface|Class|Enumeration|Property|Method)\s*</title>",RegexOptions.IgnoreCase);
    if (!title.Success) continue;
    string k=title.Groups[1].Value;
    if (!topics.ContainsKey(k)) topics.Add(k,[]);
    topics[k].Add(Path.GetRelativePath(helpDir,f).Replace('\\','/'));
}
var links = new Dictionary<string,string[]>();
foreach (var s in sdk.Symbols)
{
    string type = s.Type.Split('.').Last();
    string key = s.Kind is "method" or "property" ? $"{type}.{s.Name}" : type;
    if (s.Kind != "value" && topics.TryGetValue(key, out var refs)) links[key] = refs.ToArray();
}
Directory.CreateDirectory(output);
void Save(string name,object item) => File.WriteAllText(Path.Combine(output,name+".json"),JsonSerializer.Serialize(item,json));
Save("product",sdk);
var common = tools.ReadApiIndex(version,"common");
Save("common",common);
Save("topics",new { sdk.HelpFile, HelpSha256=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(help))),
    Scope="Product API title matches only. Resolve against the matching installed CHM. A topic is not proof of overload behavior.", Links=links });
Console.WriteLine($"{product} {sdk.HostVersion} API {sdk.FileVersion}: {sdk.Symbols.Length} symbols / {sdk.Symbols.Count(s=>s.Kind=="method")} methods, {links.Count} CHM matches, {common.Symbols.Length} common symbols.");
