namespace BetterRDP.Core.Policy;

/// <summary>
/// Bounds every value the service reads from disk and reports combinations an operator should know
/// about. Returns localization keys; callers show them, the validator never builds sentences.
/// KeyConcurrentEdit is not produced here: stores raise it when the file changed since it was read.
/// </summary>
public static class PolicyValidator
{
    public const string KeyLogoffBeforeDisconnect = "policy.warn.logoffbeforedisconnect";
    public const string KeyGraceExceedsIdle = "policy.warn.graceexceedsidle";
    public const string KeyGraceAboveLogoff = "policy.warn.graceabovelogoff";
    public const string KeyCapAtMinimum = "policy.warn.capatminimum";
    public const string KeyMaintenanceExpired = "policy.warn.maintenanceexpired";
    public const string KeyConcurrentEdit = "policy.warn.concurrentedit";

    public static IReadOnlyList<string> Normalize(HostPolicy policy, DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(policy);
        var clock = nowUtc ?? DateTimeOffset.UtcNow;

        var warnings = new List<string>();

        policy.Schema = HostPolicy.CurrentSchema;
        policy.MessageLanguage = string.IsNullOrWhiteSpace(policy.MessageLanguage) ? "en" : policy.MessageLanguage.Trim();
        policy.IdleDisconnectMinutes = Math.Clamp(policy.IdleDisconnectMinutes, HostPolicy.MinIdleMinutes, HostPolicy.MaxIdleMinutes);
        policy.IdleLogoffMinutes = Math.Clamp(policy.IdleLogoffMinutes, HostPolicy.MinIdleMinutes, HostPolicy.MaxIdleMinutes);
        policy.MaxSessionHours = Math.Clamp(policy.MaxSessionHours, HostPolicy.MinMaxSessionHours, HostPolicy.MaxMaxSessionHours);
        policy.MaxAttachedSessions = Math.Clamp(policy.MaxAttachedSessions, HostPolicy.MinSessionCap, HostPolicy.MaxSessionCap);
        policy.DisconnectedRetentionHours = Math.Clamp(
            policy.DisconnectedRetentionHours,
            HostPolicy.MinRetentionHours,
            HostPolicy.MaxRetentionHours);
        policy.WarnBeforeDisconnectSeconds = Math.Clamp(
            policy.WarnBeforeDisconnectSeconds,
            HostPolicy.MinWarnSeconds,
            HostPolicy.MaxWarnSeconds);
        policy.WarnBeforeLogoffSeconds = Math.Clamp(
            policy.WarnBeforeLogoffSeconds,
            HostPolicy.MinWarnSeconds,
            HostPolicy.MaxWarnSeconds);
        policy.MinSessionAgeMinutes = Math.Clamp(policy.MinSessionAgeMinutes, HostPolicy.MinAgeMinutes, HostPolicy.MaxAgeMinutes);
        policy.MaintenanceReason = string.IsNullOrWhiteSpace(policy.MaintenanceReason) ? null : policy.MaintenanceReason.Trim();
        policy.ProtectedUsers = Distinct(policy.ProtectedUsers);

        if (policy.MaintenanceEnabled && policy.MaintenanceUntilUtc is { } until && until <= clock)
        {
            policy.MaintenanceEnabled = false;
            policy.MaintenanceUntilUtc = null;
            warnings.Add(KeyMaintenanceExpired);
        }

        if (policy.IdleDisconnectEnabled
            && policy.IdleLogoffEnabled
            && policy.IdleLogoffMinutes <= policy.IdleDisconnectMinutes)
        {
            warnings.Add(KeyLogoffBeforeDisconnect);
        }

        if (policy.IdleDisconnectEnabled
            && policy.WarnBeforeDisconnectSeconds >= policy.IdleDisconnectMinutes * 60)
        {
            warnings.Add(KeyGraceExceedsIdle);
        }

        if (policy.WarnBeforeLogoffSeconds > policy.WarnBeforeDisconnectSeconds
            && policy.WarnBeforeLogoffSeconds >= policy.IdleLogoffMinutes * 60)
        {
            warnings.Add(KeyGraceAboveLogoff);
        }

        if (policy.SessionCapEnabled && policy.MaxAttachedSessions <= HostPolicy.MinSessionCap)
        {
            warnings.Add(KeyCapAtMinimum);
        }

        return warnings;
    }

    private static List<string> Distinct(IEnumerable<string>? values)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var value in values ?? [])
        {
            var trimmed = (value ?? string.Empty).Trim();
            if (trimmed.Length > 0 && seen.Add(trimmed))
            {
                result.Add(trimmed);
            }
        }

        return result;
    }
}
