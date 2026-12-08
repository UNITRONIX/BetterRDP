namespace BetterRDP.Core.Engine;

/// <summary>
/// Parses a BetterRDP / RDPWrap-compatible INI and looks up build sections by the fixed
/// termsrv file version. An exact <c>[10.0.x.y]</c> section matches that build. A
/// <c>[Patch.*]</c> section matches every version inside its MinFileVersion–MaxFileVersion range.
/// </summary>
public sealed class EngineIniCatalog
{
    private readonly HashSet<string> _builds;
    private readonly List<EnginePatchFamily> _families;

    public EngineIniCatalog(IEnumerable<string> builds)
        : this(builds, [])
    {
    }

    public EngineIniCatalog(IEnumerable<string> builds, IEnumerable<EnginePatchFamily> families)
    {
        _builds = new HashSet<string>(builds, StringComparer.OrdinalIgnoreCase);
        _families = families.ToList();
    }

    public int BuildCount => _builds.Count;

    public IReadOnlyList<EnginePatchFamily> Families => _families;

    public bool Supports(string? termsrvVersion)
    {
        if (string.IsNullOrWhiteSpace(termsrvVersion))
        {
            return false;
        }

        var version = termsrvVersion.Trim();
        if (_builds.Contains(version))
        {
            return true;
        }

        return _families.Any(family => family.Contains(version));
    }

    public static EngineIniCatalog Parse(string iniText)
    {
        ArgumentNullException.ThrowIfNull(iniText);
        var builds = new List<string>();
        var families = new List<EnginePatchFamily>();
        string? section = null;
        var body = new List<string>();

        void Flush()
        {
            if (section is null)
            {
                return;
            }

            if (section.StartsWith("Patch.", StringComparison.OrdinalIgnoreCase))
            {
                families.Add(EnginePatchFamily.FromSection(section, body));
            }
            else if (IsVersionSection(section))
            {
                builds.Add(section);
            }

            body.Clear();
        }

        using var reader = new StringReader(iniText);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var trimmed = line.Trim();
            if (trimmed.Length >= 3 && trimmed[0] == '[' && trimmed[^1] == ']')
            {
                Flush();
                section = trimmed[1..^1].Trim();
                continue;
            }

            if (section is not null)
            {
                body.Add(trimmed);
            }
        }

        Flush();
        return new EngineIniCatalog(builds, families);
    }

    public static EngineIniCatalog LoadFile(string path)
    {
        var text = File.ReadAllText(path);
        return Parse(text);
    }

    internal static bool IsVersionSection(string name)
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

public sealed class EnginePatchFamily
{
    public EnginePatchFamily(string name, string? minFileVersion, string? maxFileVersion)
    {
        Name = name;
        MinFileVersion = minFileVersion;
        MaxFileVersion = maxFileVersion;
    }

    public string Name { get; }

    public string? MinFileVersion { get; }

    public string? MaxFileVersion { get; }

    public bool Contains(string? termsrvVersion)
    {
        if (!EngineFileVersion.TryParse(termsrvVersion, out var version)
            || !EngineFileVersion.TryParse(MinFileVersion, out var min)
            || !EngineFileVersion.TryParse(MaxFileVersion, out var max))
        {
            return false;
        }

        return version >= min && version <= max;
    }

    internal static EnginePatchFamily FromSection(string name, IReadOnlyList<string> body)
    {
        string? min = null;
        string? max = null;
        foreach (var line in body)
        {
            if (line.Length == 0 || line[0] == ';' || line[0] == '#')
            {
                continue;
            }

            var eq = line.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            var key = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim();
            if (key.Equals("MinFileVersion", StringComparison.OrdinalIgnoreCase))
            {
                min = value;
            }
            else if (key.Equals("MaxFileVersion", StringComparison.OrdinalIgnoreCase))
            {
                max = value;
            }
        }

        return new EnginePatchFamily(name, min, max);
    }
}

internal static class EngineFileVersion
{
    public static bool TryParse(string? text, out Version version)
    {
        version = new Version(0, 0);
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        var space = trimmed.IndexOf(' ');
        if (space > 0)
        {
            trimmed = trimmed[..space];
        }

        var parts = trimmed.Split('.');
        if (parts.Length is < 2 or > 4)
        {
            return false;
        }

        var numbers = new int[4];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], out numbers[i]) || numbers[i] < 0)
            {
                return false;
            }
        }

        version = new Version(numbers[0], numbers[1], numbers[2], numbers[3]);
        return true;
    }
}
