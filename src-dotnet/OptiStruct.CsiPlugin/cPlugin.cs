using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using OptiStruct.Desktop.Infrastructure;
using OptiStruct.Desktop.Views;

#if HAS_ETABS_API
using ETABSv1;
#endif

namespace OptiStruct.CsiPlugin;

/// <summary>
/// Genuine Native CSI ETABS Plugin Entry Point (verified against ETABSv1.dll v1.0.0.0 / .NETStandard 2.0):
/// - Implements ETABSv1.cPluginContract when compiled with local ETABSv1.dll (ETABS 22.7 / 23 / 24 x64).
/// - Guarantees ISapPlugin.Finish(int) is invoked exactly once on window close or startup error.
/// - Hosts the OptiStruct.Desktop MVVM window-scoped framework WPF dashboard directly on the ETABS UI thread
///   with the live host cSapModel injected into the DI container.
/// - Never copies or redistributes ETABSv1.dll (Private=False, ExcludeAssets=runtime).
/// </summary>
#if HAS_ETABS_API
public sealed class cPlugin : cPluginContract
{
    public const string PluginVersion = "1.0.0";

    public int Info(ref string Text)
    {
        Text =
            $"OptiStruct ETABS Native Plugin v{PluginVersion}{Environment.NewLine}" +
            $"Integrated window-scoped framework WPF MVVM Dashboard + Multi-Code Engineering Libraries (IS / ACI / AISC / Eurocode){Environment.NewLine}" +
            $"Target CSI API: ETABSv1.cPluginContract (ETABS 22.7 / 23 / 24 x64).{Environment.NewLine}" +
            "Includes Model QA, Materials & Sections, Load Patterns/Assignments/Combos, Seismic & Modal Checks, RCC/Steel/Foundation Design, and Audit Trail.";
        return 0;
    }

    public void Main(ref cSapModel SapModel, ref cPluginCallback ISapPlugin)
    {
        cPluginCallback? callback = ISapPlugin;
        int finishedFlag = 0;

        void FinishOnce(int code)
        {
            if (Interlocked.Exchange(ref finishedFlag, 1) != 0) return;
            try { callback?.Finish(code); }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"[OptiStruct.CsiPlugin] ISapPlugin.Finish({code}) warning during host teardown: {ex.Message}"); }
        }

        ServiceProvider? services = null;
        try
        {
            if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
            {
                throw new InvalidOperationException(
                    "CSI ETABS plugin Main() must execute on an STA UI thread to host the WPF dashboard.");
            }

            services = ServiceRegistration.BuildServiceProvider(
                inProcessSapModel: SapModel,
                hostMode: "NativeCsiPlugin",
                sapModelContract: typeof(cSapModel));

            var window = services.GetRequiredService<DashboardWindow>();
            window.Closed += (_, _) =>
            {
                try { services.Dispose(); }
                catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"[OptiStruct.CsiPlugin] ServiceProvider.Dispose warning on close: {ex.Message}"); }
                FinishOnce(0);
            };
            window.Show();
        }
        catch (Exception ex)
        {
            try { services?.Dispose(); }
            catch (Exception disposeEx) { System.Diagnostics.Trace.WriteLine($"[OptiStruct.CsiPlugin] ServiceProvider.Dispose warning on error: {disposeEx.Message}"); }
            System.Diagnostics.Trace.WriteLine($"[OptiStruct.CsiPlugin] Startup failed: {ex}");
            FinishOnce(1);
            MessageBox.Show(
                $"OptiStruct ETABS plugin failed to launch:\n{ex}",
                "OptiStruct ETABS Plugin Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }
}
#else
/// <summary>
/// CI compile-only placeholder emitted ONLY when ETABSv1.dll is absent on the build host.
/// NOT loadable by CSI ETABS — build with -p:EtabsApiPath=&lt;path-to-ETABSv1.dll&gt; on a Windows machine with ETABS installed.
/// </summary>
public static class CsiPluginBuildGuard
{
    public const bool CompiledWithEtabsApi = false;
    public const string Notice =
        "OptiStruct.CsiPlugin was compiled without ETABSv1.dll (CI compile-only mode). " +
        "Provide -p:EtabsApiPath=<path-to-ETABSv1.dll> to produce a CSI-loadable plugin implementing ETABSv1.cPluginContract.";
}
#endif
