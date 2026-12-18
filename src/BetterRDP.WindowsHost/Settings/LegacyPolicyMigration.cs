using BetterRDP.Core.Models;
using BetterRDP.Core.Policy;

namespace BetterRDP.WindowsHost.Settings;

/// <summary>
/// One-way translation of the pre-machine-policy per-user settings into the shared policy. It is
/// deliberately not called from MachinePolicyStore.Load: seeding silently would show the operator a
/// value the service has never been given until somebody presses Save.
/// </summary>
public static class LegacyPolicyMigration
{
    public static HostPolicy FromLegacy(AppSettings legacy, HostPolicy? into = null)
    {
        ArgumentNullException.ThrowIfNull(legacy);

        var policy = into?.Clone() ?? new HostPolicy();
        policy.IdleDisconnectEnabled = legacy.IdleDisconnectEnabled;
        policy.IdleDisconnectMinutes = legacy.IdleDisconnectMinutes;
        if (!string.IsNullOrWhiteSpace(legacy.Language))
        {
            policy.MessageLanguage = legacy.Language;
        }

        PolicyValidator.Normalize(policy);
        return policy;
    }
}
