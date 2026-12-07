using BetterRDP.Core.Models;
using BetterRDP.Core.Sessions;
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
    public async Task Visible_board_includes_current_named_session()
    {
        var sessions = await new WtsSessionMonitor().GetSessionsAsync(CancellationToken.None);
        var visible = SessionBoard.Visible(sessions);
        Assert.Contains(visible, session => session.IsCurrent);
        Assert.All(visible, session =>
            Assert.False(
                string.IsNullOrWhiteSpace(session.UserName)
                && session.State is SessionConnectState.Disconnected or SessionConnectState.Down or SessionConnectState.Init));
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
            EngineCapability.Conflicted,
            EngineCapability.Unsupported,
            EngineCapability.Ready,
            EngineCapability.Unknown
        });
        Assert.False(string.IsNullOrWhiteSpace(status.Message));
    }

    [Fact]
    public async Task Engine_session_limit_matches_linked_wrapper_capability()
    {
        var status = await new SessionHostEngine().GetStatusAsync(CancellationToken.None);
        var expectLifted = status.Capability is EngineCapability.Ready or EngineCapability.Unsupported;
        Assert.Equal(expectLifted, status.SessionLimitLifted);
        Assert.False(string.IsNullOrWhiteSpace(status.HealthDetail));
    }

    [Fact]
    public void Collision_scan_returns_a_report_without_throwing()
    {
        var report = TermsrvCollisionScanner.Scan();
        Assert.NotNull(report);
        if (report.HasBlocking)
        {
            Assert.Contains(report.Findings, f => f.Severity == EngineCollisionSeverity.Blocking);
        }
    }

    [Fact]
    public void Termsrv_file_version_is_readable_on_windows()
    {
        var version = TermServiceDllConfig.ReadTermsrvFileVersion();
        Assert.False(string.IsNullOrWhiteSpace(version));
        Assert.Contains('.', version);
    }
}
