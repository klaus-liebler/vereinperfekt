# Modul 27 – Repertoire, Aufführungen und Rechte

Modul 27 der [Anforderungen](../README.md). Anwendungsfälle (UC-27nn) und funktionale Anforderungen (FA-27nn).
Stand: 27.12.2026, im Bau (Klaus: „Umsetzen!“): Werke, Material, Import, Einstudieren und Programmfolge stehen; es folgen Meldefristen, Aufführungsrechte und Katalogabfrage. Löst das Notenarchiv (UC-1605) ab.

## Idee (Klaus, 26.12.2026)

Aus der Frage nach einer Notenverwaltung wurde ein Modul für alle Vereine, die etwas aufführen. Es beantwortet vier Fragen: Was können wir aufführen, wer übernimmt
welchen Teil, welches Material haben wir, und welche Rechte hängen daran? Begonnen wird mit **Musik und Theater**; trägt das Modell beide, passt der Rest meist auch.

| Baustein | Musik | Theater | Sport und Tanz | Karneval |
| --- | --- | --- | --- | --- |
| **Werk** | Musikstück | Theaterstück | Choreografie, Kür | Sketch, Büttenrede |
| **Teil** | Stimme (1. Trompete in B) | Rolle, Technik | Position | Rolle |
| **Besetzung** (Modul 7) | wer spielt welche Stimme | wer spielt wen, Zweitbesetzung | Aufstellung | Mitwirkende |
| **Material** (Modul 16) | Notensatz | Textbuch, Kostüm, Requisite | Musik, Kostüm | Text, Kostüm |
| **Aufführung** (Modul 14) | Konzert | Vorstellung | Auftritt | Sitzung, Umzug |
| **Rechte** | Musikfolge an die GEMA, danach | Aufführungsvertrag mit dem Verlag, vorher | GEMA für die Musik | je nach Text und Musik |

Je Vereinsart ändern sich nur Bezeichnungen und Vorgaben, nicht die Tabellen (Q-15). Einen Verein mit Orchester und Theatergruppe bedient dasselbe Modul: Die Art steht am Werk.
**Nicht hinein** gehören Trainingsübungen, Schachpartien und Satzungen; sie haben weder Besetzung noch Aufführungsrechte.

## Was es schon gibt

