using BetterRDP.Core;
using Microsoft.Win32;

namespace BetterRDP.WindowsHost.Engine;

public static class TermServiceDllConfig
{
    internal const string ServiceParametersKey = @"SYSTEM\CurrentControlSet\Services\TermService\Parameters";
    internal const string ServiceDllValue = "ServiceDll";

    public static string? ReadServiceDll()
    {
        using var key = Registry.LocalMachine.OpenSubKey(ServiceParametersKey, writable: false);
        return key?.GetValue(ServiceDllValue) as string;
    }

    public static void WriteServiceDll(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new HostOperationException("Ścieżka ServiceDll jest pusta.");
        }

        using var key = Registry.LocalMachine.OpenSubKey(ServiceParametersKey, writable: true)
            ?? throw new HostOperationException("Brak klucza TermService\\Parameters. Uruchom BetterRDP jako administrator.");
        key.SetValue(ServiceDllValue, path, RegistryValueKind.ExpandString);
    }

    public static void RestoreDefaultTermsrv()
        => WriteServiceDll(@"%SystemRoot%\System32\termsrv.dll");

    public static string DefaultTermsrvPath
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "termsrv.dll");

    public static string? ReadTermsrvFileVersion()
    {
        var path = DefaultTermsrvPath;
        if (!File.Exists(path))
        {
            return null;
        }

        var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
        if (string.IsNullOrWhiteSpace(info.FileVersion))
        {
            return null;
        }

        var version = info.FileVersion.Trim();
        var space = version.IndexOf(' ');
        if (space > 0)
        {
            version = version[..space];
        }

        return version;
    }
}
