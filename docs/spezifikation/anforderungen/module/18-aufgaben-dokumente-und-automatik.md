# Modul 18 – Aufgaben, Dokumente und Automatik

Modul 18 der [Anforderungen](../README.md). Anwendungsfälle (UC-18nn) und funktionale Anforderungen (FA-18nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-1801 | Aufgabenkörbe je Rolle mit Übernehmen, Zuweisen, Eskalation, Vertretung (aus VhsPerfekt) | alle Funktionsträger | – | 0 |
| UC-1802 | Startseite zeigt „Heute automatisch erledigt“ (Beitragserinnerungen, Fristen, Jubiläen) | Vorstand | Protokoll öffnen | 0 |
| UC-1803 | Dokumentenablage je Abteilung/Gremium mit Rechten (Muster FraktionPerfekt) | Funktionsträger | – | 1 |
| UC-1804 | Amtsübergabe: neue Kassenwartin übernimmt Rollen, Aufgaben und Zugänge zum Stichtag | Vorstand | alte Rollen beenden | 1 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-1801 | Jede Automatik schreibt ins Protokoll mit Pseudonymen; Postausgang (Outbox) für alles, was das System verlässt; Demo-Schutz | Muss | 0 |
| FA-1802 | Folgeschritte nach jeder Aktion (`NaechsteSchritte`), gesperrte Aktionen erklärt (`BegruendeterButton`) | Muss | 0 |
| FA-1803 | Fristenprüfung und Löschkonzept je Datenart (Austritt, Teilhabe, Fotos, Tickets) | Muss | 1 |
| FA-1804 | Wissensübergabe bei Amtswechsel: Aufgaben, Dokumente, Zugänge, Termine einer Rolle bleiben an der Rolle, nicht an der Person | Muss | 1 |
| FA-1805 | **Ein Aufgabenbegriff** (20.12.2026): Gespeichert wird genau eine Art Aufgabe, mit Text, Zuständigkeit (Rolle als Korb, Person durch Übernehmen oder Zuweisen), Frist (festes Datum oder Tage vor bzw. nach einer Veranstaltung) und höchstens einem Bezug (Veranstaltung oder Programmpunkt). Erledigt, übernommen und zugewiesen stehen im Vorgang. Was sich aus den Daten ergibt (offener Mitgliedsantrag, fehlende Anwesenheit, Vertretungsanfrage), bleibt eine gerechnete Sicht und wird nie als Aufgabe gespeichert. „Heute“, Aufgabenkorb und Checkliste (FA-1409) sind Sichten auf dieselben Zeilen | Muss | 2 |
