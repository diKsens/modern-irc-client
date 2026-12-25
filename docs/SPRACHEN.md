# Sprachen

[English](en/TRANSLATING.md) · [Zurück zur Übersicht](../README.de.md)

Im Code steht der deutsche Wortlaut. Er ist zugleich der Schlüssel, unter dem die anderen Sprachen ihren Text finden.

## Neuen Text anlegen

```csharp
T("Speichern")
T("{0} ist jetzt online", nick)
N(count, "eine Minute", "{0} Minuten")
```

```xml
<Button Content="{local:T Text='Speichern'}" />
```

Danach gehört der Text mit seiner Übersetzung in `IrcClient.Core/Languages/en.json`. Die Tests melden, was dort fehlt oder übrig ist.

- Ganze Sätze mit Platzhaltern schreiben, nichts aus Bruchstücken zusammensetzen. `$"…"` wird nicht übersetzt.
- Was über die Leitung geht oder in Dateien gespeichert und wieder gelesen wird, bleibt unübersetzt: IRC-Befehle, CTCP, Namen in den Einstellungen.
- `const` und `case` gehen mit `T` nicht. Statt `const string X = …` hilft `static string X => T(…)`.

## Neue Sprache

`en.json` als `<kürzel>.json` kopieren (z. B. `fr.json`), `$name` und `$culture` setzen und die Werte übersetzen. Mehr ist nicht nötig, die Sprache erscheint von selbst in den Einstellungen. Emoji-Namen liegen getrennt in `IrcClient.Core/Data/` und sind sonst englisch.

Es gibt genau Einzahl und Mehrzahl. Sprachen mit mehr Formen bräuchten eine Erweiterung von `N`.
