using BetterRDP.Connector;
using BetterRDP.Core.Models;
using BetterRDP.Core.Services;

namespace BetterRDP.Connector.Tests;

public sealed class ConnectorSessionRetentionTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Generated_client_names_are_recognized()
    {
        var name = SessionClientName.Create("BRDP-AABBCCDD");
        Assert.True(SessionClientName.IsGenerated(name));
        Assert.False(SessionClientName.IsGenerated("CLIENT-PC"));
        Assert.False(SessionClientName.IsGenerated("BRDP123"));
        Assert.False(SessionClientName.IsGenerated("BRDPZZZZZZZZZZZ"));
        Assert.False(SessionClientName.IsGenerated(null));
    }

    [Fact]
    public void Disconnected_generated_session_qualifies_after_30_minutes()
    {
        var session = Disconnected(Now - ConnectorSessionRetention.GracePeriod);

        Assert.False(ConnectorSessionRetention.ShouldLogoff(session with { DisconnectedUtc = Now - TimeSpan.FromMinutes(29) }, Now));
        Assert.True(ConnectorSessionRetention.ShouldLogoff(session with { DisconnectedUtc = Now - TimeSpan.FromMinutes(30) }, Now));
        Assert.True(ConnectorSessionRetention.ShouldLogoff(session, Now));
    }

    [Fact]
    public void Active_console_foreign_and_unknown_sessions_are_never_selected()
    {
        var disconnected = Disconnected(Now - TimeSpan.FromHours(1));

        Assert.False(ConnectorSessionRetention.ShouldLogoff(disconnected with { State = SessionConnectState.Active }, Now));
        Assert.False(ConnectorSessionRetention.ShouldLogoff(disconnected with { Protocol = SessionProtocol.Console }, Now));
        Assert.False(ConnectorSessionRetention.ShouldLogoff(disconnected with { ClientName = "OFFICE-PC" }, Now));
        Assert.False(ConnectorSessionRetention.ShouldLogoff(disconnected with { DisconnectedUtc = null }, Now));
    }

    [Fact]
    public async Task Cleanup_logs_off_only_eligible_sessions()
    {
        var eligible = Disconnected(Now - TimeSpan.FromMinutes(45));
        var recent = Disconnected(Now - TimeSpan.FromMinutes(10)) with { SessionId = 3 };
        var monitor = new FakeMonitor([eligible, recent], [eligible, recent]);
        var cleanup = new DisconnectedSessionCleanup(monitor, new FakeLog());

        var count = await cleanup.SweepAsync(Now, CancellationToken.None);

        Assert.Equal(1, count);
        Assert.Equal(new[] { eligible.SessionId }, monitor.LoggedOff);
        Assert.Empty(monitor.Disconnected);
    }

    [Fact]
    public async Task Cleanup_rechecks_before_logoff()
    {
        var eligible = Disconnected(Now - TimeSpan.FromMinutes(45));
        var reconnected = eligible with { State = SessionConnectState.Active, DisconnectedUtc = null };
        var monitor = new FakeMonitor([eligible], [reconnected]);
        var cleanup = new DisconnectedSessionCleanup(monitor, new FakeLog());

        var count = await cleanup.SweepAsync(Now, CancellationToken.None);

        Assert.Equal(0, count);
        Assert.Empty(monitor.LoggedOff);
    }

    private static HostSession Disconnected(DateTimeOffset disconnectedUtc) => new(
        2,
        "alice",
        "DOMAIN",
        SessionConnectState.Disconnected,
        SessionProtocol.Rdp,
        SessionClientName.Create("BRDP-AABBCCDD"),
        "127.0.0.1",
        "RDP-Tcp#2",
        false,
        ConnectedUtc: disconnectedUtc.AddHours(-1),
        DisconnectedUtc: disconnectedUtc);

    private sealed class FakeMonitor : ISessionMonitor
    {
        private readonly Queue<IReadOnlyList<HostSession>> _responses;

        public FakeMonitor(params IReadOnlyList<HostSession>[] responses)
        {
            _responses = new Queue<IReadOnlyList<HostSession>>(responses);
        }

        public List<int> LoggedOff { get; } = [];

        public List<int> Disconnected { get; } = [];

        public Task<IReadOnlyList<HostSession>> GetSessionsAsync(CancellationToken cancellationToken)
            => Task.FromResult(_responses.Count > 0 ? _responses.Dequeue() : Array.Empty<HostSession>());

        public Task<TimeSpan?> GetIdleDurationAsync(int sessionId, CancellationToken cancellationToken)
            => Task.FromResult<TimeSpan?>(null);

        public Task DisconnectAsync(int sessionId, CancellationToken cancellationToken)
        {
            Disconnected.Add(sessionId);
            return Task.CompletedTask;
        }

        public Task LogoffAsync(int sessionId, CancellationToken cancellationToken)
        {
            LoggedOff.Add(sessionId);
            return Task.CompletedTask;
        }

        public Task SendMessageAsync(int sessionId, string title, string text, CancellationToken cancellationToken)
            => Task.CompletedTask;
    }

    private sealed class FakeLog : IAppLog
    {
        public string DirectoryPath => "";

        public void Write(BetterRDP.Core.Logging.AppLogLevel level, string source, string message, Exception? exception = null) { }

        public void Info(string source, string message) { }

        public void Warning(string source, string message) { }

        public void Error(string source, string message, Exception? exception = null) { }

        public IReadOnlyList<string> ReadRecentErrors(int maxEntries = 20) => [];
    }
}
