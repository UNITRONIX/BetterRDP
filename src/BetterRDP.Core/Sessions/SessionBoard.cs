using BetterRDP.Core.Models;

namespace BetterRDP.Core.Sessions;

public static class SessionBoard
{
    public static IReadOnlyList<HostSession> Visible(IEnumerable<HostSession> sessions)
        => sessions
            .Where(IsVisible)
            .OrderBy(session => session.SessionId)
            .ToArray();

    public static bool IsVisible(HostSession session)
    {
        if (!SessionMapper.ShouldDisplay(session.State))
        {
            return false;
        }

        // Session 0 and other empty disconnected slots are services or leftovers, not people.
        return !(string.IsNullOrWhiteSpace(session.UserName)
            && session.State is SessionConnectState.Disconnected or SessionConnectState.Down or SessionConnectState.Init);
    }
}
