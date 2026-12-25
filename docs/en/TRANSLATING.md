# Translating

[Deutsch](../SPRACHEN.md) · [Back to overview](../../README.md)

The code contains the German wording. It is also the key under which the other languages find their text.

## Adding a text

```csharp
T("Speichern")
T("{0} ist jetzt online", nick)
N(count, "eine Minute", "{0} Minuten")
```

```xml
<Button Content="{local:T Text='Speichern'}" />
```

Then add the text with its translation to `IrcClient.Core/Languages/en.json`. The tests report what is missing or left over.

- Write whole sentences with placeholders; don't assemble them from fragments. `$"…"` is not translated.
- Anything sent over the wire, or saved to files and read back, stays untranslated: IRC commands, CTCP, names in the settings.
- `const` and `case` don't work with `T`. Instead of `const string X = …`, use `static string X => T(…)`.

## New language

Copy `en.json` to `<code>.json` (e.g. `fr.json`), set `$name` and `$culture` and translate the values. Nothing else is needed; the language appears in the settings by itself. Emoji names are kept separately in `IrcClient.Core/Data/` and are otherwise English.

There is exactly singular and plural. Languages with more forms would need an extension of `N`.
