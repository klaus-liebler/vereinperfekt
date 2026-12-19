# Schnittstellen

Jede Schnittstelle liegt hinter einem Port (`I…`) mit Mock-Adapter in `VereinPerfekt.Adapters.Mocks`; echte Adapter erst nach Prüfung.

| Schnittstelle | Richtung | Zweck | Modul | Stand |
| --- | --- | --- | --- | --- |
| SEPA pain.008 / pain.001 | aus | Lastschrift, Überweisung (Vergütung, Erstattung) | 3, 19 | geplant |
| CAMT.053 | ein | Kontoauszüge, Zahlungsabgleich | 3, 21 | geplant |
| EBICS / FinTS | beides | direkte Bankanbindung ⚑ | 3 | offen |
| DATEV | aus | Buchungsexport | 3 | geplant |
| PayPal Checkout + Webhooks | beides | Ticket- und Spendenzahlung | 15, 21 | geplant |
| Mail (SMTP), Web Push (VAPID) | aus | Postausgang | 4 | geplant |
| ICS/webcal | aus | Kalender-Abo | 4 | geplant |
| Ergebnisquellen (nuLiga/click-TT, fussball.de, DeWIS, Challonge, Tournify, HTML) | ein | Fremdergebnisse ⚑ Nutzungsbedingungen | 11 | geplant |
| Verbandsmeldungen (LSB, Fachverbände, Musikverband) | aus | Bestandserhebung ⚑ Format | 17 | geplant |
| Zentrale Mitgliederverwaltung Partei | ein | Abgleich ⚑ | 2 | offen |
| Website-Komponente (Web Component) | aus | Mitgliedsantrag, Tickets, Turnierergebnisse, Spenden auf der Vereinswebsite (Muster Webshop VhsPerfekt) | 2, 8, 15, 21 | geplant |
| ZEBRA/DIVA (elektronische Zuwendungsbestätigung) | aus | ⚑ Stand prüfen | 21 | offen |
