using BetterRDP.Core.Models;
using BetterRDP.Core.Sessions;

namespace BetterRDP.Core.Tests;

/// <summary>
/// Multi-session board / watch scenarios that do not require a live mstsc logon.
/// Real concurrent RDP still needs a manual client; these cover host-side list logic.
/// </summary>
public sealed class MultiSessionScenarioTests
{
    [Fact]
    public void Board_keeps_console_and_two_concurrent_rdp_sessions()
    {
        var visible = SessionBoard.Visible(
        [
            Session(1, SessionConnectState.Active, SessionProtocol.Console, "ewa"),
            Session(2, SessionConnectState.Listen, SessionProtocol.Other),
            Session(3, SessionConnectState.Active, SessionProtocol.Rdp, "anna", "10.0.0.8"),
            Session(4, SessionConnectState.Active, SessionProtocol.Rdp, "ola", "10.0.0.9"),
            Session(5, SessionConnectState.Idle, SessionProtocol.Other)
        ]);

        Assert.Equal(new[] { 1, 3, 4 }, visible.Select(s => s.SessionId).ToArray());
        Assert.Equal(2, visible.Count(s => s.Protocol == SessionProtocol.Rdp));
        Assert.All(visible.Where(s => s.Protocol == SessionProtocol.Rdp), s => Assert.False(string.IsNullOrWhiteSpace(s.ClientAddress)));
    }

    [Fact]
    public void Board_keeps_disconnected_rdp_with_user_for_logoff()
    {
        var visible = SessionBoard.Visible(
        [
            Session(1, SessionConnectState.Active, SessionProtocol.Console, "ewa"),
            Session(7, SessionConnectState.Disconnected, SessionProtocol.Rdp, "anna"),
            Session(8, SessionConnectState.Disconnected, SessionProtocol.Rdp)
        ]);

        Assert.Equal(new[] { 1, 7 }, visible.Select(s => s.SessionId).ToArray());
    }

    [Fact]
    public void Watch_reports_second_rdp_connect_while_first_still_live()
    {
        var previous = SessionWatchDiff.Index(
        [
            Session(1, SessionConnectState.Active, SessionProtocol.Console, "ewa"),
            Session(3, SessionConnectState.Active, SessionProtocol.Rdp, "anna", "10.0.0.8")
        ]);
        var current = new[]
        {
            Session(1, SessionConnectState.Active, SessionProtocol.Console, "ewa"),
            Session(3, SessionConnectState.Active, SessionProtocol.Rdp, "anna", "10.0.0.8"),
            Session(4, SessionConnectState.Active, SessionProtocol.Rdp, "ola", "10.0.0.9")
        };

        var changes = SessionWatchDiff.Compare(previous, current);

        var connected = Assert.Single(changes);
        Assert.Equal(SessionWatchChangeKind.Connected, connected.Kind);
        Assert.Equal(4, connected.Session.SessionId);
        Assert.Equal("ola", connected.Session.UserName);
    }

    [Fact]
    public void Watch_reports_one_rdp_disconnect_while_sibling_stays()
    {
        var previous = SessionWatchDiff.Index(
        [
            Session(3, SessionConnectState.Active, SessionProtocol.Rdp, "anna", "10.0.0.8"),
            Session(4, SessionConnectState.Active, SessionProtocol.Rdp, "ola", "10.0.0.9")
        ]);
        var current = new[]
        {
            Session(3, SessionConnectState.Disconnected, SessionProtocol.Rdp, "anna"),
            Session(4, SessionConnectState.Active, SessionProtocol.Rdp, "ola", "10.0.0.9")
        };

        var changes = SessionWatchDiff.Compare(previous, current);

        var disconnected = Assert.Single(changes);
        Assert.Equal(SessionWatchChangeKind.Disconnected, disconnected.Kind);
        Assert.Equal(3, disconnected.Session.SessionId);

        var stillVisible = SessionBoard.Visible(current);
        Assert.Equal(new[] { 3, 4 }, stillVisible.Select(s => s.SessionId).ToArray());
    }

    [Fact]
    public void Watch_reports_forced_logoff_of_one_of_two_rdp_sessions()
    {
        var previous = SessionWatchDiff.Index(
        [
            Session(3, SessionConnectState.Active, SessionProtocol.Rdp, "anna"),
            Session(4, SessionConnectState.Active, SessionProtocol.Rdp, "ola")
        ]);
        var current = new[]
        {
            Session(4, SessionConnectState.Active, SessionProtocol.Rdp, "ola")
        };

        var changes = SessionWatchDiff.Compare(previous, current);

        var gone = Assert.Single(changes);
        Assert.Equal(SessionWatchChangeKind.Disconnected, gone.Kind);
        Assert.Equal(3, gone.Session.SessionId);
    }

    [Fact]
    public void Mapper_marks_rdp_tcp_stations_as_rdp_for_board()
    {
        Assert.Equal(SessionProtocol.Rdp, SessionMapper.MapProtocol(2, "RDP-Tcp#0"));
        Assert.Equal(SessionProtocol.Rdp, SessionMapper.MapProtocol(null, "RDP-Tcp#2"));
        Assert.Equal(SessionProtocol.Console, SessionMapper.MapProtocol(0, "RDP-Tcp#0"));
    }

    private static HostSession Session(
        int id,
        SessionConnectState state,
        SessionProtocol protocol,
        string user = "",
        string? address = null)
        => new(id, user, null, state, protocol, null, address, null, false);
}
