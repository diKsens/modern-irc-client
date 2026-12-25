"""ZNC-Modul für Modern IRC Client: gleicht den Lesestand zwischen Geräten ab
und zeigt eigene private Nachrichten auch auf den anderen Geräten.

Installation: diese Datei nach ~/.znc/modules/ kopieren, in ZNC das Modul
modpython laden und dann je Netz: /msg *status LoadMod --type=network modernirc

Nur Clients, die sich mit HELLO melden, bekommen Zeilen von diesem Modul.
"""

import datetime
import time

import znc

MAX_MARKS = 500
MAX_OWN = 100
OWN_LIFETIME = 24 * 60 * 60


class modernirc(znc.Module):
    description = "Shares the read position between devices running Modern IRC Client"
    module_types = [znc.CModInfo.NetworkModule]

    def OnLoad(self, args, message):
        self.clients = {}
        return True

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

    def OnModCommand(self, command):
        client = self.GetClient()
        if client is None:
            return
        words = str(command).split()
        if words[:1] == ["HELLO"]:
            self.clients[self.key(client)] = client
            self.reply(client, "HELLO 1")
            oldest = (time.time() - OWN_LIFETIME) * 1000
            for key, value in self.entries("m:"):
                when, target, text = value.split(" ", 2)
                if int(when) < oldest:
                    del self.nv[key]
                else:
                    self.own_line(client, int(when), target, text)
            for _, value in self.entries("r:"):
                self.reply(client, "READ " + value)
        elif len(words) == 2 and words[0] == "READ":
            # Die Zeit setzt der Bouncer, so spielt die Uhr der Geräte keine Rolle.
            value = "%d %s" % (time.time() * 1000, words[1])
            self.nv["r:" + words[1].lower()] = value
            self.trim("r:", MAX_MARKS)
            for other in self.others():
                self.reply(other, "READ " + value)
        else:
            self.PutModule("This module works on its own with Modern IRC Client, there are no commands.")

    def OnClientDisconnect(self):
        client = self.GetClient()
        if client is not None:
            self.clients.pop(self.key(client), None)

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
        text = message.GetText()
        # CTCP, auch verschlüsselte Nachrichten, hilft den anderen Geräten nicht.
        if not text.startswith("\x01"):
            self.remember_own(message.GetTarget(), text)
        return znc.CONTINUE

    def OnUserActionMessage(self, message):
        self.remember_own(message.GetTarget(), "\x01ACTION %s\x01" % message.GetText())
        return znc.CONTINUE
