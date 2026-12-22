using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Threading;

sealed class PluginContext(string dir) : AssemblyLoadContext(isCollectible:true)
{
    protected override Assembly? Load(AssemblyName n)
    {
        string file=Path.Combine(dir,n.Name+".dll");
        return File.Exists(file)?LoadFromAssemblyPath(file):null;
    }
}
static class Program
{
    static void Assert(bool value,string reason){if(!value)throw new Exception(reason);}
    static void Drain()=> Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
    static IEnumerable<T> Descendants<T>(DependencyObject o) where T:DependencyObject
    {
        if(o is T t) yield return t;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(o);i++)
            foreach(var x in Descendants<T>(VisualTreeHelper.GetChild(o,i))) yield return x;
    }
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            Assert(Application.Current is null,"Expected no WPF application.");
            var dir=Path.GetFullPath(args[0]);
            for(int cycle=1;cycle<=3;cycle++)
            {
                var ctx=new PluginContext(dir);
                var a=ctx.LoadFromAssemblyPath(Path.Combine(dir,"OptiStruct.Desktop.dll"));
                Assert(!a.GetReferencedAssemblies().Any(n=>n.Name!.StartsWith("Wpf.Ui")),"Unsafe dependency");
                var registration=a.GetType("OptiStruct.Desktop.Infrastructure.ServiceRegistration",true)!;
                using var provider=(IDisposable)registration.GetMethod("BuildServiceProvider")!.Invoke(null,new object?[]{null,"Offline mock host"})!;
                var vm=(provider as IServiceProvider)!.GetService(a.GetType("OptiStruct.Desktop.ViewModels.DashboardViewModel",true)!)!;
                var w=(Window)Activator.CreateInstance(a.GetType("OptiStruct.Desktop.Views.DashboardWindow",true)!,vm)!;
                w.WindowStartupLocation=WindowStartupLocation.Manual; w.Left=SystemParameters.VirtualScreenLeft-4000; w.Top=SystemParameters.VirtualScreenTop-4000;
                w.ShowActivated=false; w.ShowInTaskbar=false; w.Opacity=0;
                w.Show(); Drain(); w.UpdateLayout();
                var tabs=Descendants<TabControl>(w).Single();
                Assert(tabs.Items.Count==15,"Missing engineering modules.");
                var theme=(CheckBox)((FrameworkElement)w.Content).FindName("ThemeToggle");
                Assert(theme.IsChecked==true,"Default dark theme missing.");
                var original=w.Resources["DashboardBackgroundBrush"];
                theme.IsChecked=false;Drain(); Assert(!Equals(original,w.Resources["DashboardBackgroundBrush"]),"Theme didn't change.");
                theme.IsChecked=true;Drain();
                for(int j=0;j<tabs.Items.Count;j++)
                {
                    tabs.SelectedIndex=j; Drain(); w.UpdateLayout();
                    Assert(vm.GetType().GetProperty("SelectedModuleIndex")!.GetValue(vm) is int i && i==j,$"Module binding {j} failed.");
                    Assert(((TabItem)tabs.Items[j]).Content is FrameworkElement,$"Module content {j} absent.");
                }
                Assert(vm.GetType().GetProperty("IsConnected")!.GetValue(vm) is false,"Offline harness must never attach to CSI.");
                w.Close(); Drain(); ctx.Unload();
                Console.WriteLine($"Integrated dashboard cycle {cycle}: PASS no Application; 15 tab bindings; theme switch; disconnected; close.");
            }
            return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
