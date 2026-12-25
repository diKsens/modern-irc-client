# Skripte

Skripte liegen im Ordner `scripts` der Einstellungen und werden im Client unter **Skripte** bearbeitet und eingeschaltet.
Die Endung bestimmt die Sprache.

| Endung | Sprache | Engine |
| --- | --- | --- |
| `.py` | Python 3.4 mit einigen neueren Funktionen wie f-Strings | IronPython, mit Standardbibliothek. Pakete mit C-Code wie NumPy laufen nicht. |
| `.js` | Aktuelles JavaScript | Jint, ohne direkten Zugriff auf Dateien und Netz |
| `.tcl` | Tcl | Eagle |
| `.mrc` | Aliase, Ereignisse und Menüs im mIRC-Format, ohne `if` und Variablen | eingebaut |

Jedes Skript läuft in einem eigenen Thread. Dauert ein Aufruf länger als 5 Sekunden, wird er abgebrochen.
Pro Skript sind 30 Befehle oder Nachrichten pro Minute möglich.

**Skripte laufen mit den Rechten des Nutzers.** Python und Tcl können Dateien lesen und Programme starten.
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

Python und JavaScript schreiben `irc.msg(ziel, text)`, Tcl schreibt `irc msg ziel text`.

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
| `me`, `network`, `channel` | Eigener Nick, Netz, aktueller Channel (in Tcl `irc me` usw.) |

In Python und JavaScript erhält die Funktion ein Ereignis `e` mit `e.nick`, `e.channel`, `e.text`, `e.args` und `e.reply(text)`.
In Tcl erhält die Prozedur die drei Argumente `nick channel text`. Bei privaten Nachrichten ist der Channel leer.
Bei `nick` ist der Text der neue Name, bei `kick` ist der Nick die hinausgeworfene Person.
