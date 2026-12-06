using BetterRDP.Core.Models;
using BetterRDP.Core.Services;
using BetterRDP.Core.Sessions;

namespace BetterRDP.Core.Tests;

public sealed class SessionBoardTests
{
    [Fact]
    public async Task Visible_hides_listener_and_idle_and_sorts_by_id()
    {
        var fake = new FakeSessionMonitor
        {
            Sessions =
            {
                Session(8, SessionConnectState.Idle, SessionProtocol.Other),
                Session(3, SessionConnectState.Active, SessionProtocol.Rdp, "anna", "10.0.0.8"),
                Session(1, SessionConnectState.Listen, SessionProtocol.Other),
                Session(2, SessionConnectState.Disconnected, SessionProtocol.Console, "ewa")
            }
        };

        var visible = SessionBoard.Visible(await fake.GetSessionsAsync(CancellationToken.None));

        Assert.Equal(new[] { 2, 3 }, visible.Select(session => session.SessionId).ToArray());
        Assert.Equal("anna", visible[1].UserName);
    }

    [Fact]
    public void Visible_hides_empty_disconnected_slots()
    {
        var visible = SessionBoard.Visible(
        [
            Session(0, SessionConnectState.Disconnected, SessionProtocol.Console),
            Session(1, SessionConnectState.Active, SessionProtocol.Console, "ewa")
        ]);

        Assert.Equal(new[] { 1 }, visible.Select(session => session.SessionId).ToArray());
    }

    private static HostSession Session(
        int id,
        SessionConnectState state,
        SessionProtocol protocol,
        string user = "",
        string? address = null)
        => new(id, user, null, state, protocol, null, address, null, false);

    private sealed class FakeSessionMonitor : ISessionMonitor
    {
        public List<HostSession> Sessions { get; } = [];

        public Task<IReadOnlyList<HostSession>> GetSessionsAsync(CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<HostSession>>(Sessions);

        public Task DisconnectAsync(int sessionId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task LogoffAsync(int sessionId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task SendMessageAsync(int sessionId, string title, string text, CancellationToken cancellationToken)
            => Task.CompletedTask;
    }
}
