# Modul 17 – Verbände, Ehrungen und Statistik

Modul 17 der [Anforderungen](../README.md). Anwendungsfälle (UC-17nn) und funktionale Anforderungen (FA-17nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-1701 | Jährliche Bestandsmeldung an Landessportbund/Fachverbände bzw. Musikverband nach Alter und Geschlecht | Geschäftsführung | Export hochladen | 2 |
| UC-1702 | Ehrungen: Jubiläen (25/40/50 Jahre), Verbandsehrungen nach Ordnung, Vorschlagsliste vor der Versammlung. Umgesetzt 20.12.2026: Liste der Vereinsjubiläen `/mitglieder/jubilaeen` (ununterbrochene Mitgliedschaft) | System | Urkunden erzeugen | 2 |
| UC-1703 | Auswertungen: Mitgliederentwicklung, Ein-/Austritte, Altersstruktur, Anwesenheit, Arbeitsstunden | Vorstand | – | 2 |
| UC-1704 | Geburtstagsliste für Übungsleitung (nur mit Einwilligung) | System | Gruß senden | 2 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-1701 | Statistik zur Laufzeit (keine gespeicherten Kopien), Stichtag frei wählbar (bitemporal) | Muss | 2 |
| FA-1702 | Exportformate der Verbände als Adapter ⚑ je Verband prüfen | Soll | 2 |
| FA-1703 | Ehrungsregeln als Daten (Mitgliedsjahre, Ämter, Verbandszugehörigkeit), Unterbrechungen anrechenbar nach Ordnung | Soll | 2 |
