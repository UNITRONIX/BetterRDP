namespace BetterRDP.Core.Localization;

public interface ILocalizer
{
    string LanguageId { get; }

    IReadOnlyList<LanguageInfo> Languages { get; }

    event EventHandler? LanguageChanged;

    void SetLanguage(string? id);

    string Get(string key);

    string Format(string key, params (string Name, object? Value)[] tokens);
}

public sealed record LanguageInfo(string Id, string NativeName);
