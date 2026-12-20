# VereinPerfekt – Hinweise für Claude Code

Open-Source-Vereinsverwaltung für Sport-, Musik- und Theatervereine und Ortsverbände; Teil der xPerfekt-Familie (VhsPerfekt,
SchulPerfekt, FraktionPerfekt, gemeinsame Bausteine in webkern). Ansprechpartner: Klaus. Zielvereine: Reckenfelder Freilichtbühne,
Musikverein Höpfingen, SC09 Greven, CDU Greven; Demodaten zeigen **erfundene** Vereine (SC26 Greven, Musikverein Auental …).

- **Spezifikation in `docs/spezifikation/` ist führend.** Fachliche Änderungen im selben Commit dort nachziehen; UC-/FA-/NFA-/Q-Nummern
  nie neu vergeben (Schema `UC-mnn`/`FA-mnn`, m = Modulnummer). Neue UC/FA in die Moduldatei `anforderungen/module/NN-….md`,
  NFA in `08-nichtfunktionale-anforderungen.md`, Entscheidungen in `10-entscheidungen-und-offene-fragen.md`.
- **Inklusion ist Querschnitt** (Klaus, 19.12.2026): Modul 6 und Regeln Q-21 ff. bei jeder neuen Funktion mitdenken
  (Begleitperson, Barrierefreiheit von Orten, WCAG 2.2 AA, keine öffentlichen Ranglisten, diskrete Ermäßigungen).
- Oberfläche, Fachcode und Dokumentation auf Deutsch (`Mitglied`, `EintragenAsync`, `Freigabe`). Seiten, die wie ein Typ heißen
  würden, enden auf `…Seite`.
- Rechtliches nur als konfigurierbare Regel (Vereinsprofil, Satzung); Unverifiziertes mit „⚑ prüfen“.
- Bedien- und Datenregeln von VhsPerfekt übernehmen: bitemporale Stammdaten, normalisiert ohne Kopien und JSON-Spalten, Automatik mit
  Protokoll, gesperrte Aktionen erklären (`BegruendeterButton`), Folgeschritte anbieten (`NaechsteSchritte`), Rechte im Dienst prüfen.
- **Datenbankmodell sauber halten** (Klaus, 20.12.2026): **nach jedem Fahrplan-Punkt** prüfen, ob es noch den SQL-Normalformen genügt,
  ob Redundanzen oder doppelte Konzepte entstanden sind und ob sich Tabellen sinnvoll zusammenfassen oder abstrahieren lassen; Befunde
  Klaus vorlegen. Regeln in `docs/spezifikation/architektur.md` („Datenmodell und Zeitlichkeit“): Zeitpunkt, handelnde Person und Grund
  nur im `Vorgang`; jede Tabelle Bitemporal, Stammsatz, Ereignis (`Ereignissatz`) oder Arbeitsdaten (`Arbeitsdatensatz`, Änderung nur mit
  Vorgang über `db.NeuerVorgang`); Ende immer als `BeendetDurchId`.
