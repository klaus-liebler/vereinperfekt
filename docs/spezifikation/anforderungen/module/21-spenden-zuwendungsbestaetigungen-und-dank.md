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
| FA-2103 | ✅ (Aufwandsspenden 23.12.2026, Sachspenden 30.12.2026) Sachspenden mit Wertermittlung und Nachweis, Aufwandsspenden nur bei vorher vereinbartem Erstattungsanspruch ⚑ | Muss | 2 |
| FA-2104 | ⏳ Dankesbrief-Vorlagen mit Platzhaltern, Briefkopf aus den Vereinsangaben, Unterschrift als Bild oder Signatur, Versand über Postausgang | Muss | 1 |
| FA-2105 | ⏳ Mitgliedsbeiträge in Sammelbestätigung nur, wo steuerlich zulässig (je nach Zweck, z. B. nicht bei Sport ⚑ § 10b EStG) – Regel im Vereinsprofil | Muss | 1 |
| FA-2106 | Elektronische Übermittlung von Zuwendungsbestätigungen an die Finanzverwaltung (ZEBRA/DIVA ⚑ Stand prüfen) als späterer Adapter | Kann | 3 |
| FA-2107 | ✅ Spenden-Einwilligungen (öffentliche Nennung, Kontakt) und Löschung nach Fristen (30.12.2026): Zehn Jahre nach Ende des Jahres, in dem gespendet oder zuletzt bestätigt wurde, entfallen Name, Zweck und Nennung, das Doppel der Bestätigung und Belege zu Sachspenden; Betrag, Tag und Kampagne bleiben. Firmen bleiben genannt. Der Name im Kontoauszug gehört zur Buchführung und bleibt ⚑ prüfen. Ablauf wie FA-1803 | Muss | 1 |
| FA-2108 | **Bestätigter Beitrag geht zurück** (30.12.2026) ✅ ⚑ prüfen: Wird ein Beitrag nach der Bestätigung zurückgebucht oder erstattet, steht die Bestätigung mit dem zu hohen Betrag in der Liste und auf „Heute“ der Kasse. Nach dem Zurücknehmen zieht die neue Bestätigung für dasselbe Jahr die Rückzahlung ab, auch wenn sie erst später kam | Muss | 1 |
| FA-2109 | **Alle Bestätigungen eines Jahres auf einmal** (30.12.2026) ✅: offene anhaken und ausstellen, ausgestellte anhaken und in einer Datei drucken; wer keine Anschrift hat, bleibt mit Grund stehen | Muss | 1 |

## Regeln (umgesetzt 20.12.2026)

- **Geldspende** ist eine Einnahme in einer Kategorie für Spenden, gebucht beim Kontoauszug oder in der Barkasse. `/finanzen/spenden` zeigt sie und ordnet sie
  einer Person oder Organisation zu; vorgeschlagen wird nach Konto oder genau gleichem Namen. Nichtmitglieder und Firmen lassen sich dort anlegen.
- **Dank:** einmal je Spende, per Mail über den Postausgang oder als gedruckter Brief. Den Text kann der Verein ändern (`/finanzen/spenden/angaben`).
- **Zuwendungsbestätigung:** je Spender und Jahr über alles, was noch nicht bestätigt ist; ab zwei Zuwendungen als Sammelbestätigung mit Anlage. Fortlaufende
  Nummer, das Doppel bleibt unverändert im Archiv. Unterschrieben wird
  von Hand, außer der Verein hat dem Finanzamt das maschinelle Verfahren angezeigt und das Datum eingetragen; dann steht die hinterlegte Unterschrift der ausstellenden Person darauf (⚑ R 10b.1 Abs. 4 EStR).
- **Nichts doppelt:** Eine bestätigte Spende lässt sich weder lösen noch stornieren, bevor die Bestätigung zurückgenommen ist. Dafür muss das Original zurück
  oder nie verschickt worden sein.
- **Frist:** Ein Freistellungsbescheid gilt dafür fünf Jahre, eine Feststellung nach § 60a AO drei Jahre, taggenau ab Datum (§ 63 Abs. 5 AO). Danach sperrt das System.
- **Mitgliedsbeiträge** stehen nur in der Bestätigung, wenn der Verein sie als abziehbar eingetragen hat (Vorgabe: nein; § 10b Abs. 1 Satz 8 EStG). Je Forderung
  zählt, was nach Rückgaben und Erstattungen übrig ist.
- **Parteien:** gesperrt, für sie gilt ein anderes Muster (§ 34g EStG ⚑).
- ⚑ **Vor dem ersten Einsatz:** Wortlaut mit dem amtlichen Muster des Bundesfinanzministeriums vergleichen. Das Muster war am 20.12.2026 nicht abrufbar; die
  Oberfläche weist darauf hin.
- Die Einwilligung zur öffentlichen Nennung steht an der Spende und ist widerruflich. Dasselbe gilt für Sachspenden.
- **Sachspenden** (`/finanzen/spenden/sach`, umgesetzt 30.12.2026): Bezeichnung, Alter und Zustand, Wert, Wertermittlung und Herkunft (Privat- oder Betriebsvermögen). Gebucht wird nichts, weil kein Geld
  fließt ⚑. Ohne abgelegten Nachweis zum Wert gibt es keine Bestätigung; jede Sachspende hat ihre eigene nach dem Muster für Sachzuwendungen ⚑ und ist danach fest.
- **Eigene Unterschrift** (FA-2104): Wer die Kasse führt, hinterlegt sie auf dem Bildschirm. Sie steht auf Dankesbriefen, die diese Person druckt. Beim Entfernen wird das Bild gelöscht.
- **Aufwandsspende** (umgesetzt 23.12.2026, ⚑ mit der Steuerberatung prüfen): Verzicht auf die Erstattung einer Auslage (FA-309). Grundlage sind die Schreiben des
  Bundesfinanzministeriums vom 25.11.2014 und 24.08.2016: Der Anspruch muss vor der Ausgabe durch Satzung, Vertrag oder einen von der Satzung gedeckten Beschluss
  eingeräumt sein, ernst gemeint und vom Verein bezahlbar; der Verzicht muss zeitnah sein, bei einmaligen Ansprüchen innerhalb von drei Monaten nach Fälligkeit. Das System
  rechnet vorsichtig ab dem Tag des Kaufs. Es ist eine Geldzuwendung; die Bestätigung nennt den Verzicht ausdrücklich, in der Sammelbestätigung je Zeile. Ob die Ausgabe
  für die Satzungszwecke nötig war und der Verein hätte zahlen können, beurteilen Freigabe und Kasse, nicht das System. Der Verzicht auf Vergütungen
  (FA-1908, 30.12.2026) folgt denselben Regeln; Anspruch ist dort die Vergütungsvereinbarung.
