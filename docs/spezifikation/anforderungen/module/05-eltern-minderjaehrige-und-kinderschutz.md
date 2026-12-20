# Modul 5 – Eltern, Minderjährige und Kinderschutz

Modul 5 der [Anforderungen](../README.md). Anwendungsfälle (UC-5nn) und funktionale Anforderungen (FA-5nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-501 | Eltern melden ihr Kind von einem Training/einer Probe ab | Eltern | Übungsleitung sieht Abmeldung | 1 |
| UC-502 | Eltern hinterlegen Abholberechtigte und „darf allein nach Hause“ | Eltern | – | 1 |
| UC-503 | Einwilligungen (Fotos, Fahrten im Privat-Pkw, Teilnahme an Auswärtsturnieren) einholen und nachhalten | Jugendleitung | fehlende Einwilligungen erinnern | 1 |
| UC-504 | Kinderschutzbeauftragte überwacht erweiterte Führungszeugnisse aller Betreuenden (Einsicht, Datum, Wiedervorlage) | Kinderschutzbeauftragte | Wiedervorlage in 5 Jahren ⚑ | 1 |
| UC-505 | Volljährigkeit: Rechte der Eltern enden automatisch, Mitglied wird informiert | System | eigenes Konto einrichten | 1 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-501 | Eltern-Kind-Verknüpfung mit Sorgerechtsstatus; getrennt lebende Eltern mit getrennten Konten. Sperren gehen den Befugnissen vor: Ein Abholverbot nimmt nur das Abholen, Auskunfts- und Kontaktsperre nehmen alles (Klaus, 20.12.2026) | Muss | 1 |
| FA-502 | Altersgrenzen (Selbstbedienung, Stimmrecht, Einwilligungsfähigkeit) aus Vereinsprofil und Satzung | Muss | 1 |
| FA-503 | Führungszeugnis nur als Vermerk (Datum der Einsicht, Ergebnis „ohne Eintrag“), keine Kopie speichern (§ 72a SGB VIII ⚑) | Muss | 1 |
| FA-504 | Notfallkontakte und Gesundheitshinweise für Übungsleitung im Termin sichtbar, offline auf dem Handy verfügbar. Umgesetzt je Gruppe unter `/teilhabe` (FA-602); Personen mit Kontakt- oder Auskunftssperre erscheinen nur mit Name und Warnung, ohne Telefonnummer (Klaus, 20.12.2026); die Verknüpfung mit dem einzelnen Termin folgt mit der Trainingsverwaltung (Modul 7) | Muss | 1 |
| FA-505 | Kommunikation mit Minderjährigen nur in Gruppen oder mit Eltern in Kopie (Schutzkonzept) | Muss | 1 |
