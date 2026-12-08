# BetterRDP languages

BetterRDP UI text lives in JSON files. English is the default language and the only key template. The app reads these files at startup. The language chosen in Settings is saved immediately in `%LOCALAPPDATA%\BetterRDP\settings.json` and applied without restarting.

## Files

Source folder: `src/BetterRDP.Core/Localization/`

One language is one file. The file name is the language id:

| File | Id | Shown in the list |
| --- | --- | --- |
| `en.json` | `en` | English |
| `pl.json` | `pl` | Polski |
| `de.json` | `de` | Deutsch |
| `fr.json` | `fr` | Français |
| `es.json` | `es` | Español |
| `pt-BR.json` | `pt-BR` | Português (Brasil) |
| `it.json` | `it` | Italiano |
| `zh-Hans.json` | `zh-Hans` | 中文（简体） |

Publish copies that folder next to `BetterRDP.exe` as `Localization\`. The language list in Settings is the set of valid files in that folder. There is no language list in C#.

## Shape

Every file has the same three fields and nothing else:

```json
{
  "id": "pl",
  "nativeName": "Polski",
  "strings": {
    "settings.title": "Ustawienia",
    "sessions.subtitle": "{machine} · Sesje: {count}"
  }
}
```

Rules:

- `id` equals the file name without `.json`.
- `nativeName` is the name of the language in that language. The Settings list shows this value.
- `strings` is a flat map of key to non-empty text. No nested objects and no plural blocks.
- A key is lowercase letters and digits, at least two segments separated by dots: `settings.title`.
- Every file has the same keys as `en.json`. No missing key and no extra key.
- Placeholders are `{name}` with letters, digits, and underscores. A translation must use the same set as English.
- Write each sentence so one string works for every count (`Sessions: {count}`). Do not add `one` / `few` / `many` forms.
- A missing key at runtime falls back to the English text, then to the key itself. The test rejects that gap in the repository.
- Do not translate the product name `BetterRDP` or technical tokens (`TermService`, `termsrv.dll`, `NLA`, `SHA-256`, `Authenticode`, `RDP Wrapper`). The Remote Desktop Users group name is the name Windows returns.

## Add a language

1. Copy `en.json` to `{id}.json` in the same folder.
2. Set `id` and `nativeName`.
3. Translate values only. Keep every key and every `{placeholder}`.
4. Run `dotnet test BetterRDP.sln`. The language test fails if the new file drifts from `en.json`.

No C# change is required for the file to appear in Settings. Ship the matching WinUI satellite only if you also add its culture to `SatelliteResourceLanguages` (below).

## Saved choice

`AppSettings.Language` stores the id (`en` by default). An empty value or an id that has no file uses English. Changing the combo writes `settings.json` immediately and rebuilds the open page.

## Folders next to the program

`en-US`, `pl-PL`, `de-DE`, and the other culture folders beside `BetterRDP.exe` are Windows App SDK satellites. Each one contains `Microsoft.ui.xaml.dll.mui` and `Microsoft.UI.Xaml.Phone.dll.mui`. They translate Microsoft controls, not BetterRDP sentences. A BetterRDP language is a file in `Localization\`, not the presence of one of these folders.

Windows loads `*.mui` only from `{program folder}\{culture}\`. Do not move those folders into a subdirectory.

The host project sets `SatelliteResourceLanguages` to the cultures that match the JSON files we ship (`en-US`, `pl-PL`, `de-DE`, `fr-FR`, `es-ES`, `pt-BR`, `it-IT`, `zh-CN`). Publish and the installer then omit the other WinUI cultures.
