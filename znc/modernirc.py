"""ZNC-Modul für Modern IRC Client: gleicht den Lesestand zwischen Geräten ab,
zeigt eigene private Nachrichten auch auf den anderen Geräten und führt ein
Langzeitarchiv, das der Client durchsuchen kann.

Installation: diese Datei nach ~/.znc/modules/ kopieren, in ZNC das Modul
modpython laden und dann je Netz: /msg *status LoadMod --type=network modernirc

Das Archiv liegt je Nutzer und Netz als SQLite-Datei archive.db im
Datenordner des Moduls. Einstellen: /msg *modernirc help

Nur Clients, die sich mit HELLO melden, bekommen Zeilen von diesem Modul.
"""

import datetime
import os
import re
import sqlite3
import time

import znc

MAX_MARKS = 500
MAX_OWN = 100
OWN_LIFETIME = 24 * 60 * 60
MAX_HITS = 200
MAX_WORDS = 10
AROUND = 20
DAY = 24 * 60 * 60

# Formatcodes von mIRC und Terminals, sie würden die Suche zerschneiden.
FORMATTING = re.compile("\x03(\\d{1,2}(,\\d{1,2})?)?|\x04([0-9a-fA-F]{6}(,[0-9a-fA-F]{6})?)?|[\x02\x0f\x11\x16\x1d\x1e\x1f]")


def secret_partner(name):
    """Dienste und der Server: Nachrichten an sie und von ihnen enthalten oft Passwörter."""
    name = name.lower()
    return not name or "@" in name or "." in name or name[0] == "*" or name.endswith("serv") or name in ("q", "x")


class Archive:
    """Die Nachrichten eines Netzes in einer SQLite-Datei mit Volltextindex."""

    def __init__(self, path):
        self.db = sqlite3.connect(path)
        # Sonst könnten auch andere Konten auf dem Rechner mitlesen.
        os.chmod(path, 0o600)
        self.db.execute("PRAGMA journal_mode=WAL")
        self.db.execute("PRAGMA synchronous=NORMAL")
        self.db.create_function("has", 2, lambda text, word: word in text.casefold(), deterministic=True)
        self.db.executescript("""
            CREATE TABLE IF NOT EXISTS messages(id INTEGER PRIMARY KEY, time INTEGER NOT NULL,
                target TEXT NOT NULL, key TEXT NOT NULL, nick TEXT NOT NULL, kind TEXT NOT NULL, text TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS messages_target ON messages(key, time, id);
            CREATE INDEX IF NOT EXISTS messages_time ON messages(time);
            CREATE TABLE IF NOT EXISTS settings(name TEXT PRIMARY KEY, value TEXT NOT NULL);
        """)
        # Die Dreiergruppen finden auch Wortteile. Ältere SQLite-Versionen kennen sie nicht, dann wird ohne Index gesucht.
        try:
            self.db.executescript("""
                CREATE VIRTUAL TABLE IF NOT EXISTS search USING fts5(text, content='messages', content_rowid='id', tokenize='trigram');
                CREATE TRIGGER IF NOT EXISTS messages_added AFTER INSERT ON messages
                    BEGIN INSERT INTO search(rowid, text) VALUES (new.id, new.text); END;
                CREATE TRIGGER IF NOT EXISTS messages_removed AFTER DELETE ON messages
                    BEGIN INSERT INTO search(search, rowid, text) VALUES ('delete', old.id, old.text); END;
            """)
            self.indexed = True
        except sqlite3.OperationalError:
            self.indexed = False
        self.db.commit()

    def setting(self, name, default=""):
        row = self.db.execute("SELECT value FROM settings WHERE name = ?", (name,)).fetchone()
        return row[0] if row else default

    def set(self, name, value):
        with self.db:
            self.db.execute("INSERT OR REPLACE INTO settings VALUES (?, ?)", (name, value))

    def excluded(self):
        return set(self.setting("excluded").split())

    def add(self, when, target, nick, kind, text):
        with self.db:
            self.db.execute("INSERT INTO messages(time, target, key, nick, kind, text) VALUES (?, ?, ?, ?, ?, ?)",
                            (when, target, target.lower(), nick, kind, text))

    def prune(self):
        days = int(self.setting("days", "0"))
        if days > 0:
            with self.db:
                self.db.execute("DELETE FROM messages WHERE time < ?", (int((time.time() - days * DAY) * 1000),))

    COLUMNS = "id, time, target, nick, kind, text"

    def search(self, words, target, limit):
        """Die neuesten Nachrichten, die alle Wörter enthalten."""
        where, values = [], []
        # Die Dreiergruppen beachten Groß und Klein selbst nicht, "ß" bleibt dabei "ß".
        long_words = [w for w in words if len(w) >= 3] if self.indexed else []
        if long_words:
            where.append("id IN (SELECT rowid FROM search WHERE search MATCH ?)")
            values.append(" ".join('"%s"' % w.replace('"', '""') for w in long_words))
        for word in words:
            if word not in long_words:
                where.append("has(text, ?)")
                values.append(word.casefold())
        if target:
            where.append("key = ?")
            values.append(target.lower())
        return self.db.execute("SELECT %s FROM messages WHERE %s ORDER BY time DESC, id DESC LIMIT ?" % (
            self.COLUMNS, " AND ".join(where) or "1"), values + [limit]).fetchall()

    def around(self, number):
        """Eine Nachricht mit den Zeilen davor und danach im selben Gespräch."""
        row = self.db.execute("SELECT key, time FROM messages WHERE id = ?", (number,)).fetchone()
        if row is None:
            return []
        key, when = row
        before = self.db.execute("SELECT %s FROM messages WHERE key = ? AND (time, id) < (?, ?) ORDER BY time DESC, id DESC LIMIT ?" % self.COLUMNS,
                                 (key, when, number, AROUND)).fetchall()
        after = self.db.execute("SELECT %s FROM messages WHERE key = ? AND (time, id) >= (?, ?) ORDER BY time, id LIMIT ?" % self.COLUMNS,
                                (key, when, number, AROUND + 1)).fetchall()
        return before[::-1] + after

    def before(self, target, when, number, limit):
        """Die neuesten Nachrichten eines Gesprächs, die vor der genannten liegen."""
        return self.db.execute("SELECT %s FROM messages WHERE key = ? AND (time, id) < (?, ?) ORDER BY time DESC, id DESC LIMIT ?" % self.COLUMNS,
                               (target.lower(), when, number, limit)).fetchall()

    def status(self):
        count, oldest = self.db.execute("SELECT count(*), min(time) FROM messages").fetchone()
        return count, oldest

    def close(self):
        self.db.close()


