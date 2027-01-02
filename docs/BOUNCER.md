# Bouncer (modern-irc-bouncer, ZNC, soju)

[English](en/BOUNCER.md) · [Zurück zur Übersicht](../README.de.md)

Ein Bouncer bleibt für dich mit dem Netz verbunden und liefert beim nächsten Verbinden nach, was du verpasst hast.

## Unser eigener Bouncer

Unser eigener Bouncer, [modern-irc-bouncer](https://github.com/diKsens/modern-irc-bouncer/blob/main/README.de.md), ist noch in einem frühen Stand. Bei ihm öffnet ein Rechtsklick auf das Netz in der Seitenleiste „Bouncer verwalten …“:

- **Netze:** hinzufügen, ändern, entfernen, neu verbinden, Ersatzserver, Channels, Auto-OP und Abwesenheit. Neue Netze und Serveradressen legt nur der Admin des Bouncers fest, alle anderen wählen aus dessen Netzen und geben eigenen Nick, Passwort und Channels an. Gespeicherte Passwörter werden nie angezeigt, nur ersetzt oder gelöscht.
- **Geräte:** gekoppelte Geräte ansehen, sperren und Codes für neue erzeugen.
- **Dateien:** von wem der Bouncer Dateien annimmt, während kein Gerät verbunden ist.
- **Skripte:** Jeder kann Skripte für sich starten, anhalten und neu laden. Hochladen (eine Datei vom Rechner oder eines der eigenen Skripte), Anlegen, Bearbeiten und Löschen kann nur der Admin, weil Skripte mit den Rechten des Bouncers laufen. Hochgeladene Skripte stehen allen Nutzern zur Wahl und bleiben angehalten, bis man sie startet. Admin wird man auf dem Server mit `modern-irc-bouncer admin bouncer.json <nutzer> on`.

Jedes angemeldete Gerät darf den Bouncer verwalten.

## ZNC und soju

Pro Netz legst du einen Servereintrag an, mit Adresse und Port des Bouncers:

- **ZNC:** bei „Serverpasswort“ `benutzer/netz:passwort`.
- **soju:** bei „Konto“ `benutzer/netz@gerät`, dazu das Kontopasswort (SASL).

Channels und NickServ verwaltet der Bouncer, beides muss im Client nicht eingetragen sein.

- Nachgelieferte Nachrichten stehen mit ihrer ursprünglichen Zeit im Verlauf (IRCv3 `server-time`). Sie melden sich nicht als Benachrichtigung und starten keine Skripte, CTCP-Antworten oder DCC-Angebote.
- Nachrichten, die du selbst von einem anderen Gerät in Channels schreibst, erscheinen als deine. Private Nachrichten, die du dort geschrieben hast, fehlen ohne das Modul unten.
- Ende-zu-Ende-verschlüsselte Nachrichten aus der Zeit ohne Verbindung lassen sich nicht lesen.
- ZNC hebt je Channel nur 50 Zeilen auf, wenn du den Puffer nicht vergrößerst.

Geprüft mit ZNC, nicht mit soju.

## Gemeinsamer Lesestand (ZNC-Modul)

Mit dem Modul [`znc/modernirc.py`](../znc/modernirc.py) ist auf allen Geräten gelesen, was du auf einem gelesen hast, und eigene private Nachrichten erscheinen auch auf den anderen.

1. `modernirc.py` auf dem Rechner mit ZNC nach `~/.znc/modules/` kopieren (im Container unten ist es schon dabei).
2. Einmal `/msg *status LoadMod modpython` (braucht ZNC mit Python-Unterstützung, unter Debian das Paket `znc-python`).
3. Je Netz `/msg *status LoadMod --type=network modernirc`.

Das Modul speichert auf dem Bouncer je Netz den Lesestand, höchstens 100 eigene private Nachrichten der letzten 24 Stunden und das Archiv. Nachrichten an Dienste wie NickServ und verschlüsselte Nachrichten speichert es nicht. Andere Clients merken davon nichts.

## Langzeitarchiv

Dasselbe Modul schreibt Nachrichten aus Channels und privaten Chats in eine SQLite-Datei, je Nutzer und Netz (`users/<nutzer>/networks/<netz>/moddata/modernirc/archive.db` im ZNC-Datenordner). Die Suche im Client (Strg+F) zeigt diese Treffer mit dem Vermerk „Archiv“, ein Klick zeigt die Zeilen davor und danach. Wer in einem Channel oder privaten Chat ganz nach oben scrollt (Mausrad), bekommt Älteres nachgeladen. Beitritte und Themen werden nicht archiviert.

Das Archiv ist an, sobald das Modul geladen ist, und behält alles. Einstellen lässt es sich aus dem Client:

| Befehl | Wirkung |
|---|---|
| `/msg *modernirc status` | Anzahl, ältester Eintrag, Einstellungen |
| `/msg *modernirc keep 90` | nur die letzten 90 Tage behalten, `keep 0` alles |
| `/msg *modernirc exclude #channel` | diesen Channel oder Nick nicht mehr mitschreiben, `include` hebt das auf |
| `/msg *modernirc off` / `on` | Archiv aus und wieder an |

Wer den Server verwaltet, kann die Archive aller Nutzer lesen. Netze, in denen manche noch Latin-1 schreiben, brauchen in ZNC eine Ersatzkodierung, sonst gehen deren Umlaute verloren: `/msg *status LoadMod controlpanel`, dann `/msg *controlpanel SetNetwork Encoding $me $net ^ISO-8859-15`.

## ZNC als Container

Unter [`znc/`](../znc/) liegen `Dockerfile` und `compose.yml` für ZNC mit dem Modul, ohne Compiler (rund 50 MB komprimiert):

```sh
cd znc
docker compose build
docker compose run --rm znc --makeconf   # Nutzer, Passwort, Port und Netz anlegen
docker compose up -d
```

Danach wie oben `modpython` und je Netz `modernirc` laden. Der Container nutzt das Netzwerk des Rechners, damit ZNC dessen Adressen als Vhost verwenden kann (`/msg *status SetBindHost <Adresse>`).
