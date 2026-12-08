namespace BetterRDP.WindowsHost.Settings;

/// <summary>
/// Identity of the headless BetterRDP Windows service. The GUI manages this service;
/// the service process itself has no window.
/// </summary>
public static class BetterRdpBackgroundService
{
    public const string Name = "BetterRDP";

    public const string DisplayName = "BetterRDP";

    public static string Description => L.Get("settings.service.description");

    public const string ExecutableFileName = "BetterRDP.Service.exe";

    public static readonly TimeSpan KeepAliveInterval = TimeSpan.FromSeconds(30);

    public static string ResolveExecutablePath()
        => Path.Combine(AppContext.BaseDirectory, ExecutableFileName);
}
