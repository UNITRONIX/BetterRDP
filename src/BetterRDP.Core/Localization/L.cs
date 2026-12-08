namespace BetterRDP.Core.Localization;

public static class L
{
    private static ILocalizer _current = LanguageCatalog.Load(LanguageCatalog.DefaultDirectory);

    public static ILocalizer Current
    {
        get => _current;
        set => _current = value ?? throw new ArgumentNullException(nameof(value));
    }

    public static string Get(string key) => Current.Get(key);

    public static string Format(string key, params (string Name, object? Value)[] tokens)
        => Current.Format(key, tokens);
}
