using BetterRDP.Core.Sessions;

namespace BetterRDP.Core.Policy;

/// <summary>
/// Machine-wide rules the BetterRDP service enforces without any user logged on.
/// Destructive automatic rules are off by default so an upgrade never starts ending sessions.
/// </summary>
public sealed class HostPolicy
{
    public const int CurrentSchema = 1;

    public const int MinIdleMinutes = SessionIdlePolicy.MinMinutes;
    public const int MaxIdleMinutes = SessionIdlePolicy.MaxMinutes;
    public const int MinWarnSeconds = 0;
    public const int MaxWarnSeconds = 1800;
    public const int MinRetentionHours = 1;
    public const int MaxRetentionHours = 336;
    public const int MinMaxSessionHours = 1;
    public const int MaxMaxSessionHours = 8760;
    public const int MinSessionCap = 1;
    public const int MaxSessionCap = 64;
    public const int MinAgeMinutes = 0;
    public const int MaxAgeMinutes = 1440;

    public int Schema { get; set; } = CurrentSchema;

    /// <summary>Increments on every write so the GUI and the service cannot overwrite each other blindly.</summary>
    public long Revision { get; set; }

    public DateTimeOffset UpdatedAtUtc { get; set; }

    public string? UpdatedBy { get; set; }

    /// <summary>Language the service uses for warnings it sends into user sessions.</summary>
    public string MessageLanguage { get; set; } = "en";

    public bool EnforcementEnabled { get; set; } = true;

    public bool IdleDisconnectEnabled { get; set; } = true;

    public int IdleDisconnectMinutes { get; set; } = SessionIdlePolicy.DefaultMinutes;

    public bool IdleLogoffEnabled { get; set; }

    public int IdleLogoffMinutes { get; set; } = 240;

    public bool MaxSessionEnabled { get; set; }

    public int MaxSessionHours { get; set; } = 12;

    public bool SessionCapEnabled { get; set; }

    public int MaxAttachedSessions { get; set; } = 6;

    public bool CleanupDisconnectedEnabled { get; set; }

    public int DisconnectedRetentionHours { get; set; } = 24;

    public int WarnBeforeDisconnectSeconds { get; set; } = 60;

    public int WarnBeforeLogoffSeconds { get; set; } = 120;

    public bool ProtectConsole { get; set; } = true;

    public bool ProtectOperatorSession { get; set; } = true;

    public int MinSessionAgeMinutes { get; set; } = 10;

    public List<string> ProtectedUsers { get; set; } = [];

    public bool MaintenanceEnabled { get; set; }

    public DateTimeOffset? MaintenanceUntilUtc { get; set; }

    public string? MaintenanceReason { get; set; }

    public HostPolicy Clone() => new()
    {
        Schema = Schema,
        Revision = Revision,
        UpdatedAtUtc = UpdatedAtUtc,
        UpdatedBy = UpdatedBy,
        MessageLanguage = MessageLanguage,
        EnforcementEnabled = EnforcementEnabled,
        IdleDisconnectEnabled = IdleDisconnectEnabled,
        IdleDisconnectMinutes = IdleDisconnectMinutes,
        IdleLogoffEnabled = IdleLogoffEnabled,
        IdleLogoffMinutes = IdleLogoffMinutes,
        MaxSessionEnabled = MaxSessionEnabled,
        MaxSessionHours = MaxSessionHours,
        SessionCapEnabled = SessionCapEnabled,
        MaxAttachedSessions = MaxAttachedSessions,
        CleanupDisconnectedEnabled = CleanupDisconnectedEnabled,
        DisconnectedRetentionHours = DisconnectedRetentionHours,
        WarnBeforeDisconnectSeconds = WarnBeforeDisconnectSeconds,
        WarnBeforeLogoffSeconds = WarnBeforeLogoffSeconds,
        ProtectConsole = ProtectConsole,
        ProtectOperatorSession = ProtectOperatorSession,
        MinSessionAgeMinutes = MinSessionAgeMinutes,
        ProtectedUsers = [.. ProtectedUsers],
        MaintenanceEnabled = MaintenanceEnabled,
        MaintenanceUntilUtc = MaintenanceUntilUtc,
        MaintenanceReason = MaintenanceReason,
    };

    public bool IsMaintenanceActive(DateTimeOffset nowUtc)
        => MaintenanceEnabled && (MaintenanceUntilUtc is null || MaintenanceUntilUtc.Value > nowUtc);

    public bool IsProtected(string? userName, string? domain)
    {
        foreach (var listed in ProtectedUsers)
        {
            if (SessionIdentity.Matches(listed, userName, domain))
            {
                return true;
            }
        }

        return false;
    }
}
