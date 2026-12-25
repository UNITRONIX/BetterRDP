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
        Assert.Contains("restored the original ServiceDll", status.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Windows state: restored", status.HealthDetail);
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
            termServiceRunning: true,
            patchesApplied: true);

        Assert.Equal(EngineCapability.Ready, status.Capability);
        Assert.True(status.SessionLimitLifted);
        Assert.False(status.WindowsStateRestored);
        Assert.Contains("Windows state: modified", status.HealthDetail);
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
        Assert.False(status.SessionLimitLifted);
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
            termServiceRunning: false,
            patchesApplied: true);

        Assert.Equal(EngineCapability.Ready, status.Capability);
        Assert.Equal(EngineHealth.Degraded, status.Health);
        Assert.Contains("TermService: stopped", status.HealthDetail);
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
        Assert.Contains("collision", status.Message, StringComparison.OrdinalIgnoreCase);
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
        Assert.Contains("leftover", status.Message, StringComparison.OrdinalIgnoreCase);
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
            collision: collision,
            patchesApplied: true);

        Assert.Equal(EngineCapability.Ready, status.Capability);
        Assert.Equal(EngineHealth.Degraded, status.Health);
        Assert.Contains("leftover", status.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Evaluate_not_installed_when_linked_dll_missing()
    {
        var status = SessionHostEngine.Evaluate(
            @"C:\Program Files\BetterRDP\Engine\BetterRDP.SessionEngine.dll",
            linkedEngineDllExists: false,
            engineFilesOnDisk: false,
            termsrvVersion: "10.0.22621.1",
            iniPath: null,
            iniText: null,
            termServiceRunning: true);

        Assert.Equal(EngineCapability.NotInstalled, status.Capability);
        Assert.Equal(EngineHealth.Unhealthy, status.Health);
        Assert.False(status.SessionLimitLifted);
        Assert.Contains("file does not exist", status.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Evaluate_unsupported_when_ini_missing_beside_dll()
    {
        var status = SessionHostEngine.Evaluate(
            @"C:\Program Files\BetterRDP\Engine\BetterRDP.SessionEngine.dll",
            linkedEngineDllExists: true,
            engineFilesOnDisk: true,
            termsrvVersion: "10.0.22621.1",
            iniPath: null,
            iniText: null,
            termServiceRunning: true);

        Assert.Equal(EngineCapability.Unsupported, status.Capability);
        Assert.False(status.SessionLimitLifted);
        Assert.Contains("INI", status.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Evaluate_unsupported_when_termsrv_version_unknown()
    {
        var status = SessionHostEngine.Evaluate(
            @"C:\Program Files\BetterRDP\Engine\BetterRDP.SessionEngine.dll",
            linkedEngineDllExists: true,
            engineFilesOnDisk: true,
            termsrvVersion: null,
            iniPath: @"C:\Program Files\BetterRDP\Engine\BetterRDP.SessionEngine.ini",
            iniText: "[10.0.22621.1]\r\nSingleUserPatch.x64=1\r\n",
            termServiceRunning: true);

        Assert.Equal(EngineCapability.Unsupported, status.Capability);
        Assert.False(status.SessionLimitLifted);
        Assert.Contains("termsrv", status.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Evaluate_conflicted_for_foreign_wrapper_without_prebuilt_report()
    {
        var status = SessionHostEngine.Evaluate(
            @"C:\Program Files\RDP Wrapper\rdpwrap.dll",
            linkedEngineDllExists: false,
            engineFilesOnDisk: false,
            termsrvVersion: "10.0.22621.1",
            iniPath: null,
            iniText: null,
            termServiceRunning: true);

        Assert.Equal(EngineCapability.Conflicted, status.Capability);
        Assert.False(status.SessionLimitLifted);
        Assert.True(status.Collision!.HasBlocking);
    }

    [Theory]
    [InlineData(EngineCapability.Ready, true)]
    [InlineData(EngineCapability.Unsupported, false)]
    [InlineData(EngineCapability.NotInstalled, false)]
    [InlineData(EngineCapability.Disabled, false)]
    [InlineData(EngineCapability.Conflicted, false)]
    public void Evaluate_session_limit_lifted_only_when_wrapper_linked(EngineCapability capability, bool expectedLifted)
    {
        var status = capability switch
        {
            EngineCapability.Ready => SessionHostEngine.Evaluate(
                @"C:\Program Files\BetterRDP\Engine\BetterRDP.SessionEngine.dll",
                linkedEngineDllExists: true,
                engineFilesOnDisk: true,
                termsrvVersion: "10.0.22621.1",
                iniPath: @"C:\x\BetterRDP.SessionEngine.ini",
                iniText: "[10.0.22621.1]\r\nSingleUserPatch.x64=1\r\n",
                termServiceRunning: true,
                patchesApplied: true),
            EngineCapability.Unsupported => SessionHostEngine.Evaluate(
                @"C:\Program Files\BetterRDP\Engine\BetterRDP.SessionEngine.dll",
                linkedEngineDllExists: true,
                engineFilesOnDisk: true,
                termsrvVersion: "10.0.99999.1",
                iniPath: @"C:\x\BetterRDP.SessionEngine.ini",
                iniText: "[10.0.22621.1]\r\nSingleUserPatch.x64=1\r\n",
                termServiceRunning: true),
            EngineCapability.NotInstalled => SessionHostEngine.Evaluate(
                @"%SystemRoot%\System32\termsrv.dll",
                linkedEngineDllExists: false,
                engineFilesOnDisk: false,
                termsrvVersion: "10.0.22621.1",
                iniPath: null,
                iniText: null,
                termServiceRunning: true),
            EngineCapability.Disabled => SessionHostEngine.Evaluate(
                @"%SystemRoot%\System32\termsrv.dll",
                linkedEngineDllExists: false,
                engineFilesOnDisk: true,
                termsrvVersion: "10.0.22621.1",
                iniPath: @"C:\x\BetterRDP.SessionEngine.ini",
                iniText: "[10.0.22621.1]\r\nSingleUserPatch.x64=1\r\n",
                termServiceRunning: true),
            EngineCapability.Conflicted => SessionHostEngine.Evaluate(
                @"C:\Program Files\RDP Wrapper\rdpwrap.dll",
                linkedEngineDllExists: false,
                engineFilesOnDisk: false,
                termsrvVersion: "10.0.22621.1",
                iniPath: null,
                iniText: null,
                termServiceRunning: true,
                collision: new EngineCollisionReport(
                [
                    new EngineCollisionFinding("foreign-servicedll", "obcy", EngineCollisionSeverity.Blocking)
                ])),
            _ => throw new ArgumentOutOfRangeException(nameof(capability))
        };

        Assert.Equal(capability, status.Capability);
        Assert.Equal(expectedLifted, status.SessionLimitLifted);
    }

    [Fact]
    public void EngineFilesPresent_requires_dll_and_ini()
    {
        var dir = Path.Combine(Path.GetTempPath(), "BetterRDP-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Assert.False(SessionHostEngine.EngineFilesPresent(dir));
            File.WriteAllText(Path.Combine(dir, EngineLayout.DllFileName), "x");
            Assert.False(SessionHostEngine.EngineFilesPresent(dir));
            File.WriteAllText(Path.Combine(dir, EngineLayout.IniFileName), "[Main]\r\n");
            Assert.True(SessionHostEngine.EngineFilesPresent(dir));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void PathsEqual_matches_same_directory_with_case_and_trailing_separator()
    {
        var dir = Path.Combine(Path.GetTempPath(), "BetterRDP-paths-" + Guid.NewGuid().ToString("N"));
        Assert.True(SessionHostEngine.PathsEqual(dir, dir + Path.DirectorySeparatorChar));
        Assert.True(SessionHostEngine.PathsEqual(dir, dir.ToUpperInvariant()));
        Assert.False(SessionHostEngine.PathsEqual(dir, dir + Path.DirectorySeparatorChar + "Other"));
    }

    [Fact]
    public void ReadApplyReport_prefers_primary_then_fallback_and_newer_file()
    {
        var dir = Path.Combine(Path.GetTempPath(), "BetterRDP-apply-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var primary = Path.Combine(dir, "primary.apply");
            var fallback = Path.Combine(dir, "fallback.apply");
            Assert.Equal((false, (string?)null), SessionHostEngine.ReadApplyReport(primary, fallback));

            File.WriteAllText(fallback, "result=applied\r\nversion=10.0.26100.8115\r\nsource=Patch.DefPolicy.26100.8115\r\n");
            File.SetLastWriteTimeUtc(fallback, new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc));
            var report = SessionHostEngine.ReadApplyReport(primary, fallback);
            Assert.True(report.Applied);
            Assert.Null(report.Reason);

            File.WriteAllText(primary, "result=forward-only\r\nversion=10.0.26100.8115\r\nreason=no-verified-patch\r\n");
            File.SetLastWriteTimeUtc(primary, new DateTime(2026, 1, 1, 9, 0, 0, DateTimeKind.Utc));
            report = SessionHostEngine.ReadApplyReport(primary, fallback);
            Assert.True(report.Applied);

            File.WriteAllText(primary, "result=forward-only\r\nversion=10.0.26100.8115\r\nreason=no-verified-patch\r\n");
            File.SetLastWriteTimeUtc(primary, new DateTime(2026, 1, 1, 11, 0, 0, DateTimeKind.Utc));
            report = SessionHostEngine.ReadApplyReport(primary, fallback);
            Assert.False(report.Applied);
            Assert.Equal("no-verified-patch", report.Reason);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Evaluate_includes_apply_failure_reason_in_health_detail()
    {
        var status = SessionHostEngine.Evaluate(
            @"C:\Program Files\BetterRDP\Engine\BetterRDP.SessionEngine.dll",
            linkedEngineDllExists: true,
            engineFilesOnDisk: true,
            termsrvVersion: "10.0.26100.8115",
            iniPath: @"C:\Program Files\BetterRDP\Engine\BetterRDP.SessionEngine.ini",
            iniText: "[Patch.DefPolicy.26100]\r\nMinFileVersion=10.0.26100.0\r\nMaxFileVersion=10.0.26100.65535\r\nDefPolicyPatch.x64=1\r\n",
            termServiceRunning: true,
            patchesApplied: false,
            applyFailureReason: "no-verified-patch");

        Assert.Equal(EngineCapability.Unsupported, status.Capability);
        Assert.Contains("no-verified-patch", status.HealthDetail);
        Assert.False(status.SessionLimitLifted);
    }
}
