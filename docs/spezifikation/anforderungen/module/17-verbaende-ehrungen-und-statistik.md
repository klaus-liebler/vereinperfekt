# Modul 17 – Verbände, Ehrungen und Statistik

Modul 17 der [Anforderungen](../README.md). Anwendungsfälle (UC-17nn) und funktionale Anforderungen (FA-17nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-1701 | Jährliche Bestandsmeldung an Landessportbund/Fachverbände bzw. Musikverband nach Alter und Geschlecht | Geschäftsführung | Export hochladen | 2 |
| UC-1702 | Ehrungen: Jubiläen (25/40/50 Jahre), Verbandsehrungen nach Ordnung, Vorschlagsliste vor der Versammlung. | System | Urkunden erzeugen | 2 |
| UC-1703 | Auswertungen: Mitgliederentwicklung, Ein-/Austritte, Altersstruktur, Anwesenheit, Arbeitsstunden | Vorstand | – | 2 |
| UC-1704 | Geburtstagsliste für Übungsleitung (nur mit Einwilligung) | System | Gruß senden | 2 |
| UC-1705 | Eigene Auswertung zusammenstellen, als Balken oder Linie ansehen, speichern, teilen, auf die eigene Startseite legen | Geschäftsführung, Vorstand, Kasse (Geld und Veranstaltungen) | Speichern oder exportieren | 2 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-1701 | Statistik zur Laufzeit (keine gespeicherten Kopien), Stichtag frei wählbar (bitemporal). Mindestgruppengröße nach WK-1212 (`Kleingruppen`): Gruppen mit 1 bis 4 Personen ohne Zahl („<5“, ohne Balken); lässt sich eine aus einer sichtbaren Summe zurückrechnen, wird auch die nächstkleinere verdeckt (Altersstruktur: Zeilen gegen die Gesamtzahl, Geschlechter gegen die Zeile; Neu und Gegangen eines Jahres nur gemeinsam, weil ihre Differenz aus dem Bestand folgt). Anwesenheitsquote erst ab 5 erfassten Personen, Helferstunden erst ab 5 Helfenden. Gesamtzahl und Bestand je Jahr bleiben genau. Ausnahme (Klaus, 22.12.2026): Die Meldedatei an den Landessportbund rechnet genau; die Anzeige des Bestands auf der Verbandsseite verdeckt wie hier. | Muss | 2 |
| FA-1702 | Exportformate der Verbände als Adapter ⚑ je Verband prüfen. Die Meldedatei enthält genaue Zahlen je Jahrgang und Geschlecht (Ausnahme von WK-1212, Klaus 22.12.2026); die Tabelle auf der Seite fasst die Jahrgänge zu den Altersgruppen der Bestandserhebung zusammen (Alter im Meldejahr) und zeigt Gruppen unter 5 ohne Zahl | Soll | 2 |
| FA-1703 | Ehrungsregeln als Daten (Mitgliedsjahre, Ämter, Verbandszugehörigkeit), Unterbrechungen anrechenbar nach Ordnung | Soll | 2 |
| FA-1704 | Auswertungen selbst zusammenstellen (Klaus, 22.12.2026; WK-1212, WK-1508): eine Kennzahl (Mitglieder am Stichtag, Eintritte, Austritte, Beteiligung an Training und Proben, Helferstunden; seit 30.12.2026 auch Einnahmen, Ausgaben, Veranstaltungen, Besucher mit Karte, verkaufte Karten), bis zu drei Aufteilungen (Abteilung, Gruppe, Altersgruppe, Geschlecht, Status, Kategorie, steuerlicher Bereich, Veranstaltung, Programm, Monat, Jahr), Auswahl und Zeitraum; Ergebnis als Tabelle mit Export, Balken oder Linie, nie mit Namen. Zahlen über Mitglieder nur für die, die Mitglieder verwalten dürfen; Geld nur für Kasse, Vorstand und Geschäftsführung, mit denselben Beträgen wie im Finanzcockpit; Veranstaltungen und Karten für beide, ohne Sitzungen von Gremien. Gruppen unter 5 Personen ohne Zahl („<5“, bei Stunden und Prozent „verdeckt“), auch wenn sie sich aus Summen ergäben. Bei Beteiligung und Helferstunden wird eine Abfrage abgelehnt, wenn sie sich von einer früheren derselben Person nur um wenige Personen unterscheidet. Eine KI darf den Entwurf schreiben; sie bekommt nur die Liste der Kennzahlen, keine Daten | Soll | 2 |
| FA-1705 | Eigene Auswertung speichern: gespeichert wird die Frage, nie das Ergebnis. Teilen mit allen, die dieselbe Kennzahl auswerten dürfen; ändern und löschen nur eigene. Als Kachel auf der eigenen Startseite, dort immer mit heutigen Zahlen | Soll | 2 |

## Stand der Umsetzung (22.12.2026)

Umgesetzt: Verbände mit Vereinsnummer und Code je Abteilung; Bestandsmeldung zum Stichtag als XML nach der Schnittstelle „SV-LSB“ des DOSB (Fassung 1.2, Gesamt- und Fachverbandszahlen) und als CSV
(`/mitglieder/verbaende`); Ehrungsregeln nach Jahren der Mitgliedschaft oder im Amt, mit oder ohne Anrechnung früherer Zeiten, Vorschlagsliste je Jahr, Verleihung und Urkunde zum Ausdrucken
(`/jahrestage`, Reiter Ehrungen und Jubiläen); Auswertungen zum frei wählbaren Stichtag ohne Namen: Entwicklung über zehn Jahre, Alter, Abteilungen, Anwesenheit, Arbeitsstunden (`/mitglieder/statistik`); Geburtstage der
eigenen Gruppe mit Gruß (`/jahrestage`, Reiter Geburtstage); eigene Auswertungen mit Diagrammen und Kacheln (`/mitglieder/auswertungen`, Oberfläche und Regeln aus `CorePerfect.Auswertung`).

Ehrungen, Jubiläen und Geburtstage stehen auf einer Seite „Ehrungen und Jahrestage“ (Klaus, 30.12.2026). Wer den Verein nicht verwaltet, sieht dort nur die Geburtstage wie bisher,
auch keinen Hinweis auf den Rest; Seite und Menüpunkt heißen dann „Geburtstage“. `/mitglieder/ehrungen` und `/geburtstage` leiten weiter.

Regeln: Eine Meldung wird nur vermerkt, nicht kopiert; die Zahlen von damals entstehen jederzeit wieder aus Stichtag und Zeitpunkt der Meldung. Geburtstage sieht nur die Leitung der eigenen Gruppe und
nur mit Einwilligung, bei Kindern durch die Eltern; der Gruß geht an die Eltern.

Entschieden mit Empfehlung: „ohne Angabe“ zählt in der Meldung zu „divers“ ⚑. Altersgruppen der Auswertung nach der Einteilung der Sportverbände ⚑. Regeln werden nicht geändert, sondern entfernt und
neu angelegt, damit frühere Ehrungen stimmen.

Offen: Codes und Fristen je Verband ⚑; eigene Formate der Musikverbände, sobald ein Beispiel vorliegt; Import der XML-Datei beim Landessportbund ausprobieren; weitere Kennzahlen, je mit Rechteprüfung.
