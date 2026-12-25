using BetterRDP.Core.Engine;
using BetterRDP.Core.Models;

namespace BetterRDP.Core.Tests;

public sealed class EngineUpdateEvaluatorTests
{
    [Theory]
    [InlineData("1.0.0", "1.0.1", EngineUpdateState.UpdateAvailable)]
    [InlineData("1.0.0", "1.0.0", EngineUpdateState.UpToDate)]
    [InlineData("1.0.1", "1.0.0", EngineUpdateState.UpToDate)]
    [InlineData("1.0", "1.0.0", EngineUpdateState.UpToDate)]
    [InlineData("1.0.0", "1.0.0.1", EngineUpdateState.UpdateAvailable)]
    [InlineData("v1.2.3", "1.2.4", EngineUpdateState.UpdateAvailable)]
    [InlineData("1.0.0", null, EngineUpdateState.Unknown)]
    [InlineData(null, "1.0.0", EngineUpdateState.Unknown)]
    [InlineData("not-a-version", "1.0.0", EngineUpdateState.Unknown)]
    public void Evaluate_compares_versions(string? installed, string? payload, EngineUpdateState expected)
    {
        var filesOnDisk = installed is not null;
        Assert.Equal(expected, EngineUpdateEvaluator.Evaluate(installed, payload, filesOnDisk));
    }

    [Fact]
    public void Evaluate_unknown_without_installed_files()
    {
        Assert.Equal(
            EngineUpdateState.Unknown,
            EngineUpdateEvaluator.Evaluate("1.0.0", "2.0.0", filesOnDisk: false));
    }

    [Fact]
    public void BecameUpdateAvailable_only_on_transition()
    {
        var previous = new EngineStatus(EngineCapability.Ready, "ok", UpdateState: EngineUpdateState.UpToDate);
        var current = previous with { UpdateState = EngineUpdateState.UpdateAvailable };

        Assert.True(EngineWatchDiff.BecameUpdateAvailable(previous, current));
        Assert.False(EngineWatchDiff.BecameUpdateAvailable(current, current));
        Assert.False(EngineWatchDiff.BecameUpdateAvailable(null, current));
    }
}
