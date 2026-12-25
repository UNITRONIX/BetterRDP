using BetterRDP.Connector;

namespace BetterRDP.Connector.Tests;

public sealed class IronRdpBridgeTests
{
    [Theory]
    [InlineData(0, 1280)]
    [InlineData(641, 642)]
    [InlineData(3840, 3840)]
    [InlineData(99999, 3840)]
    public void NormalizesEvenDesktopDimensions(int input, int expected)
    {
        Assert.Equal(expected, IronRdpBridge.NormalizeDimension(input, 640, 3840, 1280));
    }

    [Fact]
    public void NormalizesHeightMinimumAndOdd()
    {
        Assert.Equal(482, IronRdpBridge.NormalizeDimension(481, 480, 2160, 720));
        Assert.Equal(480, IronRdpBridge.NormalizeDimension(1, 480, 2160, 720));
    }
}
