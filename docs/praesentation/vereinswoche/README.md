# „Eine turbulente Woche beim SC26 Greven“

Präsentation für Vorstände, Trainerinnen und Trainer und Familien: Samstag bis Freitag im erfundenen SC26 Greven, mit **echten Bildschirmfotos** der laufenden Anwendung.
Verein, Personen und Beträge sind erfunden (Demodaten).

| Datei | Inhalt |
| --- | --- |
| `vereinswoche.pptx`, `vereinswoche.pdf` | die Präsentation (bearbeitbar, mit Sprechernotizen) und als PDF |
| `drehbuch.md` | Ablauf nach Tagen mit Zeit, Person, Modulen, Bild, Nutzen und Sprechernotiz (erzeugt) |
| `szenen.py` | Texte der Folien → `folien.json` und `drehbuch.md` |
| `aufnahmen.json` | Aufnahmeliste: Uhrzeit, Abschnitt der Woche, Konto, Seite, Klicks, Bild |
| `bilder.py` | Bildschirmfotos zuschneiden und als JPEG nach `bilder/` legen |

## Neu aufnehmen

Die Ereignisse legt `src/VereinPerfekt.Web/Startdaten/Vereinswoche.cs` über die echten Dienste an, Abschnitt für Abschnitt und jeweils zur passenden Uhrzeit. Das geht nur in der Entwicklung und
nur mit gestellter Uhr (`Entwicklung:Zeitpunkt`). Bitte eine **eigene, leere Datenbank** nehmen: Die Woche läuft je Datenbank einmal.

1. Anwendung starten mit `ASPNETCORE_ENVIRONMENT=Development`, `ASPNETCORE_URLS=http://localhost:5310`, `Entwicklung__Zeitpunkt=2027-04-13T18:00:00+02:00` und einer eigenen Datenbank in
   `ConnectionStrings__Verein`.
2. `node werkzeuge/app-bilder.mjs docs/praesentation/vereinswoche/aufnahmen.json <ordner>` (braucht Chrome oder Edge, knapp drei Minuten)
3. `py -3 docs/praesentation/vereinswoche/bilder.py <ordner>`
4. `py -3 docs/praesentation/vereinswoche/szenen.py`, dann `py -3 werkzeuge/praesentation.py vereinswoche` (python-pptx und Pillow)
5. `.\werkzeuge\praesentation-pdf.ps1` (PowerPoint)
