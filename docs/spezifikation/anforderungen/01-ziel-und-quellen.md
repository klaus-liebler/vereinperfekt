# Ziel, Umfang und Quellen

## Ziel

VereinPerfekt ist eine webbasierte, selbst hostbare Open-Source-Software für Vereine aller Art: Sport, Musik, Theater und
politische Ortsverbände. Sie verbindet Mitgliederverwaltung, Finanzen, Training und Proben, Turniere mit Live-Ergebnissen,
Versammlungen mit Abstimmungen, Satzung und Beschlüsse, Arbeitseinsätze, Kasse mit Platzreservierung und Inventar in einem
System, das Ehrenamtliche ohne Schulung bedienen können – am Rechner im Vereinsheim genauso wie auf dem Handy am Spielfeldrand.

Leitgedanken (aus der xPerfekt-Familie übernommen, siehe [Quellen und übernommene Ideen](11-quellen-und-uebernommene-ideen.md)):

1. **Ehrenamt hat wenig Zeit.** Jede Routine (Beitragseinzug, Erinnerungen, Fristen, Jubiläen, Meldungen an Verbände) läuft
   automatisch und wird protokolliert; das System schlägt nach jeder Aktion den nächsten sinnvollen Schritt vor.
2. **Jede und jeder gehört dazu.** Inklusion ist kein Zusatz, sondern Querschnitt: Kinder und Erwachsene mit besonderen Bedürfnissen,
   Assistenz und Begleitpersonen, Leichte Sprache, Barrierefreiheit in Oberfläche, Räumen und Veranstaltungen
   ([Modul 6](module/06-inklusion-und-besondere-beduerfnisse.md), [Querschnitt](06-querschnittsanforderungen.md#inklusion-und-barrierefreiheit)).
3. **Ein System, vier Vereinsarten.** Was sich zwischen Sport, Musik, Theater und Partei unterscheidet, steht in einem
   konfigurierbaren **Vereinsprofil** (analog zum Landesprofil von SchulPerfekt), nicht im Code.
4. **Nichts wird überschrieben, nichts geht unbemerkt raus.** Mitgliedsdaten sind bitemporal, Satzung und Ordnungen haben Fassungen,
   jede Mail und jeder Push läuft über den Postausgang.
5. **Rechtliches nur als Regel.** Fristen, Steuersätze, Freibeträge und Satzungsvorgaben sind konfigurierbar; Unverifiziertes trägt
   „⚑ prüfen“.

## Umfang (Endausbau)

25 Module, siehe [Module im Überblick](04-module-im-ueberblick.md). Mitglieder-App als PWA, Turnier-Live-Monitor für Bildschirme
und Beamer, öffentliche Seiten für Mitgliedsantrag, Shop (Fanartikel und Karten) und Turnierergebnisse, einbettbar in übliche Websysteme.

## Zielvereine

| Verein | Art | Schwerpunkte für VereinPerfekt |
| --- | --- | --- |
| Reckenfelder Freilichtbühne | Theater (Freilichtbühne) | Proben und Rollenbesetzung, Kasse mit Platzreservierung und Online-Zahlung, Arbeitseinsätze (Bühnenbau, Bewirtung, Einlass), Kinder- und Jugendensemble mit Eltern |
| Musikverein Höpfingen | Musik (Blasmusik) | Probenverwaltung und Anwesenheit, Instrumente und Notenarchiv, Auftritte, Jugendausbildung mit Eltern, Ehrungen nach Verbandsordnung |
| SC09 Greven | Sport (Mehrspartenverein) | Abteilungen, Trainingsgruppen und Plätze, eigene Turniere mit Live-Monitor, Auswärtsturniere und Fahrgemeinschaften, Fremdergebnisse aus Verbandsportalen, Übungsleiterabrechnung |
| CDU Greven | Partei (Stadt-/Ortsverband) | Mitgliederversammlungen, Aufstellungsversammlungen mit Wahlen, Satzung und Beschlüsse, Arbeitseinsätze im Wahlkampf; Mitgliederdaten führt die Partei zentral ⚑ prüfen (Abgleich statt Doppelpflege) |

Demodaten und Bilder im Repository zeigen **erfundene** Vereine (siehe [Pilot](09-phasenplan-und-pilot.md#demodaten)), damit das
öffentliche Repository keine echten Personendaten enthält.

## Quellen

- Erfahrungen und Bausteine aus VhsPerfekt, SchulPerfekt, FraktionPerfekt und webkern ([Abschnitt 11](11-quellen-und-uebernommene-ideen.md)).
- Recherche bestehender Vereins-, Turnier-, Ticket- und Helferplanungssysteme ([Abschnitt 3](03-bestehende-systeme.md)).
- Vereinsrecht (§§ 21–79 BGB, insbesondere § 32 BGB zu hybriden und virtuellen Versammlungen), Gemeinnützigkeitsrecht (§§ 51–68 AO),
  Übungsleiter- und Ehrenamtspauschale (§ 3 Nr. 26, 26a EStG), Kinderschutz (§ 72a SGB VIII), Teilhabe (BTHG, SGB IX), Bildung und
  Teilhabe (§ 28 SGB II) – jeweils ⚑ prüfen gegen die geltende Fassung.
