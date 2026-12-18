using BetterRDP.Core.Models;
using BetterRDP.Core.Policy;
using BetterRDP.WindowsHost.Settings;

namespace BetterRDP.WindowsHost.Tests;

public sealed class MachinePolicyStoreTests
{
    [Fact]
    public void Load_returns_safe_defaults_when_no_file_exists()
    {
        RunInDirectory(directory =>
        {
            var policy = Store(directory).Load();

            Assert.True(policy.IdleDisconnectEnabled);
            Assert.False(policy.IdleLogoffEnabled);
            Assert.False(policy.CleanupDisconnectedEnabled);
            Assert.Equal(0, policy.Revision);
        });
    }

    [Fact]
    public void Save_then_load_keeps_every_rule_the_operator_set()
    {
        RunInDirectory(directory =>
        {
            var policy = new HostPolicy
            {
                IdleLogoffEnabled = true,
                IdleLogoffMinutes = 90,
                MaxSessionEnabled = true,
                MaxSessionHours = 8,
                SessionCapEnabled = true,
                MaxAttachedSessions = 3,
                MessageLanguage = "pl",
                ProtectedUsers = ["CONTOSO\\anna"]
            };

            Assert.Empty(Store(directory).Save(policy, "tester"));

            var loaded = Store(directory).Load();
            Assert.Equal(1, loaded.Revision);
            Assert.True(loaded.IdleLogoffEnabled);
            Assert.Equal(90, loaded.IdleLogoffMinutes);
            Assert.Equal(8, loaded.MaxSessionHours);
            Assert.Equal(3, loaded.MaxAttachedSessions);
            Assert.Equal("pl", loaded.MessageLanguage);
            Assert.Equal(["CONTOSO\\anna"], loaded.ProtectedUsers);
            Assert.Equal("tester", loaded.UpdatedBy);
            Assert.InRange(loaded.UpdatedAtUtc, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow);
        });
    }

    [Fact]
    public void Load_bounds_values_a_hand_edited_file_could_carry()
    {
        var json = """
        {
          "Schema": 1,
          "IdleDisconnectMinutes": 99999,
          "WarnBeforeDisconnectSeconds": -30,
          "MessageLanguage": "  de ",
          "ProtectedUsers": [" anna ", "ANNA", ""]
        }
        """;

        RunInDirectory(directory =>
        {
            File.WriteAllText(Path.Combine(directory, "policy.json"), json);
            var policy = Store(directory).Load();

            Assert.Equal(HostPolicy.MaxIdleMinutes, policy.IdleDisconnectMinutes);
            Assert.Equal(HostPolicy.MinWarnSeconds, policy.WarnBeforeDisconnectSeconds);
            Assert.Equal("de", policy.MessageLanguage);
            Assert.Equal(["anna"], policy.ProtectedUsers);
        });
    }

    [Theory]
    [InlineData("{ this is not json")]
    [InlineData("[1,2]")]
    [InlineData("null")]
    public void Load_falls_back_to_defaults_instead_of_escaping_a_broken_file(string content)
    {
        RunInDirectory(directory =>
        {
            File.WriteAllText(Path.Combine(directory, "policy.json"), content);
            var policy = Store(directory).Load();

            Assert.Equal(new HostPolicy().IdleDisconnectMinutes, policy.IdleDisconnectMinutes);
            Assert.False(policy.IdleLogoffEnabled);
        });
    }

    [Fact]
    public void Load_closes_an_expired_maintenance_window()
    {
        var past = DateTimeOffset.UtcNow.AddHours(-2).ToString("O");
        RunInDirectory(directory =>
        {
            File.WriteAllText(
                Path.Combine(directory, "policy.json"),
                $$"""{ "MaintenanceEnabled": true, "MaintenanceUntilUtc": "{{past}}" }""");

            var policy = Store(directory).Load();

            Assert.False(policy.MaintenanceEnabled);
            Assert.Null(policy.MaintenanceUntilUtc);
        });
    }

    [Fact]
    public void Save_leaves_no_temporary_file_behind()
    {
        RunInDirectory(directory =>
        {
            Store(directory).Save(new HostPolicy { MaxSessionEnabled = true }, null);

            Assert.Equal(
                ["policy.json"],
                Directory.GetFiles(directory).Select(file => Path.GetFileName(file)!).ToArray());
        });
    }

    [Fact]
    public void Save_warns_when_another_editor_got_there_first()
    {
        RunInDirectory(directory =>
        {
            var store = Store(directory);
            store.Save(new HostPolicy { IdleLogoffMinutes = 120 }, "first");

            var stale = new HostPolicy { IdleLogoffMinutes = 300, Revision = 0 };
            var warnings = store.Save(stale, "second");

            Assert.Contains(PolicyValidator.KeyConcurrentEdit, warnings);
            var loaded = store.Load();
            Assert.Equal(2, loaded.Revision);
            Assert.Equal(300, loaded.IdleLogoffMinutes);
            Assert.Equal("second", loaded.UpdatedBy);
        });
    }

    [Fact]
    public void Save_falls_back_to_the_windows_account_when_nobody_is_named()
    {
        RunInDirectory(directory =>
        {
            Store(directory).Save(new HostPolicy(), "   ");
            Assert.Equal(Environment.UserName, Store(directory).Load().UpdatedBy);
        });
    }

    [Fact]
    public void Legacy_import_moves_only_the_rules_that_became_machine_wide()
    {
        var legacy = new AppSettings
        {
            IdleDisconnectEnabled = false,
            IdleDisconnectMinutes = 45,
            Language = "pl"
        };

        var policy = LegacyPolicyMigration.FromLegacy(legacy);

        Assert.False(policy.IdleDisconnectEnabled);
        Assert.Equal(45, policy.IdleDisconnectMinutes);
        Assert.Equal("pl", policy.MessageLanguage);
        Assert.False(policy.IdleLogoffEnabled);
        Assert.False(policy.SessionCapEnabled);
    }

    private static MachinePolicyStore Store(string directory)
        => new(Path.Combine(directory, "policy.json"));

    private static void RunInDirectory(Action<string> body)
    {
        var directory = Path.Combine(Path.GetTempPath(), "BetterRDP-MachinePolicyStoreTests", Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(directory);
            body(directory);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
