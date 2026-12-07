using BetterRDP.Core.Models;
using BetterRDP.Core.Sessions;

namespace BetterRDP.Core.Tests;

public sealed class SessionWatchDiffTests
{
    [Fact]
    public void Compare_skips_baseline_when_previous_empty()
    {
        var current = new[]
        {
            Session(3, SessionConnectState.Active, SessionProtocol.Rdp, "anna")
        };

        var changes = SessionWatchDiff.Compare(new Dictionary<int, HostSession>(), current);

        Assert.Empty(changes);
    }

    [Fact]
    public void Compare_reports_new_live_rdp_session()
    {
        var previous = SessionWatchDiff.Index(
        [
            Session(1, SessionConnectState.Active, SessionProtocol.Console, "ewa")
        ]);
        var current = new[]
        {
            Session(1, SessionConnectState.Active, SessionProtocol.Console, "ewa"),
            Session(4, SessionConnectState.Active, SessionProtocol.Rdp, "anna", "10.0.0.8")
        };

        var changes = SessionWatchDiff.Compare(previous, current);

        var connected = Assert.Single(changes);
        Assert.Equal(SessionWatchChangeKind.Connected, connected.Kind);
        Assert.Equal(4, connected.Session.SessionId);
    }

    [Fact]
    public void Compare_ignores_new_console_session()
    {
        var previous = SessionWatchDiff.Index(
        [
            Session(1, SessionConnectState.Active, SessionProtocol.Console, "ewa")
        ]);
        var current = new[]
        {
            Session(1, SessionConnectState.Active, SessionProtocol.Console, "ewa"),
            Session(2, SessionConnectState.Active, SessionProtocol.Console, "ola")
        };

        Assert.Empty(SessionWatchDiff.Compare(previous, current));
    }

    [Fact]
    public void Compare_reports_rdp_disconnect_transition()
    {
        var previous = SessionWatchDiff.Index(
        [
            Session(4, SessionConnectState.Active, SessionProtocol.Rdp, "anna", "10.0.0.8")
        ]);
        var current = new[]
        {
            Session(4, SessionConnectState.Disconnected, SessionProtocol.Rdp, "anna")
        };

        var changes = SessionWatchDiff.Compare(previous, current);

        var disconnected = Assert.Single(changes);
        Assert.Equal(SessionWatchChangeKind.Disconnected, disconnected.Kind);
        Assert.Equal(4, disconnected.Session.SessionId);
    }

    [Fact]
    public void Compare_reports_vanished_live_rdp_as_disconnect()
    {
        var previous = SessionWatchDiff.Index(
        [
            Session(4, SessionConnectState.Connected, SessionProtocol.Rdp, "anna")
        ]);

        var changes = SessionWatchDiff.Compare(previous, []);

        var disconnected = Assert.Single(changes);
        Assert.Equal(SessionWatchChangeKind.Disconnected, disconnected.Kind);
    }

    private static HostSession Session(
        int id,
        SessionConnectState state,
        SessionProtocol protocol,
        string user = "",
        string? address = null)
        => new(id, user, null, state, protocol, null, address, null, false);
}
