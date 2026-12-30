# VereinPerfekt – Sicherheit und Betrieb

> Zielbild, Anforderungen und Präsentation für alle Systeme stehen in coreperfect:
> [Zielbild](https://github.com/klaus-liebler/coreperfect/blob/main/docs/sicherheit-und-betrieb/zielbild.md) ·
> [Anforderungen](https://github.com/klaus-liebler/coreperfect/blob/main/docs/sicherheit-und-betrieb/anforderungen.md) ·
> [Präsentation (PDF)](https://github.com/klaus-liebler/coreperfect/blob/main/docs/praesentation/sicherheit-datenschutz-betrieb/sicherheit-datenschutz-betrieb.pdf)
> Diese Seite nennt nur, was in VereinPerfekt anders ist, und wie weit das Zielbild umgesetzt ist.

## Systemprofil

| Punkt | In VereinPerfekt |
|---|---|
| Öffentliche Teile (WK-106) | Mitgliedsantrag samt Einbettung, Turniermeldung, Monitor, Live-Seite, Feld, Einlass, Medienpult, Läufe, Karten, Shop, Spenden, Service, Mangel melden, Verlustmeldung, Kalender-Abo, Zahlungsmeldung |
| Typischer Identitätsdienst | keiner; Passwort und Passkey. OIDC und SAML über coreperfect möglich |
| Privilegierte Rollen (zweiter Faktor Pflicht, WK-308) | Vorstand, Geschäftsführung, Kasse, Kassenprüfung, Systemverwaltung, Inklusions- und Kinderschutzbeauftragte |
| Vier-Augen-Schritte (WK-314) | Beitragslauf, Abrechnung von Vergütungen |
| Mandanten (WK-402) | je Verein eigene Datenbank, Konfiguration und Schlüssel; ein Prozess kann mehrere Vereine bedienen ([Mehrere Vereine](mehrere-vereine.md)). Im Echtbetrieb je Verein ein eigener Hostname |
| Besonders schutzbedürftige Daten (WK-401, WK-403) | besonders: Teilhabeprofile und Notfallpläne (feldverschlüsselt); sensibel: Bankdaten, Zahlungen, Spenden, Vergütungen, Ermäßigungen, Anträge, Kontaktdaten, Kader, Lauf- und Kartenanmeldungen |
| Löschfristen nach (WK-409) | `Aufbewahrungsfristen` im Vereinsprofil, je Datenart änderbar; Vorgaben rechtlich ungeprüft (⚑ prüfen: DSGVO, AO, § 965 ff. BGB) |
| Freigeschaltete Fremddienste (WK-107) | nur nach Einrichtung: Mailserver, Web Push, Mollie, Challonge, Katalog der Nationalbibliothek (`Katalog:Dnb=true`). Ab Werk an: Demo-Musik von Wikimedia Commons (`Medien:Demomusik=false` schaltet sie ab) |

## Ist-Stand

Stand: 22.12.2026 (Mandanten: 30.12.2026), abgeglichen durch Lesen von Code und Konfiguration im Repository (nicht mit einem laufenden Server).
✅ umgesetzt · ⚠️ teilweise · ❌ nicht umgesetzt · entfällt. Alle übrigen Nummern: [coreperfect-anforderungen.md](coreperfect-anforderungen.md).
„Kit“ ist das Deploy-Kit aus coreperfect.

### 1. Infrastruktur

| Nr. | Stand | Umsetzung / offen |
|---|---|---|
| WK-101 | ⚠️ | Kit kann alle drei Betriebsarten; für VereinPerfekt nur framework-abhängig eingestellt, noch auf keinem Server gelaufen |
| WK-102 | ⚠️ | eigener PostgreSQL-17-Container mit Zufallspasswort, aber Port auf 127.0.0.1 veröffentlicht (Kit) |
| WK-103 | ✅ | Kit, nur 127.0.0.1 |
| WK-104 | ✅ | `Proxy.cs`, `Proxy:Netze`, `PathBase` |
| WK-105 | ✅ | `deploy/server/nginx` und Kit |
| WK-106 | ❌ | kein Schalter `Sicherheit:VerwaltungNetze`, auch nicht in coreperfect |
| WK-107 | ✅ | keine Telemetrie im Code gefunden; ausgehend nur eingerichtete Ziele. Demo-Musik lädt der Server, wenn nicht abgeschaltet |

### 2. Webschutz

| Nr. | Stand | Umsetzung / offen |
|---|---|---|
| WK-201 | ⚠️ | `UseHsts` nur ohne Pfad-Basis; unter einem Pfad bleibt es dem Webserver überlassen, die Kit-Vorlage setzt es nicht |
| WK-202 | ✅ | `UseSicherheitsheader` aus coreperfect, Tests gegen Inline-Skripte |
| WK-203 | ✅ | `Abrufgrenzen` mit eigenen Grenzen für Formulare, Geräte und Antwort-Links vor Ort und Live-Seiten; ein Test meldet Seiten ohne Grenze |
| WK-204 | ✅ | coreperfect |
| WK-205 | ⚠️ | EF Core durchgehend; die Schnittstellen für Feld, Regie, Einlass, Antrag und Antwort-Link schalten Antiforgery bewusst ab (Code im Link statt Sitzung) |
| WK-206 | ✅ | Dateisignatur, CSV ohne Formeln, CAMT ohne DTD |
| WK-207 | ⚠️ | Proxy-Vorlage mit Größenlimit; TLS-Block kommt vom vorhandenen Server |

### 3. Anmeldung und Rechte

| Nr. | Stand | Umsetzung / offen |
|---|---|---|
| WK-301 | ✅ | coreperfect |
| WK-302 | ✅ | coreperfect |
| WK-303 | ✅ | coreperfect, hier nicht erprobt |
| WK-304 | ✅ | coreperfect, hier nicht erprobt |
| WK-305 | ✅ | mindestens 12 Zeichen; Links verfallen und gelten einmal |
| WK-306 | ✅ | coreperfect, 5 Versuche, 15 Minuten |
| WK-307 | ⚠️ | TOTP vorhanden; für Verschlüsselung des Geheimnisses und Hash der Wiederherstellungscodes gibt es in coreperfect keinen Code, es gilt das Standardverhalten von Identity |
| WK-308 | ✅ | `PflichtZumZweitenFaktor` in der Brücke, getestet |
| WK-309 | ✅ | coreperfect |
| WK-310 | ✅ | coreperfect, hier nicht erprobt |
| WK-311 | ✅ | Prüfung des Sicherheitsstempels jede Minute |
| WK-312 | ⚠️ | Testanmeldung nur in Entwicklung und Lerninstanz; Demodaten sind in der Servervorlage eingeschaltet |
| WK-313 | ✅ | Rechteprüfung in den Diensten (`Freigabe`) |
| WK-314 | ⚠️ | Beitragsläufe und Abrechnungen ja; Anonymisieren von Hand und große Exporte ohne zweite Person |
| WK-315 | entfällt | solange es kein SSO gibt; Vorgabe ist Passwort und Passkey (bestätigt von Klaus am 22.12.2026) |
| WK-316 | ✅ | `Einrichtungscode` |
| WK-317 | ⚠️ | nur als Hash gespeichert; Feld- und Pult-Links liegen zusätzlich verschlüsselt vor, damit die Turnierleitung sie wieder ansehen kann (Ausnahme, bestätigt von Klaus am 22.12.2026). Offen: Kalender-Abo läuft nicht ab |

### 4. Daten

| Nr. | Stand | Umsetzung / offen |
|---|---|---|
| WK-401 | ✅ | `Schutzstufe` im Code, Datenarten im Systemprofil oben |
| WK-402 | ✅ | eigene Datenbank je Verein, auch bei mehreren in einem Prozess (`CorePerfect.Mandanten`, `MandantenTests`); derselbe Datenbankbenutzer für alle |
| WK-403 | ✅ | `Feldschutz` (AES-256-GCM, Schlüsselkennung) für Teilhabedaten |
| WK-404 | ⚠️ | eigener Schlüsselordner je Verein; mehrere Schlüssel lesbar; Umschlüsseln alter Werte fehlt, Wechsel nie durchgespielt |
| WK-405 | ⚠️ | Schlüsseldatei möglich, ausgerollt wird die Datei im Schlüsselordner |
| WK-406 | ⚠️ | Kit sichert täglich; Verschlüsselung und Kopie außer Haus sind einzuschalten |
| WK-407 | ✅ | Kit |
| WK-408 | ✅ | `DatenschutzDienst`, `/verwaltung/datenschutz`, `/meine-daten` |
| WK-409 | ⚠️ | Fristen, Ankündigung und Protokoll ja; Anonymisieren von Hand ohne Vier-Augen-Prinzip |
| WK-410 | ⚠️ | Anwendungslogs ohne Namen; Codes in Pfaden werden im nginx-Log nicht maskiert |

### 5. Betrieb

| Nr. | Stand | Umsetzung / offen |
|---|---|---|
| WK-501 | ✅ | Kit; auf einem echten Server noch offen |
| WK-502 | ❌ | keine Migrationen, jede Schemaänderung verlangt eine neue Datenbank; zurückgestellt bis vor dem ersten produktiven Einsatz (Klaus, 22.12.2026), siehe Fahrplan |
| WK-503 | ✅ | Kit |
| WK-504 | ⚠️ | Prüfsumme ja; Stückliste fehlt, weil CycloneDX im Repository nicht eingerichtet ist |
| WK-505 | ❌ | keine CI im Repository |
| WK-506 | ⚠️ | Logs ins Journal; kein `Betrieb:Logformat` |
| WK-507 | ❌ | fehlt, auch in coreperfect |
| WK-508 | ❌ | fehlt, auch in coreperfect |
| WK-509 | ⚠️ | nur `/gesund` mit Datenbankprüfung |
| WK-510 | ❌ | keine Meldung der Lockerungen beim Start, kein Bericht |
| WK-511 | ✅ | gemeinsames Kit |

### 6. Audit

| Nr. | Stand | Umsetzung / offen |
|---|---|---|
| WK-601 | ⚠️ | `Sicherheitsereignis` getrennt gespeichert, aber ohne Hash-Kette und Kettenprüfung |
| WK-602 | ❌ | fehlt, auch in coreperfect |
| WK-603 | ❌ | keine Rolle „Revision“ |
| WK-604 | ❌ | fehlt, auch in coreperfect |
| WK-605 | ❌ | keine erzeugte Matrix, obwohl FA-105 sie verlangt |
| WK-606 | ✅ | Kit (`pruefer-konto.sh`) |
| WK-607 | ❌ | fehlt, auch in coreperfect |
| WK-608 | ❌ | keine Unterlagen im Repository |

## Lücken

Offen ist alles mit ⚠️ und ❌ oben. Was vor dem ersten produktiven Einsatz nötig ist, steht im
[Fahrplan](spezifikation/fahrplan.md) unter „Vor dem ersten Release nachholen“.
