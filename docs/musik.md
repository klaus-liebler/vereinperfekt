# Musik im Medienpult: Nachweise

Im Repository liegt keine Musik, nur die Liste [`musikliste.json`](../src/VereinPerfekt.Web/medien/musikliste.json) mit Adresse, Lizenz und Prüfsumme. Der Server
lädt die Stücke beim ersten Start in seinen Medienordner (FA-2611). Das Medienpult nennt Urheber, Lizenz und Quelle, solange ein Stück läuft.

| Stück | Urheber | Lizenz | Quelle |
| --- | --- | --- | --- |
| Cyclist surge (Tour de France) | Thomas Bresson (ComputerHotline), KI-generiert | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:ComputerHotline_-_Cyclist_surge_(Tour_de_France).mp3) |
| Tor-Jingle (Auszug): aus „Cyclist surge“, 5 Sekunden ab Minute 18:32, am Ende ausgeblendet | wie oben | wie oben | wie oben |
| On the ice (music for an ice skating show) | Thomas Bresson (ComputerHotline), KI-generiert | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:ComputerHotline_-_On_the_ice_(music_for_an_ice_skating_show).mp3) |

Fanfare, Hupe, Pfiff, Gong, Trommelwirbel, Applaus und die Stücke „Hallenbeat“ und „Ruhiger Ausklang“ erzeugt der Browser selbst (`web/src/regie/klang.ts`).

## Eigene Musik auf dem Server

Dateien (MP3, OGG, WAV, M4A) in `eigene` im Medienordner stehen nach dem nächsten Start, spätestens nach einer Stunde, im Pult. Das ist auch der Weg für Stücke von
Pixabay: Deren Lizenz erlaubt das Abspielen im Verein, aber nicht, die Datei weiterzugeben. Deshalb gehören sie nicht in dieses Repository. Eine Begleitdatei
gleichen Namens nennt Urheber und Lizenz, z. B. `einlauf.json` zu `einlauf.mp3`:

```json
{ "titel": "Einlauf", "kuenstler": "Name bei Pixabay", "art": "Musik", "lizenz": "Pixabay", "quelle": "https://pixabay.com/music/…", "gema": false }
```

`art`: `Musik`, `Jingle` oder `Spot`. `lizenz`: `EigeneAufnahme`, `Gekauft`, `Cc0`, `CcBy`, `CcBySa`, `Pixabay` oder `Andere`. Ohne Begleitdatei steht das Stück mit
„Lizenz unbekannt, vor öffentlicher Nutzung prüfen“ im Pult; die Angaben lassen sich auf der Seite „Hallenregie“ des Turniers nachtragen.
