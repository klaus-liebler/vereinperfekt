# VereinPerfekt – Fahrplan

Stand: 20.12.2026 · Entwurf 1. Phasen siehe [Phasenplan](anforderungen/09-phasenplan-und-pilot.md).

Nach jedem Fahrplan-Punkt (jedem Teil einer Iteration) wird das Datenmodell auf Normalformen, Redundanzen, doppelte Konzepte und
sinnvolle Abstraktionen geprüft; Befunde gehen an Klaus (Entscheidung 20.12.2026). Letzter Umbau: 20.12.2026 nach I3 Teil 2; letzte Prüfung: 20.12.2026 vor der Hallenregie: Barrierefreiheit stand doppelt an Lauf und
Kartenverkauf und gehört jetzt der Veranstaltung; `Rueckmeldung` gilt auch für Einladungen zu Festen; Erinnerungsstufe und Gästezahl werden gerechnet.

| Iteration | Inhalt | Stand |
| --- | --- | --- |
| I0 – Start | Repository, Spezifikation (22 Module), coreperfect als Submodul, Turnierkern mit Tests, Vorführung Live-Erfassung und Monitor im Speicher | ✅ 19.12.2026 |
| I1 – Fundament | Application/Infrastructure/Adapters.Mocks, PostgreSQL mit Datenregeln aus VhsPerfekt, Anmeldung (`CorePerfect.Sicherheit`), Rollen je Bereich, Mitglieder bitemporal, Vereinsprofil, Demodaten der erfundenen Vereine, Postausgang und Protokoll | ✅ 19.12.2026 – Teil 1: PostgreSQL mit Ausschlussbedingungen, Personen und Familienmodell bitemporal, Mitgliederliste zum Stichtag, Aufnahme, Akte mit allen Rollen und Datenhistorie, Namensänderung/Korrektur, Austritt, Demodaten SC26 Greven. Teil 2: Anmeldung mit `CorePerfect.Sicherheit` (Zugänge, Brücke, Sicherheitsprotokoll), Vereinsprofil (Grundart mit Begriffen, Altersgrenzen ab Datum), Postausgang mit Versand im Hintergrund und Mock-Zustellung (Begrüßungsmail bei Aufnahme). Weiter in I2/I3: Online-Antrag, Familienkonten in der App, Mandantentrennung mehrerer Vereine |
| I2 – Turniere echt | Turniere in der Datenbank, Online-Anmeldung inkl. Kadermeldung von Gastvereinen, Feld-Einmal-Links, Endrunde, Monitor mit fester Kurzadresse und Folienplan, Hinweisfolien, Fundbüro (Modul 20), Einbettungsbaustein mit Mitgliedsantrag (FA-211: Web-Komponente und zuerst TYPO3-Extension, danach WordPress und iframe) | ⏳ Teil 1 (19.12.2026): Turniere in PostgreSQL (Turnier, Mannschaften, Losprotokoll mit Startwert, Gruppeneinteilung, Spiele mit Vorspiel-Verweisen, Ergebnismeldungen als Ereignisse mit Korrekturgrund), `TurnierDienst` mit Rechten (Verwaltung oder Abteilungs-/Jugend-/Übungsleitung der ausrichtenden Einheit), Endrunde über Kreuz mit Spiel um Platz 3, Seiten `/turniere`, `/turniere/neu`, Turnierleitung, öffentliche Live-Ansicht und Monitor mit Live-Aktualisierung. Teil 2: Gerätezugänge ohne Konto (nur SHA-256-Hash gespeichert, einzeln widerrufbar): Feld-Links `/feld/{code}` mit Tor-Zählern fürs Handy, nur Spiele des eigenen Felds, abweichende Zweitmeldung braucht Grund (Doppelerfassung); Monitor-Kopplung `/anzeige/{code}` bzw. Code-Eingabe unter `/anzeige`, Widerruf sperrt offene Geräte sofort. Teil 3: Live-Ansicht/Monitor je Feld, mehrere oder ganzes Turnier (FA-811), Zwischenstände am Feld und Nachtrag im Nachgang (FA-812), Korrektur eines Endstands nur durch die Turnierleitung mit Grund (UC-807). Teil 4: Losentscheid bei Gleichstand nach allen Kriterien (Startwert und gezogene Reihenfolge im Protokoll, wird nach einer Korrektur, die den Gleichstand ändert, ungültig), Kriterienreihenfolge je Turnier wählbar (Fußball: Punkte, Tordifferenz, erzielte Tore, direkter Vergleich, Los; Variante direkter Vergleich vor Tordifferenz). Teil 5: Hinweisfolien je Turnier mit Ort und Sichtbarkeitszeitraum, Folienplan (Folie, Dauer, Bedingung) für alle Monitore eines Turniers oder je Monitor, Rückfall auf Turnierplan bzw. Vorgabe; Folien „Letzte Ergebnisse“ und „Endrunde“. Teil 6: Online-Meldung für Gastvereine (FA-809, UC-810): Einladungslink je Verein ohne Personenkonto (`/meldung/{code}`, widerrufbar), Mannschaften melden und zurückziehen, Kader mit Rolle (Spieler/in, Betreuer/in, Begleitperson), Geburtsjahr, Pass-Nr. falls verlangt; Ausschreibung mit Meldeschluss, Jahrgängen, Höchstzahl; Prüfregeln sperren die Bestätigung, Änderungen verlangen neue Bestätigung; Übersicht für die Turnierleitung. Teil 7: Fundbüro (Modul 20): Fundsachen erfassen mit Kategorie, Fundort, Zeit, Turnierbezug und Aufbewahrungsort (alle mit einer Funktion im Verein), Wertsachen und Hilfsmittel für Mitglieder nur als Kategorie und Herausgabe nur mit Nachweis, Verlustmeldung auch ohne Konto (`/fundbuero/verlust`, Link „Etwas verloren?“ auf der Live-Ansicht) mit Name/Kontakt, die die tägliche Automatik nach 90 Tagen ⚑ löscht; Abgleich als Vorschlag (Kategorie, Zeitraum, gemeinsame Wörter, gleiches Turnier), Hilfsmittel und Brillen dringend oben; Übergabe erledigt die Verlustmeldung. Offen: Offline-Puffer am Feld, Bild/Lageplan auf Hinweisfolien, Fotos der Fundsachen (mit Bildablage), Benachrichtigung der Trainingsgruppe (UC-2002, mit I4). Teil 8: Auswärtsturniere (Modul 10): Einladung anderer Vereine an die Eltern weiterleiten, Zu-/Absage je Kind, Mitfahrbörse mit Kindersitz/Rollstuhl, Kader anpassen und für den einladenden Verein exportieren (Zwischenablage); beim eigenen Turnier Kaderangaben festlegen (kein Kader bis Rückennummer/Position) mit Kaderfrist vor dem ersten Spiel, Einfügen im Meldeportal (FA-813, FA-814). Teil 9: Online-Mitgliedsantrag (UC-201/202, FA-204) und Einbettung (FA-211, UC-208): öffentliche API mit Rechenaufgabe statt Captcha, CORS und Rahmen nur für eingetragene Websites, Webschutz aus coreperfect eingeschaltet; Web-Komponente `<verein-mitgliedsantrag>`, iframe `/einbetten/mitgliedsantrag`, Direktlink `/antrag/{abteilung}`; Verwaltung `/mitglieder/antraege` (annehmen legt Mitglied mit Haushalt an, ablehnen mit Grund) und `/verwaltung/einbettung` (Websites, Code, Vorschau); TYPO3-Extension `einbettung/typo3/vereinperfekt` (in TYPO3 14.3 geprüft). Teil 10 (20.12.2026): WordPress-Plugin `einbettung/wordpress/vereinperfekt` mit Block und Shortcode (in WordPress 6.9 geprüft). Teil 11 (20.12.2026): QR-Code und druckbarer Aushang A4 (`/verwaltung/einbettung/aushang`), Eingangsbestätigung per Mail; der Postausgang kennt als Empfänger eine Person oder einen Mitgliedsantrag. Teil 12 (20.12.2026): Kaderdaten werden 90 Tage nach dem Turnier gelöscht, Fundsachen-Folie für den Monitor, Abgabe nicht abgeholter Fundsachen nach Frist |
| I3 – Mitglieder-App | PWA, Startseite „Heute“, Zu-/Absage, Kalender-Abo, Web Push, Eltern und Familienkonten, Teilhabeprofil (Modul 6) | ⏳ Teil 1 (20.12.2026): Startseite „Heute“ mit Terminen der Familie und der geleiteten Mannschaften, Zu-/Absage mit einem Tipp, Aufgaben der Verwaltung; persönliches Kalender-Abo `/kalender`; installierbare App mit Offline-Seite. Teil 2 (20.12.2026): Mitteilungen aufs Handy (Web Push) bei neuer Einladung und Änderung der Mitfahrt, `/mitteilungen`. Teil 3 (20.12.2026): Nachrichten der Leitung an ihre Gruppe samt Eltern mit Lesebestätigung, `/nachrichten`. Teil 4 (20.12.2026): Teilhabeprofil `/teilhabe` mit Sichtstufen, Freigabe je Gruppe, Feldverschlüsselung und Zugriffsprotokoll für die Familie (FA-601, FA-603). Teil 5 (20.12.2026): alle Notfallkontakte, Notfallpläne als Dokument, Hinweise ohne Netz (FA-504, FA-602), Löschfrist für das Zugriffsprotokoll. Teil 6 (20.12.2026): Ergebniseingabe am Feld ohne Netz mit Nachsenden, widersprüchliche Endstände bei der Turnierleitung (FA-804, aus I2); Notfallseite ohne Nummern gesperrter Personen |
| I4 – Training und Proben | Räume und Plätze, Regeltermine, Anwesenheit, Besetzung | ✅ Teil 1 (20.12.2026): Räume und Plätze mit Teilflächen und Barrierefreiheit (FA-701), wöchentliche Regeltermine mit Änderung ab Datum, Zusatztermine, Absagen und Verlegen mit Nachricht an Gruppe und Eltern (UC-701, UC-702), Ferien und Raumsperren (FA-702), Doppelbelegung und Belegungsplan (UC-706); Anzeige auf „Heute“ und im Kalender-Abo. Teil 2 (20.12.2026): Abmelden oder Zusagen je Gruppe auf „Heute“ und am Termin, Anwesenheit für Gruppe, Begleitpersonen und Leitung mit Minuten, Übersicht `/regeltermin/gruppe/{id}` nur für die Leitung, Löschfrist 1 Jahr (UC-703, FA-703, FA-707; Grundlage für UC-311). Teil 3 (20.12.2026): Vertretung der Leitung anfragen, zusagen, zurückziehen (UC-702), Mitteilung bei kurzfristiger Abmeldung. Teil 4 (20.12.2026): Besetzung mit Zweitbesetzung, Szenen/Stücke, Probenplan je Termin mit Einladung nur der Gebrauchten, Hinweis an die Zweitbesetzung (UC-704, UC-705, FA-704, FA-705). Teil 5 (20.12.2026): Gäste und Probetraining am Termin (UC-206), Termine über Mitternacht, Teilhabeprofil auch für Vertretungen. Nachtrag (20.12.2026): Schulferien aus Kalenderdatei, `/regeltermin/ferien` (FA-702), und Feiertage je Bundesland aus `CorePerfect.Kalender` |
| I4b – Live-Modul | Schlanke Live-Seite `/live/{code}` für Teilnehmende und Zuschauer, versionierte Datenpakete mit Takt, Meldekanal (FA-906 bis FA-912, NFA-17 bis NFA-19), zuerst die Handy-Seite für Turniere (Vite, Lit, TypeScript im Ordner `web/`); danach als Ausbau Monitor und Leinwand mit three.js (FA-913); Läufe (FA-2309) mit I7. Handy-Seite für Turniere und Läufe umgesetzt am 20.12.2026 | ◐ Handy-Seite fertig |
| I5 – Finanzen | Beiträge, Zahlungsschnittstelle mit SEPA-Lastschrift und GiroCode (FA-312, FA-314, FA-315), CAMT, Buchhaltung nach Sphären, Spenden mit Zuwendungsbestätigung und Dankesbrief (21), Kassenprüfung (22) | ⏳ Teil 1 (20.12.2026): Beitragsordnung, Ermäßigungen, Beitragslauf mit Trockenlauf und Vier-Augen-Freigabe, Forderungen, Storno. Teil 2: Vereinskonto, SEPA-Mandate, Vorankündigung, Lastschrifteinzug, Rücklastschrift, Zahlungen von Hand. Teil 3: „Meine Beiträge“ mit GiroCode, Zahlungsschnittstelle mit Testanbieter. Teil 4: Kontoauszug (CAMT.053) einlesen und zuordnen. Teil 5: Buchhaltung nach Sphären mit Belegen, Barkassen mit Kassensturz, Jahresübersicht. Teil 6: Geldspenden mit Dankesbrief und Zuwendungsbestätigung. Teil 7: Jahresabschluss und Kassenprüfung. Beitrag je besuchtem Termin (UC-311, FA-311, 23.12.2026) |
| I5b – Echte Anbindungen | Mailversand über SMTP ✅ (FA-412); Brevo (FA-409 bis FA-411) zurückgestellt (Klaus, 20.12.2026), SEPA-Datei mit dem Prüfprogramm einer Bank testen; Voraussetzungen für Mollie klären (Gebühren, Vertrag), der Adapter selbst kommt mit I7; Online-Mandat nach Zustimmung der Bank (FA-317). Spätestens vor dem Pilotverein | ⏳ spezifiziert |
| I6 – Versammlungen | Einladung mit Fristen, Tagesordnung, Check-in, Abstimmungen und Wahlen, Protokoll, Satzung und Beschlusssammlung | ✅ Teil 1 (20.12.2026): Regeln aus der Satzung mit Fundstelle, Versammlung als Programmpunkt, Tagesordnung aus Vorlage mit vertagten Punkten und Unterlagen, Anträge der Mitglieder, Rahmenprogramm, Einladung und Nachtrag mit Prüfung der Ladungsfrist per Mail und Brief, Absage. Teil 2 (20.12.2026): Einlass mit QR-Code, Vollmachten, Beschlussfähigkeit, geheime Abstimmung am Handy oder gezählte Stimmen, Wahlen mit Blockwahl und Stichwahl, Annahme und Eintragen der Ämter, eigene Regeln für Gremien. Teil 3 (20.12.2026): Protokoll als PDF mit Berichtigung, Anwesenheitsliste, Beschlusssammlung, Umlaufbeschluss. Teil 4 (20.12.2026): Satzung und Ordnungen in Fassungen mit Vergleich, Entwurf als Unterlage, Inkraftsetzen, Suche „Was gilt?“. **I6 fertig** |
| I7 – Veranstaltungen | Arbeitseinsätze, Checklisten mit Vorlagen (FA-1409 bis FA-1412, FA-1805), Laufevents mit offener Anmeldung und Startnummern (Modul 23), Kasse/Tickets/Saalplan mit Online-Zahlung über Mollie (FA-313, FA-316), Einlass, Vereinsshop mit Fanartikeln, Sammelbestellung und gemeinsamem Warenkorb (Modul 25), Hallenregie mit Musik, Torjingles und Ducking (Modul 26) | ⏳ Teil 1 (20.12.2026): Veranstaltung mit Programmpunkten, benannter Leitung und Absage, Checkliste mit relativen Fristen, Aufgabenkorb je Rolle, allgemeine Aufgaben, Anzeige auf „Heute“. Teil 2 (20.12.2026): Schichten mit Bedarf, Mindestalter und Nachweis, Eintragen für sich und die Kinder, Ersatzsuche, Anfrage an Gruppen, Erinnerung am Vortag, bestätigte Stunden. Teil 3 (20.12.2026): Checklisten-Vorlagen mit Fassungen, Duplizieren ohne Live-Daten mit Prüfhinweisen und Vorschlägen aus dem Vorjahr. Teil 4 (20.12.2026): Pflichtstunden mit Stundenkonto, Befreiungen und Ersatzbetrag. Teil 5 (20.12.2026): Laufevents mit offener Anmeldung, Startgeld per GiroCode, Startnummern, Warteliste, Ergebnissen, Urkunden und Live-Seite mit Suche. Teil 6 (20.12.2026): Saalplan, Kartenverkauf mit Reservierung und Online-Zahlung, Abendkasse, Einlass mit dem Handy auch ohne Netz, Mollie-Adapter nach Doku (nie gegen ein echtes Konto getestet), Einbettung; im Browser durchgespielt, Rest in Modul 15. Nachtrag (20.12.2026): Einladung mit Rückmeldung (UC-1410), Umzug und Abteilungswechsel in der Akte, Jubiläen, Zahlungserinnerung mit Kosten der Rücklastschrift. Hallenregie: Modul 26. Teil 7 (20.12.2026): Vereinsshop mit Größen, Bestand, Sammelbestellung, Lastschrift für Mitglieder, Ausgabe und Verkauf am Stand, Einbettung; Rest in Modul 25. Offen: gemeinsamer Warenkorb, Gutscheine |
| I8 – Ausbau | Hallenregie und Toranimation (Modul 26, FA-913) ✅ Teil 1 (`RegieDienst`, `/turniere/{id}/regie`, Pult `/regie/{code}`), Feldmonitor, Vereinszeichen und tatsächlicher Spielablauf (FA-815, FA-816, FA-915) ✅ (`ZeichenDienst`, `Spielablauf`), Inventar mit Ausleihe, Reservierung, Etiketten und Prüffristen (Modul 16) ✅ (`InventarDienst`, `AusleiheDienst`, `/inventar`), Sponsoren und Fundraising (Modul 24) ✅ (`SponsorDienst`, `SponsoringDienst`, `KampagnenDienst`, `FoerderDienst`, `/sponsoren`, `/spendenaktionen`, `/foerderung`), Auswärtsturniere und Fahrgemeinschaften, Fremdergebnisse (Modul 11) ✅ Teil 1 (`FremdergebnisDienst`, `/ergebnisse`; offen: Challonge mit echtem Konto prüfen, Bericht für die Website, Wertungszahlen UC-1103), Trainervergütung (Modul 19) ✅ (`VerguetungsDienst`, `AbrechnungsDienst`, `/abrechnung`, `/finanzen/verguetung`), Verbände, Ehrungen und Statistik (Modul 17) ✅ (`VerbandsDienst`, `EhrungsDienst`, `StatistikDienst`, `GeburtstagsDienst`, eigene Auswertungen mit `Vereinsauswertung`) | ⏳ |
| I9 – Repertoire | Modul 27 in fünf Schritten: Werke mit Material und Import, Einstudieren und Programmfolge, Musikfolge für die GEMA mit Fristen, Aufführungsrechte, Katalogabfrage der DNB. Vorher: Verbandsvertrag des Vereins klären ⚑ | ✅ 27.12.2026: Kern mit Tabellen, Diensten und Rechten; Oberfläche mit Suche, Ausgabe einzelner Stimmen und Import; Einstudieren, Programmfolge und Programmheft; Gespieltes bestätigen, Meldefristen, Musikfolge als ausgefüllte GEMA-Vorlage oder eigene Liste; Aufführungsrechte mit Warnungen und Abrechnung; Katalogabfrage der DNB. **Alle fünf Schritte ✅**, offen siehe unten |
| I10 – Einladungen mit Antwort-Link | Modul 7, UC-710 bis UC-714: 1. Antwort-Link mit Kalenderdatei und Einladung zu Proben, Wahl zwischen Mitteilung und Mail, Antwort aus der Mitteilung, 2. mögliche Stimmen und Rollen, Bedarf und Besetzungsprüfung, 3. Aufführungen, Erinnerungen und Aushilfen. | ✅ (27.12.2026); vor dem Einsatz: Links mit echten Postfächern testen ⚑ |
| I11 – Spiele, Kader und „antwortet selbst“ | 1. Eltern überlassen Kindern das Antworten (FA-506), 2. Vorabanfrage und fester Termin (FA-725, FA-726), 3. Einladung mit einem Klick zu Auswärtsturnieren, eigenen Turnieren und Ligaspielen (FA-727), 4. Kaderprüfung (FA-728) | ✅ (27.12.2026) |
| I12 – Mehrere Vereine | Eine Software, getrennte Datenbank und Konfiguration je Verein (NFA-02, [Mehrere Vereine](../mehrere-vereine.md)) | ✅ 30.12.2026: Anwendung und Tests; Umstellung mit einem erfundenen Verein hin und zurück durchgespielt; offen: Erprobung auf einem Server und mit einem echten Bestand ⚑ |

