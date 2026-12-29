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
        "home": ("Unser Home-Channel ist", "auf Libera.Chat. Schau vorbei."),
        "status": "Privates Hobbyprojekt in Entwicklung, nicht kommerziell.",
        "windows": "Für Windows laden",
        "linux": "Für Linux laden",
        "versions": "Alle Versionen",
        "source": "Quellcode auf GitHub",
        "unsigned": "Der Windows-Installer ist nicht signiert, deshalb warnt Windows beim ersten Start.",
        "hero_alt": "Der Client mit Chatliste, Channel #cafe und Nutzerliste in dunklem Design",
        "close": "Schließen",
        "sections": [
            ("Neue Funktionen, ohne die anderen zu stören", "Wer mit mIRC oder einem anderen klassischen Client im selben Channel sitzt, bekommt im Channel keine zusätzlichen Zeilen.", [
                ("react-de", "Antworten und Reaktionen", "Antworten zeigen ein kurzes Zitat, Reaktionen stehen direkt unter der Nachricht. Auf Netzen mit message-tags sehen sie alle mit einem IRCv3-Client."),
                ("secure-de", "Verschlüsselte Privatchats", "Ende-zu-Ende zwischen zwei Nutzern dieses Clients. Beide stimmen zu, und eine Sicherheitsnummer zeigt, dass niemand dazwischen sitzt."),
            ]),
            ("Bilder und Code direkt im Chat", "Links auf Bilder und Code zeigt der Client gleich unter der Nachricht.", [
                ("chat-de", "Vorschau unter der Nachricht", "Ein Link auf ein Bild zeigt das Bild, ein Link auf Code die ersten Zeilen in Farbe."),
                ("code-de", "Der ganze Code im Fenster", "Ein Klick auf die Karte öffnet den Text. Von dort kopierst du ihn oder öffnest ihn im Browser."),
            ]),
            ("Teilen und gestalten", "Zeig anderen, was du siehst, und richte den Client so ein, wie er dir gefällt.", [
                ("share-de", "Bilder und Code teilen", "Bild einfügen, prüfen, senden. Es geht an einen Server deiner Wahl, Aufnahmeort und Kameradaten werden vorher entfernt. Code geht genauso."),
                ("theme-de", "Eigene Themes", "Farben im Editor ändern und sofort sehen, wie der Chat damit aussieht. Fertige Themes sind dabei."),
            ]),
            ("Den Überblick behalten", "Auch mit vielen Channels in mehreren Netzen findest du schnell, was du suchst.", [
                ("folders-de", "Eigene Ordner", "Sortiere Channels aus verschiedenen Netzen in Ordner und hefte wichtige Chats oben an."),
                ("quick-de", "Alles über die Tastatur", "Strg+K springt zu Channels, Nutzern und Befehlen, Strg+F durchsucht den Verlauf. Jedes Tastenkürzel lässt sich neu belegen."),
            ]),
            ("Alles wiederfinden", "Was an dich ging und was geteilt wurde, ohne lange zu scrollen.", [
                ("inbox-de", "Posteingang", "Alle Erwähnungen und privaten Nachrichten aus allen Netzen an einem Ort. Ein Klick springt zur Stelle."),
                ("media-de", "Medienübersicht", "Alle Bilder, Videos, Links und Dateien eines Channels auf einen Blick."),
            ]),
            ("Verwalten ohne Befehle", "Was sonst Befehle braucht, geht im Fenster.", [
                ("services-de", "NickServ, ChanServ und Q", "Anmelden, Op holen oder Rechte vergeben per Knopf. Die Antworten des Dienstes stehen im selben Fenster. Die Befehle richten sich nach Libera.Chat und Q, andere Netze weichen teils ab."),
                ("manage-de", "Bouncer verwalten", "Netze, Geräte, Dateiannahme und Skripte unseres eigenen Bouncers stellst du direkt im Client ein."),
            ]),
        ],
        "classic": [
            ("So sieht eine Antwort bei anderen aus", "Eine gewöhnliche Nachricht mit kurzem Zitat, überall lesbar:", "↩ lena \"Ich bin dabei, ich bringe Kuch…\": Dann komme ich erst recht!"),
            ("So sieht eine Reaktion bei anderen aus", "Bei klassischen Clients erscheint im Channel nichts. Nur die Person, die die Nachricht geschrieben hat, bekommt eine Notice:", "-anna- [#wandern] 👍 → \"Ich bin dabei, ich bringe Kuch…\""),
        ],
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
        "own_title": "Unser eigener Bouncer",
        "own_lead": "Er geht über ZNC hinaus, bringt moderne Funktionen mit und macht die Einrichtung einfacher. Er ist Open Source, noch in einem frühen Stand, und du baust ihn selbst aus dem Quellcode. Das kann er:",
        "own_link": "Quellcode auf GitHub",
        "own_doc": ("Anleitung", "https://github.com/diKsens/modern-irc-bouncer/blob/main/README.de.md"),
        "own": [
            ("Geräte einfach koppeln", "Ein Einmal-Code statt Passwort: Der Client legt sein Zertifikat an und richtet die Netze selbst ein. Verlorene Geräte sperrst du einzeln."),
            ("Nichts verpassen", "Jedes Gerät bekommt nachgeliefert, was es verpasst hat, und was du gelesen hast, gilt überall als gelesen."),
            ("Archiv mit Suche", "Nachrichten bleiben auf deinem Server und lassen sich durchsuchen. Du bestimmst, wie lange, und kannst Channels ausnehmen."),
            ("Dateien trotz CGNAT", "DCC läuft über den Bouncer. Dateien von erlaubten Nicks nimmt er auch an, wenn du offline bist."),
            ("Vorschau über den Bouncer", "Webseiten sehen für die Linkvorschau die Adresse deines Servers statt deiner. Abschaltbar."),
            ("Einstellungen überall gleich", "Themes, Channel-Ordner, Lesezeichen, Kürzel und die Liste der Vorschau-Seiten lassen sich zwischen Geräten abgleichen."),
            ("Läuft ohne dich weiter", "Er meldet dich abwesend, holt deinen Nick zurück, schützt Channels vor Fluten, meldet sich bei Diensten an und führt deine Skripte aus."),
            ("Auch für andere Clients", "Er spricht IRCv3 mit dem Netz und deinen Geräten und funktioniert auch mit anderen IRC-Clients. Manche Funktionen gibt es nur mit unserem."),
            ("Selbst betrieben und verwaltet", "Er läuft auf deinem Server, mit Docker oder ohne. Auf der Kommandozeile: Überblick, Nutzer, Netze, Skripte, Sicherung und Wiederherstellung."),
        ],
        "features_title": "Was drin ist",
        "features": [
            ("Netze und Anmeldung", "Mehrere Netze gleichzeitig, TLS, automatischer Reconnect, SASL, Client-Zertifikat, NickServ, Q und eigene Befehle nach dem Verbinden."),
            ("IRCv3", "Der Client nutzt, was der Server anbietet: SASL, server-time, Tipp-Anzeige, Antworten und Reaktionen, dazu Verlauf, Lesestand und das Zurückziehen von Nachrichten (teils noch IRCv3-Entwürfe). Ohne IRCv3 bleibt es beim klassischen IRC."),
            ("Übersicht", "Posteingang für Erwähnungen, eigene Channel-Ordner, geteilte Ansicht, Lesezeichen, Notizen und zusammengefasste Joins und Parts."),
            ("Vorschau und Teilen", "Bilder, Videos, Links und Code direkt im Chat. Du bestimmst, welche Seiten von selbst laden. Uploads gehen auf einen Server deiner Wahl (ShareX-Dateien)."),
            ("Skripte", "Python, JavaScript und das mIRC-Format."),
            ("Aussehen", "Fertige Themes, ein Theme-Editor mit Live-Vorschau, modernes Layout oder kompakt wie mIRC. Deutsch und Englisch."),
            ("Klassisches IRC", "Farben und Formatierung, DCC für Dateien und Direktchat, Channel-Suche, Moderation mit Bannliste und Flood-Schutz."),
            ("Bouncer", "Arbeitet mit ZNC. Ein eigenes Modul hält den Lesestand auf allen Geräten gleich. Dazu gibt es unseren eigenen Bouncer."),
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
        "home": ("Our home channel is", "on Libera.Chat. Come say hi."),
        "status": "A private hobby project in development, non-commercial.",
        "windows": "Download for Windows",
        "linux": "Download for Linux",
        "versions": "All versions",
        "source": "Source code on GitHub",
        "unsigned": "The Windows installer is not signed, so Windows warns you on first start.",
        "hero_alt": "The client with chat list, channel #cafe and user list in a dark theme",
        "close": "Close",
        "sections": [
            ("New features that leave everyone else alone", "People in the same channel using mIRC or another classic client see no extra lines in the channel.", [
                ("react-en", "Replies and reactions", "Replies show a short quote, reactions sit right below the message. On networks with message-tags, everyone with an IRCv3 client sees them."),
                ("secure-en", "Encrypted private chats", "End-to-end between two users of this client. Both have to agree, and a safety number shows that nobody sits in between."),
            ]),
            ("Images and code right in the chat", "The client shows links to images and code right below the message.", [
                ("chat-en", "Previews below the message", "A link to an image shows the image, a link to code shows the first lines in color."),
                ("code-en", "The whole code in a window", "Click the card to open the text. Copy it from there or open it in your browser."),
            ]),
            ("Share and style", "Show others what you see, and set up the client the way you like it.", [
                ("share-en", "Share images and code", "Paste an image, check it, send it. It goes to a server of your choice, location and camera data are removed first. Code works the same way."),
                ("theme-en", "Your own themes", "Change colors in the editor and see right away how the chat looks. Ready-made themes are included."),
            ]),
            ("Stay on top of things", "Even with many channels on several networks you quickly find what you are looking for.", [
                ("folders-en", "Your own folders", "Sort channels from different networks into folders and pin important chats to the top."),
                ("quick-en", "Everything from the keyboard", "Ctrl+K jumps to channels, users and commands, Ctrl+F searches your history. Every shortcut can be changed."),
            ]),
            ("Find it again", "What was meant for you and what was shared, without endless scrolling.", [
                ("inbox-en", "Inbox", "All mentions and private messages from all networks in one place. One click jumps to the spot."),
                ("media-en", "Media overview", "All images, videos, links and files of a channel at a glance."),
            ]),
            ("Manage without commands", "What usually takes commands works in a window.", [
                ("services-en", "NickServ, ChanServ and Q", "Log in, get op or grant access with a button. The service's replies appear in the same window. The commands follow Libera.Chat and Q, other networks differ in places."),
                ("manage-en", "Manage the bouncer", "Set up networks, devices, file acceptance and scripts of our own bouncer right in the client."),
            ]),
        ],
        "classic": [
            ("What others see for a reply", "An ordinary message with a short quote, readable everywhere:", "↩ lena \"I'm in, I'll bring cake.\": Then I'm definitely coming!"),
            ("What others see for a reaction", "Classic clients show nothing in the channel. Only the person who wrote the message gets a notice:", "-anna- [#hiking] 👍 → \"I'm in, I'll bring cake.\""),
        ],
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
        "own_title": "Our own bouncer",
        "own_lead": "It goes beyond ZNC, brings modern features and makes setup easier. It is open source, still at an early stage, and you build it yourself from the source. This is what it does:",
        "own_link": "Source code on GitHub",
        "own_doc": ("Setup guide", "https://github.com/diKsens/modern-irc-bouncer#readme"),
        "own": [
            ("Easy device pairing", "A one-time code instead of a password: the client creates its certificate and sets up the networks itself. Lock out lost devices one by one."),
            ("Miss nothing", "Each device receives what it missed, and what you have read counts as read everywhere."),
            ("Searchable archive", "Messages stay on your server and can be searched. You decide for how long and can leave channels out."),
            ("Files despite CGNAT", "DCC goes through the bouncer. It also accepts files from allowed nicks while you are offline."),
            ("Previews through the bouncer", "For link previews, websites see your server's address instead of yours. Can be switched off."),
            ("Same settings everywhere", "Themes, channel folders, bookmarks, shortcuts and the list of preview sites can be synced between devices."),
            ("Carries on without you", "It marks you away, reclaims your nick, protects channels against floods, logs in to services and runs your scripts."),
            ("Works with other clients", "It speaks IRCv3 to the network and your devices and works with other IRC clients too. Some features need ours."),
            ("Self-hosted and managed", "It runs on your server, with or without Docker. On the command line: overview, users, networks, scripts, backup and restore."),
        ],
        "features_title": "What's inside",
        "features": [
            ("Networks and login", "Several networks at once, TLS, automatic reconnect, SASL, client certificates, NickServ, Q and your own commands on connect."),
            ("IRCv3", "The client uses what the server offers: SASL, server-time, typing notices, replies and reactions, plus history, read position and taking back messages (some of these are still IRCv3 drafts). Without IRCv3 it stays classic IRC."),
            ("Staying on top", "An inbox for mentions, your own channel folders, split view, bookmarks, notes and summarized joins and parts."),
            ("Previews and sharing", "Images, videos, links and code right in the chat. You decide which sites load on their own. Uploads go to a server of your choice (ShareX files)."),
            ("Scripting", "Python, JavaScript and the mIRC format."),
            ("Looks", "Ready-made themes, a theme editor with live preview, a modern layout or compact like mIRC. German and English."),
            ("Classic IRC", "Colors and formatting, DCC for files and direct chat, channel search, moderation with ban list and flood protection."),
            ("Bouncers", "Works with ZNC. A module of our own keeps your read position in sync across devices. There is also our own bouncer."),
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


def img(name, alt, close, eager=False):
    """Screenshot, der sich beim Anklicken im Popup öffnet. Ohne JavaScript ist es ein Link auf das Bild."""
    lazy = "" if eager else ' loading="lazy"'
    return (f'<a class="zoom" href="img/{name}.webp"><img src="img/{name}.webp" width="1024" height="760" '
            f'alt="{escape(alt)}"{lazy}></a>')


def popup(close):
    return f"""<dialog id="zoom">
<button type="button" autofocus aria-label="{escape(close)}" title="{escape(close)}">✕</button>
<img alt="">
</dialog>
<script>
const box = document.getElementById("zoom"), big = box.querySelector("img");
for (const link of document.querySelectorAll("a.zoom")) link.addEventListener("click", event => {{
  if (!box.showModal || event.ctrlKey || event.metaKey || event.shiftKey) return;
  event.preventDefault();
  big.src = link.href;
  big.alt = link.querySelector("img").alt;
  box.showModal();
}});
// Alles außer dem Bild selbst schließt: das X und der abgedunkelte Rand. Esc schließt von allein.
box.addEventListener("click", event => {{ if (event.target !== big) box.close(); }});
</script>"""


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
    sections = []
    for title, lead, shots in t["sections"]:
        figures = "".join(
            f'<figure>{img(n, h, t["close"])}<figcaption><h3>{e(h)}</h3><p>{e(p)}</p></figcaption></figure>\n'
            for n, h, p in shots)
        sections.append(f'<section class="wrap">\n<h2>{e(title)}</h2>\n<p>{e(lead)}</p>\n<div class="shots">\n{figures}</div>\n')
    # Die Beispiele für klassische Clients gehören zum ersten Abschnitt.
    examples = "".join(f"<div><h3>{e(h)}</h3><p>{e(p)}</p><pre>{e(line)}</pre></div>\n" for h, p, line in t["classic"])
    sections[0] += f'<div class="shots">\n{examples}</div>\n'
    sections = "".join(section + "</section>\n" for section in sections)
    znc = "".join(f"<div><dt>{e(h)}</dt><dd>{e(p)}</dd></div>\n" for h, p in t["znc"])
    own = "".join(f"<div><dt>{e(h)}</dt><dd>{e(p)}</dd></div>\n" for h, p in t["own"])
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
<p>{e(t['home'][0])} <a href="https://web.libera.chat/#irc.wtf">#irc.wtf</a> {e(t['home'][1])}</p>
<p class="status">{e(t['status'])}</p>
{img(f'modern-{lang}', t['hero_alt'], t['close'], eager=True)}
</section>
{sections}<section class="wrap">
<h2>{e(t['znc_title'])}</h2>
<p>{e(t['znc_lead'])}</p>
<dl>
{znc}</dl>
<p>{e(t['znc_note'])}</p>
<p><a href="{REPO}/blob/main/{t['znc_doc']}">{e(t['znc_link'])}</a></p>
</section>
<section class="wrap">
<h2>{e(t['own_title'])}</h2>
<p>{e(t['own_lead'])}</p>
<dl>
{own}</dl>
<p class="links"><a href="https://github.com/diKsens/modern-irc-bouncer">{e(t['own_link'])}</a> <a href="{t['own_doc'][1]}">{e(t['own_doc'][0])}</a></p>
</section>
<section class="wrap">
<h2>{e(t['features_title'])}</h2>
<dl>
{features}</dl>
</section>
</main>
{footer()}
{popup(t['close'])}"""
    return page(lang, t["title"], t["description"], body)


for lang, t in TEXTS.items():
    (OUT / t["file"]).write_text(home(lang, t), encoding="utf-8")
