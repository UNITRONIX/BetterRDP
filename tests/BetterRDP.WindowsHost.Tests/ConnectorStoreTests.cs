using System.Security.AccessControl;
using System.Security.Principal;
using BetterRDP.Core.Connector;
using BetterRDP.WindowsHost.Connector;

namespace BetterRDP.WindowsHost.Tests;

public sealed class ConnectorStoreTests
{
    [Fact]
    public void Dpapi_roundtrip_and_legacy_plaintext_migration()
    {
        var directory = Directory.CreateTempSubdirectory("betterrdp-connector-store").FullName;
        try
        {
            GrantCurrentUser(directory, inherit: true);
            var store = new ConnectorConfigStore(directory);
            using var identity = HostIdentity.Create();
            var pkcs8 = identity.ExportPkcs8();
            var legacy = new BetterDeskConnectorConfig(
                "https://desk.example.com",
                "BRDP-TEST",
                "TestHost",
                Convert.ToBase64String(pkcs8),
                identity.FingerprintHex,
                true,
                6,
                "DOMAIN\\alice",
                IdentityKeyProtection: "");
            store.Save(legacy);
            GrantCurrentUser(store.ConfigPath, inherit: false);

            var loaded = store.Load();
            Assert.NotNull(loaded);
            Assert.False(ConnectorIdentityProtection.IsLegacyPlaintext(loaded!));
            Assert.Equal(ConnectorIdentityProtection.DpapiMarker, loaded.IdentityKeyProtection);
            Assert.NotEqual(Convert.ToBase64String(pkcs8), loaded.IdentityKeyPkcs8Base64);
            Assert.Equal(pkcs8, ConnectorIdentityProtection.UnprotectToPkcs8(loaded));

            GrantCurrentUser(store.ConfigPath, inherit: false);
            var raw = File.ReadAllText(store.ConfigPath);
            Assert.Contains(ConnectorIdentityProtection.DpapiMarker, raw);
            Assert.DoesNotContain(Convert.ToBase64String(pkcs8), raw);
            Assert.Equal(6, loaded.MaxSessions);
            Assert.Equal("DOMAIN\\alice", loaded.AllowedAccounts);
        }
        finally
        {
            DeleteTempDirectory(directory);
        }
    }

    [Fact]
    public void Created_config_uses_dpapi_and_status_roundtrips()
    {
        var directory = Directory.CreateTempSubdirectory("betterrdp-connector-acl").FullName;
        try
        {
            GrantCurrentUser(directory, inherit: true);
            var store = new ConnectorConfigStore(directory);
            using var identity = HostIdentity.Create();
            var config = ConnectorConfigStore.CreatePaired(
                "https://desk.example.com/",
                "BRDP-ACL",
                "TestHost",
                identity,
                identity.FingerprintHex);
            store.Save(config);
            GrantCurrentUser(store.ConfigPath, inherit: false);
            var statusStore = new ConnectorStatusStore(store);
            statusStore.Write(
                new BetterDeskConnectorStatus(true, true, config.DeviceId, config.FingerprintHex));
            GrantCurrentUser(store.StatusPath, inherit: false);

            var loaded = store.Load();
            Assert.NotNull(loaded);
            Assert.Equal("https://desk.example.com", loaded!.ServerUrl);
            Assert.Equal(ConnectorIdentityProtection.DpapiMarker, loaded.IdentityKeyProtection);
            Assert.Equal(config.FingerprintHex, loaded.FingerprintHex);

            var status = new ConnectorStatusStore(store).Read();
            Assert.NotNull(status);
            Assert.True(status!.Connected);
        }
        finally
        {
            DeleteTempDirectory(directory);
        }
    }

    [Fact]
    public void Connector_data_acl_restricts_directory_and_files()
    {
        var directory = Directory.CreateTempSubdirectory("betterrdp-connector-acl-only").FullName;
        try
        {
            var existing = Path.Combine(directory, "existing.json");
            File.WriteAllText(existing, "{}");

            ConnectorDataAcl.EnsureDirectory(directory);

            AssertProtected(directory, inherit: true);
            AssertProtected(existing, inherit: false);
        }
        finally
        {
            DeleteTempDirectory(directory);
        }
    }

