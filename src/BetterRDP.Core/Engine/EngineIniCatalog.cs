namespace BetterRDP.Core.Engine;

/// <summary>
/// Parses a BetterRDP / RDPWrap-compatible INI and looks up build sections by termsrv FileVersion.
/// </summary>
public sealed class EngineIniCatalog
{
    private readonly HashSet<string> _builds;

    public EngineIniCatalog(IEnumerable<string> builds)
    {
        _builds = new HashSet<string>(builds, StringComparer.OrdinalIgnoreCase);
    }

    public int BuildCount => _builds.Count;

    public bool Supports(string? termsrvVersion)
    {
        if (string.IsNullOrWhiteSpace(termsrvVersion))
        {
            return false;
        }

        return _builds.Contains(termsrvVersion.Trim());
    }

    public static EngineIniCatalog Parse(string iniText)
    {
        ArgumentNullException.ThrowIfNull(iniText);
        var builds = new List<string>();
        using var reader = new StringReader(iniText);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            line = line.Trim();
            if (line.Length < 3 || line[0] != '[' || line[^1] != ']')
            {
                continue;
            }

            var name = line[1..^1].Trim();
            if (name.Length == 0
                || name.Equals("Main", StringComparison.OrdinalIgnoreCase)
                || name.Equals("SLPolicy", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("Patch.", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (IsVersionSection(name))
            {
                builds.Add(name);
            }
        }

        return new EngineIniCatalog(builds);
    }

    public static EngineIniCatalog LoadFile(string path)
    {
        var text = File.ReadAllText(path);
        return Parse(text);
    }

    private static bool IsVersionSection(string name)
    {
        var parts = name.Split('.');
        if (parts.Length < 2)
        {
            return false;
        }

        foreach (var part in parts)
        {
            if (part.Length == 0 || !part.All(char.IsDigit))
            {
                return false;
            }
        }

        return true;
    }
}
