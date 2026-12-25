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
        if (!IsLiveState(session))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(session.UserName))
        {
            return true;
        }

        // RDP client attached but Winlogon has not reported a user yet.
        return session.Protocol == SessionProtocol.Rdp
            && session.State is SessionConnectState.Connected
                or SessionConnectState.ConnectQuery
                or SessionConnectState.Init;
    }

    private static bool IsLiveState(HostSession session)
        => session.State switch
        {
            SessionConnectState.Active
                or SessionConnectState.Connected
                or SessionConnectState.ConnectQuery
                or SessionConnectState.Shadow => true,
            SessionConnectState.Init => session.Protocol == SessionProtocol.Rdp,
            _ => false
        };
}