| Schon gebaut | Hier genutzt für | Was fehlt |
| --- | --- | --- |
| `Besetzungsposten`, `Besetzung` (UC-705) | wer spielt was, Zweitbesetzung | Bezug zu den Teilen eines Werks |
| `Probenabschnitt`, `Terminabschnitt` (UC-704) | Stück oder Szene im Probenplan | Bezug zum Werk |
| `Inventarstueck` mit Kategorie „Noten und Texte“, `Ausleihe` (Modul 16) | Notensatz, Textbücher, Kostüme mit Lagerplatz, Etikett, Ausgabe | Bezug zum Werk, einzelne Stimme verleihen |
| `Programmpunkt` der Art Konzert oder Vorstellung (Modul 14) | die Aufführung | Programmfolge |
| `Organisation` (FA-232) | Musik- und Theaterverlag | – |
| `Aufgabe` und Checkliste „Konzert“ (UC-1409) | „Noten ausgeben“, „Programm festlegen“ | Frist aus den Regeln zu den Rechten |

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-2701 | ✅ Werk anlegen: von Hand oder mit Treffern aus dem Katalog der Deutschen Nationalbibliothek (DNB) | Notenwart, Regie | Teile und Material ergänzen | 3 |
| UC-2702 | ✅ Vorhandene Notenliste (Excel, CSV) mit Vorschau übernehmen | Notenwart | Fehlende Urheber ergänzen | 3 |
| UC-2703 | ✅ Teile eines Werks pflegen und das Material dazu zuordnen; fehlende Stimmen und Textbücher sehen | Notenwart | Fehlendes nachkaufen, Etikett drucken | 3 |
| UC-2704 | ✅ Repertoire durchsuchen: Titel, Urheber, Schwierigkeit, Dauer, zuletzt aufgeführt, mit der heutigen Besetzung spielbar | Dirigat, Regie | In das Programm einer Aufführung übernehmen | 3 |
| UC-2705 | ✅ Werk mit einer Gruppe einstudieren: Teile den Posten zuordnen, Abschnitte in den Probenplan übernehmen | Dirigat, Regie | Unbesetzte Teile anfragen, Material ausgeben | 3 |
| UC-2706 | ✅ Satz an die Gruppe oder einzelne Stimmen und Textbücher an Mitglieder ausgeben | Notenwart | An die Rückgabe erinnern | 3 |
| UC-2707 | ✅ Programm eines Konzerts zusammenstellen, Dauer sehen, Programmheft drucken | Dirigat, Veranstaltungsleitung | Veranstaltung bei der GEMA anmelden | 3 |
| UC-2708 | ✅ Nach dem Konzert bestätigen, was wirklich gespielt wurde, samt Zugaben, und die Musikfolge als Datei ausgeben | Dirigat, Veranstaltungsleitung | Datei im GEMA-Portal hochladen, als eingereicht vermerken | 3 |
| UC-2709 | ✅ Aufführungsrecht für ein Theaterstück anfragen, Vertrag und Bedingungen festhalten | Regie, Vorstand | Proben planen, Kartenverkauf freigeben | 3 |
| UC-2710 | ✅ Nach der letzten Vorstellung mit dem Verlag abrechnen: Vorstellungen, Besucher, Einnahmen | Kassenwart | Rechnung des Verlags buchen (Modul 3) | 3 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-2701 | ✅ **Werk** mit Art (Musik, Theater, Tanz, Vortrag), Titel, Untertitel, Dauer, Schwierigkeit, Verlag, Verlagsnummer, ISMN oder ISBN, Erscheinungsjahr, ISWC und GEMA-Werknummer. Ein Werk ist die **Fassung**, die der Verein aufführt; eine andere Bearbeitung ist ein eigenes Werk | Muss | 3 |
| FA-2702 | ✅ **Urheber** mit Beitrag (Komposition, Bearbeitung, Text, Übersetzung, Choreografie), je Werk beliebig viele, Nachname und Vorname getrennt. Fehlt die Angabe für eine Meldung, ist das Werk markiert | Muss | 3 |
| FA-2703 | ✅ **Teile** eines Werks mit Reihenfolge, Gruppe (Register, Akt) und „darf fehlen“; Vorlagen für übliche Besetzungen, z. B. Blasorchester ⚑ mit einem Dirigat abstimmen | Muss | 3 |
| FA-2704 | ✅ **Material** sind Inventarstücke, am ganzen Werk oder an einem Teil, mit Anzahl; daraus folgen „fehlt“ und „reicht nicht für die Besetzung“. Ein Kostüm kann zu mehreren Werken gehören | Muss | 3 |
| FA-2705 | ✅ **Einzelne Stimme oder Textbuch ausgeben** (Erweiterung der Ausleihe): nie mehr als vorhanden, Erinnerung und Austrittsprüfung wie bisher (FA-1602, FA-1603) | Muss | 3 |
| FA-2706 | ✅ **Einstudieren:** Das Programm schlägt über gleiche Namen vor, welcher Posten welchen Teil übernimmt, die Leitung bestätigt. Danach zeigt es unbesetzte Teile. Eingeladen wird weiter nach FA-704, auch zu Aufführungen (FA-712) | Muss | 3 |
| FA-2707 | ✅ **Programmfolge** am Programmpunkt Konzert oder Vorstellung: Werke und freie Punkte (Pause, Begrüßung) in Reihenfolge, je Werk auf Wunsch das Ensemble, Gesamtdauer; Programmheft als PDF. „Duplizieren“ übernimmt die Folge, aber keine Bestätigung | Muss | 3 |
| FA-2708 | ✅ **Gespielt ist, was bestätigt ist:** Nach dem Termin hakt die Leitung ab, streicht Ausgelassenes und ergänzt Zugaben. Nur Bestätigtes steht in der Musikfolge und in „zuletzt aufgeführt“ | Muss | 3 |
| FA-2709 | ✅ (im Portal noch nicht ausprobiert ⚑) **Musikfolge für die GEMA** als ausgefüllte Excel-Vorlage aus dem GEMA-Portal, die der Verein einmal hinterlegt, sonst als eigene Liste; vorher eine Prüfliste mit fehlenden Pflichtangaben. Hochladen muss sie der Verein, eine offene Schnittstelle ist nicht bekannt ⚑. Danach vermerkt jemand „eingereicht“ mit Tag. Dieselbe Ausgabe gilt für die gespielten Titel der Hallenregie (FA-2607), falls eine Meldung nötig ist ⚑ | Muss | 3 |
| FA-2710 | ✅ **Fristen als Regel, nicht im Code:** Tage oder Arbeitstage vor oder nach der Aufführung, je Art der Meldung, gültig ab, vom Verein änderbar. Hinweise auf „Heute“ und in der Checkliste werden daraus gerechnet, nicht gespeichert | Muss | 3 |
| FA-2711 | ✅ **Aufführungsrecht** je Werk: Verlag, Zeitraum, höchste Zahl der Vorstellungen, Abgabesatz, Mindestbetrag; Stand benötigt, angefragt, erteilt, abgelehnt, abgerechnet. Ob eine Vorstellung gedeckt ist, wird gerechnet. Der Vertrag liegt in der Ablage | Muss | 3 |
| FA-2712 | ✅ **Warnen, nicht sperren:** Fehlt das Recht oder reicht es nicht (Zeitraum, Zahl der Vorstellungen), steht das am Werk, am Probenplan, an der Vorstellung und vor dem Start des Kartenverkaufs | Muss | 3 |
| FA-2713 | ✅ **Abrechnung mit dem Verlag** aus Kartenverkauf und Abendkasse (Modul 15): Vorstellungen, Besucher, Bruttoeinnahmen, Abgabe als Vorschlag; gebucht wird nach der Rechnung des Verlags | Soll | 3 |
| FA-2714 | ✅ **Katalogabfrage DNB** hinter einem Port (`IWerkkatalog`) mit Mock-Adapter: Suche nach Titel, auch unscharf, und Urheber; nur gedruckte Noten und Texte; Vorschau, übernommen wird erst nach Auswahl. Ohne Netz und ohne Treffer bleibt die Eingabe von Hand | Soll | 3 |
| FA-2715 | ✅ **Import** aus Excel und CSV mit Zuordnung der Spalten, Vorschau und Hinweis auf Doppel wie beim Mitgliederimport (FA-219) | Muss | 3 |
| FA-2716 | ✅ **Keine Notendateien in der ersten Fassung:** Hinweis an der Ablage und am Werk, dass Kopieren und Verteilen von Noten in der Regel die Zustimmung des Rechteinhabers braucht (§ 53 Abs. 4 UrhG ⚑ prüfen) | Muss | 3 |
| FA-2717 | ✅ **Zugängliches Material** (Q-21 ff.): Form je Material (normal, Großdruck, Braille, Leichte Sprache, zum Anhören). Wer welche Form braucht, steht nur im Teilhabeprofil (Modul 6). ⚑ prüfen: erlaubte Kopien für Menschen mit Seh- oder Lesebehinderung (§§ 45a ff. UrhG) | Soll | 3 |
| FA-2718 | ✅ **Bezeichnungen je Vereinsart** (Werk, Teil, Material, Aufführung) im Vereinsprofil, passend zu den vorhandenen Begriffen „Stimmen/Stücke“ und „Rollen/Szenen“ | Muss | 3 |

