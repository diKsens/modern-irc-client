#!/usr/bin/env python3
"""Baut die statische Webseite nach website/public. Nur die Standardbibliothek: python3 website/build.py"""

from html import escape
from pathlib import Path

# Der endgültige Name ist noch offen: nur hier ändern und neu bauen.
NAME = "irc.wtf"

OUT = Path(__file__).parent / "public"
REPO = "https://github.com/diKsens/modern-irc-client"
# Erst auf True stellen, wenn ein Release mit beiden Dateien veröffentlicht ist, sonst sind die Links tot.
RELEASED = True
# Feste Adressen, die immer auf das neueste Release zeigen.
WINDOWS = f"{REPO}/releases/latest/download/ModernIrcClientApp-win-Setup.exe"
LINUX = f"{REPO}/releases/latest/download/ModernIrcClientApp.AppImage"

# Jede Funktion: (Überschrift, Text). Nur Gebautes beschreiben.
TEXTS = {
    "de": {
        "file": "index.html",
        "other": ("en.html", "English", "en"),
        "title": f"{NAME}: moderner IRC-Client für Windows und Linux",
        "description": "IRC-Client nach RFC 2812 mit Antworten, Reaktionen, verschlüsselten Privatchats und Skripten.",
        "claim": "IRC, wie du es kennst. Nur bequemer.",
        "lead": "Ein moderner Client für Windows und Linux. Er spricht klassisches IRC nach RFC 2812 und funktioniert mit den Netzen und Bouncern, die du schon nutzt.",
        "status": "Privates Hobbyprojekt in Entwicklung, nicht kommerziell.",
        "windows": "Für Windows laden",
        "linux": "Für Linux laden",
        "versions": "Alle Versionen",
        "source": "Quellcode auf GitHub",
        "unsigned": "Der Windows-Installer ist nicht signiert, deshalb warnt Windows beim ersten Start.",
        "hero_alt": "Der Client mit Chatliste, Channel #test und Nutzerliste in dunklem Design",
        "classic_title": "Neue Funktionen, ohne die anderen zu stören",
        "classic_lead": "Wer mit mIRC oder einem anderen klassischen Client im selben Channel sitzt, bekommt im Channel keine zusätzlichen Zeilen.",
        "reply": "Antwort",
        "reply_text": "Eine gewöhnliche Nachricht mit kurzem Zitat, überall lesbar:",
        "reply_line": "↩ anna \"Guten Morgen zusammen!\": Hallo!",
        "reaction": "Reaktion",
        "reaction_text": "Geht nie in den Channel, sondern nur als Notiz an die Person, die die Nachricht geschrieben hat:",
        "reaction_line": "-gast5- [#test] 👍 → \"Guten Morgen zusammen!\"",
        "reaction_alt": "Nachrichten mit Daumen- und Herz-Reaktion darunter",
        "shots": [
            ("verschluesselt", "Verschlüsselte Privatchats", "Ende-zu-Ende zwischen zwei Nutzern dieses Clients. Beide stimmen zu, und eine Sicherheitsnummer zeigt, dass niemand dazwischen sitzt."),
            ("schnellzugriff", "Alles über die Tastatur", "Strg+K springt zu Channels, Nutzern und Befehlen, Strg+F durchsucht den Verlauf. Jedes Tastenkürzel lässt sich neu belegen."),
        ],
        "media_title": "Bilder und Code direkt im Chat",
        "media": [
            ("chat-de", "Vorschau unter der Nachricht", "Ein Link auf ein Bild zeigt das Bild, ein Link auf Code die ersten Zeilen in Farbe."),
            ("code-de", "Der ganze Code im Fenster", "Ein Klick auf die Karte öffnet den Text. Von dort kopierst du ihn oder öffnest ihn im Browser."),
        ],
        "folders_title": "Ordnung über alle Netze",
        "folders_text": [
            "Lege eigene Ordner an und sortiere Channels aus verschiedenen Netzen dort ein. Wichtige Chats heftest du oben an.",
            "Ordner lassen sich zuklappen, umbenennen und verschieben. Ein Knopf schaltet zurück zur Liste nach Netzen.",
        ],
        "folders_alt": "Chatliste mit angeheftetem Channel und den Ordnern Arbeit, Code und Freizeit",
        "znc_title": "Mit ZNC nichts verpassen",
        "znc_lead": "Der Bouncer ZNC bleibt für dich verbunden und liefert Verpasstes mit der ursprünglichen Zeit nach. Mit unserem Modul für ZNC kommt mehr dazu:",
        "znc": [
            ("Langzeitarchiv", "Channels und private Chats landen in einer SQLite-Datei auf deinem eigenen Server. Du bestimmst, wie lange, und kannst einzelne Chats ausnehmen."),
            ("Suche im Archiv", "Strg+F findet auch Archiviertes. Ein Klick auf einen Treffer zeigt die Zeilen davor und danach."),
            ("Älteres nachladen", "Scrolle mit dem Mausrad ganz nach oben, und der Client holt ältere Nachrichten aus dem Archiv."),
            ("Mehrere Geräte", "Was du auf einem Gerät gelesen hast, ist auf allen gelesen. Auch deine eigenen privaten Nachrichten erscheinen überall."),
            ("Schlanker Container", "Dockerfile und Compose-Datei liegen bei. Das Image baust du selbst, komprimiert ist es rund 50 MB groß."),
        ],
        "znc_note": "Verschlüsselte Nachrichten und Nachrichten an Dienste wie NickServ werden nicht gespeichert. Wer den Server verwaltet, kann die Archive aller Nutzer lesen.",
        "znc_link": "Anleitung zur Einrichtung",
        "znc_doc": "docs/BOUNCER.md",
        "features_title": "Was drin ist",
        "features": [
            ("Netze und Anmeldung", "Mehrere Netze gleichzeitig, TLS, automatischer Reconnect, SASL, NickServ, Q und eigene Befehle nach dem Verbinden."),
            ("Übersicht", "Posteingang für Erwähnungen, eigene Channel-Ordner, geteilte Ansicht, Lesezeichen, Notizen und zusammengefasste Joins und Parts."),
            ("Vorschau und Teilen", "Bilder, Videos, Links und Code direkt im Chat. Du bestimmst, welche Seiten von selbst laden. Uploads gehen auf einen Server deiner Wahl (ShareX-Dateien)."),
            ("Skripte", "Python, JavaScript und das mIRC-Format."),
            ("Aussehen", "Fertige Themes, ein Theme-Editor mit Live-Vorschau, modernes Layout oder kompakt wie mIRC. Deutsch und Englisch."),
            ("Klassisches IRC", "Farben und Formatierung, DCC für Dateien und Direktchat, Channel-Suche, Moderation mit Bannliste und Flood-Schutz."),
            ("Bouncer", "Arbeitet mit ZNC. Ein eigenes Modul hält den Lesestand auf allen Geräten gleich."),
            ("Deine Daten", "Einstellungen, Logs und Notizen bleiben auf deinem Rechner. Sicherung als ZIP, ohne Passwörter."),
        ],
    },
    "en": {
        "file": "en.html",
        "other": ("./", "Deutsch", "de"),
        "title": f"{NAME}: a modern IRC client for Windows and Linux",
        "description": "RFC 2812 IRC client with replies, reactions, encrypted private chats and scripting.",
        "claim": "The IRC you know. Just more comfortable.",
        "lead": "A modern client for Windows and Linux. It speaks classic IRC (RFC 2812) and works with the networks and bouncers you already use.",
        "status": "A private hobby project in development, non-commercial.",
        "windows": "Download for Windows",
        "linux": "Download for Linux",
        "versions": "All versions",
        "source": "Source code on GitHub",
        "unsigned": "The Windows installer is not signed, so Windows warns you on first start.",
        "hero_alt": "The client with chat list, channel #test and user list in a dark theme (German interface)",
        "classic_title": "New features that leave everyone else alone",
        "classic_lead": "People in the same channel using mIRC or another classic client see no extra lines in the channel.",
        "reply": "Reply",
        "reply_text": "An ordinary message with a short quote, readable everywhere:",
        "reply_line": "↩ anna \"Good morning all!\": Hi!",
        "reaction": "Reaction",
        "reaction_text": "Never sent to the channel, only as a notice to the person who wrote the message:",
        "reaction_line": "-guest5- [#test] 👍 → \"Good morning all!\"",
        "reaction_alt": "Messages with thumbs-up and heart reactions below them",
        "shots": [
            ("verschluesselt", "Encrypted private chats", "End-to-end between two users of this client. Both have to agree, and a safety number shows that nobody sits in between."),
            ("schnellzugriff", "Everything from the keyboard", "Ctrl+K jumps to channels, users and commands, Ctrl+F searches your history. Every shortcut can be changed."),
        ],
        "media_title": "Images and code right in the chat",
        "media": [
            ("chat-en", "Previews below the message", "A link to an image shows the image, a link to code shows the first lines in color."),
            ("code-en", "The whole code in a window", "Click the card to open the text. Copy it from there or open it in your browser."),
        ],
        "folders_title": "Order across all networks",
        "folders_text": [
            "Create your own folders and put channels from different networks in them. Pin the important chats to the top.",
            "Folders can be collapsed, renamed and moved. One button switches back to the list by network.",
        ],
        "folders_alt": "Chat list with a pinned channel and the folders Work, Code and Spare time",
        "znc_title": "Miss nothing with ZNC",
        "znc_lead": "The ZNC bouncer stays connected for you and replays what you missed with its original time. Our ZNC module adds more:",
        "znc": [
            ("Long-term archive", "Channels and private chats go into a SQLite file on your own server. You decide for how long, and you can leave chats out."),
            ("Search the archive", "Ctrl+F also finds archived messages. Click a result to see the lines before and after it."),
            ("Load older messages", "Scroll to the very top with the mouse wheel and the client fetches older messages from the archive."),
            ("Several devices", "What you have read on one device is read on all of them. Your own private messages show up everywhere too."),
            ("Small container", "A Dockerfile and a Compose file are included. You build the image yourself, about 50 MB compressed."),
        ],
        "znc_note": "Encrypted messages and messages to services such as NickServ are not stored. Whoever runs the server can read every user's archive.",
        "znc_link": "Setup guide",
        "znc_doc": "docs/en/BOUNCER.md",
        "features_title": "What's inside",
        "features": [
            ("Networks and login", "Several networks at once, TLS, automatic reconnect, SASL, NickServ, Q and your own commands on connect."),
            ("Staying on top", "An inbox for mentions, your own channel folders, split view, bookmarks, notes and summarized joins and parts."),
            ("Previews and sharing", "Images, videos, links and code right in the chat. You decide which sites load on their own. Uploads go to a server of your choice (ShareX files)."),
            ("Scripting", "Python, JavaScript and the mIRC format."),
            ("Looks", "Ready-made themes, a theme editor with live preview, a modern layout or compact like mIRC. German and English."),
            ("Classic IRC", "Colors and formatting, DCC for files and direct chat, channel search, moderation with ban list and flood protection."),
            ("Bouncers", "Works with ZNC. A module of our own keeps your read position in sync across devices."),
            ("Your data", "Settings, logs and notes stay on your computer. Backup as a ZIP file, without passwords."),
        ],
    },
}

