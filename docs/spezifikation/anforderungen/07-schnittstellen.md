# Schnittstellen

Jede Schnittstelle liegt hinter einem Port (`I…`) mit Mock-Adapter in `VereinPerfekt.Adapters.Mocks`; echte Adapter erst nach Prüfung.

| Schnittstelle | Richtung | Zweck | Modul | Stand |
| --- | --- | --- | --- | --- |
| SEPA pain.008 / pain.001 | aus | Lastschrift, Überweisung (Vergütung, Erstattung) | 3, 19 | geplant |
| CAMT.053 | ein | Kontoauszüge, Zahlungsabgleich | 3, 21 | umgesetzt (20.12.2026) |
| EBICS / FinTS | beides | direkte Bankanbindung ⚑ | 3 | offen |
| DATEV | aus | Buchungsexport | 3 | geplant |
| Zahlungsanbieter (Port nach FA-312; zuerst Mollie) | beides | Online-Zahlung und Erstattung für Tickets, Startgelder, Shop und Spenden: PayPal, Karte, Apple Pay, Google Pay, Wero ⚑ | 15, 21, 23, 24, 25 | geplant |
| GiroCode (EPC-QR) | aus | Überweisung mit ausgefülltem Zweck | 3, 15, 21, 23, 25 | geplant |
| Mail über Brevo (REST, Webhook) | beides | Postausgang: Versand und Rückmeldungen (FA-409 bis FA-411) | 4 | zurückgestellt (Klaus, 20.12.2026), Versand über SMTP |
| Mail (SMTP) | aus | Postausgang, Rückfall (FA-412) | 4 | umgesetzt 20.12.2026 mit MailKit, aus bis `Mail:Smtp:Host` und `Mail:Umleitung` |
| Web Push (VAPID) an die Push-Dienste von Google, Mozilla, Microsoft und Apple; Inhalt verschlüsselt, der Dienst sieht nur Gerät und Zeitpunkt ⚑ prüfen: Datenschutzhinweis und Drittland | aus | Postausgang | 4 | umgesetzt 20.12.2026, aus bis `Push:Art=WebPush` |
| ICS/webcal | aus | Kalender-Abo | 4 | geplant |
| Ergebnisquellen (nuLiga/click-TT, fussball.de, DeWIS, Challonge, Tournify, HTML) | ein | Fremdergebnisse ⚑ Nutzungsbedingungen | 11 | geplant |
| Katalog der Deutschen Nationalbibliothek (SRU, MARC 21) | ein | Titeldaten für Noten und Texte; übertragen werden nur Titel und Urheber | 27 | umgesetzt 27.12.2026, aus bis `Katalog:Dnb=true` |
| Verbandsmeldungen (LSB, Fachverbände, Musikverband) | aus | Bestandserhebung ⚑ Format | 17 | geplant |
| Zentrale Mitgliederverwaltung Partei | ein | Abgleich ⚑ | 2 | offen |
| Einbettungsbaustein: öffentliche API `/api/v1/oeffentlich`, Web-Komponenten, iframe, WordPress-Plugin, TYPO3-Extension | aus | Mitgliedsantrag, Shop mit Fanartikeln und Karten, Laufanmeldung, Spenden, Turnierergebnisse auf der Vereinswebsite (Muster Webshop VhsPerfekt) | 2, 8, 15, 21, 23, 25 | geplant |
| ZEBRA/DIVA (elektronische Zuwendungsbestätigung) | aus | ⚑ Stand prüfen | 21 | offen |
| Zeitnahme RACE RESULT (Simple API, CSV/Excel) | beides | Teilnehmer an Zeitnahme, Ergebnisse zurück | 23 | geplant |
| LADV (Meldungs-/Ergebnisformat, API) | beides | Leichtathletik-Meldungen und -Ergebnisse ⚑ Zugang | 23 | offen |
| FIDE TRF | beides | Schachturniere: Meldeliste, Paarungen, Ergebnisse | 8 | geplant |
| Kadermeldung Gastvereine | ein | Meldeportal und CSV/Excel-Vorlage; kein verbandsübergreifender Standard bekannt | 8 | geplant |
| GEMA-Portal, Excel-Vorlage für Musikfolgen (FA-2709) | aus | Der Verein hinterlegt die leere Vorlage, das Programm füllt eine Kopie, hochladen muss sie der Verein; offene Schnittstelle nicht bekannt, Annahme im Portal noch nicht erprobt ⚑ | 27, 26 | ✅ Musikfolge der Konzerte und Vorstellungen, Hallenregie offen |
| Katalog der Deutschen Nationalbibliothek (SRU, MARC 21, CC0; FA-2714) | ein | Titel, Urheber und Verlag von Noten und Theatertexten; am 26.12.2026 mit neun Blasmusiktiteln getestet, sechs gefunden | 27 | geplant |

**Stand der Normung (Recherche 19.12.2026):** Einen sportartübergreifenden Standard für Anmeldungen und Kadermeldungen gibt es nicht.
Echte Standards bzw. verbreitete De-facto-Formate: FIDE TRF (Schach), LADV-Formate und -API (Leichtathletik in Deutschland),
RACE RESULT Simple API (Zeitnahme bei Läufen). Mannschaftsmeldungen im Fußball, Handball, Tischtennis laufen über die
Verbandssysteme (DFBnet, nuLiga/click-TT) ohne offene Schnittstelle für Vereinsturniere ⚑ prüfen.
