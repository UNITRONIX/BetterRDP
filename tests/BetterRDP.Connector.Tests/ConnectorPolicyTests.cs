using BetterRDP.Core.Connector;
using BetterRDP.Connector;

namespace BetterRDP.Connector.Tests;

public sealed class ConnectorPolicyTests
{
    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now += delta;
    }

    [Theory]
    [InlineData("DOMAIN\\alice", "alice", "DOMAIN", "alice")]
    [InlineData(".\\bob", "bob", "", "bob")]
    [InlineData("carol@example.com", "carol@example.com", "", "carol")]
    [InlineData("dave", "dave", "", "dave")]
    [InlineData("  ", "", "", "")]
    public void ParsesAccountForms(string input, string user, string domain, string displayUser)
    {
        var account = ConnectorAccount.Parse(input);
        Assert.Equal(user, account.UserName);
        Assert.Equal(domain, account.Domain);
        Assert.Equal(displayUser, account.DisplayUser);
    }

    [Fact]
    public void AllowedAccountsMatchesBareAndQualifiedEntries()
    {
        Assert.True(ConnectorAccessPolicy.IsAllowed(ConnectorAccount.Parse("DOMAIN\\alice"), "alice, bob"));
        Assert.True(ConnectorAccessPolicy.IsAllowed(ConnectorAccount.Parse("bob"), "DOMAIN\\alice; bob"));
        Assert.False(ConnectorAccessPolicy.IsAllowed(ConnectorAccount.Parse("eve"), "DOMAIN\\alice; bob"));
        Assert.False(ConnectorAccessPolicy.IsAllowed(ConnectorAccount.Parse("OTHER\\alice"), "DOMAIN\\alice"));
        Assert.True(ConnectorAccessPolicy.IsAllowed(ConnectorAccount.Parse("DOMAIN\\alice"), "DOMAIN\\alice"));
        Assert.True(ConnectorAccessPolicy.IsAllowed(ConnectorAccount.Parse("carol@example.com"), "carol@example.com"));
        Assert.True(ConnectorAccessPolicy.IsAllowed(ConnectorAccount.Parse("anything"), ""));
    }

    [Fact]
    public void ThrottleBlocksAfterFailuresAndRecoversAfterLockout()
    {
        var clock = new ManualTimeProvider();
        var throttle = new ConnectorLoginThrottle(3, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(1), clock);

        for (var i = 0; i < 2; i++)
        {
            Assert.False(throttle.IsBlocked("DOMAIN\\alice", out _));
            throttle.RecordFailure("DOMAIN\\alice");
        }
        Assert.False(throttle.IsBlocked("domain\\alice", out _));
        throttle.RecordFailure("domain\\alice");
        Assert.True(throttle.IsBlocked("DOMAIN\\ALICE", out var retryAfter));
        Assert.True(retryAfter > TimeSpan.Zero);

        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.True(throttle.IsBlocked("DOMAIN\\alice", out _));
        clock.Advance(TimeSpan.FromSeconds(31));
        Assert.False(throttle.IsBlocked("DOMAIN\\alice", out _));
    }

    [Fact]
    public void ThrottleSuccessClearsFailuresAndWindowExpires()
    {
        var clock = new ManualTimeProvider();
        var throttle = new ConnectorLoginThrottle(2, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1), clock);

        throttle.RecordFailure("bob");
        throttle.RecordSuccess("bob");
        throttle.RecordFailure("bob");
        Assert.False(throttle.IsBlocked("bob", out _));

        clock.Advance(TimeSpan.FromSeconds(61));
        throttle.RecordFailure("bob");
        Assert.False(throttle.IsBlocked("bob", out _));
    }

    [Fact]
    public void SessionClientNameFitsWindowsLimitAndCarriesDevicePrefix()
    {
        var prefix = SessionClientName.DevicePrefix("BRDP-AABBCCDD");
        Assert.Equal(10, prefix.Length);
        Assert.StartsWith("BRDP", prefix);
        var name = SessionClientName.Create("BRDP-AABBCCDD");
        Assert.Equal(SessionClientName.MaxWindowsLength, name.Length);
        Assert.StartsWith(prefix, name);
        Assert.Equal(prefix, SessionClientName.DevicePrefix("brdp-aabbccdd"));
        Assert.NotEqual(prefix, SessionClientName.DevicePrefix("BRDP-11223344"));
    }

    [Theory]
    [InlineData("STATUS_LOGON_FAILURE [0xc000006d]", null, "invalid_credentials")]
    [InlineData("NULL password", "CredsspError", "invalid_credentials")]
    [InlineData("STATUS_ACCOUNT_LOCKED_OUT [0xc0000234]", "CredsspError", "account_unavailable")]
    [InlineData("STATUS_ACCOUNT_DISABLED", null, "account_unavailable")]
    [InlineData("Connection reset by peer", "Io", "rdp_unavailable")]
    [InlineData("something odd", "PduError", "rdp_unavailable")]
    public void MapsConnectionErrors(string text, string? kind, string expected)
    {
        Assert.Equal(expected, RdpErrorMapper.MapMessage(text, kind, connecting: true));
    }

    [Fact]
    public void MapsEstablishedErrorsToSessionFailed()
    {
        Assert.Equal("session_failed", RdpErrorMapper.MapMessage("Connection reset by peer", "Io", connecting: false));
        Assert.Equal("session_failed", RdpErrorMapper.MapMessage("something odd", "PduError", connecting: false));
    }

    [Fact]
    public void StatusMessagesDoNotLeakRawErrors()
    {
        var message = ConnectorErrorCodes.GenericMessage(ConnectorErrorCodes.RateLimited);
        Assert.Contains("failed", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password", message, StringComparison.OrdinalIgnoreCase);
        foreach (var code in new[]
                 {
                     ConnectorErrorCodes.InvalidCredentials,
                     ConnectorErrorCodes.AccountUnavailable,
                     ConnectorErrorCodes.EngineNotReady,
                     ConnectorErrorCodes.SessionLimit,
                     ConnectorErrorCodes.RdpUnavailable,
                     ConnectorErrorCodes.RateLimited,
                     ConnectorErrorCodes.SessionFailed
                 })
        {
            Assert.False(string.IsNullOrWhiteSpace(ConnectorErrorCodes.GenericMessage(code)));
        }
    }
}
