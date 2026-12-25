using BetterRDP.Core.Models;

namespace BetterRDP.Core.Engine;

/// <summary>
/// Detects engine health transitions that warrant a tray notification.
/// </summary>
public static class EngineWatchDiff
{
    public static bool BecameError(EngineStatus? previous, EngineStatus current)
    {
        ArgumentNullException.ThrowIfNull(current);

        if (previous is null)
        {
            return false;
        }

        if (current.Health == EngineHealth.Unhealthy && previous.Health != EngineHealth.Unhealthy)
        {
            return true;
        }

        return current.Health == EngineHealth.Degraded
            && previous.Health == EngineHealth.Healthy;
    }

    public static bool BecameUpdateAvailable(EngineStatus? previous, EngineStatus current)
    {
        ArgumentNullException.ThrowIfNull(current);

        return previous is not null
            && current.UpdateState == EngineUpdateState.UpdateAvailable
            && previous.UpdateState != EngineUpdateState.UpdateAvailable;
    }
}
