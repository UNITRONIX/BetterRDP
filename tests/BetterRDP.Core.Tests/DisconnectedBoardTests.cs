using BetterRDP.Core.Models;
using BetterRDP.Core.Sessions;

namespace BetterRDP.Core.Tests;

public sealed class DisconnectedBoardTests
{
    private static readonly DateTimeOffset Now = new(2026, 5, 6, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Signed_in_but_detached_sessions_get_their_own_view()
    {
        var sessions = new[]
        {
            Detached(7, "bo", hoursAgo: 3),
            new HostSession(
                1, "operator", null, SessionConnectState.Active, SessionProtocol.Console, null, null, "Console", true,
                DisconnectedUtc: Now.AddHours(-9)),
            new HostSession(
                2, "anna", null, SessionConnectState.Disconnected, SessionProtocol.Rdp, "LAPTOP", null, "RDP-Tcp#2", false,
                DisconnectedUtc: Now.AddHours(-1)),
            new HostSession(
                8, null!, null, SessionConnectState.Disconnected, SessionProtocol.Rdp, null, null, "RDP-Tcp#8", false,
                DisconnectedUtc: Now.AddHours(-30)),
            new HostSession(
                9, "temp", null, SessionConnectState.Listen, SessionProtocol.Rdp, null, null, "RDP-Tcp#9", false,
                DisconnectedUtc: Now.AddHours(-30))
        };

        var listed = DisconnectedBoard.SignedInDisconnected(sessions);

        Assert.Equal([7, 2], listed.Select(session => session.SessionId).ToArray());
    }

    [Fact]
    public void The_longest_detached_session_is_listed_first()
    {
        var sessions = new[] { Detached(7, "bo", hoursAgo: 1), Detached(9, "zoe", hoursAgo: 40), Detached(8, "ann", hoursAgo: 6) };
        var listed = DisconnectedBoard.SignedInDisconnected(sessions);

        Assert.Equal([9, 8, 7], listed.Select(session => session.SessionId).ToArray());
    }

    [Fact]
    public void Detached_without_a_timestamp_has_no_age_and_cannot_be_auto_retired()
    {
        var unknown = new HostSession(
            5, "bo", null, SessionConnectState.Disconnected, SessionProtocol.Rdp, null, null, "RDP-Tcp#5", false);

        Assert.Null(DisconnectedBoard.DetachedFor(unknown, Now));
        Assert.Null(DisconnectedBoard.DetachedFor(Detached(6, "ann", hoursAgo: -2), Now));
        Assert.Equal(TimeSpan.FromHours(3), DisconnectedBoard.DetachedFor(Detached(7, "bo", hoursAgo: 3), Now));
    }

    private static HostSession Detached(int sessionId, string user, int hoursAgo)
        => new(
            sessionId,
            user,
            null,
            SessionConnectState.Disconnected,
            SessionProtocol.Rdp,
            "LAPTOP",
            "10.0.0.8",
            $"RDP-Tcp#{sessionId}",
            false,
            DisconnectedUtc: Now.AddHours(-hoursAgo),
            SnapshotUtc: Now);
}