class modernirc(znc.Module):
    description = "Read position and long-term message archive for Modern IRC Client"
    module_types = [znc.CModInfo.NetworkModule]

    def OnLoad(self, args, message):
        self.clients = {}
        self.archive = None
        self.pruned = 0
        self.failed = False
        try:
            self.archive = Archive(os.path.join(self.GetSavePath(), "archive.db"))
        except (sqlite3.Error, OSError) as error:
            # Lesestand und eigene Nachrichten funktionieren auch ohne Archiv.
            message.s = "The archive is not available: %s" % error
        return True

    def OnShutdown(self):
        if self.archive is not None:
            self.archive.close()
            self.archive = None

    @staticmethod
    def key(client):
        return int(client.this)

    def others(self):
        current = self.GetClient()
        mine = None if current is None else self.key(current)
        return [c for k, c in self.clients.items() if k != mine]

    def entries(self, prefix):
        """Gespeicherte Einträge einer Art, die ältesten zuerst."""
        found = [(k, v) for k, v in self.nv.items() if k.startswith(prefix)]
        return sorted(found, key=lambda e: int(e[1].split(" ", 1)[0]))

    def trim(self, prefix, limit):
        for key, _ in self.entries(prefix)[:-limit]:
            del self.nv[key]

    def reply(self, client, text):
        client.PutClient(":*modernirc!modernirc@znc.in PRIVMSG %s :%s" % (self.GetNetwork().GetCurNick(), text))

    def own_line(self, client, when, target, text):
        stamp = datetime.datetime.fromtimestamp(when / 1000, datetime.timezone.utc)
        client.PutClient("@time=%s :%s!%s@znc.in PRIVMSG %s :%s" % (
            stamp.strftime("%Y-%m-%dT%H:%M:%S.") + "%03dZ" % (when % 1000),
            self.GetNetwork().GetCurNick(), self.GetUser().GetIdent(), target, text))

    # ---- Befehle ----

    def OnModCommand(self, command):
        client = self.GetClient()
        if client is None:
            return
        words = str(command).split()
        verb = words[0] if words else ""
        if words[:1] == ["HELLO"]:
            self.clients[self.key(client)] = client
            # Stufe 2: mit Archiv. Stufe 3: Älteres lässt sich nachladen.
            self.reply(client, "HELLO %d" % (1 if self.archive is None else 3))
            oldest = (time.time() - OWN_LIFETIME) * 1000
            for key, value in self.entries("m:"):
                when, target, text = value.split(" ", 2)
                if int(when) < oldest:
                    del self.nv[key]
                else:
                    self.own_line(client, int(when), target, text)
            for _, value in self.entries("r:"):
                self.reply(client, "READ " + value)
        elif len(words) == 2 and verb == "READ":
            # Die Zeit setzt der Bouncer, so spielt die Uhr der Geräte keine Rolle.
            value = "%d %s" % (time.time() * 1000, words[1])
            self.nv["r:" + words[1].lower()] = value
            self.trim("r:", MAX_MARKS)
            for other in self.others():
                self.reply(other, "READ " + value)
        elif len(words) >= 4 and verb == "SEARCH" and words[1].isdecimal() and words[2].isdecimal():
            # SEARCH <Anfrage> <Höchstzahl> <Gespräch oder *> <Wörter>
            target = "" if words[3] == "*" else words[3]
            limit = max(1, min(int(words[2]), MAX_HITS))
            # Ein Treffer mehr zeigt, ob es noch ältere gibt.
            self.send_rows(client, words[1], limit, lambda: self.archive.search(words[4:4 + MAX_WORDS], target, limit + 1))
        elif len(words) == 3 and verb == "AROUND" and words[1].isdecimal() and words[2].isdecimal():
            self.send_rows(client, words[1], 2 * AROUND + 1, lambda: self.archive.around(int(words[2])))
        elif len(words) == 6 and verb == "BEFORE" and all(words[i].isdecimal() for i in (1, 2, 4, 5)):
            # BEFORE <Anfrage> <Höchstzahl> <Gespräch> <Zeit> <Nummer>, die Antwort beginnt mit der neuesten.
            limit = max(1, min(int(words[2]), MAX_HITS))
            self.send_rows(client, words[1], limit, lambda: self.archive.before(words[3], int(words[4]), int(words[5]), limit + 1))
        else:
            try:
                self.settings_command(verb.lower(), words[1:])
            except (sqlite3.Error, OSError) as error:
                self.PutModule("The archive failed: %s" % error)

    def send_rows(self, client, request, limit, query):
        rows = []
        if self.archive is not None:
            try:
                rows = query()
            except (sqlite3.Error, OverflowError) as error:
                self.PutModule("The search failed: %s" % error)
        for number, when, target, nick, kind, text in rows[:limit]:
            self.reply(client, "HIT %s %d %d %s %s %s %s" % (request, number, when, target, nick, kind, text))
        self.reply(client, "END %s %d" % (request, len(rows) > limit))

    def settings_command(self, verb, args):
        if self.archive is None:
            self.PutModule("The archive is not available.")
        elif verb == "status":
            count, oldest = self.archive.status()
            since = "" if oldest is None else " since " + datetime.date.fromtimestamp(oldest / 1000).isoformat()
            days = int(self.archive.setting("days", "0"))
            self.PutModule("Archive %s: %d messages%s, kept %s. Excluded: %s" % (
                "off" if self.archive.setting("off") else "on", count, since,
                "%d days" % days if days else "forever", " ".join(sorted(self.archive.excluded())) or "nothing"))
        elif verb in ("on", "off") and not args:
            self.archive.set("off", "1" if verb == "off" else "")
            self.PutModule("Archive %s." % verb)
        elif verb == "keep" and len(args) == 1 and args[0].isdecimal() and len(args[0]) < 6:
            self.archive.set("days", args[0])
            self.archive.prune()
            self.PutModule("Messages are kept %s." % ("%s days" % args[0] if int(args[0]) else "forever"))
        elif verb in ("exclude", "include") and len(args) == 1:
            excluded = self.archive.excluded()
            (excluded.add if verb == "exclude" else excluded.discard)(args[0].lower())
            self.archive.set("excluded", " ".join(sorted(excluded)))
            self.PutModule("%s is %s the archive from now on." % (args[0], "left out of" if verb == "exclude" else "part of"))
        else:
            self.PutModule("Commands: status, on, off, keep <days> (0 = forever), exclude <#channel or nick>, include <#channel or nick>")

    def OnClientDisconnect(self):
        client = self.GetClient()
        if client is not None:
            self.clients.pop(self.key(client), None)

    # ---- Mitschreiben ----

    def store(self, target, nick, kind, text, private):
        # CTCP, auch verschlüsselte Nachrichten, lässt sich nicht sinnvoll durchsuchen.
        if self.archive is None or text.startswith("\x01") or (private and secret_partner(target)):
            return
        try:
            if self.archive.setting("off") or target.lower() in self.archive.excluded():
                return
            # Ungültige Zeichen aus alten Zeichensätzen nimmt SQLite nicht an.
            text = FORMATTING.sub("", text).encode("utf-8", "replace").decode("utf-8")
            if not text:
                return
            self.archive.add(int(time.time() * 1000), target, nick, kind, text)
            if time.time() - self.pruned > DAY:
                self.pruned = time.time()
                self.archive.prune()
        except (sqlite3.Error, OSError) as error:
            # Einmal reicht, die Nachricht selbst geht trotzdem ihren Weg.
            if not self.failed:
                self.failed = True
                self.PutModule("The archive could not be written: %s" % error)

    def from_channel(self, message, kind):
        self.store(message.GetChan().GetName(), message.GetNick().GetNick(), kind, message.GetText(), False)
        return znc.CONTINUE

    def from_private(self, message, kind):
        nick = message.GetNick().GetNick()
        self.store(nick, nick, kind, message.GetText(), True)
        return znc.CONTINUE

    def from_user(self, message, kind):
        target = message.GetTarget()
        private = not target.startswith(("#", "&", "+", "!"))
        self.store(target, self.GetNetwork().GetCurNick(), kind, message.GetText(), private)

    def OnChanTextMessage(self, message):
        return self.from_channel(message, "msg")

    def OnChanActionMessage(self, message):
        return self.from_channel(message, "action")

    def OnChanNoticeMessage(self, message):
        return self.from_channel(message, "notice")

    def OnPrivTextMessage(self, message):
        return self.from_private(message, "msg")

    def OnPrivActionMessage(self, message):
        return self.from_private(message, "action")

    def OnPrivNoticeMessage(self, message):
        return self.from_private(message, "notice")

    def OnUserNoticeMessage(self, message):
        self.from_user(message, "notice")
        return znc.CONTINUE

    def remember_own(self, target, text):
        name = target.lower()
        # Nachrichten an Dienste enthalten oft Passwörter, die bleiben nirgends liegen.
        if not name or name[0] in "#&+!*" or "@" in name or name.endswith("serv") or name in ("q", "x"):
            return
        when = int(time.time() * 1000)
        for other in self.others():
            self.own_line(other, when, target, text)
        number = 0
        while "m:%d.%d" % (when, number) in self.nv:
            number += 1
        self.nv["m:%d.%d" % (when, number)] = "%d %s %s" % (when, target, text)
        self.trim("m:", MAX_OWN)

    def OnUserTextMessage(self, message):
        self.from_user(message, "msg")
        text = message.GetText()
        # CTCP, auch verschlüsselte Nachrichten, hilft den anderen Geräten nicht.
        if not text.startswith("\x01"):
            self.remember_own(message.GetTarget(), text)
        return znc.CONTINUE

    def OnUserActionMessage(self, message):
        self.from_user(message, "action")
        self.remember_own(message.GetTarget(), "\x01ACTION %s\x01" % message.GetText())
        return znc.CONTINUE
