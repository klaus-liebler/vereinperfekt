# Modul 3 – Beiträge und Finanzen

Modul 3 der [Anforderungen](../README.md). Anwendungsfälle (UC-3nn) und funktionale Anforderungen (FA-3nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-301 | ⏳ Kassenwart startet Beitragslauf als Trockenlauf, prüft Abweichungen und gibt im Vier-Augen-Prinzip frei | Kassenwart | SEPA-Datei erzeugen und Vorabinformation versenden | 1 |
| UC-302 | Kontoauszug (CAMT) einlesen; Zahlungen werden Forderungen vorgeschlagen, Mensch bestätigt | Kassenwart | Rücklastschriften bearbeiten | 1 |
| UC-303 | Rücklastschrift: Gebühr belasten, Mitglied informieren, Mahnstufe. Umgesetzt 20.12.2026: freundliche Erinnerung mit neuer Frist an Zahlende und Vertretungen (Stufe = Anzahl), Kosten der Bank auf Wunsch als eigene Forderung, höchstens der berechnete Betrag ⚑; sie werden nie vom zurückgegebenen Konto eingezogen | System | Zahlungserinnerung prüfen | 1 |
| UC-304 | Beleg fotografieren (Handy) und Auslage einreichen, Abteilungsleitung gibt frei | Mitglied | Erstattung anweisen | 1 |
| UC-305 | Spenden und Zuwendungsbestätigungen – ausgebaut in [Modul 21](21-spenden-zuwendungsbestaetigungen-und-dank.md) | Kassenwart | Dankesbrief | 1 |
| UC-306 | Kassenprüfung des Geschäftsjahres – ausgebaut in [Modul 22](22-kassenpruefung.md) | Kassenprüfung | Prüfbericht für die Versammlung | 1 |
| UC-307 | Vergütung der Trainer – ausgebaut in [Modul 19](19-verguetung-und-abrechnung-fuer-trainer.md) | Kassenwart | Auszahlung anweisen | 2 |
| UC-308 | ✅ Kassenbuch für Barkassen (Vereinskasse, Abteilungskassen, Turnier-/Abendkasse): Ein- und Auszahlungen mit Beleg erfassen, Kassenbestand laufend, Kassensturz mit Zählprotokoll, Übergabe mit Gegenzeichnung, eigene Kassen je Abteilung (30.12.2026) | Kassenwart / Kassenführende | Differenz klären, Tagesabschluss buchen | 1 |
| UC-309 | Auslagenerstattung: Mitglied reicht Auslage mit Belegfoto, Zweck und Kostenstelle ein; Freigabe durch Budgetverantwortliche, Auszahlung per Überweisung oder aus der Barkasse | Mitglied | Status „erstattet“ an Einreichende melden | 1 |
| UC-310 | ✅ Beitrag berechnet sich aus Alter, Status (z. B. berufstätig, Schüler/in, Studium, Ausbildung, Freiwilligendienst, ohne Einkommen, Rente) und genutzten Sparten; Interessent sieht den Beitrag schon im Online-Antrag (30.12.2026) ; 30 Tage vor dem Ablauf eines Nachweises bekommen Mitglied bzw. Eltern einmal Post, der Grund steht nicht im Betreff (Q-26); die Kasse sieht die nächsten 60 Tage unter „Beitragsordnung“ (30.12.2026) | System | Nachweis für Ermäßigung anfordern | 1 |
| UC-311 | ✅ Nutzungsabhängiger Zusatzbeitrag je besuchter Probe/Training („Dirigentenabgabe“, Hallengeld): Betrag ergibt sich aus der erfassten Anwesenheit (FA-703) und wird nach dem Quartal in einem eigenen Beitragslauf gefordert | System / Kassenwart | Abrechnung je Mitglied vor dem Einzug ankündigen | 1 |
| UC-312 | ✅ Jahresplan aufstellen: aus dem Vorjahr oder leer beginnen, Abteilungsleitungen ergänzen ihre Posten, Festlegen mit Beschluss, später Nachtrag | Kassenwart / Abteilungsleitung | Finanzcockpit öffnen | 2 |
| UC-313 | ✅ Finanzcockpit: sehen, was geplant, geflossen und vorgemerkt ist, nach Abteilung, Kategorie oder Bereich zusammenfassen und zu den Beträgen dahinter springen | Kassenwart / Vorstand / Abteilungsleitung | Betrag vormerken, Nachtrag entwerfen | 2 |
| UC-314 | ✅ Auszahlung eines Zahlungsanbieters oder Kartengeräts auf dem Kontoauszug den Zahlungen zuordnen, aus denen sie besteht; die einbehaltene Gebühr wird als Ausgabe gebucht | Kassenwart | Kontoauszug | 2 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-301 | Beitragsmodell: Gruppen, Staffeln nach Alter/Status, Abteilungszusatzbeiträge, Aufnahmegebühr, anteilige Beiträge, Familienrabatt, Ermäßigung auf Antrag (z. B. Bildung und Teilhabe ⚑) | Muss | 1 |
| FA-302 | SEPA-Lastschrift (pain.008) mit Mandatsverwaltung, Pre-Notification-Frist, Erst-/Folgelastschrift; Überweisung mit GiroCode | Muss | 1 |
| FA-303 | ⏳ Buchhaltung als Einnahmen-Überschuss-Rechnung mit den vier Sphären (ideeller Bereich, Vermögensverwaltung, Zweckbetrieb, wirtschaftlicher Geschäftsbetrieb), Kostenstellen je Abteilung, GoBD-konform (unveränderlich, Storno statt Löschen) | Muss | 1 |
| FA-304 | Freibetragsüberwachung Übungsleiter- und Ehrenamtspauschale je Person und Jahr (Beträge als Regel ⚑) | Muss | 2 |
| FA-305 | Budget je Abteilung und Kategorie mit Ist-Vergleich ✅ (22.12.2026; je Veranstaltung siehe FA-321): Geplantes, Geflossenes, Vorgemerktes, Rest und Voraussicht, filterbar; Abteilungsleitung sieht nur ihre Kostenstelle | Soll | 2 |
| FA-306 | DATEV-Export und Jahresabschluss-Bericht für die Versammlung | Soll | 2 |
| FA-307 | Wirtschaftlicher Geschäftsbetrieb: Umsatzgrenze überwachen, Hinweis an Vorstand (Grenzen als Regel ⚑) | Soll | 2 |
| FA-308 | ✅ Kassenbuch je Barkasse: fortlaufend nummeriert, unveränderlich (Storno statt Löschen), Bestand nie negativ, Kassensturz mit Stückelung, Übergabe zwischen Kassenführenden mit Gegenzeichnung, Übernahme in die Buchhaltung mit Sphäre und Kostenstelle (GoBD ⚑) | Muss | 1 |
| FA-309 | Auslagenerstattung ✅ (22.12.2026, Verzicht als Aufwandsspende 23.12.2026 ⚑ prüfen): Einreichung am Handy (Foto, Betrag, Zweck, Kostenstelle, Bankverbindung aus Stammdaten), Vier-Augen-Freigabe ohne Selbstfreigabe, Auszahlung als Sammelüberweisung (pain.001) oder bar mit Kassenbuchung, Beleg bleibt an der Buchung; Verzicht auf Erstattung als Aufwandsspende möglich (Modul 21) | Muss | 1 |
| FA-310 | Beitragsregelwerk aus drei Bausteinen: Grundbeitrag nach Altersstufe (Stichtag aus Beitragsordnung, z. B. 1.1. oder Geburtstag), Statusermäßigung mit Nachweis und Ablaufdatum (Wiedervorlage, ohne Nachweis zurück auf Normalbeitrag nach Ankündigung), Spartenbeiträge je genutzter Sparte (auch mehrere, mit Höchstbetrag); dazu Familienhöchstbetrag und Härtefall. Alle Sätze bitemporal mit Gültigkeit; Wechsel durch Geburtstag, Statusende oder Spartenwechsel wirken automatisch zum nächsten Abrechnungszeitraum und werden angekündigt. Beitragsrechner im Online-Antrag und in der App; Grund der Ermäßigung sieht nur die Kasse (Q-26) | Muss | 1 |
| FA-311 | ✅ (23.12.2026) Anwesenheitsabhängige Beiträge: Satz je Termin und Gruppe/Ensemble (bitemporal), Höchstbetrag je Monat/Jahr, Befreiungen (z. B. Jugend, Inklusion, Ehrenamt, Härtefall, diskret nach Q-26); Grundlage nur die von der Leitung bestätigte Anwesenheit, Korrekturen nachträglich mit Grund; Einzelaufstellung für das Mitglied in der App; die Einnahme zählt zur Kostenstelle der Gruppe (z. B. Dirigentenhonorar, Modul 19) | Muss | 1 |
| FA-312 | **Zahlungsschnittstelle** (Klaus, 20.12.2026): ein schmaler Port `IZahlungsanbieter`, alles Anbietereigene steckt im Adapter. (1) Zahlung anlegen mit Betrag, Zweck, Rückkehradresse und Idempotenzschlüssel; (2) Status melden lassen und abfragen; (3) ganz oder teilweise erstatten; (4) Auskunft, welche Zahlarten der Adapter für welchen Zweck kann (Beitrag, Ticket, Startgeld, Shop, Spende; einmalig oder wiederkehrend). Ein neuer Anbieter ändert keinen Fachcode | Muss | 1 |
| FA-313 | **Zahlungsstatus:** Eine Meldung des Anbieters (Webhook) ist nur der Anstoß. Die Signatur wird geprüft, soweit der Anbieter eine mitschickt; Betrag und Status holt das System immer selbst beim Anbieter. Jede Meldung wird höchstens einmal wirksam, auch doppelt oder in falscher Reihenfolge. Ein regelmäßiger Abgleich findet verlorene Meldungen. Die Rückkehr auf die Seite gilt nie als Zahlungsbeleg | Muss | 2 |
| FA-314 | **Freischaltung im Vereinsprofil:** Der Verein schaltet Adapter und Zahlarten je Zweck ein, mit Hinweis auf Gebühren. Zugangsdaten stehen nur in der Konfiguration des Servers, nie im Repository und nie in der Oberfläche. In der Entwicklung läuft ein Mock ohne echte Zahlung | Muss | 1 |
| FA-315 | **Adapter zum Start ohne Dienstleister:** SEPA-Lastschrift als pain.008-Datei (Mandat mit Mandatsreferenz, Gläubiger-ID, Vorankündigung; FA-302) und Überweisung mit GiroCode (EPC-QR). Bestätigt wird von Hand, später über den Kontoauszug (CAMT.053, UC-302) | Muss | 1 |
| FA-316 | **Erster Online-Adapter ist Mollie** (Klaus, 20.12.2026; PayPal über das verknüpfte PayPal-Konto des Vereins, Karte, Apple Pay, Google Pay, Wero). Stripe ist nur eine mögliche spätere Alternative. Gebühren und Datenschutz: siehe „Stand der Recherche zu Mollie“ | Muss | 2 |
| FA-317 | **SEPA-Mandat online erteilen** durch die zahlende Person, nur nach Freischaltung je Verein (Vorgabe aus; Zustimmung der Bank ⚑) | Soll | 2 |
| FA-318 | **Kategorien und Barkassen umbenennen** (22.12.2026) ✅: Die Kasse benennt Buchungskategorien (im Aktionsmenü der Zeile) und Barkassen (oben auf der Kassenseite) um. Der Name bleibt im Bereich bzw. unter den offenen Kassen eindeutig, gilt auch für alte Buchungen; der alte Name steht im Vorgang. Die Sphäre einer Kategorie ändert sich nie | Muss | 1 |
| FA-319 | **Jahresplan in Fassungen** (Klaus, 22.12.2026) ✅: Entwurf, festgelegter Plan und Nachträge je Kalenderjahr. Eine festgelegte Fassung ändert sich nie und nennt ihren Beschluss; der Nachtrag zeigt, was gegenüber der letzten Fassung neu, geändert oder weggefallen ist | Soll | 2 |
| FA-320 | **Vormerkungen** (22.12.2026) ✅: zugesagtes, noch nicht geflossenes Geld mit Betrag, Tag, Kategorie und Abteilung. Sie endet mit der Buchung oder wenn der Betrag entfällt. Freigegebene, noch nicht gebuchte Auslagen (FA-309) zählen von selbst dazu | Soll | 2 |
| FA-321 | **Budget je Veranstaltung** (30.12.2026) ✅: Posten im Jahresplan, Vormerkungen, Buchungen und Auslagen nennen auf Wunsch die Veranstaltung. Das Finanzcockpit filtert und fasst danach zusammen, die Seite der Veranstaltung zeigt Einnahmen und Ausgaben gegen den Plan. Eintritt und Startgeld gehören von selbst dazu | Soll | 2 |
| FA-322 | **Geldtransit** (30.12.2026) ✅: Online und am Kartengerät Bezahltes zählt am Tag der Zahlung als Einnahme und gilt als unterwegs, bis die Auszahlung auf dem Vereinskonto ankommt. Die Auszahlung wird zugeordnet und nicht noch einmal gebucht; was der Anbieter einbehält, ist eine eigene Ausgabe | Muss | 2 |
| FA-323 | **Erstattung und Rückbuchung online** (30.12.2026) ✅: Die Kasse erstattet eine Online-Zahlung ganz oder teilweise über den Anbieter. Was beim Anbieter selbst erstattet oder von der zahlenden Person zurückgeholt wurde, wird von selbst übernommen, genau einmal; die Forderung ist dann wieder offen | Soll | 2 |
| FA-324 | **Nachberechnung** (30.12.2026) ✅: Ändert sich nach der Abrechnung etwas rückwirkend (Austritt, Abteilung, Status, Ermäßigung, Satz, Haushalt), fordert oder verrechnet der nächste Beitragslauf den Unterschied; Storno und neue Abrechnung sind dafür nicht mehr nötig | Muss | 1 |

## Regeln zum Beitrag je Termin (UC-311, FA-311, umgesetzt 23.12.2026)

- **Regel je Gruppe** (`/finanzen/terminbeitraege`): Betrag je besuchtem Termin, Altersgrenze (Alter am ersten Tag des Quartals), Höchstbetrag je Person im Monat und im Jahr.
  Sie gilt ab dem Beginn eines Quartals, nie für vergangene. Die Grundlage in Satzung oder Beitragsordnung prüft der Verein ⚑.
- **Was zählt:** Termine, an denen jemand als Mitglied der Gruppe „da“ eingetragen ist. Begleitung, Leitung und Gäste zahlen nichts. Termine ohne eingetragene Anwesenheit
  nennt die Seite, sie werden nicht mitgerechnet.
- **Abrechnung je Quartal** (Klaus, 23.12.2026) nach dessen Ende, als eigener Beitragslauf mit Vorschau, Freigabe durch eine zweite Person und Ankündigung per Mail. Beide Läufe lassen sich zusammen einziehen,
  wenn sie zur selben Zeit fällig sind. Nicht jährlich, weil die Anwesenheit nach einem Jahr gelöscht wird und Termine sonst vor der Abrechnung verschwänden.
- **Einzelaufstellung:** Jede Position nennt die Tage. Sie ist der Beleg und bleibt, wenn die Anwesenheit gelöscht ist. Unter „Meine Beiträge“ sehen Mitglieder und Eltern
  auch die noch nicht abgerechneten Termine.
- **Befreiung** je Person mit Zeitraum, wie bei den Pflichtstunden nur mit den Gründen „Ehrenamt“ und „persönlich“; sehen kann sie nur die Kasse (Q-26). Ermäßigungen der Beitragsordnung gelten hier nicht.
- **Korrektur:** Ändert die Leitung die Anwesenheit nach der Abrechnung, erfährt sie, dass schon abgerechnet ist, und die Kasse sieht die Person in der Vorschau. Der Betrag ändert sich
  erst durch Storno mit Grund und neue Abrechnung.
- **Steuer:** Die Einnahme zählt zu den Mitgliedsbeiträgen im ideellen Bereich und steht nicht in Zuwendungsbestätigungen ⚑ prüfen.

## Regeln zu Jahresplan und Finanzcockpit (umgesetzt 22.12.2026)

- **Posten** (`/finanzen/plan`): ein Betrag im Jahr je Kategorie und Abteilung, getrennt nach Einnahme und Ausgabe. Ohne Abteilung gilt er für den ganzen Verein. Gruppen
  zählen zu ihrer Abteilung. Beiträge, Pflichtstunden und Startgelder auf Rechnungen lassen sich ebenfalls planen, obwohl sie nicht gebucht werden.
- **Wer:** Vorstand, Geschäftsführung und Kasse planen alles und legen fest. Die Abteilungsleitung sieht und ändert im Entwurf nur die Posten ihrer Abteilung.
- **Festlegen** geht nur mit einem Beschluss. Bis dahin rechnet das Cockpit mit der zuletzt festgelegten Fassung; gibt es noch keine, mit dem Entwurf, und sagt das dazu.
- **Der Plan sperrt nichts:** Ein überschrittener Posten wird gezeigt, die Buchung bleibt möglich. Eine Mitteilung bei Überschreitung gibt es noch nicht.
- **Geflossen** ist dasselbe wie unter „Einnahmen und Ausgaben“: Beide Seiten rechnen mit demselben Geldfluss. Ein Storno mindert die Seite, auf der die Buchung stand.
- **Voraussicht:** Je Posten das Geplante oder, wenn mehr geflossen und vorgemerkt ist, dieses. In vergangenen Jahren zählt nur das Geflossene.
- **Bewegungen** (`/finanzen/bewegungen`): Buchungen einzeln, Zahlungen auf Rechnungen je Monat zusammengefasst und ohne Namen. Zur einzelnen Buchung springt nur, wer Buchungen sehen darf.
- **Vormerkungen** überfälliger Tage zählen weiter im laufenden Jahr. Wird die zugeordnete Buchung storniert, ist die Vormerkung wieder offen.
- **Veranstaltung** (FA-321): eine freiwillige Angabe neben Kategorie und Abteilung, kein eigener Plan. Wer sie wählt, bekommt deren Abteilung vorgeschlagen. Zur Wahl stehen
  keine abgesagten Veranstaltungen, keine Sitzungen von Gremien und keine Versammlung, zu der noch nicht eingeladen ist.
- **Ohne eigenen Posten** zählt das Geld einer Veranstaltung gegen den allgemeinen Posten derselben Kategorie und Abteilung, sonst käme es in der Voraussicht obendrauf.
- **Eintritt und Startgeld** zählen zur Veranstaltung und zu der Abteilung, die sie verantwortet, ohne dass jemand etwas zuordnet.
- **Neues Jahr:** Ein Entwurf aus dem Vorjahr überträgt die Beträge auf die Veranstaltung, die aus der alten dupliziert wurde. Gibt es noch keine, gehen sie im allgemeinen Posten auf.
- **Auslagen** lassen sich statt für eine Abteilung für eine Veranstaltung einreichen; freigeben muss die Einheit, die sie verantwortet.
- Plan und Cockpit gelten je Kalenderjahr. Die Seite der Veranstaltung zählt die Jahre davor und danach mit, denn für ein Fest im Februar fließt schon im Herbst Geld.
- Rechnen und Oberfläche kommen aus coreperfect (`CorePerfect.Planung`, WK-1117).

## Regeln zu Auslagen (umgesetzt 22.12.2026)

- **Einreichen** (`/auslagen`) kann jede angemeldete Person, auch Eltern: Beleg fotografieren oder als PDF anhängen, Betrag, Zweck, Tag, Abteilung oder Gruppe.
  Fotos verlieren Aufnahmeort und Gerätedaten. Regeln und Oberfläche kommen aus coreperfect (`CorePerfect.Auslagen`, WK-1116).
- **Freigeben** (`/auslagen/freigabe`): Abteilungsleitung für die eigene Abteilung und alles darunter, Vorstand und Geschäftsführung für alle; nie die eigene. Zurückgeben
  nur mit Grund, die einreichende Person bekommt ihn per Mail oder Mitteilung.
- **Erstatten** (`/finanzen/verguetung/auszahlung`): zusammen mit den Abrechnungen in einer Überweisungsdatei oder bar aus einer Barkasse. Jede Auslage wird einzeln
  gebucht. Ein Storno macht die Auslage wieder offen.
- **Verzichten und spenden** (FA-2103 ⚑ prüfen): nur, wenn der Verein eingetragen hat, woraus sich der Anspruch auf Erstattung ergibt und seit wann, der Kauf danach
  lag und höchstens drei Monate her ist. Die Freigabe durch eine zweite Person bleibt. Die Kasse bucht dann Ausgabe und Spende in gleicher Höhe am Tag des
  Verzichts, ohne Geldfluss; ein Storno der einen nimmt die andere mit. Ein Jahr lässt sich erst abschließen, wenn seine Verzichte gebucht sind.
- **Beleg:** eine Datei an einer Stelle (`Buchungsbeleg`), erreichbar über die Auslage und über deren Buchung, auch für die Kassenprüfung.
- Bankverbindung ist dasselbe Konto wie für die Vergütung (`Auszahlungskonto`); ohne Konto geht nur bar.

## Regeln zu Zahlungen (geplant)

- **Wiederkehrende Beiträge laufen über SEPA-Lastschrift**, nicht über Wero oder einen Online-Dienst.
- **Eine Zahlung, eine Forderung, ein Beleg:** Das Fachmodul (Beitrag, Ticket, Shop) kennt nur die Forderung. Zahlung und Erstattung sind Ereignisse
  daran, Gebühren des Anbieters eine eigene Buchung. Kartendaten speichert das System nie; sie werden nur auf der Seite des Anbieters eingegeben.
- **Niemand wird ausgeschlossen** (Q-21, Q-26): Zu jeder Online-Zahlart gibt es einen Weg ohne Kundenkonto beim Anbieter, z. B. Überweisung oder bar.
- **Stand der Recherche zu Mollie, 20.12.2026, ⚑ vor dem Einsatz prüfen:** Mollie sieht sich laut eigener Hilfe als eigenständiger Verantwortlicher, nicht als
  Auftragsverarbeiter. Dann braucht es keinen Vertrag zur Auftragsverarbeitung, aber einen Hinweis im Datenschutzhinweis des Vereins. Gebühren laut einer Fachseite
  (onlinemarktplatz.de, Dezember 2025, nicht bei Mollie selbst geprüft): keine Grundgebühr, Privatkarten aus der EU etwa 1,8 % + 0,25 €, SEPA-Lastschrift 0,35 €; bei
  PayPal kommen dessen eigene Gebühren dazu.
- **Stand der Recherche zu Wero, 20.12.2026, ⚑ vor dem Einsatz prüfen:** Bei Mollie ist Wero in Deutschland noch Beta und wird über den Support
  freigeschaltet; nur Euro, nicht wiederkehrend, Erstattung bis 730 Tage, Rückbuchung bis 120 Tage. Bei Stripe ist Wero für Deutschland eine Vorschau,
  ebenfalls nicht wiederkehrend, und die Bedingungen schließen Crowdfunding auf Spendenbasis aus. Für Spenden und Fundraising (Module 21 und 24)
  bietet das System Wero über Stripe deshalb nicht an; das gehört in die Auskunft des Adapters nach FA-312.

## Regeln zum Beitragslauf (umgesetzt 20.12.2026)

- **Beitragsordnung** (`/finanzen/beitragsordnung`): Jahresbeträge je Einheit, Mitgliedsstatus und Altersstufe. Beim Verein ist der Satz der
  Grundbeitrag, bei einer Abteilung oder Gruppe der Zusatzbeitrag. Dazu Einzug jährlich, halbjährlich oder vierteljährlich, Aufnahmegebühr,
  Höchstbetrag für alle Abteilungen einer Person und Höchstbetrag je Familie (gleicher Haushalt, ab zwei Mitgliedern).
- **Stichtag** ist der erste Tag des Zeitraums, bei späterem Eintritt der Eintrittstag. Geburtstag, Statusende und Wechsel der Abteilung wirken
  deshalb zum nächsten Zeitraum. Bei Ein- und Austritt zählen angefangene Monate, umstellbar auf den ganzen Zeitraum.
- **Familie** ist, wer am Stichtag seine Hauptwohnung im selben Haushalt hat (FA-236); ein zweites Zuhause zählt nicht, niemand zählt doppelt. Heirat, Trennung und Umzug wirken ab dem nächsten Zeitraum. Beispiel mit
  120 € Familienhöchstbetrag im Halbjahr: Zwei Erwachsene (je 60 €) und ein Kind (30 €) heiraten am 15. März. Das erste Halbjahr bleibt bei 150 €, ab Juli sind es 120 €. Bei einer Heirat bis zum 1. Januar gelten die 120 € sofort; wird
  sie erst nach dem Lauf gemeldet, verrechnet der nächste den Unterschied (FA-324). Hat jemand am Stichtag noch gar keinen Haushalt, zählt der erste danach im Zeitraum.
- **Zahler und Mandate** ändert ein neuer Haushalt nicht: Erwachsene zahlen weiter selbst, der Höchstbetrag verteilt sich auf sie. Die Akte schlägt vor, das zu prüfen.
- **Reihenfolge:** Grundbeitrag, Abteilungen, deren Höchstbetrag, Aufnahmegebühr, Ermäßigung auf die gewählten Teile, zuletzt der
  Familienhöchstbetrag ohne Aufnahmegebühr. Der Familienabzug wird im Verhältnis verteilt, auf den Cent genau.
- **Ermäßigung** hat ein Ablaufdatum (nur Rente darf ohne). Danach gilt der normale Beitrag, und der Trockenlauf weist darauf hin. Der Prozentsatz
  steht in der Beitragsordnung, beim Härtefall an der Person. Den Grund sieht nur die Kasse (Q-26); Lauf und Forderung nennen nur „Ermäßigung“.
- **Wofür eine Ermäßigung gilt** (Klaus, 20.12.2026), legt der Verein je Grund und ab einem Datum fest: Grundbeitrag, Abteilungen und Gruppen,
  Aufnahmegebühr. Vorgabe ist der ganze Beitrag. Das gilt auch für den Härtefall. Spätere Zusatzbeiträge (FA-311) kommen als weiterer Teil dazu.
- **Wer zahlt:** Erwachsene selbst, für Minderjährige eine Person mit der Befugnis „Zahlung“, zuerst aus demselben Haushalt. Die Kasse kann eine andere
  Person eintragen. Je zahlende Person entsteht eine Forderung für die ganze Familie.
- **Trockenlauf** rechnet, ohne zu speichern, und nennt jedes Mitglied, für das nichts gefordert werden kann (Geburtsdatum, Satz oder Zahler fehlt).
- **Vier Augen:** Die Kasse legt vor, eine andere Person aus Vorstand, Geschäftsführung oder Kasse gibt frei. Hat sich seit dem Ansehen etwas
  geändert, lehnt das System ab und zeigt die neue Berechnung.
- **Nachlauf und Nachberechnung** (FA-324): Wer im Zeitraum schon eine gültige Forderung hat, wird neu gerechnet; gefordert wird nur der Unterschied, als eigene Position „…, Nachberechnung 1. Halbjahr 2026“.
  Der Grund steht nirgends (Q-26), in der Vorschau sieht die Kasse Person und Betrag. Geprüft werden auch frühere Zeiträume bis zum Beginn des Vorjahres ⚑ prüfen (Verjährung, Beitragsordnung), dort nur, wer damals abgerechnet ist.
- **Guthaben:** Überwiegt der Abzug, entsteht keine Forderung. Die Vorschau nennt das Guthaben, und jeder weitere Lauf rechnet es von selbst an, solange es offen ist. Kommt keine Forderung mehr (Austritt),
  erstattet die Kasse und storniert die alte Forderung. Eine Nachberechnung geht an die Person, die den Zeitraum bezahlt hat, auch wenn heute jemand anders zahlt.
- Hat der Verein inzwischen die Länge des Zeitraums geändert, bleibt es beim Geforderten. Pflichtstunden und Beiträge je Termin korrigiert die Kasse weiter mit Storno und neuer Abrechnung.
- **Beitrag im Online-Antrag** (UC-310): Nach Geburtsdatum und Auswahl zeigt das Formular Jahresbeitrag mit Zusammensetzung, Aufnahmegebühr, Beiträge je Termin und den Familienhöchstbetrag. Nach dem Grund einer
  Ermäßigung wird nicht gefragt; alle Gründe stehen mit ihrem Beitrag dabei, für Härtefälle ein Hinweis auf das vertrauliche Gespräch (Q-26). Den Nachweis nimmt die Kasse nach der Aufnahme entgegen.

## Regeln zu Mandat und Einzug (umgesetzt 20.12.2026)

- **Vereinskonto** (`/finanzen/konto`): Kontoinhaber, IBAN, Gläubiger-ID, Vorlauf der Ankündigung (Vorgabe 14 Tage ⚑). Ohne Gläubiger-ID wird nur um
  Überweisung gebeten. Ein Beitragslauf kann nicht früher fällig werden, als die Ankündigung es zulässt.
- **Mandat:** höchstens eines je zahlender Person, eingetragen von der Kasse nach dem unterschriebenen Vordruck. Eine neue Bankverbindung ist ein neues
  Mandat. Nach 36 Monaten ohne Nutzung gilt es nicht mehr. Die IBAN sieht nur die Kasse vollständig; Mails und Listen zeigen die letzten vier Stellen.
- **Vorankündigung:** Mit der Freigabe des Beitragslaufs geht an jede zahlende Person eine Mail mit der Aufstellung: entweder Einzugstag, Konto,
  Mandatsreferenz und Gläubiger-ID oder die Bitte um Überweisung. Kam das Mandat erst danach, kündigt der Einzug selbst an und hält den Vorlauf ein.
  Wer keine Mailadresse hat, wird der Kasse als Anzahl gemeldet.
- **Einzug** (`/finanzen/einzug`): eine Datei pain.008.001.08 je Bankgeschäftstag (T2-Kalender), Erst- und Folgelastschriften getrennt. Die Datei wird bei
  jedem Abruf gleich erzeugt und nicht gespeichert. ⚑ Vor dem ersten echten Einzug mit dem Prüfprogramm der Hausbank testen.
- **Buchen von Hand:** Gutschrift des ganzen Einzugs, einzelne Rücklastschrift, Überweisung, Barzahlung, Erstattung. Nach einer Rücklastschrift wird mit
  demselben Mandat nicht noch einmal versucht, diese Forderung einzuziehen. Eine Forderung mit Zahlung oder laufendem Einzug lässt sich nicht stornieren.

## Regeln zu „Meine Beiträge“ und Online-Zahlung (umgesetzt 20.12.2026)

- **Meine Beiträge** (`/beitraege`): Wer zahlt, sieht seine Forderungen mit Aufstellung. Kommt der Einzug von selbst, steht nur das da. Sonst gibt es
  Bankdaten und GiroCode (EPC069-12) mit Betrag und Verwendungszweck, dazu den Hinweis auf die Kasse, wenn der Betrag gerade nicht passt (Q-26).
- **Freischaltung** auf der Seite Vereinskonto: je Zweck und Zahlart, Vorgabe aus. Angeboten wird nur, was der eingerichtete Adapter kann.
- **Ablauf:** Erst wird die Zahlung bei uns angelegt, dann beim Anbieter mit ihrer Id als Idempotenzschlüssel. Bei der Rückkehr und alle zehn Minuten
  fragt das System den Stand ab. Gebucht wird genau einmal und nur der Betrag, den der Anbieter nennt. Ein zweiter Klick führt zur selben Zahlung.
- **Keine doppelte Zahlung:** Solange eine Online-Zahlung läuft, wird die Forderung nicht eingezogen und nicht storniert; während eines Einzugs lässt
  sich nicht online zahlen.
- **Erstattung** ganz oder in Teilen über den Anbieter, höchstens das Gezahlte: „Online-Zahlung erstatten“ im Aktionsmenü unter `/finanzen/offen`, bezahlte vorher einblenden.
  Der Schlüssel verhindert eine doppelte Erstattung nach einem Abbruch, bei Mollie aber nur eine Stunde lang. Deshalb wird vorher beim Anbieter nachgesehen und
  Fremdes zuerst gebucht. Wird alles erstattet, lässt sich die Forderung im selben Schritt mit Grund stornieren, sonst wäre sie wieder offen.
- **Rückbuchung** (FA-323): Meldet der Anbieter etwas oder findet es der tägliche Abgleich der letzten 180 Tage (Fristen je Zahlart ⚑ prüfen), wird der Unterschied zu unserem
  Stand gebucht: Rückbuchung, Erstattung im Konto des Anbieters, aber auch eine gescheiterte Erstattung oder aufgehobene Rückbuchung mit Plus. Gebühren
  des Anbieters dafür zeigt erst die Auszahlung (FA-322). Die Kasse findet auf „Heute“ einen Hinweis mit den Nummern, bis die Forderung bezahlt, angemahnt oder storniert ist. Karten und Startplätze bleiben gültig, bis die Leitung sie storniert.
- Bis zum Mollie-Adapter gibt es nur den Testanbieter, und nur in der Entwicklung. Meldungen des Anbieters (FA-313) kommen mit Mollie dazu.

## Regeln zum Kontoauszug (umgesetzt 20.12.2026)

- **Einlesen** (`/finanzen/auszug`): CAMT.053, einzeln oder als ZIP der Bank, höchstens 10 MB. Angenommen wird nur ein Auszug des Vereinskontos, dessen
  Anfangssaldo und Umsätze genau den Endsaldo ergeben. Vorgemerkte Umsätze zählen nicht. Passen die Salden zweier Auszüge nicht aneinander, weist die Seite
  auf den fehlenden Zeitraum hin.
- **Nichts doppelt:** Dieselbe Datei oder ein überlappender Zeitraum bringt keinen Umsatz zweimal. Umsätze werden nie geändert oder gelöscht.
- **Vorschläge** kommen aus festen Regeln, nicht aus KI. Eindeutig sind unsere Referenz aus der Lastschrift, die Summe eines Einzugs und die Nummer „RE…“ mit
  genauem Betrag. Nur diese lassen sich gesammelt bestätigen. Teilzahlung, zu viel Gezahltes und Treffer über Konto oder Name werden einzeln geprüft.
- **Schon von Hand eingetragen:** Der Umsatz wird mit der Zahlung verknüpft, nicht noch einmal gebucht.
- **Doppelt überwiesen:** Der zweite Eingang bekommt keinen Vorschlag und bleibt offen.
- **Rücklastschrift:** Die Forderung ist wieder offen. Gebühren der Bank bleiben als Rest für die Buchhaltung stehen.
- **Lösen:** Eine falsche Zuordnung wird durch eine Gegenzahlung aufgehoben. Lastschriften lassen sich hier nicht lösen.
- **Auszahlungen** von Zahlungsanbieter und Kartengerät (FA-322): „Auszahlung“ am Umsatz zeigt, was noch unterwegs ist, je Quelle und Tag, auf Wunsch einzeln. Vorgeschlagen
  werden ganze Tage von den ältesten an, wenn der Betrag genau aufgeht oder höchstens eine übliche Gebühr fehlt (bis 4 % und 0,50 € je Zahlung). Ohne Aufforderung
  geschieht das nur, wenn der Umsatz die Quelle nennt oder vom selben Gegenkonto schon eine Auszahlung kam. Bestätigt wird immer einzeln.
- **Gebühr:** Was gegenüber den Zahlungen fehlt, wird als Ausgabe gebucht, vorbelegt mit der letzten Gebühr, sonst „Bankgebühren“ ⚑ Sphäre mit der Steuerberatung prüfen.
  Kommt mehr an, bleibt der Rest offen, z. B. für Verkäufe außerhalb des Programms. Erstattungen und Rückbuchungen gehen mit Minus in die nächste Auszahlung ein.
- **Auszahlung lösen** hebt auch die Gebühr dazu auf; die Zahlungen bleiben und sind wieder unterwegs. Was am Jahresende unterwegs ist, nennen die Jahresübersicht und die
  Kassenprüfung. ⚑ Zuordnung zum Jahr der Zahlung statt der Auszahlung mit der Steuerberatung prüfen.
- **PayPal** führt das Programm als eigene Quelle, weil das Geld nach dem Stand der Recherche auf dem PayPal-Konto des Vereins ankommt ⚑ prüfen.
- Einlesen und zuordnen darf nur die Kasse; Vorstand, Geschäftsführung und Kassenprüfung lesen mit. ⚑ Aufbewahrungsfrist der Auszüge prüfen.

## Regeln zur Buchhaltung und Barkasse (umgesetzt 20.12.2026)

- **Sphäre kommt von der Kategorie** (`/finanzen/kategorien`) und lässt sich dort nie ändern, sonst änderten sich alte Jahre mit. Dieselbe Sache in zwei
  Sphären sind zwei Kategorien. Ein Vorrat üblicher Kategorien lässt sich anlegen ⚑ mit der Steuerberatung prüfen. Kostenstelle ist eine Abteilung oder
  Gruppe, freiwillig.
- **Kontoumsätze** werden beim Kontoauszug gebucht, auch auf mehrere Kategorien verteilt. Vorbelegt ist die letzte Buchung zum selben Gegenkonto.
- **Beiträge** werden nicht noch einmal gebucht: Gezahlte Beiträge zählen von selbst zum ideellen Bereich. Bankgebühren haben eine eigene Kategorie.
- **Storno statt Löschen:** Eine Gegenbuchung mit Grund hebt die Buchung auf, der Kontoumsatz ist danach wieder offen. Nummern laufen über den ganzen Verein.
- **Belege:** PDF oder Foto bis 5 MB, beliebig viele je Buchung, nicht löschbar.
- **Barkasse** (`/finanzen/kasse`): Bestand und Nummern werden aus Buchungen und bar gezahlten Beiträgen gerechnet. Das Kassenbuch läuft nur vorwärts, frühere
  Tage lassen sich nicht einfügen; der Bestand wird nie negativ. Bargeld vom oder aufs Konto wird beim Kontoauszug umgebucht und zählt nicht als Einnahme.
- **Kassensturz:** gezählt wird je Schein und Münze. Eine Differenz wird genannt, aber nicht von selbst gebucht.
- **Kassen der Abteilungen** (30.12.2026): Eine Barkasse gehört dem Verein oder einer Abteilung bzw. Gruppe. Das Amt „Kassenführung der Abteilung“ (Organigramm, zweiter Faktor)
  führt nur die Kassen der eigenen Einheit und der Einheiten darunter: buchen, zählen, übergeben, stornieren, Belege. Gebucht wird nur auf die eigene Abteilung. Andere Finanzen,
  Beiträge und das Anlegen von Kassen bleiben bei der Kasse des Vereins, ebenso das Storno einer Buchung, zu der eine Spende erfasst ist.
- **Übergabe mit Gegenzeichnung:** Die abgebende Person zählt und wählt, wer übernimmt; wählbar ist nur, wer die Kasse führen darf. Die andere Person sieht die Übergabe unter „Heute“
  und bestätigt sie mit ihrem eigenen Zugang oder lehnt mit Grund ab. Bis dahin ist die Kasse für Buchungen und Barzahlungen gesperrt. Die Seite nennt, wer die Kasse zuletzt übernommen hat.
- **Beleg beim Buchen:** In der Barkasse und beim Kontoauszug lässt sich der Beleg gleich fotografieren oder auswählen; Buchung und Beleg entstehen zusammen. Aus Fotos wird der Aufnahmeort entfernt.
- **Einnahmen und Ausgaben** (`/finanzen/jahr`): Kalenderjahr ⚑, nach dem Tag des Geldflusses, je Sphäre und Kategorie; dazu, was noch offen ist.
- Buchen darf nur die Kasse, in ihren Barkassen auch die Kassenführung der Abteilung; Vorstand, Geschäftsführung und Kassenprüfung lesen mit. Der Jahresabschluss (FA-2204) kommt mit Modul 22.

## Online-Mandat (entschieden 20.12.2026, noch nicht gebaut)

Mitglieder sollen ihr SEPA-Mandat später selbst online erteilen können (FA-317), aber erst, wenn die Bank des Vereins zugestimmt hat. Der Verein schaltet das im
Vereinsprofil ein: „Online-Mandate erlaubt, mit Bank abgestimmt“, Vorgabe aus. ⚑ Inkassovereinbarung und Nachweis der Erteilung prüfen. Bis dahin trägt die
Kasse unterschriebene Mandate ein.
