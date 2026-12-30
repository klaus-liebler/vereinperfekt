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
| FA-1803 | ✅ Fristen und Löschkonzept je Datenart (30.12.2026), Fristen im Vereinsprofil änderbar. Mit Ankündigung löscht `LoeschfristDienst`: Bankdaten beendeter oder nach 36 Monaten verfallener SEPA-Mandate (425 Tage), Spenderdaten und Doppel (zehn Jahre ab Jahresende, FA-2107), Namen in Einzelturnieren ohne Einwilligung (365 Tage; es bleibt die Startnummer), beendete Besetzung und die Ausgetretener (365), Arbeitseinsätze, Gutschriften, Befreiungen und abgelaufene Nachweise (drei Jahre ab Jahresende, ganze Jahre), Protokoll der Auswertungen (365, mindestens 90 für WK-1212). Höchstens einmal im Monat geht eine Mail an die Geschäftsführung (ohne sie an den Vorstand), 30 Tage später wird gelöscht, nie mehr als angekündigt; unter „Datenschutz“ lässt sich jede Datenart mit Grund bis zu einer Wiedervorlage zurückstellen (WK-1203). Alle Dauern ⚑ prüfen | Muss | 1 |
| FA-1804 | Wissensübergabe bei Amtswechsel: Aufgaben, Dokumente, Zugänge, Termine einer Rolle bleiben an der Rolle, nicht an der Person | Muss | 1 |
| FA-1805 | **Ein Aufgabenbegriff** (20.12.2026): Gespeichert wird genau eine Art Aufgabe, mit Text, Zuständigkeit (Rolle als Korb, Person durch Übernehmen oder Zuweisen), Frist (festes Datum oder Tage vor bzw. nach einer Veranstaltung) und höchstens einem Bezug (Veranstaltung oder Programmpunkt, Sponsor, Förderantrag, Beschluss). Erledigt, übernommen und zugewiesen stehen im Vorgang. Was sich aus den Daten ergibt (offener Mitgliedsantrag, fehlende Anwesenheit, Vertretungsanfrage), bleibt eine gerechnete Sicht und wird nie als Aufgabe gespeichert. „Heute“, Aufgabenkorb und Checkliste (FA-1409) sind Sichten auf dieselben Zeilen | Muss | 2 |
| FA-1806 | **Ablage** (22.12.2026, WK-1119) ✅: Jede Abteilung, Gruppe und jedes Gremium hat einen obersten Ordner, darunter eigene Ordner bis sechs Ebenen. Lesen dürfen die Mitglieder samt Untergruppen und Eltern, im Gremium nur wer ihm angehört; ablegen darf die Leitung, im Gremium jedes Mitglied; Vorstand und Geschäftsführung überall. Ordner „nur für die Leitung“ gelten mit allem darunter. Gleicher Name = neue Version, Gelöschtes bleibt 30 Tage im Papierkorb. Öffnen steht im Ausgabeprotokoll (`AblageDienst`, `/ablage`) | Muss | 1 |

## Regeln zur Ablage

- Die Ablage gehört der Einheit, nicht der Person im Amt: Nach einem Wechsel sieht die neue Leitung alles, die bisherige nichts mehr (FA-1804).
- Dateien aufgelöster Einheiten erreichen Vorstand und Geschäftsführung weiter.
- Angenommen werden PDF, Bilder, Word, Excel, PowerPoint und OpenDocument ohne Makros, Text, Kalender, MP3 und MusicXML bis 20 MB. Fotos verlieren
  Aufnahmeort und Gerät.
- **Suche** (30.12.2026) über alle lesbaren Ordner, auch in der Alles-Suche: Namen mit Tippfehlern, Inhalte wörtlich und nur in der neuesten Fassung. Durchsuchbar sind PDF mit Text,
  Word, Excel, PowerPoint, OpenDocument, Textdateien, Kalender und MusicXML. Scans und Bilder nicht. Der Text wird beim Ablegen entnommen, höchstens 200.000 Zeichen.
- **Link nach außen** (30.12.2026): Wer ablegen darf, gibt eine einzelne Datei frei, höchstens 90 Tage, Vorschlag 14. Gezeigt wird die neueste Fassung ohne Anmeldung (`/freigabe/…`).
  Gespeichert ist nur der Hash des Codes. Widerruf, Papierkorb und ein Ordner nur für die Leitung schließen den Link sofort. Jeder Abruf zählt und steht im Protokoll;
  Abrufe je Adresse sind begrenzt (WK-203). Abgelaufene Links löscht der Tageslauf nach der Frist für Nachrichten. Listen mit Personendaten nach außen ⚑ prüfen: Ein Hinweis rät ab, gesperrt ist es nicht.
- **Speicherplatz** (30.12.2026): Grenze je Verein im Vereinsprofil, Vorgabe 5 GB, gerechnet samt früheren Fassungen und Papierkorb. Wer ablegen darf, sieht den Stand; ist die Ablage voll, wird
  nichts mehr angenommen.
- Inhalte von Dateien erfasst die Anonymisierung nicht ⚑ prüfen: Wer Listen mit Personendaten ablegt, löscht sie selbst.
