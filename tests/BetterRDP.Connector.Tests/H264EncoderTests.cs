using BetterRDP.Connector;

namespace BetterRDP.Connector.Tests;

public sealed class H264EncoderTests
{
    private static byte[] MakeFrame(int width, int height, int shift)
    {
        var nv12 = new byte[width * height * 3 / 2];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var value = 16 + ((x + shift) % Math.Max(1, width / 2)) * 200 / Math.Max(1, width / 2);
                nv12[y * width + x] = (byte)Math.Clamp(value, 16, 235);
            }
        }
        for (var i = width * height; i < nv12.Length; i++)
            nv12[i] = 128;
        return nv12;
    }

    [Fact]
    public void SoftwareEncoderProducesAnnexBKeyframeWithParameterSets()
    {
        if (!OperatingSystem.IsWindows()) return;
        if (Environment.GetEnvironmentVariable("BETTERRDP_TEST_MF") != "1") return;

        const int width = 320, height = 240;
        using var encoder = H264Encoder.Create(width, height, fps: 30, allowHardware: false);
        Assert.False(encoder.IsHardware);

        var packetizer = new H264Packetizer();
        var first = encoder.Encode(MakeFrame(width, height, 0));
        Assert.NotEmpty(first);
        var packetizerSeesKey = false;
        foreach (var sample in first)
        {
            packetizer.ObserveSequenceHeader(encoder.SequenceHeader);
            var packet = packetizer.BuildPacket(sample, width, height);
            Assert.Equal(1, packet[0]);
            packetizerSeesKey |= packet[1] == 1;
        }
        Assert.True(packetizerSeesKey);
        Assert.StartsWith("avc1.", packetizer.Codec);

        var second = encoder.Encode(MakeFrame(width, height, 40));
        Assert.NotEmpty(second);
    }

    [Fact]
    public void EncoderPrefersHardwareWhenAvailable()
    {
        if (!OperatingSystem.IsWindows()) return;
        if (Environment.GetEnvironmentVariable("BETTERRDP_TEST_MF") != "1") return;

        using var encoder = H264Encoder.Create(640, 360, fps: 30, allowHardware: true);
        var output = encoder.Encode(MakeFrame(640, 360, 0));
        Assert.NotEmpty(output);
    }
}
