using BetterRDP.Core;
using BetterRDP.Core.Services;

namespace BetterRDP.WindowsHost.Settings;

public sealed class ServiceStartupRegistration : IStartupRegistration
{
    private readonly IBackgroundServiceControl _services;
    private readonly ILegacyLoginStartup _legacyLogin;

    public ServiceStartupRegistration()
        : this(new WindowsBackgroundServiceControl(), new HkcuRunValueCleanup())
    {
    }

    internal ServiceStartupRegistration(IBackgroundServiceControl services, ILegacyLoginStartup legacyLogin)
    {
        _services = services;
        _legacyLogin = legacyLogin;
    }

    public bool IsEnabled()
        => _services.GetStart(BetterRdpBackgroundService.Name) == BackgroundServiceStart.Automatic;

    public void SetEnabled(bool enabled, string executablePath)
    {
        if (enabled)
        {
            if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
            {
                throw new HostOperationException(L.Get("settings.startup.missingpath"));
            }

            _services.EnableAutomatic(
                BetterRdpBackgroundService.Name,
                BetterRdpBackgroundService.DisplayName,
                BetterRdpBackgroundService.Description,
                executablePath);
        }
        else
        {
            _services.DisableAndStop(BetterRdpBackgroundService.Name);
        }

        _legacyLogin.Remove();
    }

    public void StopUntilNextBoot()
        => _services.StopLeavingStartMode(BetterRdpBackgroundService.Name);

    public void RemoveLegacyUserLoginEntry() => _legacyLogin.Remove();
}
