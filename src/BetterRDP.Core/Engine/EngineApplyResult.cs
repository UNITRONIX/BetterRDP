namespace BetterRDP.Core.Engine;

/// <summary>
/// Parses the one-shot result file the native wrapper writes after it tries in-memory patches.
/// <c>result=applied</c> means at least one verified patch was written. Anything else, including
/// a missing file, means TermService is hosting stock termsrv behavior.
/// </summary>
public static class EngineApplyResult
{
    public static bool IsApplied(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().TrimEnd('\r');
            if (!line.StartsWith("result=", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var value = line["result=".Length..].Trim();
            return value.Equals("applied", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    /// <summary>
    /// Returns the <c>reason=</c> value written by the native wrapper, or null when absent/empty.
    /// </summary>
    public static string? ReadReason(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().TrimEnd('\r');
            if (!line.StartsWith("reason=", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var value = line["reason=".Length..].Trim();
            return value.Length == 0 ? null : value;
        }

        return null;
    }
}
