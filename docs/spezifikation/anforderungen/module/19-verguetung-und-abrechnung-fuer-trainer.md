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
