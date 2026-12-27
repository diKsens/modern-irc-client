# Verschlüsselung und Passwörter

[English](en/SECURITY.md) · [Zurück zur Übersicht](../README.de.md)

## Verschlüsselte Privatchats

- Das offene Schloss oben im privaten Chat bietet der anderen Person Verschlüsselung an. Erst wenn sie zustimmt, geht es los. Der Client fragt vorher per CTCP VERSION, ob sie ihn auch nutzt, klassische Clients bekommen also nie unlesbaren Text.
- Solange der Aufbau läuft oder nachdem die Verschlüsselung abgebrochen ist, wird nichts gesendet, bis du neu startest oder ausdrücklich unverschlüsselt weiterschreibst. Das gilt auch, wenn du eine neue Anfrage in einem verschlüsselten Chat ablehnst.
- Netz und Nicks gehören zum Verbindungsaufbau, damit niemand eine Anfrage unter seinem Namen weiterreichen kann. Ändert sich ein Nick mitten im Aufbau, muss man neu anfragen.
- „Überprüfen“ zeigt eine Sicherheitsnummer. Sehen beide dieselbe, sitzt niemand dazwischen. Ändert sich später der Schlüssel zu einem Nick, warnt der Client und sendet erst nach deiner Bestätigung.
- Der Server sieht weiterhin, wer wann mit wem schreibt und wie lang die Nachrichten sind. DCC, also auch Dateien, ist nicht verschlüsselt.
- Verschlüsselte Nachrichten stehen ohne die passende Einstellung nicht im Log und nicht im Text von Benachrichtigungen, und Vorschauen laden nur auf Klick. Vor einem Lesezeichen fragt der Client nach, weil es lesbar gespeichert wird. Skripte sehen den lesbaren Text.
- Verfahren: Noise_XX_25519_ChaChaPoly_SHA256 mit [Noise.NET](https://github.com/Metalnem/noise) und libsodium, jede Verbindung bekommt neue Schlüssel. Noise.NET ist seit 2018 unverändert, und eine unabhängige Prüfung dieses Clients gab es bisher nicht. Der eigene Schlüssel liegt in `schluessel.json` im Einstellungsordner.

## Client-Zertifikat

Unter „Netze“ kannst du dich pro Netz mit einem eigenen Zertifikat ausweisen (CertFP, nur mit TLS). Der Client erzeugt es beim Einschalten und zeigt den Fingerabdruck, den du beim Server, bei NickServ oder beim Bouncer einträgst. Der Schlüssel liegt ohne Passwort im Ordner `zertifikate` des Clients und kommt nicht in Sicherungen. Auf einem neuen Rechner entsteht ein neues Zertifikat. Eine anderswo erzeugte PEM-Datei mit Zertifikat und Schlüssel übernimmst du mit „Zertifikat importieren“.

Unterstützt dein Bouncer das Koppeln, genügt unter „Netze“ > „Mit Bouncer koppeln“ sein Einmal-Code. Der Client erzeugt das Zertifikat und legt die Netze an, ein Passwort braucht es nicht.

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
