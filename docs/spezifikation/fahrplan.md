# VereinPerfekt – Fahrplan

Stand: 19.12.2026 · Entwurf 1. Phasen siehe [Phasenplan](anforderungen/09-phasenplan-und-pilot.md).

| Iteration | Inhalt | Stand |
| --- | --- | --- |
| I0 – Start | Repository, Spezifikation (22 Module), webkern als Submodul, Turnierkern mit Tests, Vorführung Live-Erfassung und Monitor im Speicher | ✅ 19.12.2026 |
| I1 – Fundament | Application/Infrastructure/Adapters.Mocks, PostgreSQL mit Datenregeln aus VhsPerfekt, Anmeldung (`Webkern.Sicherheit`), Rollen je Bereich, Mitglieder bitemporal, Vereinsprofil, Demodaten der erfundenen Vereine, Postausgang und Protokoll | ✅ 19.12.2026 – Teil 1: PostgreSQL mit Ausschlussbedingungen, Personen und Familienmodell bitemporal, Mitgliederliste zum Stichtag, Aufnahme, Akte mit allen Rollen und Datenhistorie, Namensänderung/Korrektur, Austritt, Demodaten SC26 Greven. Teil 2: Anmeldung mit `Webkern.Sicherheit` (Zugänge, Brücke, Sicherheitsprotokoll), Vereinsprofil (Grundart mit Begriffen, Altersgrenzen ab Datum), Postausgang mit Versand im Hintergrund und Mock-Zustellung (Begrüßungsmail bei Aufnahme). Weiter in I2/I3: Online-Antrag, Familienkonten in der App, Mandantentrennung mehrerer Vereine |
| I2 – Turniere echt | Turniere in der Datenbank, Online-Anmeldung inkl. Kadermeldung von Gastvereinen, Feld-Einmal-Links, Endrunde, Monitor mit Kopplungscode und Folienplan, Hinweisfolien, Fundbüro (Modul 20), Einbettungsbaustein mit Mitgliedsantrag (FA-211: Web-Komponente und zuerst TYPO3-Extension, danach WordPress und iframe) | ⏳ |
| I3 – Mitglieder-App | PWA, Startseite „Heute“, Zu-/Absage, Kalender-Abo, Web Push, Eltern und Familienkonten, Teilhabeprofil (Modul 6) | ⏳ |
| I4 – Training und Proben | Räume und Plätze, Regeltermine, Anwesenheit, Besetzung | ⏳ |
| I5 – Finanzen | Beiträge, SEPA, CAMT, Buchhaltung nach Sphären, Spenden mit Zuwendungsbestätigung und Dankesbrief (21), Kassenprüfung (22) | ⏳ |
| I6 – Versammlungen | Einladung mit Fristen, Tagesordnung, Check-in, Abstimmungen und Wahlen, Protokoll, Satzung und Beschlusssammlung | ⏳ |
| I7 – Veranstaltungen | Arbeitseinsätze, Laufevents mit offener Anmeldung und Startnummern (Modul 23), Kasse/Tickets/Saalplan mit PayPal, Einlass, Vereinsshop mit Fanartikeln, Sammelbestellung und gemeinsamem Warenkorb (Modul 25), Hallenregie mit Musik, Torjingles und Ducking (Modul 26) | ⏳ |
| I8 – Ausbau | Inventar, Sponsoren und Fundraising (Modul 24), Auswärtsturniere und Fahrgemeinschaften, Fremdergebnisse, Trainervergütung (19), Verbände und Ehrungen | ⏳ |
