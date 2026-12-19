# Modul 16 – Inventar, Ausleihe und Wartung

Modul 16 der [Anforderungen](../README.md). Anwendungsfälle (UC-16nn) und funktionale Anforderungen (FA-16nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-1601 | Gerätewart erfasst Gegenstände mit Foto, Inventarnummer und QR-Etikett (Instrument, Ballmaschine, Schachbrett und -uhr, Kostüm, Trikotsatz, Notensatz) | Gerätewart | Etiketten drucken | 2 |
| UC-1602 | Mitglied leiht Instrument aus (Leihvertrag, Kaution, Versicherung) | Notenwart / Gerätewart | Rückgabedatum vormerken | 2 |
| UC-1603 | Gegenstand per QR scannen: Standort, Zustand, Ausleiher, Mangel melden | Mitglied | Wartung beauftragen | 2 |
| UC-1604 | Wartung und Prüffristen (Defibrillator, Elektrogeräte DGUV V3 ⚑, Tore Kippsicherung) | System | Wartung erinnern | 2 |
| UC-1605 | Notenarchiv: Stücke, Stimmen, Besetzung, GEMA-relevante Aufführungen melden ⚑ | Notenwart | Aufführungsliste exportieren | 3 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-1601 | Gegenstände mit Kategorie, Merkmalen je Kategorie, Standort, Wert, Abschreibung (Anlagevermögen in Finanzen) | Muss | 2 |
| FA-1602 | Ausleihe an Personen oder Gruppen, Reservierung für Termine (Ballmaschine für Training Di) | Muss | 2 |
| FA-1603 | Austritt prüft offene Ausleihen (UC-204) | Muss | 2 |