## Regeln

- **Wer darf was:** Werke, Teile und Material pflegt der Notenwart (Rolle Gerätewart/Notenwart), dazu Vorstand und Geschäftsführung. Programmfolge und Einstudierung pflegt die Leitung der
  Gruppe, die Programmfolge auch die Veranstaltungsleitung. Aufführungsverträge sehen Vorstand, Geschäftsführung, Kasse und Leitung der Gruppe. Das Repertoire lesen alle Mitglieder.
- **Eigene Stimme:** Mitglieder und Eltern sehen beim Termin, was geprobt wird und welchen Teil sie selbst haben. Wer welche Noten geliehen hat, sehen nur die in Modul 16 Genannten.
- **Rollen von Kindern** erscheinen nie öffentlich; das Programmheft nennt Mitwirkende nur nach Auswahl und bei Minderjährigen nur mit Einwilligung (UC-503).
- **Gemeinfrei oder GEMA-frei** entscheidet nie das Programm. Der Verein trägt es ein; auch eine Musikfolge nur mit GEMA-freien Titeln ist laut GEMA zu melden.
- **Beendet statt gelöscht:** Ein ausgemustertes Werk bleibt in alten Programmen stehen.

## GEMA: Stand der Recherche (26.12.2026, ⚑ vor dem Bau prüfen)

