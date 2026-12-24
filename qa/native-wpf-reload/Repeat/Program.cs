using System;
using System.IO;
using System.Reflection;
using Expression = System.Linq.Expressions.Expression;
using System.Runtime.Loader;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;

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
    static object ReadFake()
    {
        if(fail) throw new InvalidOperationException("Seeded QA disconnected model");
        return fake!;
    }
    static void Assert(bool b,string why){ if(!b)throw new Exception(why); }
    static T Get<T>(Type t, object o,string name)=> (T)t.GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(o)!;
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
        var rows=Array.CreateInstance(row,3);
        rows.SetValue(Activator.CreateInstance(row,"Model","File","<unsafe & name>","Observed"),0);
        rows.SetValue(Activator.CreateInstance(row,"QA","QA_UNIT","10 kN","Review"),1);
        rows.SetValue(Activator.CreateInstance(row,"QA","Other","none","Missing"),2);
        fake=Activator.CreateInstance(snapshot,"QA","synthetic.mcp-copy","kN_m_C",DateTimeOffset.UtcNow,rows);
        var ftype=typeof(Func<>).MakeGenericType(snapshot);
        var getter=Expression.Lambda(ftype,Expression.Convert(Expression.Call(typeof(Program).GetMethod("ReadFake",BindingFlags.Static|BindingFlags.NonPublic)!),snapshot)).Compile();
        var windowType=a.GetType(name+".MainWindow",true)!;
        int calls=0, last=-1;
        Action<int> done=code=>{calls++;last=code;};
        var ctor=windowType.GetConstructor(BindingFlags.Instance|BindingFlags.NonPublic,null,new[]{ftype, typeof(Action<int>)},null)!;
        var w=(Window)ctor.Invoke(new object[]{getter,done});
        w.WindowStartupLocation=WindowStartupLocation.Manual;
        w.Left=SystemParameters.VirtualScreenLeft-1700; w.Top=0; w.Width=860; w.Height=580;
        w.ShowInTaskbar=false; w.ShowActivated=false;
        var vm=w.DataContext; var type=vm.GetType();
        object? Read(string key)=>type.GetProperty(key)!.GetValue(vm);
        void Set(string key,object value)=>type.GetProperty(key)!.SetValue(vm,value);
        bool Exportable()=>((System.Windows.Input.ICommand)Read("Export")!).CanExecute(null);
        void Load()=>Finish((Task)type.GetMethod("Load",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(vm,null)!);
        // Load before Show to make the ContentRendered handler deterministic in the fake host.
        Load(); w.Show(); w.UpdateLayout();
        Assert(Exportable() && (string)Read("Count")! == "3 of 3 rows","Cannot export complete snapshot.");
        Set("Group","QA"); Set("Search","qa_unit");
        Load();
        Assert((string)Read("Count")! == "1 of 3 rows" && (string)Read("Group")! == "QA","Refresh lost selected view or search.");
        ((System.Windows.Input.ICommand)Read("Theme")!).Execute(null);
        var html=(string)a.GetType(name+".Report",true)!.GetMethod("Render",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic)!.Invoke(null,new[]{fake})!;
        Assert(!html.Contains("<unsafe") && html.Contains("&lt;unsafe") && html.Contains("QA_UNIT"),"Unsafe or incomplete HTML.");
        fail=true; Load();
        Assert(!Exportable() && (string)Read("Count")! == "0 of 0 rows","Stale export on read failure.");
        fail=false; Load(); Assert(Exportable(),"No recovery after disconnect.");
        w.Close(); Assert(calls==1 && last==0 && w.DataContext is null,"Incorrect close lifecycle.");
        fake=null;
    }

    [STAThread]
    static int Main(string[] args)
    {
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
                        Console.WriteLine($"{name} cycle {cycle} PASS mock review, filter, refresh, theme, encoded HTML, disconnect, recover, close");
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
                    // Exercise actual WPF visual tree in a dedicated invisible window; no CSI COM.
                    w.Show();
                    // Loaded may already schedule a read; drain pending dispatcher work before explicit test.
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
            return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex); return 1;}
    }
}
