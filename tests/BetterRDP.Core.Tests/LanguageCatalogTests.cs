using System.Text.Json;
using System.Text.RegularExpressions;
using BetterRDP.Core.Localization;
using BetterRDP.Core.Models;

namespace BetterRDP.Core.Tests;

public sealed class LanguageCatalogTests
{
    private static readonly Regex KeyPattern = new("^[a-z0-9]+(\\.[a-z0-9]+)+$", RegexOptions.CultureInvariant);

    [Fact]
    public void Every_language_file_matches_english_keys_and_placeholders()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "Localization");
        var paths = Directory.GetFiles(directory, "*.json").OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.Contains(paths, path => Path.GetFileName(path).Equals("en.json", StringComparison.OrdinalIgnoreCase));

        var files = paths.Select(path => LanguageFile.Parse(
            File.ReadAllText(path),
            Path.GetFileNameWithoutExtension(path))).ToArray();
        var english = files.Single(file => file.Id == "en");

        Assert.Equal(8, files.Length);
        foreach (var file in files)
        {
            Assert.Equal(english.Strings.Keys.OrderBy(key => key, StringComparer.Ordinal), file.Strings.Keys.OrderBy(key => key, StringComparer.Ordinal));
            foreach (var key in english.Strings.Keys)
            {
                Assert.Matches(KeyPattern, key);
                Assert.False(string.IsNullOrWhiteSpace(file.Strings[key]));
                Assert.Equal(
                    LanguageFile.Placeholders(english.Strings[key]),
                    LanguageFile.Placeholders(file.Strings[key]));
            }
        }
    }

    [Fact]
    public void Unknown_language_and_missing_key_fall_back_to_english()
    {
        var directory = Directory.CreateTempSubdirectory("betterrdp-lang").FullName;
        try
        {
            File.WriteAllText(Path.Combine(directory, "en.json"), """
                {"id":"en","nativeName":"English","strings":{"shell.subtitle":"Workstation","only.english":"English only"}}
                """);
            File.WriteAllText(Path.Combine(directory, "pl.json"), """
                {"id":"pl","nativeName":"Polski","strings":{"shell.subtitle":"Stacja robocza"}}
                """);

            var catalog = LanguageCatalog.Load(directory);
            catalog.SetLanguage("pl");
            Assert.Equal("pl", catalog.LanguageId);
            Assert.Equal("Stacja robocza", catalog.Get("shell.subtitle"));
            Assert.Equal("English only", catalog.Get("only.english"));
            Assert.Equal("missing.key", catalog.Get("missing.key"));

            catalog.SetLanguage("zz");
            Assert.Equal("en", catalog.LanguageId);
            Assert.Equal("Workstation", catalog.Get("shell.subtitle"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void AppSettings_language_roundtrips_and_defaults_to_english()
    {
        var settings = new AppSettings { Language = "pl" };
        var json = JsonSerializer.Serialize(settings);
        var loaded = JsonSerializer.Deserialize<AppSettings>(json);

        Assert.Equal("pl", loaded!.Language);
        Assert.Equal("pl", settings.Clone().Language);
        Assert.Equal("en", JsonSerializer.Deserialize<AppSettings>("{}")!.Language);
    }
}
