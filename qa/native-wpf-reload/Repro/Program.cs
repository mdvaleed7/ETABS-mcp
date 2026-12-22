using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

sealed class PrivateContext(string folder) : AssemblyLoadContext(isCollectible:true) {
    protected override Assembly? Load(AssemblyName n) {
        if (n.Name is null || !n.Name.StartsWith("Wpf.Ui")) return null;
        var p = Path.Combine(folder, n.Name + ".dll");
        return File.Exists(p) ? LoadFromAssemblyPath(p) : null;
    }
}
static class Program {
    [STAThread]
    static int Main(string[] args) {
        // Both contexts use the same WPF framework loaded in the default context.
        Console.WriteLine(typeof(System.Windows.Controls.TextBlock).Assembly.FullName);
        for (int i=1; i<=2; i++) {
            var c = new PrivateContext(args[0]);
            try {
                var a = c.LoadFromAssemblyPath(Path.Combine(args[0], "Wpf.Ui.dll"));
                var t = a.GetType("Wpf.Ui.Controls.TextBlockMetadata", true)!;
                RuntimeHelpers.RunClassConstructor(t.TypeHandle);
                Console.WriteLine($"Attempt {i}: PASS ({a.GetName().Version})");
            } catch (Exception ex) {
                Console.WriteLine($"Attempt {i}: FAIL {ex}");
                return 1;
            } finally { c.Unload(); }
        }
        return 0;
    }
}
