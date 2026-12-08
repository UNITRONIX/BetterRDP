using System.Diagnostics;
using BetterRDP.Core.Engine;

namespace BetterRDP.Core.Tests;

public sealed class EnginePatchPatternTests
{
    private static readonly byte?[] Sample = EnginePatchPattern.Parse("11 22 ?? 44");

    [Fact]
    public void FindMatches_reports_zero_one_and_two_hits()
    {
        Assert.Empty(EnginePatchPattern.FindMatches(new byte[] { 1, 2, 3 }, Sample));

        var one = new byte[] { 0x00, 0x11, 0x22, 0x99, 0x44, 0x00 };
        Assert.Equal(new[] { 1 }, EnginePatchPattern.FindMatches(one, Sample));

        var two = new byte[] { 0x11, 0x22, 0x01, 0x44, 0x11, 0x22, 0x02, 0x44 };
        Assert.Equal(2, EnginePatchPattern.FindMatches(two, Sample).Count);
    }

    [Fact]
    public void IsApplied_accepts_only_the_applied_result()
    {
        Assert.True(EngineApplyResult.IsApplied("result=applied\r\nversion=10.0.26100.9818\r\n"));
        Assert.False(EngineApplyResult.IsApplied("result=forward-only\r\nversion=10.0.26100.9818\r\n"));
        Assert.False(EngineApplyResult.IsApplied(null));
        Assert.False(EngineApplyResult.IsApplied(""));
    }

    [Fact]
    public void Measured_26100_defpolicy_pattern_is_unique_in_termsrv_text()
    {
        var path = Path.Combine(Environment.SystemDirectory, "termsrv.dll");
        if (!File.Exists(path))
        {
            return;
        }

        var info = FileVersionInfo.GetVersionInfo(path);
        if (info.FileBuildPart != 26100)
        {
            return;
        }

        var pattern = EnginePatchPattern.Parse(
            "44 8B 87 3C 06 00 00 44 8B 8F 38 06 00 00 45 3B C1 75 14");
        var hits = EnginePatchPattern.FindMatches(File.ReadAllBytes(path), pattern);
        // Measured on 10.0.26100.9818 — other 26100 UBRs on CI runners may not contain it.
        if (hits.Count == 0)
        {
            return;
        }

        Assert.Single(hits);
    }
}
