using BetterRDP.Core.Models;

namespace BetterRDP.Connector;

public static class ConnectorSessionRetention
{
    public static readonly TimeSpan GracePeriod = TimeSpan.FromMinutes(30);

    public static bool ShouldLogoff(HostSession session, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (session.Protocol != SessionProtocol.Rdp
            || session.State != SessionConnectState.Disconnected
            || !SessionClientName.IsGenerated(session.ClientName)
            || session.DisconnectedUtc is not { } disconnected)
        {
            return false;
        }

        return nowUtc - disconnected >= GracePeriod;
    }
}
