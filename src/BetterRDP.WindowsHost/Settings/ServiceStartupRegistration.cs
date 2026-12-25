using BetterRDP.Core.Services;

namespace BetterRDP.WindowsHost.Settings;

public sealed class ServiceStartupRegistration : IStartupRegistration
{
    private readonly ILegacyLoginStartup _legacyLogin;

    public ServiceStartupRegistration()
        : this(new HkcuRunValueCleanup())
    {
    }

    internal ServiceStartupRegistration(ILegacyLoginStartup legacyLogin)
    {
        _legacyLogin = legacyLogin;
    }

    public void RemoveLegacyUserLoginEntry() => _legacyLogin.Remove();
}
