using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BetterRDP.Core.Connector;

namespace BetterRDP.WindowsHost.Connector;

public sealed class ConnectorConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public string DirectoryPath { get; }
    public string ConfigPath { get; }
    public string StatusPath { get; }

    public ConnectorConfigStore()
        : this(ResolveDefaultDirectory())
    {
    }

    private static string ResolveDefaultDirectory()
    {
        var overrideDirectory = Environment.GetEnvironmentVariable("BETTERRDP_CONNECTOR_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(overrideDirectory))
        {
            return overrideDirectory.Trim();
        }
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "BetterRDP");
    }

    public ConnectorConfigStore(string directoryPath)
    {
        DirectoryPath = directoryPath;
        ConfigPath = Path.Combine(directoryPath, "BetterDesk.json");
        StatusPath = Path.Combine(directoryPath, "BetterDesk.status.json");
    }

    public BetterDeskConnectorConfig? Load()
    {
        try
        {
            if (!File.Exists(ConfigPath)) return null;
            ConnectorDataAcl.EnsureDirectory(DirectoryPath);
            var json = File.ReadAllText(ConfigPath, Encoding.UTF8);
            var config = JsonSerializer.Deserialize<BetterDeskConnectorConfig>(json, JsonOptions);
            if (config is null) return null;
            return MigrateLegacyIdentity(config);
        }
        catch
        {
            return null;
        }
    }

    public void Save(BetterDeskConnectorConfig config)
    {
        ConnectorDataAcl.EnsureDirectory(DirectoryPath);
        var json = JsonSerializer.Serialize(config, JsonOptions);
        var temp = ConfigPath + ".tmp";
        File.WriteAllText(temp, json, new UTF8Encoding(false));
        File.Move(temp, ConfigPath, overwrite: true);
        ConnectorDataAcl.EnsureFile(ConfigPath);
    }

    public void Delete()
    {
        try { if (File.Exists(ConfigPath)) File.Delete(ConfigPath); } catch { }
        try { if (File.Exists(StatusPath)) File.Delete(StatusPath); } catch { }
    }

    public static BetterDeskConnectorConfig CreatePaired(
        string serverUrl,
        string deviceId,
        string deviceName,
        HostIdentity identity,
        string fingerprintHex)
    {
        return new BetterDeskConnectorConfig(
            serverUrl.TrimEnd('/'),
            deviceId,
            deviceName,
            ConnectorIdentityProtection.ProtectBase64(identity.ExportPkcs8()),
            fingerprintHex,
            Enabled: true,
            MaxSessions: 4,
            AllowedAccounts: string.Empty,
            IdentityKeyProtection: ConnectorIdentityProtection.DpapiMarker);
    }

    private BetterDeskConnectorConfig MigrateLegacyIdentity(BetterDeskConnectorConfig config)
    {
        if (!ConnectorIdentityProtection.IsLegacyPlaintext(config) ||
            string.IsNullOrWhiteSpace(config.IdentityKeyPkcs8Base64))
        {
            return config;
        }

        var pkcs8 = Convert.FromBase64String(config.IdentityKeyPkcs8Base64);
        var migrated = config with
        {
            IdentityKeyPkcs8Base64 = ConnectorIdentityProtection.ProtectBase64(pkcs8),
            IdentityKeyProtection = ConnectorIdentityProtection.DpapiMarker
        };
        Save(migrated);
        return migrated;
    }

    public static string GenerateDeviceId()
    {
        Span<byte> bytes = stackalloc byte[4];
        RandomNumberGenerator.Fill(bytes);
        return "BRDP-" + Convert.ToHexString(bytes);
    }
}

public sealed class ConnectorStatusStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly ConnectorConfigStore _store;

    public ConnectorStatusStore(ConnectorConfigStore store) => _store = store;

    public void Write(BetterDeskConnectorStatus status)
    {
        try
        {
            ConnectorDataAcl.EnsureDirectory(_store.DirectoryPath);
            var json = JsonSerializer.Serialize(status with { UpdatedAt = DateTimeOffset.UtcNow }, JsonOptions);
            var temp = _store.StatusPath + ".tmp";
            File.WriteAllText(temp, json, new UTF8Encoding(false));
            File.Move(temp, _store.StatusPath, overwrite: true);
            ConnectorDataAcl.EnsureFile(_store.StatusPath);
        }
        catch
        {
            // Status snapshots are diagnostic; a write failure must not stop the connector.
        }
    }

    public BetterDeskConnectorStatus? Read()
    {
        try
        {
            if (!File.Exists(_store.StatusPath)) return null;
            var json = File.ReadAllText(_store.StatusPath, Encoding.UTF8);
            return JsonSerializer.Deserialize<BetterDeskConnectorStatus>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }
}
