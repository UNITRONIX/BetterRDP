using BetterRDP.Core.Models;

namespace BetterRDP.Core.Sessions;


/// <summary>
/// Pure rules for auto-disconnecting idle RDP sessions. Console sessions are never targeted.
/// </summary>
public static class SessionIdlePolicy
{
    public const int DefaultMinutes = AppSettings.DefaultIdleDisconnectMinutes;
    public const int MinMinutes = 5;
    public const int MaxMinutes = 1440;

    public static int ClampMinutes(int minutes)
        => Math.Clamp(minutes, MinMinutes, MaxMinutes);

    public static bool ShouldDisconnect(
        HostSession session,
        TimeSpan? idleFor,
        bool enabled,
        int minutes)
    {
        if (!enabled || idleFor is null)
        {
            return false;
        }

        if (session.Protocol != SessionProtocol.Rdp)
        {
            return false;
        }

        if (session.State is not (
            SessionConnectState.Active
            or SessionConnectState.Connected
            or SessionConnectState.Shadow))
        {
            return false;
        }

        var threshold = TimeSpan.FromMinutes(ClampMinutes(minutes));
        return idleFor.Value >= threshold;
    }
}