    [Fact]
    public void Delete_removes_config_and_status()
    {
        var directory = Directory.CreateTempSubdirectory("betterrdp-connector-delete").FullName;
        try
        {
            GrantCurrentUser(directory, inherit: true);
            var store = new ConnectorConfigStore(directory);
            using var identity = HostIdentity.Create();
            var config = ConnectorConfigStore.CreatePaired(
                "https://desk.example.com",
                "BRDP-DEL",
                "TestHost",
                identity,
                identity.FingerprintHex);
            store.Save(config);
            GrantCurrentUser(store.ConfigPath, inherit: false);
            var statusStore = new ConnectorStatusStore(store);
            statusStore.Write(new BetterDeskConnectorStatus(true, false, config.DeviceId, config.FingerprintHex));

            store.Delete();

            Assert.Null(store.Load());
            Assert.Null(statusStore.Read());
            Assert.False(File.Exists(store.ConfigPath));
            Assert.False(File.Exists(store.StatusPath));
        }
        finally
        {
            DeleteTempDirectory(directory);
        }
    }

    private static void DeleteTempDirectory(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        try
        {
            Directory.Delete(directory, recursive: true);
            return;
        }
        catch (UnauthorizedAccessException)
        {
        }

        var currentUser = WindowsIdentity.GetCurrent().User!;
        GrantCurrentUser(new DirectoryInfo(directory), currentUser, inherit: true);
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            GrantCurrentUser(new FileInfo(file), currentUser, inherit: false);
        }
        Directory.Delete(directory, recursive: true);
    }

    private static void GrantCurrentUser(string path, bool inherit)
    {
        var currentUser = WindowsIdentity.GetCurrent().User!;
        if (Directory.Exists(path))
        {
            GrantCurrentUser(new DirectoryInfo(path), currentUser, inherit);
        }
        else if (File.Exists(path))
        {
            GrantCurrentUser(new FileInfo(path), currentUser, inherit);
        }
    }

    private static void GrantCurrentUser(FileSystemInfo info, SecurityIdentifier user, bool inherit)
    {
        var rule = new FileSystemAccessRule(
            user,
            FileSystemRights.FullControl,
            inherit ? InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit : InheritanceFlags.None,
            PropagationFlags.None,
            AccessControlType.Allow);
        if (info is DirectoryInfo directory)
        {
            var security = directory.GetAccessControl();
            security.AddAccessRule(rule);
            directory.SetAccessControl(security);
        }
        else
        {
            var file = (FileInfo)info;
            var security = file.GetAccessControl();
            security.AddAccessRule(rule);
            file.SetAccessControl(security);
        }
    }

    private static void AssertProtected(string path, bool inherit)
    {
        FileSystemSecurity security;
        if (Directory.Exists(path))
        {
            var directory = new DirectoryInfo(path);
            security = directory.GetAccessControl();
        }
        else
        {
            var file = new FileInfo(path);
            security = file.GetAccessControl();
        }

        var ruleText = string.Join(";", security.GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .Select(rule => $"{rule.IdentityReference}:{rule.AccessControlType}:{rule.InheritanceFlags}:{rule.IsInherited}"));
        Assert.True(security.AreAccessRulesProtected, $"{path} rules={ruleText}");
        var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .ToArray();
        Assert.NotEmpty(rules);
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null).Value,
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null).Value
        };
        Assert.All(rules, rule =>
        {
            Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
            Assert.Contains(((SecurityIdentifier)rule.IdentityReference).Value, allowed);
            if (inherit)
            {
                Assert.True(rule.InheritanceFlags.HasFlag(InheritanceFlags.ContainerInherit));
                Assert.True(rule.InheritanceFlags.HasFlag(InheritanceFlags.ObjectInherit));
            }
            else
            {
                Assert.Equal(InheritanceFlags.None, rule.InheritanceFlags);
            }
        });
    }
}
