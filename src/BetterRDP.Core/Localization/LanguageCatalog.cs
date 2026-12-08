namespace BetterRDP.Core.Localization;

public sealed class LanguageCatalog : ILocalizer
{
    public const string DefaultLanguageId = "en";

    private readonly Dictionary<string, LanguageFile> _files;

    private LanguageCatalog(IEnumerable<LanguageFile> files)
    {
        _files = new Dictionary<string, LanguageFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            _files[file.Id] = file;
        }

        Languages = _files.Values
            .OrderBy(file => file.NativeName, StringComparer.CurrentCultureIgnoreCase)
            .Select(file => new LanguageInfo(file.Id, file.NativeName))
            .ToArray();
        LanguageId = _files.ContainsKey(DefaultLanguageId)
            ? DefaultLanguageId
            : _files.Keys.FirstOrDefault() ?? DefaultLanguageId;
    }

    public static string DefaultDirectory => Path.Combine(AppContext.BaseDirectory, "Localization");

    public string LanguageId { get; private set; }

    public IReadOnlyList<LanguageInfo> Languages { get; }

    public event EventHandler? LanguageChanged;

    public static LanguageCatalog Load(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return new LanguageCatalog([]);
        }

        var files = new List<LanguageFile>();
        foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
        {
            try
            {
                var name = Path.GetFileNameWithoutExtension(path);
                files.Add(LanguageFile.Parse(File.ReadAllText(path), name));
            }
            catch (InvalidDataException)
            {
                // A broken file is ignored. The repository test rejects it before publish.
            }
            catch (IOException)
            {
            }
        }

        return new LanguageCatalog(files);
    }

    public void SetLanguage(string? id)
    {
        var resolved = Resolve(id);
        if (string.Equals(LanguageId, resolved, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        LanguageId = resolved;
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }

    public string Get(string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return key;
        }

        if (TryGet(LanguageId, key, out var value))
        {
            return value;
        }

        if (!string.Equals(LanguageId, DefaultLanguageId, StringComparison.OrdinalIgnoreCase)
            && TryGet(DefaultLanguageId, key, out value))
        {
            return value;
        }

        return key;
    }

    public string Format(string key, params (string Name, object? Value)[] tokens)
    {
        var text = Get(key);
        foreach (var (name, value) in tokens)
        {
            text = text.Replace("{" + name + "}", value?.ToString() ?? "", StringComparison.Ordinal);
        }

        return text;
    }

    private string Resolve(string? id)
    {
        if (!string.IsNullOrWhiteSpace(id) && _files.ContainsKey(id))
        {
            return _files.Keys.First(key => key.Equals(id, StringComparison.OrdinalIgnoreCase));
        }

        return _files.ContainsKey(DefaultLanguageId) ? DefaultLanguageId : LanguageId;
    }

    private bool TryGet(string languageId, string key, out string value)
    {
        value = "";
        if (!_files.TryGetValue(languageId, out var file))
        {
            return false;
        }

        if (!file.Strings.TryGetValue(key, out var found) || string.IsNullOrEmpty(found))
        {
            return false;
        }

        value = found;
        return true;
    }
}
