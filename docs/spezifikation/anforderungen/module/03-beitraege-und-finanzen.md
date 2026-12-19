# Modul 3 – Beiträge und Finanzen

Modul 3 der [Anforderungen](../README.md). Anwendungsfälle (UC-3nn) und funktionale Anforderungen (FA-3nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-301 | Kassenwart startet Beitragslauf als Trockenlauf, prüft Abweichungen und gibt im Vier-Augen-Prinzip frei | Kassenwart | SEPA-Datei erzeugen und Vorabinformation versenden | 1 |
| UC-302 | Kontoauszug (CAMT) einlesen; Zahlungen werden Forderungen vorgeschlagen, Mensch bestätigt | Kassenwart | Rücklastschriften bearbeiten | 1 |
| UC-303 | Rücklastschrift: Gebühr belasten, Mitglied informieren, Mahnstufe | System | Zahlungserinnerung prüfen | 1 |
| UC-304 | Beleg fotografieren (Handy) und Auslage einreichen, Abteilungsleitung gibt frei | Mitglied | Erstattung anweisen | 1 |
| UC-305 | Spenden und Zuwendungsbestätigungen – ausgebaut in [Modul 21](21-spenden-zuwendungsbestaetigungen-und-dank.md) | Kassenwart | Dankesbrief | 1 |
| UC-306 | Kassenprüfung des Geschäftsjahres – ausgebaut in [Modul 22](22-kassenpruefung.md) | Kassenprüfung | Prüfbericht für die Versammlung | 1 |
| UC-307 | Vergütung der Trainer – ausgebaut in [Modul 19](19-verguetung-und-abrechnung-fuer-trainer.md) | Kassenwart | Auszahlung anweisen | 2 |

| UC-308 | Kassenbuch für Barkassen (Vereinskasse, Abteilungskassen, Turnier-/Abendkasse): Ein- und Auszahlungen mit Beleg erfassen, Kassenbestand laufend, Kassensturz mit Zählprotokoll | Kassenwart / Kassenführende | Differenz klären, Tagesabschluss buchen | 1 |
| UC-309 | Auslagenerstattung: Mitglied reicht Auslage mit Belegfoto, Zweck und Kostenstelle ein; Freigabe durch Budgetverantwortliche, Auszahlung per Überweisung oder aus der Barkasse | Mitglied | Status „erstattet“ an Einreichende melden | 1 |
| UC-310 | Beitrag berechnet sich aus Alter, Status (z. B. berufstätig, Schüler/in, Studium, Ausbildung, Freiwilligendienst, ohne Einkommen, Rente) und genutzten Sparten; Interessent sieht den Beitrag schon im Online-Antrag | System | Nachweis für Ermäßigung anfordern | 1 |
| UC-311 | Nutzungsabhängiger Zusatzbeitrag je besuchter Probe/Training („Dirigentenabgabe“, Hallengeld): Betrag ergibt sich aus der erfassten Anwesenheit (FA-703) und wird mit dem nächsten Beitragslauf eingezogen | System / Kassenwart | Abrechnung je Mitglied vor dem Einzug ankündigen | 1 |
## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-301 | Beitragsmodell: Gruppen, Staffeln nach Alter/Status, Abteilungszusatzbeiträge, Aufnahmegebühr, anteilige Beiträge, Familienrabatt, Ermäßigung auf Antrag (z. B. Bildung und Teilhabe ⚑) | Muss | 1 |
| FA-302 | SEPA-Lastschrift (pain.008) mit Mandatsverwaltung, Pre-Notification-Frist, Erst-/Folgelastschrift; Überweisung mit GiroCode | Muss | 1 |
| FA-303 | Buchhaltung als Einnahmen-Überschuss-Rechnung mit den vier Sphären (ideeller Bereich, Vermögensverwaltung, Zweckbetrieb, wirtschaftlicher Geschäftsbetrieb), Kostenstellen je Abteilung, GoBD-konform (unveränderlich, Storno statt Löschen) | Muss | 1 |
| FA-304 | Freibetragsüberwachung Übungsleiter- und Ehrenamtspauschale je Person und Jahr (Beträge als Regel ⚑) | Muss | 2 |
| FA-305 | Budget je Abteilung mit Ist-Vergleich; Abteilungsleitung sieht nur ihre Kostenstelle | Soll | 2 |
| FA-306 | DATEV-Export und Jahresabschluss-Bericht für die Versammlung | Soll | 2 |
| FA-307 | Wirtschaftlicher Geschäftsbetrieb: Umsatzgrenze überwachen, Hinweis an Vorstand (Grenzen als Regel ⚑) | Soll | 2 |
| FA-308 | Kassenbuch je Barkasse: fortlaufend nummeriert, unveränderlich (Storno statt Löschen), Bestand nie negativ, Kassensturz mit Stückelung, Übergabe zwischen Kassenführenden mit Gegenzeichnung, Übernahme in die Buchhaltung mit Sphäre und Kostenstelle (GoBD ⚑) | Muss | 1 |
| FA-309 | Auslagenerstattung: Einreichung am Handy (Foto, Betrag, Zweck, Kostenstelle, Bankverbindung aus Stammdaten), Vier-Augen-Freigabe ohne Selbstfreigabe, Auszahlung als Sammelüberweisung (pain.001) oder bar mit Kassenbuchung, Beleg bleibt an der Buchung; Verzicht auf Erstattung als Aufwandsspende möglich (Modul 21) | Muss | 1 |
| FA-310 | Beitragsregelwerk aus drei Bausteinen: Grundbeitrag nach Altersstufe (Stichtag aus Beitragsordnung, z. B. 1.1. oder Geburtstag), Statusermäßigung mit Nachweis und Ablaufdatum (Wiedervorlage, ohne Nachweis zurück auf Normalbeitrag nach Ankündigung), Spartenbeiträge je genutzter Sparte (auch mehrere, mit Höchstbetrag); dazu Familienhöchstbetrag und Härtefall. Alle Sätze bitemporal mit Gültigkeit; Wechsel durch Geburtstag, Statusende oder Spartenwechsel wirken automatisch zum nächsten Abrechnungszeitraum und werden angekündigt. Beitragsrechner im Online-Antrag und in der App; Grund der Ermäßigung sieht nur die Kasse (Q-26) | Muss | 1 |
| FA-311 | Anwesenheitsabhängige Beiträge: Satz je Termin und Gruppe/Ensemble (bitemporal), Höchstbetrag je Monat/Jahr, Befreiungen (z. B. Jugend, Inklusion, Ehrenamt, Härtefall, diskret nach Q-26); Grundlage nur die von der Leitung bestätigte Anwesenheit, Korrekturen nachträglich mit Grund; Einzelaufstellung für das Mitglied in der App; optional zweckgebunden an eine Kostenstelle (z. B. Dirigentenhonorar, Modul 19) | Muss | 1 |
