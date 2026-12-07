using BetterRDP.Core.Engine;
using BetterRDP.Core.Models;

namespace BetterRDP.Core.Tests;

public sealed class EngineWatchDiffTests
{
    [Fact]
    public void BecameError_false_on_baseline()
    {
        var current = new EngineStatus(EngineCapability.NotInstalled, "brak", Health: EngineHealth.Unhealthy);
        Assert.False(EngineWatchDiff.BecameError(null, current));
    }

    [Fact]
    public void BecameError_true_when_health_becomes_unhealthy()
    {
        var previous = new EngineStatus(EngineCapability.Ready, "ok", Health: EngineHealth.Healthy);
        var current = new EngineStatus(EngineCapability.Ready, "zły", Health: EngineHealth.Unhealthy, HealthDetail: "TermService: zatrzymany");
        Assert.True(EngineWatchDiff.BecameError(previous, current));
    }

    [Fact]
    public void BecameError_true_when_healthy_becomes_degraded()
    {
        var previous = new EngineStatus(EngineCapability.Ready, "ok", Health: EngineHealth.Healthy);
        var current = new EngineStatus(EngineCapability.Ready, "ostrzeżenie", Health: EngineHealth.Degraded);
        Assert.True(EngineWatchDiff.BecameError(previous, current));
    }

    [Fact]
    public void BecameError_false_while_still_unhealthy()
    {
        var previous = new EngineStatus(EngineCapability.NotInstalled, "a", Health: EngineHealth.Unhealthy);
        var current = new EngineStatus(EngineCapability.NotInstalled, "b", Health: EngineHealth.Unhealthy);
        Assert.False(EngineWatchDiff.BecameError(previous, current));
    }
}
