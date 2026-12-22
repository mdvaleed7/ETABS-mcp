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
                using var provider=(IDisposable)registration.GetMethod("BuildServiceProvider")!.Invoke(null,new object?[]{null,"Offline mock host",null})!;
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
                Assert(Descendants<TextBlock>(w).Any(t=>t.Text=="Stories (SI: meters" + ")" && Equals(t.Foreground,w.Resources["DashboardTextBrush"])),"Dark headings must use theme foreground");
                Assert(Equals(theme.Foreground,w.Resources["DashboardTextBrush"]),"Dark theme checkbox contrast missing");
                var qa=Descendants<Button>(w).Single(x=>Equals(x.Content,"Run QA"));
                Assert(!qa.IsEnabled,"Offline QA must be disabled.");
                Assert(Equals(qa.Foreground,w.Resources["DashboardMutedTextBrush"]),"Disabled button foreground contrast missing.");
                if(cycle==1 && args.Length>1){
                    w.Width=1100;w.Height=740;w.UpdateLayout();
                    var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)w.ActualWidth,(int)w.ActualHeight,96,96,PixelFormats.Pbgra32);
                    bitmap.Render((UIElement)w.Content);
                    var png=new System.Windows.Media.Imaging.PngBitmapEncoder();
                    png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                    using var file=File.Create(args[1]);png.Save(file);
                }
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

