# Nichtfunktionale Anforderungen

| ID | Bereich | Anforderung |
| --- | --- | --- |
| NFA-01 | Lizenz | Open Source unter EUPL-1.2 wie VhsPerfekt und SchulPerfekt (entschieden, Klaus 19.12.2026) |
| NFA-02 | Betrieb | Selbst hostbar (Deploy-Kit aus coreperfect, Linux, systemd, nginx), PostgreSQL 17 im Docker-Image; ein Server für mehrere Vereine: eine Software in einem Prozess, je Verein eigene Datenbank, Konfiguration, Schlüssel und Adresse; Einstellungen erbt ein Verein nur nach Positivliste; fällt einer aus, laufen die anderen weiter (Klaus, 30.12.2026, [Mehrere Vereine](../../mehrere-vereine.md)) |
| NFA-03 | Mengen | Ein Verein bis 5.000 Mitglieder und 30 Abteilungen; Turnier bis 128 Teams und 16 Felder |
| NFA-04 | Lastspitzen | Turniertag: 50 Erfassende und 1.000 Zuschauende gleichzeitig; Vorverkaufsstart: 500 gleichzeitige Platzwahlen ohne Doppelbuchung |
| NFA-05 | Antwortzeit | Masken unter 1 s (95 %), Ergebnis am Monitor unter 2 s nach Eingabe |
| NFA-06 | Offline | Ergebniserfassung, Anwesenheit, Einlass-Scan und Notfallhinweise funktionieren bei schlechtem Netz und senden nach |
| NFA-07 | Sicherheit | Zielbild coreperfect (WK-…), OWASP ASVS Stufe 2, CSP ohne Inline-Skripte, zweiter Faktor für Funktionsträger mit Finanz- oder Gesundheitszugriff |
| NFA-08 | Datenschutz | DSGVO; Art.-9-Daten (Gesundheit, Teilhabe, politische Meinung bei Parteien) feldverschlüsselt; Auskunft nach Art. 15 als Export; Löschkonzept je Datenart |
| NFA-09 | Barrierefreiheit | WCAG 2.2 AA / BITV 2.0 in allen Oberflächen inkl. Monitor und öffentlicher Seiten; Leichte Sprache für Kernabläufe |
| NFA-10 | Mobil | Responsive PWA ab 360 px, installierbar, Push |
| NFA-11 | Sprache | Fachcode und Oberfläche Deutsch; Mehrsprachigkeit nach coreperfect WK-701 ff. |
| NFA-12 | Sicherung | tägliche Sicherung mit Rücksicherungsprobe (Deploy-Kit), Wiederherstellung je Verein |
| NFA-13 | Nachvollziehbarkeit | Protokolle unveränderlich, Finanzen GoBD-konform, Losentscheide wiederholbar |
| NFA-14 | Qualität | Build mit Warnungen als Fehler, Tests für Rechte und Grenzfälle, Architekturtests für Datenregeln, Browserprüfung |
| NFA-15 | Erweiterbarkeit | Vereinsprofile, Turnierformate, Tabellenregeln und Adapter ohne Änderung des Kerns ergänzbar |
| NFA-16 | Pseudonyme | Kurzkennungen aus SHA-256 der Id (10 Hex-Zeichen), nie aus dem Id-Präfix (SchulPerfekt NFA-20) |
| NFA-17 | Live-Modul, Last | 10.000 Zuschauende gleichzeitig je Veranstaltung auf einem Server (FA-906). Der Aufwand zum Erzeugen der Pakete hängt nicht von ihrer Zahl ab; Lasttest vor dem ersten großen Lauf ⚑ Zielwert bestätigen |
| NFA-18 | Live-Modul, Aktualität | Neues ist nach höchstens N Sekunden (FA-908) plus 2 s sichtbar, nach einer Ruhephase nach 2 s. NFA-05 gilt weiter für Monitor und Erfassung |
| NFA-19 | Live-Modul, Größe | erste Ansicht höchstens 100 KiB komprimiert (Programm, Gestaltung und erste Pakete, ohne Bilder), davon das Programm der Handy-Seite höchstens 30 KiB und ohne three.js, je Paket höchstens 64 KiB unkomprimiert |
