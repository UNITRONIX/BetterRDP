using BetterRDP.Core.Models;

namespace BetterRDP.Core.Sessions;

public enum SessionWatchChangeKind
{
    Connected,
    Disconnected
}

public sealed record SessionWatchChange(SessionWatchChangeKind Kind, HostSession Session);

/// <summary>
/// Compares two visible-session snapshots for tray notifications.
/// The first snapshot is a baseline — call with previous = null / empty after priming.
/// </summary>
public static class SessionWatchDiff
{
    public static IReadOnlyList<SessionWatchChange> Compare(
        IReadOnlyDictionary<int, HostSession>? previous,
        IReadOnlyList<HostSession> current)
    {
        ArgumentNullException.ThrowIfNull(current);

        if (previous is null || previous.Count == 0)
        {
            return [];
        }

        var changes = new List<SessionWatchChange>();
        var currentById = current.ToDictionary(session => session.SessionId);

        foreach (var session in current)
        {
            if (session.Protocol != SessionProtocol.Rdp)
            {
                continue;
            }

            if (!previous.TryGetValue(session.SessionId, out var before))
            {
                if (IsLive(session.State))
                {
                    changes.Add(new SessionWatchChange(SessionWatchChangeKind.Connected, session));
                }

                continue;
            }

            if (IsLive(before.State) && session.State == SessionConnectState.Disconnected)
            {
                changes.Add(new SessionWatchChange(SessionWatchChangeKind.Disconnected, session));
            }
        }

        foreach (var (id, before) in previous)
        {
            if (before.Protocol != SessionProtocol.Rdp || !IsLive(before.State))
            {
                continue;
            }

            if (!currentById.ContainsKey(id))
            {
                // Live RDP session vanished without a Disconnected snapshot (forced logoff).
                changes.Add(new SessionWatchChange(SessionWatchChangeKind.Disconnected, before));
            }
        }

        return changes;
    }

    public static Dictionary<int, HostSession> Index(IEnumerable<HostSession> sessions)
        => sessions.ToDictionary(session => session.SessionId);

    private static bool IsLive(SessionConnectState state)
        => state is SessionConnectState.Active
            or SessionConnectState.Connected
            or SessionConnectState.ConnectQuery
            or SessionConnectState.Shadow;
}
