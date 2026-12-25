namespace BetterRDP.Connector;

/// <summary>
/// Converts IronRDP RgbA32 pixels (R, G, B, A bytes) to NV12 limited-range
/// BT.709 so the Media Foundation encoder receives a CPU-friendly planar frame.
/// </summary>
public static class Nv12Converter
{
    public static int RequiredLength(int width, int height)
    {
        if (width <= 0 || height <= 0 || (width & 1) != 0 || (height & 1) != 0)
            throw new ArgumentException("NV12 dimensions must be positive and even.");
        return width * height * 3 / 2;
    }

    public static void ConvertRgbaToNv12(
        ReadOnlySpan<byte> rgba,
        int width,
        int height,
        Span<byte> nv12)
    {
        if ((width & 1) != 0 || (height & 1) != 0 || width <= 0 || height <= 0)
            throw new ArgumentException("NV12 dimensions must be positive and even.");
        if (rgba.Length < width * height * 4)
            throw new ArgumentException("RGBA buffer is smaller than the frame.", nameof(rgba));
        var required = RequiredLength(width, height);
        if (nv12.Length < required)
            throw new ArgumentException("NV12 buffer is smaller than the frame.", nameof(nv12));

        var yOffset = 0;
        var uvOffset = width * height;
        for (var y = 0; y < height; y += 2)
        {
            var row0 = y * width * 4;
            var row1 = (y + 1) * width * 4;
            var yRow0 = y * width;
            var yRow1 = (y + 1) * width;
            for (var x = 0; x < width; x += 2)
            {
                var p00 = row0 + x * 4;
                var p01 = p00 + 4;
                var p10 = row1 + x * 4;
                var p11 = p10 + 4;

                int r00 = rgba[p00], g00 = rgba[p00 + 1], b00 = rgba[p00 + 2];
                int r01 = rgba[p01], g01 = rgba[p01 + 1], b01 = rgba[p01 + 2];
                int r10 = rgba[p10], g10 = rgba[p10 + 1], b10 = rgba[p10 + 2];
                int r11 = rgba[p11], g11 = rgba[p11 + 1], b11 = rgba[p11 + 2];

                nv12[yOffset + yRow0 + x] = Luma(r00, g00, b00);
                nv12[yOffset + yRow0 + x + 1] = Luma(r01, g01, b01);
                nv12[yOffset + yRow1 + x] = Luma(r10, g10, b10);
                nv12[yOffset + yRow1 + x + 1] = Luma(r11, g11, b11);

                var r = (r00 + r01 + r10 + r11 + 2) >> 2;
                var g = (g00 + g01 + g10 + g11 + 2) >> 2;
                var b = (b00 + b01 + b10 + b11 + 2) >> 2;
                var dest = uvOffset + (y / 2) * width + x;
                nv12[dest] = ChromaU(r, g, b);
                nv12[dest + 1] = ChromaV(r, g, b);
            }
        }
    }

    private static byte Luma(int r, int g, int b)
    {
        var value = 16 + ((47 * r + 157 * g + 16 * b + 128) >> 8);
        if (value < 16) return 16;
        if (value > 235) return 235;
        return (byte)value;
    }

    private static byte ChromaU(int r, int g, int b)
    {
        var value = 128 + ((-26 * r - 86 * g + 112 * b + 128) >> 8);
        if (value < 16) return 16;
        if (value > 240) return 240;
        return (byte)value;
    }

    private static byte ChromaV(int r, int g, int b)
    {
        var value = 128 + ((112 * r - 102 * g - 10 * b + 128) >> 8);
        if (value < 16) return 16;
        if (value > 240) return 240;
        return (byte)value;
    }
}
