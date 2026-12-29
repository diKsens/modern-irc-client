# Modern IRC Client

[English](README.md) · **Deutsch**

Ein IRC-Client für Windows und Linux nach RFC 2812, mit dem, was man heute von einem Chatprogramm erwartet. Gebaut mit C# und [Uno Platform](https://platform.uno).

![Der Client mit Channelliste, Chat und Bildvorschau](website/public/img/chat-de.webp)

## Herunterladen

Die neueste Version liegt auf der [Release-Seite](https://github.com/diKsens/modern-irc-client/releases/latest):

- **Windows:** `ModernIrcClientApp-win-Setup.exe`, ohne Administratorrechte. Der Installer ist nicht signiert, deshalb warnt Windows beim ersten Start.
- **Linux:** `ModernIrcClientApp.AppImage`. Für die Videovorschau muss VLC installiert sein.

Der installierte Client aktualisiert sich selbst. Das lässt sich in den Einstellungen abschalten.

## Funktionen

- Mehrere Netze, TLS, automatischer Reconnect, Anmeldung per SASL oder bei Diensten wie NickServ und Q, Serverpasswort
- Eigene Dienste und Befehle, die nach dem Verbinden von selbst laufen
- Channels, private Chats, Topic, Nutzerliste mit Rechtsklick-Menü, Channel-Suche
- Modernes Chat-Layout mit Avataren und gruppierten Nachrichten oder kompakt wie mIRC; mIRC-Farben, Themes und Theme-Editor
- Antworten und Reaktionen, ohne zusätzliche Zeilen für Leute mit anderen Clients
- Mehrere Chats nebeneinander, eigene Ordner und angeheftete Chats
- Posteingang für Erwähnungen, Lesezeichen, Notizen, Freundesliste, Logs, Benachrichtigungen
- Vorschau für Bilder, Videos, Links und Texte, begrenzt auf Seiten, denen du vertraust
- Bilder, lange Texte und Code über einen selbst gewählten Server teilen
- Verschlüsselte Privatchats zwischen Nutzern dieses Clients
- Dateiübertragung und Direktchat per DCC
- Channel-Moderation mit Bannliste und Flood-Schutz
- Skripte in Python, JavaScript und im mIRC-Format
- Bouncer-Unterstützung (modern-irc-bouncer, ZNC, soju)
- Schnellzugriff mit Strg+K, Suche im Verlauf mit Strg+F, frei belegbare Tastenkürzel
- Alle Befehle aus RFC 2812 außer `SERVICE` (`/help`)
- Oberfläche auf Deutsch und Englisch

Die fertigen IRCv3-Erweiterungen nutzt der Client, soweit der Server sie anbietet (Einzelheiten in der [Bedienung](docs/BEDIENUNG.md#ircv3)). Server ohne IRCv3 funktionieren wie bisher.

## Anleitungen

| Anleitung | Inhalt |
|---|---|
| [Bedienung](docs/BEDIENUNG.md) | Antworten, Ordner, Verlauf, Vorschau, DCC, Moderation, Themes, Sicherung, Updates |
| [Sicherheit](docs/SICHERHEIT.md) | Verschlüsselte Chats, Passwörter, Anmelderegeln |
| [Teilen](docs/TEILEN.md) | Bilder und Texte hochladen |
| [Skripte](docs/SKRIPTE.md) | Schnittstelle und Beispiele |
| [Bouncer](docs/BOUNCER.md) | modern-irc-bouncer, ZNC und soju |

## Bouncer (modern-irc-bouncer, ZNC, soju)

Der Client arbeitet mit unserem eigenen Bouncer [modern-irc-bouncer](https://github.com/diKsens/modern-irc-bouncer/blob/main/README.de.md) (früher Stand), mit ZNC und mit soju. Ein optionales ZNC-Modul gleicht den Lesestand zwischen Geräten ab und führt ein durchsuchbares Archiv. Siehe [Bouncer-Anleitung](docs/BOUNCER.md).

## Selbst bauen

Benötigt das .NET 10 SDK.

```sh
dotnet run --project IrcClient -f net10.0-desktop
dotnet test IrcClient.Core.Tests
```

Zum Übersetzen des Clients siehe [Sprachen](docs/SPRACHEN.md).

## Lizenz

© 2026 diKsens. Modern IRC Client steht unter der GNU General Public License Version 3, siehe [LICENSE](LICENSE). Er wird ohne jede Gewährleistung bereitgestellt; Einzelheiten stehen in den Abschnitten 15 und 16 der Lizenz. Für mitgelieferte Bibliotheken gelten deren eigene Lizenzen, siehe [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
