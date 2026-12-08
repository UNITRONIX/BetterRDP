namespace BetterRDP.Core.Models;

public enum AppTheme
{
    Default,
    Light,
    Dark
}

public sealed class AppSettings
{
    public const int DefaultRefreshIntervalSeconds = 5;

    public int RefreshIntervalSeconds { get; set; } = DefaultRefreshIntervalSeconds;

    public bool LaunchAtStartup { get; set; }

    public AppTheme Theme { get; set; } = AppTheme.Default;

    public bool TrayNotificationsEnabled { get; set; } = true;

    public string Language { get; set; } = "en";

    public AppSettings Clone() => new()
    {
        RefreshIntervalSeconds = RefreshIntervalSeconds,
        LaunchAtStartup = LaunchAtStartup,
        Theme = Theme,
        TrayNotificationsEnabled = TrayNotificationsEnabled,
        Language = Language
    };
}
