using BetterRDP.Core.Models;
using BetterRDP.Core.Policy;

namespace BetterRDP.Core.Tests;

public sealed class SessionPolicyEngineTests
{
    private static readonly DateTimeOffset Now = new(2026, 5, 6, 12, 0, 0, TimeSpan.FromHours(2));

    [Fact]
    public void Evaluate_returns_nothing_when_enforcement_disabled()
    {
        var policy = new HostPolicy { EnforcementEnabled = false };
        Assert.Empty(SessionPolicyEngine.Evaluate([Attached(2, "anna", TimeSpan.FromHours(3))], policy, Now));
    }

    [Fact]
    public void Idle_disconnect_fires_at_threshold_and_reserves_a_grace_window()
    {
        var decision = Assert.Single(SessionPolicyEngine.Evaluate([Attached(2, "anna", TimeSpan.FromMinutes(31))], new HostPolicy(), Now));

        Assert.Equal(SessionPolicyEngine.RuleIdleDisconnect, decision.RuleId);
        Assert.Equal(EnforcementKind.Disconnect, decision.Kind);
        Assert.Equal(SuppressionReason.None, decision.Suppressed);
        Assert.Equal(60, decision.GraceSeconds);
        Assert.Equal(Now + TimeSpan.FromSeconds(60), decision.DueAtUtc);
        Assert.Equal(SessionPolicyEngine.MessageIdle, decision.MessageKey);
        Assert.Equal("anna", decision.Tokens["user"]);
        Assert.Equal("30", decision.Tokens["threshold"]);
    }

    [Fact]
    public void Idle_disconnect_does_not_fire_below_threshold()
    {
        Assert.Empty(SessionPolicyEngine.Evaluate([Attached(2, "anna", TimeSpan.FromMinutes(29))], new HostPolicy(), Now));
    }

    [Fact]
    public void Idle_logoff_wins_over_idle_disconnect_when_both_match()
    {
        var policy = new HostPolicy { IdleLogoffEnabled = true, IdleLogoffMinutes = 60 };
        var decision = Assert.Single(SessionPolicyEngine.Evaluate([Attached(2, "anna", TimeSpan.FromMinutes(90))], policy, Now));

        Assert.Equal(SessionPolicyEngine.RuleIdleLogoff, decision.RuleId);
        Assert.Equal(EnforcementKind.Logoff, decision.Kind);
        Assert.Equal(120, decision.GraceSeconds);
    }

    [Fact]
    public void Detached_session_is_never_judged_by_its_frozen_idle_time()
    {
        // Windows stops moving LastInputTime the moment the client detaches, so an idle reading on a
        // disconnected session says nothing about how long it has been sitting there.
        var session = Detached(3, "bo", disconnectedHoursAgo: 5, reportedIdle: TimeSpan.FromHours(9));
        var policy = new HostPolicy { CleanupDisconnectedEnabled = true, DisconnectedRetentionHours = 24 };

        Assert.Empty(SessionPolicyEngine.Evaluate([session], policy, Now));
    }

    [Fact]
    public void Detached_session_is_retired_by_disconnect_age()
    {
        var session = Detached(3, "bo", disconnectedHoursAgo: 25, reportedIdle: TimeSpan.Zero);
        var policy = new HostPolicy { CleanupDisconnectedEnabled = true, DisconnectedRetentionHours = 24 };
        var decision = Assert.Single(SessionPolicyEngine.Evaluate([session], policy, Now));

        Assert.Equal(SessionPolicyEngine.RuleCleanupDisconnected, decision.RuleId);
        Assert.Equal(EnforcementKind.Logoff, decision.Kind);
    }

    [Fact]
    public void Evaluate_never_targets_console_or_other_protocols()
    {
        var console = new HostSession(
            1, "operator", null, SessionConnectState.Active, SessionProtocol.Console, null, null, "Console", false,
            ConnectedUtc: Now.AddHours(-30), IdleFor: TimeSpan.FromHours(30), SnapshotUtc: Now);
        var sessions = new[] { console, Attached(2, "anna", TimeSpan.FromHours(30)) };

        var decision = Assert.Single(SessionPolicyEngine.Evaluate(sessions, AllRulesOn(), Now));
        Assert.Equal(2, decision.SessionId);
    }

    [Fact]
    public void Evaluate_skips_the_operator_session_unless_protection_is_off()
    {
        var sessions = new[] { Attached(2, "anna", TimeSpan.FromHours(3)) };
        Assert.Empty(SessionPolicyEngine.Evaluate(sessions, new HostPolicy(), Now, operatorSessionId: 2));

        var policy = new HostPolicy { ProtectOperatorSession = false };
        Assert.Single(SessionPolicyEngine.Evaluate(sessions, policy, Now, operatorSessionId: 2));
    }

    [Fact]
    public void Max_duration_disconnects_and_never_logs_off()
    {
        var policy = new HostPolicy { IdleDisconnectEnabled = false, MaxSessionEnabled = true, MaxSessionHours = 12 };
        var session = Attached(2, "anna", TimeSpan.FromMinutes(1)) with { ConnectedUtc = Now.AddHours(-13) };
        var decision = Assert.Single(SessionPolicyEngine.Evaluate([session], policy, Now));

        Assert.Equal(SessionPolicyEngine.RuleMaxDuration, decision.RuleId);
        Assert.Equal(EnforcementKind.Disconnect, decision.Kind);
        Assert.Equal("12", decision.Tokens["threshold"]);
    }

