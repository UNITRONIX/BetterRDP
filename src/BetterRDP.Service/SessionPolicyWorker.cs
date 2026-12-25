using BetterRDP.Core.Models;
using BetterRDP.Core.Policy;
using BetterRDP.Core.Services;

namespace BetterRDP.Service;

/// <summary>
/// Session-0 worker that enforces the machine-wide HostPolicy without the GUI running.
/// </summary>
internal sealed class SessionPolicyWorker : BackgroundService
{
    private static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(15);
    private readonly ISessionMonitor _sessions;
    private readonly IHostPolicyStore _policies;
    private readonly IAppLog _log;

    public SessionPolicyWorker(ISessionMonitor sessions, IHostPolicyStore policies, IAppLog log)
    {
        _sessions = sessions;
        _policies = policies;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _log.Info(nameof(SessionPolicyWorker), "Session policy worker started.");
        using var timer = new PeriodicTimer(SweepInterval);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await EnforceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                _log.Error(nameof(SessionPolicyWorker), "Policy enforcement failed: " + exception.Message, exception);
            }

            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken))
                {
                    return;
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task EnforceAsync(CancellationToken cancellationToken)
    {
        var policy = _policies.Load();
        if (!policy.EnforcementEnabled)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var current = await _sessions.GetSessionsAsync(cancellationToken);
        var snapshots = new List<HostSession>(current.Count);
        foreach (var session in current)
        {
            var snapshot = session with { SnapshotUtc = now };
            if (session.Protocol == SessionProtocol.Rdp && session.IsAttached)
            {
                try
                {
                    snapshot = snapshot with { IdleFor = await _sessions.GetIdleDurationAsync(session.SessionId, cancellationToken) };
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    _log.Warning(
                        nameof(SessionPolicyWorker),
                        $"Idle query failed for session {session.SessionId}: {exception.Message}");
                }
            }

            snapshots.Add(snapshot);
        }

        foreach (var decision in SessionPolicyEngine.Evaluate(snapshots, policy, now))
        {
            if (decision.Suppressed != SuppressionReason.None)
            {
                continue;
            }

            try
            {
                if (decision.Kind == EnforcementKind.Disconnect)
                {
                    await _sessions.DisconnectAsync(decision.SessionId, cancellationToken);
                }
                else
                {
                    await _sessions.LogoffAsync(decision.SessionId, cancellationToken);
                }

                _log.Info(
                    nameof(SessionPolicyWorker),
                    $"Applied {decision.RuleId} ({decision.Kind}) to session {decision.SessionId} ({decision.UserName}).");
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _log.Error(
                    nameof(SessionPolicyWorker),
                    $"Policy action {decision.RuleId} failed for session {decision.SessionId}: {exception.Message}",
                    exception);
            }
        }
    }
}
