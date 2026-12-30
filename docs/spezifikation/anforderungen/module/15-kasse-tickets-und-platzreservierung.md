# Modul 15 – Kasse, Tickets und Platzreservierung ★

Modul 15 der [Anforderungen](../README.md). Anwendungsfälle (UC-15nn) und funktionale Anforderungen (FA-15nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-1501 | Veranstaltungsleitung zeichnet Saalplan bzw. Tribünenplan einmal (Reihen, Plätze, Kategorien, Rollstuhl-/Begleitplätze) und nutzt ihn für alle Vorstellungen | Veranstaltungsleitung | Preise und Kontingente festlegen | 2 |
| UC-1502 | Besucher wählt auf der Vereinswebsite (eingebettete Komponente, Muster Webshop VhsPerfekt) Plätze im Plan und reserviert inline | Gast | Online-Zahlung (FA-312) oder Abholung an der Abendkasse | 2 |
| UC-1503 | Online-Zahlung mit einer freigeschalteten Zahlart; Ticket mit QR-Code per Mail und in der Wallet ⚑ | Gast | – | 2 |
| UC-1504 | Abendkasse am Tablet: Verkauf, Reservierungen einlösen, Bar/Karte, Tagesabschluss | Kasse | Kassenabschluss an Kassenwart | 2 |
| UC-1505 | Einlass scannt QR-Tickets (offline-fähig; liest der Browser selbst keine QR-Codes, etwa am iPhone, übernimmt jsQR) | Einlass | – | 2 |
| UC-1506 | Turniereintritt und Vereinsfest: einfache Kasse ohne Plätze | Kasse | – | 2 |
| UC-1507 | Nicht abgeholte Reservierungen werden zur Frist freigegeben | System | Restplätze an Abendkasse | 2 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-1501 | Saalplan als Daten (Bereiche, Reihen, Plätze, Kategorie, Barrierefreiheit), Editor in der Oberfläche (Vorbild pretix) | Muss | 2 |
| FA-1502 | Platzsperre beim Auswählen (Haltezeit), keine Doppelbuchung auch bei gleichzeitiger Buchung (Datenbanksperre) | Muss | 2 |
| FA-1503 | Online-Zahlung über die Zahlungsschnittstelle (FA-312 bis FA-316); der Platz bleibt bis zur Bestätigung des Anbieters reserviert, danach wird er frei | Muss | 2 |
| FA-1504 | Kasse mit Tagesabschluss, Buchung in die Finanzen (Sphäre Zweckbetrieb/wirtschaftlicher Geschäftsbetrieb), Kassensicherungsverordnung/TSE ⚑ prüfen | Muss | 2 |
| FA-1505 | Öffentliche Seiten ohne Konto, Datensparsamkeit (nur Name und Mail), keine Gebühren für Besucher | Muss | 2 |
| FA-1506 | Ermäßigungen, Gutscheine, Freikarten, Begleitperson frei (FA-609) | Soll | 2 |
| FA-1507 | Karten werden im gemeinsamen Warenkorb des Vereinsshops verkauft (FA-2502), zusammen mit Fanartikeln; Einbindung über den Einbettungsbaustein (Web-Komponente `<verein-karten>`, iframe, WordPress, TYPO3) | Muss | 2 |

## Stand der Umsetzung (20.12.2026)

Umgesetzt: Saalpläne unter `/veranstaltungen/saalplaene` (Bereiche, Reihen, Rollstuhl- und Begleitplätze, kurze Wege); Kartenverkauf als Programmpunkt einer Veranstaltung
mit festen Plätzen oder Höchstzahl; öffentliche Kaufseite `/karten/{code}`, auch eingebettet mit `<verein-karten>` auf Websites, die unter `/verwaltung/einbettung` eingetragen
sind; Bezahlen online (Testanbieter in der Entwicklung, Mollie vorbereitet), per Überweisung mit GiroCode oder an der Abendkasse; Karten mit QR-Code auf dem Handy und als PDF;
Abendkasse mit Kassenzählung; Einlass `/einlass/{code}` mit Liste für den Betrieb ohne Netz, jede Karte gilt einmal; Buchung in den gewählten Bereich.

Am 20.12.2026 im Browser durchgespielt: Veranstaltung → Plätze wählen → bestellen → mit dem Testanbieter zahlen → PDF → Einlass (gültig, schon eingelassen, ungültig) →
Abendkasse mit Karte → Einbettung von einer anderen Website (Handy und breit).

Vorgaben, je Verkauf oder später je Verein zu bestätigen: Online-Zahlung hält Plätze 60 Minuten, die Auswahl 15 Minuten, Überweisung 7 Tage.

Seit 30.12.2026: Karten und Ware in einem Warenkorb und Gutscheine beim Kauf und an der Abendkasse (FA-1506, FA-1507), Regeln in [Modul 25](25-vereinsshop-fanartikel-und-karten.md).

Irrtümlicher Einlass (30.12.2026): Das Gerät nimmt den gerade gezeigten Einlass zurück, ohne Netz später nachgesendet; danach kann es die Abendkasse oder Leitung in der Bestellung. Die Karte gilt wieder, beide Vorgänge bleiben im Protokoll.

Offen: Wallet-Karten ⚑ (UC-1503); TSE und Belegausgabe ⚑ (FA-1504);
Mollie mit Testkonto. Weitere Punkte im [Fahrplan](../../fahrplan.md) unter „Vor dem ersten Release nachholen“.
