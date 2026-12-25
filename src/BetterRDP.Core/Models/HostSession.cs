namespace BetterRDP.Core.Models;

/// <summary>
/// One Windows session as read from WTS. Times are UTC; a null time means Windows reported 0
/// (never connected / never logged off) and must not be read as the epoch.
/// </summary>
public sealed record HostSession(
    int SessionId,
    string UserName,
    string? Domain,
    SessionConnectState State,
    SessionProtocol Protocol,
    string? ClientName,
    string? ClientAddress,
    string? WindowStation,
    bool IsCurrent,
    DateTimeOffset? ConnectedUtc = null,
    DateTimeOffset? DisconnectedUtc = null,
    DateTimeOffset? LoggedOnUtc = null,
    TimeSpan? IdleFor = null,
    DateTimeOffset? SnapshotUtc = null)
{
    /// <summary>A client is attached right now. Idle of a detached session is frozen at disconnect.</summary>
    public bool IsAttached => State is SessionConnectState.Active
        or SessionConnectState.Connected
        or SessionConnectState.Shadow;
}
