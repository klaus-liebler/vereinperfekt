# Mehrere Vereine mit einer Installation

Eine Software, aber getrennte Datenbanken und getrennte Konfiguration je Verein (Klaus, 30.12.2026; NFA-02). Ein Prozess mit einem Port bedient alle
Vereine. Jeder hat darin seine eigene Anwendung: Datenbank, Einstellungen, Schlüssel, Dateien, Hintergrunddienste und Abrufgrenzen. Ohne Mandantenordner
bleibt alles, wie es ist: eine Installation, ein Verein.

Die Technik steckt in `CorePerfect.Mandanten` ([README von coreperfect](../extern/coreperfect/README.md)), die Aufteilung für VereinPerfekt in
`src/VereinPerfekt.Web/Anwendung.cs`.

## Ausprobieren

```bash
dotnet run --project src/VereinPerfekt.Web --launch-profile mandanten
```

startet die beiden erfundenen Vereine aus [deploy/mandanten-beispiel](../deploy/mandanten-beispiel/README.md).

## Einen Verein anlegen

1. Im Mandantenordner (`Mandanten:Ordner`) eine Datei `<kennung>.json` anlegen, zum Beispiel `musikverein-auental.json`. Die **Kennung** besteht aus kleinen
   Buchstaben, Ziffern und Bindestrich (2 bis 31 Zeichen, vorn ein Buchstabe). Sie steckt in Adresse, Datenbank und Ordnern und ändert sich danach nie mehr.
2. Hineinschreiben, was nur für diesen Verein gilt. Eine leere Datei `{}` genügt für den Anfang, mit `Einrichtung:Code` ist die Ersteinrichtung möglich:

   ```json
   { "Einrichtung": { "Code": "hier-ein-eigener-langer-Code" } }
   ```

3. Die Anwendung neu starten. Sie liest den Ordner nur beim Start, legt dann die Datenbank an und zeigt unter der Adresse des Vereins die Ersteinrichtung.

Ohne weitere Angaben ergibt sich, hier mit der gemeinsamen Adresse `https://verein.example.org/`:

| Was | Wert |
| --- | --- |
| Adresse | `https://verein.example.org/v/musikverein-auental` |
| Datenbank | `vereinperfekt_musikverein-auental` auf demselben Datenbankserver |
| Schlüssel und Medien | Unterordner `musikverein-auental` in den gemeinsamen Ordnern |

## Eigene Hostnamen, im Echtbetrieb empfohlen

Vereine unter demselben Hostnamen teilen sich im Browser den Ursprung: Ein Fehler in einem Skript bei einem Verein reichte bis zu den Cookies und Speichern
der anderen. Deshalb bekommt im Echtbetrieb jeder Verein einen eigenen Hostnamen:

```json
{ "Verein": { "OeffentlicheAdresse": "https://musikverein.example.org/" } }
```

Weitere Namen, die zum selben Verein führen sollen, stehen in `Mandant:Hostnamen`.

## Was in der Mandantendatei steht

| Nur je Verein, wird nie geerbt | Gemeinsam, je Verein änderbar |
| --- | --- |
| `Einrichtung`, `Demodaten`, `Anmeldung`, `Oidc`, `Saml`, `Feldschutz`, `Verein` | `Sicherheit`, `Datenbank`, `Betrieb`, `Instanz` |
| `Zahlung`, `Ergebnisse`, `Push` | `Medien:Kennung`, `Medien:Demomusik`, `Katalog` |
| `Mail:Absender`, `Mail:Absendername`, `Mail:AntwortAn`, `Mail:Echtbetrieb` | `Mail:Smtp`, `Mail:Umleitung`, `Postausgang` |

- Es gilt eine **Positivliste** (`Anwendung.Vorgaben`): Was dort nicht steht, erbt kein Verein. Beim Start meldet das Protokoll die Namen solcher Einstellungen, nie die Werte.
- `Sprachen` gilt für den ganzen Prozess.
- Zugangsdaten (Mollie, Mailserver, Identitätsdienst) stehen in der Mandantendatei. Sie gehört also nicht ins Repository und ist auf dem Server nur für den Dienst lesbar.
- Der Abschnitt `Mandant` regelt den Betrieb: `Aktiv` (`false` schaltet den Verein ab, die Daten bleiben), `Hostnamen`, `Datenbank` (nur der Name).

## Betrieb

- **Zustand:** `/gesund` meldet nur dann 200, wenn alle eingeschalteten Vereine laufen. `/v/<kennung>/gesund` gilt für einen.
- **Ausfall:** Startet ein Verein nicht, laufen die anderen weiter. Seine Adresse antwortet mit 503, und die Anwendung versucht es nach 5 Sekunden bis 5 Minuten erneut.
  Teilen sich zwei Vereine Datenbank, Ordner oder Adresse, startet keiner von beiden.
