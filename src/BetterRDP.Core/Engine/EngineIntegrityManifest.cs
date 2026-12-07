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

    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    [JsonPropertyName("generatedUtc")]
    public DateTimeOffset GeneratedUtc { get; init; }

    /// <summary>When true, Install/Enable must see a trusted Authenticode signature on the DLL.</summary>
    [JsonPropertyName("requireSignature")]
    public bool RequireSignature { get; init; }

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
        DateTimeOffset? generatedUtc = null)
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
            Files = files
        };
    }

    public EngineIntegrityVerdict VerifyDirectory(string directory)
    {
        if (SchemaVersion != CurrentSchemaVersion)
        {
            return new EngineIntegrityVerdict(
                EngineIntegrityState.Invalid,
                $"Nieobsługiwana wersja manifestu integralności ({SchemaVersion}).");
        }

        if (Files.Count == 0)
        {
            return new EngineIntegrityVerdict(EngineIntegrityState.Invalid, "Manifest integralności jest pusty.");
        }

        foreach (var (relativeName, entry) in Files)
        {
            if (string.IsNullOrWhiteSpace(entry.Sha256))
            {
                return new EngineIntegrityVerdict(
                    EngineIntegrityState.Invalid,
                    $"Manifest bez SHA-256 dla {relativeName}.");
            }

            var fullPath = Path.Combine(directory, relativeName);
            if (!File.Exists(fullPath))
            {
                return new EngineIntegrityVerdict(
                    EngineIntegrityState.Mismatch,
                    $"Brak pliku {relativeName} przy weryfikacji integralności.");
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
                    $"Nie udało się policzyć SHA-256 {relativeName}: {exception.Message}");
            }

            if (!string.Equals(actual, entry.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return new EngineIntegrityVerdict(
                    EngineIntegrityState.Mismatch,
                    $"Zmieniony plik silnika: {relativeName} (SHA-256 nie zgadza się z manifestem).");
            }
        }

        return new EngineIntegrityVerdict(EngineIntegrityState.Trusted, "Integralność plików: OK (SHA-256).");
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
