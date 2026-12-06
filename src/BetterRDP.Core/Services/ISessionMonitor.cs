using BetterRDP.Core.Models;

namespace BetterRDP.Core.Services;

public interface ISessionMonitor
{
    Task<IReadOnlyList<HostSession>> GetSessionsAsync(CancellationToken cancellationToken);

    Task DisconnectAsync(int sessionId, CancellationToken cancellationToken);

    Task LogoffAsync(int sessionId, CancellationToken cancellationToken);

    Task SendMessageAsync(int sessionId, string title, string text, CancellationToken cancellationToken);
}
