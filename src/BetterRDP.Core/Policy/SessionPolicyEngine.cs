using System.Globalization;
using BetterRDP.Core.Models;

namespace BetterRDP.Core.Policy;

/// <summary>
/// Pure decision layer for the background service. It reads a session snapshot and a machine
/// policy and says what should happen, without touching Windows, so the GUI can preview the very
/// same result. A console session is never an automatic target regardless of policy.
/// </summary>
public static class SessionPolicyEngine
{
    public const string RuleIdleDisconnect = "idle-disconnect";
    public const string RuleIdleLogoff = "idle-logoff";
    public const string RuleMaxDuration = "max-duration";
    public const string RuleSessionCap = "session-cap";
    public const string RuleCleanupDisconnected = "cleanup-disconnected";

    public const string MessageIdle = "policy.msg.idle";
    public const string MessageIdleLogoff = "policy.msg.idleLogoff";
    public const string MessageMaxDuration = "policy.msg.maxDuration";
    public const string MessageCap = "policy.msg.cap";
    public const string MessageCleanup = "policy.msg.cleanup";

    public static IReadOnlyList<EnforcementDecision> Evaluate(
        IReadOnlyList<HostSession> sessions,
        HostPolicy policy,
        DateTimeOffset nowUtc,
        int? operatorSessionId = null)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(policy);

        var rules = policy.Clone();
        PolicyValidator.Normalize(rules, nowUtc);
        if (!rules.EnforcementEnabled)
        {
            return [];
        }

        var decisions = new Dictionary<int, EnforcementDecision>();
        foreach (var session in sessions)
        {
            if (!IsCandidate(session, rules, operatorSessionId))
            {
                continue;
            }

            var match = MatchRule(session, rules, nowUtc);
            if (match is not null && !decisions.ContainsKey(session.SessionId))
            {
                decisions[session.SessionId] = Decide(session, rules, nowUtc, match.Value);
            }
        }

        if (rules.SessionCapEnabled)
        {
            ApplySessionCap(sessions, rules, nowUtc, operatorSessionId, decisions);
        }

        return decisions.Values
            .OrderBy(decision => decision.SessionId)
            .ToArray();
    }

    private static bool IsCandidate(
        HostSession session,
        HostPolicy policy,
        int? operatorSessionId)
    {
        if (session.Protocol != SessionProtocol.Rdp)
        {
            return false;
        }

        if (policy.ProtectOperatorSession && operatorSessionId == session.SessionId)
        {
            return false;
        }

        return session.IsAttached || session.State == SessionConnectState.Disconnected;
    }

    private static (string RuleId, EnforcementKind Kind, int Threshold, string MessageKey)? MatchRule(
        HostSession session,
        HostPolicy policy,
        DateTimeOffset nowUtc)
    {
        // Idle of a detached session is frozen at the disconnect moment, so only an attached
        // client can be judged as idle. Detached sessions age by DisconnectedUtc instead.
        if (session.IsAttached && session.IdleFor is { } idle)
        {
            if (policy.IdleLogoffEnabled && idle >= TimeSpan.FromMinutes(policy.IdleLogoffMinutes))
            {
                return (RuleIdleLogoff, EnforcementKind.Logoff, policy.IdleLogoffMinutes, MessageIdleLogoff);
            }

            if (policy.IdleDisconnectEnabled && idle >= TimeSpan.FromMinutes(policy.IdleDisconnectMinutes))
            {
                return (RuleIdleDisconnect, EnforcementKind.Disconnect, policy.IdleDisconnectMinutes, MessageIdle);
            }
        }

        if (policy.MaxSessionEnabled
            && session.IsAttached
            && session.ConnectedUtc is { } connected
            && nowUtc - connected >= TimeSpan.FromHours(policy.MaxSessionHours))
        {
            return (RuleMaxDuration, EnforcementKind.Disconnect, policy.MaxSessionHours, MessageMaxDuration);
        }

        if (policy.CleanupDisconnectedEnabled
            && session.State == SessionConnectState.Disconnected
            && session.DisconnectedUtc is { } disconnected
            && nowUtc - disconnected >= TimeSpan.FromHours(policy.DisconnectedRetentionHours))
        {
            return (RuleCleanupDisconnected, EnforcementKind.Logoff, policy.DisconnectedRetentionHours, MessageCleanup);
        }

        return null;
    }

    private static void ApplySessionCap(
        IReadOnlyList<HostSession> sessions,
        HostPolicy policy,
        DateTimeOffset nowUtc,
        int? operatorSessionId,
        Dictionary<int, EnforcementDecision> decisions)
    {
        var attached = sessions
            .Where(session => session.Protocol == SessionProtocol.Rdp && session.IsAttached)
            .ToArray();

        var surplus = attached.Length - policy.MaxAttachedSessions;
        if (surplus <= 0)
        {
            return;
        }

        // The session that connected last belongs to someone who just arrived, and an unguarded
        // victim pick could drop the only working client, so it is never eligible.
        var newest = attached
            .OrderByDescending(session => session.ConnectedUtc ?? DateTimeOffset.MinValue)
            .First();

        var victims = attached
            .Where(session => session.SessionId != newest.SessionId)
            .OrderByDescending(session => session.IdleFor ?? TimeSpan.MinValue)
            .ThenBy(session => session.ConnectedUtc ?? DateTimeOffset.MinValue)
            .Take(surplus);

        foreach (var session in victims)
        {
            if (decisions.ContainsKey(session.SessionId)
                || !IsCandidate(session, policy, operatorSessionId))
            {
                continue;
            }

            decisions[session.SessionId] = Decide(
                session,
                policy,
                nowUtc,
                (RuleSessionCap, EnforcementKind.Disconnect, policy.MaxAttachedSessions, MessageCap));
        }
    }

    private static EnforcementDecision Decide(
        HostSession session,
        HostPolicy policy,
        DateTimeOffset nowUtc,
        (string RuleId, EnforcementKind Kind, int Threshold, string MessageKey) match)
    {
        var suppressed = SuppressionReason.None;
        if (policy.IsMaintenanceActive(nowUtc))
        {
            suppressed = SuppressionReason.Maintenance;
        }
        else if (policy.IsProtected(session.UserName, session.Domain))
        {
            suppressed = SuppressionReason.Protected;
        }
        else if (IsTooYoung(session, policy, nowUtc))
        {
            suppressed = SuppressionReason.TooYoung;
        }

        var grace = match.Kind == EnforcementKind.Logoff
            ? policy.WarnBeforeLogoffSeconds
            : policy.WarnBeforeDisconnectSeconds;

        var tokens = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["user"] = session.UserName,
            ["rule"] = match.RuleId,
            ["threshold"] = match.Threshold.ToString(CultureInfo.InvariantCulture),
            ["kind"] = match.Kind.ToString()
        };

        return new EnforcementDecision(
            session.SessionId,
            session.UserName,
            match.Kind,
            match.RuleId,
            suppressed,
            suppressed == SuppressionReason.None ? grace : 0,
            suppressed == SuppressionReason.None ? nowUtc + TimeSpan.FromSeconds(grace) : null,
            match.MessageKey,
            tokens);
    }

    private static bool IsTooYoung(HostSession session, HostPolicy policy, DateTimeOffset nowUtc)
    {
        if (policy.MinSessionAgeMinutes <= 0)
        {
            return false;
        }

        var since = session.ConnectedUtc ?? session.LoggedOnUtc;
        var threshold = TimeSpan.FromMinutes(policy.MinSessionAgeMinutes);
        return since is null || nowUtc - since.Value < threshold;
    }
}
