"""Prüft das Archiv ohne laufenden ZNC: python3 -m unittest discover -s znc"""

import os
import sys
import tempfile
import time
import types
import unittest

# Das Modul "znc" gibt es nur innerhalb von ZNC.
stub = types.ModuleType("znc")
stub.Module = object
stub.CONTINUE = None
stub.CModInfo = types.SimpleNamespace(NetworkModule=0)
sys.modules.setdefault("znc", stub)

import modernirc


class ArchiveTest(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.archive = modernirc.Archive(os.path.join(folder.name, "archive.db"))
        self.addCleanup(self.archive.close)

    def add(self, text, target="#a", days_ago=0):
        self.archive.add(int((time.time() - days_ago * modernirc.DAY) * 1000), target, "bert", "msg", text)

    def texts(self, *words, target="", limit=10):
        return [row[5] for row in self.archive.search(list(words), target, limit)]

    def test_search_finds_parts_of_words_and_short_words(self):
        self.add("Die Straßenbahn kommt zu spät", days_ago=1)
        self.add("ÄPFEL und Birnen", target="Carl")
        self.assertEqual(self.texts("bahn"), ["Die Straßenbahn kommt zu spät"])
        self.assertEqual(self.texts("straßen", "zu"), ["Die Straßenbahn kommt zu spät"])
        self.assertEqual(self.texts("äpfel", target="carl"), ["ÄPFEL und Birnen"])
        self.assertEqual(self.texts("äpfel", target="#a"), [])
        # Anführungszeichen und Wörter wie AND sind Text, keine Suchbefehle.
        self.assertEqual(self.texts('"und', "AND("), [])

    def test_around_stays_in_the_conversation(self):
        for number in range(50):
            self.add("zeile %d" % number)
            self.add("anderswo %d" % number, target="#b")
        middle = self.archive.search(["zeile", "25"], "", 1)[0][0]
        lines = [row[5] for row in self.archive.around(middle)]
        self.assertEqual(lines, ["zeile %d" % n for n in range(5, 46)])

    def test_older_messages_come_page_by_page(self):
        for number in range(5):
            self.add("zeile %d" % number, days_ago=5 - number)
        newest = self.archive.before("#A", 2**62, 2**62, 2)
        self.assertEqual([row[5] for row in newest], ["zeile 4", "zeile 3"])
        number, when = newest[-1][:2]
        self.assertEqual([row[5] for row in self.archive.before("#a", when, number, 9)], ["zeile 2", "zeile 1", "zeile 0"])

    def test_old_messages_are_removed_from_the_index_too(self):
        self.add("uralt", days_ago=40)
        self.add("neu")
        self.archive.set("days", "30")
        self.archive.prune()
        self.assertEqual(self.texts("uralt"), [])
        self.assertEqual(self.archive.status()[0], 1)

    def test_services_are_not_stored(self):
        for name in ("NickServ", "*status", "irc.libera.chat", "q", "Q@CServe.quakenet.org"):
            self.assertTrue(modernirc.secret_partner(name), name)
        self.assertFalse(modernirc.secret_partner("bert"))


if __name__ == "__main__":
    unittest.main()
