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

    public const int DefaultIdleDisconnectMinutes = 30;

    public int RefreshIntervalSeconds { get; set; } = DefaultRefreshIntervalSeconds;

    public bool LaunchAtStartup { get; set; }

    public AppTheme Theme { get; set; } = AppTheme.Default;

    public bool TrayNotificationsEnabled { get; set; } = true;

    public bool IdleDisconnectEnabled { get; set; } = true;

    public int IdleDisconnectMinutes { get; set; } = DefaultIdleDisconnectMinutes;

    public string Language { get; set; } = "en";

    public AppSettings Clone() => new()
    {
        RefreshIntervalSeconds = RefreshIntervalSeconds,
        LaunchAtStartup = LaunchAtStartup,
        Theme = Theme,
        TrayNotificationsEnabled = TrayNotificationsEnabled,
        IdleDisconnectEnabled = IdleDisconnectEnabled,
        IdleDisconnectMinutes = IdleDisconnectMinutes,
        Language = Language
    };
}
