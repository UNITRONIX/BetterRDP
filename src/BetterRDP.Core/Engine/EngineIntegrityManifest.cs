using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BetterRDP.Core.Engine;

/// <summary>
/// Publish-time SHA-256 manifest for engine payload files (DLL + INI).
/// </summary>
public sealed class EngineIntegrityManifest
{
    public const string FileName = "engine.integrity.json";
    public const int CurrentSchemaVersion = 1;
    public const string DllFileName = "BetterRDP.SessionEngine.dll";
    public const string IniFileName = "BetterRDP.SessionEngine.ini";

    public static readonly IReadOnlyList<string> RequiredRelativeNames =
    [
        DllFileName,
        IniFileName
    ];

    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    [JsonPropertyName("generatedUtc")]
    public DateTimeOffset GeneratedUtc { get; init; }

    /// <summary>When true, Install/Enable must see a trusted Authenticode signature on the DLL.</summary>
    [JsonPropertyName("requireSignature")]
    public bool RequireSignature { get; init; }

    /// <summary>Product/file version of BetterRDP.SessionEngine.dll (SemVer), stamped at publish.</summary>
    [JsonPropertyName("engineVersion")]
    public string? EngineVersion { get; init; }

    [JsonPropertyName("files")]
    public Dictionary<string, EngineIntegrityFileEntry> Files { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public static EngineIntegrityManifest? TryParse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var options = new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            };
            var manifest = JsonSerializer.Deserialize<EngineIntegrityManifest>(json, options);
            if (manifest is null || manifest.Files.Count == 0)
            {
                return null;
            }

            return new EngineIntegrityManifest
            {
                SchemaVersion = manifest.SchemaVersion,
                GeneratedUtc = manifest.GeneratedUtc,
                RequireSignature = manifest.RequireSignature,
                EngineVersion = string.IsNullOrWhiteSpace(manifest.EngineVersion) ? null : manifest.EngineVersion.Trim(),
                Files = new Dictionary<string, EngineIntegrityFileEntry>(manifest.Files, StringComparer.OrdinalIgnoreCase)
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static EngineIntegrityManifest? TryLoadFile(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        return TryParse(File.ReadAllText(path));
    }

    public static string ComputeSha256Hex(Stream stream)
        => Convert.ToHexString(SHA256.HashData(stream));

    public static string ComputeSha256Hex(byte[] bytes)
        => Convert.ToHexString(SHA256.HashData(bytes));

    public static string ComputeFileSha256Hex(string path)
    {
        using var stream = File.OpenRead(path);
        return ComputeSha256Hex(stream);
    }

    public static EngineIntegrityManifest Create(
        IReadOnlyDictionary<string, string> fileSha256ByRelativeName,
        bool requireSignature,
        DateTimeOffset? generatedUtc = null,
        string? engineVersion = null)
    {
        var files = new Dictionary<string, EngineIntegrityFileEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, sha) in fileSha256ByRelativeName)
        {
            files[name] = new EngineIntegrityFileEntry { Sha256 = sha };
        }

