using System.Collections.ObjectModel;
using System.Diagnostics;
using BetterRDP.Core.Models;
using BetterRDP.Core.Services;
using BetterRDP.HostApp.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterRDP.HostApp.ViewModels;

public partial class SettingsViewModel : ObservableObject
{
    private readonly IAppSettingsStore _store;
    private readonly IStartupRegistration _startup;
    private readonly IRdpListenerConfig _listener;
    private readonly IThemeApplier _theme;
    private readonly IAppLog _log;

    public SettingsViewModel(
        IAppSettingsStore store,
        IStartupRegistration startup,
        IRdpListenerConfig listener,
        IThemeApplier theme,
        IAppLog log)
    {
        _store = store;
        _startup = startup;
        _listener = listener;
        _theme = theme;
        _log = log;
        LogDirectory = log.DirectoryPath;
    }

    public ObservableCollection<string> RecentErrors { get; } = [];

    [ObservableProperty]
    private int refreshIntervalSeconds = AppSettings.DefaultRefreshIntervalSeconds;

    [ObservableProperty]
    private bool launchAtStartup;

    [ObservableProperty]
    private AppTheme theme;

    [ObservableProperty]
    private bool trayNotificationsEnabled = true;

    [ObservableProperty]
    private int port = 3389;

    [ObservableProperty]
    private string? errorMessage;

    [ObservableProperty]
    private string? notice;

    [ObservableProperty]
    private string logDirectory = "";

    [ObservableProperty]
    private bool hasRecentErrors;

    [ObservableProperty]
    private bool hasNoRecentErrors = true;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    partial void OnErrorMessageChanged(string? value) => OnPropertyChanged(nameof(HasError));

    partial void OnNoticeChanged(string? value) => OnPropertyChanged(nameof(HasNotice));

    public async Task LoadAsync()
    {
        var settings = _store.Load();
        RefreshIntervalSeconds = settings.RefreshIntervalSeconds;
        Theme = settings.Theme;
        TrayNotificationsEnabled = settings.TrayNotificationsEnabled;
        LogDirectory = _log.DirectoryPath;
        RefreshRecentErrors();
        try
        {
            LaunchAtStartup = _startup.IsEnabled();
        }
        catch (Exception exception)
        {
            ReportError(exception);
            LaunchAtStartup = settings.LaunchAtStartup;
        }

        try
        {
            Port = await _listener.GetPortAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
    }

    public void UpdateRefresh(int seconds)
    {
        Save(settings => settings.RefreshIntervalSeconds = seconds);
        RefreshIntervalSeconds = Math.Clamp(seconds, 2, 120);
        Notice = "Zapisano odstęp odświeżania.";
    }

    public void UpdateStartup(bool enabled)
    {
        try
        {
            _startup.SetEnabled(enabled, Environment.ProcessPath ?? "");
            Save(settings => settings.LaunchAtStartup = enabled);
            LaunchAtStartup = enabled;
            ErrorMessage = null;
            Notice = enabled ? "BetterRDP uruchomi się przy logowaniu." : "Wyłączono autostart.";
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
    }

    public void UpdateTheme(AppTheme theme)
    {
        Save(settings => settings.Theme = theme);
        Theme = theme;
        _theme.Apply(theme);
        Notice = "Zmieniono motyw.";
    }

    public void UpdateTrayNotifications(bool enabled)
    {
        Save(settings => settings.TrayNotificationsEnabled = enabled);
        TrayNotificationsEnabled = enabled;
        Notice = enabled
            ? "Powiadomienia zasobnika włączone."
            : "Powiadomienia zasobnika wyłączone.";
    }

    public async Task ApplyPortAsync(int port)
    {
        try
        {
            await _listener.SetPortAsync(port, CancellationToken.None);
            Port = port;
            ErrorMessage = null;
            Notice = "Zapisano port. Nasłuch zmieni się po restarcie usługi pulpitu zdalnego.";
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
    }

    public async Task RestartListenerAsync()
    {
        try
        {
            Notice = "Restart usługi pulpitu zdalnego…";
            await _listener.RestartListenerAsync(CancellationToken.None);
            ErrorMessage = null;
            Notice = "Usługa pulpitu zdalnego została uruchomiona ponownie.";
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
    }

    public void OpenLogFolder()
    {
        try
        {
            Directory.CreateDirectory(_log.DirectoryPath);
            Process.Start(new ProcessStartInfo
            {
                FileName = _log.DirectoryPath,
                UseShellExecute = true
            });
            Notice = "Otwarto folder logów.";
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
    }

    public void RefreshRecentErrors()
    {
        RecentErrors.Clear();
        foreach (var entry in _log.ReadRecentErrors(12))
        {
            RecentErrors.Add(entry);
        }

        HasRecentErrors = RecentErrors.Count > 0;
        HasNoRecentErrors = !HasRecentErrors;
    }

    private void Save(Action<AppSettings> change)
    {
        var settings = _store.Load();
        change(settings);
        _store.Save(settings);
        ErrorMessage = null;
    }

    private void ReportError(Exception exception)
    {
        _log.Error(nameof(SettingsViewModel), exception.Message, exception);
        ErrorMessage = exception.Message;
        RefreshRecentErrors();
    }
}