- **Protokoll:** Jede Zeile trägt die Kennung in eckigen Klammern.
- **Datenbankstand:** `VereinPerfekt.Web --datenbankstand` gibt eine Zeile je Verein aus.
- **Zugangslink:** `VereinPerfekt.Web --zugangslink <anmeldename> --mandant <kennung>`.
- **Verbindungen:** höchstens 20 je Verein (`Mandanten:Poolgroesse`). Die Summe muss unter `max_connections` von PostgreSQL bleiben, dort sind 100 voreingestellt.
- **Sicherung:** alle Datenbanken und der ganze Schlüsselordner. Ohne die Schlüssel eines Vereins sind seine Teilhabeangaben verloren.

## Von einem Verein auf mehrere umstellen

Der vorhandene Verein behält Datenbank, Schlüssel, Medien und Adresse, wenn seine Mandantendatei sie nennt. Durchgespielt am 30.12.2026 auf einem
Entwicklungsrechner mit einem erfundenen Verein, hin und zurück, noch nicht auf einem Server.

1. **Sichern:** Datenbank, Schlüsselordner und die bisherige Konfiguration.
2. **Mandantendatei** `<kennung>.json` anlegen. Alle drei Abschnitte sind nötig:

   ```json
   {
     "Mandant": { "Datenbank": "vereinperfekt" },
     "Verein": { "OeffentlicheAdresse": "https://verein.example.org/" },
     "Speicher": { "Schluessel": "<bisheriger Schlüsselordner>", "Medien": "<bisheriger Medienordner>" }
   }
   ```

   Mit dem Deploy-Kit sind das `/var/lib/<dienst>/schluessel` und `/var/lib/<dienst>/medien`; zur Adresse gehört der Pfad, zum Beispiel
   `https://verein.example.org/vereinperfekt/`.
3. **Einstellungen mitnehmen,** die nicht geerbt werden (Tabelle oben). Vor allem `Push`, `Mail:Absender`, `Mail:Echtbetrieb`, `Zahlung` und `Anmeldung`: Fehlt `Push`,
   gelten Mitteilungen als zugestellt, kommen aber auf keinem Handy an.
4. **Prüfen, bevor etwas startet:** `Mandanten:Ordner` setzen und `VereinPerfekt.Web --datenbankstand` aufrufen. Die Zeile des Vereins muss `Aktuell` und `passt` melden.
   - `Neu`: `Mandant:Datenbank` fehlt oder ist falsch. Ein Start legte einen leeren Verein an, die alten Daten blieben unberührt.
   - `ACHTUNG: Die Schlüssel passen nicht …`: `Speicher:Schluessel` fehlt oder ist falsch. So nicht starten, sonst entstehen neue Teilhabeangaben mit einem anderen Schlüssel.
5. **Neu starten.** Das Protokoll nennt gemeinsame Einstellungen, die kein Verein bekommt. Fehlt davon etwas, gehört es in die Mandantendatei.
6. Erst danach weitere Vereine anlegen.

**Was sich für die Mitglieder ändert:** Alle melden sich einmal neu an, mit demselben Passwort und demselben zweiten Faktor. Offene Links zum Setzen des Passworts verfallen,
die Verwaltung schickt neue. Kalender-Abos, Feld-Links, Mitteilungen und die installierte App bleiben, solange die Adresse bleibt.

**Bekommt der Verein dabei einen neuen Hostnamen,** gilt das nicht: Passkeys, Mitteilungen und die installierte App hängen im Browser am Hostnamen und sind neu einzurichten.
Verschickte Links führen nur weiter, wenn der alte Name in `Mandant:Hostnamen` steht (⚑ nicht durchgespielt). Umstellung und Umzug deshalb besser trennen.

**Zurück zu einem Verein:** `Mandanten:Ordner` wieder entfernen und neu starten. Die bisherige Konfiguration muss dafür noch da sein. Der Verein läuft mit allen inzwischen
erfassten Daten weiter, alle melden sich erneut an; Sitzungen von vor der Umstellung gelten wieder, soweit sie nicht abgelaufen sind. Weitere Vereine sind dann nicht
erreichbar, ihre Datenbanken und Ordner bleiben.

## Offen

- ⚑ Vertrag zur Auftragsverarbeitung mit jedem Verein; ob ein Hochschul-Rechenzentrum Vereinsdaten verarbeiten darf.
- Die Zeitzone ist für alle Europe/Berlin (WK-816).
- Vereine anlegen und abschalten geht nur über Dateien und Neustart, eine Oberfläche dafür gibt es nicht.
