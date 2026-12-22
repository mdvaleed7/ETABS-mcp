using Microsoft.Extensions.DependencyInjection;
using OptiStruct.Application.Audit;
using OptiStruct.Application.Interfaces;
using OptiStruct.Application.Services;
using OptiStruct.Desktop.ViewModels;
using OptiStruct.Desktop.Views;
using OptiStruct.Etabs.Gateway;
using OptiStruct.Etabs.Transport;

namespace OptiStruct.Desktop.Infrastructure;

public static class ServiceRegistration
{
    public static ServiceProvider BuildServiceProvider(object? inProcessSapModel = null, string hostMode = "StandaloneDesktop", Type? sapModelContract = null)
    {
        var services = new ServiceCollection();

        string auditPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OptiStruct.ETABS", "audit-log.jsonl");

        services.AddSingleton<IAuditLogger>(_ => new AuditLogger(auditPath));
        services.AddSingleton<ICsiComTransport>(_ =>
        {
            var transport = new WindowsEtabsComTransport();
            if (inProcessSapModel is not null)
                transport.AttachInProcessSapModel(inProcessSapModel, sapModelContract, hostMode);
            return transport;
        });
        services.AddSingleton<IEtabsGateway, EtabsApiGateway>();
        services.AddSingleton<OptiStructWorkspaceService>();
        services.AddSingleton<DashboardViewModel>();
        services.AddTransient<DashboardWindow>();

        return services.BuildServiceProvider();
    }
}
