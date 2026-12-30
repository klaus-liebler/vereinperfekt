# Modul 9 – Turnier-Live-Monitor ★

Modul 9 der [Anforderungen](../README.md). Anwendungsfälle (UC-9nn) und funktionale Anforderungen (FA-9nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-901 | Turnierleitung öffnet einen Monitor (Fernseher, Beamer) an einem fremden Gerät: kurze Adresse eintippen oder unter `/m` antippen, ohne Anmeldung | Turnierleitung | Folienplan wählen | 1 |
| UC-902 | Monitor wechselt zwischen laufenden Spielen, Tabellen, K.o.-Baum, „Als Nächstes am Feld 3“ | System | – | 1 |
| UC-903 | Hinweisfolien einblenden: Essensstände (Grill am Eingang, Kuchenbuffet in der Halle), Sponsoren, Fundsachen, Siegerehrung | Veranstaltungsleitung | Zeitplan der Hinweise festlegen | 1 |
| UC-904 | Durchsage-Folie sofort einblenden („Team Blau bitte zu Feld 2“) | Turnierleitung | – | 2 |
| UC-905 | Zuschauer sehen dieselben Inhalte auf dem Handy per QR-Code | Gast | Turnier abonnieren (Push) | 1 |
| UC-906 | Teilnehmende und Zuschauer verfolgen ein Turnier oder einen Lauf live auf dem Handy: Stand, Ergebnisse, nächste Spiele; die Seite hält sich selbst aktuell (Klaus, 20.12.2026) | Gast | eigene Mannschaft oder Startnummer merken | 1 |
| UC-907 | Gäste finden über Monitor oder Handy zu Fundbüro, Menü, Mitgliedsantrag und Ruheraum (Klaus, 20.12.2026) | Gast | Veranstaltungsleitung pflegt Stände und Ruheraum (UC-1411) | 1 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-901 | ✅ Monitoransicht als eigene, schlanke Seite ohne Anmeldung unter einer festen, kurzen Adresse (FA-916), große Schrift, hoher Kontrast, lesbar aus 10 m (Muster: Beamer-Endpunkte aus FraktionPerfekt) | Muss | 1 |
| FA-902 | Folienplan: Reihenfolge, Dauer, Bedingungen („nur während der Gruppenphase“), auf Wunsch eigener Plan je Feldmonitor | Muss | 1 |
| FA-903 | ✅ Hinweise und Werbung als eigene Inhalte mit Bild, Gültigkeit und Ort (Essensverkaufsstellen mit Lageplan) | Muss | 1 |
| FA-904 | Aktualisierung ohne Neuladen; bei Verbindungsverlust letzter Stand mit Zeitstempel | Muss | 1 |
| FA-905 | Auch für den Belegungsplan nutzbar ✅ (FA-706, eigene Seite im Monitor-Layout); Vereinsheim-Infobildschirm mit weiteren Folien offen | Kann | 2 |
| FA-906 | ✅ **Live-Modul für Teilnehmende und Zuschauer** (Klaus, 20.12.2026): schlanke Einzelseiten-Anwendung unter `/live/{code}`, zuerst fürs Handy, ohne Anmeldung, statisch ausgeliefert und ohne Blazor-Verbindung je Zuschauer, gebaut mit Vite, Lit und TypeScript (Klaus, 20.12.2026). Zeigt aktuellen Turnierstand, laufende und nächste Spiele, Tabellen und Ergebnisse; für Läufe FA-2309 | Muss | 1 |
| FA-907 | ✅ **Datenpakete:** Der Server erzeugt jedes Paket einmal, unabhängig von der Zahl der Zuschauer, als versioniertes JSON (ETag, Cache-Control, komprimiert). Ein neues Paket entsteht nur, wenn sich sein Inhalt geändert hat | Muss | 1 |
| FA-908 | ✅ **Takt:** Die erste Änderung nach einer Ruhephase geht sofort hinaus, danach je Paket höchstens alle N Sekunden; die letzte Änderung geht nie verloren. N ist je Veranstaltung einstellbar, Vorgabe 15 s für Turniere, 30 s für Läufe (Klaus, 20.12.2026) | Muss | 1 |
| FA-909 | ✅ **Melden statt senden:** Ein Kanal meldet nur „Paket X hat jetzt Version 17“, der Client lädt das Paket per HTTP. Er abonniert nur die Pakete, die er gerade anzeigt. Nach einem Abbruch verbindet er sich mit wachsendem, zufällig gestreutem Abstand neu und gleicht zuerst die Versionen ab; ohne Kanal fragt er alle N Sekunden. Kanal: Server-Sent Events; SignalR wie in Podium nur, falls später ein Rückkanal nötig wird | Muss | 1 |
| FA-910 | ✅ **Pakete fachlich geschnitten**, beim Turnier je Gruppe, je Feld, Endrunde und Spielplan, dazu ein Verzeichnis der Pakete mit Version. Höchstens 64 KiB je Paket vor der Komprimierung; größere werden geteilt | Muss | 1 |
| FA-911 | ✅ **Neuladen überflüssig machen:** immer sichtbar „Live – aktualisiert vor 12 s“, bei Abbruch „Verbindung unterbrochen, wird neu aufgebaut“ mit dem letzten Stand (FA-904). F5 und Strg+R zeigen kurz „Nicht nötig, die Seite aktualisiert sich selbst“; auf dem Handy löst Ziehen kein Neuladen aus (`overscroll-behavior`). Kein `beforeunload`-Dialog, siehe Regeln | Muss | 1 |
| FA-912 | ✅ **Inklusion und Datenschutz** (Q-21, Q-25): je Wettbewerb einstellbar, ob es eine öffentliche Rangliste gibt, bei Kindern Vorgabe „nein“; Namen nur mit Einwilligung, sonst Startnummer bzw. nur die Mannschaft. Was nicht öffentlich ist, steht auch nicht im Datenpaket. Neues wird höflich vorgelesen (`aria-live="polite"`), der Fokus springt nicht, keine Animation bei `prefers-reduced-motion` | Muss | 1 |
| FA-913 | Teil 1 ✅ (Toranimation, je Turnier bewegt, ruhig oder aus; nennt die Mannschaft, nie Torschützen): **Monitor und Leinwand mit three.js** als eigenes Programmpaket nach dem Vorbild der Bühne in Podium (Wunsch Klaus, 20.12.2026); Inhalte aus dem Folienplan (FA-902) und denselben Datenpaketen. Eine ruhige Variante ohne Bewegung ist Pflicht und gilt von selbst bei `prefers-reduced-motion`; ohne 3D-Unterstützung erscheint die heutige Monitoransicht. Ausbauschritt nach der Handy-Seite | Soll | 2 |
| FA-914 | ✅ **Service für Gäste** (Wortlaut Klaus, 20.12.2026): „Etwas verloren oder gefunden? Hier Fundbüro!“, „Hunger oder Durst? Hier unser Menü!“, „In den Verein eintreten? Hier Antrag ausfüllen!“, „Du oder Dein Kind brauchen etwas Ruhe? Hier entlang!“. Eine Folie mit QR-Codes im Folienplan (FA-902, in der Vorgabe enthalten) und ein Bereich „Service“ auf der Live-Seite (Datenpaket `service`, Turniere und Läufe). Menü und Ruheraum nur, wenn sie eingetragen sind; bei Veranstaltungen fremder Vereine nichts | Muss | 1 |
| FA-915 | ✅ **Feldmonitor** (Klaus, 21.12.2026): Ist ein Monitor genau einem Feld zugeordnet, steht der Spielstand dieses Felds immer da, einzige Ausnahme ist die Toranimation. Breite Inhalte (weitere Spiele, Ergebnisse, Hinweise, Sponsoren, Service) kommen von unten und machen den Spielstand niedriger, schmale (Tabelle der Gruppe, Endrunde, Fundsachen) von rechts und machen ihn schmaler; auf hochkant hängenden Monitoren kommt alles von unten. Zwischen zwei Einschüben gehört der Bildschirm 6 Sekunden dem Spielstand. Gezeigt wird das laufende Spiel mit Spieluhr, danach mindestens 3 Minuten der Endstand, dann das nächste Spiel. Bei `prefers-reduced-motion` wechselt das Bild ohne Flug | Muss | 1 |
| FA-916 | ✅ **Feste Adressen** (Klaus, 21.12.2026): Monitoradressen stehen fest, sobald das Turnier angelegt ist: `/m/{Code}` für alle Felder, `/m/{Code}/1` für Feld 1. Der Code hat fünf Zeichen ohne verwechselbare, damit man ihn sich merken und am Gerät eintippen kann. Die Live-Kontrolle zeigt dauerhaft alle Adressen mit QR-Code und zum Kopieren, geordnet nach „Live-Seite für Zuschauer“, „Live-Monitore“ und „Spielsteuerung für Schiedsrichter“. Feld-Links lassen sich einzeln erneuern, der alte gilt dann nicht mehr. Zwei volle Tage nach dem Turniertag räumt die Automatik die Adressen von Monitoren, Feldern und Medienpult auf (mit Protokoll); danach steht dort ein freundlicher Hinweis | Muss | 1 |

## Regeln zum Live-Modul (umgesetzt für Turniere, Fahrplan I4b)

- **Warum kein `beforeunload`?** Klaus wünscht einen Hinweis, dass Neuladen nichts bringt. Aktuelle Browser zeigen dort keinen eigenen Text, sondern
  nur eine allgemeine Frage, die auch beim Schließen und beim Antippen eines Links erscheint; außerdem kann die Seite dann nicht mehr sofort aus dem
  Zurück-Speicher des Browsers kommen. Deshalb FA-911. Der Knopf „Neu laden“ im Browser lässt sich nicht abfangen; die Seite lädt dann
  einfach neu, und das ist billig, weil die Pakete zwischengespeichert sind.
- **Warum 64 KiB?** Geschätzt passen rund 1.000 Ergebniszeilen hinein, komprimiert etwa 10 bis 15 KiB. Bei 4 KiB wären es rund 60 Zeilen und für
  einen großen Lauf weit über hundert Pakete. ⚑ Mit echten Daten nachmessen.
- **Rechte an einer Stelle:** Der Server entscheidet beim Erzeugen des Pakets, was öffentlich ist; der Client filtert nie. Ein Widerruf der Einwilligung
  erzeugt sofort ein neues Paket, ohne auf den Takt zu warten.
- **Link und QR-Code** stehen bei der Turnierleitung und lassen sich jederzeit neu anzeigen. Der Code ist kurz und fest, aber kein Geheimnis: Die Seite
  zeigt nur, was ohnehin öffentlich ist.
- **Keine öffentliche Tabelle** gilt auch für Live-Ansicht und Monitor. Vorgabe beim Anlegen: aus, wenn der älteste zugelassene Jahrgang in dem Jahr
  höchstens 11 wird (bis E-Jugend; Klaus, 20.12.2026); ohne Jahrgangsangabe an. Die Turnierleitung sieht die Tabelle immer.
- **Einzelturnier** (Schach, Tischtennis; Einstellung am Turnier): Gemeldet werden Personen. Bei der Meldung gibt es das Häkchen „Name öffentlich in
  Live-Ansicht, Monitor und Ergebnissen zeigen“, Vorgabe aus (Klaus, 20.12.2026). Ohne Häkchen steht überall öffentlich nur „Startnr. 7“, auch auf der
  Seite am Feld. Alle Namen sieht nur die Turnierleitung, nicht jedes angemeldete Mitglied.
- **Wer willigt ein?** Die volljährige Person selbst, sonst Erziehungsberechtigte oder rechtliche Betreuung. Sind nach der Ausschreibung alle minderjährig,
  lässt das System nur Letzteres zu; sonst gilt die Angabe bei der Meldung ⚑. Eintragen und widerrufen können Turnierleitung und meldender Verein, auch
  nach Meldeschluss und Auslosung.
- **Mitglieder entscheiden selbst** (30.12.2026): Die Turnierleitung meldet Mitglieder der ausrichtenden Abteilung aus der Liste oder ordnet eine von Hand eingetragene Meldung später zu. Die
  Person bzw. die Eltern bekommen eine Nachricht und entscheiden unter „Turniere“, „Name öffentlich?“. Ein Elternteil mit dem Recht zur Einwilligung genügt; widerrufen darf auch das Kind selbst.
  Wird die Person anonymisiert, bleibt nur die Startnummer. Bei Gästen kennt der Verein die Person nicht; dort bleibt es beim bisherigen Weg.
- **Bild und Lageplan auf Hinweisfolien** (FA-903): Jede Folie kann ein Bild haben. Den Lageplan gibt es einmal je Turnier; ein Raster wie auf einem Stadtplan (A bis J, 1 bis 10) sagt, wo der
  Hinweis gilt. Das Feld lässt sich antippen oder eintippen, damit es auch ohne Maus geht. Beide Bilder brauchen eine Beschreibung und sind nur abrufbar, solange sie auf einem Monitor stehen können.
- **QR-Code der Live-Seite** ist eine eigene Folie und in der Vorgabe enthalten, auch nach dem Turnier.
- **Überschriften:** Tabellen, Monitor und Live-Seite nennen im Einzelturnier „Name“ statt „Mannschaft“.
- **Widerruf** wirkt sofort auf neue Abrufe, ohne auf den Takt zu warten. Was ein Gerät schon geladen hat, lässt sich nicht zurückholen.
- **Im Hintergrund** trennt die Seite nach einer Minute die Verbindung und holt beim Zurückkehren alles nach. Das schont den Akku.
- **Bestehende Seiten:** `/turniere/{id}/live` und `/monitor` bleiben vorerst. Monitore können später dieselben Pakete lesen.
- **Warum so kurze Codes?** Der Monitor zeigt nur, was ohnehin öffentlich ist, und nimmt keine Eingaben an; der Code ist eine Adresse, kein Geheimnis
  (Rate-Limit gegen Durchprobieren). Links zur Spielsteuerung haben acht Zeichen, weil sie schreiben dürfen. Die Turnierleitung sieht sie jederzeit
  wieder; dafür liegt der Code verschlüsselt neben seinem Hash und wird mit dem Widerruf gelöscht.
