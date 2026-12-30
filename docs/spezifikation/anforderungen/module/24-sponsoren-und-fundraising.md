# Modul 24 – Sponsoren und Fundraising

Modul 24 der [Anforderungen](../README.md). Anwendungsfälle (UC-24nn) und funktionale Anforderungen (FA-24nn). Ergänzt Spenden
([Modul 21](21-spenden-zuwendungsbestaetigungen-und-dank.md)); Auftrag Klaus (19.12.2026). Grundsatz: **Spende** ohne Gegenleistung
(Zuwendungsbestätigung möglich) und **Sponsoring** mit Gegenleistung (Rechnung, steuerlich meist wirtschaftlicher Geschäftsbetrieb oder
Vermögensverwaltung ⚑ prüfen) bleiben streng getrennt.

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-2401 | Sponsoren und Förderer als Organisationen mit Ansprechpartnern, Historie (Gespräche, Zusagen, Absagen) und Zuständigkeit im Verein pflegen | Vorstand / Sponsoringteam | nächsten Kontakt planen | 2 |
| UC-2402 | Sponsoringpakete definieren (z. B. Hauptsponsor, Trikot, Bande, Turnierpartner, Monitorfolie, Programmheft, Website) mit Preis, Laufzeit, Kontingent | Vorstand | Paketübersicht als PDF für Gespräche | 2 |
| UC-2403 | Sponsoringvertrag anlegen: Paket, Laufzeit, Betrag, Gegenleistungen, Zahlungsplan; Verlängerung rechtzeitig vorgeschlagen | Vorstand | Rechnung erzeugen | 2 |
| UC-2404 | Gegenleistungen nachhalten: Bande hängt (Foto), Logo auf Trikot, Folie läuft auf dem Monitor (Modul 9, Zählung der Einblendungen), Nennung im Programmheft; Sponsorenbericht zum Saisonende | Sponsoringteam | Bericht an Sponsor senden | 2 |
| UC-2405 | Fundraising-Kampagne mit Ziel und Zweck (neue Flutlichtanlage, Instrumente, Inklusionsprojekt): Seite mit Fortschritt, Spenden online, Dank automatisch (Modul 21) | Vorstand | Kampagne bewerben (Rundschreiben, Monitor) | 2 |
| UC-2406 | Fördermittel: Programme (Stadt, Kreis, Landessportbund, Musikverband, Stiftungen, Aktion Mensch ⚑) mit Fristen, Antrag, Bewilligung, Abruf und Verwendungsnachweis | Geschäftsführung | Frist für Verwendungsnachweis vormerken | 2 |
| UC-2407 | Nachweise für Anträge aus vorhandenen Daten erzeugen (Mitgliederzahlen nach Alter, Teilnehmende, Inklusionsangebote, Übungsleiterstunden) – nur zusammengefasst | Geschäftsführung | Antrag exportieren | 2 |
| UC-2408 | Crowdfunding-Plattformen und Bußgeldzuweisungen (Liste bei Gericht/Staatsanwaltschaft ⚑) als Einnahmequelle mit Nachverfolgung erfassen | Kassenwart | – | 3 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-2401 | Organisationen mit Ansprechpartnern (gleiche Personenregeln wie Modul 2, ohne Mitgliedschaft), Kontaktverlauf, Zuständige, Wiedervorlagen | Muss | 2 |
| FA-2402 | Pakete und Verträge bitemporal, Gegenleistungen als Liste mit Status und Nachweis (Foto, Datum), Kontingente (z. B. Banden je Platz) ohne Überbuchung | Muss | 2 |
| FA-2403 | Rechnungen für Sponsoring mit Umsatzsteuer nach Regel des Vereinsprofils ⚑, Buchung in der passenden Sphäre (Modul 3); Spende und Sponsoring nie in einem Beleg vermischt | Muss | 2 |
| FA-2404 | ✅ Sponsorenlogos als Inhalte für Monitor, Website-Komponente, Turnierseiten und Programmhefte; Einblendungen werden gezählt (für den Bericht) | Soll | 2 |
| FA-2405 | Kampagnen mit Ziel, Fortschritt zur Laufzeit aus gebuchten Spenden, Spendenseite als Web-Komponente, Einwilligung zur öffentlichen Nennung (FA-2107) | Muss | 2 |
| FA-2406 | Fördermittelverwaltung: Programm, Antrag, Bewilligung, Auflagen, Abruf, Zweckbindung als Kostenstelle, Verwendungsnachweis mit Belegen; Fristen in den Aufgabenkörben (Modul 18) | Muss | 2 |
| FA-2407 | Auswertungen: Einnahmen je Quelle (Beiträge, Spenden, Sponsoring, Fördermittel, Veranstaltungen) und Jahr, Verlängerungsquote der Sponsoren | Soll | 2 |

