# Bilder und Texte teilen

[English](en/SHARING.md) · [Zurück zur Übersicht](../README.de.md)

Der Client lädt ein Bild oder einen langen Text auf einen Server, den du selbst auswählst, und schickt nur den Link in den Chat. Die anderen brauchen dafür nichts Besonderes. Ein Server ist nicht voreingestellt.

## Server einrichten

Der Client liest die `.sxcu`-Dateien des Programms [ShareX](https://getsharex.com/docs/custom-uploader). Zipline, XBackBone, Chibisafe, Slink und viele andere erzeugen so eine Datei zum Herunterladen. ShareX selbst wird nicht gebraucht.

1. Öffne „Einstellungen“, dann „Upload-Server einrichten“. Beim ersten Teilen kommt das Fenster von selbst.
2. Wähle die `.sxcu`-Datei aus. Du siehst, wohin Bilder und Texte gehen werden, und kannst beides getrennt wählen.

Für Texte gibt es zusätzlich die Vorlage [dpaste.com](https://dpaste.com): ohne Konto, die Texte verfallen nach 30 Tagen. Sie beruht auf der Beschreibung des Dienstes und ist nicht mit ihm getestet.

## Ein Bild teilen

- Mit dem Bildsymbol auswählen oder aus der Zwischenablage mit Strg+V einfügen. Möglich sind PNG, JPEG, GIF und WebP bis 64 MB. Unter Linux braucht das Einfügen großer Bilder `xclip` oder `wl-clipboard`, mit der Dateiauswahl geht es auch ohne.
- Vor dem Hochladen zeigt der Client Bild und Server. Erst nach deiner Bestätigung geht etwas ins Netz.
- Aufnahmeort, Kamera, Kommentare und der eigene Dateiname werden vorher entfernt. Die Drehung von JPEG-Fotos und Farbprofile bleiben, das Bild verliert keine Qualität. Was im Bild zu sehen ist, bleibt natürlich zu sehen.

## Einen Text oder Code teilen

- Schickst du mehr als fünf Zeilen ab, fragt der Client. „Als Link …“ lädt den Text stattdessen hoch.
- Kürzere Texte teilst du über das Formatierungsmenü, „Text als Link teilen“.
- Vor dem Hochladen siehst du Text und Server, kannst noch etwas ändern und das Format wählen. Ob der Server Markdown oder Code hübsch darstellt, hängt vom Server ab. Dateiserver bekommen eine Datei mit passender Endung.

## Für beides

- Geht 45 Sekunden lang nichts voran, bricht der Client das Hochladen mit einer Meldung ab. Du kannst es direkt noch einmal versuchen.
- Wer den Link hat, kann den Inhalt ansehen. Auch in verschlüsselten Privatchats ist nur der Link verschlüsselt, nicht das, was auf dem Server liegt.

## Meine Uploads

Im Formatierungsmenü oder in den Einstellungen.

- Der Client merkt sich die letzten 200 Uploads auf diesem Rechner. Liefert der Server einen Link zum Löschen, lässt sich der Inhalt darüber entfernen.
- Bei Zipline zeigt der Client außerdem alles, was auf dem Server liegt, und löscht nach einer Rückfrage endgültig. Er erkennt Zipline an der Adresse `/api/upload` und dem Schlüssel in der `.sxcu`-Datei. Das beruht auf der Beschreibung der Schnittstelle und ist nicht mit einem echten Server getestet.

## Eigene Dateien schreiben

Eine `.sxcu`-Datei ist eine Textdatei. Die folgenden Beispiele beruhen auf den Beschreibungen der Anbieter, sind aber nicht mit den echten Diensten getestet.

Ohne Konto, die Bilder bleiben dauerhaft und lassen sich nicht wieder löschen:

```json
{
  "Version": "17.0.0",
  "Name": "Catbox",
  "DestinationType": "ImageUploader",
  "RequestMethod": "POST",
  "RequestURL": "https://catbox.moe/user/api.php",
  "Body": "MultipartFormData",
  "Arguments": { "reqtype": "fileupload" },
  "FileFormName": "fileToUpload",
  "URL": "{response}"
}
```

Mit eigenem Schlüssel von [api.imgbb.com](https://api.imgbb.com), hier mit Ablauf nach 30 Tagen (in Sekunden):

```json
{
  "Version": "17.0.0",
  "Name": "ImgBB",
  "DestinationType": "ImageUploader",
  "RequestMethod": "POST",
  "RequestURL": "https://api.imgbb.com/1/upload",
  "Parameters": { "key": "DEIN_SCHLÜSSEL", "expiration": "2592000" },
  "Body": "MultipartFormData",
  "FileFormName": "image",
  "URL": "{json:data.url}",
  "DeletionURL": "{json:data.delete_url}",
  "ErrorMessage": "{json:error.message}"
}
```

Eigener Zipline-Server. Besser ist die Datei, die Zipline selbst erzeugt:

```json
{
  "Version": "17.0.0",
  "Name": "Zipline",
  "DestinationType": "ImageUploader",
  "RequestMethod": "POST",
  "RequestURL": "https://bilder.example/api/upload",
  "Headers": { "Authorization": "DEIN_TOKEN" },
  "Body": "MultipartFormData",
  "FileFormName": "file",
  "URL": "{json:files[0].url}",
  "ErrorMessage": "{json:error}"
}
```

## Was unterstützt wird

- Senden als `MultipartFormData`, `Binary`, `FormURLEncoded` oder `JSON` mit `POST`, `PUT` oder `PATCH`.
- Bilder gehen an Server mit `ImageUploader` oder `FileUploader`. Texte gehen an `TextUploader` (mit `{input}`) oder als Datei an `FileUploader`.
- Die Platzhalter `response`, `responseurl`, `header`, `json` (einfache Pfade), `xml`, `regex`, `filename`, `input`, `base64` und `random`, auch in der alten Schreibweise mit `$`.
- Nicht unterstützt werden Platzhalter, die bei jedem Hochladen nachfragen (`inputbox`, `select`, `outputbox`).

## Sicherheit

- Eine `.sxcu`-Datei enthält oft einen Schlüssel. Gib sie nicht weiter und nutze keine von Fremden, denn sie bestimmt, wohin deine Inhalte gehen. Der Client legt sie lesbar im Ordner `upload-server` in seinem Einstellungsordner ab. In Sicherungen kommt sie nicht.
- Leitet ein Server weiter, folgt der Client nicht. Sonst könnten Inhalt und Schlüssel bei jemand anderem landen.
- Ohne HTTPS warnt der Client, lässt es für Server im eigenen Netz aber zu.
