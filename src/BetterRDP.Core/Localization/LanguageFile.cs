using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace BetterRDP.Core.Localization;

public sealed class LanguageFile
{
    private static readonly Regex IdPattern = new("^[a-z]{2}(-[A-Za-z0-9]+)*$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex KeyPattern = new("^[a-z0-9]+(\\.[a-z0-9]+)+$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static readonly Regex PlaceholderPattern = new("\\{[A-Za-z0-9_]+\\}", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        AllowTrailingCommas = false
    };

    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("nativeName")]
    public string NativeName { get; set; } = "";

    [JsonPropertyName("strings")]
    public Dictionary<string, string> Strings { get; set; } = new(StringComparer.Ordinal);

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    public static LanguageFile Parse(string json, string fileNameWithoutExtension)
    {
        LanguageFile file;
        try
        {
            file = JsonSerializer.Deserialize<LanguageFile>(json, JsonOptions)
                ?? throw new InvalidDataException("Language file is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Language file '{fileNameWithoutExtension}.json' is not valid JSON.", exception);
        }

        if (file.Extra is { Count: > 0 })
        {
            throw new InvalidDataException(
                $"Language file '{fileNameWithoutExtension}.json' has fields other than id, nativeName, and strings.");
        }

        if (!string.Equals(file.Id, fileNameWithoutExtension, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Language file '{fileNameWithoutExtension}.json' has id '{file.Id}'.");
        }

        if (!IdPattern.IsMatch(file.Id))
        {
            throw new InvalidDataException($"Language id '{file.Id}' is not a supported id.");
        }

        if (string.IsNullOrWhiteSpace(file.NativeName))
        {
            throw new InvalidDataException($"Language file '{file.Id}.json' has an empty nativeName.");
        }

        if (file.Strings.Count == 0)
        {
            throw new InvalidDataException($"Language file '{file.Id}.json' has no strings.");
        }

        foreach (var pair in file.Strings)
        {
            if (!KeyPattern.IsMatch(pair.Key))
            {
                throw new InvalidDataException($"Language key '{pair.Key}' in '{file.Id}.json' is not dotted lowercase.");
            }

            if (string.IsNullOrWhiteSpace(pair.Value))
            {
                throw new InvalidDataException($"Language key '{pair.Key}' in '{file.Id}.json' is empty.");
            }
        }

        return file;
    }

    public static IReadOnlySet<string> Placeholders(string value)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in PlaceholderPattern.Matches(value))
        {
            set.Add(match.Value);
        }

        return set;
    }
}
