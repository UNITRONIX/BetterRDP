using BetterRDP.Core.Models;

namespace BetterRDP.Core.Sessions;

/// <summary>
/// Sessions that are signed in but have no client attached. The main board hides these on purpose,
/// so without this view an operator cannot see or retire the largest class of leftovers on a shared
/// host: disconnected RDP sessions still holding a profile, running processes and consuming memory.
/// </summary>
public static class DisconnectedBoard
{
    /// <summary>Detached longest first, which is the order in which they deserve attention.</summary>
    public static IReadOnlyList<HostSession> SignedInDisconnected(IEnumerable<HostSession> sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        return sessions
            .Where(IsDetached)
            .OrderBy(session => session.DisconnectedUtc ?? DateTimeOffset.MaxValue)
            .ThenBy(session => session.SessionId)
            .ToArray();
    }

    /// <summary>
    /// A console session is never a detached leftover here: it is the machine's own session and
    /// every dangerous path treats it as untouchable.
    /// </summary>
    public static bool IsDetached(HostSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return session.Protocol == SessionProtocol.Rdp
               && session.State == SessionConnectState.Disconnected
               && !string.IsNullOrWhiteSpace(session.UserName);
    }

    /// <summary>
    /// How long the session has been detached. Null means Windows reported no disconnect time, and
    /// guessing from the logon time would retire sessions that were never idle in the first place.
    /// </summary>
    public static TimeSpan? DetachedFor(HostSession session, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(session);
        return session.DisconnectedUtc is { } disconnected && nowUtc > disconnected
            ? nowUtc - disconnected
            : null;
    }
}
