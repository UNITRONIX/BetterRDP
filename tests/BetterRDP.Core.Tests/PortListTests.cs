using BetterRDP.Core.Sessions;

namespace BetterRDP.Core.Tests;

public sealed class PortListTests
{
    [Theory]
    [InlineData("3389", 3389, true)]
    [InlineData("3389,3390", 3390, true)]
    [InlineData("3380-3390", 3389, true)]
    [InlineData("3390-3380", 3385, true)]
    [InlineData("*", 3389, false)]
    [InlineData("", 3389, false)]
    public void Contains_parses_singles_and_ranges(string ports, int port, bool expected)
        => Assert.Equal(expected, PortList.Contains(ports, port));
}
