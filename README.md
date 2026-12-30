# VereinPerfekt

Vereinsverwaltung für Sport-, Musik- und Theatervereine und Ortsverbände: Mitglieder, Beiträge und Finanzen, Spenden mit
Zuwendungsbestätigung und Dankesbrief, Kassenprüfung, Trainings- und Probentermine mit Räumen und Plätzen, **Turniere mit Live-Ergebnissen
und Monitor**, Auswärtsturniere mit Fahrgemeinschaften, Versammlungen mit Abstimmungen und Protokoll, Satzung und Beschlüsse,
Arbeitseinsätze, Kasse mit Platzreservierung und Online-Zahlung, Inventar, Fundbüro, Trainervergütung – und eine Mitglieder-App (PWA)
mit Elternfunktionen. **Inklusion ist von Anfang an dabei:** Teilhabeprofil, Begleitpersonen, barrierefreie Orte, Leichte Sprache.

Teil der xPerfekt-Familie (VhsPerfekt, SchulPerfekt, FraktionPerfekt); gemeinsame Bausteine aus
[coreperfect](https://github.com/klaus-liebler/coreperfect).

| | |
| --- | --- |
| ![Live-Erfassung](docs/screenshots/turnier-live-erfassung.png) | ![Monitor](docs/screenshots/turnier-monitor.png) |
| Live-Erfassung: Ergebnis eintragen, Tabellen und Halbfinale rechnen sich sofort | Monitor für Fernseher und Beamer |
| ![Mitglieder](docs/screenshots/mitglieder.png) | ![Personenakte](docs/screenshots/personenakte.png) |
| Mitgliederliste zum Stichtag mit Abteilungen und Funktionen | Akte: alle Rollen, Familie, Datenhistorie (bitemporal) |

**Präsentation:** [Eine turbulente Woche beim SC26 Greven](docs/praesentation/vereinswoche/vereinswoche.pdf) zeigt die Anwendung von Samstag bis Freitag im
Vereinsalltag, mit echten Bildschirmfotos und erfundenen Daten ([Drehbuch](docs/praesentation/vereinswoche/drehbuch.md)).

## Spezifikation

Führend ist [docs/spezifikation](docs/spezifikation/README.md): [Anforderungen mit 27 Modulen](docs/spezifikation/anforderungen/README.md),
[Architektur](docs/spezifikation/architektur.md), [Fahrplan](docs/spezifikation/fahrplan.md).

## Starten

Voraussetzungen: .NET 11 SDK, Git, PostgreSQL 17 (am einfachsten mit Docker Desktop: `docker compose -f deploy/docker-compose.yml up -d --wait`,
sonst ab Version 16 mit Benutzer `vereinperfekt`, Passwort `entwicklung`, nur lokal, siehe
`src/VereinPerfekt.Web/appsettings.Development.json`). Beim ersten Start legt die Anwendung Datenbank, Schema und die Demodaten des
erfundenen SC26 Greven an; in der Entwicklung meldet man sich per Klick an (z. B. als Geschäftsführung `jonas.brinkmann`).

```bash
git clone --recurse-submodules https://github.com/klaus-liebler/vereinperfekt.git
cd vereinperfekt
dotnet test --solution VereinPerfekt.slnx
dotnet run --project src/VereinPerfekt.Web --launch-profile http
```

Datenbank neu anlegen (alle lokalen Daten sind danach weg) und starten: `.\werkzeuge\db-neu.ps1` in PowerShell. Hat sich nur das Schema geändert,
genügt ein normaler Start: Die Anwendung legt die Datenbank dann von selbst neu an.

Dann <http://localhost:5310> öffnen. `Alt` halten und eine Nummer tippen öffnet eine Ansicht direkt, `?` zeigt alle Kürzel.

## Mehrere Vereine

Eine Installation kann mehrere Vereine führen, jeden mit eigener Datenbank, Konfiguration und Adresse: [Mehrere Vereine](docs/mehrere-vereine.md). Zum Ausprobieren gibt es das
Startprofil `mandanten` mit zwei erfundenen Vereinen.

## Auf einen Server bringen

Mit PowerShell und dem Deploy-Kit aus coreperfect, siehe [deploy/server/README-server.md](deploy/server/README-server.md).

## Lizenz

EUPL-1.2 (wie VhsPerfekt und SchulPerfekt), siehe [LICENSE](LICENSE). Fremde Bestandteile: [docs/drittlizenzen.md](docs/drittlizenzen.md).
