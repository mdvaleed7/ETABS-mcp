using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Expression = System.Linq.Expressions.Expression;
using System.Runtime.Loader;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

sealed class BindingTraceListener : TraceListener
{
    public List<string> Errors { get; } = new();
    public override void Write(string? message) { }
    public override void WriteLine(string? message)
    {
        if (!string.IsNullOrWhiteSpace(message))
            Errors.Add(message);
    }
}

sealed class PluginContext(string api) : AssemblyLoadContext(isCollectible:true)
{
    protected override Assembly? Load(AssemblyName n)
    {
        if (n.Name == Path.GetFileNameWithoutExtension(api))
            return Default.Assemblies.FirstOrDefault(a=>a.GetName().Name==n.Name) ?? Default.LoadFromAssemblyPath(api);
        return null; // WPF shared from default context
    }
}
static class Program
{
    static object? fake;
    static bool fail;
    static Action? readHook;
    static object ReadFake()
    {
        readHook?.Invoke();
        if(fail) throw new InvalidOperationException("Seeded QA disconnected model");
        return fake!;
    }
    static void Assert(bool b,string why){ if(!b)throw new Exception(why); }
    static T Get<T>(Type t, object o,string name)=> (T)t.GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(o)!;
    static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            var nested = FindDescendant<T>(child);
            if (nested is not null) return nested;
        }
        return null;
    }
    static void Finish(Task t)
    {
        var frame=new DispatcherFrame();
        _=t.ContinueWith(_=>frame.Continue=false,TaskScheduler.Default);
        if(!t.IsCompleted) Dispatcher.PushFrame(frame);
        t.GetAwaiter().GetResult();
    }
    // Uses a real generated WPF assembly with fake rows. This cannot establish native CSI acceptance.
    static void CheckReview(Assembly a, string name)
    {
        var row=a.GetType(name+".Row",true)!;
        var snapshot=a.GetType(name+".Snapshot",true)!;
        var reviewType=a.GetType(name+".Review",true)!;
        bool isPreview=(bool)(reviewType.GetProperty("IsPreview",BindingFlags.Static|BindingFlags.Public)?.GetValue(null) ?? false);
        var rows=Array.CreateInstance(row,4);
        rows.SetValue(Activator.CreateInstance(row,"Model","File","<unsafe & name>","Observed"),0);
        rows.SetValue(Activator.CreateInstance(row,"QA","QA_UNIT","10 kN","Review"),1);
        rows.SetValue(Activator.CreateInstance(row,"QA","Opening","Opening (no section property expected)","Opening"),2);
        rows.SetValue(Activator.CreateInstance(row,"QA","Other","none","Missing"),3);
        var populatedUnlocked=Activator.CreateInstance(snapshot,"QA 24.0.0",@"C:\QA\synthetic.mcp-copy.edb","kN_m_C",DateTimeOffset.UtcNow,rows,false)!;
        var emptyLocked=Activator.CreateInstance(snapshot,"QA 24.0.0",@"C:\QA\synthetic.mcp-copy.edb","kN_m_C",DateTimeOffset.UtcNow,Array.CreateInstance(row,0),true)!;
        fake=populatedUnlocked;
        var ftype=typeof(Func<>).MakeGenericType(snapshot);
        var getter=Expression.Lambda(ftype,Expression.Convert(Expression.Call(typeof(Program).GetMethod("ReadFake",BindingFlags.Static|BindingFlags.NonPublic)!),snapshot)).Compile();
        var windowType=a.GetType(name+".MainWindow",true)!;
        int calls=0, last=-1;
        Action<int> done=code=>{calls++;last=code;};
        var ctor=windowType.GetConstructor(BindingFlags.Instance|BindingFlags.NonPublic,null,new[]{ftype, typeof(Action<int>)},null)!;
        var w=(Window)ctor.Invoke(new object[]{getter,done});
        var pluginType=a.GetType(name+".cPlugin",false);
        var enableKbd=pluginType?.GetMethod("TryEnableModelessKeyboardInterop",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public);
        if(enableKbd is not null) Assert((bool)enableKbd.Invoke(null,new object[]{w})!,"TryEnableModelessKeyboardInterop returned false on Windows desktop host.");
        w.WindowStartupLocation=WindowStartupLocation.Manual;
        w.Left=SystemParameters.VirtualScreenLeft-1700; w.Top=0; w.Width=1120; w.Height=720;
        w.ShowInTaskbar=false; w.ShowActivated=false;
        var vm=w.DataContext!; var type=vm.GetType();
        object? Read(string key)=>type.GetProperty(key)!.GetValue(vm);
        void Set(string key,object value)=>type.GetProperty(key)!.SetValue(vm,value);
        ICommand Cmd(string key)=>(ICommand)Read(key)!;
        bool Exportable()=>Cmd("Export").CanExecute(null);
        void Load()=>Finish((Task)type.GetMethod("Load",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(vm,null)!);

        // Verify busy state & STA execution inside read callback
        bool busyChecked=false;
        readHook=()=>
        {
            busyChecked=true;
            Assert(Thread.CurrentThread.GetApartmentState()==ApartmentState.STA,"CSI read must run on STA thread.");
            Assert((bool)Read("Busy")!,"Busy must be true while reading.");
            Assert(!(bool)Read("IsNotBusy")!,"IsNotBusy must be false while reading.");
            Assert(!Cmd("Refresh").CanExecute(null),"Refresh must be disabled while busy.");
            Assert(!Cmd("Theme").CanExecute(null),"Theme must be disabled while busy.");
            Assert(!Cmd("Export").CanExecute(null),"Export must be disabled while busy.");
            Assert(!Cmd("ClearFilters").CanExecute(null),"ClearFilters must be disabled while busy.");
        };
        // Load before Show to make the ContentRendered handler deterministic in the fake host.
        Load(); readHook=null;
        Assert(busyChecked,"Read callback hook did not execute.");
        w.Show(); w.UpdateLayout();

        // Header, scope badge, stale banner, DataGrid virtualization & clipboard support
        string scope=(string)Read("ScopeBadge")!;
        if(isPreview) Assert(scope=="Preview only: no changes to the model",$"Expected preview disclaimer badge, got '{scope}'.");
        else Assert(scope.Contains("no changes to the model",StringComparison.OrdinalIgnoreCase),$"Expected read-only scope badge, got '{scope}'.");
        Assert((string)Read("Model")! =="synthetic.mcp-copy.edb","Header Model mismatch.");
        Assert((string)Read("HostVersion")! =="QA 24.0.0","Header HostVersion mismatch.");
        Assert((string)Read("Units")! =="kN_m_C","Header Units mismatch.");
        Assert((string)Read("SnapshotTime")! !="—","Header SnapshotTime missing.");
        Assert((Visibility)Read("StaleVisibility")! == Visibility.Visible,"Expected stale banner on unlocked model.");
        Assert(Exportable() && (string)Read("Count")! == "4 of 4 rows","Cannot export complete snapshot.");
        var grid=FindDescendant<DataGrid>(w);
        Assert(grid is not null && grid.EnableRowVirtualization,"Expected virtualized DataGrid.");
        Assert(grid!.Columns.Count==4,"Expected 4 DataGrid columns.");
        Assert(grid.Columns.All(c=>c.ClipboardContentBinding is not null),"Every DataGrid column must support Ctrl+C clipboard copy.");

        // Group + search filtering and refresh preservation
        Set("Group","QA"); Set("Search","qa_unit");
        Load();
        Assert((string)Read("Count")! == "1 of 4 rows" && (string)Read("Group")! == "QA","Refresh lost selected view or search.");

        // No-match state & ClearFilters recovery
        Set("Search","__NO_MATCH__");
        Assert((string)Read("Count")! == "0 of 4 rows" && (Visibility)Read("StateCardVisibility")! == Visibility.Visible && (Visibility)Read("ClearFiltersVisibility")! == Visibility.Visible,"No-match state failed.");
        Cmd("ClearFilters").Execute(null);
        Assert((string)Read("Count")! == "4 of 4 rows" && (Visibility)Read("GridVisibility")! == Visibility.Visible,"ClearFilters failed to restore rows.");

        // Empty state (0 rows, locked model)
        fake=emptyLocked; Load();
        Assert((string)Read("Count")! == "0 of 0 rows" && (Visibility)Read("StateCardVisibility")! == Visibility.Visible && (Visibility)Read("StaleVisibility")! == Visibility.Collapsed,"Empty state failed.");

        // Restore populated rows, toggle theme, and exercise 150%/200% equivalent logical widths
        fake=populatedUnlocked; Load();
        Cmd("Theme").Execute(null); w.UpdateLayout();
        w.Width=746; w.Height=520; w.UpdateLayout();
        w.Width=640; w.Height=480; w.UpdateLayout();

        // HTML report escaping & preview disclaimer
        var html=(string)a.GetType(name+".Report",true)!.GetMethod("Render",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic)!.Invoke(null,new[]{fake})!;
        Assert(!html.Contains("<unsafe") && html.Contains("&lt;unsafe") && html.Contains("QA_UNIT"),"Unsafe or incomplete HTML.");
        if(isPreview) Assert(html.Contains("Preview only: no changes to the model"),"Missing preview disclaimer in HTML export.");

        // Error state: fail-closed with zero stale header or row values
        fail=true; Load();
        Assert(!Exportable() && (string)Read("Count")! == "0 of 0 rows","Stale export or row count on read failure.");
        Assert((string)Read("Model")! == "Unavailable" && (string)Read("HostVersion")! == "—" && (string)Read("Units")! == "—" && (string)Read("SnapshotTime")! == "—","Stale header metadata retained after read failure.");
        Assert((Visibility)Read("ErrorVisibility")! == Visibility.Visible,"Error banner not visible after read failure.");

        // Recovery after disconnect
        fail=false; Load(); Assert(Exportable() && (string)Read("Count")! == "4 of 4 rows","No recovery after disconnect.");
        w.Close(); Assert(calls==1 && last==0 && w.DataContext is null,"Incorrect close lifecycle.");
        fake=null;
    }

    [STAThread]
    static int Main(string[] args)
    {
        var bindingListener = new BindingTraceListener();
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error | SourceLevels.Warning;
        PresentationTraceSources.DataBindingSource.Listeners.Add(bindingListener);
        try
        {
            Assert(Application.Current is null,"Expected no WPF app to emulate CSI.");
            for(int i=0;i<args.Length;i+=2)
            {
                string path=args[i], api=args[i+1], name=Path.GetFileNameWithoutExtension(path);
                for(int cycle=1;cycle<=3;cycle++)
                {
                    var ctx=new PluginContext(api);
                    var a=ctx.LoadFromAssemblyPath(path);
                    Assert(!Array.Exists(a.GetReferencedAssemblies(),n=>n.Name!.StartsWith("Wpf.Ui")),"Native plugin references unsafe package");
                    if (a.GetType(name+".Snapshot") is not null)
                    {
                        CheckReview(a,name);
                        ctx.Unload();
                        Console.WriteLine($"{name} cycle {cycle} PASS mock review, busy-lock, states, filter, refresh, theme, DPI, encoded HTML, fail-closed, recover, close");
                        continue;
                    }
                    var modelType=a.GetType(name+".ModelSummary",true)!;
                    fake=Activator.CreateInstance(modelType, "QA 24/22", @"C:\TEST\synthetic.mcp-copy", "kN_m_C", false,2,1,0,5);
                    var fType=typeof(Func<>).MakeGenericType(modelType);
                    var getter=Expression.Lambda(fType,Expression.Convert(Expression.Call(typeof(Program).GetMethod("ReadFake",BindingFlags.Static|BindingFlags.NonPublic)!),modelType)).Compile();
                    var wt=a.GetType(name+".MainWindow",true)!;
                    int completeCount=0; int completeCode=-1;
                    Action<int> cb=code=>{ completeCount++; completeCode=code; };
                    var ctor=wt.GetConstructor(BindingFlags.Instance|BindingFlags.NonPublic,null,new[]{fType,typeof(Action<int>)},null)!;
                    var w=(Window)ctor.Invoke(new object[]{getter,cb});
                    w.WindowStartupLocation=WindowStartupLocation.Manual;
                    w.Left=SystemParameters.VirtualScreenLeft-4000;w.Top=SystemParameters.VirtualScreenTop-4000;
                    w.ShowActivated=false;w.ShowInTaskbar=false;w.Opacity=0;
                    var read=wt.GetMethod("LoadSummaryAsync",BindingFlags.Instance|BindingFlags.NonPublic)!;
                    var grid=Get<DataGrid>(wt,w,"_grid"); var exp=Get<Button>(wt,w,"_export");
                    var dark=Get<CheckBox>(wt,w,"_dark");
                    fail=false;
                    w.Show();
                    Finish(Dispatcher.CurrentDispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle).Task);
                    Finish((Task)read.Invoke(w,null)!);
                    Assert(exp.IsEnabled && grid.Items.Count==8,"Expected 8 rows + export on successful read.");
                    Assert(Get<TextBlock[]>(wt,w,"_values")[0].Text=="2","Expected mock joint count.");
                    dark.IsChecked=false; w.UpdateLayout();
                    if(cycle==1) {
                        var bmp=new RenderTargetBitmap(900,600,96,96,PixelFormats.Pbgra32);
                        bmp.Render((UIElement)w.Content);
                        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
                        using var fs=File.Create(Path.Combine(Path.GetDirectoryName(path)!,name+"-offscreen-light.png")); enc.Save(fs);
                    }
                    dark.IsChecked=true;
                    fail=true;
                    Finish((Task)read.Invoke(w,null)!);
                    Assert(!exp.IsEnabled && grid.Items.Count==0 && Get<TextBlock[]>(wt,w,"_values")[0].Text=="-","Stale data/export not cleared.");
                    fail=false; Finish((Task)read.Invoke(w,null)!);
                    Assert(grid.Items.Count==8 && exp.IsEnabled,"Refresh recovery failed.");
                    w.Close();
                    Assert(completeCount==1 && completeCode==0,"Mock completion callback incorrect.");
                    fake=null; ctx.Unload();
                    Console.WriteLine($"{name} cycle {cycle}: PASS no App; fresh collectible context; mock read/refresh/fail-closed/recover/themes/close callback");
                }
            }
            if (bindingListener.Errors.Count > 0)
            {
                Console.Error.WriteLine("WPF DATA BINDING WARNINGS/ERRORS DETECTED:");
                foreach (var err in bindingListener.Errors) Console.Error.WriteLine("  " + err);
                return 2;
            }
            Console.WriteLine("WPF BINDING TRACE: 0 errors, 0 warnings.");
            return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex); return 1;}
        finally
        {
            PresentationTraceSources.DataBindingSource.Listeners.Remove(bindingListener);
        }
    }
}
