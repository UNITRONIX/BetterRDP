using BetterRDP.Core;
using BetterRDP.Core.Services;
using Microsoft.Win32;

namespace BetterRDP.WindowsHost.Settings;

public sealed class RegistryStartupRegistration : IStartupRegistration
{
    internal const string ValueName = "BetterRDP";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: false);
        return key?.GetValue(ValueName) is string;
    }

    public void SetEnabled(bool enabled, string executablePath)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true)
            ?? throw new HostOperationException("Brak klucza autostartu użytkownika.");
        if (!enabled)
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
            return;
        }

        if (string.IsNullOrWhiteSpace(executablePath))
        {
            throw new HostOperationException("Brak ścieżki programu do autostartu.");
        }

        key.SetValue(ValueName, $"\"{executablePath}\"");
    }
}