def page(lang, title, description, body):
    return f"""<!DOCTYPE html>
<html lang="{lang}">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>{escape(title)}</title>
<meta name="description" content="{escape(description)}">
<link rel="icon" href="img/icon.png">
<link rel="stylesheet" href="style.css">
</head>
<body>
{body}
</body>
</html>
"""


def footer():
    return f'<footer class="wrap">{escape(NAME)}</footer>'


def img(name, alt, eager=False, height=640):
    lazy = "" if eager else ' loading="lazy"'
    return f'<img src="img/{name}.webp" width="1024" height="{height}" alt="{escape(alt)}"{lazy}>'


def downloads(t):
    e = escape
    source = f'<a href="{REPO}">{e(t["source"])}</a>'
    if not RELEASED:
        return f'<p class="links">{source}</p>'
    return f"""<p class="downloads"><a class="button" href="{WINDOWS}">{e(t['windows'])}</a> <a class="button" href="{LINUX}">{e(t['linux'])}</a></p>
<p class="links"><a href="{REPO}/releases">{e(t['versions'])}</a> {source}</p>
<p class="note">{e(t['unsigned'])}</p>"""


def home(lang, t):
    href, label, other = t["other"]
    e = escape
    shots = "".join(
        f'<figure>{img(n, h)}<figcaption><h3>{e(h)}</h3><p>{e(p)}</p></figcaption></figure>\n'
        for n, h, p in t["shots"])
    media = "".join(
        f'<figure><a href="img/{n}.webp">{img(n, h, height=860)}</a><figcaption><h3>{e(h)}</h3><p>{e(p)}</p></figcaption></figure>\n'
        for n, h, p in t["media"])
    folders = "".join(f"<p>{e(p)}</p>\n" for p in t["folders_text"])
    znc = "".join(f"<div><dt>{e(h)}</dt><dd>{e(p)}</dd></div>\n" for h, p in t["znc"])
    features = "".join(f"<div><dt>{e(h)}</dt><dd>{e(p)}</dd></div>\n" for h, p in t["features"])
    body = f"""<header class="wrap top">
<span class="brand"><img src="img/icon.png" width="28" height="28" alt="">{e(NAME)}</span>
<a href="{href}" hreflang="{other}" lang="{other}">{label}</a>
</header>
<main>
<section class="wrap hero">
<h1>{e(t['claim'])}</h1>
<p class="lead">{e(t['lead'])}</p>
{downloads(t)}
<p class="status">{e(t['status'])}</p>
{img('modern', t['hero_alt'], eager=True)}
</section>
<section class="wrap">
<h2>{e(t['classic_title'])}</h2>
<p>{e(t['classic_lead'])}</p>
<div class="split">
<div>
<h3>{e(t['reply'])}</h3>
<p>{e(t['reply_text'])}</p>
<pre>{e(t['reply_line'])}</pre>
<h3>{e(t['reaction'])}</h3>
<p>{e(t['reaction_text'])}</p>
<pre>{e(t['reaction_line'])}</pre>
</div>
{img('reaktionen', t['reaction_alt'])}
</div>
</section>
<section class="wrap">
<h2>{e(t['media_title'])}</h2>
<div class="shots">
{media}</div>
</section>
<section class="wrap split">
<div>
<h2>{e(t['folders_title'])}</h2>
{folders}</div>
<a href="img/folders-{lang}.webp">{img(f'folders-{lang}', t['folders_alt'], height=720)}</a>
</section>
<section class="wrap shots">
{shots}</section>
<section class="wrap">
<h2>{e(t['znc_title'])}</h2>
<p>{e(t['znc_lead'])}</p>
<dl>
{znc}</dl>
<p>{e(t['znc_note'])}</p>
<p><a href="{REPO}/blob/main/{t['znc_doc']}">{e(t['znc_link'])}</a></p>
</section>
<section class="wrap">
<h2>{e(t['features_title'])}</h2>
<dl>
{features}</dl>
</section>
</main>
{footer()}"""
    return page(lang, t["title"], t["description"], body)


for lang, t in TEXTS.items():
    (OUT / t["file"]).write_text(home(lang, t), encoding="utf-8")
