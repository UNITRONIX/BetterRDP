using BetterRDP.Core.Services;

namespace BetterRDP.Connector;

public sealed class DisconnectedSessionCleanup
{
    private readonly ISessionMonitor _sessions;
    private readonly IAppLog _log;

    public DisconnectedSessionCleanup(ISessionMonitor sessions, IAppLog log)
    {
        _sessions = sessions;
        _log = log;
    }

    public async Task<int> SweepAsync(DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        var sessions = await _sessions.GetSessionsAsync(cancellationToken);
        var candidates = sessions
            .Where(session => ConnectorSessionRetention.ShouldLogoff(session, nowUtc))
            .ToArray();
        if (candidates.Length == 0)
        {
            return 0;
        }

        var current = (await _sessions.GetSessionsAsync(cancellationToken))
            .ToDictionary(session => session.SessionId);
        var loggedOff = 0;
        foreach (var candidate in candidates)
        {
            if (!current.TryGetValue(candidate.SessionId, out var live)
                || !ConnectorSessionRetention.ShouldLogoff(live, nowUtc))
            {
                continue;
            }

            try
            {
                await _sessions.LogoffAsync(candidate.SessionId, cancellationToken);
                loggedOff++;
                _log.Info(
                    nameof(DisconnectedSessionCleanup),
                    $"Logged off disconnected BetterRDP session {candidate.SessionId} ({candidate.UserName}) after {nowUtc - candidate.DisconnectedUtc!.Value}.");
            }
            catch (Exception exception)
            {
                _log.Error(
                    nameof(DisconnectedSessionCleanup),
                    $"Logoff failed for disconnected BetterRDP session {candidate.SessionId}: {exception.Message}",
                    exception);
            }
        }

        return loggedOff;
    }
}
