using BetterRDP.Connector;

namespace BetterRDP.Connector.Tests;

public sealed class Nv12ConverterTests
{
    private static byte[] Frame(int width, int height, byte r, byte g, byte b)
    {
        var rgba = new byte[width * height * 4];
        for (var i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = r;
            rgba[i + 1] = g;
            rgba[i + 2] = b;
            rgba[i + 3] = 255;
        }
        return rgba;
    }

    [Theory]
    [InlineData(0, 0, 0, 16, 128, 128)]
    [InlineData(255, 255, 255, 235, 128, 128)]
    [InlineData(255, 0, 0, 63, 102, 240)]
    [InlineData(0, 255, 0, 172, 42, 26)]
    [InlineData(0, 0, 255, 32, 240, 118)]
    public void ConvertsPrimaryColorsToLimitedRangeBt709(
        byte r, byte g, byte b, byte expectedY, byte expectedU, byte expectedV)
    {
        const int width = 4, height = 2;
        var rgba = Frame(width, height, r, g, b);
        var nv12 = new byte[Nv12Converter.RequiredLength(width, height)];
        Nv12Converter.ConvertRgbaToNv12(rgba, width, height, nv12);
        Assert.Equal(expectedY, nv12[0]);
        Assert.Equal(expectedU, nv12[width * height]);
        Assert.Equal(expectedV, nv12[width * height + 1]);
    }

    [Fact]
    public void RejectsOddDimensionsOrSmallBuffers()
    {
        Assert.Throws<ArgumentException>(() => Nv12Converter.RequiredLength(3, 2));
        Assert.Throws<ArgumentException>(() => Nv12Converter.ConvertRgbaToNv12(new byte[4], 4, 2, new byte[12]));
    }
}
