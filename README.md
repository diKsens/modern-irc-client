# Modern IRC Client

Moderner IRC-Client nach RFC 2812 für Windows und Linux, gebaut mit [Uno Platform](https://platform.uno) und C#.

## Funktionen

- Mehrere Netze, TLS, automatischer Reconnect, Anmeldung per SASL oder bei Diensten wie NickServ und Q, Serverpasswort
- Eigene Dienste und Befehle, die nach dem Verbinden von selbst laufen
- Channels, private Chats, Topic, Nutzerliste mit Rechtsklick-Menü, Channel-Suche
- mIRC-Farben und Formatierung, Links, Erwähnungen, ungelesene Nachrichten
- Serverliste mit automatischem Verbinden, Freundesliste, Logs, Benachrichtigungen mit Ton, Farbthemes
- DCC: Dateien senden und empfangen, Direktchat
- Modernes Chat-Layout mit Avataren und gruppierten Nachrichten, wahlweise kompakt wie mIRC
- Vorschau für Bilder, Videos und Links direkt im Chat
- Bilder, lange Texte und Code auf einen selbst gewählten Server hochladen und als Link teilen (ShareX-Dateien), siehe [docs/TEILEN.md](docs/TEILEN.md)
- Skripte in Python, JavaScript und im mIRC-Format, siehe [docs/SKRIPTE.md](docs/SKRIPTE.md)
- Oberfläche auf Deutsch und Englisch, weitere Sprachen als eigene Datei, siehe [docs/SPRACHEN.md](docs/SPRACHEN.md)
- Antworten mit Zitat und Reaktionen, ohne zusätzliche Zeilen für andere Clients, siehe unten
- Chatliste nach Netzen oder in eigenen Ordnern über alle Netze, mit angehefteten Chats, siehe unten
- Schnellzugriff mit Strg+K zu Channels, Nutzern und Befehlen, Suche im gesamten Verlauf mit Strg+F
- Alle Tastenkürzel frei belegbar unter Einstellungen, auch eigene für Befehle und Skript-Aliase
- Emoji-Auswahl mit deutschen Namen, mehrzeilige Eingabe mit Umschalt+Enter, Vorschläge nach `/`, `@`, `#` und `:`
- Tab-Vervollständigung, Eingabeverlauf mit Pfeiltasten, klassische Befehle (`/help`)
- Alle Befehle aus RFC 2812 außer `SERVICE`, das Dienste statt Chat-Clients nutzen, mit Antworten und Fehlermeldungen auf Deutsch

`IrcClient.Core` enthält das Protokoll ohne Oberfläche, `IrcClient.Scripting` die Skriptsprachen und `IrcClient` die Uno-App.

## DCC

DCC verbindet zwei Rechner direkt, ohne den IRC-Server. Jede Anfrage muss man selbst annehmen. Die Gegenseite sieht dabei die eigene IP-Adresse, und die Übertragung ist nicht verschlüsselt.

- Ohne freigegebenen Port bietet der Client passives DCC an, dann muss die Gegenseite erreichbar sein.
- Mit eigenem Port kann sich jeder dort melden. Passt die Adresse nicht erkennbar zum Nick, fragt der Client vor der Verbindung nach.
- Unter Windows sind empfangene Dateien als aus dem Internet gekennzeichnet, damit SmartScreen davor warnen kann.
- Sind beide hinter einem Router, muss mindestens eine Seite dort einen Port freigeben und in den Einstellungen eintragen.
- Abgebrochene Downloads bleiben als `.teil`-Datei im Download-Ordner. Bietet derselbe Nick die Datei erneut an, geht es dort weiter (`DCC RESUME`).

## Eigene Funktionen im Text

Eigene Funktionen schicken klassischen Clients nie zusätzliche Zeilen. Eine Antwort ist eine gewöhnliche Nachricht mit kurzem Zitat, die jeder IRC-Client lesbar anzeigt:

```
↩ anna "Guten Morgen zusammen!": Hallo!
```

- Das Zitat ist der Anfang der Nachricht, höchstens 30 Zeichen, ohne Farben. Anführungszeichen darin werden zu `'`.
- Zugeordnet wird die neueste passende Nachricht dieser Person.
- Reaktionen gehen nie in den Channel, sondern als `NOTICE` an die Person, die die Nachricht geschrieben hat. In einem klassischen Client steht dort eine Zeile wie `[#channel] 👍 → "Guten Morgen zusammen!"`, das Zurücknehmen erzeugt keine weitere.
- Dieser Client zeigt die Zeile direkt unter der Nachricht an. Erkannte Nutzer bekommen Reaktionen als CTCP und sehen sie unter der Nachricht: `REACTION #channel +👍 anna "Guten Morgen zusammen!"`, zum Zurücknehmen mit `-`. Das gilt für bis zu fünf Personen im Channel, mehr bremsen viele Server als Flut.
- Wer diesen Client nutzt, verrät eine Antwort oder eine Reaktion. Eine Reaktion fragt niemanden per `CTCP VERSION` ab, denn viele klassische Clients zeigen so eine Anfrage an. Wer noch nichts davon geschickt hat, sieht fremde Reaktionen deshalb nicht. Selbst abfragen kannst du jederzeit über „Version abfragen“ im Menü einer Person.
- In den Einstellungen lässt sich beides abschalten.

## Mehrere Chats gleichzeitig

- Strg+Klick in der Chatliste oder der Rechtsklick öffnet einen Chat neben dem aktuellen, bis zu vier nebeneinander. Jede Ansicht hat ihr eigenes Eingabefeld. Die Nutzerliste gehört zur Ansicht, in der du gerade arbeitest.
- Per Rechtsklick bekommt ein Chat auch ein eigenes Fenster. Schließt du es, bleibt der Chat in der Liste.
- Ein Chat ist immer nur an einer Stelle offen. Wählst du ihn noch einmal, springt der Fokus dorthin.

## Ordner und Angeheftetes

Der Ordnerknopf über der Chatliste schaltet zwischen „Nach Netzen“ und „In Ordnern“ um. In der Ordneransicht stehen oben die angehefteten Chats, darunter die eigenen Ordner, dann alles Übrige nach Netzen.

- Rechtsklick auf einen Chat: anheften, in einen Ordner legen, nach oben oder unten schieben.
- Rechtsklick auf eine Überschrift: nach Name sortieren, Ordner verschieben, umbenennen oder löschen. Die Chats eines gelöschten Ordners bleiben offen.
- Ein Ordner merkt sich seine Chats auch, wenn sie gerade geschlossen oder nicht verbunden sind. Die Ordner stecken in den Einstellungen und damit auch in der Sicherung.

## Verlauf, Benachrichtigungen und Merkliste

- Wer Channels betritt oder verlässt, steht zusammengefasst in einer Zeile. Ein Klick zeigt alle Einzelheiten. In den Einstellungen gibt es auch einzelne Meldungen oder gar keine. Das Log enthält immer jede Meldung einzeln, außer bei „Nicht anzeigen“.
- Stichwörter zählen wie der eigene Nick als Erwähnung, aber nur als ganze Wörter. In der Ruhezeit gibt es weder Meldungen noch Töne.
- Per Rechtsklick in der Chatliste meldet sich ein Chat bei jeder Nachricht, nur bei Erwähnungen oder gar nicht.
- Die Glocke öffnet den Posteingang (bis zu 300 Einträge) und die Lesezeichen (bis zu 2000). Im Posteingang stehen Erwähnungen, Antworten und private Nachrichten aus allen Netzen. Jeder private Chat hat dort einen Eintrag, der zur ersten ungelesenen Nachricht springt. Die Zahl an der Glocke zählt Ungelesenes, stumme Chats zählen nicht mit.
- Lesezeichen setzt der Stern an einer Nachricht. Ohne Logs merkt sich der Client den Posteingang nur bis zum Beenden, und verschlüsselte Nachrichten stehen dort nur mit Text auf der Platte, wenn auch verschlüsselte Chats gespeichert werden.
- Notizen zu Nicks gibt es per Rechtsklick auf die Person.
- All das bleibt auf dem eigenen Rechner.

## Medienübersicht

- Der Knopf mit dem Bild im Kopf eines Channels zeigt alle Bilder, Videos, Links und Dateien daraus, neueste zuerst. Er ist auch über Strg+K erreichbar.
- Quelle sind der offene Chat und die Logs des Channels. Jeder Link steht einmal da, mit der neuesten Nennung. „Dateien“ sind Links auf Dateien wie ZIP oder PDF, nicht DCC-Übertragungen.
- Von selbst lädt die Übersicht nur von Seiten auf der Whitelist, auch wenn die Vorschau im Chat auf „Immer“ steht. Sonst lädt eine Kachel erst nach Klick auf „Vorschau laden“. Ist die Vorschau aus oder die Art abgewählt, gibt es nur eine Liste ohne Abrufe.
- Über die Sprechblase an jedem Eintrag geht es zur Nachricht.

## Bouncer (ZNC, soju)

Ein Bouncer bleibt für dich mit dem Netz verbunden und liefert beim nächsten Verbinden nach, was du verpasst hast. Pro Netz legst du einen Servereintrag an, mit Adresse und Port des Bouncers:

- **ZNC:** bei „Serverpasswort“ `benutzer/netz:passwort`.
- **soju:** bei „Konto“ `benutzer/netz@gerät`, dazu das Kontopasswort (SASL).

Channels und NickServ verwaltet der Bouncer, beides muss im Client nicht eingetragen sein.

- Nachgelieferte Nachrichten stehen mit ihrer ursprünglichen Zeit im Verlauf (IRCv3 `server-time`). Sie melden sich nicht als Benachrichtigung und starten keine Skripte, CTCP-Antworten oder DCC-Angebote.
- Nachrichten, die du selbst von einem anderen Gerät in Channels schreibst, erscheinen als deine. Private Nachrichten, die du dort geschrieben hast, fehlen ohne das Modul unten.
- Ende-zu-Ende-verschlüsselte Nachrichten aus der Zeit ohne Verbindung lassen sich nicht lesen.
- ZNC hebt je Channel nur 50 Zeilen auf, wenn du den Puffer nicht vergrößerst.

Geprüft mit ZNC 1.9.0, nicht mit soju.

### Gemeinsamer Lesestand (ZNC-Modul)

Mit dem Modul [`znc/modernirc.py`](znc/modernirc.py) ist auf allen Geräten gelesen, was du auf einem gelesen hast, und eigene private Nachrichten erscheinen auch auf den anderen.

1. `modernirc.py` auf dem Rechner mit ZNC nach `~/.znc/modules/` kopieren (im Container unten ist es schon dabei).
2. Einmal `/msg *status LoadMod modpython` (braucht ZNC mit Python-Unterstützung, unter Debian das Paket `znc-python`).
3. Je Netz `/msg *status LoadMod --type=network modernirc`.

Das Modul speichert auf dem Bouncer je Netz den Lesestand, höchstens 100 eigene private Nachrichten der letzten 24 Stunden und das Archiv. Nachrichten an Dienste wie NickServ und verschlüsselte Nachrichten speichert es nicht. Andere Clients merken davon nichts.

### Langzeitarchiv

Dasselbe Modul schreibt Nachrichten aus Channels und privaten Chats in eine SQLite-Datei, je Nutzer und Netz (`users/<nutzer>/networks/<netz>/moddata/modernirc/archive.db` im ZNC-Datenordner). Die Suche im Client (Strg+F) zeigt diese Treffer mit dem Vermerk „Archiv“, ein Klick zeigt die Zeilen davor und danach. Wer in einem Channel oder privaten Chat ganz nach oben scrollt (Mausrad), bekommt Älteres nachgeladen. Beitritte und Themen werden nicht archiviert.

Das Archiv ist an, sobald das Modul geladen ist, und behält alles. Einstellen lässt es sich aus dem Client:

| Befehl | Wirkung |
|---|---|
| `/msg *modernirc status` | Anzahl, ältester Eintrag, Einstellungen |
| `/msg *modernirc keep 90` | nur die letzten 90 Tage behalten, `keep 0` alles |
| `/msg *modernirc exclude #channel` | diesen Channel oder Nick nicht mehr mitschreiben, `include` hebt das auf |
| `/msg *modernirc off` / `on` | Archiv aus und wieder an |

Wer den Server verwaltet, kann die Archive aller Nutzer lesen. Netze, in denen manche noch Latin-1 schreiben, brauchen in ZNC eine Ersatzkodierung, sonst gehen deren Umlaute verloren: `/msg *status LoadMod controlpanel`, dann `/msg *controlpanel SetNetwork Encoding $me $net ^ISO-8859-15`.

### ZNC als Container

Unter [`znc/`](znc/) liegen `Dockerfile` und `compose.yml` für ZNC mit dem Modul, ohne Compiler (rund 50 MB komprimiert):

```sh
cd znc
docker compose build
docker compose run --rm znc --makeconf   # Nutzer, Passwort, Port und Netz anlegen
docker compose up -d
```

Danach wie oben `modpython` und je Netz `modernirc` laden. Der Container nutzt das Netzwerk des Rechners, damit ZNC dessen Adressen als Vhost verwenden kann (`/msg *status SetBindHost <Adresse>`).

## Verschlüsselte Privatchats

- Das offene Schloss oben im privaten Chat bietet der anderen Person Verschlüsselung an. Erst wenn sie zustimmt, geht es los. Der Client fragt vorher per CTCP VERSION, ob sie ihn auch nutzt, klassische Clients bekommen also nie unlesbaren Text.
- Solange der Aufbau läuft oder nachdem die Verschlüsselung abgebrochen ist, wird nichts gesendet, bis du neu startest oder ausdrücklich unverschlüsselt weiterschreibst. Das gilt auch, wenn du eine neue Anfrage in einem verschlüsselten Chat ablehnst.
- Netz und Nicks gehören zum Verbindungsaufbau, damit niemand eine Anfrage unter seinem Namen weiterreichen kann. Ändert sich ein Nick mitten im Aufbau, muss man neu anfragen.
- „Überprüfen“ zeigt eine Sicherheitsnummer. Sehen beide dieselbe, sitzt niemand dazwischen. Ändert sich später der Schlüssel zu einem Nick, warnt der Client und sendet erst nach deiner Bestätigung.
- Der Server sieht weiterhin, wer wann mit wem schreibt und wie lang die Nachrichten sind. DCC, also auch Dateien, ist nicht verschlüsselt.
- Verschlüsselte Nachrichten stehen ohne die passende Einstellung nicht im Log und nicht im Text von Benachrichtigungen, und Vorschauen laden nur auf Klick. Vor einem Lesezeichen fragt der Client nach, weil es lesbar gespeichert wird. Skripte sehen den lesbaren Text.
- Verfahren: Noise_XX_25519_ChaChaPoly_SHA256 mit [Noise.NET](https://github.com/Metalnem/noise) und libsodium, jede Verbindung bekommt neue Schlüssel. Noise.NET ist seit 2018 unverändert, und eine unabhängige Prüfung dieses Clients gab es bisher nicht. Der eigene Schlüssel liegt in `schluessel.json` im Einstellungsordner.

## Passwörter

- Der Client speichert Passwörter nur, wenn du es für ein Netz einschaltest, und dann im Passwortspeicher des Systems: unter Windows in der Anmeldeinformationsverwaltung, unter Linux im Schlüsselbund (libsecret mit GNOME Keyring oder KWallet). In den Einstellungen und in Sicherungen stehen sie nie. Gibt es keinen solchen Speicher, geht das Speichern nicht.
- Ein gespeichertes Passwort gilt nur für den Server, für den du es eingegeben hast, und ohne TLS nur nach deiner Zustimmung. Schaltest du das Speichern ab oder entfernst das Netz, wird es gelöscht.
- Andere Programme und Skripte, die unter deinem Benutzerkonto laufen, können den Passwortspeicher meist ebenfalls lesen.
- Ohne TLS fragt der Client nach, bevor er ein Passwort sendet.
- Geht SASL nicht, schickt er das Passwort nur an Dienste, die du für das Netz eingerichtet hast, siehe unten.
- Von Nachrichten an NickServ, an eingerichtete Dienste und an Adressen wie `Q@CServe.quakenet.org` zeigen Fenster und Log nur das erste Wort.

## Dienste und Regeln nach dem Verbinden

Im Verbindungsdialog hat jedes Netz unter „Nach dem Verbinden“ eine Liste von Regeln, die der Reihe nach laufen, auch nach einem Reconnect. NickServ ist eine davon und lässt sich weglassen.

- Vorlagen gibt es für NickServ, Q (QuakeNet), X (Undernet) und AuthServ (GameSurge). „Eigener Dienst“ schickt eine Nachricht an einen beliebigen Empfänger, „Eigener Befehl“ führt eine Zeile wie `/mode $me +i` aus. Regeln aus anderen Netzen lassen sich übernehmen.
- Platzhalter: `$me` ist der eigene Nick, `$konto` das Konto (sonst der Nick), `$passwort` das Kontopasswort. `[$konto]` entfällt, wenn kein Konto eingetragen ist.
- Regeln laufen vor oder nach dem Betreten der Channels, auf Wunsch mit einer Pause danach. So kennt der Dienst dich schon, wenn du einen Channel betrittst.
- Regeln mit `$passwort` brauchen ein eingegebenes oder gespeichertes Passwort. Beim automatischen Verbinden laufen sie also nur, wenn du es gespeichert hast. Nach einer Anmeldung per SASL sind sie unnötig und werden übersprungen. In Befehlen geht `$passwort` nur mit `/raw`, z. B. `/raw AUTH $konto $passwort`.
- Trag Dienste möglichst mit Server ein (`Q@CServe.quakenet.org`). Einen Nick ohne Server kann in Netzen ohne diesen Dienst jeder tragen und so das Passwort bekommen.

## Channels moderieren

- Knopf „Channel“ oben im Chat (oder Rechtsklick auf einen Channel, dann „Channel verwalten“): Topic, Modi, Schlüssel, Höchstzahl und Bannliste in einem Fenster. Ohne Operator-Rechte lässt sich alles nur ansehen, außer dem Topic in Channels ohne +t.
- Der automatische Schutz ist aus, bis du ihn für einen Channel einschaltest. Er wirft Leute raus, die zu schnell schreiben, auf Wunsch mit befristetem Bann auf den Host, oder schließt den Channel nach einer Join-Welle vorübergehend (`+i`). Rückkehrer nach einem Netsplit zählen nicht als Welle.
- Er läuft nur, solange der Client offen ist und du Operator bist. Beendest du ihn vorher, bleiben Bann und `+i` bestehen, bis sie jemand aufhebt. Teilen sich viele Leute einen Host, etwa bei Webchats, trifft ein Bann alle.

## Sicherung

- „Einstellungen“, dann „Sichern oder einlesen“: Netze, Einstellungen, Themes, Skripte, Notizen, Lesezeichen und die Whitelist der Vorschau in einer ZIP-Datei. Passwörter sind nie dabei, auch gespeicherte nicht. Logs, Posteingang und der Schlüssel für verschlüsselte Chats sind absichtlich nicht dabei.
- Eingelesen wird beim nächsten Start, der bisherige Stand liegt danach im Ordner `sicherungen`. Download-Ordner, DCC-Angaben und Updatequelle bleiben die des jeweiligen Rechners.
- Skripte aus einer fremden Sicherung können auf deine Dateien zugreifen, und Regeln können dein Passwort an andere schicken. Lies also nur eigene ein.

## Vorschau

Unter einer Nachricht erscheint eine Vorschau zum ersten Link: Bild, Video oder Karte mit Titel und Beschreibung. Ein Klick öffnet Bilder und Videos groß, YouTube und Webseiten im Browser.

Führt der Link zu einem Text (Code, Markdown, Protokoll, etwa bei dpaste.com oder Zipline), zeigt die Karte die ersten zehn Zeilen, Code farbig und Markdown formatiert. Ein Klick zeigt den ganzen Text mit „Kopieren“ und „Im Browser öffnen“. Geladen werden höchstens 256 KB, Bilder in Markdown nie. Für die Whitelist zählen Texte zu den Webseiten, abschalten lassen sie sich getrennt.

- Wer eine Vorschau lädt, verrät dem Server hinter dem Link seine IP-Adresse. Deshalb lädt der Client nur bei Seiten auf der Whitelist von selbst, sonst nach einem Klick. In den Einstellungen lässt sich das ändern. Dort lässt sich die Vorschau auch ganz oder getrennt für Bilder, Videos und Webseiten ausschalten.
- Adressen im eigenen Netz ruft die Vorschau nie ab, auch nicht beim Abspielen von Videos. Größe, Zeit und Bildmaße sind begrenzt.
- Unter Windows liegt die Videobibliothek bei, unter Linux muss VLC installiert sein.

### Whitelist

Die Whitelist steht in `vorschau-whitelist.yaml` im Einstellungsordner, unter Windows `%LocalAppData%\ModernIrcClient`, unter Linux `~/.local/share/ModernIrcClient`. Der Programmordner wird bei jedem Update ersetzt, dieser Ordner nicht. Beim ersten Start stehen bekannte Dienste wie YouTube, Imgur und Wikipedia darin.

```yaml
whitelist:
  - imgur.com                       # alles, auch von Unterdomains
  - example.org: [bilder, videos]   # nur diese Arten, möglich sind bilder, videos und webseiten
  - werbung.example.org: []         # nie von selbst, auch wenn example.org eingetragen ist
```

- „Einstellungen“, dann „Whitelist bearbeiten“: Seiten hinzufügen, entfernen und je Art freigeben. Rechtsklick auf „Vorschau laden“ im Chat setzt die Seite direkt auf die Liste.
- „Importieren“ nimmt die Einträge einer anderen Datei dazu und zeigt vorher, was neu ist. Entfernt wird dabei nichts. Fehlt der Dateidialog, geht auch der volle Pfad im Eingabefeld. Zum Weitergeben reicht die Datei selbst.
- Änderungen aus einem Editor gelten ohne Neustart für neue Nachrichten. Speichert der Client, bleiben Kommentare und Reihenfolge erhalten. Unbrauchbare Einträge übergeht er und nennt sie im Dialog. Ist die ganze Datei beschädigt, lädt nichts von selbst.
- Der Eintrag gilt nur für `https`-Links, und auch Weiterleitungen müssen zu eingetragenen Seiten führen.
- Bringt eine neue Version weitere Dienste mit, ergänzt „Standardliste ergänzen“ sie. Von selbst ändert ein Update die Datei nicht.

## Themes

In den Einstellungen stehen fertige Themes zur Wahl, darunter mIRC Klassik, Nord, Dracula und Hoher Kontrast. Neben der Auswahl öffnet „Bearbeiten …“ den Theme-Editor: Farben, Schriftart und Schriftgröße des Chats ändern sich sofort, mitgelieferte Themes werden als eigene Kopie gespeichert. Jede `.json`-Datei im Theme-Ordner erscheint in der Auswahl und lässt sich auch von Hand bearbeiten. Pflicht sind nur `background` und `text`, außerdem gibt es `name`, `panel`, `accent`, `link`, `mention`, `nicks`, `font` und `fontSize`. Überschreibt der Editor eine Datei, bleibt der alte Inhalt als `.alt` daneben. Zu schwache Text-, Link- und Nickfarben macht der Client automatisch lesbar.

## Installation und Updates

Der GitHub-Build erzeugt einen Installer für Windows (`Setup.exe`, ohne Administratorrechte) und ein AppImage für Linux. Die installierte Version sucht beim Start und alle sechs Stunden nach Updates, lädt sie im Hintergrund und installiert sie beim Neustart oder Beenden. In den Einstellungen lässt sich das abschalten. Versionen entstehen nicht bei jedem Merge, sondern erst, wenn jemand testen will: auf GitHub unter Actions > Build mit „Run workflow“ auf `main` starten (dauert einige Minuten). Pull Requests werden unter Linux getestet und kompiliert; Windows-Start und Update-Test laufen erst im Test-Build.

- Jede so gebaute Version erscheint als [Release](https://github.com/diKsens/modern-irc-client/releases) mit Installern und Update-Dateien. Von dort holt sich der Client seine Updates.
- Ein Tag wie `v1.0.0` baut und veröffentlicht ebenso: `git tag v1.0.0 && git push origin v1.0.0`. Test-Builds zählen als `0.1.N`. Ein Tag setzt man deshalb erst ab `v1.0.0`, sonst liegt er unter schon installierten Versionen.
- `UpdateSource` in der `settings.json` nimmt einen Ordner oder eine HTTPS-Adresse als andere Quelle.
- Der Installer ist nicht signiert, deshalb warnt Windows beim ersten Start.

## Starten

Benötigt das .NET 10 SDK.

```
dotnet run --project IrcClient -f net10.0-desktop
```

Mit `-- --bench` misst der Prototyp das Scrollen in 50.000 Zeilen und beendet sich danach.

## Pakete

Version und Prüfsumme aller Pakete von Protokollkern, Skripten und Tests stehen in `packages.lock.json`. Nach einer Änderung `dotnet restore` ausführen und die Dateien mit einchecken, sonst bricht der GitHub-Build ab. Dependabot schlägt wöchentlich neue Versionen vor.

## Tests

```
dotnet test IrcClient.Core.Tests
```

Ist `IRC_TEST_SERVER` gesetzt (z. B. `127.0.0.1:6667`), läuft zusätzlich ein Test gegen einen echten Server. Den Passwortspeicher prüfen die Tests unter Windows immer, unter Linux nur mit `IRC_TEST_KEYRING=1` und laufendem Schlüsselbund.

## Erkenntnisse aus dem Prototyp

- **Chatverlauf mit `ItemsRepeater`, nicht `ListView`.** `ListView.ScrollIntoView` fror bei 50.000 Zeilen ein (Uno 7.0.22).
- **TLS** läuft über `SslStream`. Zertifikat und Hostname werden gegen den Zertifikatsspeicher des Systems geprüft.
- **Zeilenhöhen sind geschätzt.** Die Gesamthöhe ändert sich beim Scrollen, deshalb entscheidet die Scrollrichtung über das Mitscrollen.

## Lizenz

© 2026 diKsens. Modern IRC Client steht unter der GNU General Public License Version 3, siehe [LICENSE](LICENSE). Er wird ohne jede Gewährleistung bereitgestellt; Einzelheiten und Haftungsausschluss stehen in den Abschnitten 15 und 16 der Lizenz. Für mitgelieferte Bibliotheken gelten deren eigene Lizenzen, siehe [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
