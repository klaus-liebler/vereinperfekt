# Modul 23 – Großveranstaltungen mit offener Anmeldung (z. B. Laufevents)

Modul 23 der [Anforderungen](../README.md). Anwendungsfälle (UC-23nn) und funktionale Anforderungen (FA-23nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-2301 | ✅ Veranstaltungsleitung legt ein Laufevent an: Wettbewerbe (z. B. 5 km, 10 km, Bambini, Walking, Staffel, Firmenlauf), Startzeiten, Teilnehmerlimit, Preise mit Frühbucher-/Nachmeldestufen, Altersklassen | Veranstaltungsleitung | Anmeldeseite veröffentlichen (Web-Komponente) | 2 |
| UC-2302 | ✅ Nichtmitglied meldet sich ohne Konto an (Name, Geburtsjahr, Geschlecht/Wertungsklasse, Verein/Team, Kontakt), akzeptiert Ausschreibung und Haftungshinweis, Minderjährige mit Zustimmung der Erziehungsberechtigten | Gast | Online-Zahlung (FA-312) oder Überweisung mit GiroCode | 2 |
| UC-2303 | ✅ Sammelanmeldung für Gruppen (Schulklasse, Firma, Laufgruppe) per Tabelle mit Prüfung und Gesamtrechnung | Teamverantwortliche | Rechnung senden | 2 |
| UC-2304 | ✅ Startnummern werden nach Zahlungseingang automatisch vergeben (Nummernkreise je Wettbewerb, Startblöcke nach Zielzeit), Bestätigung mit QR-Code | System | Startunterlagen-Ausgabe vorbereiten | 2 |
| UC-2305 | ✅ Ummeldung, Abmeldung mit Erstattungsregel, Übertragung des Startplatzes | Gast | – | 2 |
| UC-2306 | ✅ Startunterlagenausgabe am Veranstaltungstag per QR-Scan, Nachmeldung vor Ort an der Kasse (Modul 15) | Helfer | – | 2 |
| UC-2307 | ✅ Teilnehmerliste an die Zeitnahme exportieren und Ergebnisse zurück importieren; Ergebnislisten und Urkunden je Altersklasse | Veranstaltungsleitung | Ergebnisse veröffentlichen, Urkunden zum Download | 2 |
| UC-2308 | ✅ Inklusive Wertungen: Rollstuhl/Handbike, Läufer mit Sehbehinderung und Guide (Guide startet kostenfrei mit verbundener Startnummer), Lauf ohne Zeitwertung | Gast | – | 2 |
| UC-2309 | ✅ **Teilnehmende drucken ihre Urkunde selbst** (Klaus, 19.12.2026): nach Freigabe der Ergebnisse Suche nach Name oder Startnummer auf der Ergebnisseite bzw. persönlicher Link in der Ergebnismail; PDF mit Zeit, Platz gesamt/Altersklasse und Foto-Link, direkt drucken oder speichern | Gast | Ergebnis teilen, Anmeldung zum nächsten Lauf | 2 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-2301 | ✅ Teilnehmende ohne Mitgliedschaft als schlanke Gastperson (nur nötige Daten, Löschung nach Frist), kein Konto nötig; Wiederkehrer können sich per Mail-Link wiedererkennen lassen | Muss | 2 |
| FA-2302 | ✅ Preisstufen nach Datum und Kontingent, Rabattcodes, Ermäßigungen (Q-26), Spendenaufschlag (Modul 21); Zahlung über `IZahlungsanbieter` (FA-312), Buchung in Finanzen (Sphäre nach Vereinsprofil ⚑) | Muss | 2 |
| FA-2303 | ✅ Startnummernkreise je Wettbewerb, Reservierungen (Ehrengäste), keine Doppelvergabe, Zuordnung zu Chip-Nummern | Muss | 2 |
| FA-2304 | ✅ Altersklassen als Regel (z. B. nach DLV/DLO ⚑ prüfen) aus Geburtsjahr, Stichtag 31.12. | Muss | 2 |
| FA-2305 | ◐ Export an Zeitnahme: RACE RESULT (Simple API bzw. CSV/Excel-Import), allgemeiner CSV-Export; Ergebnisimport aus denselben Systemen (FA-1101) | Muss | 2 |
| FA-2306 | Leichtathletik-Wettkämpfe mit Verbandsbezug: Meldungen und Ergebnisse im LADV-Format bzw. über die LADV-API ⚑ Zugang prüfen | Soll | 3 |
| FA-2307 | ✅ Lastspitze bei Anmeldestart ohne Überbuchung (Datenbanksperre wie FA-1502), Warteliste mit automatischem Nachrücken | Muss | 2 |
| FA-2308 | ✅ **Urkunden zum Selbstdruck:** Vorlage je Veranstaltung und Wettbewerb (Logo, Sponsoren aus Modul 24, Unterschrift), erzeugt als PDF mit Prüfcode (QR zur Echtheitsprüfung), erst nach Ergebnisfreigabe; Korrektur eines Ergebnisses erzeugt eine neue Urkunde und macht die alte ungültig. Datenschutz: Abruf über den persönlichen Link; mit Startnummer plus Geburtsjahr nur, wenn der Name öffentlich sein darf (beides lässt sich erraten), und bei Kindern dann ohne Platz und Zeit; wer der Veröffentlichung widersprochen hat, erscheint nicht in der öffentlichen Suche (Q-25). Barrierefrei: PDF/UA mit Textebene, Urkunde auch ohne Platzierung („Finisher“) für Läufe ohne Zeitwertung und inklusive Wertungen (UC-2308) | Muss | 2 |
| FA-2309 | ✅ **Live-Ergebnisse** im Live-Modul (FA-906 bis FA-912) für bis zu 10.000 Teilnehmende: Pakete je Wettbewerb und Altersklasse, große Klassen nach Startnummernbereich geteilt. Suche nach Startnummer oder Name über kleine Verzeichnispakete; ohne Einwilligung nur die Startnummer (Q-25). Gemerkte Startnummern bleiben auf dem Gerät. Läufe ohne Zeitwertung und inklusive Wertungen (UC-2308) erscheinen gleichwertig, Kinderläufe in der Vorgabe ohne Rangliste | Muss | 2 |

## Stand der Umsetzung (20.12.2026)

Umgesetzt: Lauf als Programmpunkt einer Veranstaltung, Wettbewerbe mit Nummernkreis, Jahrgängen, Preisen nach Datum und Alter; Anmeldung ohne Konto
unter `/lauf/{code}` für bis zu zehn Personen samt Begleitung; persönliche Seite `/lauf/start/{code}` mit GiroCode, Startnummer, Einwilligung,
Abmelden und Urkunde; Warteliste, Nummernvergabe nach Zahlungseingang; Leitung unter `/veranstaltungen/laeufe/{id}` mit Nachmeldung, Ausgabe,
Export für die Zeitnahme, Einfügen der Ergebnisse mit Prüfung und Korrektur mit Grund; Urkunde mit QR-Code und Echtheitsprüfung `/urkunde/{id}`;
Live-Seite mit Suche nach Startnummer und Name.

Regeln, die der Code festlegt:

- Altersklasse = Jahr des Laufs minus Geburtsjahr, U8 bis U20, Hauptklasse, ab 30 in Fünferschritten (⚑ mit der Ordnung des Verbands vergleichen).
- Zeiten werden auf volle Sekunden aufgerundet (⚑ prüfen); gleiche Zeit, gleicher Platz.
- Kinder bis 11 Jahre erscheinen öffentlich nur als „im Ziel“, nach Startnummer geordnet, auch wenn sie bei den Erwachsenen mitlaufen (Q-21).
- Rollstuhl und Handbike haben je eine eigene Wertung, Begleitpersonen starten kostenlos, ohne eigene Wertung und ohne öffentliche Nennung.
- Wer Unterstützung möchte, kreuzt nur „Bitte melden“ an. Was gebraucht wird, klärt das Gespräch und steht nirgends (Datensparsamkeit, Modul 6).
- Das Startgeld ist eine Forderung an die Anmeldung, bezahlt wird per Überweisung oder bar. Erstattungen bucht die Kasse von Hand.

Ergänzt am 30.12.2026:

- **Gruppen** (UC-2303): `/lauf/gruppe/{code}` liest eine Tabelle (Excel oder CSV, höchstens 300 Personen, 1 MB), prüft jede Zeile und meldet erst an, wenn alles stimmt. Eine
  Anmeldung, eine Forderung, eine persönliche Seite. Aus einem Geburtsdatum bleibt nur das Jahr. Die Rechnung als PDF entsteht beim Abruf aus der Forderung; Umsatzsteuer und Text ⚑.
- **Ummelden** (UC-2305) geht nur in einen Wettbewerb mit freiem Platz. Es gilt der Preis vom Tag der Anmeldung mit demselben Rabatt; Gezahltes zählt weiter, zu viel Gezahltes erstattet
  die Kasse von Hand. Die alte Startnummer bleibt an einem abgemeldeten Platz und wird nicht neu vergeben. Eine Begleitperson wechselt mit.
- **Übertragen** auf eine andere Person verlangt deren Zustimmung zur Ausschreibung; die Einwilligung zur Namensnennung gilt nicht weiter. Nachzuzahlen ist nur der Unterschied zwischen
  beiden Personen (z. B. Jugend und Erwachsene). Gäste ändern bis zum Meldeschluss, danach bis zum Lauftag die Leitung; nach der Ausgabe der Unterlagen niemand mehr.
- **Ausgabe mit dem Handy** (UC-2306): Seite `/startunterlagen/{code}` ohne Konto, gültig bis zum Lauftag. Sie findet über den QR-Code der persönlichen Seite, die Startnummer oder den ganzen
  Nachnamen, nie über Teile davon, und zeigt keinen Kontakt und keinen Betrag, nur „Startgeld offen“. Sie braucht Netz, damit zwei Tische denselben Stand sehen.
- **Preise** (FA-2302): Kontingentstufen („die ersten 50 Startplätze“) zählen die belegten Plätze. Ein Rabattcode mindert jeden Startplatz der Anmeldung, wahlweise mit Höchstzahl und Enddatum.
  Wer ihn genutzt hat, steht in keiner Liste (Q-26). Der freiwillige Aufschlag ist eine eigene Position und zählt als Spende im ideellen Bereich, nicht als Startgeld (⚑).
- **Urkunde** (FA-2308): Vereinszeichen, Zeile für die Unterschrift und Logos der Sponsoren, die am Lauftag „Logo auf Urkunden“ im Vertrag haben (Modul 24).

Noch offen: direkte Anbindung der Zeitnahme (FA-2305) und LADV (FA-2306), beides braucht Zugang beim Anbieter.
