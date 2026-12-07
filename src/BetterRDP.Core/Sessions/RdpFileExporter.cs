using BetterRDP.Core.Models;
using BetterRDP.Core.Services;

namespace BetterRDP.Core.Sessions;

public sealed class RdpFileExporter : IConnectionProfileExporter
{
    public string BuildRdpFile(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var host = RequireHost(profile);

        return string.Join("\r\n",
            $"full address:s:{host}",
            $"server port:i:{profile.Port}",
            "prompt for credentials:i:1",
            "authentication level:i:2",
            "negotiate security layer:i:1",
            "enablecredsspsupport:i:1",
            "");
    }

    public string BuildMstscCommand(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var host = RequireHost(profile);
        var target = profile.Port == 3389 ? host : $"{host}:{profile.Port}";
        return $"mstsc /v:{target}";
    }

    private static string RequireHost(ConnectionProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.Host))
        {
            throw new ArgumentException("Host jest wymagany.", nameof(profile));
        }

        var host = profile.Host.Trim();
        if (host.Contains('\r', StringComparison.Ordinal) || host.Contains('\n', StringComparison.Ordinal))
        {
            throw new ArgumentException("Host nie może zawierać znaków CR/LF.", nameof(profile));
        }

        if (profile.Port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(profile), "Port musi być w zakresie 1-65535.");
        }

        return host;
    }
}
