# Erkenntnisse aus bestehenden Systemen („von den Besten lernen“)

Recherche Stand 19.12.2026. Marktübersichten: [OMR Reviews Vereinssoftware](https://omr.com/de/reviews/category/vereinssoftware),
[trusted.de Vereinsverwaltung](https://trusted.de/vereinsverwaltung), [heise Vergleich](https://www.heise.de/download/specials/Vereinsmanagement-Software-im-Vergleich-9308467),
[Dr. Web Vergleich 2026](https://www.drweb.de/vereinssoftware-vergleich/). Funktionsangaben aus öffentlichen Produktseiten; ⚑ prüfen vor
Übernahme konkreter Details.

## Vereinsverwaltung

| System | Stärke, die wir übernehmen | Schwäche, die wir vermeiden |
| --- | --- | --- |
| easyVerein | Alles in einer Web-App, Mitglieder-App, Online-Mitgliedsantrag mit SEPA-Mandat, Buchhaltung mit Sphären, Spendenquittungen | Funktionsfülle ohne Führung: viele Menüs, wenig „was ist als Nächstes zu tun“ |
| Campai | Moderne Oberfläche, Bankanbindung mit Zuordnungsvorschlägen, Beitragsläufe in wenigen Klicks | Fokus Verwaltung, wenig für Trainings- und Probenalltag |
| ClubDesk | Website, Mitglieder, Termine und Finanzen in einem; einfache Rechte je Gruppe | Turniere, Kasse und Inklusion fehlen |
| Webling | Klare Listenansicht mit wählbaren Feldern, gespeicherte Suchen, Gruppenbaum, Organigramm, eigene Datenfelder, Präsenzlisten, globale Suche über Mitglieder und Rechnungen, Export/Drucken/Versenden direkt aus der Liste | Turniere, Inklusion, Familienbefugnisse und Fahrgemeinschaften fehlen; Datenfelder ohne Zeitbezug |
| SPG-Verein, WISO MeinVerein, S-Verein | Bewährte Buchhaltung, Verbandsmeldungen (LSB-Bestandserhebung), Ehrungen | Desktop-Herkunft, Mitglieder-Selbstbedienung schwach |
| Spond, Vereinsplaner, TeamSnap | Handy zuerst: Zu-/Absage mit einem Tipp, Anwesenheit, Gruppenchat, Fahrgemeinschaften, Eltern verwalten Kinder | Keine Satzung, Versammlungen, Buchhaltung; Daten oft außerhalb der EU |

**Übernommen:** Online-Mitgliedsantrag mit SEPA-Mandat und Elternunterschrift; Bankabgleich mit Vorschlägen (Mensch bestätigt);
Ein-Tipp-Zu-/Absage; Eltern-Konto für mehrere Kinder; Selbstbedienung für eigene Daten; Verbandsmeldungen als Export.

## Turniere und Ligen

| System | Stärke | Übernommen als |
| --- | --- | --- |
| [Tournify](https://tournifyapp.com/de) | Flexible Formate (Gruppen + K.o., Platzierungsspiele), Live-Ergebnisse per Link, TV-Modus mit Sponsoren | Turnierformate als Bausteinkette, Monitor mit Hinweisfolien (Modul 8, 9) |
| Challonge | Brackets (einfach/doppelt K.o., Schweizer System), offene API | Turnierbaum-Darstellung, Export und Import über API |
| TurnierBuilder, Turnierplan-Programme | Spielplan mit Feldern und Zeiten, Schiedsrichtereinteilung | Zeitplanung mit Feldern und Pausen |
| Swiss-Manager / Swiss-Chess | Schweizer System nach FIDE-Regeln, Feinwertungen (Buchholz, Sonneborn-Berger) | Schweizer System als Format mit konfigurierbaren Feinwertungen |
| nuLiga / click-TT, fussball.de | Verbandsergebnisse, Tabellen, Spielberichte | Fremdergebnisse importieren (Modul 11), nie doppelt erfassen |

## Tickets und Platzreservierung

| System | Stärke | Übernommen als |
| --- | --- | --- |
| [pretix](https://github.com/pretix/pretix) (Open Source) | Sitzplan-Editor, Kontingente, Einlass-App mit QR, viele Zahlungsanbieter inkl. PayPal | Saalplan als Daten, Kontingente, Einlass per QR (Modul 15) |
| YesTicket u. a. für Amateurtheater | Einfache Reservierung ohne Konto, Abholung an der Abendkasse | Reservierung ohne Konto, Zahlung an der Abendkasse möglich |
| Eventim (Gegenbeispiel) | – | Keine Gebühren für Besucher, keine Datenweitergabe |

## Helferplanung und Arbeitseinsätze

| Muster | Übernommen als |
| --- | --- |
| Schichtpläne zum Eintragen (Helferplaner-Tools, geteilte Tabellen) | Schichten mit Bedarf, Selbsteintrag per Link, Erinnerungen, Tausch |
| Pflichtarbeitsstunden mit Ersatzzahlung (v. a. Sportvereine, Freilichtbühnen) | Stundenkonto je Mitglied/Familie mit Abrechnung über den Beitragslauf |

## Inklusion

| Vorbild | Übernommen als |
| --- | --- |
| Special Olympics Deutschland (Unified Sports, Leistungsklassen/Divisioning) | Leistungsgruppen bei Turnieren, damit alle faire Spiele haben (FA-805) |
| Inklusionsprojekte der Landessportbünde, Aktion Mensch Förderung ⚑ prüfen | Förderanträge und Nachweise (Teilnehmerlisten) aus Anwesenheitsdaten |
| Leichte Sprache, Piktogramme (METACOM o. ä. ⚑ Lizenz prüfen) | Termin- und Ablaufpläne in Leichter Sprache und mit Bildern (FA-607) |
