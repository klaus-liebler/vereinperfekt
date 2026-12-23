# VereinPerfekt auf einem Server bereitstellen

VereinPerfekt nutzt das gemeinsame Deploy-Kit aus coreperfect, wie VhsPerfekt, SchulPerfekt und FraktionPerfekt: **ein Aufruf für Erstinstallation und Update**.
Ablauf, Prüfungen und alle Optionen: [`extern/coreperfect/deploy/server/README.md`](../../extern/coreperfect/deploy/server/README.md). Hier liegt nur, was VereinPerfekt ausmacht.

| Datei | Inhalt |
|---|---|
| `konfiguration.env` | Dienstname, Pfad `/vereinperfekt`, Ports (Anwendung 5084, Datenbank 5444, beide nur 127.0.0.1) |
| `umgebung.kit` | feste Umgebung des Dienstes: Pfad-Basis, öffentliche Adresse, Ordner |
| `umgebung.beispiel` | Vorlage für `/etc/vereinperfekt/vereinperfekt.env`: Schalter, Mail, Mitteilungen, Musik |
| `nginx/locations.conf` | was ohne Zugangspasswort erreichbar ist |
| `umgebung.ps1`, `schritte/umgebung.sh` | eigene Werte aus `deploy/<server>.env` übertragen |
| `konfiguration.lokal.env`, `deploy/*.env` | Ziel und eigene Werte, **nicht im Repository** |

## Voraussetzungen auf dem Server

Ubuntu oder Debian mit nginx (TLS-Server-Block für den Hostnamen, `map $http_upgrade $connection_upgrade`), Docker und der ASP.NET-Core-Runtime 11. Die Vorabprüfung
meldet, was fehlt.

## Erstes Mal

1. `deploy/server/konfiguration.lokal.env` anlegen, eine Zeile genügt: `SERVER="admin@verein.example.org"` (oder der Name aus `.ssh\config`).
2. Vorabprüfung und Plan, ändert nichts:

   ```powershell
   .\deploy\server\deploy.ps1 -NurPruefen
   ```

3. Installieren, als Testsystem mit Zugangspasswort davor und Klick-Anmeldung für die erfundenen Demokonten:

   ```powershell
   .\deploy\server\deploy.ps1 -HttpPasswort neu -Lerninstanz an
   ```

   Ohne Klick-Anmeldung stattdessen `-HttpPasswort neu -ErsterZugang jonas.brinkmann`: Am Ende steht ein Link, unter dem sich das Passwort setzen lässt; danach
   richtet die Anmeldung den zweiten Faktor ein.
4. Eigene Werte (Mail, Links im Mitgliedsantrag, Kennung für das Laden der Musik) in `deploy/<server>.env` eintragen und übertragen:

   ```powershell
   .\deploy\server\umgebung.ps1
   ```

   Zeilen mit `<bitte-eintragen>` bleiben außen vor. Startet die Anwendung mit den neuen Werten nicht, gelten wieder die vorigen. Vor dem ersten Lauf von Schritt 3
   geht das nicht, bis dahin verschickt die Anwendung keine Mails.

## Danach

| Aufruf | Wirkung |
|---|---|
| `.\deploy\server\deploy.ps1` | Update; bei Fehlern automatisch zurück zur vorigen Version |
| `.\deploy\server\deploy.ps1 -DbNeu` | Update mit neuer Datenbank. Nötig, sobald sich das Datenmodell geändert hat, denn Migrationen gibt es noch nicht. **Alle erfassten Daten sind danach weg**; die alte Datenbank bleibt umbenannt liegen |
| `.\deploy\server\deploy.ps1 -Zurueck` | letzten Lauf zurücknehmen, mit Datenbank |
| `.\deploy\server\deploy.ps1 -HttpPasswort entfernen` | Zugangspasswort abschalten |
| `.\deploy\server\deploy.ps1 -Schritt einrichten-zurueck` | Dienst und nginx-Eintrag entfernen; Daten und Sicherungen bleiben |

## Was auf dem Server entsteht

- Benutzer `vereinperfekt` und Dienst `vereinperfekt.service` (systemd, gehärtet, nur `127.0.0.1:5084`)
- `/opt/vereinperfekt` (Programm), `/var/lib/vereinperfekt` (Schlüssel, Musik), `/var/log/vereinperfekt`, `/etc/vereinperfekt/vereinperfekt.env`
- Container `vereinperfekt-db` (PostgreSQL 17, nur `127.0.0.1:5444`, Volume `vereinperfekt-db`) mit zufälligem Passwort
- nginx: `snippets/vereinperfekt-*.conf` und eine eigene Einbindung; Dateien anderer Anwendungen bleiben unberührt. Dazu `vereinperfekt.htpasswd`, falls gewünscht
- nächtliche Sicherung mit Rücksicherungsprobe nach `/var/backups/vereinperfekt`

Gesichert werden Datenbank und Schlüssel. **Eigene Musik** in `/var/lib/vereinperfekt/medien/eigene` gehört nicht dazu, die Dateien bitte zusätzlich aufbewahren. Die
Demo-Musik lädt der Server selbst nach (rund 80 MB, [docs/musik.md](../../docs/musik.md)).

## Ohne Zugangspasswort erreichbar

Monitore, Live-Seite, Eingabe am Feld, Medienpult, Einlass, Läufe, Karten, Shop, Spenden, Service, Meldelinks, Kalender-Abo und Mitgliedsantrag: Gäste, Eltern und
Bildschirme können kein vorgeschaltetes Passwort eingeben. Die Anmeldung und alle Seiten der Verwaltung liegen dahinter. Rechte prüft in jedem Fall die Anwendung.

## Grenzen

- Ein Echtbetrieb ohne Demodaten geht noch nicht: Es fehlt die Ersteinrichtung, die in einer leeren Datenbank Verein und ersten Zugang anlegt.
- Mehrere Vereine auf einem Server brauchen je Verein einen eigenen Dienstnamen, Pfad und eigene Ports.

## Ohne Server prüfen

```powershell
.\deploy\server\deploy.ps1 -NurBauen
docker run --rm -v "${PWD}:/repo:ro" ubuntu:24.04 bash /repo/extern/coreperfect/deploy/test/simulation.sh /repo/deploy/server
```
