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
            termServiceRunning: true);

        Assert.Equal(EngineCapability.NotInstalled, status.Capability);
        Assert.Equal(EngineHealth.Unhealthy, status.Health);
        Assert.False(status.SessionLimitLifted);
    }

    [Fact]
    public void Evaluate_disabled_when_files_present_but_stock_termsrv()
    {
        var status = SessionHostEngine.Evaluate(
            @"%SystemRoot%\System32\termsrv.dll",
            linkedEngineDllExists: false,
            engineFilesOnDisk: true,
            termsrvVersion: "10.0.22621.1",
            iniPath: @"C:\Program Files\BetterRDP\Engine\BetterRDP.SessionEngine.ini",
            iniText: "[10.0.22621.1]\r\nSingleUserPatch.x64=1\r\n",
            termServiceRunning: true);

        Assert.Equal(EngineCapability.Disabled, status.Capability);
        Assert.Equal(EngineHealth.Healthy, status.Health);
        Assert.False(status.SessionLimitLifted);
        Assert.Contains("Windows Update", status.Message);
        Assert.Contains("Limit sesji: Windows (1)", status.HealthDetail);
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
        Assert.Contains("Build nieobsługiwany", status.Message);
    }

    [Fact]
    public void Evaluate_ready_healthy_when_enabled_and_supported()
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
        Assert.Equal(EngineHealth.Healthy, status.Health);
        Assert.True(status.SessionLimitLifted);
        Assert.Contains("Limit sesji: wyłączony", status.HealthDetail);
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
    public void IsOurServiceDll_matches_file_name_only()
    {
        Assert.True(EngineLayout.IsOurServiceDll(@"D:\x\BetterRDP.SessionEngine.dll"));
        Assert.False(EngineLayout.IsOurServiceDll(@"%SystemRoot%\System32\termsrv.dll"));
    }
}
