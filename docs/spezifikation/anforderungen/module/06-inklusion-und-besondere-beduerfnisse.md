# Modul 6 – Inklusion und besondere Bedürfnisse ★

Modul 6 der [Anforderungen](../README.md). Anwendungsfälle (UC-6nn) und funktionale Anforderungen (FA-6nn).

Auftrag von Klaus (19.12.2026): „Habe auch Kinder mit speziellen Bedürfnissen und Inklusion im Blick!“ Inklusion ist deshalb ein
eigenes Modul **und** ein Querschnitt, der in allen anderen Modulen gilt ([Querschnittsanforderungen](../06-querschnittsanforderungen.md#inklusion-und-barrierefreiheit)).

## Grundsätze

1. **Freiwillig und von der Familie gesteuert.** Ein Teilhabeprofil legen die Person selbst oder ihre Erziehungsberechtigten/rechtlichen
   Betreuer an. Der Verein fragt nie nach Diagnosen; es zählt, **was hilft**, nicht was jemand „hat“.
2. **Need-to-know.** Hinweise sind nach Empfängern gestuft: Übungsleitung der eigenen Gruppe sieht praktische Hinweise, nur
   Inklusionsbeauftragte sehen mehr, und Gesundheitsdaten (Art. 9 DSGVO) werden verschlüsselt gespeichert, Zugriffe protokolliert.
3. **Gleiche Wege für alle.** Keine Sonderlisten, die jemanden sichtbar markieren; Hilfen erscheinen nur bei denen, die sie brauchen.
4. **Robust gegen fehlende Angaben.** Fehlt ein Profil, verhindert das nichts; im Notfall zeigt das System alle hinterlegten Kontakte
   (Regel NFA-21 aus SchulPerfekt).

## Anwendungsfälle

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-601 | Eltern legen für ihr Kind ein Teilhabeprofil an: was hilft (feste Bezugsperson, Ankündigung von Änderungen, Pausen, Rückzugsort), was vermieden werden soll (laute Pfiffe, Gedränge), Kommunikation (Gebärden, Bildkarten), Notfallhinweise (Epilepsie-Plan, Diabetes, Allergie) | Eltern | Freigabe für Übungsleitung der Gruppen erteilen | 1 |
| UC-602 | Übungsleitung sieht vor dem Training einen kurzen, praktischen Hinweis („braucht Ankündigung vor Übungswechsel“), auch offline | Übungsleitung | Rückmeldung an Eltern nach dem Training | 1 |
| UC-603 | Assistenz/Begleitperson wird dem Kind zugeordnet, sieht dessen Termine, meldet sich mit an und bekommt Zutritt ohne Mitgliedschaft | Eltern / Inklusionsbeauftragte | Begleitperson informieren | 1 |
| UC-604 | Gruppe wird mit Betreuungsschlüssel geplant: Wenn Kinder mit erhöhtem Betreuungsbedarf zugesagt haben, schlägt das System eine zweite Betreuungsperson vor | System | Helfer anfragen | 2 |
| UC-605 | Turnier mit Leistungsgruppen (Divisioning nach Special-Olympics-Vorbild) und Unified-Teams | Turnierleitung | Spielplan erzeugen | 2 |
| UC-606 | Termin- und Ablaufplan in Leichter Sprache mit Bildern („Erst umziehen, dann aufwärmen, dann spielen“) für ein Kind ausdrucken oder in der App zeigen | Übungsleitung / Eltern | – | 2 |
| UC-607 | Besucher bucht Rollstuhlplatz mit Begleitperson (Begleitperson frei bei Merkzeichen B, Regel des Vereins) | Gast | Anreiseinfos barrierefrei senden | 2 |
| UC-608 | Inklusionsbeauftragte erzeugt Nachweise für Förderanträge (Teilnehmende, Stunden, Assistenzbedarf – anonymisiert) | Inklusionsbeauftragte | Antrag als PDF exportieren | 2 |
| UC-609 | Fahrgemeinschaft berücksichtigt Rollstuhl, Kindersitz, Begleitperson | Organisator | passende Fahrer anfragen | 2 |
| UC-610 | Mitgliedsbeitrag ermäßigen oder über Bildung und Teilhabe abrechnen, ohne dass Gruppe oder Übungsleitung davon erfahren | Kassenwart | Nachweis-Wiedervorlage | 1 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-601 | ✅ Teilhabeprofil als versioniertes Merkmal mit drei Sichtbarkeitsstufen: „Übungsleitung meiner Gruppen“, „Inklusionsbeauftragte“, „nur Notfall“; Freigabe je Gruppe widerrufbar. Pflegen und freigeben dürfen nur die Person selbst (volljährig) und wer für sie einwilligen darf; Vorstand und Geschäftsführung haben keinen Zugriff. Ohne Freigabe sieht die Übungsleitung keine Angaben, auch nicht im Notfall, aber immer die Notfallkontakte; Inklusionsbeauftragte sehen die Profile ohne Freigabe. Speichern nur mit ausdrücklicher Einwilligung, Löschen entfernt alle Fassungen (⚑ prüfen). Eine zugesagte Vertretung (UC-702) sieht ein Profil nur, wenn die Familie bei der Gruppe zusätzlich „auch für Vertretungen“ ankreuzt (Vorgabe aus, Klaus, 20.12.2026), und nur am Tag ihres Termins, auch offline; ohne das Häkchen sieht sie an diesem Tag nur die Notfallkontakte, keine Angaben und Pläne (Klaus, 20.12.2026); gesperrte Kontakte wie in FA-602 nur mit Name und Warnung. Jeder Zugriff steht im Protokoll der Familie | Muss | 1 |
| FA-602 | ✅ Notfallhinweise und Notfallpläne (z. B. Krampfanfall, Unterzuckerung) als Dokument am Profil, offline auf dem Handy der Übungsleitung für die Dauer des Termins. Bis zu drei Pläne (PDF, JPEG, PNG, je 3 MB). „Im Notfall öffnen“ gibt es für jedes Mitglied der Gruppe und zeigt alle Kontakte; gesperrte Personen stehen zuletzt und mit deutlicher Warnung, bei Kontakt- oder Auskunftssperre ohne Telefonnummer, auch im Offline-Paket (Klaus, 20.12.2026). Ohne Netz: Die Übungsleitung lädt ihre Gruppe bewusst für 3, 6 oder 12 Stunden aufs Handy, das steht im Protokoll der Familie | Muss | 1 |
| FA-603 | ✅ Feldverschlüsselung für Gesundheits- und Teilhabedaten (AES-256-GCM, Schlüssel je Mandant, coreperfect WK-403 ff.), Zugriffsprotokoll für Betroffene einsehbar, gelöscht nach 1 Jahr (Vorgabe, im Vereinsprofil änderbar, ⚑ prüfen) | Muss | 1 |
| FA-604 | Assistenz/Begleitperson als Rolle „Begleitung“ einer Person: Termine, Zu-/Absage, Zutritt, kein Zugriff auf andere Mitglieder; Begleitung zählt bei Belegungs- und Fahrplanung mit | Muss | 1 |
| FA-605 | Barrierefreiheitsmerkmale an Räumen, Plätzen und Veranstaltungsorten (stufenlos, rollstuhlgerechtes WC, induktive Höranlage, Rückzugsraum, reizarme Zone, Parkplatz) – gefiltert bei Raumwahl und angezeigt bei Terminen | Muss | 1 |
| FA-606 | Betreuungsschlüssel je Gruppe (Regel) und Warnung, wenn zugesagte Teilnehmende den Schlüssel übersteigen; nur als Hinweis, nie als Sperre | Soll | 2 |
| FA-607 | Leichte Sprache als Sprachvariante der Oberfläche (Startseite, Termine, Anmeldung) und Bildpläne aus Piktogrammen (Lizenz ⚑ prüfen) | Soll | 2 |
| FA-608 | Turnierformate mit Leistungsgruppen (Einteilung nach Sichtungsrunde, max. Leistungsabstand konfigurierbar) und Unified-Teams | Soll | 2 |
| FA-609 | Ticketing mit Rollstuhlplätzen, Begleitplätzen, Plätzen nahe Ausgang und Hinweis auf Höranlage; Begleitperson kostenfrei nach Vereinsregel | Muss | 2 |
| FA-610 | Ankündigungen von Änderungen (Raum, Zeit, Übungsleitung) gehen an Familien mit Profilhinweis „braucht Vorankündigung“ bevorzugt und früh | Soll | 2 |
| FA-611 | Qualifikationen der Übungsleitung (z. B. Inklusion, Erste Hilfe, Epilepsie-Notfall) mit Ablauf; Vorschlag passender Betreuender | Soll | 2 |
| FA-612 | Statistik nur zusammengefasst mit Mindestzellgröße k = 10 (Regel aus SchulPerfekt FK-13 für Gesundheitsdaten) | Muss | 2 |
| FA-613 | Oberfläche nach WCAG 2.2 AA (Bildschirmleser, Tastatur, Kontrast, große Bedienelemente, keine Zeitlimits ohne Verlängerung) | Muss | 0 |
