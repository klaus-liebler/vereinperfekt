# Modul 19 – Vergütung und Abrechnung für Trainer

Modul 19 der [Anforderungen](../README.md). Anwendungsfälle (UC-19nn) und funktionale Anforderungen (FA-19nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-1901 | Vorstand hinterlegt Vergütungsvereinbarung je Übungsleitung: Art (Übungsleiterpauschale, Ehrenamtspauschale, Minijob, Honorar/Rechnung, Aufwandsersatz), Satz je Stunde nach Qualifikation (Lizenzstufe), Gültigkeit | Vorstand | Vereinbarung als PDF zur Unterschrift | 2 |
| UC-1902 | Monatsabrechnung: Stunden kommen aus der Anwesenheit der Übungsleitung (FA-703), Übungsleitung prüft und bestätigt am Handy | Übungsleitung | Abteilungsleitung gibt frei | 2 |
| UC-1903 | Kassenwart erzeugt Auszahlung (SEPA-Überweisung pain.001) und Buchung je Kostenstelle | Kassenwart | Belege ablegen | 2 |
| UC-1904 | Freibetrag nach § 3 Nr. 26/26a EStG wird je Person und Jahr überwacht, Erklärung „Freibetrag nicht anderweitig genutzt“ jährlich eingeholt | System | Warnung bei Überschreitung, Umstellung auf Minijob vorschlagen | 2 |
| UC-1905 | Zusätzliche Posten: Turnierbetreuung, Fahrtkosten (km), Lehrgänge, Pauschalen für Auftritte/Dirigat | Übungsleitung | – | 2 |
| UC-1906 | Jahresbescheinigung für die Übungsleitung und Lohnjournal-Export für Minijobs an Lohnbüro/Steuerberatung | Kassenwart | Export senden | 3 |
| UC-1907 | Zuschüsse: Übungsleiterzuschuss von Stadt/Kreis/Landessportbund beantragen aus Lizenz- und Stundennachweisen ⚑ | Geschäftsführung | Antrag exportieren | 3 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-1901 | Vergütungsvereinbarung bitemporal (Satz ab Datum), Sätze je Qualifikation und Tätigkeit als Tabelle | Muss | 2 |
| FA-1902 | Abrechnung nur aus bestätigten Stunden; Abweichungen von der Anwesenheit mit Grund; Vier-Augen-Freigabe | Muss | 2 |
| FA-1903 | Freibeträge und Minijob-Grenzen als Regeln mit Gültigkeit (Beträge ⚑ prüfen), Warnung vor Überschreitung | Muss | 2 |
| FA-1904 | Lizenzen der Übungsleitung mit Ablauf (Verlängerung nötig), Einfluss auf Satz und Zuschüsse | Muss | 2 |
| FA-1905 | Keine eigene Lohnbuchhaltung: Minijobs werden als Export an Lohnprogramm/Steuerberatung übergeben (Abgrenzung) | Muss | 3 |
| FA-1906 | Vergütungsdaten nur für Vorstand, Kassenwart und die Person selbst; Abteilungsleitung sieht nur Stunden | Muss | 2 |
| FA-1907 | **Stufen umbenennen und beenden** (22.12.2026) ✅: Im Aktionsmenü der Stufe neben „Satz ändern“: umbenennen (eindeutig, alter Name im Vorgang) und „nicht mehr anbieten“, das erst geht, wenn keine laufende Vereinbarung mehr nach der Stufe bezahlt (STUFE_IN_GEBRAUCH); alte Abrechnungen behalten sie | Muss | 1 |
| FA-1908 | **Auf die Auszahlung verzichten und spenden** (30.12.2026) ✅ ⚑ prüfen: Wer abgerechnet hat, kann bis zur Überweisung verzichten, bis drei Monate nach dem Ende des Monats und nur, wenn der Verein die Regelung dazu eingetragen hat (`/finanzen/spenden/angaben`) und sie zu Monatsbeginn galt. Die Freigabe durch eine zweite Person bleibt. Die Kasse bucht je Abteilung Vergütung und gleich hohe Spende am Tag des Verzichts ohne Geldfluss; ein Storno nimmt alle Paare der Abrechnung zurück. Minijobs sind ausgenommen. Der Betrag zählt zum Freibetrag, im Jahr des Verzichts | Soll | 2 |

## Stand der Umsetzung (20.12.2026)

Umgesetzt: Stufen mit Stundensatz und nötiger Lizenz, Vereinbarungen je Person und Gruppe (Stufe oder eigener Satz je Stunde, Termin oder Monat) mit Ausdruck zur Unterschrift; Monatsabrechnung am Handy
aus der erfassten Anwesenheit, abweichende Zeiten mit Grund, Fahrten, Auslagen und Pauschalen; Freigabe durch eine zweite Person; Überweisungsdatei (pain.001.001.09) und Buchung der Abbuchung je
Abteilung; Freibeträge je Person und Jahr mit jährlicher Erklärung und Warnung ab 90 %; Lizenzen mit Erinnerung 90 Tage vor Ablauf; Minijobs als CSV für das Lohnbüro.

Regeln: Beträge sehen nur die Person selbst, Kasse, Vorstand und Geschäftsführung; die Abteilungsleitung sieht Stunden und gibt nur ihre Gruppen frei. Niemand vereinbart oder gibt die eigene Vergütung
frei. Abgerechnet werden abgeschlossene Monate, höchstens sechs zurück. Gibt es für Gruppe und Abteilung eine Vereinbarung, gilt die nähere. Der Betrag steht nach dem Einreichen fest; ein neuer Satz
ändert Abgerechnetes nicht.

Entschieden mit Empfehlung: Lizenzen der Übungsleitung und Nachweise der Helfenden (Hygiene, Führerschein …) stehen in derselben Tabelle `Qualifikationsnachweis`. Freibeträge zählen nach dem Tag der
Zahlung ⚑. Vorgaben Stand 2026, je Verein mit Gültigkeit änderbar ⚑: 3.300 € Übungsleiter-, 960 € Ehrenamtspauschale im Jahr, 603 € Minijob im Monat, 30 Cent je Kilometer.

Offen (Phase 3): Jahresbescheinigung (UC-1906), Zuschussantrag (UC-1907); Mustervereinbarung rechtlich prüfen ⚑.
