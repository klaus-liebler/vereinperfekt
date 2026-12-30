# Modul 25 – Vereinsshop: Fanartikel und Karten

Modul 25 der [Anforderungen](../README.md). Anwendungsfälle (UC-25nn) und funktionale Anforderungen (FA-25nn). Wunsch von Klaus
(19.12.2026): „Shop für Fanartikel und Karten für Veranstaltungen“. Karten mit Sitzplatz, Abendkasse und Einlass bleiben in
[Modul 15](15-kasse-tickets-und-platzreservierung.md); dieses Modul ist der gemeinsame Laden davor: ein Katalog, ein Warenkorb und eine
Kasse für Fanartikel, Vereinskleidung, Karten (Modul 15), Startplätze (Modul 23) und Spenden (Modul 21). Eingebunden wird er wie
der Mitgliedsantrag über den [Einbettungsbaustein](../../architektur.md#einbettung-in-vereinswebsites).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-2501 | Shopverantwortliche legt Artikel an: Fanartikel (Schal, Tasse, Aufkleber), Vereinskleidung mit Größen und Farben als Varianten, Bilder mit Alternativtext, Preis, Mitgliederpreis, Bestand | Shopverantwortliche | Artikel auf der Website veröffentlichen | 2 |
| UC-2502 | Besucher kauft auf der Vereinswebsite (eingebetteter Shop) Fanartikel und Karten in **einem** Warenkorb und bezahlt einmal | Gast / Mitglied | Abholung wählen oder Versand | 2 |
| UC-2503 | Mitglied bestellt in der App; Mitgliederpreis und Bezahlung per Lastschrift mit dem nächsten Beitragseinzug (SEPA-Mandat vorhanden) | Mitglied | Abholtermin beim nächsten Training/der nächsten Probe | 2 |
| UC-2504 | **Sammelbestellung** Vereinskleidung (Trikots, Trainingsanzüge, Konzertkleidung, T-Shirts zum Vereinsjubiläum): Bestellfenster mit Stichtag, Größentabelle, Beflockung mit Name und Nummer, Mindestmenge; nach Ablauf eine Lieferantenbestellung | Shopverantwortliche / Trainer/in | Lieferantenbestellung als Liste erzeugen | 2 |
| UC-2505 | Trainer/in bestellt für das ganze Team: Kader wird vorgeschlagen, Eltern bestätigen Größe und Zahlung je Kind | Trainer/in / Elternteil | fehlende Bestätigungen erinnern | 2 |
| UC-2506 | Ausgabe: Bestellungen werden beim Training, an der Geschäftsstelle oder an der Abendkasse per QR-Code oder Namensliste ausgegeben | Ausgabe | offene Abholungen erinnern | 2 |
| UC-2507 | Verkauf am Stand (Turnier, Konzert, Vereinsfest) mit derselben Kasse wie Modul 15, Bestand sinkt live | Kasse | Tagesabschluss | 2 |
| UC-2508 | Umtausch (falsche Größe), Rückgabe und Erstattung nach Widerrufsregel des Vereins ⚑ prüfen | Shopverantwortliche | Bestand zurückbuchen | 2 |
| UC-2509 | Gutschein verkaufen und einlösen (Geschenk zu Weihnachten: Karten fürs Sommerstück, Vereinsschal) | Gast / Kasse | – | 2 |
| UC-2510 | Kassenwart sieht Umsatz, Marge und Bestand je Artikel und Sphäre; Inventur zum Jahresende | Kassenwart | Bestandsdifferenzen buchen | 2 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-2501 | Artikel mit Varianten (Größe, Farbe, Ausführung) als eigene Zeilen, nicht als JSON; Preise bitemporal (Preis ab Datum); Mitgliederpreis, Kinderpreis, Staffel | Muss | 2 |
| FA-2502 | **Ein Warenkorb für alles:** Positionen verweisen auf ein Angebot (Artikelvariante, Karte aus Modul 15, Startplatz aus Modul 23, Spende aus Modul 21, Gutschein); jede Art bringt ihre eigene Prüfung mit (Platz frei, Altersklasse passt, Bestand reicht) und begründet Ablehnungen wie die Buchungsprüfung in VhsPerfekt | Muss | 2 |
| FA-2503 | Reservierung im Warenkorb mit Haltezeit (Plätze und knapper Bestand), Buchen alles-oder-nichts mit `Idempotency-Key` (Muster Webshop VhsPerfekt) | Muss | 2 |
| FA-2504 | Bestand je Variante mit Bewegungen (Eingang, Verkauf, Rückgabe, Inventurdifferenz, Ausgabe an Team) als Ereignisse; Warnschwelle und Nachbestellvorschlag | Muss | 2 |
| FA-2505 | Sammelbestellung mit Bestellfenster, Mindestmenge, Beflockung (Name, Nummer; Nummer im Team eindeutig), Größentabelle und Lieferantenliste als CSV/PDF; Zuschuss des Vereins je Team möglich | Muss | 2 |
| FA-2506 | Lieferarten: Abholung (Training, Probe, Geschäftsstelle, Abendkasse) und Versand mit Versandkosten; Ausgabe per QR-Code wie der Einlass (FA-1505) | Muss | 2 |
| FA-2507 | Zahlarten über die Zahlungsschnittstelle (FA-312): Online-Zahlung, Überweisung mit GiroCode, Lastschrift für Mitglieder über bestehendes Mandat, Bar/Karte am Stand; Zahlungsabgleich mit CAMT | Muss | 2 |
| FA-2508 | Buchung in die Finanzen nach Sphären: Fanartikel und Kleidung in der Regel wirtschaftlicher Geschäftsbetrieb, Eintritt je nach Veranstaltung Zweckbetrieb; Umsatzsteuer und Kleinunternehmerregel als konfigurierbare Regel ⚑ prüfen | Muss | 2 |
| FA-2509 | Rechnung bzw. Beleg mit Pflichtangaben aus dem Vereinsprofil, Widerrufsbelehrung, AGB und Datenschutzhinweis mit Version und Zeitpunkt der Zustimmung ⚑ Fernabsatzrecht prüfen | Muss | 2 |
| FA-2510 | Gastkauf ohne Konto mit Datensparsamkeit (Name, Mail, bei Versand Anschrift); Kunden ohne Mitgliedschaft werden als Person mit Rolle „Kunde“ geführt, Dubletten findet die Dublettenprüfung (UC-207) | Muss | 2 |
| FA-2511 | **Inklusion und Teilhabe:** Vereinskleidung für Teams kann der Verein ganz oder teilweise bezuschussen, ohne dass andere den Zuschuss sehen (Q-26); Größenhinweise mit Maßen statt nur Kürzeln; Shop vollständig mit Tastatur und Bildschirmleser bedienbar (Q-21); Produktbilder mit Alternativtext | Muss | 2 |
| FA-2512 | Gutscheine mit Code, Restwert und Ablaufdatum nach Regel des Vereinsprofils ⚑ Verjährung prüfen | Soll | 2 |
| FA-2513 | Vorverkaufsstellen (Bäckerei, Buchhandlung) verkaufen über einen Einmal-Link mit eigenem Kontingent und Abrechnung | Kann | 3 |
| FA-2514 | Auswertungen: Umsatz, Marge, Ladenhüter, Größenverteilung für die nächste Sammelbestellung; Export für Kassenprüfung (Modul 22) | Soll | 2 |

## Stand der Umsetzung (20.12.2026)

Umgesetzt: Sortiment unter `/shop/verwaltung` mit Größen und Ausführungen, Preis und Mitgliederpreis, Bild mit Alternativtext, Bestand aus Bewegungen mit Warnschwelle, Inventur und Absatz je Jahr;
öffentlicher Shop `/shop`, auch eingebettet mit `<verein-shop>`; Gäste zahlen online, per Überweisung mit GiroCode oder bei der Abholung, Mitglieder über ihr Beitragskonto (Lastschrift mit dem
nächsten Einzug) und auch für ihre Kinder; Sammelbestellung mit Stichtag, Mindestmenge, Aufdruck, Warnung bei doppelten Nummern und Liste für den Lieferanten; Ausgabe, Umtausch, Rücknahme mit
Erstattung und Verkauf am Stand unter `/shop/ausgabe`. Karten und Shop teilen sich Bestellung, Forderung und Zahlung. Rolle „Shop“ oder Kasse.

Regeln: Wer bestellt, zahlt (nicht die Person, die sonst die Beiträge zahlt). Auf das Beitragskonto bestellen nur Erwachsene, für Kinder nur Eltern mit der Befugnis „Zahlung“.
Sammelbestellungen zahlen Gäste vorab. Die Ware liegt bei Online-Zahlung 60 Minuten zurück, bei Überweisung 7, bei Abholung 14 Tage. Ein neuer Preis gilt ab dem Speichern für neue Bestellungen.

Seit 30.12.2026 außerdem:

- **Gemeinsamer Warenkorb** (FA-2502, `KorbDienst`): Im Shop lassen sich Karten für eine Veranstaltung dazunehmen, von der Kartenseite führt ein Verweis dorthin. Online und per Überweisung ist es
  eine Forderung und eine Zahlung; verfällt oder scheitert sie, werden Plätze und Ware frei. Vor Ort sind es zwei Forderungen, weil jedes seine Haltezeit behält: Karten bis kurz vor Beginn an der
  Abendkasse, Ware 14 Tage bei der Ausgabe. Beide persönlichen Seiten gelten mit demselben Code. Karten gehen nicht auf das Beitragskonto. Einnahmen verteilen sich nach den Positionen auf Kategorien und Veranstaltungen.
- **Gutscheine** (FA-2512, `/shop/gutscheine`): Ein Artikel „ist ein Gutschein“ erzeugt mit der Zahlung je Stück einen Code über genau den Preis (deshalb ohne Mitglieder-, Kinder- und Staffelpreis); der
  Verein kann auch welche verschenken. Einlösen im Shop, bei Karten, an Abendkasse und Ausgabe, auch in Teilen; der Rest bleibt darauf. Verfällt oder storniert, fließt der Betrag zurück auf den Gutschein, nie
  als Bargeld. Gültig bis zum Ende des soundsovielten Jahres (Vereinsprofil, Vorgabe 3 ⚑ Verjährung). Gutscheine kauft man nicht mit Gutscheinen. Einnahme ist der Verkauf, nicht das Einlösen (⚑ Umsatzsteuer).
- **Versand** (FA-2506): Kosten je Bestellung in den Einstellungen (leer = nur Abholung), nur gegen Vorkasse oder auf das Beitragskonto; „Verschickt“ schreibt der Person. Die Anschrift verschwindet mit Name und Mail nach der Frist.
- **Preise** (FA-2501): Kinderpreis (unter 18; bei Mitgliedern nach dem Geburtsdatum, sonst nach Angabe) und Staffel ab Stückzahl je Artikel; es gilt immer der günstigste passende Preis.
- **Marge** (FA-2514): Einkaufspreis beim Wareneingang; der Absatz zeigt Umsatz ohne den durchschnittlichen Einkauf, ohne Angabe „unbekannt“.

**Teambestellung** (UC-2505, FA-2511, 30.12.2026, `/shop/team`): Die Leitung einer Gruppe oder der Shop schlägt einen Artikel mit Antwortfrist vor. Eltern und Volljährige bekommen Post, wählen Größe und Aufdruck unter
„Meine Bestellungen“ selbst und bestellen verbindlich, oder sagen „Wir brauchen nichts“. Niemand bestellt für andere. Der Stand je Person steht auf der Seite, erinnert wird höchstens einmal am Tag und nur, wer fehlt.
Den Zuschuss je Stück (Team oder einzelne Person) legt nur der Shop fest; die Leitung der Gruppe sieht ihn nicht, auch nicht in der Post (Q-26). Er gilt für alles, was danach bestätigt wird, höchstens bis zum Preis.

**Vorverkaufsstellen** (FA-2513, 30.12.2026, öffentlich `/vorverkauf/{code}`): Ein Geschäft verkauft über einen eigenen Link, solange der Verkauf offen ist. Das Kontingent ist nur eine Obergrenze, Plätze werden nicht zurückgehalten.
Karten gelten sofort. Stornieren kann die Stelle bis zur Abrechnung. Die Leitung rechnet ab, wann sie will: Alles seit der letzten Abrechnung wird eine Forderung, zur Überweisung in 14 Tagen oder gleich bar in die Kasse.
Namen der Gäste erfasst die Stelle nicht; bei einer Absage erreicht sie der Verein deshalb nur über Aushang und Website. Provisionen gibt es nicht (⚑ Umsatz und Provision steuerlich prüfen, sobald ein Verein eine zahlt).

Offen: Startplätze und Spenden im Warenkorb (FA-2502);
Umsatzsteuer, Widerruf und TSE ⚑ (FA-2508, FA-2509).
