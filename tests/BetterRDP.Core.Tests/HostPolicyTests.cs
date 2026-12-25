using BetterRDP.Core.Policy;

namespace BetterRDP.Core.Tests;

public sealed class HostPolicyTests
{
    [Fact]
    public void Defaults_keep_destructive_rules_off_so_an_upgrade_cannot_end_sessions()
    {
        var policy = new HostPolicy();

        Assert.True(policy.IdleDisconnectEnabled);
        Assert.False(policy.IdleLogoffEnabled);
        Assert.False(policy.MaxSessionEnabled);
        Assert.False(policy.SessionCapEnabled);
        Assert.False(policy.CleanupDisconnectedEnabled);
        Assert.True(policy.ProtectConsole);
        Assert.True(policy.ProtectOperatorSession);
        Assert.Equal(HostPolicy.CurrentSchema, policy.Schema);
    }

    [Fact]
    public void Clone_copies_the_list_so_editing_a_draft_cannot_reach_the_loaded_policy()
    {
        var original = new HostPolicy { ProtectedUsers = ["anna"] };
        var draft = original.Clone();
        draft.ProtectedUsers.Add("bo");

        Assert.Single(original.ProtectedUsers);
        Assert.Equal(2, draft.ProtectedUsers.Count);
    }

    [Fact]
    public void Maintenance_without_a_deadline_stays_open_until_it_is_switched_off()
    {
        var now = new DateTimeOffset(2026, 5, 6, 12, 0, 0, TimeSpan.Zero);
        Assert.True(new HostPolicy { MaintenanceEnabled = true }.IsMaintenanceActive(now));
        Assert.True(new HostPolicy { MaintenanceEnabled = true, MaintenanceUntilUtc = now.AddMinutes(1) }.IsMaintenanceActive(now));
        Assert.False(new HostPolicy { MaintenanceEnabled = true, MaintenanceUntilUtc = now.AddMinutes(-1) }.IsMaintenanceActive(now));
        Assert.False(new HostPolicy { MaintenanceUntilUtc = now.AddHours(1) }.IsMaintenanceActive(now));
    }

    [Fact]
    public void Protected_accounts_match_the_way_an_operator_types_them()
    {
        var policy = new HostPolicy { ProtectedUsers = ["CONTOSO\\anna", "bo"] };

        Assert.True(policy.IsProtected("anna", "CONTOSO"));
        Assert.True(policy.IsProtected("ANNA", "contoso"));
        Assert.True(policy.IsProtected("anna", null));
        Assert.True(policy.IsProtected("bo", "WORKGROUP"));
        Assert.False(policy.IsProtected("cyntia", "CONTOSO"));
        Assert.False(policy.IsProtected("anna", "OTHERDOMAIN"));
    }

    [Fact]
    public void Normalize_bounds_every_number_the_service_would_trust()
    {
        var policy = new HostPolicy
        {
            IdleDisconnectEnabled = false,
            IdleDisconnectMinutes = -5,
            IdleLogoffMinutes = 100_000,
            MaxSessionHours = 0,
            MaxAttachedSessions = 500,
            DisconnectedRetentionHours = 0,
            WarnBeforeDisconnectSeconds = 99_999,
            WarnBeforeLogoffSeconds = -1,
            MinSessionAgeMinutes = 99_999
        };

        Assert.Empty(PolicyValidator.Normalize(policy));
        Assert.Equal(HostPolicy.MinIdleMinutes, policy.IdleDisconnectMinutes);
        Assert.Equal(HostPolicy.MaxIdleMinutes, policy.IdleLogoffMinutes);
        Assert.Equal(HostPolicy.MinMaxSessionHours, policy.MaxSessionHours);
        Assert.Equal(HostPolicy.MaxSessionCap, policy.MaxAttachedSessions);
        Assert.Equal(HostPolicy.MinRetentionHours, policy.DisconnectedRetentionHours);
        Assert.Equal(HostPolicy.MaxWarnSeconds, policy.WarnBeforeDisconnectSeconds);
        Assert.Equal(HostPolicy.MinWarnSeconds, policy.WarnBeforeLogoffSeconds);
        Assert.Equal(HostPolicy.MaxAgeMinutes, policy.MinSessionAgeMinutes);
    }

    [Fact]
    public void Normalize_cleans_the_text_fields_and_the_protected_list()
    {
        var policy = new HostPolicy
        {
            MessageLanguage = "  pl  ",
            MaintenanceReason = "   ",
            ProtectedUsers = [" ANNA ", "anna", "", null!, "bo"]
        };

        PolicyValidator.Normalize(policy);

        Assert.Equal("pl", policy.MessageLanguage);
        Assert.Null(policy.MaintenanceReason);
        Assert.Equal(["ANNA", "bo"], policy.ProtectedUsers);
    }

    [Fact]
    public void Expired_maintenance_is_closed_on_read_and_reported()
    {
        var now = new DateTimeOffset(2026, 5, 6, 12, 0, 0, TimeSpan.Zero);
        var policy = new HostPolicy
        {
            MaintenanceEnabled = true,
            MaintenanceUntilUtc = now.AddMinutes(-1)
        };

        var warnings = PolicyValidator.Normalize(policy, now);

        Assert.Contains(PolicyValidator.KeyMaintenanceExpired, warnings);
        Assert.False(policy.MaintenanceEnabled);
        Assert.Null(policy.MaintenanceUntilUtc);
    }

    [Fact]
    public void Warnings_point_out_combinations_that_would_surprise_an_operator()
    {
        var policy = new HostPolicy
        {
            IdleDisconnectEnabled = true,
            IdleLogoffEnabled = true,
            IdleDisconnectMinutes = 20,
            IdleLogoffMinutes = 10,
            WarnBeforeDisconnectSeconds = 4000,
            SessionCapEnabled = true,
            MaxAttachedSessions = 1
        };

        var warnings = PolicyValidator.Normalize(policy);

        Assert.Contains(PolicyValidator.KeyLogoffBeforeDisconnect, warnings);
        Assert.Contains(PolicyValidator.KeyGraceExceedsIdle, warnings);
        Assert.Contains(PolicyValidator.KeyCapAtMinimum, warnings);
    }

    [Fact]
    public void Sensible_policy_produces_no_warnings()
    {
        Assert.Empty(PolicyValidator.Normalize(new HostPolicy()));
    }
}
