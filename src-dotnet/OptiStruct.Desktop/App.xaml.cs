using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using OptiStruct.Desktop.Infrastructure;
using OptiStruct.Desktop.Views;

namespace OptiStruct.Desktop;

public partial class App : System.Windows.Application
{
    private ServiceProvider? _services;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _services = ServiceRegistration.BuildServiceProvider();
        var window = _services.GetRequiredService<DashboardWindow>();
        MainWindow = window;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _services?.Dispose();
        base.OnExit(e);
    }
}