- KI schlägt nur vor; Tabellen, Losentscheide und Prüfregeln rechnet deterministischer Code.
- **Direkt auf `main` arbeiten**, keine Feature-Branches, keine Pull Requests (wie SchulPerfekt). **Klaus pusht immer selbst**
  (20.12.2026): nie pushen und nicht danach fragen, nur lokal committen und am Ende die noch nicht gepushten Commits nennen. Commit-Trailer: `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- **Dieses Repository ist öffentlich:** keine Servernamen, Adressen, Zugangsdaten, echten Personendaten; Beispiele mit `verein.example.org`.
- **Prüfaufwand nach Komplexität** (Klaus, 20.12.2026, heiße Entwicklungsphase): Dienste, Datenmodell, Postausgang, Rechte und Prüfregeln mit
  Tests; Oberfläche ohne Verflechtung nur bauen und kurz ansehen, nicht bei jeder Änderung die ganze Suite. Ausgelassenes in `fahrplan.md`
  unter „Vor dem ersten Release nachholen“ notieren.
- **Screenshots** aus Tests und Browserprüfungen in `docs/screenshots` ablegen (Klaus, 20.12.2026): sprechende Namen (`kassenpruefung-pruefen-handy.png`), nur
  erfundene Demodaten, keine echten Personen, Adressen oder Servernamen.
- Neue Pakete nur nach Rückfrage (erlaubte Liste in `Directory.Packages.props`).

## Befehle

```bash
git submodule update --init                      # extern/webkern
dotnet build VereinPerfekt.slnx                  # Warnungen sind Fehler
dotnet test --solution VereinPerfekt.slnx          # Application-Tests brauchen PostgreSQL (VEREINPERFEKT_TEST_DB)
dotnet run --project src/VereinPerfekt.Web --launch-profile http   # http://localhost:5310
```

Neue Ansicht = Befehl mit fester Nummer in `src/VereinPerfekt.Web/VereinPerfektBefehle.cs` (vergebene Nummern nie ändern) oder
`Ausnehmen(...)`. Browserprüfung per Headless-Chrome, mobil mit 390 px.

## Stand (20.12.2026)

I0 fertig (Spezifikation mit 26 Modulen, Turnierkern, Vorführung im Speicher, inzwischen ersetzt). I1 Teil 1: PostgreSQL mit
Ausschlussbedingungen, Personen/Familie/Verein bitemporal, `MitgliederDienst`, `/mitglieder`, `/mitglieder/aufnehmen`, `/personen/{id}`,
Demodaten SC26 Greven. Anmeldung mit `Webkern.Sicherheit` (Brücke `Web/Sicherheit/VereinPerfektBruecke.cs`; in der Entwicklung
Klick-Anmeldung, z. B. `jonas.brinkmann` = Geschäftsführung, `lena.kemper` = Trainerin, `anna.brinkmann` = Elternteil, `ute.hoffmann` = Vorstand). Vereinsprofil (`/verwaltung/vereinsprofil`), Postausgang mit
Mock-Zustellung (`/postausgang`). I1 fertig. I2 Teil 1: Turniere in der Datenbank
(`TurnierDienst`, `/turniere`, `/turniere/{id}` Leitung, `/turniere/{id}/live` und `/monitor` öffentlich; Teil 2: Feld-Links `/feld/{code}` und Monitor-Kopplung `/anzeige/{code}`; Teil 3: Feldauswahl `?felder=`, Zwischenstände, Korrektur nur Turnierleitung; Teil 4: Losentscheid, Kriterienreihenfolge je Turnier; Teil 5: Hinweisfolien und Folienplan (`MonitorDienst`); Teil 6: Online-Meldung mit Kader (`MeldeDienst`, `/meldung/{code}`, Demo-Link `/meldung/SVAUENTAL-DEMO`); Teil 7: Fundbüro (`FundbueroDienst`, `/fundbuero`, öffentlich `/fundbuero/verlust`, Automatik `TaeglichesAufraeumen`); Teil 8: Auswärtsturniere (`AuswaertsDienst`, `/auswaerts`, Mitfahrbörse, Kaderexport; `kerstin.overbeck` = Mutter ohne Mitgliedschaft), Kaderangaben und Kaderfrist je Turnier; Demodaten „Hallencup
E-Jugend“ am Starttag, Vereinsmeisterschaft Tischtennis in Planung, Fundsachen und Verlustmeldungen, Einladung „Auental-Cup“); Teil 9: Online-Mitgliedsantrag und Einbettung (`AntragDienst`, `/mitglieder/antraege`, `/verwaltung/einbettung`, öffentlich `/antrag`, `/einbetten/mitgliedsantrag`, API `/api/v1/oeffentlich`, Web-Komponente `wwwroot/einbetten/verein.js`, TYPO3-Extension unter `einbettung/typo3/vereinperfekt`, WordPress-Plugin unter `einbettung/wordpress/vereinperfekt`; Webschutz aus webkern ist aktiv, keine Inline-Skripte oder `<style>`-Elemente); Teil 11: QR-Code und Aushang (`/verwaltung/einbettung/aushang`), Eingangsbestätigung über den Postausgang (Empfänger Person oder Mitgliedsantrag); Teil 12: Löschfrist der Kaderdaten, Fundsachen-Folie, Abgabe von Fundsachen nach Frist. I3 Teil 1: Startseite „Heute“ (`HeuteDienst`), Kalender-Abo (`KalenderaboDienst`, `/kalender`), installierbare App (`wwwroot/manifest.webmanifest`, `sw.js`, `offline.html`), Aufbewahrungsfristen im Vereinsprofil (`Aufbewahrungsfristen`). I3 Teil 2: Mitteilungen aufs Handy (`PushaboDienst`, `Postausgang.PushEinstellenAsync`, `/mitteilungen`, echter Versand nur mit `Push:Art=WebPush` und `Push:Kontakt`). Datenmodell-Umbau (20.12.2026): `Veranstaltung` mit Programmpunkten (`Turnier`, `Auswaertsteilnahme`), `Zugangslink`, `Organisation`, `Kadereintrag`, `Losprotokoll` mit Zweck, `Aufbewahrungsfrist`; 159 Tests. I3 Teil 3: Nachrichten an die Gruppe samt Eltern (`NachrichtenDienst`, `/nachrichten`, `Familienrechte`). I3 Teil 4: Teilhabeprofil (`TeilhabeDienst`, `/teilhabe`, `IFeldschutz`; `derya.yilmaz` = Mutter, `nina.rolfes` = Übungsleiterin Inklusionsteam, `petra.lohmann` = Inklusionsbeauftragte). I3 Teil 5: Notfallkontakte, `Notfallplan`, Hinweise ohne Netz (`TeilhabeDateien`, `wwwroot/hinweise-offline.*`). I3 Teil 6: Ergebniseingabe am Feld ohne Netz (`wwwroot/feld.js`, `Feldschnittstelle`, `Meldungsart`). I4 Teil 1: Training und Räume (`TrainingDienst`, `RaumDienst`, berechneter `Terminplan`, `/training`, `/training/belegung`, `/training/raeume`). I4 Teil 2: Ferienimport und Feiertage (`FerienDienst`, `/training/ferien`, Baustein `Webkern.Kalender`), Abmelden/Zusagen und Anwesenheit (`AnwesenheitDienst`, `Terminteilnahme.razor`, `/training/gruppe/{id}`, `Rueckmeldung` auch für Auswärtsturniere). I4 Teil 3: Vertretung (`VertretungDienst`, `Terminvertretung.razor`). I4 Teil 4: Besetzung und Probenplan (`BesetzungDienst`, `Probenplan`, `/training/besetzung/{id}`, `Terminprobe.razor`). Freigabe des Teilhabeprofils „auch für Vertretungen“ (`Teilhabefreigabe.AuchVertretung`, `Vertretungen.HeuteAsync`). I4 Teil 5: Gäste und Probetraining (`GastDienst`, `Termingaeste.razor`), Termine über Mitternacht (`Terminvorkommen.EndetAm`). I4b: Live-Seite `/live/{code}` (`LiveVerteiler`, `Livezuschnitt`, `Liveschnittstelle`; Quelle in `web/`, nach Änderungen dort `npm run build` und das Ergebnis mit einchecken). I5 Teil 1: Beiträge (`BeitragsDienst`, `Beitragsrechner`, `/finanzen`; `bernd.albers` = Kasse, `ute.hoffmann` gibt frei). I5 Teil 2: Vereinskonto, Mandate, Einzug pain.008, Zahlungen (`ZahlungsDienst`, `SepaDatei`, `/finanzen/einzug`, `/finanzen/offen`). I5 Teil 3: „Meine Beiträge“ mit GiroCode (`/beitraege`), Online-Zahlung (`IZahlungsanbieter`, `OnlinezahlungsDienst`, `MockZahlungsanbieter` nur in der Entwicklung). Ermäßigungen gelten je Grund für gewählte Beitragsteile (`Ermaessigungsteil`). I5 Teil 4: Kontoauszug (`KontoauszugDienst`, `CamtDatei`, `Zuordnungsvorschlaege`, `/finanzen/auszug`). I5 Teil 5: Buchhaltung nach Sphären und Barkassen (`BuchhaltungsDienst`, `Kassenbuch`, `/finanzen/buchungen`, `/finanzen/kasse`, `/finanzen/jahr`, `/finanzen/kategorien`). I5 Teil 6: Spenden (`SpendenDienst`, `/finanzen/spenden`, `/finanzen/spenden/angaben`), PDF (`IPdfErzeuger`). I5 Teil 7: Jahresabschluss und Kassenprüfung (`PruefungsDienst`, `Jahresschluss`, `/finanzen/pruefung`; `guenter.bussmann` = Kassenprüfung). Mailversand über SMTP mit Testmodus (`MailZustellung`, `Mail:Umleitung`, `Mail:AntwortAn`; echte Adressen nur in user-secrets oder `.env`). I6 Teil 1: Versammlungen vorbereiten und einladen (`VersammlungsDienst`, `Versammlungsrechte`, `Satzungsregeln`, `/versammlungen`, `/verwaltung/satzungsregeln`). I6 Teil 2: Versammlung durchführen (`SitzungsDienst`, `Abstimmungsregeln`, `/versammlungen/{id}/sitzung`). I6 Teil 3: Protokoll, Beschlüsse, Umlauf (`ProtokollDienst`, `BeschlussDienst`, `/beschluesse`). I6 Teil 4: Satzung und Ordnungen (`OrdnungsDienst`, `Ordnungstext`, `/ordnungen`). I6 fertig; Gremienbeschlüsse lesen alle Mitglieder, außer vertraulich (`Vertraulichkeit`). I7 Teil 1: Veranstaltungen und Aufgaben (`VeranstaltungsDienst`, `AufgabenDienst`, `/veranstaltungen`, `/aufgaben`). I7 Teil 2: Arbeitseinsätze (`SchichtDienst`, `Schichtplananzeige.razor`, Automatik `Schichterinnerung`). I7 Teil 3: Vorlagen und Duplizieren (`VorlagenDienst`, `DuplizierDienst`, `/veranstaltungen/vorlagen`; neue Tabellen an Veranstaltungen in `DatenmodellTests` als Struktur oder Live-Daten einordnen). Weiter laut `docs/spezifikation/fahrplan.md`.
