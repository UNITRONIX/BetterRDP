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

    public static RegistryValueKind ReadServiceDllKind()
    {
        using var key = Registry.LocalMachine.OpenSubKey(ServiceParametersKey, writable: false);
        if (key is null)
        {
            return RegistryValueKind.ExpandString;
        }

        try
        {
            return key.GetValueKind(ServiceDllValue);
        }
        catch (IOException)
        {
            return RegistryValueKind.ExpandString;
        }
    }

    public static void WriteServiceDll(string path, RegistryValueKind kind = RegistryValueKind.ExpandString)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new HostOperationException(L.Get("engine.servicedll.empty"));
        }

        if (kind is not (RegistryValueKind.ExpandString or RegistryValueKind.String))
        {
            kind = RegistryValueKind.ExpandString;
        }

        using var key = Registry.LocalMachine.OpenSubKey(ServiceParametersKey, writable: true)
            ?? throw new HostOperationException(L.Get("engine.servicedll.nokey"));
        key.SetValue(ServiceDllValue, path, kind);
    }

    public static void RestoreDefaultTermsrv()
        => WriteServiceDll(@"%SystemRoot%\System32\termsrv.dll", RegistryValueKind.ExpandString);

    public static void RestoreFromSnapshot(WindowsHostStateSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var kind = ParseKind(snapshot.ServiceDllKind);
        var path = string.IsNullOrWhiteSpace(snapshot.ServiceDll)
            ? @"%SystemRoot%\System32\termsrv.dll"
            : snapshot.ServiceDll.Trim();
        WriteServiceDll(path, kind);
    }

    public static WindowsHostStateSnapshot CaptureCurrent()
    {
        var current = ReadServiceDll();
        var kind = ReadServiceDllKind();
        return new WindowsHostStateSnapshot
        {
            CapturedUtc = DateTimeOffset.UtcNow,
            ServiceDll = string.IsNullOrWhiteSpace(current)
                ? @"%SystemRoot%\System32\termsrv.dll"
                : current.Trim(),
            ServiceDllKind = kind == RegistryValueKind.String ? "String" : "ExpandString"
        };
    }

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
        // Fixed FILEVERSION (FileMajor/Minor/Build/Private), same four numbers the
        // native DLL uses. The FileVersion string can carry a different package UBR.
        if (info.FileMajorPart == 0
            && info.FileMinorPart == 0
            && info.FileBuildPart == 0
            && info.FilePrivatePart == 0)
        {
            return null;
        }

        return string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}.{info.FilePrivatePart}");
    }

    public static bool MatchesSnapshot(string? serviceDll, WindowsHostStateSnapshot? snapshot)
    {
        if (snapshot is null)
        {
            return IsStockTermsrv(serviceDll);
        }

        return PathsEqual(serviceDll, snapshot.ServiceDll);
    }

    public static bool IsStockTermsrv(string? serviceDll)
    {
        if (string.IsNullOrWhiteSpace(serviceDll))
        {
            return true;
        }

        var expanded = Environment.ExpandEnvironmentVariables(serviceDll.Trim().Trim('"'));
        var fileName = Path.GetFileName(expanded);
        return string.Equals(fileName, "termsrv.dll", StringComparison.OrdinalIgnoreCase);
    }

    private static bool PathsEqual(string? left, string? right)
    {
        var a = NormalizePath(left);
        var b = NormalizePath(right);
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "";
        }

        return Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
    }

    private static RegistryValueKind ParseKind(string? kind)
        => string.Equals(kind, "String", StringComparison.OrdinalIgnoreCase)
            ? RegistryValueKind.String
            : RegistryValueKind.ExpandString;
}