    [Fact]
    public void Max_duration_uses_the_injected_clock_even_when_the_snapshot_stalled()
    {
        var policy = new HostPolicy { IdleDisconnectEnabled = false, MaxSessionEnabled = true, MaxSessionHours = 12 };
        var session = Attached(2, "anna", TimeSpan.FromMinutes(1)) with
        {
            ConnectedUtc = Now.AddHours(-13),
            SnapshotUtc = Now.AddHours(-6)
        };

        Assert.Single(SessionPolicyEngine.Evaluate([session], policy, Now));
    }

    [Fact]
    public void Session_cap_keeps_the_newest_client_and_retires_the_idlest_one()
    {
        var policy = new HostPolicy { IdleDisconnectEnabled = false, SessionCapEnabled = true, MaxAttachedSessions = 2 };
        var sessions = new[]
        {
            Attached(2, "anna", TimeSpan.FromMinutes(5)) with { ConnectedUtc = Now.AddHours(-5) },
            Attached(3, "bo", TimeSpan.FromMinutes(50)) with { ConnectedUtc = Now.AddHours(-4) },
            Attached(4, "cyntia", TimeSpan.FromMinutes(1)) with { ConnectedUtc = Now.AddMinutes(-5) }
        };

        var decision = Assert.Single(SessionPolicyEngine.Evaluate(sessions, policy, Now));
        Assert.Equal(3, decision.SessionId);
        Assert.Equal(SessionPolicyEngine.RuleSessionCap, decision.RuleId);
        Assert.Equal(EnforcementKind.Disconnect, decision.Kind);
    }

    [Fact]
    public void Session_cap_cannot_evict_the_operator_or_a_detached_session()
    {
        var policy = new HostPolicy { IdleDisconnectEnabled = false, SessionCapEnabled = true, MaxAttachedSessions = 1 };
        var sessions = new[]
        {
            Attached(2, "operator", TimeSpan.FromMinutes(400)) with { ConnectedUtc = Now.AddHours(-9) },
            Detached(3, "bo", disconnectedHoursAgo: 2, reportedIdle: TimeSpan.FromHours(6))
        };

        Assert.Empty(SessionPolicyEngine.Evaluate(sessions, policy, Now, operatorSessionId: 2));
    }

    [Fact]
    public void Maintenance_window_suppresses_every_rule()
    {
        var policy = new HostPolicy { MaintenanceEnabled = true, MaintenanceUntilUtc = Now.AddHours(1) };
        var decision = Assert.Single(SessionPolicyEngine.Evaluate([Attached(2, "anna", TimeSpan.FromHours(3))], policy, Now));

        Assert.Equal(SuppressionReason.Maintenance, decision.Suppressed);
        Assert.Equal(0, decision.GraceSeconds);
        Assert.Null(decision.DueAtUtc);
    }

    [Fact]
    public void Protected_user_is_reported_as_suppressed_instead_of_invisible()
    {
        var policy = new HostPolicy { ProtectedUsers = ["CONTOSO\\anna"] };
        var session = Attached(2, "anna", TimeSpan.FromHours(3)) with { Domain = "CONTOSO" };
        var decision = Assert.Single(SessionPolicyEngine.Evaluate([session], policy, Now));

        Assert.Equal(SuppressionReason.Protected, decision.Suppressed);
        Assert.Null(decision.DueAtUtc);
    }

    [Fact]
    public void Session_without_a_reliable_start_time_is_too_young_to_touch()
    {
        var session = Attached(2, "anna", TimeSpan.FromHours(3)) with
        {
            ConnectedUtc = null,
            LoggedOnUtc = Now.AddMinutes(-1)
        };

        var decision = Assert.Single(SessionPolicyEngine.Evaluate([session], new HostPolicy(), Now));
        Assert.Equal(SuppressionReason.TooYoung, decision.Suppressed);
    }

    [Fact]
    public void Evaluate_orders_by_session_id_for_a_stable_preview()
    {
        var sessions = new[]
        {
            Attached(9, "zoe", TimeSpan.FromHours(3)),
            Attached(4, "anna", TimeSpan.FromHours(3))
        };

        var decisions = SessionPolicyEngine.Evaluate(sessions, new HostPolicy(), Now);
        Assert.Equal([4, 9], decisions.Select(decision => decision.SessionId).ToArray());
    }

    private static HostPolicy AllRulesOn()
        => new()
        {
            IdleLogoffEnabled = true,
            MaxSessionEnabled = true,
            SessionCapEnabled = true,
            CleanupDisconnectedEnabled = true
        };

    private static HostSession Attached(int sessionId, string user, TimeSpan idle)
        => new(
            sessionId,
            user,
            null,
            SessionConnectState.Active,
            SessionProtocol.Rdp,
            "LAPTOP",
            "10.0.0.8",
            $"RDP-Tcp#{sessionId}",
            false,
            ConnectedUtc: Now.AddHours(-2),
            LoggedOnUtc: Now.AddHours(-2),
            IdleFor: idle,
            SnapshotUtc: Now);

    private static HostSession Detached(int sessionId, string user, int disconnectedHoursAgo, TimeSpan reportedIdle)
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
            ConnectedUtc: Now.AddHours(-30),
            DisconnectedUtc: Now.AddHours(-disconnectedHoursAgo),
            LoggedOnUtc: Now.AddHours(-30),
            IdleFor: reportedIdle,
            SnapshotUtc: Now);
}
