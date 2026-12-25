using BetterRDP.Core.Models;

namespace BetterRDP.Core.Engine;

public static class EngineUpdateEvaluator
{
    public static EngineUpdateState Evaluate(
        string? installedVersion,
        string? payloadVersion,
        bool filesOnDisk)
    {
        if (!filesOnDisk || string.IsNullOrWhiteSpace(installedVersion) || string.IsNullOrWhiteSpace(payloadVersion))
        {
            return EngineUpdateState.Unknown;
        }

        var installed = Parse(installedVersion);
        var payload = Parse(payloadVersion);
        if (installed is null || payload is null)
        {
            return EngineUpdateState.Unknown;
        }

        return payload > installed
            ? EngineUpdateState.UpdateAvailable
            : EngineUpdateState.UpToDate;
    }

    private static Version? Parse(string raw)
    {
        var value = raw.Trim();
        if (value.StartsWith('v') || value.StartsWith('V'))
        {
            value = value[1..];
        }

        var suffix = value.IndexOfAny(['-', '+']);
        if (suffix >= 0)
        {
            value = value[..suffix];
        }

        return Version.TryParse(value, out var version)
            ? new Version(version.Major, version.Minor, Math.Max(version.Build, 0), Math.Max(version.Revision, 0))
            : null;
    }
}