        return new EngineIntegrityManifest
        {
            SchemaVersion = CurrentSchemaVersion,
            GeneratedUtc = generatedUtc ?? DateTimeOffset.UtcNow,
            RequireSignature = requireSignature,
            EngineVersion = string.IsNullOrWhiteSpace(engineVersion) ? null : engineVersion.Trim(),
            Files = files
        };
    }

    public EngineIntegrityVerdict VerifyDirectory(string directory)
    {
        if (SchemaVersion != CurrentSchemaVersion)
        {
            return new EngineIntegrityVerdict(
                EngineIntegrityState.Invalid,
                L.Format("engine.integrity.version", ("version", SchemaVersion)));
        }

        if (Files.Count == 0)
        {
            return new EngineIntegrityVerdict(EngineIntegrityState.Invalid, L.Get("engine.integrity.empty"));
        }

        var shapeError = ValidateRequiredFileSet();
        if (shapeError is not null)
        {
            return shapeError;
        }

        var rootFull = Path.GetFullPath(directory);
        foreach (var relativeName in RequiredRelativeNames)
        {
            if (!Files.TryGetValue(relativeName, out var entry) || string.IsNullOrWhiteSpace(entry.Sha256))
            {
                return new EngineIntegrityVerdict(
                    EngineIntegrityState.Invalid,
                    L.Format("engine.integrity.missinghash", ("name", relativeName)));
            }

            if (!TryResolveEngineFile(rootFull, relativeName, out var fullPath, out var pathError))
            {
                return new EngineIntegrityVerdict(EngineIntegrityState.Invalid, pathError);
            }

            if (!File.Exists(fullPath))
            {
                return new EngineIntegrityVerdict(
                    EngineIntegrityState.Mismatch,
                    L.Format("engine.integrity.missingfile", ("name", relativeName)));
            }

            string actual;
            try
            {
                actual = ComputeFileSha256Hex(fullPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return new EngineIntegrityVerdict(
                    EngineIntegrityState.Invalid,
                    L.Format("engine.integrity.hashfailed", ("name", relativeName), ("detail", exception.Message)));
            }

            if (!string.Equals(actual, entry.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return new EngineIntegrityVerdict(
                    EngineIntegrityState.Mismatch,
                    L.Format("engine.integrity.changed", ("name", relativeName)));
            }
        }

        return new EngineIntegrityVerdict(EngineIntegrityState.Trusted, L.Get("engine.integrity.ok"));
    }

    private EngineIntegrityVerdict? ValidateRequiredFileSet()
    {
        if (Files.Count != RequiredRelativeNames.Count)
        {
            return new EngineIntegrityVerdict(
                EngineIntegrityState.Invalid,
                L.Format(
                    "engine.integrity.count",
                    ("count", RequiredRelativeNames.Count),
                    ("names", string.Join(", ", RequiredRelativeNames))));
        }

        foreach (var required in RequiredRelativeNames)
        {
            if (!Files.ContainsKey(required))
            {
                return new EngineIntegrityVerdict(
                    EngineIntegrityState.Invalid,
                    L.Format("engine.integrity.missingentry", ("name", required)));
            }
        }

        foreach (var name in Files.Keys)
        {
            if (!RequiredRelativeNames.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                return new EngineIntegrityVerdict(
                    EngineIntegrityState.Invalid,
                    L.Format("engine.integrity.extra", ("name", name)));
            }

            if (name.IndexOfAny(['/', '\\', ':']) >= 0
                || name.Contains("..", StringComparison.Ordinal)
                || !string.Equals(Path.GetFileName(name), name, StringComparison.OrdinalIgnoreCase))
            {
                return new EngineIntegrityVerdict(
                    EngineIntegrityState.Invalid,
                    L.Format("engine.integrity.badpath", ("name", name)));
            }
        }

        return null;
    }

    private static bool TryResolveEngineFile(
        string engineDirectoryFull,
        string relativeName,
        out string fullPath,
        out string error)
    {
        fullPath = string.Empty;
        error = string.Empty;
        try
        {
            var combined = Path.GetFullPath(Path.Combine(engineDirectoryFull, relativeName));
            var rootWithSep = engineDirectoryFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            if (!combined.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(combined, engineDirectoryFull, StringComparison.OrdinalIgnoreCase))
            {
                error = L.Format("engine.integrity.outside", ("name", relativeName));
                return false;
            }

            fullPath = combined;
            return true;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            error = L.Format("engine.integrity.invalidpath", ("name", relativeName), ("detail", exception.Message));
            return false;
        }
    }

    public string ToJson()
    {
        var options = new JsonSerializerOptions { WriteIndented = true };
        return JsonSerializer.Serialize(this, options);
    }
}

public sealed class EngineIntegrityFileEntry
{
    [JsonPropertyName("sha256")]
    public string Sha256 { get; init; } = "";
}

public enum EngineIntegrityState
{
    Unknown,
    MissingManifest,
    Invalid,
    Mismatch,
    Trusted
}

public sealed record EngineIntegrityVerdict(EngineIntegrityState State, string Detail);
