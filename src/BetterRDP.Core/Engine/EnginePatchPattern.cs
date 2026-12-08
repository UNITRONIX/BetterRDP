namespace BetterRDP.Core.Engine;

/// <summary>
/// Hex byte pattern with <c>??</c> wildcards. Used to test the same match rule the native
/// scanner applies: zero hits and two hits are not a patch site; one hit is.
/// </summary>
public static class EnginePatchPattern
{
    public static byte?[] Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new FormatException("Patch pattern is empty.");
        }

        var bytes = new List<byte?>();
        var i = 0;
        while (i < text.Length)
        {
            while (i < text.Length && char.IsWhiteSpace(text[i]))
            {
                i++;
            }

            if (i >= text.Length)
            {
                break;
            }

            if (i + 1 < text.Length && text[i] == '?' && text[i + 1] == '?')
            {
                bytes.Add(null);
                i += 2;
                continue;
            }

            if (i + 1 >= text.Length || !IsHex(text[i]) || !IsHex(text[i + 1]))
            {
                throw new FormatException("Patch pattern must be hex pairs or ??.");
            }

            bytes.Add(Convert.ToByte(text.Substring(i, 2), 16));
            i += 2;
        }

        if (bytes.Count == 0)
        {
            throw new FormatException("Patch pattern is empty.");
        }

        return bytes.ToArray();
    }

    public static List<int> FindMatches(ReadOnlySpan<byte> image, byte?[] pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        var hits = new List<int>();
        if (pattern.Length == 0 || image.Length < pattern.Length)
        {
            return hits;
        }

        var last = image.Length - pattern.Length;
        for (var i = 0; i <= last; i++)
        {
            if (MatchesAt(image, i, pattern))
            {
                hits.Add(i);
            }
        }

        return hits;
    }

    private static bool MatchesAt(ReadOnlySpan<byte> image, int offset, byte?[] pattern)
    {
        for (var j = 0; j < pattern.Length; j++)
        {
            var expected = pattern[j];
            if (expected is not null && image[offset + j] != expected.Value)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsHex(char c)
        => c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F';
}