## Stand der Umsetzung (20.12.2026)

Umgesetzt (UC-2401 bis UC-2407): Sponsoren mit Logo, Ansprechpartnern, Kontaktverlauf und Wiedervorlage (`/sponsoren`); Pakete mit Preis, Kontingent und Gegenleistungen, gedruckt als Angebotsblatt
(`/sponsoren/pakete`); Verträge mit Laufzeit, Zahlungsrhythmus, Rechnungen als PDF, Nachweisen mit Foto, Verlängerung und Bericht (`/sponsoren/vertrag/{id}`); Folie „Sponsoren“ auf den Turnier-Monitoren;
Spendenaktionen mit Ziel (`/spendenaktionen`), öffentliche Seite mit GiroCode (`/spenden/{kennwort}`) und Web-Komponente `<verein-spendenaktion code="…">`; Fördermittel vom Antrag bis zum
Verwendungsnachweis (`/foerderung`); Zahlen für Anträge (`/foerderung/zahlen`); Einnahmen nach Quelle und Verlängerungsquote (`/foerderung/auswertung`). Neue Rolle „Sponsoring“; Kasse, Vorstand und
Geschäftsführung dürfen dasselbe.

Regeln:
- Eine Sponsorenrechnung ist eine Forderung wie jede andere: Kontoauszug, offene Posten und Storno gelten unverändert. Die Einnahme zählt in der Kategorie des Pakets.
- Pakete dürfen keine Spendenkategorie haben, und Spenden lassen sich keiner Förderung zuordnen.
- Ein Kontingent wird an jedem Tag der Laufzeit geprüft, nicht nur heute.
- Der Stand einer Spendenaktion wird aus gebuchten Spenden gerechnet: Kennwort im Verwendungszweck oder Zuordnung von Hand. Das Kennwort bleibt fest und wird nie zweimal vergeben.
- Ausgaben einer Förderung sind Buchungen; jede gehört zu höchstens einer Förderung.
- Fristen sind Aufgaben (Modul 18), nicht eine eigene Liste.
- In den Zahlen für Anträge stehen Gruppen unter fünf Personen ohne Zahl.

Entschieden mit Empfehlung: Verlängerung wird 90 Tage vor Ende vorgeschlagen, Rechnungen lassen sich 30 Tage vor dem Zeitraum schreiben, Zahlungsziel 14 Tage. Rechnung und Bericht lädt das Team herunter
und verschickt sie selbst.

Ergänzt am 30.12.2026 (FA-2404):
- **Einblendungen** zählt jeder Monitor, sobald die Folie „Sponsoren“ eine Sekunde steht; jeder Bildschirm zählt einzeln, Probeläufe vor dem Turniertag nicht. Geschrieben wird gesammelt alle zehn
  Minuten und beim Beenden; bei einem Absturz fehlen höchstens zehn Minuten. Die Summe der Laufzeit steht am Vertrag und im Bericht.
- **Website:** `<verein-sponsoren>` zeigt, wer „Nennung auf der Website“ im laufenden Vertrag hat; Seite `/unsere-sponsoren`.
- **Programmheft und Urkunde:** Logos nach den Gegenleistungen „Anzeige im Programmheft“ und „Logo auf Urkunden“ am Tag der Veranstaltung; ohne Logo steht der Name.

Offen: Umsatzsteuer ⚑ (je Paket 0, 7 oder 19 %; bei 0 % steht § 19 UStG auf der Rechnung) und Pflichtangaben der Rechnung ⚑; Sponsoren auf
den Live-Seiten der Turniere; Online-Zahlung auf der Spendenseite, sobald das Mollie-Testkonto da ist; Crowdfunding und Bußgelder (UC-2408, Phase 3).
