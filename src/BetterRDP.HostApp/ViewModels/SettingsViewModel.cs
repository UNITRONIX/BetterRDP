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

    public SettingsViewModel(
        IAppSettingsStore store,
        IStartupRegistration startup,
        IRdpListenerConfig listener,
        IThemeApplier theme)
    {
        _store = store;
        _startup = startup;
        _listener = listener;
        _theme = theme;
    }

    [ObservableProperty]
    private int refreshIntervalSeconds = AppSettings.DefaultRefreshIntervalSeconds;

    [ObservableProperty]
    private bool launchAtStartup;

    [ObservableProperty]
    private AppTheme theme;

    [ObservableProperty]
    private int port = 3389;

    [ObservableProperty]
    private string? errorMessage;

    [ObservableProperty]
    private string? notice;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    partial void OnErrorMessageChanged(string? value) => OnPropertyChanged(nameof(HasError));

    partial void OnNoticeChanged(string? value) => OnPropertyChanged(nameof(HasNotice));

    public async Task LoadAsync()
    {
        var settings = _store.Load();
        RefreshIntervalSeconds = settings.RefreshIntervalSeconds;
        Theme = settings.Theme;
        try
        {
            LaunchAtStartup = _startup.IsEnabled();
        }
        catch (Exception exception)
        {
            ErrorMessage = exception.Message;
            LaunchAtStartup = settings.LaunchAtStartup;
        }

        try
        {
            Port = await _listener.GetPortAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            ErrorMessage = exception.Message;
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
            ErrorMessage = exception.Message;
        }
    }

    public void UpdateTheme(AppTheme theme)
    {
        Save(settings => settings.Theme = theme);
        Theme = theme;
        _theme.Apply(theme);
        Notice = "Zmieniono motyw.";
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
            ErrorMessage = exception.Message;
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
            ErrorMessage = exception.Message;
        }
    }

    private void Save(Action<AppSettings> change)
    {
        var settings = _store.Load();
        change(settings);
        _store.Save(settings);
        ErrorMessage = null;
    }
}
