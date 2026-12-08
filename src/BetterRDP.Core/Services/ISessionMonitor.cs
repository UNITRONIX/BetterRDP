using BetterRDP.Core.Models;

namespace BetterRDP.Core.Services;

public interface ISessionMonitor
{
    Task<IReadOnlyList<HostSession>> GetSessionsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Time since last keyboard/mouse input in the session, or null when unavailable.
    /// </summary>
    Task<TimeSpan?> GetIdleDurationAsync(int sessionId, CancellationToken cancellationToken);

    Task DisconnectAsync(int sessionId, CancellationToken cancellationToken);

    Task LogoffAsync(int sessionId, CancellationToken cancellationToken);

    Task SendMessageAsync(int sessionId, string title, string text, CancellationToken cancellationToken);
}
