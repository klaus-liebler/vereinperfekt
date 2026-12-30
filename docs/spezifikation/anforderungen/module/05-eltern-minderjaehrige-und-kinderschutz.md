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
| UC-506 | Eltern überlassen ihrem Kind das Zu- und Absagen und holen es bei Bedarf zurück (Klaus, 27.12.2026) | Eltern | Mailadresse oder App des Kindes einrichten | 2 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-501 | Eltern-Kind-Verknüpfung mit Sorgerechtsstatus; getrennt lebende Eltern mit getrennten Konten. Sperren gehen den Befugnissen vor: Ein Abholverbot nimmt nur das Abholen, Auskunfts- und Kontaktsperre nehmen alles (Klaus, 20.12.2026) | Muss | 1 |
| FA-507 | ✅ **Haushalt und Sorgerecht sind getrennt** (30.12.2026): Wer mit einem Kind zusammenlebt, bekommt dadurch keine Befugnis; Regeln in Modul 2 (FA-236) | Muss | 1 |
| FA-502 | Altersgrenzen (Selbstbedienung, Stimmrecht, Einwilligungsfähigkeit) aus Vereinsprofil und Satzung | Muss | 1 |
| FA-503 | Führungszeugnis nur als Vermerk (Datum der Einsicht, Ergebnis „ohne Eintrag“), keine Kopie speichern (§ 72a SGB VIII ⚑) | Muss | 1 |
| FA-504 | Notfallkontakte und Gesundheitshinweise für Übungsleitung im Termin sichtbar, offline auf dem Handy verfügbar. Umgesetzt je Gruppe unter `/teilhabe` (FA-602); Personen mit Kontakt- oder Auskunftssperre erscheinen nur mit Name und Warnung, ohne Telefonnummer (Klaus, 20.12.2026); die Verknüpfung mit dem einzelnen Termin folgt mit der Trainingsverwaltung (Modul 7) | Muss | 1 |
| FA-505 | Kommunikation mit Minderjährigen nur in Gruppen oder mit Eltern in Kopie (Schutzkonzept) | Muss | 1 |
| FA-506 | ✅ **„Antwortet selbst“** (Klaus, 27.12.2026): Eltern schalten es je Kind ein und jederzeit wieder aus; Regeln darunter | Muss | 2 |

## Antwortet selbst (FA-506)

Stand: 27.12.2026, gebaut. Ohne Erklärung der Eltern (Klaus, 27.12.2026) antworten für Minderjährige nur Eltern mit Befugnis „An- und Abmeldung“, Begleitpersonen und die Leitung. Eingeschaltet wird es unter „Familie“ (`/familie`) oder im Auftrag der Eltern auf der Personenseite. Die Regeln im Einzelnen sind Vorschläge, Klaus kann widersprechen:

- **Umfang:** nur Zu- und Absagen samt Hinweis an die Leitung, für Training, Proben, Aufführungen, Feste, Spiele und Turniere. Nicht: Mitfahrten, Einwilligungen, Zahlungen, Arbeitseinsätze und längere Abwesenheiten.
- **Wer umstellt:** ein Elternteil, der für das Kind einwilligen darf (Befugnis „Einwilligung“), oder die Verwaltung in seinem Auftrag. Ein Elternteil genügt, die übrigen werden informiert. Zurückholen kann es jeder von ihnen. ⚑ Bei getrennt lebenden Eltern prüfen.
- **Ab wann:** Mindestalter im Vereinsprofil, einstellbar, Vorgabe 12 Jahre (Klaus, 27.12.2026).
- **Eltern bleiben im Bild:** Sie bekommen dieselbe Einladung in Kopie (Schutzkonzept, FA-505), sehen die Antwort und dürfen sie ändern. Die letzte Antwort gilt; ändert einer die Antwort des anderen, erfährt der es.
- **Zustellung:** Das Kind bekommt einen eigenen Antwort-Link an seine Mailadresse oder in die App. Fehlt beides, geht die Einladung nur an die Eltern, und die Seite sagt das beim Einschalten.
- **Mit 18** endet die Einstellung von selbst: Das Mitglied antwortet allein (UC-505). Bei rechtlicher Betreuung bleibt es, wie es ist.
- **Austritt oder Kontaktsperre:** Geprüft wird wie immer beim Antworten. Eine Sperre gegen einen Elternteil nimmt dem Kind nichts.
