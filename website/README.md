# Webseite

Statische Seite für irc.wtf. Ausgeliefert wird nur der Ordner `public/`, über GitHub Pages (`.github/workflows/pages.yml`).

- Texte und Name stehen in `build.py`, danach `python3 website/build.py` ausführen und `public/` mit einchecken.
- Die Seite lädt nichts von fremden Servern und verlinkt Downloads und Quellcode auf GitHub.
- Screenshots sind 1024×760 groß, mit erfundenen Namen, je Sprache eine Fassung (`img/<name>-de.webp`, `-en.webp`).
