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
/// Also enforces idle RDP disconnect when enabled in settings.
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
            await WatchSessionsAsync(settings, notify);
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

    private async Task WatchSessionsAsync(AppSettings settings, bool notify)
    {
        var all = await _sessions.GetSessionsAsync(CancellationToken.None);
        var idleDisconnected = await EnforceIdleDisconnectAsync(all, settings, notify);
        if (idleDisconnected.Count > 0)
        {
            all = await _sessions.GetSessionsAsync(CancellationToken.None);
        }

        var visible = SessionBoard.Visible(all);
        var index = SessionWatchDiff.Index(visible);

        if (_sessionsPrimed && notify && _previousSessions is not null)
        {
            foreach (var change in SessionWatchDiff.Compare(_previousSessions, visible))
            {
                if (change.Kind == SessionWatchChangeKind.Disconnected
                    && idleDisconnected.Contains(change.Session.SessionId))
                {
                    continue;
                }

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

    private async Task<HashSet<int>> EnforceIdleDisconnectAsync(
        IReadOnlyList<HostSession> sessions,
        AppSettings settings,
        bool notify)
    {
        var disconnected = new HashSet<int>();
        if (!settings.IdleDisconnectEnabled)
        {
            return disconnected;
        }

        var minutes = SessionIdlePolicy.ClampMinutes(settings.IdleDisconnectMinutes);
        foreach (var session in sessions)
        {
            TimeSpan? idle;
            try
            {
                idle = await _sessions.GetIdleDurationAsync(session.SessionId, CancellationToken.None);
            }
            catch (Exception exception)
            {
                _log.Error(
                    nameof(HostEventWatcher),
                    $"Idle query failed for session {session.SessionId}: {exception.Message}",
                    exception);
                continue;
            }

            if (!SessionIdlePolicy.ShouldDisconnect(session, idle, enabled: true, minutes))
            {
                continue;
            }

            try
            {
                await _sessions.DisconnectAsync(session.SessionId, CancellationToken.None);
                disconnected.Add(session.SessionId);
                _log.Info(
                    nameof(HostEventWatcher),
                    $"Disconnected idle RDP session {session.SessionId} ({session.UserName}) after {idle}.");
                if (notify)
                {
                    _tray.Show(L.Get("tray.session.idle"), FormatSession(session), NotificationIcon.Warning);
                }
            }
            catch (Exception exception)
            {
                _log.Error(
                    nameof(HostEventWatcher),
                    $"Idle disconnect failed for session {session.SessionId}: {exception.Message}",
                    exception);
            }
        }

        return disconnected;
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
