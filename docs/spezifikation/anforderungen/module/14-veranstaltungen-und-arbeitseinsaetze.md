# Modul 14 – Veranstaltungen und Arbeitseinsätze

Modul 14 der [Anforderungen](../README.md). Anwendungsfälle (UC-14nn) und funktionale Anforderungen (FA-14nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-1401 | Veranstaltungsleitung legt Veranstaltung mit Schichtplan an (Auf-/Abbau, Grill, Kuchen, Kasse, Einlass, Parkplatz) und Bedarf je Schicht | Veranstaltungsleitung | Helfer anfragen | 2 |
| UC-1402 | Mitglieder/Eltern tragen sich per App oder Link in Schichten ein; Erinnerung am Vortag; Tausch über Börse | Mitglied | – | 2 |
| UC-1403 | Pflichtarbeitsstunden je Mitglied/Familie: Konto, geleistete Stunden bestätigen, Ersatzzahlung über Beitragslauf | Kassenwart | Ersatzzahlung in Beitragslauf übernehmen | 2 |
| UC-1404 | Kuchenspenden/Sachspenden erfassen | Veranstaltungsleitung | Dank versenden | 3 |
| UC-1405 | Freilichtbühne: Spielzeit mit vielen Vorstellungen, wiederkehrende Dienste (Einlass, Bewirtung, Technik) je Vorstellung | Veranstaltungsleitung | Dienstplan veröffentlichen | 2 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-1401 | Schichten mit Bedarf, Qualifikation (Hygienebelehrung ⚑, Kasse, Jugendschutz), Mindestalter | Muss | 2 |
| FA-1402 | Unterbesetzte Schichten hervorheben und gezielt anfragen (Besetzungsanfrage aus FraktionPerfekt) | Muss | 2 |
| FA-1403 | Stundenkonto mit Regel aus Ordnung (Sollstunden, Befreiungen z. B. Alter, Ehrenamt, Inklusion), Ersatzbetrag | Muss | 2 |
