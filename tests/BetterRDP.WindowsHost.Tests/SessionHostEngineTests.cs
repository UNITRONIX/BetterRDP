using BetterRDP.Core.Models;
using BetterRDP.WindowsHost.Engine;

namespace BetterRDP.WindowsHost.Tests;

public sealed class SessionHostEngineTests
{
    [Fact]
    public void Evaluate_not_installed_when_no_files_and_stock_termsrv()
    {
        var status = SessionHostEngine.Evaluate(
            @"%SystemRoot%\System32\termsrv.dll",
            linkedEngineDllExists: false,
            engineFilesOnDisk: false,
            termsrvVersion: "10.0.22621.1",
            iniPath: null,
            iniText: null,
            termServiceRunning: true,
            windowsStateRestored: true);

        Assert.Equal(EngineCapability.NotInstalled, status.Capability);
        Assert.Equal(EngineHealth.Unhealthy, status.Health);
        Assert.False(status.SessionLimitLifted);
        Assert.True(status.WindowsStateRestored);
    }

    [Fact]
    public void Evaluate_disabled_marks_windows_restored()
    {
        var status = SessionHostEngine.Evaluate(
            @"%SystemRoot%\System32\termsrv.dll",
            linkedEngineDllExists: false,
            engineFilesOnDisk: true,
            termsrvVersion: "10.0.22621.1",
            iniPath: @"C:\Program Files\BetterRDP\Engine\BetterRDP.SessionEngine.ini",
            iniText: "[10.0.22621.1]\r\nSingleUserPatch.x64=1\r\n",
            termServiceRunning: true,
            windowsStateRestored: true);

        Assert.Equal(EngineCapability.Disabled, status.Capability);
        Assert.Equal(EngineHealth.Healthy, status.Health);
        Assert.False(status.SessionLimitLifted);
        Assert.True(status.WindowsStateRestored);
        Assert.Contains("przywrócono oryginalny ServiceDll", status.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Stan Windows: przywrócony", status.HealthDetail);
    }

    [Fact]
    public void Evaluate_ready_is_not_windows_restored()
    {
        var status = SessionHostEngine.Evaluate(
            @"C:\Program Files\BetterRDP\Engine\BetterRDP.SessionEngine.dll",
            linkedEngineDllExists: true,
            engineFilesOnDisk: true,
            termsrvVersion: "10.0.22621.1",
            iniPath: @"C:\Program Files\BetterRDP\Engine\BetterRDP.SessionEngine.ini",
            iniText: "[10.0.22621.1]\r\nSingleUserPatch.x64=1\r\n",
            termServiceRunning: true);

        Assert.Equal(EngineCapability.Ready, status.Capability);
        Assert.True(status.SessionLimitLifted);
        Assert.False(status.WindowsStateRestored);
        Assert.Contains("Stan Windows: zmodyfikowany", status.HealthDetail);
    }

    [Fact]
    public void Evaluate_unsupported_when_ini_missing_build()
    {
        var status = SessionHostEngine.Evaluate(
            @"C:\Program Files\BetterRDP\Engine\BetterRDP.SessionEngine.dll",
            linkedEngineDllExists: true,
            engineFilesOnDisk: true,
            termsrvVersion: "10.0.26100.1",
            iniPath: @"C:\Program Files\BetterRDP\Engine\BetterRDP.SessionEngine.ini",
            iniText: "[10.0.22621.1]\r\nSingleUserPatch.x64=1\r\n",
            termServiceRunning: true);

        Assert.Equal(EngineCapability.Unsupported, status.Capability);
        Assert.Equal(EngineHealth.Degraded, status.Health);
        Assert.True(status.SessionLimitLifted);
        Assert.False(status.WindowsStateRestored);
    }

    [Fact]
    public void Evaluate_ready_degraded_when_termservice_stopped()
    {
        var status = SessionHostEngine.Evaluate(
            @"C:\Program Files\BetterRDP\Engine\BetterRDP.SessionEngine.dll",
            linkedEngineDllExists: true,
            engineFilesOnDisk: true,
            termsrvVersion: "10.0.22621.1",
            iniPath: @"C:\Program Files\BetterRDP\Engine\BetterRDP.SessionEngine.ini",
            iniText: "[10.0.22621.1]\r\nSingleUserPatch.x64=1\r\n",
            termServiceRunning: false);

        Assert.Equal(EngineCapability.Ready, status.Capability);
        Assert.Equal(EngineHealth.Degraded, status.Health);
        Assert.Contains("TermService: zatrzymany", status.HealthDetail);
    }

    [Fact]
    public void MatchesSnapshot_compares_expanded_paths()
    {
        var snapshot = new WindowsHostStateSnapshot
        {
            ServiceDll = @"%SystemRoot%\System32\termsrv.dll",
            ServiceDllKind = "ExpandString"
        };
        Assert.True(TermServiceDllConfig.MatchesSnapshot(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "termsrv.dll"),
            snapshot));
        Assert.False(TermServiceDllConfig.MatchesSnapshot(
            @"C:\Program Files\BetterRDP\Engine\BetterRDP.SessionEngine.dll",
            snapshot));
    }

