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
    public async Task Diagnose_returns_summary_for_current_listener_port()
    {
        var diagnostic = await new WindowsRdpHostControl().DiagnoseAsync(CancellationToken.None);
        Assert.InRange(diagnostic.Port, 1, 65535);
        Assert.False(string.IsNullOrWhiteSpace(diagnostic.Summary));
        Assert.Contains(diagnostic.Port.ToString(), diagnostic.Summary);
    }

    [Fact]
    public async Task Engine_status_returns_a_known_capability()
    {
        var status = await new SessionHostEngine().GetStatusAsync(CancellationToken.None);
        Assert.Contains(status.Capability, new[]
        {
            EngineCapability.NotInstalled,
            EngineCapability.Disabled,
            EngineCapability.Unsupported,
            EngineCapability.Ready,
            EngineCapability.Unknown
        });
        Assert.False(string.IsNullOrWhiteSpace(status.Message));
    }
}
