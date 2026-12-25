using BetterRDP.Core.Models;
using BetterRDP.Core.Sessions;

namespace BetterRDP.Core.Tests;

public sealed class SessionIdlePolicyTests
{
    [Fact]
    public void ShouldDisconnect_when_rdp_idle_meets_threshold()
    {
        var session = Rdp(SessionConnectState.Active);
        Assert.True(SessionIdlePolicy.ShouldDisconnect(
            session,
            TimeSpan.FromMinutes(30),
            enabled: true,
            minutes: 30));
    }

    [Fact]
    public void ShouldDisconnect_false_when_below_threshold()
    {
        var session = Rdp(SessionConnectState.Active);
        Assert.False(SessionIdlePolicy.ShouldDisconnect(
            session,
            TimeSpan.FromMinutes(29),
            enabled: true,
            minutes: 30));
    }

    [Fact]
    public void ShouldDisconnect_false_when_disabled()
    {
        var session = Rdp(SessionConnectState.Active);
        Assert.False(SessionIdlePolicy.ShouldDisconnect(
            session,
            TimeSpan.FromHours(2),
            enabled: false,
            minutes: 30));
    }

    [Fact]
    public void ShouldDisconnect_never_targets_console()
    {
        var session = new HostSession(
            1,
            "ewa",
            null,
            SessionConnectState.Active,
            SessionProtocol.Console,
            null,
            null,
            "Console",
            false);

        Assert.False(SessionIdlePolicy.ShouldDisconnect(
            session,
            TimeSpan.FromHours(2),
            enabled: true,
            minutes: 30));
    }

    [Fact]
    public void ShouldDisconnect_false_without_idle_sample()
    {
        Assert.False(SessionIdlePolicy.ShouldDisconnect(
            Rdp(SessionConnectState.Active),
            idleFor: null,
            enabled: true,
            minutes: 30));
    }

    [Fact]
    public void ClampMinutes_bounds_to_policy_range()
    {
        Assert.Equal(SessionIdlePolicy.MinMinutes, SessionIdlePolicy.ClampMinutes(1));
        Assert.Equal(SessionIdlePolicy.MaxMinutes, SessionIdlePolicy.ClampMinutes(10_000));
        Assert.Equal(45, SessionIdlePolicy.ClampMinutes(45));
    }

    private static HostSession Rdp(SessionConnectState state)
        => new(4, "anna", null, state, SessionProtocol.Rdp, "PC", "10.0.0.8", "RDP-Tcp#0", false);
}
