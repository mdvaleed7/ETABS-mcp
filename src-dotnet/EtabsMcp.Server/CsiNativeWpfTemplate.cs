namespace EtabsMcp.Server;

// The native host may reload private assemblies in new AssemblyLoadContexts.
// Use framework controls only; no plugin-global Application, dependency-property
// registration, compiled BAML pack-URI lookup or third-party theme metadata.
public sealed partial class CsiPluginBuilderTools
{
    private string BuildNativeWpfEntry(string name, string desc) => $$"""
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using {{ApiNamespace}};

namespace {{name}};

public class cPlugin : cPluginContract
{
    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    internal static bool TryAttachVerifiedOwner(Window window)
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        IntPtr owner = process.MainWindowHandle;
        if (owner == IntPtr.Zero || !IsWindow(owner) || !IsWindowVisible(owner))
            return false;
        if (GetWindowThreadProcessId(owner, out uint ownerPid) == 0 || ownerPid != (uint)process.Id)
            return false;
        new System.Windows.Interop.WindowInteropHelper(window).Owner = owner;
        window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        return true;
    }

    internal static bool TryEnableModelessKeyboardInterop(Window window)
    {
        try
        {
            var asm = Array.Find(AppDomain.CurrentDomain.GetAssemblies(),
                a => string.Equals(a.GetName().Name, "WindowsFormsIntegration", StringComparison.OrdinalIgnoreCase))
                ?? System.Reflection.Assembly.Load("WindowsFormsIntegration");
            var elementHost = asm?.GetType("System.Windows.Forms.Integration.ElementHost", throwOnError: false);
            var enable = elementHost?.GetMethod(
                "EnableModelessKeyboardInterop",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static,
                binder: null,
                types: new[] { typeof(Window) },
                modifiers: null);
            if (enable is null) return false;
            enable.Invoke(null, new object[] { window });
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning("Modeless keyboard interop setup skipped: {0}", ex.Message);
            return false;
        }
    }

    public int Info(ref string Text)
    {
        Text = "{{EscapeCSharp(name)}} - {{EscapeCSharp(desc)}}";
        return 0;
    }

    public void Main(ref cSapModel SapModel, ref cPluginCallback ISapPlugin)
    {
        var callback = ISapPlugin;
        int finished = 0;
        void Complete(int code)
        {
            if (Interlocked.Exchange(ref finished, 1) != 0) return;
            try { callback?.Finish(code); }
            catch (Exception ex) { System.Diagnostics.Trace.TraceError("CSI callback failed: {0}", ex); }
        }

        try
        {
            if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
                throw new InvalidOperationException("CSI native WPF plugin requires the owning STA thread.");
            var window = new MainWindow(SapModel, Complete);
            TryAttachVerifiedOwner(window);
            TryEnableModelessKeyboardInterop(window);
            window.Show();
        }
        catch (Exception ex)
        {
            // Include inner exceptions and type/stack details, unlike ex.Message alone.
            try { MessageBox.Show("Plugin startup error:\n" + ex, "{{EscapeCSharp(name)}}", MessageBoxButton.OK, MessageBoxImage.Error); }
            finally { Complete(1); }
        }
    }
}
""";
}
