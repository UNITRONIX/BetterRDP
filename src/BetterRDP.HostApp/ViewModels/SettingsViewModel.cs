using System.Collections.ObjectModel;
using System.Diagnostics;
using BetterRDP.Core.Localization;
using BetterRDP.Core.Models;
using BetterRDP.Core.Services;
using BetterRDP.Core.Sessions;
using BetterRDP.HostApp.Services;
using BetterRDP.WindowsHost.Settings;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterRDP.HostApp.ViewModels;

public partial class SettingsViewModel : ObservableObject
{
    private readonly IAppSettingsStore _store;
    private readonly IStartupRegistration _startup;
    private readonly IRdpListenerConfig _listener;
    private readonly IThemeApplier _theme;
    private readonly IAppLog _log;
    private readonly IOperatorSession _operator;

    public SettingsViewModel(
        IAppSettingsStore store,
        IStartupRegistration startup,
        IRdpListenerConfig listener,
        IThemeApplier theme,
        IAppLog log,
        IOperatorSession operatorSession)
    {
        _store = store;
        _startup = startup;
        _listener = listener;
        _theme = theme;
        _log = log;
        _operator = operatorSession;
        _operator.ModeChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(CanMutateSettings));
            OnPropertyChanged(nameof(CanMutateIdleMinutes));
        };
        LogDirectory = log.DirectoryPath;
    }

    public bool CanMutateSettings => _operator.IsOperator;

    public bool CanMutateIdleMinutes => CanMutateSettings && IdleDisconnectEnabled;

    public bool NeedsOperator => !_operator.IsOperator;

    public IReadOnlyList<LanguageInfo> Languages => L.Current.Languages;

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
    private bool idleDisconnectEnabled = true;

    [ObservableProperty]
    private int idleDisconnectMinutes = AppSettings.DefaultIdleDisconnectMinutes;

    [ObservableProperty]
    private string language = "en";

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

    partial void OnIdleDisconnectEnabledChanged(bool value) => OnPropertyChanged(nameof(CanMutateIdleMinutes));

    public async Task LoadAsync()
    {
        var settings = _store.Load();
        RefreshIntervalSeconds = settings.RefreshIntervalSeconds;
        Theme = settings.Theme;
        TrayNotificationsEnabled = settings.TrayNotificationsEnabled;
        IdleDisconnectEnabled = settings.IdleDisconnectEnabled;
        IdleDisconnectMinutes = SessionIdlePolicy.ClampMinutes(settings.IdleDisconnectMinutes);
        Language = string.IsNullOrWhiteSpace(settings.Language) ? "en" : settings.Language;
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

    public void UpdateLanguage(string id)
    {
        if (string.IsNullOrWhiteSpace(id)
            || string.Equals(Language, id, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        Save(settings => settings.Language = id);
        Language = id;
        L.Current.SetLanguage(id);
        Notice = L.Get("settings.notice.language");
    }

    public void UpdateRefresh(int seconds)
    {
        if (!EnsureCanMutate())
        {
            return;
        }

        Save(settings => settings.RefreshIntervalSeconds = seconds);
        RefreshIntervalSeconds = Math.Clamp(seconds, 2, 120);
        Notice = L.Get("settings.notice.refresh");
        _operator.NoteActivity();
    }

    public void UpdateStartup(bool enabled)
    {
        if (!EnsureCanMutate())
        {
            return;
        }

        try
        {
            _startup.SetEnabled(enabled, BetterRdpBackgroundService.ResolveExecutablePath());
            Save(settings => settings.LaunchAtStartup = enabled);
            LaunchAtStartup = enabled;
            ErrorMessage = null;
            Notice = enabled ? L.Get("settings.notice.startup") : L.Get("settings.notice.startupoff");
            _operator.NoteActivity();
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
    }

    public void UpdateTheme(AppTheme theme)
    {
        if (!EnsureCanMutate())
        {
            return;
        }

        Save(settings => settings.Theme = theme);
        Theme = theme;
        _theme.Apply(theme);
        Notice = L.Get("settings.notice.theme");
        _operator.NoteActivity();
    }

    public void UpdateTrayNotifications(bool enabled)
    {
        if (!EnsureCanMutate())
        {
            return;
        }

        Save(settings => settings.TrayNotificationsEnabled = enabled);
        TrayNotificationsEnabled = enabled;
        Notice = enabled
            ? L.Get("settings.notice.trayon")
            : L.Get("settings.notice.trayoff");
        _operator.NoteActivity();
    }

    public void UpdateIdleDisconnectEnabled(bool enabled)
    {
        if (!EnsureCanMutate())
        {
            return;
        }

        Save(settings => settings.IdleDisconnectEnabled = enabled);
        IdleDisconnectEnabled = enabled;
        Notice = L.Get("settings.notice.idle");
        _operator.NoteActivity();
    }

    public void UpdateIdleDisconnectMinutes(int minutes)
    {
        if (!EnsureCanMutate())
        {
            return;
        }

        minutes = SessionIdlePolicy.ClampMinutes(minutes);
        Save(settings => settings.IdleDisconnectMinutes = minutes);
        IdleDisconnectMinutes = minutes;
        Notice = L.Get("settings.notice.idle");
        _operator.NoteActivity();
    }

    public async Task ApplyPortAsync(int port)
    {
        if (!EnsureCanMutate())
        {
            return;
        }

        try
        {
            await _listener.SetPortAsync(port, CancellationToken.None);
            Port = port;
            ErrorMessage = null;
            Notice = L.Get("settings.notice.port");
            _operator.NoteActivity();
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
    }

    public async Task RestartListenerAsync()
    {
        if (!EnsureCanMutate())
        {
            return;
        }

        try
        {
            Notice = L.Get("settings.notice.restarting");
            await _listener.RestartListenerAsync(CancellationToken.None);
            ErrorMessage = null;
            Notice = L.Get("settings.notice.restarted");
            _operator.NoteActivity();
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
    }

    private bool EnsureCanMutate()
    {
        if (_operator.IsOperator)
        {
            return true;
        }

        return false;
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
            Notice = L.Get("settings.notice.logs");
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