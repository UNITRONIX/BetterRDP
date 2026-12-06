using BetterRDP.Core.Models;
using BetterRDP.WindowsHost.Engine;
using BetterRDP.WindowsHost.Rdp;
using BetterRDP.WindowsHost.Wts;

namespace BetterRDP.WindowsHost.Tests;

public sealed class LiveHostTests
{
    [Fact]
    public async Task Enumerate_returns_the_current_session()
    {
        var sessions = await new WtsSessionMonitor().GetSessionsAsync(CancellationToken.None);
        Assert.Contains(sessions, session => session.IsCurrent);
    }

    [Fact]
    public async Task Status_reads_port_and_service_without_throwing()
    {
        var status = await new WindowsRdpStatus().GetStatusAsync(CancellationToken.None);
        Assert.InRange(status.Port, 1, 65535);
        Assert.False(string.IsNullOrWhiteSpace(status.HostName));
    }

    [Fact]
    public async Task Engine_stub_is_not_installed()
    {
        var status = await new StubSessionHostEngine().GetStatusAsync(CancellationToken.None);
        Assert.Equal(EngineCapability.NotInstalled, status.Capability);
        Assert.Contains("BetterRDP", status.Message);
    }
}
