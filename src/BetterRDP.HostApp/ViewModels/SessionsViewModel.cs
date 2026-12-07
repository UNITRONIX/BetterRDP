using System.Collections.ObjectModel;
using BetterRDP.Core.Services;
using BetterRDP.Core.Sessions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterRDP.HostApp.ViewModels;

public partial class SessionsViewModel : ObservableObject
{
    private readonly ISessionMonitor _monitor;
    private readonly IAppSettingsStore _settings;
    private readonly IAppLog _log;
    private readonly IOperatorSession _operator;

    public SessionsViewModel(
        ISessionMonitor monitor,
        IAppSettingsStore settings,
        IAppLog log,
        IOperatorSession operatorSession)
    {
        _monitor = monitor;
        _settings = settings;
        _log = log;
        _operator = operatorSession;
    }

    public ObservableCollection<SessionItemViewModel> Sessions { get; } = [];

    [ObservableProperty]
    private string subtitle = "Odczyt sesji…";

    [ObservableProperty]
    private string? errorMessage;

    [ObservableProperty]
    private bool isEmpty;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public int RefreshIntervalSeconds => Math.Clamp(_settings.Load().RefreshIntervalSeconds, 2, 120);

    partial void OnErrorMessageChanged(string? value) => OnPropertyChanged(nameof(HasError));

    [RelayCommand]
    public async Task RefreshAsync()
    {
        try
        {
            var sessions = SessionBoard.Visible(await _monitor.GetSessionsAsync(CancellationToken.None));
            Sessions.Clear();
            foreach (var session in sessions)
            {
                Sessions.Add(new SessionItemViewModel(session));
            }

            ErrorMessage = null;
            IsEmpty = Sessions.Count == 0;
            Subtitle = $"{Environment.MachineName} · {Sessions.Count} {SessionWord(Sessions.Count)}";
        }
        catch (Exception exception)
        {
            ReportError(exception);
            IsEmpty = false;
        }
    }

    public Task DisconnectAsync(int sessionId)
        => Run(() =>
        {
            _operator.EnsureOperator();
            return _monitor.DisconnectAsync(sessionId, CancellationToken.None);
        });

    public Task LogoffAsync(int sessionId)
        => Run(() =>
        {
            _operator.EnsureOperator();
            return _monitor.LogoffAsync(sessionId, CancellationToken.None);
        });

    public Task SendMessageAsync(int sessionId, string title, string text)
        => Run(() =>
        {
            _operator.EnsureOperator();
            return _monitor.SendMessageAsync(sessionId, title, text, CancellationToken.None);
        });

    private async Task Run(Func<Task> action)
    {
        try
        {
            await action();
            _operator.NoteActivity();
            await RefreshAsync();
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
    }

    private void ReportError(Exception exception)
    {
        _log.Error(nameof(SessionsViewModel), exception.Message, exception);
        ErrorMessage = exception.Message;
    }

    private static string SessionWord(int count)
    {
        var tens = count % 100;
        if (tens is >= 12 and <= 14)
        {
            return "sesji";
        }

        return (count % 10) switch
        {
            1 => "sesja",
            >= 2 and <= 4 => "sesje",
            _ => "sesji"
        };
    }
}
