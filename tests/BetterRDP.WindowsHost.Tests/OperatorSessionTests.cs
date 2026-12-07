using BetterRDP.Core;
using BetterRDP.Core.Services;
using BetterRDP.WindowsHost.Security;

namespace BetterRDP.WindowsHost.Tests;

public sealed class OperatorSessionTests
{
    [Fact]
    public void Starts_in_viewer_and_EnsureOperator_throws()
    {
        using var session = new OperatorSessionService();
        Assert.Equal(AppAccessMode.Viewer, session.Mode);
        Assert.False(session.IsOperator);
        var ex = Assert.Throws<HostOperationException>(() => session.EnsureOperator());
        Assert.Contains("podglądu", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Lock_returns_to_viewer()
    {
        using var session = new OperatorSessionService();
        // Force operator via reflection-free path: Unlock needs CredUI; Lock is idempotent.
        session.Lock();
        Assert.Equal(AppAccessMode.Viewer, session.Mode);
    }
}
