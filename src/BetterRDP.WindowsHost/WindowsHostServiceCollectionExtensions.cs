using BetterRDP.Core.Services;
using BetterRDP.Core.Sessions;
using BetterRDP.WindowsHost.Engine;
using BetterRDP.WindowsHost.Logging;
using BetterRDP.WindowsHost.Rdp;
using BetterRDP.WindowsHost.Security;
using BetterRDP.WindowsHost.Settings;
using BetterRDP.WindowsHost.Users;
using BetterRDP.WindowsHost.Wts;
using Microsoft.Extensions.DependencyInjection;

namespace BetterRDP.WindowsHost;

public static class WindowsHostServiceCollectionExtensions
{
    public static IServiceCollection AddBetterRdpWindowsHost(this IServiceCollection services)
    {
        services.AddSingleton<IAppLog>(FileAppLog.ForHost());
        services.AddSingleton<OperatorSessionService>();
        services.AddSingleton<IOperatorSession>(sp => sp.GetRequiredService<OperatorSessionService>());
        services.AddSingleton<ISessionMonitor, WtsSessionMonitor>();
        services.AddSingleton<IHostRdpStatus, WindowsRdpStatus>();
        services.AddSingleton<IRdpHostControl, WindowsRdpHostControl>();
        services.AddSingleton<IConnectionProfileExporter, RdpFileExporter>();
        services.AddSingleton<ISessionHostEngine, SessionHostEngine>();
        services.AddSingleton<IRdpUserDirectory, RemoteDesktopUsersDirectory>();
        services.AddSingleton<IAppSettingsStore, JsonAppSettingsStore>();
        services.AddSingleton<IHostPolicyStore>(sp => new MachinePolicyStore(sp.GetRequiredService<IAppLog>()));
        services.AddSingleton<IServiceManagement, WindowsServiceManagement>();
        services.AddSingleton<IStartupRegistration, ServiceStartupRegistration>();
        services.AddSingleton<IRdpListenerConfig, RegistryRdpListenerConfig>();
        return services;
    }
}
