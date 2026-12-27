# Bedienung

[English](en/USAGE.md) · [Zurück zur Übersicht](../README.de.md)

## Antworten und Reaktionen

Antworten und Reaktionen schicken klassischen Clients nie zusätzliche Zeilen. Eine Antwort ist eine gewöhnliche Nachricht mit kurzem Zitat, die jeder IRC-Client lesbar anzeigt:

```
↩ anna "Guten Morgen zusammen!": Hallo!
```

- Das Zitat ist der Anfang der Nachricht, höchstens 30 Zeichen, ohne Farben. Anführungszeichen darin werden zu `'`.
- Zugeordnet wird die neueste passende Nachricht dieser Person.
- Reaktionen gehen nie in den Channel, sondern als `NOTICE` an die Person, die die Nachricht geschrieben hat. In einem klassischen Client steht dort eine Zeile wie `[#channel] 👍 → "Guten Morgen zusammen!"`, das Zurücknehmen erzeugt keine weitere.
- Dieser Client zeigt die Zeile direkt unter der Nachricht an. Erkannte Nutzer bekommen Reaktionen als CTCP und sehen sie unter der Nachricht: `REACTION #channel +👍 anna "Guten Morgen zusammen!"`, zum Zurücknehmen mit `-`. Das gilt für bis zu fünf Personen im Channel, mehr bremsen viele Server als Flut.
- Wer diesen Client nutzt, verrät eine Antwort oder eine Reaktion. Eine Reaktion fragt niemanden per `CTCP VERSION` ab, denn viele klassische Clients zeigen so eine Anfrage an. Wer noch nichts davon geschickt hat, sieht fremde Reaktionen deshalb nicht. Selbst abfragen kannst du jederzeit über „Version abfragen“ im Menü einer Person.
- In den Einstellungen lässt sich beides abschalten.

## IRCv3

Beim Verbinden fragt der Client den Server, was er kann, und schaltet nur das ein. Ohne IRCv3 bleibt alles bei RFC 2812.

- **Antworten und Reaktionen:** Antworten anderer IRCv3-Clients zeigen das Zitat, ihre Reaktionen stehen unter der Nachricht. Deine Antwort trägt zusätzlich das Antwort-Tag.
- **Reaktionen für alle:** Kann das Netz `message-tags`, sehen alle mit einem IRCv3-Client deine Reaktion unter der Nachricht. Die angesprochene Person bekommt zusätzlich die lesbare NOTICE, solange nicht bekannt ist, dass ihr Client Tags zeigt.\n- **Verlauf und Lesestand:** Kann der Server `draft/chathistory` (z. B. soju, Ergo, modern-irc-bouncer), holt der Client nach dem Beitreten und Neuverbinden das Verpasste, findet private Chats mit neuen Nachrichten und lädt beim Hochscrollen Älteres. Mit `draft/read-marker` gilt auf allen Geräten als gelesen, was du auf einem gelesen hast.\n- **Zurückziehen:** Bietet der Server `draft/message-redaction`, kannst du eigene Nachrichten zurückziehen, als Operator auch fremde. Klassische Clients sehen sie weiterhin, und was schon im Log, Posteingang oder in Lesezeichen steht, bleibt dort. Nachträglich bearbeiten geht nicht, dafür hat IRCv3 noch nichts.\n- **Tipp-Anzeige:** Wer gerade schreibt, steht über dem Eingabefeld. Dass du schreibst, sehen andere erst, wenn du es in den Einstellungen einschaltest.
- **Nutzerliste:** Abwesende sind blasser, beim Überfahren steht das Benutzerkonto.
- **Eigene Nachrichten:** Mit `echo-message` bekommen sie die Kennung des Servers, so können andere auf sie antworten und reagieren.
- **Freunde:** Kann der Server `MONITOR`, meldet er sofort, wer kommt und geht.
- **Verschlüsselung erzwingen (`sts`):** Verlangt ein Server TLS, baut der Client neu verschlüsselt auf und merkt sich das.
- Außerdem: SASL, `server-time`, Bot-Kennzeichen, Einladungen für andere, lesbare Server-Meldungen (`FAIL`, `WARN`, `NOTE`).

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

## DCC

DCC verbindet zwei Rechner direkt, ohne den IRC-Server. Jede Anfrage muss man selbst annehmen. Die Gegenseite sieht dabei die eigene IP-Adresse, und die Übertragung ist nicht verschlüsselt.

- Ohne freigegebenen Port bietet der Client passives DCC an, dann muss die Gegenseite erreichbar sein.
- Mit eigenem Port kann sich jeder dort melden. Passt die Adresse nicht erkennbar zum Nick, fragt der Client vor der Verbindung nach.
- Unter Windows sind empfangene Dateien als aus dem Internet gekennzeichnet, damit SmartScreen davor warnen kann.
- Sind beide hinter einem Router, muss mindestens eine Seite dort einen Port freigeben und in den Einstellungen eintragen.
- Abgebrochene Downloads bleiben als `.teil`-Datei im Download-Ordner. Bietet derselbe Nick die Datei erneut an, geht es dort weiter (`DCC RESUME`).

