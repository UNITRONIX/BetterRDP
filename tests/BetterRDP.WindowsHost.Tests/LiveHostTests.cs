using BetterRDP.Core;
using BetterRDP.Core.Models;
using BetterRDP.Core.Sessions;
using BetterRDP.WindowsHost.Engine;
using BetterRDP.WindowsHost.Rdp;
using BetterRDP.WindowsHost.Users;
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
            Assert.True(
                !string.IsNullOrWhiteSpace(session.UserName)
                || (session.Protocol == SessionProtocol.Rdp
                    && session.State is SessionConnectState.Connected
                        or SessionConnectState.ConnectQuery
                        or SessionConnectState.Init)));
        Assert.DoesNotContain(visible, session => session.State == SessionConnectState.Disconnected);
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
        var expectLifted = status.Capability == EngineCapability.Ready;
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

    [Fact]
    public async Task User_directory_reads_the_rdp_group_with_local_status()
    {
        var directory = new RemoteDesktopUsersDirectory();
        var group = await directory.GetGroupNameAsync(CancellationToken.None);
        Assert.False(string.IsNullOrWhiteSpace(group));

        var members = await directory.GetMembersAsync(CancellationToken.None);
        foreach (var member in members)
        {
            Assert.False(string.IsNullOrWhiteSpace(member.AccountName));
            Assert.False(string.IsNullOrWhiteSpace(member.StatusHint));
            Assert.Equal(member.HasWarnings, member.WarningText.Length > 0);
        }
    }

    [Fact]
    public async Task User_directory_lookup_rejects_a_missing_account()
    {
        var directory = new RemoteDesktopUsersDirectory();
        var lookup = await directory.LookupAccountAsync(
            $"better-rdp-missing-{Guid.NewGuid():N}",
            CancellationToken.None);

        Assert.Equal(RdpAccountLookup.NotFound, lookup);
    }

    [Fact]
    public async Task Setting_a_password_on_a_domain_account_is_rejected_without_echoing_it()
    {
        var directory = new RemoteDesktopUsersDirectory();
        var failure = await Assert.ThrowsAsync<HostOperationException>(
            () => directory.SetLocalPasswordAsync(@"CONTOSO\anna", "topsecret1!", CancellationToken.None));

        Assert.Contains("local account", failure.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("topsecret1!", failure.Message, StringComparison.Ordinal);
    }
}
