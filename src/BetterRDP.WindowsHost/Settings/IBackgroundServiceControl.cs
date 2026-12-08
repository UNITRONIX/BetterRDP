namespace BetterRDP.WindowsHost.Settings;

internal enum BackgroundServiceStart
{
    Missing,
    Automatic,
    Other
}

internal interface IBackgroundServiceControl
{
    BackgroundServiceStart GetStart(string serviceName);

    void EnableAutomatic(string serviceName, string displayName, string description, string binaryPath);

    void DisableAndStop(string serviceName);

    void StopLeavingStartMode(string serviceName);
}

internal interface ILegacyLoginStartup
{
    void Remove();
}
