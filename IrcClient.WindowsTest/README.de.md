# Windows-Test

[English](README.md)

Klickt im fertigen Windows-Client über die Bedienungshilfen-Schnittstelle (UI Automation) die wichtigsten Punkte der Checkliste durch. Er läuft im Build vor jeder Version; schlägt ein Punkt fehl, wird nichts veröffentlicht. Er braucht kein echtes Netz und keine Zugangsdaten: `setup.ps1` baut [Ergo](https://github.com/ergochat/ergo) und [modern-irc-bouncer](https://github.com/diKsens/modern-irc-bouncer) (aktueller `main`) auf dem Build-Rechner, ein zweiter Nutzer wird nachgestellt.

Abgedeckt: erster Start, TLS, Channel- und private Nachrichten, Entwürfe, Posteingang, Reaktionen, Antworten, eine Datei per DCC empfangen, Client-Zertifikat, NickServ-Fenster, Koppeln mit dem Bouncer, Verpasstes, Fehlerbericht, die großen Fenster, Einstellungen nach dem Neustart.

Nicht abgedeckt: echte Dienste wie Q, öffentliche Netze, Dateien senden, Vorschau, Video, Installer und Update (eigener Test), Aussehen und Bediengefühl.

Nur auf einem Wegwerf-Rechner ausführen: Er **löscht die Einstellungen des Clients** und trägt ein Testzertifikat ein, außerhalb von CI startet er nicht. Ohne zu veröffentlichen läuft er, wenn der Build auf einem Branch gestartet wird. Nach einem Fehlschlag steht im Protokoll, was im Fenster war, das Artefakt `Windows-Test` enthält Bildschirmfotos.

Neue Fenster brauchen keinen eigenen Code: Der Test findet Bedienelemente über die deutsche Beschriftung oder `x:Name`.