## Channels moderieren

- Knopf „Channel“ oben im Chat (oder Rechtsklick auf einen Channel, dann „Channel verwalten“): Topic, Modi, Schlüssel, Höchstzahl und Bannliste in einem Fenster. Ohne Operator-Rechte lässt sich alles nur ansehen, außer dem Topic in Channels ohne +t.
- Der automatische Schutz ist aus, bis du ihn für einen Channel einschaltest. Er wirft Leute raus, die zu schnell schreiben, auf Wunsch mit befristetem Bann auf den Host, oder schließt den Channel nach einer Join-Welle vorübergehend (`+i`). Rückkehrer nach einem Netsplit zählen nicht als Welle.
- Er läuft nur, solange der Client offen ist und du Operator bist. Beendest du ihn vorher, bleiben Bann und `+i` bestehen, bis sie jemand aufhebt. Teilen sich viele Leute einen Host, etwa bei Webchats, trifft ein Bann alle.

## NickServ, ChanServ und Q

Rechtsklick auf das Netz oder auf einen Channel öffnet die Dienste als Fenster, im QuakeNet für Q, sonst für NickServ und ChanServ. Aus „Channel verwalten“ führt ein Knopf dorthin, etwa um sich Op zu holen.

- NickServ: anmelden, Nick zurückholen, Konto registrieren, Passwort und E-Mail ändern, Zertifikat eintragen, Konto löschen.
- ChanServ: Op holen, Zugriffsrechte, Banns, Topic und Einstellungen, Channel registrieren, Gründer übertragen, löschen.
- Q: anmelden und Konto, Rechte (CHANLEV), Banns, Channel-Flags, Modi und Begrüßung.

Die Antworten des Dienstes stehen im selben Fenster. Was sich schlecht zurücknehmen lässt, fragt vorher nach. Passwörter werden nicht angezeigt oder mitgeschrieben. Von selbst sendet das Fenster nichts. Die Befehle für NickServ und ChanServ sind die von Libera.Chat (Atheme), andere Netze weichen teils ab.

## Themes

In den Einstellungen stehen fertige Themes zur Wahl, darunter mIRC Klassik, Nord, Dracula und Hoher Kontrast. Neben der Auswahl öffnet „Bearbeiten …“ den Theme-Editor: Farben, Schriftart und Schriftgröße des Chats ändern sich sofort, mitgelieferte Themes werden als eigene Kopie gespeichert. Jede `.json`-Datei im Theme-Ordner erscheint in der Auswahl und lässt sich auch von Hand bearbeiten. Pflicht sind nur `background` und `text`, außerdem gibt es `name`, `panel`, `accent`, `link`, `mention`, `nicks`, `font` und `fontSize`. Überschreibt der Editor eine Datei, bleibt der alte Inhalt als `.alt` daneben. Zu schwache Text-, Link- und Nickfarben macht der Client automatisch lesbar.

## Sicherung

- „Einstellungen“, dann „Sichern oder einlesen“: Netze, Einstellungen, Themes, Skripte, Notizen, Lesezeichen und die Whitelist der Vorschau in einer ZIP-Datei. Passwörter sind nie dabei, auch gespeicherte nicht. Logs, Posteingang und der Schlüssel für verschlüsselte Chats sind absichtlich nicht dabei.
- Eingelesen wird beim nächsten Start, der bisherige Stand liegt danach im Ordner `sicherungen`. Download-Ordner, DCC-Angaben und Updatequelle bleiben die des jeweiligen Rechners.
- Skripte aus einer fremden Sicherung können auf deine Dateien zugreifen, und Regeln können dein Passwort an andere schicken. Lies also nur eigene ein.

## Fehlerbericht

Wenn etwas nicht klappt: Einstellungen > Programm > **Fehlerbericht**. Du siehst den ganzen Bericht, bevor du ihn kopierst oder speicherst. Von selbst wird nichts gesendet.

Drin stehen Version, System, die wichtigsten Schalter, Angaben zu den Verbindungen und die letzten Fehler. Nicht drin sind Chats, Nicks, Channelnamen, Passwörter und eigene Serveradressen. Nach einem unerwarteten Fehler zeigt der Client den Bericht beim nächsten Start einmal von selbst.

## Updates

Die installierte Version sucht beim Start und alle sechs Stunden nach Updates, lädt sie im Hintergrund und installiert sie beim Neustart oder Beenden. In den Einstellungen lässt sich das abschalten. `UpdateSource` in der `settings.json` nimmt einen Ordner oder eine HTTPS-Adresse als andere Quelle.