| Thema | Ergebnis | Quelle |
| --- | --- | --- |
| Frist der Musikfolge | spätestens 6 Wochen nach der Veranstaltung; bei Konzerten der Unterhaltungsmusik (Tarif U-K) 21 Arbeitstage, genauer Beginn der Zählung ⚑ | [GEMA-Hilfe](https://www.gema.de/help/users/use-music/setlist) |
| Bei fehlender Musikfolge | Zuschlag von 10 %, Nachlässe können entfallen | ebenda |
| Wer meldet | der Veranstalter; er kann einen Link zur Eingabe weitergeben | ebenda |
| Excel | im Portal Vorlage herunterladen, ausfüllen, hochladen, „Titel übernehmen“ | [GEMA-Anleitung](https://www.gema.de/documents/d/guest/online_portal_anleitung_langfassung_allgemein-pdf) (Stand 25.11.2024) |
| Angaben je Titel | Titel, Komponist oder Interpret, Bearbeiter; Verlag laut [Rundverfügung einer Landeskirche](https://www.landeskirche-hannovers.de/damfiles/default/landeskirche/landeskirchenamt-dokumente/abteilung-7/medien-urheberrecht/Rundverf-gung-G-10_2023---Meldungen-von-GEMA-pflichtigen-Veranstaltungen.pdf-f63a2d1fc6edcd8815d5e2031ab07647.pdf) von 2023 nicht mehr nötig, Zahl der Mitwirkenden schon | Anleitung und Rundverfügung |
| Spalten der Vorlage | **gelesen (27.12.2026, Version 1.1):** Blatt „Setlist Template“, Köpfe in Zeile 19 und 20, 145 Titel ab Zeile 21; weitere Zeilen sind zwar vorhanden, aber ausgeblendet und gesperrt. Aufbau unten | Vorlage aus dem GEMA-Portal |
| Pflichtangaben | Mit Stern: Titel, Anzahl Musiker/Sänger, Spieldauer, Interpret/Komponist, Live/Tonträger, veröffentlichtes Werk. Laut Hinweistext gelten Spieldauer und Anzahl nur bei Theater und klassischen Konzerten bzw. klassischen Konzerten, die Veröffentlichung nur beim Tonträger. ⚑ ob das Portal ohne Spieldauer und Anzahl annimmt | ebenda |
| Verbandsverträge | Je Verband verschieden. Beispiel Baden-Württemberg (Leitfaden von 2022): Konzerte ohne bezahlte Mitwirkende sind abgegolten, müssen aber gemeldet werden, die Veranstaltung bis 10 Tage danach | [Leitfaden](https://www.bmkvbc.de/wp-content/uploads/GEMA-Leitfaden-2022.pdf) |
| Pauschalvertrag Nordrhein-Westfalen | seit 1.7.2026 für Vereinsfeste ohne Eintritt; Konzerte sind ausgenommen | [Deutsches Musikinformationszentrum](https://miz.org/de/nachrichten/landesmusikrat-nrw-sieht-begrenzten-nutzen-der-neuen-gema-pauschalvereinbarung-fuer-choere-und-musikensembles) |

**Woher die Spalten der Vorlage kommen** (Zuordnung nur in `Gemavorlage`):

| Spalte | Inhalt |
| --- | --- |
| A Werknummer, O ISWC, J Verlag | vom Werk |
| B Titel, C Satzangabe/sonstige Titel | Titel des Werks; Untertitel und gespielte Sätze |
| D Anzahl, E Spieldauer (MM:SS, Text) | je gespieltem Stück; Dauer sonst vom Werk, bei Vorstellungen auf ganze Minuten aufgerundet |
| F/G, R/S | 1. und 2. Komponist |
| H/I, T/U, V/W | 1. bis 3. Textdichter, auch Übersetzung |
| P/Q | Bearbeiter |
| X/Y Sonstige Person | der erste Urheber, der oben keinen Platz hat; weitere nennt die Prüfliste zum Nachtragen im Portal |
| K Live/Tonträger, L veröffentlicht | je Stück, Vorgabe live; L nur beim Tonträger |
| N Fragment/Potpourri | je Stück |
| M großes Recht | bleibt leer, das Programm weiß es nicht |

Anmelden der Veranstaltung und Einreichen der Musikfolge sind zwei Meldungen mit eigener Frist. Die mitgelieferte Checkliste „Konzert“ hat dafür zwei Punkte, deren
Tag aus den Meldefristen folgt.

## Theaterverlage: Stand der Recherche (26.12.2026)

Als Beispiel das [Anfrageformular 2026 eines Theaterverlags](https://flux.dreimaskenverlag.de/storage/30425/Formular-Anfrage-Auffuehrungsrechte_DMV_TSV_2026.pdf); andere Verlage haben andere Bedingungen ⚑:

- Anfrage schriftlich mindestens sechs Wochen **vor Probenbeginn**; das Recht gilt erst mit dem gegengezeichneten Vertrag. Die Frist hängt also an der ersten Probe, nicht an der Premiere.
- Gefragt werden Spielstätte, Plätze, Eintrittspreise, Premiere, Zahl der Vorstellungen und letzte Vorstellung. Das meiste davon kennt das Programm schon.
- In der Regel 10 % der Bruttoeinnahmen, mit Mindestbetrag je Vorstellung und einer Mindestzahl an Vorstellungen; Textmaterial muss abgenommen werden.

## Katalog der DNB: Test mit Blasmusik (26.12.2026)

Abgefragt wurde das Deutsche Musikarchiv über die [SRU-Schnittstelle](https://www.dnb.de/EN/sru) (`https://services.dnb.de/sru/dnb.dma`, `recordSchema=MARC21-xml`): kostenlos, ohne Anmeldung,
höchstens 100 Treffer je Abfrage. Die Titeldaten stehen unter [CC0 1.0](https://www.dnb.de/businessmodel). Kleine Stichprobe von neun Titeln, maschinell ausgelesen:

| Titel | Treffer | Ausgabe für Blasorchester oder Blasmusik |
| --- | --- | --- |
| Böhmischer Traum | 12, davon 4 Noten | ja, Rundel 1999 und 2018 |
| Dem Land Tirol die Treue | 10, davon 4 Noten | ja, Helbling 1985 |
| Auf der Vogelwiese | 10, davon 5 Noten | ja, u. a. Rundel 2008, Ewoton 1997 |
| Alte Kameraden (mit „Blasorchester“) | 74, gesichtet 19, davon 8 Noten | ja, viele Bearbeitungen |
| Bozner Bergsteiger-Marsch | 8, davon 5 Noten | ja, Helbling; „Bergsteigermarsch“ zusammengeschrieben fand nur eine Tonaufnahme |
| Fuchsgraben-Polka | 12, davon 10 Noten | ja, Ewoton 1989 und Klarus |
| Oregon (Jacob de Haan) | 1 | **nein**, nur Akkordeon-Ensemble |
| Concerto d’Amore (Jacob de Haan) | 11, davon 2 Noten | **nein**, nur Blechbläser zu sechs Stimmen; die zweite Ausgabe ist ein anderes Stück gleichen Namens |
| Arsenal (Jan Van der Roost) | 1 | **nein**, nur Klarinettenchor |

**Befund:** Gut für Titel, Komponist, Bearbeiter, Verlag, Verlagsnummer und Jahr deutscher und österreichischer Ausgaben. Die drei Originalwerke eines niederländischen Verlags fehlen in der
Blasorchester-Fassung. Die ISMN steht fast nie dabei (ein Datensatz in der ganzen Stichprobe), die einzelnen Stimmen gar nicht, nur ihre Zahl. Tonaufnahmen müssen herausgefiltert werden.
Theatertexte (Katalog `dnb`) sind vorhanden, in zehn gesichteten Datensätzen aber ohne Angaben zur Zahl der Rollen.
Folge: Die Abfrage ist eine **Eingabehilfe** (Prio Soll), der Import eigener Listen ist wichtiger (Prio Muss).

Ein allgemein verbreitetes Austauschformat wie BibTeX für Noten wurde nicht gefunden; am nächsten kommt MARC 21, das die DNB liefert. Eine offene Schnittstelle von Musikverlagen ist nicht bekannt ⚑.

## Stand des Baus und Festlegungen (27.12.2026)

✅ **Kern:** `WerkDienst` (Werk, Urheber, Teile, Material), `EinstudierungDienst` (Posten ↔ Teil), `ProgrammfolgeDienst`, `Werkbesetzung` (Posten je Probenabschnitt und je Aufführung).

✅ **Oberfläche:** Repertoire (`/repertoire`), Werk (`/repertoire/{id}`), Notenliste übernehmen (`/repertoire/import`, `NotenlistenDienst`), Werke in der Alles-Suche.

- **„Spielbar mit“** (UC-2704, `Teilzuordnung`): Jeder Teil, der nicht fehlen darf, braucht heute jemanden aus Erst- oder Zweitbesetzung. Hat die Gruppe das Werk einstudiert, zählt ihre Einteilung, sonst der Vorschlag
  über gleiche Namen („1. Trompete in B“ passt zu „Trompete 1“ oder „Trompete“). Beim Theater darf eine Person mehrere Rollen übernehmen, sonst zählt jede nur einmal.
- **Vorlagen für Teile** stehen im Code (`Teilliste.Vorlagen`): Blasorchester, kleine Blasmusik, gemischter Chor, Blechbläserquintett, Technik im Theater. ⚑ mit einem Dirigat abstimmen.
  Teile gibt man als Liste ein; „Holz:“ beginnt ein Register, „(darf fehlen)“ macht verzichtbar.
- **Bezeichnungen** hängen an der Werkart (`Werkbegriffe`), denn auch ein Musikverein kann ein Theaterstück aufführen. Der Verein gibt nur vor, womit das Anlegen beginnt; das Vereinsprofil zeigt es an. Der Menüpunkt heißt immer „Repertoire“.
- **Import ohne eigene Tabellen:** Ein Vorgang „Notenliste übernommen“ trägt den Dateinamen als Grund. Zurücknehmen geht auf der Seite und im Änderungsprotokoll, solange nichts daraus verliehen, geprobt oder auf einem Programm ist.
  Ein Doppel ist derselbe Titel mit mindestens einem gemeinsamen Namen; fehlen Namen auf einer Seite, reicht der Titel. Auf Wunsch entsteht je Werk ein Inventarstück mit der Archivnummer als Platz.
  In Excel als „3:45“ eingetippte Dauern sind dort Stunden; bei Musik und Tanz liest der Import sie als Minuten und sagt es dazu.
- **Wer welche Form braucht** (FA-2717), steht weiterhin nur im Teilhabeprofil; das Werk zeigt allein, welche Formen es gibt.

✅ **Ausgabe einzelner Exemplare** (FA-2705): `AusleiheDienst.TeilAusgebenAsync` mit `Ausleihe.WerkteilId`.

- Je Teil gehen höchstens so viele hinaus, wie dem Teil zugeordnet sind. Hängen Textbücher nur am ganzen Werk, teilen sich alle Rollen deren Anzahl.
- Der ganze Gegenstand geht erst wieder als Ganzes hinaus, wenn alle Einzelstücke zurück sind; umgekehrt genauso. Eine Person bekommt denselben Teil nicht zweimal.
- Eine Kaution gibt es bei einzelnen Exemplaren nicht; Leihvertrag, Erinnerung und Austrittsprüfung nennen die Stimme.

✅ **Einstudieren** (`/repertoire/{id}/einstudieren/{gruppe}`, `EinstudierungDienst`):

- Der Vorschlag über gleiche Namen gilt erst, wenn die Leitung ihn bestätigt; bis dahin steht er als Vorschlag da. „Fehlende in der Besetzung anlegen“ legt fehlende Posten an und bestätigt zugleich.
- In den Probenplan kommen das ganze Werk und einzelne Abschnitte. Heißt ein Abschnitt wie ein Register oder Akt („1. Akt“), sind dessen Posten gleich zugeordnet.
- Eine Besetzung nur für dieses Werk (FA-718) ersetzt hier und im Programmheft die allgemeine; „kann übernehmen“ zählt nie als besetzt.

✅ **Programmfolge und Programmheft** (`/veranstaltungen/programm/{id}`, `ProgrammfolgeDienst`, `ProgrammheftDienst`):

- Lesen darf die Folge, wer die Veranstaltung sieht. Fehlen Dauern, steht neben der Summe, wie viele Einträge keine haben.
- Das Heft ist ein PDF in A5, auf Wunsch zum Falten: zwei Seiten je A4 quer in Druckreihenfolge, beidseitig an der kurzen Kante gedreht. Mitwirkende stehen nur nach Auswahl darin, vorgewählt ist niemand. Genannt werden Erstbesetzungen, beim Theater je Rolle, sonst je Stimme; hat ein Ensemble nichts eingeteilt, alle seine Posten.
- **Minderjährige stehen nicht zur Wahl**, solange es die Einwilligung dafür nicht gibt (UC-503 offen). Jede Ausgabe steht im Ausgabeprotokoll.

✅ **Gespieltes, Musikfolge und Meldefristen** (`ProgrammfolgeDienst.BestaetigenAsync`, `MusikfolgeDienst`, `MeldefristDienst`, `/verwaltung/meldefristen`):

- Bestätigen geht ab dem Tag der Aufführung. Danach ist das Programm abgeschlossen; zurücknehmen lässt sich die Bestätigung jederzeit, Gestrichenes steht dann wieder da, Zugaben bleiben als Zugaben.
- **Vorlage der GEMA:** Vorstand oder Geschäftsführung laden die leere Vorlage einmal unter „Meldefristen“ hoch; geprüft werden Blatt, Überschriften und freie Zeilen, Makros werden abgelehnt, die jüngste Fassung gilt (`Meldevorlage`).
  Ins Repository gehört die Datei nicht, die Tests bauen den Aufbau nach. Gefüllt wird eine Kopie, in der sich nur die Eingabezellen ändern (`Excelvorlage` aus `CorePerfect.Tabellen`). Ohne Vorlage gibt es wie bisher die eigene Liste
  (Excel, CSV; Spalten in `Musikfolgenspalten`) mit Verweis zum Hochladen. Ob das Portal die ausgefüllte Datei annimmt, ist noch nicht erprobt ⚑.
- **Angaben je Stück:** Die Zahl der Mitwirkenden wird beim Bestätigen einmal für alle eingetragen (Vorschlag aus der Besetzung) und lässt sich je Stück ändern, dazu gespielte Sätze, Fragment oder Potpourri, abweichende Dauer, live oder
  Tonträger. Wurde nur ein Teil gespielt, zählt die Dauer des ganzen Werks nicht. „Duplizieren“ übernimmt alles davon außer der Zahl der Mitwirkenden.
- **Prüfliste:** Sie nennt je Stück, was fehlt und wo man es ergänzt, Komposition und Dauer schon vor dem Konzert. Ausgeben geht trotz Lücken, dann mit Warnung und „unvollstaendig“ im Dateinamen. Erfunden wird nichts.
  Passen nicht alle Stücke in die Vorlage, sagt das eine Meldung. Nicht in der Liste sind freie Programmpunkte.
- Zu melden ist ein Konzert immer, eine Vorstellung nur mit Musikstücken im Programm. Ein Vermerk hakt die passende Aufgabe der Checkliste ab; gilt sie für die ganze Veranstaltung, erst wenn alle Aufführungen gemeldet sind.
- **Vorgaben ohne Eintrag** (⚑ prüfen): Veranstaltung 21 Tage vorher anmelden (kein belegter Wert, übernommen aus der alten Checkliste), Musikfolge 21 Arbeitstage danach (die strengere bekannte Frist), Aufführungsrecht 42 Tage
  vor der ersten Probe. Arbeitstage sind Montag bis Freitag ohne landesweite Feiertage. Es zählt die Regel, die am Tag der Aufführung gilt. Ändern dürfen Vorstand und Geschäftsführung.
- „Heute“ erinnert die benannte Leitung, ohne sie die Person, die die Veranstaltung angelegt hat, ab zwei Wochen vor der Frist und bis 120 Tage nach der Aufführung. Steht die Meldung schon als Aufgabe in der Checkliste, kommt sie nur von dort.
- **Hallenregie** (30.12.2026): Die gespielten Titel eines Turniers mit „GEMA: ja“ gibt die Seite Hallenregie in denselben Formaten aus, je Einsatz eine Zeile, als Tonträger. Der Urheber steht ungeteilt im Feld Nachname, weil das Pult
  Vor- und Nachnamen nicht trennt. Fehlt eine Dauer, endet der Dateiname auf „unvollstaendig“. Ob ein Turnier zu melden ist, bleibt ⚑.

Aufführungsrechte und Verlag (UC-2709, UC-2710, FA-2711 bis FA-2713):

- **Wer ein Recht braucht:** Theaterstücke, solange der Verein sie nicht als gemeinfrei oder frei lizenziert eingetragen hat. Bei anderen Werken (Musical, Choreografie) trägt der Verein das Recht ein, wenn der Verlag
  eines verlangt; ab dann wird geprüft ⚑.
- **Deckung wird gerechnet** (`Rechteregeln.Decken`): Die Vorstellungen werden nach Tag und Uhrzeit auf die erteilten Rechte verteilt, bis Zeitraum oder Zahl erschöpft sind. Reicht die Zahl nicht, sind die letzten Vorstellungen
  ungedeckt. Jede Aufführung im Programm einer nicht abgesagten Veranstaltung zählt.
- **Warnungen sperren nichts.** Sie stehen am Werk, beim Einstudieren, an der Besetzung und am Probentermin, am Programm und im Kartenverkauf; dort fragt „Online-Verkauf jetzt öffnen“ zusätzlich nach. Vergangene Vorstellungen warnen nur
  noch an ihrem Programm und Kartenverkauf.
- **Sehen und pflegen** dürfen Vorstand, Geschäftsführung, Kasse sowie Abteilungs- und Übungsleitungen. Warnungen an Gruppe und Veranstaltung sieht nur, wer sie leitet. Einnahmen und Abrechnung sehen nur Vorstand, Geschäftsführung und Kasse.
- „Heute“ erinnert die Leitung der Gruppe an die Anfrage, sobald eine Probe geplant ist, ab zwei Wochen vor der Frist (FA-2710) und bis 120 Tage nach der ersten Probe.
- **Abrechnung:** Karten und Einnahmen kommen aus ausgegebenen, nicht stornierten Karten samt Abendkasse. Hat eine Veranstaltung mehrere Aufführungen, entscheidet die gleiche Anfangszeit; sonst steht „kein Kartenverkauf“ da. Die Abgabe ist je
  Vorstellung der Prozentsatz der Bruttoeinnahmen, mindestens der Mindestbetrag. Bei mehreren Stücken an einem Abend wird nicht aufgeteilt, ein Hinweis sagt das.
- **Vertrag** (30.12.2026): Er liegt in der Ablage und lässt sich am Recht verknüpfen (`Auffuehrungsrecht.DateiId`). Wer ihn öffnen darf, entscheidet allein der Ordner; andere sehen nur, dass es ihn gibt. Wird die Datei endgültig gelöscht, fällt die Verknüpfung weg.

Katalog der Nationalbibliothek (UC-2701, FA-2714):

- „Im Katalog suchen“ im Repertoire: Titel, freiwillig der Nachname eines Urhebers. „Übernehmen“ füllt nur das Formular; gespeichert wird erst dort. Eine schon übernommene Ausgabe führt zum vorhandenen Werk (`Werk.Katalogkennung`).
- **Eingeschaltet wird er mit `Katalog:Dnb=true`.** Ohne die Einstellung fehlt die Schaltfläche, in der Entwicklung antwortet ein Beispielkatalog (`MockWerkkatalog`). Übertragen werden nur Titel und Urheber, das Programm nennt sich dabei „Werkkatalog/1.0“.
- Abfrage und Auswertung stehen in coreperfect (`CorePerfect.Kataloge`): Musik im Deutschen Musikarchiv, Theater und Vorträge im allgemeinen Katalog, nur Gedrucktes. Choreografien führt der Katalog nicht.
- **Probe am 27.12.2026** mit dem echten Katalog: „Böhmischer Traum“ 4 Ausgaben, „Bömischer Traum“ (Tippfehler) 5, „Alte Kameraden“ von Teike 35, „Bergsteigermarsch“ 7, „Der zerbrochne Krug“ von Kleist 96. Oft fehlen die Urheber
  als Einzelangabe; dann zeigt das Formular den Wortlaut aus dem Katalog.
- Schutz, Dauer und Schwierigkeit nennt der Katalog nicht, sie bleiben leer. Höchstens 100 Datensätze je Abfrage.

Zum Modell:

- ISMN und ISBN stehen in einer Spalte `Standardnummer`; welche es ist, sagt die Nummer selbst.
- `Werk.Schutz` (geschützt, gemeinfrei, frei lizenziert) trägt der Verein ein; leer heißt ungeklärt.
- „Fehlt“ steht an einem Teil erst, wenn Noten oder Texte mindestens einem Teil zugeordnet sind oder gar keine da sind. Hängt nur der ganze Satz am Werk, ist über einzelne Stimmen nichts bekannt.
  Kostüme und Requisiten zählen dabei nicht als Noten oder Text.
- „Reicht nicht“ vergleicht mit der Zahl der Erstbesetzungen in der größten Gruppe, die das Werk einstudiert hat.
- Für die Meldung fehlt eine Angabe, wenn Dauer oder der wichtigste Beitrag leer ist (Musik: Komposition, Tanz: Choreografie, sonst Text).
- Zugaben sind an der Zeile der Programmfolge gekennzeichnet: Sie laden niemanden ein und werden nicht dupliziert.
- **Abweichung:** Die Programmfolge pflegt, wer die Veranstaltung leiten darf (benannte Leitung, Leitung der verantwortlichen Einheit, Vorstand, Geschäftsführung). Richtet der Verein das Konzert aus, wird das Dirigat
  als Veranstaltungsleitung benannt; ein eigenes Recht je Ensemble gibt es nicht.

## Reihenfolge des Baus

1. Werk, Urheber, Teile, Material, Import (UC-2701 bis UC-2703, UC-2706) und die Suche ohne den Filter „spielbar“ (UC-2704).
2. Einstudieren und Programmfolge (UC-2705, UC-2707), mit Demodaten für das Blasorchester und die Theatergruppe.
3. Bestätigung, Musikfolge und Fristen (UC-2708).
4. Aufführungsrecht und Abrechnung mit dem Verlag (UC-2709, UC-2710).
5. Katalogabfrage der DNB (FA-2714).

Das Datenmodell steht in der [Architektur](../../architektur.md#repertoire-und-aufführungen-modul-27).
