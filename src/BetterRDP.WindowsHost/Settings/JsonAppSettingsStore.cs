using System.Text.Json;
using BetterRDP.Core.Models;
using BetterRDP.Core.Services;

namespace BetterRDP.WindowsHost.Settings;

public sealed class JsonAppSettingsStore : IAppSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _path;

    public JsonAppSettingsStore()
        : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BetterRDP",
            "settings.json"))
    {
    }

    internal JsonAppSettingsStore(string path) => _path = path;

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return new AppSettings();
            }

            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path)) ?? new AppSettings();
            settings.RefreshIntervalSeconds = Math.Clamp(settings.RefreshIntervalSeconds, 2, 120);
            if (string.IsNullOrWhiteSpace(settings.Language))
            {
                settings.Language = "en";
            }

            return settings;
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.RefreshIntervalSeconds = Math.Clamp(settings.RefreshIntervalSeconds, 2, 120);
        if (string.IsNullOrWhiteSpace(settings.Language))
        {
            settings.Language = "en";
        }

        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(_path, JsonSerializer.Serialize(settings, JsonOptions));
    }
}
