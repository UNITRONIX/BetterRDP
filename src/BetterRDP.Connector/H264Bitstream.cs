using System.Buffers.Binary;
using System.Text;

namespace BetterRDP.Connector;

public static class H264Bitstream
{
    public static byte[] NormalizeToAnnexB(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0) return Array.Empty<byte>();
        if (data.Length >= 4 && data[0] == 0 && data[1] == 0 && data[2] == 0 && data[3] == 1)
            return data.ToArray();

        var converted = TryConvertAvccToAnnexB(data);
        if (converted is not null) return converted;
        return data.ToArray();
    }

    public static bool StartsWithStartCode(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 4 && data[0] == 0 && data[1] == 0 && data[2] == 0 && data[3] == 1)
            return true;
        return data.Length >= 3 && data[0] == 0 && data[1] == 0 && data[2] == 1;
    }

    public static bool ContainsNalType(ReadOnlySpan<byte> annexB, int nalType)
    {
        foreach (var unit in EnumerateNalUnits(annexB))
        {
            if (unit.NalType == nalType) return true;
        }
        return false;
    }

    public static List<NalUnit> EnumerateNalUnits(ReadOnlySpan<byte> annexB)
    {
        var units = new List<NalUnit>();
        var position = 0;
        while (true)
        {
            var found = FindStartCode(annexB, position);
            if (found < 0) break;
            var codeStart = found;
            var nalStart = SkipStartCode(annexB, found);
            var next = FindStartCode(annexB, nalStart);
            var nalEnd = next >= 0 ? next : annexB.Length;
            var rawLength = nalEnd - nalStart;
            if (rawLength > 0)
            {
                var nal = annexB.Slice(nalStart, rawLength).ToArray();
                units.Add(new NalUnit(nal[0] & 0x1F, codeStart, nalStart, rawLength, nal));
            }
            position = nalEnd > position ? nalEnd : nalStart;
            if (next < 0) break;
        }
        return units;
    }

    public static (byte[]? Sps, byte[]? Pps) ExtractParameterSets(ReadOnlySpan<byte> annexB)
    {
        byte[]? sps = null;
        byte[]? pps = null;
        foreach (var unit in EnumerateNalUnits(annexB))
        {
            if (unit.NalType == 7 && sps is null)
                sps = PrependStartCode(unit.RawNal);
            else if (unit.NalType == 8 && pps is null)
                pps = PrependStartCode(unit.RawNal);
            if (sps is not null && pps is not null) break;
        }
        return (sps, pps);
    }

    public static string? ParseCodecString(ReadOnlySpan<byte> spsNal)
    {
        if (spsNal.Length < 4) return null;
        return $"avc1.{spsNal[1]:x2}{spsNal[2]:x2}{spsNal[3]:x2}";
    }

    public static byte[] PrependStartCode(ReadOnlySpan<byte> nal)
    {
        var result = new byte[4 + nal.Length];
        result[3] = 1;
        nal.CopyTo(result.AsSpan(4));
        return result;
    }

    private static byte[]? TryConvertAvccToAnnexB(ReadOnlySpan<byte> data)
    {
        using var stream = new MemoryStream(data.Length + 32);
        var offset = 0;
        var count = 0;
        while (offset + 4 <= data.Length)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(offset, 4));
            if (length == 0 || length > int.MaxValue || offset + 4L + length > data.Length)
                return null;
            stream.WriteByte(0);
            stream.WriteByte(0);
            stream.WriteByte(0);
            stream.WriteByte(1);
            stream.Write(data.Slice(offset + 4, (int)length));
            offset += 4 + (int)length;
            count++;
        }
        if (offset != data.Length || count == 0)
            return null;
        return stream.ToArray();
    }

    private static int FindStartCode(ReadOnlySpan<byte> data, int start)
    {
        for (var i = Math.Max(0, start); i + 2 < data.Length; i++)
        {
            if (data[i] == 0 && data[i + 1] == 0 && data[i + 2] == 1)
                return (i > 0 && data[i - 1] == 0) ? i - 1 : i;
        }
        return -1;
    }

    private static int SkipStartCode(ReadOnlySpan<byte> data, int codeStart)
    {
        if (codeStart + 3 < data.Length && data[codeStart] == 0 && data[codeStart + 1] == 0 && data[codeStart + 2] == 0 && data[codeStart + 3] == 1)
            return codeStart + 4;
        return codeStart + 3;
    }

    public readonly record struct NalUnit(int NalType, int StartCodeOffset, int NalOffset, int RawLength, byte[] RawNal);
}

public sealed class H264Packetizer
{
    private byte[] _sps = Array.Empty<byte>();
    private byte[] _pps = Array.Empty<byte>();
    private string _codec = string.Empty;

    public string Codec => _codec;
    public byte[] Sps => _sps;
    public byte[] Pps => _pps;

    public void ObserveSequenceHeader(byte[]? sequenceHeader)
    {
        if (sequenceHeader is null || sequenceHeader.Length == 0) return;
        var annexB = H264Bitstream.NormalizeToAnnexB(sequenceHeader);
        UpdateParameterSets(annexB);
    }

    public byte[] BuildPacket(byte[] sample, int width, int height)
    {
        var annexB = H264Bitstream.NormalizeToAnnexB(sample);
        UpdateParameterSets(annexB);

        var hasSps = H264Bitstream.ContainsNalType(annexB, 7);
        var hasPps = H264Bitstream.ContainsNalType(annexB, 8);
        var keyframe = H264Bitstream.ContainsNalType(annexB, 5);

        byte[] chunk = annexB;
        if (keyframe && (!hasSps || !hasPps) && (_sps.Length > 0 || _pps.Length > 0))
        {
            using var combined = new MemoryStream(annexB.Length + _sps.Length + _pps.Length);
            if (!hasSps && _sps.Length > 0) combined.Write(_sps);
            if (!hasPps && _pps.Length > 0) combined.Write(_pps);
            combined.Write(annexB);
            chunk = combined.ToArray();
        }

        var codec = _codec.Length > 0 ? _codec : "avc1.4d401e";
        var codecBytes = Encoding.UTF8.GetBytes(codec);
        if (codecBytes.Length > byte.MaxValue) codecBytes = codecBytes[..byte.MaxValue];

        var packet = new byte[7 + codecBytes.Length + chunk.Length];
        packet[0] = 1;
        packet[1] = (byte)(keyframe ? 1 : 0);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2, 2), (ushort)Math.Clamp(width, 0, ushort.MaxValue));
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(4, 2), (ushort)Math.Clamp(height, 0, ushort.MaxValue));
        packet[6] = (byte)codecBytes.Length;
        codecBytes.CopyTo(packet.AsSpan(7));
        chunk.CopyTo(packet.AsSpan(7 + codecBytes.Length));
        return packet;
    }

    private void UpdateParameterSets(ReadOnlySpan<byte> annexB)
    {
        var (sps, pps) = H264Bitstream.ExtractParameterSets(annexB);
        if (sps is not null)
        {
            _sps = sps;
            var rawSps = sps.AsSpan(4);
            var parsed = H264Bitstream.ParseCodecString(rawSps);
            if (parsed is not null) _codec = parsed;
        }
        if (pps is not null) _pps = pps;
    }
}
