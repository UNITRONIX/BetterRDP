using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BetterRDP.Core.Connector;

namespace BetterRDP.Connector;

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
            var json = File.ReadAllText(ConfigPath, Encoding.UTF8);
            return JsonSerializer.Deserialize<BetterDeskConnectorConfig>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public void Save(BetterDeskConnectorConfig config)
    {
        Directory.CreateDirectory(DirectoryPath);
        var json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(ConfigPath, json, new UTF8Encoding(false));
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
            Directory.CreateDirectory(_store.DirectoryPath);
            var json = JsonSerializer.Serialize(status with { UpdatedAt = DateTimeOffset.UtcNow }, JsonOptions);
            var temp = _store.StatusPath + ".tmp";
            File.WriteAllText(temp, json, new UTF8Encoding(false));
            File.Move(temp, _store.StatusPath, overwrite: true);
        }
        catch
        {
            // Status snapshots are diagnostic; a write failure must not stop the connector.
        }
    }
}