## Vor dem ersten Release nachholen

Regel (Klaus, 20.12.2026): In der heißen Entwicklungsphase richtet sich der Prüfaufwand nach der Komplexität. Dienste, Datenmodell,
Postausgang, Rechte und Prüfregeln bekommen sofort Tests; Oberfläche ohne Verflechtung wird nur gebaut und kurz angesehen. Was dabei
ausbleibt, steht hier und wird vor dem ersten Release nachgeholt.

Seit 30.12.2026 nach Art getrennt (Klaus): [A Fehlende Funktionen](#a-fehlende-funktionen) werden jetzt fertig gebaut, [B Tests und Erprobung](#b-tests-und-erprobung),
[C Prüfung durch Steuerfachleute](#c-prüfung-durch-steuerfachleute), [D Prüfung durch Juristen](#d-prüfung-durch-juristen),
[E Prüfung durch andere Fachstellen](#e-prüfung-durch-andere-fachstellen) und [F Migrationen](#f-migrationen) bleiben offen. Neue Einträge gleich in den passenden Teil schreiben.

### A Fehlende Funktionen

Reihenfolge des Baus: Paket 1 bis 8. Fertiges bekommt ✅ mit Datum, der Stand steht im Modul.

**Paket 1 – Geld rund um Veranstaltungen**

- ✅ 30.12.2026 Startgeld für Turniere (FA-819).
- ✅ 30.12.2026 Budget je Veranstaltung in Jahresplan und Finanzcockpit (FA-321).
- ✅ 30.12.2026 Vergleich mit dem Vorjahr: Helfer, Umsatz, Teilnehmende (FA-1406).
- ✅ 30.12.2026 Eigene Auswertungen (FA-1704) um Finanzen (Einnahmen, Ausgaben) und Veranstaltungen (Anzahl, Besucher, verkaufte Karten) erweitern.
- ✅ 30.12.2026 Auszahlungen von Mollie und Kartengerät als Geldtransit zuordnen, Gebühr als Ausgabe (FA-322; sonst zählt Eintritt doppelt, wenn der Kontoauszug ihn als Einnahme bucht).
- ✅ 30.12.2026 Erstattung einer Online-Zahlung in der Oberfläche; Rückbuchungen aus dem Mollie-Konto übernehmen (FA-323), mit Hinweis an die Kasse.
- ✅ 30.12.2026 Turnierleitung zieht eine Mannschaft zurück, auch nach der Auslosung (UC-813, FA-820).

**Paket 2 – Versammlungen und Kassenprüfung**

- ✅ 30.12.2026 Stimmverbot (FA-1210), Leitung wechseln (FA-1209), Listenwahl und Mindestanteile (FA-1211).
- ✅ 30.12.2026 Aufgabe zur Umsetzung eines Beschlusses (UC-1304); Unterschrift auf dem Bildschirm (FA-1205).
- ✅ 30.12.2026 Rücktritt aus gewählten Ämtern mit Vorschlag zur Nachwahl (FA-1212).
- ✅ 30.12.2026 Kassenprüfung: Kassenbuch je Barkasse, Freigaben und Selbstfreigaben (UC-2204), Prüfbericht zum Punkt „Entlastung“ (UC-2206).
- ✅ 30.12.2026 Anschrift des Vereins im Vereinsprofil (FA-234).

**Paket 3 – Beiträge, Kasse und Spenden**

- ✅ 30.12.2026 Beiträge: rückwirkende Änderungen nach der Abrechnung als Differenz (FA-324).
- ✅ 30.12.2026 Beitragsrechner im Online-Antrag (UC-310).
- ✅ 30.12.2026 Barkassen je Abteilung mit eigener Kassenführung, Übergabe mit Gegenzeichnung (FA-308), Beleg beim Buchen fotografieren.
- ✅ 30.12.2026 Verzicht auf Übungsleitervergütung als Aufwandsspende (FA-1908; steuerliche Prüfung siehe C).
- ✅ 30.12.2026 Spenden: Sachspenden (FA-2103), Hinweis auf zurückgegangene Beiträge (FA-2108), alle Bestätigungen eines Jahres auf einmal (FA-2109), Unterschrift als Bild (FA-2104).

**Paket 4 – Training, Räume und Arbeitseinsätze**

- ✅ 30.12.2026 Anwesenheit ohne Netz (FA-729); Nachfrage bei Gästen je Verein einstellbar.
- ✅ 30.12.2026 Abwesenheit: Verlegung aus dem Zeitraum hinaus löst die Absage; Leitung meldet Mitglieder für einen Zeitraum von ihrer Gruppe ab (FA-711).
- ✅ 30.12.2026 Räume: Belegungsplan am Bildschirm im Vereinsheim (UC-706, `/belegung/{code}`); Reservierung für eine Veranstaltung (FA-708).
- ✅ 30.12.2026 Demodaten für Besetzung und Probenplan in Theater und Musik.
- ✅ 30.12.2026 Arbeitseinsätze: Eintragen per Link ohne Anmeldung (UC-1402, `/helfen/{code}`); Dienstplan für eine ganze Spielzeit übernehmen (UC-1405).
- ✅ 30.12.2026 Pflichtstunden: eigene Regeln je Abteilung (⚑ B: Grundlage in der Abteilungsordnung); Hinweis auf offene Stunden beim Austritt (UC-204).
- ✅ 30.12.2026 Checklisten-Vorlage direkt anlegen und bearbeiten (FA-1411).
- ✅ 30.12.2026 Ferien-Vorschau als Tabelle mit Vorauswahl (Baustein in coreperfect).

**Paket 5 – Verkauf und Laufevents**

- ✅ 30.12.2026 Gemeinsamer Warenkorb für Karten und Shop (FA-1507, FA-2502); Gutscheine (FA-1506, FA-2512; ⚑ C und D).
- ✅ 30.12.2026 Irrtümlichen Einlass zurücknehmen, am Gerät und bei der Bestellung.
- ✅ 30.12.2026 Shop: Versand (FA-2506), Staffel- und Kinderpreise, Marge (FA-2501, FA-2514).
- ✅ 30.12.2026 Shop: Teambestellung mit Zuschuss (UC-2505, FA-2511), Vorverkaufsstellen (FA-2513; ⚑ C).
- ✅ 30.12.2026 Laufevents: Sammelanmeldung per Tabelle mit Rechnung (UC-2303), Ummeldung und Übertragung (UC-2305), Ausgabe der Startunterlagen per QR-Scan (UC-2306), Rabattcodes,
  Kontingentstufen und Spendenaufschlag (FA-2302), Vereinszeichen, Unterschrift und Sponsoren auf der Urkunde (FA-2308); ⚑ C.
- ✅ 30.12.2026 Sponsoren: Einblendungen zählen (FA-2404), Logos auf der Website und in Programmheften.

**Paket 6 – Turniere, Fundbüro und Auswärtsfahrten**

- ✅ 30.12.2026 Einzelturnier: Eltern und volljährige Mitglieder willigen in der App selbst ein und widerrufen dort; Überschriften „Name“ statt „Mannschaft“.
- ✅ 30.12.2026 Live-Seite: QR-Code als Monitor-Folie; Bild und Lageplan auf Hinweisfolien.
- ✅ 30.12.2026 Fundbüro: Fotos, auch auf der Folie; Trainingsgruppe benachrichtigen (UC-2002); Verbleib und Wertgrenze je Verein (FA-2004); gefundene Vereinsgegenstände dem Inventar zuordnen (FA-2005).
- ✅ 30.12.2026 Auswärtsturniere: Einwilligung Privat-Pkw (UC-1004), Kilometer (UC-1005), Ergebnisse (FA-1003), Ausschreibung als Anhang.
- ✅ 30.12.2026 Fremdergebnisse: Eingabe von Hand, Bericht für die Website, Wertungszahlen (UC-1103).

**Paket 7 – Kommunikation, Ablage, Repertoire und Oberfläche**

- ✅ 30.12.2026 Umfragen: freie Formulare, auch öffentlich und zum Einbetten (FA-408); Leitung antwortet für Mitglieder ohne Zugang.
- ✅ 30.12.2026 Rundschreiben: Ein Bild bleibt, solange eine Textvorlage es zeigt.
- ✅ 30.12.2026 Ablage: Speicherplatz je Verein anzeigen und begrenzen, Inhalte durchsuchen, Freigabelinks nach außen.
- ✅ 30.12.2026 Repertoire: Vertrag aus der Ablage mit dem Aufführungsrecht verknüpfen; gespielte Titel der Hallenregie als Musikfolge (Meldepflicht siehe E); Programmheft zum Falten.
- ✅ 30.12.2026 Suche in Personenauswahl und Mitgliederliste mit Tippfehlern (FA-205); bei gleichen Namen steht der Jahrgang oder Ort dabei.
- ✅ 30.12.2026 Menübereich „Termine und Ressourcen“; der Verein bestimmt, ob „Training“, „Probe“ oder etwas anderes in Menü, Seiten und Mails steht (FA-235); die Seiten liegen unter `/regeltermin`.
- ✅ 30.12.2026 Bezeichnung der regelmäßigen Termine je Abteilung und Gruppe (Klaus, FA-235): im Organigramm ab einem Datum, sonst geerbt; im Demoverein proben Blasorchester und Theatergruppe.
- ✅ 31.12.2026 Prägung je Abteilung und Gruppe (FA-237): Orchester mit Stimmen und Stücken, Theatergruppe mit Rollen und Szenen, auch im Sportverein.
- ✅ 31.12.2026 Mehrtägige Veranstaltungen mit mehreren Teilveranstaltungen (UC-1414, FA-1420): Vorlage „Tagung oder Festtage“, Programm nach Tagen, Fristen je Teil. Vorführung: „Vereinstage im Stadion“.
- ✅ 31.12.2026 Haushalt ändern (Klaus, FA-236): Partnerin, Partner oder Kind ab einem Tag in die Familie aufnehmen, Auszug und Trennung, zweites Zuhause, Wirkung auf den Familienhöchstbetrag; Demofamilie Reuter.
- ✅ 30.12.2026 Menübereich „Veranstaltungen“ mit Veranstaltungen, Turniere, Auswärts und Ergebnisse (Klaus): Turnier und Auswärtsteilnahme sind Programmpunkte einer Veranstaltung.
- ✅ 30.12.2026 Eine Seite „Ehrungen und Jahrestage“ (`/jahrestage`) mit Reitern für Ehrungen, Jubiläen und Geburtstage (Klaus).
- ✅ 30.12.2026 „Ferien“ stehen im Menübereich „Verwaltung“ (`/verwaltung/ferien`, Klaus); eintragen darf weiter jede Leitung für ihre Gruppen.
- ✅ 30.12.2026 Auswärtsturniere stehen auch in Liste und Kalender unter „Veranstaltungen“, mit Ausrichter und Marke „auswärts“ (Klaus).
- ✅ 30.12.2026 Änderungsprotokoll: Leserecht für Abteilungsleitungen, nur ihre Personen; Suche und Filter in der Datenbank, keine Grenze mehr bei 2.000 Vorgängen (FA-216).
- ✅ Alle Exporte mit Personendaten im Protokoll (FA-225): seit 21.12.2026 fertig, am 30.12.2026 alle Datei-Ausgaben nachgeprüft.
- ✅ 30.12.2026 Zugangslink per Mail statt zum Kopieren (FA-228).

**Paket 8 – Automatiken und Löschfristen** (zuletzt, weil die Mandantenfähigkeit dieselben Hintergrunddienste ändert)

- ✅ 30.12.2026 Erinnern: Umlauf vor Ablauf der Frist, Ablauf von Nachweisen für Ermäßigungen, fehlende Pflichtstunden im Herbst, Auswärtsfahrt am Vortag.
- ✅ 30.12.2026 Löschen nach Ankündigung (Dauer jeweils siehe C und D): SEPA-Mandate, alte Spenderdaten (FA-2107), Namen nach Einzelturnieren, Besetzung Ausgetretener (FA-1803), Gutschriften und
  Befreiungen der Pflichtstunden, alte Zusagen und Nachweise der Arbeitseinsätze, Protokoll der eigenen Auswertungen (`Auswertungslauf`).

**Zurückgestellt oder von außen abhängig, jetzt nicht im Bau**

- Geführte Touren (Klaus, 22.12.2026); Hilfe je Rolle und „Ich komme nicht weiter“ (WK-1304, WK-1305; Klaus, 23.12.2026); Mailversand über Brevo (FA-409 bis FA-411; Klaus, 20.12.2026).
- SEPA-Mandat durch das Mitglied selbst (FA-317): erst nach Zustimmung der Bank.
- TSE und Belegausgabe (FA-1504): erst nach steuerlicher Klärung. Wallet-Karten (UC-1503) ⚑.
- Online-Zahlung auf der Spendenseite: sobald das Mollie-Testkonto da ist. Direkte Anbindung der Zeitnahme (FA-2305) und LADV (FA-2306): brauchen Zugang beim Anbieter.
- Eigene Meldeformate der Musikverbände: sobald ein Beispiel vorliegt.

### B Tests und Erprobung

**Automatische Tests und Messungen**

- Seitentests ohne Befugnis: `/verwaltung/einbettung/aushang` (auch unbekannte Abteilung), Teilhabeprofil, Training und Räume (`/regeltermin`, `/regeltermin/belegung`, `/raeume`),
  Vertretung, Jahresplan und Finanzcockpit.
- Webtests für die Dialoge der Stammdatenpflege (Status, Geburtstag, Austritt zurück, Raum beenden, Umbenennen, Turnierformat): bisher nur gebaut, nicht angeklickt.
  Dialoge „Aushilfe einladen“ und „Bedarf ändern“ nur angesehen. Schnittstelle `/feld/{code}/meldung`, K.o.-Spiele am Feld.
- Nach dem Datenmodell-Umbau (20.12.2026) ohne eigene Seitentests: Fundbüro (Veranstaltungsauswahl), Turnierleitung (Geräteliste), Auswärtsseite, Verlustmeldung mit Veranstaltung.
- Jede Sammelaktion mit Teilerfolg (ein Teil darf nicht). Dialoge (Q-32): alle rund 130 absenden, bisher nur beispielhaft; je Seite wurde nur ein Dialog und eine Aktion ausgeführt.
- Laufzeit mit großen Vereinen (über 1.000 Mitglieder, mehrere Jahre): Alles-Suche (Q-05), eigene Auswertungen (FA-1704), Tabellen (Postausgang lädt in Ausschnitten, die übrigen
  laden alles), Änderungsprotokoll über alle Verweise auf `Vorgang`, Import, Organigramm (über 100 Einheiten), Datenauskunft mit sehr vielen Zeilen.
- Last: Live-Seite mit 10.000 Zuschauern hinter nginx (NFA-17, Verbindungsgrenzen, HTTP/2; bisher 2.000 Meldekanäle auf einem Rechner ohne Datenabruf), Anmeldestart eines Laufs,
  gleichzeitiges Abstimmen mit über 100 Anwesenden, Ausgabe geheimer Stimmen mit mehreren hundert Vermerken, Datensicherung mit vielen Dateien der Ablage.
- Wechsel des Hauptschlüssels und Wiederherstellung aus der Datensicherung einmal durchspielen. Zurücknehmen (FA-226) mit mehr als einem Auszahlungskonto.

**Echte Handys, Fernseher und Papier**

- App und Mitteilungen: Installation und Offline-Seite auf iPhone und Android, Menü (Popover), Empfang und Antippen von Mitteilungen samt Schaltflächen, Firefox und Chrome.
- Feld-Seite und Spielablauf (FA-816): Flugmodus, schlechtes Netz, Anpfiff und Abpfiff. Hinweise ohne Netz: laden, Flugmodus, Plan öffnen, Ablauf der Zeit.
- Kamera und QR: Aushang, feste Adressen (FA-916, auch Kopieren), Etiketten, Fotos von Mängeln (auch bei schlechtem Netz), Belegen und Auslagen; Beleg-PDF öffnen; GiroCode mit mehreren Banking-Apps.
- Einlass (iPhone liest über jsQR, bisher nachgestelltes Kamerabild), Flugmodus, zwei Eingänge zugleich; Ausgabe im Shop; Gäste am Termin; Liste „Abzugeben“; Jahresplan und Finanzcockpit.
- Anwesenheit am Spielfeldrand und mit über 60 Personen; Besetzung und Probenplan mit einem echten Stück und über 40 Personen; Vorlagen mit vielen Vorstellungen.
- Versammlung und geheime Abstimmung im Vereinsheim mit vielen Geräten, älteren Browsern und schwachem WLAN. Live-Seite im schlechten Netz.
- Neue Gestaltung (Q-28), Dialoge, Panels, Häkchen, Rückfragen und Auswahlfeld auf dem iPhone.
- Fernseher: Feldmonitor (FA-915) und Fundsachen-Folie aus 10 m, quer und hochkant, lange Texte; Adresse am Fernsehbrowser eintippen; Spieluhr bei falsch gehender Handyuhr.
- Papier: Programmheft zum Falten auf einem Duplexdrucker; Aushang aus Chrome, Edge, Firefox und Safari; Einladungsbrief im Fensterumschlag; Wochenplan der Räume.

**Vorleseprogramm, Tastatur und Vergrößerung**

- Neue Gestaltung (auch 400 %), alle Dialoge, Rückfragen und Auswahlfelder, Kalender, Tabellen, Diagramme und ihre Tooltips, Alles-Suche, Organigramm, Rundschreiben-Editor.
- Aushang, Liste „Abzugeben“, Nachrichten, Antwortseite der Einladungen, Feld-Seite mit Rückfrage vor dem Beenden, Teilhabeprofil, Training und Proben, Vertretung, Besetzung, Gäste,
  Live-Seite, Belegungsplan, Versammlungen mit Filter und Tagesordnung, Jahresplan, Beitrag je Termin, Umfragen, Abwesenheit; Urkunde (PDF/UA).

**Echte Gegenstellen und Dateien**

- Mail mit echtem Mailserver: Eingangsbestätigung, Links in Nachrichten und Vertretungen; Einladungen (FA-712 bis FA-724) in Outlook/Microsoft 365, Gmail, GMX, Web.de, T-Online und iCloud
  samt deren Link-Prüfern; gestaltete Rundschreiben in Outlook, Gmail und Apple Mail. Kalenderdatei auf iPhone und Android.
- Kalender-Abo in Apple Kalender, Google Kalender und Outlook.
- Bank: SEPA-Datei gegen XML-Schema und Prüfprogramm einer Bank, Überweisungsdatei mit der Hausbank, CAMT-Dateien mehrerer Banken. Mollie mit Testkonto (Karten, Shop, Erstattung).
  Dabei klären: Kommt PayPal-Geld getrennt auf dem PayPal-Konto an, und wie lange sind Rückbuchungen je Zahlart möglich (heute 180 Tage Nachschau, FA-323)?
- Dateien: Bestandsmeldung beim Landessportbund, Exporte von Webling, SPG-Verein und ComMusic, Ergebnisdatei einer Zeitnahme, Ferien der KMK für andere Länder (geprüft: Nordrhein-Westfalen 2026/2027),
  ausgefüllte GEMA-Vorlage im Portal, auch ohne Spieldauer und Anzahl (FA-2709). Challonge mit echtem Konto.
- Server: Bereitstellung (`deploy/server`) und Ersteinrichtung einer leeren Datenbank hinter `PathBase` auf einem echten Server. Umleitung und Antwortadresse der Mails gesetzt lassen, bis der
  Echtbetrieb freigegeben ist. Einbettung der Spendenseite in eine echte Vereinswebsite.
- Mitgelieferte Checklisten mit den Zielvereinen durchgehen; Übersetzungen der Auswertungen in coreperfect gegenlesen.
- Präsentation „Vereinswoche“ neu aufnehmen (alte Klapp-Formulare, Menü mit „Versammlungen“, umgestellte Ansichten).

### C Prüfung durch Steuerfachleute

Alles ⚑.

- Buchhaltung: Kategorien und Jahresübersicht (Durchlaufende Posten, Kleinunternehmer, Umsatzsteuer, Freigrenzen); Aufbewahrung und Verfahrensdokumentation nach GoBD; TSE und Belegpflicht.
- Spenden: Wortlaut der Zuwendungsbestätigung mit dem amtlichen Muster, Aufbewahrung des Doppels, Löschen alter Spenderdaten zehn Jahre ab Jahresende (FA-2107), der Name im Kontoauszug bleibt; Arbeitseinsätze und Gutschriften drei Jahre ab Jahresende; Sachspenden: Muster, Wertermittlung, keine Buchung; eingesetzte Unterschrift und Anzeige beim Finanzamt (R 10b.1 EStR); Beitragsrückzahlung nach der Bestätigung (FA-2108).
- Verzicht auf Auslagen oder Vergütung als Aufwandsspende: Frist ab Kauf bzw. ab Ende des Abrechnungsmonats, Anrechnung auf den Freibetrag im Jahr des Verzichts, Angabe „Verzicht auf Erstattung von Aufwendungen“ auch bei Vergütung, Buchung beider Seiten, wirtschaftlicher Bereich, Ausgaben mit Förderung.
- Steuerlicher Bereich von Startgeldern (Läufe und Turniere), Ersatzbetrag der Pflichtstunden (gebucht im ideellen Bereich, nicht in Zuwendungsbestätigungen), Beitrag je Termin.
- Gebühren von Zahlungsanbieter und Kartengerät: steuerlicher Bereich; Zahlung vor und Auszahlung nach dem Jahreswechsel (heute zählt der Tag der Zahlung, FA-322).
- Gutscheine: Einnahme beim Verkauf statt beim Einlösen, Einzweck- oder Mehrzweckgutschein, Sphäre bei gemischter Verwendung (Karten und Ware), verschenkte Gutscheine.
- Vorverkaufsstellen: Verkauf im Namen des Vereins, Zeitpunkt der Einnahme (heute bei der Abrechnung), Provision; Zuschuss zur Vereinskleidung (heute weniger Einnahme statt Ausgabe).
- Kilometererstattung für Fahrten zu Turnieren (UC-1005): Satz, Nachweis ohne Beleg, Eltern ohne Amt als Empfänger, Verzicht als Aufwandsspende.
- Umsatzsteuer im Shop, Rechnungstext und Umsatzsteuer der Sponsoren.
- Läufe: Umsatzsteuer und Text der Rechnung über Startgelder, freiwilliger Aufschlag als Spende (gebucht im ideellen Bereich, heute ohne Zuwendungsbestätigung), Erstattung nach dem Ummelden.

### D Prüfung durch Juristen

Alles ⚑.

- Satzungen der Zielvereine: Frist, Quorum, Stimmrecht, Wahlvorschläge, Quoten und Listenwahl nach Statut (Rundung, Höchstzahlen), Stimmverbot (FA-1210: wer betroffen ist, Vollmachten, Beschlussfähigkeit), Unterschrift auf dem Bildschirm unter Protokollen (FA-1205), Rücktritt und Nachwahl (FA-1212), Anfechtungsfristen gegen die Aufbewahrung der Stimmzettel; Beitragsordnungen, darunter wie weit rückwirkend nachberechnet werden darf (FA-324, heute bis zum Beginn des Vorjahres).
- Datenschutz: Brieftext der Auskunft, zehn Jahre nach § 147 AO, Zurückhalten von Sperren (Art. 15 Abs. 4), Einschränken (FA-222), Löschfrist der Anträge (FA-223), Rundschreiben (730 Tage),
  Mandate (Bankdaten 425 Tage nach Ende oder letztem Einzug), Namen nach dem Einzelturnier (365), Besetzung nach Ende oder Austritt (365), Arbeitseinsätze und Befreiungen
  (drei Jahre ab Jahresende), Protokoll der Auswertungen (365), Betreff und Text der Erinnerung an Nachweise für Ermäßigungen, Ablage der Hinweise auf dem Gerät; Dateien mit Personendaten über Links nach außen (FA-1806).
- Verkauf: Widerrufsbelehrung, Bestellbestätigung und Rückgabefrist im Shop, auch bei Versand; Verjährung und Befristung von Gutscheinen (heute drei Jahre bis zum Jahresende); Haftungstext, Altersklassen und Rundung der Zeiten bei Läufen.
- Auswärtsfahrten: Wortlaut der Einwilligungen in Mitfahrt und Übernachtung, ob ein Elternteil genügt, Haftung und Versicherung bei Fahrten im Privat-Pkw (UC-1004).
- Fundbüro: Wertgrenze 10 € für die Abgabe an das städtische Fundbüro (§ 965 BGB, FA-2004), Spenden oder Entsorgen nach 90 Tagen, Fotos auf dem Monitor.
- Leihvertrag (Modul 16), Mustervereinbarung (Modul 19), Feiertage je Land gegen die Feiertagsgesetze (Liste im README von coreperfect).

### E Prüfung durch andere Fachstellen

Alles ⚑.

- GEMA: Vorgaben der Meldefristen (FA-2710), Meldepflicht für Titel der Hallenregie (FA-2607).
- Verbände: Codes und Fristen je Verband (Modul 17). Lohnbüro: Minijobliste.
- Übliche Prüffristen für Geräte (Modul 16), Auffrischungsfristen der Nachweise für Helfende.
- Geheime Abstimmung: Verfahren von einer fachkundigen Stelle prüfen lassen, bevor es für wichtige Wahlen dient.

### F Migrationen

- **Zwingend vor dem ersten produktiven Einsatz** (WK-502; Klaus, 22.12.2026 und 30.12.2026: bis dahin zurückgestellt, solange nur mit der Demodatenbank gearbeitet wird und vieles im Fluss ist):
  Jede Änderung am Datenmodell verlangt auf dem Server heute einen Neuaufbau (`-DbNeu`). Vor echten Daten braucht es Migrationsskripte (Muster SchulPerfekt).

### Erledigt: Stammdatenpflege und Ersteinrichtung

Regel (Klaus, 21.12.2026): Stammdaten nie löschen, sondern Gültigkeit beenden; Arbeitsdaten beenden. Fehleingaben ohne Bezüge werden mit Grund zurückgenommen.

1. ✅ Zugänge anlegen und sperren, Einrichtung einer leeren Datenbank, Vereinsname ändern (FA-228, 22.12.2026).
2. ✅ Eltern-Kind-Beziehungen, Sorgerecht, abweichende Befugnisse, Kontaktsperren, Begleitpersonen und Notfallkontakte; der angenommene Online-Antrag verknüpft die Eltern (FA-229, 22.12.2026).
3. ✅ Mitgliederimport mit Vorschau (UC-210, FA-219, 21.12.2026).
4. ✅ Übrige Ämter ohne Wahl vergeben und beenden, Gremien anlegen (FA-230, 22.12.2026).
5. ✅ Kleineres (22.12.2026): Geburtsdatum und Geschlecht korrigieren, Mitgliedsstatus ändern, Austritt zurücknehmen (FA-231), Räume beenden (FA-710), fremde Vereine und Firmen ansehen und
   umbenennen (FA-232), Turnier nach dem Anlegen ändern (FA-818), Kategorien, Barkassen und Vergütungsstufen umbenennen, Vergütungsstufen beenden (FA-318, FA-1907),
   Zusammenführen fremder Vereine (FA-232) und doppelter Personen (FA-233).
