# VereinPerfekt auf einem Server bereitstellen

VereinPerfekt nutzt das gemeinsame Deploy-Kit aus coreperfect, wie VhsPerfekt, SchulPerfekt und FraktionPerfekt: **ein Aufruf für Erstinstallation und Update**.
Ablauf, Prüfungen und alle Optionen: [`extern/coreperfect/deploy/server/README.md`](../../extern/coreperfect/deploy/server/README.md). Hier liegt nur, was VereinPerfekt ausmacht.

| Datei | Inhalt |
|---|---|
| `konfiguration.env` | Dienstname, Pfad `/vereinperfekt`, Ports (Anwendung 5084, Datenbank 5444, beide nur 127.0.0.1) |
| `umgebung.kit` | feste Umgebung des Dienstes: Pfad-Basis, öffentliche Adresse, Ordner |
| `umgebung.beispiel` | Vorlage für `/etc/vereinperfekt/vereinperfekt.env`: Schalter, Mail, Mitteilungen, Musik |
| `nginx/locations.conf` | was ohne Zugangspasswort erreichbar ist |
| `mandant.beispiel` | Vorlage für die Datei eines Vereins, wenn der Server mehrere führt |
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

## Mehrere Vereine auf einem Server

Eine Installation führt mehrere Vereine, jeden mit eigener Datenbank, Konfiguration und Schlüsseln. Was wohin gehört, steht in
[Mehrere Vereine](../../docs/mehrere-vereine.md).

1. Auf dem Server die Vorlage kopieren, ausfüllen und die Rechte setzen. Das Ausrollen legt Ordner und Vorlage an:

   ```bash
   cd /etc/vereinperfekt/mandanten
   sudo install -o root -g vereinperfekt -m 0640 mandant.json.beispiel musikverein-auental.json
   sudo nano musikverein-auental.json
   ```

2. In `/etc/vereinperfekt/vereinperfekt.env` die Zeile `Mandanten__Ordner=/etc/vereinperfekt/mandanten` einschalten.
3. `.\deploy\server\deploy.ps1 -NurPruefen` nennt den Datenbankstand jedes Vereins und meldet fehlerhafte Dateien, danach `-Neustart`.

Jeder weitere Verein braucht nur Schritt 1 und einen Neustart. Er ist dann unter `/vereinperfekt/v/<kennung>/` erreichbar.

| Dabei gilt | |
|---|---|
| `-DbNeu` | legt nur die Datenbanken beiseite, die nicht zur neuen Version passen, und nennt sie vorher beim Namen; `-Zurueck` holt sie zurück |
| `-ErsterZugang <name> -Mandant <kennung>` | Zugangslink für einen Verein |
| `-Demodaten` | wirkt nicht, `Demodaten` gehört in die Datei des Vereins |
| Startet ein Verein nicht | gilt das Ausrollen als gescheitert und geht für alle zurück; im laufenden Betrieb laufen die anderen weiter |
| Sicherung | nachts und vor jedem Ausrollen alle Datenbanken und alle Schlüsselordner. **Die Mandantendateien gehören nicht dazu**, ebenso wenig wie die Umgebungsdatei: bitte selbst verwahren |

### Eigener Hostname je Verein (im Echtbetrieb empfohlen)

Unter einem gemeinsamen Hostnamen teilen sich die Vereine im Browser den Ursprung. Mit eigenem Hostnamen trennt sie der Browser. Dafür braucht es einen DNS-Eintrag, ein
Zertifikat, in der Datei des Vereins `"Verein": { "OeffentlicheAdresse": "https://musikverein.example.org/" }` und einen eigenen Server-Block. Das Kit legt ihn nicht an und
fasst ihn nicht an:

```nginx
# /etc/nginx/sites-available/musikverein.conf
server {
    listen 443 ssl;
    server_name musikverein.example.org;
    ssl_certificate     /etc/letsencrypt/live/musikverein.example.org/fullchain.pem;
    ssl_certificate_key /etc/letsencrypt/live/musikverein.example.org/privkey.pem;

    # Geheime Abstimmungen ohne Zugriffsprotokoll (WK-1121)
    location /stimme/ { access_log off; include /etc/nginx/snippets/vereinperfekt-proxy.conf; }
    location /        { include /etc/nginx/snippets/vereinperfekt-proxy.conf; }
}
```

Ein Zugangspasswort steht hier nicht davor, die Anmeldung der Anwendung gilt trotzdem.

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

- Migrationen gibt es noch nicht: Nach einer Änderung am Datenmodell geht das Update nur mit `-DbNeu`, also ohne die erfassten Daten.
- Alle Vereine einer Installation bekommen ein Update gleichzeitig. Der Dienst startet dabei für alle neu.
- Ohne Demodaten verlangt eine leere Datenbank die Ersteinrichtung mit `Einrichtung__Code` (FA-228).

## Ohne Server prüfen

```powershell
.\deploy\server\deploy.ps1 -NurBauen
docker run --rm -v "${PWD}:/repo:ro" ubuntu:24.04 bash /repo/extern/coreperfect/deploy/test/simulation.sh /repo/deploy/server
```
