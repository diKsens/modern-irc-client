# Skripte

[English](en/SCRIPTING.md) · [Zurück zur Übersicht](../README.de.md)

Skripte liegen im Ordner `scripts` der Einstellungen und werden im Client unter **Skripte** bearbeitet und eingeschaltet.
Die Endung bestimmt die Sprache.

| Endung | Sprache | Engine |
| --- | --- | --- |
| `.py` | Python 3.4 mit einigen neueren Funktionen wie f-Strings | IronPython, mit Standardbibliothek. Pakete mit C-Code wie NumPy laufen nicht. |
| `.js` | Aktuelles JavaScript | Jint, ohne direkten Zugriff auf Dateien und Netz |
| `.mrc` | Aliase, Ereignisse und Menüs im mIRC-Format, ohne `if` und Variablen | eingebaut |

Jedes Skript läuft in einem eigenen Thread. Dauert ein Aufruf länger als 5 Sekunden, wird er abgebrochen.
Pro Skript sind 30 Befehle oder Nachrichten pro Minute möglich.

**Skripte laufen mit den Rechten des Nutzers.** Python kann Dateien lesen und Programme starten.
Will ein Skript mit `/dcc send` eine Datei verschicken, fragt der Client vorher nach.

## Systemdaten senden

Unter **Skripte → Neu → Systemdaten (/sys)** liegt ein fertiges Python-Skript. Wie jedes neue Skript ist es aus, bis du es einschaltest.

| Eingabe | Wirkung |
| --- | --- |
| `/sys` | Sendet eine Zeile mit CPU, RAM, GPU, Betriebssystem und Uptime |
| `/sys cpu ram` | Sendet nur diese Werte |
| `/sys test` | Zeigt die Zeile nur dir |

Die Liste `SHOW` oben im Skript legt fest, was `/sys` ohne Angabe zeigt. Rechnername, Benutzername, IP-Adresse und Seriennummern werden nicht ausgelesen.

Unter Windows kommen die Werte aus PowerShell, unter Linux aus `/proc`, `/sys` und `lspci`. Last und Temperatur der Grafikkarte gibt es bei NVIDIA (`nvidia-smi`) und unter Linux auch bei AMD.
Was nicht lesbar ist, fehlt in der Zeile.

## Das Objekt `irc`

| Aufruf | Bedeutung |
| --- | --- |
| `command(name, funktion)` | Neuer Befehl `/name` |
| `on(ereignis, funktion)` | Reaktion auf `text`, `action`, `notice`, `join`, `part`, `kick`, `nick`, `quit` oder `connect` |
| `menu(menü, titel, funktion)` | Eintrag im Rechtsklick-Menü `nicklist`, `channel` oder `query` |
| `msg(ziel, text)`, `notice(ziel, text)` | Nachricht an Nick oder Channel |
| `reply(text)` | Nachricht im Fenster des Ereignisses |
| `exec(zeile)` | Führt eine Eingabezeile aus, z. B. `/join #test` |
| `echo(text)` | Zeigt Text nur bei dir an |
| `users(channel)`, `channels()` | Listen |
| `me`, `network`, `channel` | Eigener Nick, Netz, aktueller Channel |

Die Funktion erhält ein Ereignis `e` mit `e.nick`, `e.channel`, `e.text`, `e.args` und `e.reply(text)`.
Bei `nick` ist der Text der neue Name, bei `kick` ist der Nick die hinausgeworfene Person.

## Beispiele

So probierst du ein Beispiel aus: unter **Skripte → Neu** die Sprache wählen, den Inhalt ersetzen, speichern und das Skript einschalten.

Keines der Beispiele schreibt von allein in einen Channel oder an andere. Was auf Ereignisse reagiert, zeigt nur dir etwas an.
Das solltest du auch in eigenen Skripten so halten: Automatische Antworten landen bei allen anderen im Fenster.

### entscheide.py

`/entscheide Pizza, Pasta, Salat` wählt eines aus und schreibt das Ergebnis in den Chat.

```python
import random

def entscheide(e):
    wahl = [w.strip() for w in e.text.split(",") if w.strip()]
    if len(wahl) < 2:
        irc.echo("So geht es: /entscheide Pizza, Pasta, Salat")
        return
    irc.reply(f"Die Wahl fällt auf: {random.choice(wahl)}")

irc.command("entscheide", entscheide)
```

### merkzettel.py

`/merke Milch kaufen` schreibt eine Zeile in die Datei `irc-merkzettel.txt` in deinem Benutzerordner, `/merkzettel` zeigt sie dir.
Gesendet wird nichts.

```python
import io
import os
import time

DATEI = os.path.join(os.path.expanduser("~"), "irc-merkzettel.txt")

def merke(e):
    if not e.text:
        irc.echo("So geht es: /merke Text")
        return
    with io.open(DATEI, "a", encoding="utf-8") as f:
        f.write(time.strftime("%d.%m. %H:%M ") + e.text + "\n")
    irc.echo("Gemerkt.")

def zeigen(e):
    if not os.path.exists(DATEI):
        irc.echo("Der Merkzettel ist leer.")
        return
    with io.open(DATEI, encoding="utf-8") as f:
        for zeile in f.read().splitlines()[-10:]:
            irc.echo(zeile)

irc.command("merke", merke)
irc.command("merkzettel", zeigen)
```

### statistik.js

Zählt mit, wer wie viel schreibt, seit das Skript läuft. `/statistik` zeigt dir die fünf Aktivsten des Channels.

```javascript
const zahlen = {};

irc.on("text", e => {
  if (!e.channel) return;
  const kanal = zahlen[e.channel] ??= {};
  kanal[e.nick] = (kanal[e.nick] ?? 0) + 1;
});

irc.command("statistik", () => {
  const liste = Object.entries(zahlen[irc.channel] ?? {}).sort((a, b) => b[1] - a[1]).slice(0, 5);
  if (liste.length === 0) irc.echo("Noch nichts gezählt.");
  for (const [nick, anzahl] of liste) irc.echo(`${nick}: ${anzahl}`);
});
```

### menue.js

Neue Einträge im Rechtsklick-Menü der Nutzerliste und der Channels.

```javascript
irc.menu("nicklist", "Whois", e => irc.exec(`/whois ${e.nick}`));
irc.menu("nicklist", "Privat schreiben", e => irc.exec(`/query ${e.nick}`));
irc.menu("channel", "Wie viele sind hier?", e => irc.echo(`${e.channel}: ${irc.users(e.channel).length} Personen`));
```

### kurzbefehle.mrc

`/pause` und `/zurueck` setzen und beenden deine Abwesenheit, F3 zeigt die Nutzer des Channels.
Schreibt jemand in einem Channel etwas mit „kaffee“, bekommst nur du einen Hinweis.

```mirc
alias pause { away Mittagspause }
alias zurueck { away }
alias F3 { names }

on *:TEXT:*kaffee*:#:{ echo ☕ $nick redet in $chan von Kaffee }

menu query {
  Uhrzeit nennen:say Bei mir ist es $time
}
```
