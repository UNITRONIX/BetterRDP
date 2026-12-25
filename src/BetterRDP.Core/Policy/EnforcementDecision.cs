namespace BetterRDP.Core.Policy;

public enum EnforcementKind
{
    Disconnect,
    Logoff
}

public enum SuppressionReason
{
    None,
    Maintenance,
    Protected,
    TooYoung
}

/// <summary>
/// One intended action for one session. A suppressed decision is returned on purpose so the
/// operator sees the same explanation the service used instead of guessing why nothing happened.
/// </summary>
public sealed record EnforcementDecision(
    int SessionId,
    string UserName,
    EnforcementKind Kind,
    string RuleId,
    SuppressionReason Suppressed,
    int GraceSeconds,
    DateTimeOffset? DueAtUtc,
    string MessageKey,
    IReadOnlyDictionary<string, string> Tokens);
