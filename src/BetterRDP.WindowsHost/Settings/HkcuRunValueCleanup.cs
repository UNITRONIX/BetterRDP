using Microsoft.Win32;

namespace BetterRDP.WindowsHost.Settings;

internal sealed class HkcuRunValueCleanup : ILegacyLoginStartup
{
    internal const string ValueName = "BetterRDP";

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public void Remove()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        key?.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
