# Modul 21 – Spenden, Zuwendungsbestätigungen und Dank

Modul 21 der [Anforderungen](../README.md). Anwendungsfälle (UC-21nn) und funktionale Anforderungen (FA-21nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-2101 | ⏳ Spende geht auf dem Konto ein (CAMT-Abgleich, FA-302) oder wird bar/als Sachspende erfasst; Spender wird erkannt oder neu angelegt (auch Nichtmitglieder, Firmen) | Kassenwart | Dankesbrief erzeugen | 1 |
| UC-2102 | ⏳ Dankesbrief aus Vorlage (persönliche Anrede, Zweck, Betrag, Unterschrift Vorstand) als PDF/Mail, Serienbrief für alle Spenden eines Zeitraums | Kassenwart / Vorstand | Brief versenden, Versand vermerken | 1 |
| UC-2103 | ⏳ Zuwendungsbestätigung nach amtlichem Muster ⚑ (Geld, Sach, Aufwandsspende/Verzicht auf Erstattung) als Einzel- oder Sammelbestätigung zum Jahresende | Kassenwart | per Post/Mail versenden | 1 |
| UC-2104 | Vereinfachter Spendennachweis bis zur Betragsgrenze ⚑ (Buchungsbestätigung + Beleg) für den Spender abrufbar | Spender | – | 2 |
| UC-2105 | Zweckgebundene Spenden (Jugendabteilung, neue Instrumente, Inklusionsprojekt) mit Verwendungsnachweis | Kassenwart | Spender über Verwendung informieren | 2 |
| UC-2106 | Spendenaktion/Crowdfunding mit Ziel und Fortschritt auf der Vereinsseite, Online-Spende über die freigeschalteten Zahlarten (FA-312; Wero nicht über Stripe) oder Überweisung mit GiroCode | Vorstand | Dankesseite und Brief | 2 |
| UC-2107 | Sponsoring (Leistung und Gegenleistung) getrennt von Spenden – ausgebaut in [Modul 24](24-sponsoren-und-fundraising.md) | Vorstand | Gegenleistung planen | 2 |
| UC-2108 | Spenderübersicht: Historie, Jubiläumsdank, Einwilligung für Nennung auf der Spendertafel | Vorstand | – | 2 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-2101 | ⏳ Spender als Person/Organisation (auch ohne Mitgliedschaft), Spenden mit Art (Geld, Sach, Aufwand), Zweck, Sphäre (ideeller Bereich), Beleg | Muss | 1 |
| FA-2102 | ⏳ Zuwendungsbestätigungen nach amtlichem Muster ⚑ mit Freistellungsbescheid-Daten (Finanzamt, Datum, Zwecke) aus den Vereinsangaben; Hinweis bei abgelaufenem Bescheid; fortlaufende Nummer, Doppelausstellung gesperrt, Kopie im Archiv (Aufbewahrungsfrist ⚑) | Muss | 1 |
| FA-2103 | Sachspenden mit Wertermittlung und Nachweis, Aufwandsspenden nur bei vorher vereinbartem Erstattungsanspruch ⚑ | Muss | 2 |
| FA-2104 | ⏳ Dankesbrief-Vorlagen mit Platzhaltern, Briefkopf aus den Vereinsangaben, Unterschrift als Bild oder Signatur, Versand über Postausgang | Muss | 1 |
| FA-2105 | ⏳ Mitgliedsbeiträge in Sammelbestätigung nur, wo steuerlich zulässig (je nach Zweck, z. B. nicht bei Sport ⚑ § 10b EStG) – Regel im Vereinsprofil | Muss | 1 |
| FA-2106 | Elektronische Übermittlung von Zuwendungsbestätigungen an die Finanzverwaltung (ZEBRA/DIVA ⚑ Stand prüfen) als späterer Adapter | Kann | 3 |
| FA-2107 | ⏳ Spenden-Einwilligungen (öffentliche Nennung, Kontakt) und Löschung nach Fristen | Muss | 1 |

## Regeln (umgesetzt 20.12.2026)

- **Geldspende** ist eine Einnahme in einer Kategorie für Spenden, gebucht beim Kontoauszug oder in der Barkasse. `/finanzen/spenden` zeigt sie und ordnet sie
  einer Person oder Organisation zu; vorgeschlagen wird nach Konto oder genau gleichem Namen. Nichtmitglieder und Firmen lassen sich dort anlegen.
- **Dank:** einmal je Spende, per Mail über den Postausgang oder als gedruckter Brief. Den Text kann der Verein ändern (`/finanzen/spenden/angaben`).
- **Zuwendungsbestätigung:** je Spender und Jahr über alles, was noch nicht bestätigt ist; ab zwei Zuwendungen als Sammelbestätigung mit Anlage. Fortlaufende
  Nummer, das Doppel bleibt unverändert im Archiv. Unterschrieben wird von Hand.
- **Nichts doppelt:** Eine bestätigte Spende lässt sich weder lösen noch stornieren, bevor die Bestätigung zurückgenommen ist. Dafür muss das Original zurück
  oder nie verschickt worden sein.
- **Frist:** Ein Freistellungsbescheid gilt dafür fünf Jahre, eine Feststellung nach § 60a AO drei Jahre, taggenau ab Datum (§ 63 Abs. 5 AO). Danach sperrt das System.
- **Mitgliedsbeiträge** stehen nur in der Bestätigung, wenn der Verein sie als abziehbar eingetragen hat (Vorgabe: nein; § 10b Abs. 1 Satz 8 EStG). Je Forderung
  zählt, was nach Rückgaben und Erstattungen übrig ist.
- **Parteien:** gesperrt, für sie gilt ein anderes Muster (§ 34g EStG ⚑).
- ⚑ **Vor dem ersten Einsatz:** Wortlaut mit dem amtlichen Muster des Bundesfinanzministeriums vergleichen. Das Muster war am 20.12.2026 nicht abrufbar; die
  Oberfläche weist darauf hin.
- Die Einwilligung zur öffentlichen Nennung steht an der Spende und ist widerruflich. Sach- und Aufwandsspenden (FA-2103) folgen später.
