# Modul 18 – Aufgaben, Dokumente und Automatik

Modul 18 der [Anforderungen](../README.md). Anwendungsfälle (UC-18nn) und funktionale Anforderungen (FA-18nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-1801 | ✅ Aufgabenkörbe je Rolle mit Übernehmen, Zuweisen, Eskalation, Vertretung (aus VhsPerfekt). Eskalation (22.12.2026): Einen Tag nach der Frist werden die Zuständigen erinnert, nach sieben Tagen (ohne Zuständige sofort) sieht der Vorstand die Aufgabe und kann sie neu vergeben. Eine neue Frist oder Zuständigkeit beginnt von vorn. Was sich jemand selbst vorgenommen hat, geht nicht weiter | alle Funktionsträger | – | 0 |
| UC-1802 | ✅ Startseite zeigt „Heute automatisch erledigt“ (Erinnerungen, Fristen, Löschungen), gleiche Läufe zusammengefasst | Vorstand | Protokoll öffnen | 0 |
| UC-1803 | ✅ Dokumentenablage je Abteilung, Gruppe und Gremium mit Rechten (Muster FraktionPerfekt) | Funktionsträger, lesend alle Mitglieder | – | 1 |
| UC-1804 | Amtsübergabe: neue Kassenwartin übernimmt Rollen, Aufgaben und Zugänge zum Stichtag | Vorstand | alte Rollen beenden | 1 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-1801 | Jede Automatik schreibt ins Protokoll mit Pseudonymen; Postausgang (Outbox) für alles, was das System verlässt; Demo-Schutz | Muss | 0 |
| FA-1802 | Folgeschritte nach jeder Aktion (`NaechsteSchritte`), gesperrte Aktionen erklärt (`BegruendeterButton`) | Muss | 0 |
| FA-1803 | Fristenprüfung und Löschkonzept je Datenart (Austritt, Teilhabe, Fotos, Tickets) | Muss | 1 |
| FA-1804 | Wissensübergabe bei Amtswechsel: Aufgaben, Dokumente, Zugänge, Termine einer Rolle bleiben an der Rolle, nicht an der Person | Muss | 1 |
| FA-1805 | **Ein Aufgabenbegriff** (20.12.2026): Gespeichert wird genau eine Art Aufgabe, mit Text, Zuständigkeit (Rolle als Korb, Person durch Übernehmen oder Zuweisen), Frist (festes Datum oder Tage vor bzw. nach einer Veranstaltung) und höchstens einem Bezug (Veranstaltung oder Programmpunkt, Sponsor, Förderantrag, Beschluss). Erledigt, übernommen und zugewiesen stehen im Vorgang. Was sich aus den Daten ergibt (offener Mitgliedsantrag, fehlende Anwesenheit, Vertretungsanfrage), bleibt eine gerechnete Sicht und wird nie als Aufgabe gespeichert. „Heute“, Aufgabenkorb und Checkliste (FA-1409) sind Sichten auf dieselben Zeilen | Muss | 2 |
| FA-1806 | **Ablage** (22.12.2026, WK-1119) ✅: Jede Abteilung, Gruppe und jedes Gremium hat einen obersten Ordner, darunter eigene Ordner bis sechs Ebenen. Lesen dürfen die Mitglieder samt Untergruppen und Eltern, im Gremium nur wer ihm angehört; ablegen darf die Leitung, im Gremium jedes Mitglied; Vorstand und Geschäftsführung überall. Ordner „nur für die Leitung“ gelten mit allem darunter. Gleicher Name = neue Version, Gelöschtes bleibt 30 Tage im Papierkorb. Öffnen steht im Ausgabeprotokoll (`AblageDienst`, `/ablage`) | Muss | 1 |

## Regeln zur Ablage

- Die Ablage gehört der Einheit, nicht der Person im Amt: Nach einem Wechsel sieht die neue Leitung alles, die bisherige nichts mehr (FA-1804).
- Dateien aufgelöster Einheiten erreichen Vorstand und Geschäftsführung weiter.
- Angenommen werden PDF, Bilder, Word, Excel, PowerPoint und OpenDocument ohne Makros, Text, Kalender, MP3 und MusicXML bis 20 MB. Fotos verlieren
  Aufnahmeort und Gerät.
- Inhalte von Dateien erfasst die Anonymisierung nicht ⚑ prüfen: Wer Listen mit Personendaten ablegt, löscht sie selbst.
