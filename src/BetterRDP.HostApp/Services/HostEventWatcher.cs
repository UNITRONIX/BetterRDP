using BetterRDP.Core.Engine;
using BetterRDP.Core.Models;
using BetterRDP.Core.Services;
using BetterRDP.Core.Sessions;
using H.NotifyIcon.Core;
using Microsoft.UI.Dispatching;

namespace BetterRDP.HostApp.Services;

/// <summary>
/// Background poll of sessions and engine status for tray balloons.
/// Runs independently of which page is open (including when the window is hidden).
/// Session policy and disconnected-session cleanup are enforced by the services.
/// </summary>
public sealed class HostEventWatcher
{
    private readonly ISessionMonitor _sessions;
    private readonly ISessionHostEngine _engine;
    private readonly IAppSettingsStore _settings;
    private readonly ITrayNotifier _tray;
    private readonly IAppLog _log;
    private readonly DispatcherQueue _dispatcher;

    private DispatcherQueueTimer? _timer;
    private int _intervalSeconds;
    private bool _sessionsPrimed;
    private bool _enginePrimed;
    private Dictionary<int, HostSession>? _previousSessions;
    private EngineStatus? _previousEngine;
    private string? _lastEngineException;

    public HostEventWatcher(
        ISessionMonitor sessions,
        ISessionHostEngine engine,
        IAppSettingsStore settings,
        ITrayNotifier tray,
        IAppLog log,
        DispatcherQueue dispatcher)
    {
        _sessions = sessions;
        _engine = engine;
        _settings = settings;
        _tray = tray;
        _log = log;
        _dispatcher = dispatcher;
    }

    public void Start()
    {
        if (_timer is not null)
        {
            return;
        }

        _intervalSeconds = ReadInterval();
        _timer = _dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(_intervalSeconds);
        _timer.IsRepeating = true;
        _timer.Tick += async (_, _) => await TickAsync();
        _timer.Start();
        _ = TickAsync();
    }

    public void Stop()
    {
        if (_timer is null)
        {
            return;
        }

        _timer.Stop();
        _timer = null;
    }

    private async Task TickAsync()
    {
        var desired = ReadInterval();
        if (_timer is not null && desired != _intervalSeconds)
        {
            _intervalSeconds = desired;
            _timer.Interval = TimeSpan.FromSeconds(desired);
        }

        var settings = _settings.Load();
        var notify = settings.TrayNotificationsEnabled;

        try
        {
            await WatchSessionsAsync(notify);
        }
        catch
        {
            // Session enumeration failures are shown on the Sesje page; skip tray spam.
        }

        try
        {
            await WatchEngineAsync(notify);
        }
        catch (Exception exception)
        {
            if (notify
                && _enginePrimed
                && !string.Equals(_lastEngineException, exception.Message, StringComparison.Ordinal))
            {
                _lastEngineException = exception.Message;
                _tray.Show(L.Get("tray.engine.error"), exception.Message, NotificationIcon.Error);
            }

            _enginePrimed = true;
        }
    }

    private async Task WatchSessionsAsync(bool notify)
    {
        var all = await _sessions.GetSessionsAsync(CancellationToken.None);
        var visible = SessionBoard.Visible(all);
        var index = SessionWatchDiff.Index(visible);

        if (_sessionsPrimed && notify && _previousSessions is not null)
        {
            foreach (var change in SessionWatchDiff.Compare(_previousSessions, visible))
            {
                switch (change.Kind)
                {
                    case SessionWatchChangeKind.Connected:
                        _tray.Show(L.Get("tray.session.connected"), FormatSession(change.Session), NotificationIcon.Info);
                        break;
                    case SessionWatchChangeKind.Disconnected:
                        _tray.Show(L.Get("tray.session.disconnected"), FormatSession(change.Session), NotificationIcon.Warning);
                        break;
                }
            }
        }

        _previousSessions = index;
        _sessionsPrimed = true;
    }

    private async Task WatchEngineAsync(bool notify)
    {
        var status = await _engine.GetStatusAsync(CancellationToken.None);
        _lastEngineException = null;

        if (_enginePrimed && notify && EngineWatchDiff.BecameError(_previousEngine, status))
        {
            var detail = string.IsNullOrWhiteSpace(status.HealthDetail)
                ? status.Message
                : status.HealthDetail;
            var icon = status.Health == EngineHealth.Unhealthy
                ? NotificationIcon.Error
                : NotificationIcon.Warning;
            _tray.Show(L.Get("tray.engine.error"), detail, icon);
        }

        if (_enginePrimed && notify && EngineWatchDiff.BecameUpdateAvailable(_previousEngine, status))
        {
            var detail = L.Format(
                "engine.attention.update",
                ("installed", string.IsNullOrWhiteSpace(status.EngineVersion) ? "—" : status.EngineVersion),
                ("payload", string.IsNullOrWhiteSpace(status.PayloadVersion) ? "—" : status.PayloadVersion));
            _tray.Show(L.Get("tray.engine.update"), detail, NotificationIcon.Info);
        }

        _previousEngine = status;
        _enginePrimed = true;
    }

    private int ReadInterval() => Math.Clamp(_settings.Load().RefreshIntervalSeconds, 2, 120);

    private static string FormatSession(HostSession session)
    {
        var user = string.IsNullOrWhiteSpace(session.UserName)
            ? session.Protocol == SessionProtocol.Rdp
                && session.State is SessionConnectState.Connected
                    or SessionConnectState.ConnectQuery
                    or SessionConnectState.Init
                ? L.Get("sessions.user.signing")
                : L.Get("sessions.user.none")
            : string.IsNullOrWhiteSpace(session.Domain)
                || session.Domain.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)
                ? session.UserName
                : $"{session.Domain}\\{session.UserName}";

        var parts = new List<string> { user, L.Format("tray.session.id", ("id", session.SessionId)) };
        if (!string.IsNullOrWhiteSpace(session.ClientAddress))
        {
            parts.Add(session.ClientAddress);
        }
        else if (!string.IsNullOrWhiteSpace(session.ClientName))
        {
            parts.Add(session.ClientName);
        }

        return string.Join(" · ", parts);
    }
}