    [Fact]
    public void WindowsHostStateStore_round_trips_snapshot()
    {
        var path = Path.Combine(Path.GetTempPath(), "BetterRDP-tests", Guid.NewGuid().ToString("N"), "windows-state.json");
        try
        {
            var store = new WindowsHostStateStore(path);
            var snapshot = new WindowsHostStateSnapshot
            {
                CapturedUtc = DateTimeOffset.Parse("2026-01-02T03:04:05Z"),
                ServiceDll = @"%SystemRoot%\System32\termsrv.dll",
                ServiceDllKind = "ExpandString"
            };
            store.Save(snapshot);
            var loaded = store.TryLoad();
            Assert.NotNull(loaded);
            Assert.Equal(snapshot.ServiceDll, loaded!.ServiceDll);
            Assert.Equal("ExpandString", loaded.ServiceDllKind);
        }
        finally
        {
            var dir = Path.GetDirectoryName(path);
            if (dir is not null && Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void IsOurServiceDll_matches_file_name_only()
    {
        Assert.True(EngineLayout.IsOurServiceDll(@"D:\x\BetterRDP.SessionEngine.dll"));
        Assert.False(EngineLayout.IsOurServiceDll(@"%SystemRoot%\System32\termsrv.dll"));
    }

    [Fact]
    public void Evaluate_conflicted_when_blocking_collision()
    {
        var collision = new EngineCollisionReport(
        [
            new EngineCollisionFinding(
                "foreign-servicedll",
                @"Obcy ServiceDll (RDP Wrapper): C:\Program Files\RDP Wrapper\rdpwrap.dll",
                EngineCollisionSeverity.Blocking)
        ]);

        var status = SessionHostEngine.Evaluate(
            @"C:\Program Files\RDP Wrapper\rdpwrap.dll",
            linkedEngineDllExists: false,
            engineFilesOnDisk: false,
            termsrvVersion: "10.0.22621.1",
            iniPath: null,
            iniText: null,
            termServiceRunning: true,
            windowsStateRestored: false,
            collision: collision);

        Assert.Equal(EngineCapability.Conflicted, status.Capability);
        Assert.Equal(EngineHealth.Unhealthy, status.Health);
        Assert.False(status.SessionLimitLifted);
        Assert.True(status.Collision!.HasBlocking);
        Assert.Contains("kolizj", status.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Evaluate_not_installed_degraded_on_leftover_warning()
    {
        var collision = new EngineCollisionReport(
        [
            new EngineCollisionFinding(
                "leftover-rdpwrap",
                @"Pozostałości RDP Wrapper: C:\Program Files\RDP Wrapper\rdpwrap.ini",
                EngineCollisionSeverity.Warning)
        ]);

        var status = SessionHostEngine.Evaluate(
            @"%SystemRoot%\System32\termsrv.dll",
            linkedEngineDllExists: false,
            engineFilesOnDisk: false,
            termsrvVersion: "10.0.22621.1",
            iniPath: null,
            iniText: null,
            termServiceRunning: true,
            windowsStateRestored: true,
            collision: collision);

        Assert.Equal(EngineCapability.NotInstalled, status.Capability);
        Assert.Equal(EngineHealth.Degraded, status.Health);
        Assert.True(status.Collision!.HasWarningOnly);
        Assert.Contains("pozostałości", status.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Evaluate_ready_degraded_when_leftover_warning()
    {
        var collision = new EngineCollisionReport(
        [
            new EngineCollisionFinding(
                "leftover-rdpwrap",
                @"Pozostałości RDP Wrapper: C:\Program Files\RDP Wrapper\rdpwrap.dll",
                EngineCollisionSeverity.Warning)
        ]);

        var status = SessionHostEngine.Evaluate(
            @"C:\Program Files\BetterRDP\Engine\BetterRDP.SessionEngine.dll",
            linkedEngineDllExists: true,
            engineFilesOnDisk: true,
            termsrvVersion: "10.0.22621.1",
            iniPath: @"C:\Program Files\BetterRDP\Engine\BetterRDP.SessionEngine.ini",
            iniText: "[10.0.22621.1]\r\nSingleUserPatch.x64=1\r\n",
            termServiceRunning: true,
            collision: collision);

        Assert.Equal(EngineCapability.Ready, status.Capability);
        Assert.Equal(EngineHealth.Degraded, status.Health);
        Assert.Contains("pozostałości", status.Message, StringComparison.OrdinalIgnoreCase);
    }
}
