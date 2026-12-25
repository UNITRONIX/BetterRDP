using System.Buffers.Binary;
using System.Text;
using BetterRDP.Connector;

namespace BetterRDP.Connector.Tests;

public sealed class H264BitstreamTests
{
    private static readonly byte[] Sps = Convert.FromHexString("00000001674D401E95A0280BFE5840000003004000000F03682211A8");
    private static readonly byte[] Pps = Convert.FromHexString("0000000168CE3880");
    private static readonly byte[] Idr = Convert.FromHexString("000000016588841FA06B3C4E");

    private static byte[] Concat(params byte[][] parts)
    {
        var result = new byte[parts.Sum(p => p.Length)];
        var offset = 0;
        foreach (var part in parts)
        {
            part.CopyTo(result, offset);
            offset += part.Length;
        }
        return result;
    }

    [Fact]
    public void ExtractsParameterSetsAndCodecString()
    {
        var sample = Concat(Sps, Pps, Idr);
        var (sps, pps) = H264Bitstream.ExtractParameterSets(sample);
        Assert.NotNull(sps);
        Assert.NotNull(pps);
        Assert.Equal(Sps, sps);
        Assert.Equal(Pps, pps);
        Assert.Equal("avc1.4d401e", H264Bitstream.ParseCodecString(sps!.AsSpan(4)));
        Assert.True(H264Bitstream.ContainsNalType(sample, 5));
        Assert.False(H264Bitstream.ContainsNalType(sample, 1));
    }

    [Fact]
    public void ConvertsAvccLengthPrefixedFrameToAnnexB()
    {
        var nal = Idr.AsSpan(4);
        var avcc = new byte[4 + nal.Length];
        BinaryPrimitives.WriteUInt32BigEndian(avcc, (uint)nal.Length);
        nal.CopyTo(avcc.AsSpan(4));

        var annex = H264Bitstream.NormalizeToAnnexB(avcc);
        Assert.Equal(Idr, annex);
        Assert.True(H264Bitstream.ContainsNalType(annex, 5));
    }

    [Fact]
    public void PacketizerPrependsParameterSetsToKeyframeAndBuildsHeader()
    {
        var packetizer = new H264Packetizer();
        packetizer.ObserveSequenceHeader(Concat(Sps, Pps));
        Assert.Equal("avc1.4d401e", packetizer.Codec);

        var packet = packetizer.BuildPacket(Idr, 1280, 720);
        Assert.Equal(1, packet[0]);
        Assert.Equal(1, packet[1]);
        Assert.Equal((ushort)1280, BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(2, 2)));
        Assert.Equal((ushort)720, BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(4, 2)));
        var codecLen = packet[6];
        var codec = Encoding.UTF8.GetString(packet, 7, codecLen);
        Assert.Equal("avc1.4d401e", codec);
        var chunk = packet.AsSpan(7 + codecLen).ToArray();
        Assert.Equal(Concat(Sps, Pps, Idr), chunk);
    }

    [Fact]
    public void PacketizerKeepsDeltaFlagAndDoesNotRepeatParameterSets()
    {
        var packetizer = new H264Packetizer();
        packetizer.ObserveSequenceHeader(Sps);
        var pSlice = Convert.FromHexString("00000001419A0385F1");
        var packet = packetizer.BuildPacket(pSlice, 640, 360);
        Assert.Equal(0, packet[1]);
        Assert.Equal(pSlice, packet.AsSpan(7 + packet[6]).ToArray());
    }

    [Fact]
    public void PacketizerUsesParameterSetsFromFirstKeyframe()
    {
        var packetizer = new H264Packetizer();
        var first = packetizer.BuildPacket(Concat(Sps, Pps, Idr), 640, 360);
        Assert.Equal("avc1.4d401e", packetizer.Codec);
        Assert.Equal(1, first[1]);

        var second = packetizer.BuildPacket(Idr, 640, 360);
        var chunk = second.AsSpan(7 + second[6]).ToArray();
        Assert.Equal(Concat(Sps, Pps, Idr), chunk);
    }
}
