# VereinPerfekt – Architektur

Stand: 20.12.2026 · Entwurf 1. Grundlage ist die Architektur von VhsPerfekt, SchulPerfekt und FraktionPerfekt; gemeinsame Bausteine
kommen aus coreperfect (Git-Submodul `extern/coreperfect`).

## Technik-Stack

| Baustein | Umsetzung | Stand |
| --- | --- | --- |
| Laufzeit | .NET 11, C# latest, Nullable, Warnungen als Fehler | ✅ |
| Oberfläche | ASP.NET Core Blazor Web App (SSR + InteractiveServer) mit Radzen; Handy-Seiten statisch gerendert, Live-Ansichten (Turnier, Monitor) interaktiv | ◐ Grundgerüst |
| Gemeinsame Bausteine | `CorePerfect.Oberflaeche` (Befehlssuche, Alt+Nummer, Kürzelübersicht), später `CorePerfect.Sicherheit` (Anmeldung, Webschutz) und Deploy-Kit | ◐ Befehlssuche eingebunden |
| Datenbank | EF Core + PostgreSQL 17 (Npgsql), Datenregeln aus VhsPerfekt (bitemporal, normalisiert, UUIDv7, `date`/`timestamptz`, ICU-Collation `DIN5007_2`, pg_trgm) | ⏳ I1 |
| Hintergrundjobs | Quartz.NET: Postausgang, Beitragsläufe, Fristen, Erinnerungen, Fremdergebnisse | ⏳ |
| Echtzeit | Blazor Server (SignalR) für Live-Erfassung und Monitor; Ereignis je Turnier | ◐ im Speicher |
| Dokumente | PDFsharp/MigraDoc (Protokolle, Zuwendungsbestätigungen, Dankesbriefe, Urkunden), QRCoder (Tickets, Inventar, Einmal-Links) | ⏳ |
| Zahlungen | Port `IZahlungsanbieter` (FA-312), Adapter SEPA-Lastschrift und GiroCode, danach Mollie, Mock für Entwicklung; Zugangsdaten nur in der Konfiguration | ⏳ |
| Tests | xUnit v3 (Microsoft.Testing.Platform), Shouldly; Browserprüfung per Headless-Chrome/Edge (CDP), mobil mit 390 px | ✅ Domain |

Nicht verwenden: QuestPDF, Nager.Date, MediatR, AutoMapper, FluentAssertions. Neue Pakete nur nach Rückfrage.

## Struktur

```
src/VereinPerfekt.Domain          Fachmodell ohne Abhängigkeiten: Gemeinsam (Vorgang, Zeitachse, Freigabe), Personen und Familie,
                                  Verein (Einheiten, Mitgliedschaften, Funktionen), Turniere
src/VereinPerfekt.Application     Datenbank als Port (Modell per Konvention), Dienste mit Rechteprüfung (Mitglieder, Vereinsprofil,
                                  Postausgang), Port IZustellung
src/VereinPerfekt.Infrastructure  PostgreSQL (Ausschlussbedingungen, DIN-5007-Collation, Schemaprüfwert), Demodaten SC26 Greven,
                                  Hintergrunddienst Postausgang, Adapter Web Push
src/VereinPerfekt.Adapters.Mocks  Mocks ohne Versand (heute: Zustellung; später Zahlung, Ergebnisquellen, Bank)
src/VereinPerfekt.Web             Blazor-Seiten, Monitor, öffentliche Seiten, Web-Komponenten
tests/VereinPerfekt.*.Tests       je Schicht
extern/coreperfect                    gemeinsame Bausteine (Submodul)
docs/spezifikation                führende Spezifikation
```

## Mehrere Vereine je Installation (NFA-02)

`Program.cs` entscheidet nur, ob es einen Mandantenordner gibt. Die Anwendung selbst baut `Anwendung.AufbauenAsync`: ohne Ordner einmal, sonst je Verein einmal, als
vollständige `WebApplication` mit eigenem Dienstcontainer und eigener Konfiguration in einem gemeinsamen Prozess. Welche die Anfrage bekommt, entscheidet die Weiche in
`CorePerfect.Mandanten` nach Hostname und Pfad, bevor irgendein Teil der Anwendung läuft. Das Datenmodell kennt deshalb keine Mandantenspalte.

- Kein veränderlicher `static`-Zustand in Diensten und Seiten (WK-818): Er gälte für alle Vereine zugleich. `StatischerZustandTests` prüft das, `MandantenTests` läuft mit zwei
  Vereinen und zwei Datenbanken.
- Neue Einstellungen gelten zunächst nur je Verein. Gemeinsam werden sie erst durch einen Eintrag in `Anwendung.Vorgaben`.
- Im Browser trennt die Adresse: Cookies tragen die Kennung im Namen, die Offline-Hinweise liegen je Pfad. Bei gleichem Hostnamen bleibt der Ursprung gemeinsam, daher im
  Echtbetrieb eigene Hostnamen.

Einrichten und betreiben: [Mehrere Vereine](../mehrere-vereine.md).

## Datenmodell und Zeitlichkeit

Jede Tabelle hat genau eine Zeitlichkeit (`[Zeitlichkeit]`), die `Zeitlichkeitswaechter` beim Speichern durchsetzt; Architekturtests in
`DatenmodellTests` prüfen die Regeln. Klaus, 20.12.2026: nach jedem Fahrplan-Punkt das Modell auf Normalformen, Redundanzen, doppelte
Konzepte und sinnvolle Abstraktionen prüfen und Befunde vorlegen.

| Zeitlichkeit | Bedeutung | Spalten | Ändern / Löschen |
| --- | --- | --- | --- |
| Bitemporal | Stammdaten mit Gültigkeit und Wissenszeit (Q-11) | `ErfasstDurchId`, `ErsetztDurchId`, Gültigkeit | nur Ersetzen / nie |
| Stammsatz | Identitätsanker ohne eigene Merkmale (Person, Einheit, Zugang) | nur Id | nie / nie |
| Ereignis | unveränderliche Tatsache (`Ereignissatz`) | `VorgangId` | nie / nur Löschfrist |
| Arbeitsdaten | änderbarer Arbeitsstand (`Arbeitsdatensatz`) | `AngelegtDurchId`, `GeaendertDurchId`; beendbar zusätzlich `BeendetDurchId` | nur mit neuem Vorgang / Löschfrist |

- **Vorgang** ist der einzige Träger von Zeitpunkt, handelnder Person, Kanal, Grund und Automatikregel. Keine Tabelle hat eigene Spalten
  `Zeitpunkt`, `HandelndePersonId`, `Grund` oder `…Am`. Ausnahmen: technische Protokolle (`Sicherheitsereignis`, `Zustellversuch`) und
  fachliche Zeitpunkte, die etwas in der Welt beschreiben (`GefundenAm`, `VerlorenAm`, `Meldeschluss`, `RueckmeldungBis`, Sichtbarkeit).
  Links ohne Konto handeln mit Kanal `Zugangslink` und `Vorgang.ZugangslinkId`, öffentliche Formulare mit Kanal `Oeffentlich`.
- Vorgänge nur über `Datenbank.NeuerVorgang`/`AutomatikVorgang` (oder ausdrücklich `db.Add`): Ein Vorgang, den EF nur über eine Navigation
  an einer schon gespeicherten Zeile findet, hielte es für vorhanden und versuchte, ihn zu ändern.
- **Ein Widerrufsmuster:** Alles, was endet (Link widerrufen, Gerät abgemeldet, Angebot zurückgezogen, Verlust erledigt, Website entfernt),
  ist `BeendbarerArbeitsdatensatz` mit `BeendetDurchId`.
- **Zugangslink** fasst Feld-Link, Medienpult, Einladung eines Gastvereins und Kalender-Abo zusammen (Art, SHA-256-Hash des
  Codes; Prüfbedingung: Turnier-Links nennen ein Turnier, der Kalender-Link eine Person, Organisation nur beim Gastverein, verschlüsselter
  Code nur bei gültigen Feld-, Pult- und Bildschirm-Links; höchstens ein gültiger Link je Feld; der Belegungsmonitor nennt höchstens einen Raum). Monitore brauchen keinen Link, nur `Turnier.Monitorcode`.
- **Veranstaltung** trägt Name, Ort, Tag, verantwortliche Einheit und ggf. ausrichtenden fremden Verein; Programmpunkte (`Turnier`,
  `Auswaertsteilnahme`) verweisen darauf. Fundsachen, Verlustmeldungen und die Mitfahrbörse hängen an der Veranstaltung.
  Dateien des Veranstalters stehen als `Ausschreibung` an der Teilnahme; `Fahrteinwilligung` gilt ohne Veranstaltung für alle Mitfahrten, mit Veranstaltung für die Übernachtung dort (UC-1004).
- **Organisation** ist ein fremder Verein (Gastmannschaft, Ausrichter eines Auswärtsturniers); eigene Mannschaften verweisen auf ihre
  `Einheit` (Prüfbedingung: nie beides).
- **Kadereintrag** ist die eine Kaderzeile für eigene Turniere (Gastverein, Name) und Auswärtsturniere (eigene Person) mit `Aufgestellt`;
  Prüfbedingung: genau ein Bezug und Person xor Name.
- **Losprotokoll** mit `Zweck` (Gruppeneinteilung einmal je Turnier, Gleichstand je Gruppe) und Plätzen in `Gruppeneinteilung` bzw.
  `Losentscheidplatz`. `Gruppe` bleibt ein Text („A“, „B“): Eine Gruppe hat außer ihrem Namen keine Merkmale, eine eigene Tabelle brächte
  nur einen Verweis mehr.
- **Postausgang:** Push-Einträge verweisen nur auf das `Pushabo` (Person und Gerätename folgen daraus); Mails halten Adresse und Text als
  Nachweis fest, was wohin ging.
- **Aufbewahrungsfristen** stehen bitemporal als eine Zeile je `Aufbewahrungsart` (Kaderdaten, Fundsachen, Wertsachen, Nachrichten, Rundschreiben, Stimmzettel und weitere); fehlt eine, gilt die
  Vorgabe. Arten aus `Aufbewahrungsfristen.MitAnkuendigung` löscht `LoeschfristDienst` erst nach Ankündigung: `Loeschschritt` (Ereignis je Datenart: angekündigt,
  zurückgestellt oder gelöscht) hält `Termin`, `Grenze` (nur, was davor liegt) und `Anzahl` fest. Gelöschte Spender stehen als `SpenderGeloeschtDurchId` an `Spende` und
  `Sachspende`; dort ist immer genau eines gesetzt: Person, Organisation oder dieser Vermerk.
- Bewusst flach: `Mitgliedsantrag` (unveränderlicher Beleg dessen, was eingereicht wurde), `Kaderbestaetigung.Eintraege` und
  `BestaetigtVon` (Beleg, was ein Gastverein bestätigt hat).

## Turnierkern (Modul 8)

Reine Funktionen im Domain-Projekt, ohne Speicherung abgeleiteter Werte:

| Typ | Aufgabe | Anforderung |
| --- | --- | --- |
| `Rundenturnier.Spielplan` | Jeder gegen jeden nach dem Kreisverfahren (Berger), spielfrei bei ungerader Zahl, Rückrunde mit Heimrechttausch | FA-801 |
| `Tabelle.Berechnen` | Tabelle zur Laufzeit; Regelwerke Fußball, Handball, Sätze, Schach (Buchholz, Sonneborn-Berger); direkter Vergleich unter den Gleichstehenden; unauflösbarer Gleichstand wird gemeldet statt geraten | FA-802, FA-806 |
| `KoBaum` | Setzreihenfolge (1–8, 4–5, 2–7, 3–6 …), Freilose für die Bestgesetzten, Übergang aus Gruppen über Kreuz | FA-803 |
| `Auslosung.InGruppen` | Lostöpfe aus der Setzliste, Vereinskollegen möglichst getrennt, wiederholbar über Startwert | FA-806 |

Gespeichert werden nur Entscheidungen und Tatsachen: `Turnier` (Programmpunkt einer `Veranstaltung`), `Turniermannschaft` (Setzliste),
`Losprotokoll` (Startwert, Verfahren; Gruppeneinteilung je Turnier einmal) mit `Gruppeneinteilung`, `Spiel` (Endrundenspiele verweisen auf Vorspiel und Sieger/Verlierer statt auf feste
Mannschaften) und `Ergebnismeldung` (Ereignis mit Art Zwischenstand, Endstand oder Abweichung; nur Endstände zählen für die Tabelle; es gilt der jüngste Endstand, Korrektur nur durch die Turnierleitung mit Grund). Tabellen, Besetzung der K.o.-Spiele und
Turnierphase rechnet `TurnierDienst.AnsichtAsync` mit `Turnierplanung` zur Laufzeit; korrigiert jemand ein Halbfinale, ändert sich das
Finale von selbst, und die Meldung nennt die betroffenen Spiele (UC-807). `Turnierereignisse` (Singleton) stößt Erfassung, Live-Ansicht
und Monitor zum Neuladen an (FA-807). Unentscheidbarer Gleichstand auf einem Endrundenplatz sperrt die Bestätigung der Endrunde mit
Begründung, bis die Turnierleitung per Los (`Losprotokoll` mit Zweck Gleichstand, gezogene Reihenfolge als `Losentscheidplatz`) entscheidet. `Tabelle.LosAnwenden` wendet ein Los nur an, solange die gleichstehende Menge genau übereinstimmt. Weicht die Ausschreibung von der Vorgabe der Sportart ab, steht die Kriterienreihenfolge als `Turnierkriterium` am Turnier.

Tatsächlicher Ablauf (FA-816): `Spiel.Beginn` ist nur der Plan. Anpfiff, Unterbrechung, Fortsetzung, Abpfiff und Rücknahme sind `Spielablauf`-Ereignisse;
`Geschehen` ist der tatsächliche Zeitpunkt, der `Vorgang` sagt, wann die Meldung ankam (ohne Netz später). Der Abpfiff entsteht im selben Vorgang wie der erste
Endstand; eine Korrektur ändert ihn nicht. „Läuft“, Spieluhr (`Spielverlauf`) und voraussichtlicher Beginn (`Spielverzug`) werden gerechnet, nie gespeichert. Die
Live-Pakete nennen statt der Spielzeit den Zeitpunkt, an dem die Uhr auf 0:00 stand; so ändern sie sich nur, wenn etwas geschieht.

`Vereinszeichen` (Arbeitsdaten, FA-815): Bild, Farbe und Schlachtruf, genau eine Zeile je Organisation oder eigener Einheit (Prüfbedingung); trägt auch das Logo der
Sponsoren, `Organisation` hat keins mehr. Der `ZeichenDienst` entscheidet, wer pflegt und welches Wappen `/wappen/{id}` öffentlich ausliefert.
Wo das Logo eines Sponsors erscheint, folgt allein aus den Gegenleistungen seines laufenden Vertrags (`SponsoringDienst.LogosAsync`). `Sponsoreinblendung` (Ereignis: Sponsor, Turnier, Anzahl)
schreibt der `Platzabgleich` gesammelt aus dem `Einblendungszaehler`.

Namen im Einzelturnier (FA-912): `Namensfreigabe` ist ein Ereignis (Einwilligung oder Widerruf, es gilt der jüngste Eintrag). Öffentliche Namen entscheidet
nur `TurnierDienst`: `AnsichtAsync` ist die öffentliche Ansicht und deshalb die Vorgabe, `EigeneAnsichtAsync` zeigt der Turnierleitung alles. Der Setzplatz ist
je Turnier eindeutig und zugleich die Startnummer. `Turniermannschaft.PersonId` (nur Einzelturnier, nur eigene Mitglieder) verknüpft Meldung und Mitglied; Melden, Zuordnen und die
Entscheidung in der App liegen im `EinzelmeldeDienst`.
Fundbüro: `FundbueroDienst` verwaltet Fundsachen und Verlustmeldungen, `FundgruppenDienst` sucht Besitzer (Gruppe fragen, „Gehört mir“) und ordnet Vereinseigenes dem Inventar zu.
Bilder der Monitorfolien liefert `/folienbild/{id}`; was öffentlich ist, entscheidet `MonitorDienst.BildAsync`. Eine kopierte Veranstaltung teilt sich die Bilder mit der alten.

Feste Adressen (FA-916, `AdressenDienst`, `Turniercodes`): Monitore stehen unter `/m/{Code}` und `/m/{Code}/{Feld}`; der Code ist eine öffentliche Spalte des
Turniers (`Monitorcode`, fünf Zeichen, eindeutig). Geräte, die etwas eintragen (FA-804, FA-2609), bekommen einen `Zugangslink` (Art Feld oder Regie) mit acht
Zeichen. Geprüft wird gegen den SHA-256-Hash; damit die Turnierleitung den Link jederzeit weitergeben kann, liegt der Code zusätzlich verschlüsselt daneben
(`IFeldschutz`) und wird beim Erneuern gelöscht. Beides entsteht mit dem Turnier, auch beim Duplizieren, und wird zwei volle Tage nach dem Turniertag von
`TaeglichesAufraeumen` beendet. Offene Seiten prüfen das bei jedem Neuladen und sperren sich. Ein eigener Folienplan gehört zum Feld, nicht zum Gerät.

Eingabe am Feld ohne Netz (FA-804): `/feld/{code}` läuft ganz im Browser (`wwwroot/feld.js`, Daten über `Feldschnittstelle`). Jede Eingabe
liegt zuerst im `localStorage`, je Spiel nur der jüngste Stand, Anpfiff und Unterbrechungen einzeln, und geht dann in der Reihenfolge der Eingabe an den Server; ohne Netz neu geöffnet liefert der Service Worker
`feld-offline.html`. Das Gerät vergibt die Id der `Ergebnismeldung` und behält sie beim Nachsenden; kommt dieselbe Id noch einmal, ändert
sich nichts, auch nicht nach einer Korrektur. Meldungen zu einem Spiel laufen nacheinander (Zeilensperre auf `Spiel`). Widerspricht ein
Endstand vom Feld dem geltenden, wird er als Abweichung gespeichert und erscheint bei der Turnierleitung, bis diese den Endstand bestätigt
oder korrigiert; „erledigt“ wird berechnet (jüngerer Endstand), nicht gespeichert. Fachlich abgelehnte Endstände bleiben auf dem Gerät
sichtbar. Alter der Eingabe misst das Gerät als Dauer, damit eine falsch gehende Uhr nicht stört; ab einer Minute steht es im Vorgang.

Monitorinhalte (Modul 9) verwaltet `MonitorDienst`: `Hinweisfolie` (Zeitraum statt Löschen) und `Folienplanschritt` (Art, Dauer, Bedingung; ohne Gerät für alle Monitore des Turniers, mit Gerät nur für diesen). `Folienplan.Folgen` löst Bedingungen und Hinweise zur Folienfolge auf; ohne Plan gilt `Folienplan.Vorgabe`.

Online-Meldung (FA-809) nutzt denselben `Zugangslink` mit Art Gastverein und `OrganisationId`; die gemeldete `Turniermannschaft` trägt
dieselbe Organisation, der Vorgang den Link. `Kadereintrag` (Schutzstufe sensibel, nur Geburtsjahr) und `Kaderbestaetigung` (gilt nur, solange danach nichts geändert wurde, `Kaderstand.Bestaetigt`). Die Prüfregeln der Ausschreibung stehen am `Turnier` und rechnet `Kaderpruefung` deterministisch; die Spielberechtigung selbst prüft der Verband ⚑.

Startgeld (FA-819): `Turnier.StartgeldCent` gilt nur für neue Meldungen, der geschuldete Betrag steht in der `Forderungsposition` mit `TurniermannschaftId`.
Zahler ist eine `Bestellung` je Gastverein und Turnier; welche, ergibt sich aus den Belegen, der Vereinsname aus der Mannschaft. Die Regeln (Fälligkeit, Stand, Zurücknehmen)
teilen sich Turniere und Läufe in `Finanzen/Startgeldregel`. Deshalb wird eine `Turniermannschaft` beendet statt gelöscht, Startnummern werden nie neu vergeben.

Grenze der heutigen Fassung: Der direkte Vergleich wird einmal auf die ganze gleichstehende Gruppe angewandt (keine erneute Anwendung
auf Teilgruppen wie in manchen Verbandsordnungen ⚑ je Sportart prüfen).

## Beiträge und Forderungen (Modul 3)

`Beitragsordnung`, `Beitragssatz`, `Ermaessigungssatz`, `Ermaessigungsteil`, `Ermaessigung` und `Beitragszahler` sind bitemporal.
`Ermaessigungsteil` ordnet einer Ermäßigung die Beitragsteile zu, eine Zeile je Teil; ohne Zeile gilt sie für alle. Ein `Beitragssatz` kennt nur den Beginn
seiner Altersstufe; sie endet, wo die nächste beginnt, so kann keine Lücke entstehen. `Beitragsrechner` (Domain) rechnet ohne Datenbank.

`Beitragslauf` (Arbeitsdaten) hält nur Zeitraum, Fälligkeit, Vorlage und Freigabe. Berechnet wird immer neu; `Beitragsvorschau.Pruefwert` (SHA-256 über
alle Posten) sichert, dass genau das Gesehene freigegeben wird. Die Freigabe legt `Forderung` (fortlaufende Nummer) mit `Forderungsposition` an. Beide sind
Ereignisse, `Forderungsstorno` ebenso. Summen und der Stand einer Forderung werden berechnet. Bewusst festgeschrieben sind zwei Angaben, die sich auch
herleiten ließen: Text und Betrag der Position (Beleg) und die Fälligkeit an der Forderung, weil Forderungen später auch ohne Beitragslauf entstehen.
Eine Nachberechnung (FA-324) ist eine Position mit `LeistungAb` = Beginn des berichtigten Zeitraums; was schon gefordert ist, liest der Lauf aus den Positionen, ein Guthaben wird nie gespeichert.
Beträge sind ganze Cent. `Kassenrechte` zählt nur Funktionen im Verein oder in einem Gremium.

**Pflichtstunden** (FA-1403): `Pflichtstundenregel`, `Pflichtstundensatz` und `Befreiung` sind bitemporal, `Stundengutschrift` sind Arbeitsdaten. Das Konto wird in
`Stundenrechnung` aus Mitgliedschaften, bestätigten Schichten und Gutschriften gerechnet und nie gespeichert. Der Ersatzbetrag nutzt Lauf, Forderung, Freigabe und Storno des Beitrags;
`Beitragslauf.Art` trennt beide, damit ein Zeitraum für Beitrag und Pflichtstunden je einmal abgerechnet wird. Regel und Stufen hängen an einer Einheit: am Verein oder an einer Abteilung mit eigener Regel
(`Pflichtstundenrechner.Monat` wählt je Monat). `Pflichtstundensatz` gleicht im Aufbau dem `Beitragssatz`, bleibt aber
eigene Tabelle: Minuten und Cent in einer Spalte würden ihre Bedeutung je Zeile wechseln.

**Beitrag je Termin** (FA-311): `Terminbeitrag` ist bitemporal je Gruppe. `Terminabrechnung` rechnet aus `Anwesenheit`, gespeichert wird nur die Forderung (`Laufart.Termine`, Zeitraum immer ein
Quartal). „Schon abgerechnet“ gilt je Person und Gruppe und folgt aus den Positionen. Die Tage stehen festgeschrieben im Text der Position, weil die Anwesenheit nach ihrer Frist gelöscht wird.
`Befreiung` gilt mit ihrer `Art` für Pflichtstunden oder Beitrag je Termin; vorher gab es sie nur für Pflichtstunden (`Pflichtstundenbefreiung`).

`Vereinskonto` ist bitemporal, `SepaMandat` und `Lastschriftlauf` sind Arbeitsdaten mit Ende. `Lastschrift` verbindet Lauf, Forderung und Mandat;
`Zahlung` ist die einzige Geldbewegung (positiv oder negativ). Ob eine Forderung offen, im Einzug, zurückgegeben oder bezahlt ist, ob eine
Lastschrift die erste ist und ob ein Mandat verfallen ist, wird daraus berechnet. Festgeschrieben ist der Betrag der Lastschrift, weil die Bank genau
diesen bekommen hat. Der zweite Weg zur Forderung (`Zahlung.ForderungId` neben `LastschriftId`) ist nötig, weil Überweisungen keine Lastschrift haben.
Beitragslauf und Zahlungsverkehr laufen je unter einer Sperre. `SepaDatei` stammt aus VhsPerfekt und wäre ein Kandidat für coreperfect.

**Gutscheine und gemeinsamer Warenkorb** (FA-1506, FA-1507, 30.12.2026): Einlösen ist eine `Zahlung` mit Art „Gutschein“ und `GutscheinId`; der Restwert ist Nennwert ohne diese Zahlungen und steht nirgends.
Eine `Bestellung` kann Karten und Ware tragen, eine Forderung beides. Deshalb rechnen Karten und Shop ihren Geldstand über die Forderungen ihrer Posten (`Bestellgeld`), und `Geldfluss` verteilt eine Zahlung
anteilig auf die Positionen; Gutscheinzahlungen zählen dort nicht, sonst stünde dieselbe Einnahme zweimal. `Gutschein.NennwertCent` bleibt trotz Artikelpreis gespeichert, weil verschenkte keinen Preis haben.
Anschrift und Name stehen an der `Bestellung`, bis die Frist sie löscht; die drei Felder der Anschrift sind alle gesetzt oder alle leer (Prüfbedingung).

**Teambestellung und Vorverkauf** (UC-2505, FA-2513, 30.12.2026): `Teambestellung` ist nur der Vorschlag; bestellt wird ein normaler `Artikelposten` mit `TeambestellungId`. „Fehlt noch“ ist, wer ohne Posten und ohne `Teamangabe` ist.
`Teamangabe` hält nur Abweichungen einer Person (eigener Zuschuss, kein Bedarf). Verkäufe einer `Vorverkaufsstelle` sammelt eine `Bestellung` ohne Forderung; die Abrechnung legt die Forderung an, der nächste Verkauf beginnt eine neue
Bestellung. Eine Tabelle für Abrechnungen braucht es deshalb nicht. Ein Verkauf ist der `Vorgang`, der die Karten angelegt hat.


**Kontoauszug:** `CamtDatei` liest, `Zuordnungsvorschlaege` rechnet ohne Datenbank, `KontoauszugDienst` bucht. `Kontoauszug` mit `Kontoumsatz` hält, was die
Bank geliefert hat. `Umsatzzuordnung` verbindet einen Umsatz mit den Zahlungen darin, jede Zahlung mit höchstens einem Umsatz. Ob ein Umsatz erledigt ist,
wird daraus gerechnet und nicht gespeichert.

**Geldtransit:** Eine Auszahlung von Zahlungsanbieter oder Kartengerät ist dieselbe `Umsatzzuordnung`, die Gebühr eine gewöhnliche `Buchung` am selben Umsatz.
Unterwegs ist jede Zahlung der Art Online oder Karte ohne geltende Zuordnung; ein Verrechnungskonto gibt es nicht. Welche Gebühr zu welcher Auszahlung gehört, sagt der
gemeinsame `Vorgang`. `GeldtransitDienst` ordnet zu und löst, `Transitregeln` schlägt ohne Datenbank vor.

**Erstattung und Rückbuchung online:** `Zahlung` hält jede Bewegung einer `Onlinezahlung`; ihre Summe ist unser Stand. `OnlinezahlungsDienst` vergleicht ihn mit dem Stand des Anbieters
und bucht den Unterschied unter der Sperre, aber nur, wenn seit der Auskunft nichts gebucht wurde. Eine zweite Tabelle für Erstattungen gibt es nicht. Der Eingang je
Online-Zahlung ist deshalb nicht mehr durch einen eindeutigen Index gesichert, sondern durch die Sperre: Eine gescheiterte Erstattung kommt als zweiter Eingang zurück.

**Buchhaltung:** `BuchhaltungsDienst` bucht, `Kassenbuch` hält die gemeinsamen Regeln der Barkassen für Buchungen und Barzahlungen. `Buchung` hat eine
Kategorie oder verbindet Kontoumsatz und Barkasse (Umbuchung); `Zahlung` und `Buchung` überschneiden sich nie, die Jahresübersicht liest beide. Die Sphäre steht
nur an der `Buchungskategorie`. Berechnet werden Bestand, Nummer im Kassenbuch und „storniert“. Festgeschrieben sind der Tag der Buchung, weil er bei
Umbuchungen vom Tag der Bank abweichen kann, und der erwartete Bestand im `Kassensturz`, weil am selben Tag weitere Buchungen folgen können. Alles läuft unter
der Sperre des Zahlungsverkehrs. `Dateiformat` (PDF, JPEG, PNG) gilt für Belege und Notfallpläne.
`Barkasse.EinheitId` sagt, welche Abteilung sie führt (leer = Verein); wer was sieht, rechnet allein `Kassenrechte.BereichAsync`. `Kassenuebergabe` verweist auf den `Kassensturz` (Kasse,
Tag, gezählter Betrag stehen nur dort), bestätigt mit `BestaetigtDurchId`, abgelehnt oder zurückgenommen als `BeendetDurchId`; wer die Kasse führt, ist die letzte bestätigte Übergabe.

**Jahresplan:** `PlanungsDienst`; gerechnet wird in `CorePerfect.Planung`. `Planfassung` (Jahr, Nummer, Beschluss) mit `Planposten`, höchstens ein Entwurf je Jahr. Ein Posten hat
eine Buchungskategorie oder eine `Zahlungsquelle`, weil Zahlungen auf Rechnungen keine Kategorie tragen. `Geldfluss` liest Buchungen und Zahlungen für Cockpit und
Jahresübersicht. `Vormerkung` ist offen, solange keine gültige Buchung daran hängt; weitere offene Beträge liefern `IVormerkungsquelle`n, bisher `Auslagenvormerkung`.
Veranstaltung (FA-321): `VeranstaltungId` an `Planposten`, `Vormerkung`, `Buchung` und `Auslage`, ein weiterer Bezug neben der Kostenstelle. An der Buchung steht sie auch, wenn sie aus einer
Auslage kommt: Die Buchung ist unveränderlicher Beleg. Bei Eintritt und Startgeld wird sie nicht gespeichert, `Geldfluss` leitet sie aus Karte, Laufstart oder Turniermannschaft ab.
`VergleichsDienst` (FA-1406) stellt eine Veranstaltung neben ihr Vorbild. Wie viele dabei waren, zählt allein `Veranstaltungszahlen`; gespeichert wird davon nichts.
Welche Fassung gilt, Rest und Voraussicht werden berechnet.

**Spenden:** `SpendenDienst`. `Spende` verbindet eine Buchung mit Person oder `Organisation`; Tag und Betrag stehen nur an der Buchung. `Spende.AuslageId` kennzeichnet den Verzicht auf eine
Erstattung, `Spende.VerguetungsabrechnungId` den auf eine Vergütung (je Abteilung eine Spende, `AusgabeBuchungId` ist die Gegenseite); Ausgabe und Spende sind dann zwei Buchungen ohne Konto und Kasse, die nur zusammen storniert werden. `Zuwendungsbestaetigung`
hält Nummer und Datei, `Bestaetigungsposition` je Zeile eine Spende, `Sachspende` (ohne Buchung) oder Zahlung; Empfänger und Summe folgen daraus. Dass nichts doppelt bestätigt ist, prüft der
Dienst unter der Sperre des Zahlungsverkehrs. `Gemeinnuetzigkeit`, `Vereinsanschrift` und `Textvorlage` sind bitemporal je Verein.
`Rundschreiben` hält Betreff und Text einmal, mit Platzhaltern wie geschrieben; die Einträge im Postausgang verweisen darauf und tragen nur den Klartext mit der Anrede.
Die gestaltete Mail entsteht daraus erst beim Versand und beim Nachlesen. Bilder liegen in `Bild`, `Rundschreibenbild` verbindet beide. `Vorlagenbild` merkt sich Bilder, die nur noch eine Textvorlage zeigt.
Der Betreff steht nicht im `Vorgang`, weil der länger bleibt als das Rundschreiben.

**Jahresabschluss und Kassenprüfung:** `PruefungsDienst`, Regeln in `Pruefregeln`. `Jahresschluss` ist die einzige Stelle, die festgeschriebene Jahre kennt: eingegebene Tage
lehnt sie ab, Nachträge verlegt sie auf heute. Jeder Dienst, der `Buchung` oder `Zahlung` mit einem Tag anlegt, fragt sie unter der Sperre des Zahlungsverkehrs.
Auffälligkeiten, „geprüft“ und „abgeschlossen“ werden berechnet. `Kassenrechte.JahrLesenAsync` prüft das Leserecht auf ein Jahr und protokolliert die Kassenprüfung.

**PDF:** Port `IPdfErzeuger` mit `Schriftstueck`, Umsetzung mit PDFsharp/MigraDoc und eingebetteter Schrift Liberation Sans (`Infrastructure/Schriften`).

**Online-Zahlung:** `IZahlungsanbieter` ist der Port (anlegen, Stand, erstatten, Auskunft), `OnlinezahlungsDienst` der einzige Nutzer. `Zahlartfreigabe` hält die
Freischaltung, `Onlinezahlung` den begonnenen Vorgang; bezahlt ist er, sobald eine `Zahlung` darauf verweist. Aufrufe beim Anbieter laufen nie innerhalb
einer Transaktion. `MockZahlungsanbieter` gibt es nur in der Entwicklung, seine Bezahlseite ist `/entwicklung/zahlung/{Referenz}`.

## Mailversand (Modul 4)

`MailZustellung` ist der einzige Weg vom Postausgang zu einem echten Versand. Sie setzt Umleitung und Antwortadresse und gibt die fertige Mail an den Port
`IMailversand` (`SmtpVersand`). Ob überhaupt echt verschickt wird, entscheidet `AddMailversand` beim Start.

| Einstellung | Umgebungsvariable | Bedeutung |
| --- | --- | --- |
| `Mail:Umleitung` | `Mail__Umleitung` | Testmodus: alle Mails an diese Adresse, z. B. `test@verein.example.org` |
| `Mail:AntwortAn` | `Mail__AntwortAn` | Antwortadresse (Reply-To), leer = keine |
| `Mail:Absender` | `Mail__Absender` | Pflicht, sobald echt verschickt wird |
| `Mail:Absendername` | `Mail__Absendername` | Vorgabe „VereinPerfekt“ |
| `Mail:Echtbetrieb` | `Mail__Echtbetrieb` | `true` = ohne Umleitung an die Empfänger, nur in der Produktion |
| `Mail:Smtp:Host` | `Mail__Smtp__Host` | Mailserver; leer = kein echter Versand |
| `Mail:Smtp:Port` | `Mail__Smtp__Port` | Vorgabe 587 |
| `Mail:Smtp:Sicherheit` | `Mail__Smtp__Sicherheit` | `StartTls` (Vorgabe), `Tls` oder `Keine` (nur ohne Anmeldung, für einen Mailserver auf demselben Rechner) |
| `Mail:Smtp:Benutzer`, `Mail:Smtp:Kennwort` | `Mail__Smtp__Benutzer`, `Mail__Smtp__Kennwort` | leer = ohne Anmeldung |

In der Entwicklung stehen diese Werte in `dotnet user-secrets`, auf dem Server in der nicht eingecheckten `.env`.

## Mitteilungen aufs Handy (Modul 4)

`Pushabo` ist ein angemeldeter Browser einer Person. Der Postausgang bekommt je Gerät einen Eintrag, damit ein Fehlschlag nur dieses Gerät
wiederholt. Meldet der Push-Dienst das Gerät als verschwunden (404/410), endet das Abo sofort; Endpunkt und Schlüssel werden dabei gelöscht.
Jeder Adapter (`IZustellung`) nennt die Wege, für die er zuständig ist. `WebPush` verschlüsselt ohne Zusatzpaket (RFC 8291, 8292).

| Einstellung | Bedeutung |
| --- | --- |
| `Push:Art` | `WebPush` schaltet den echten Versand ein; sonst nur Mock, und `/mitteilungen` bietet keine Anmeldung an |
| `Push:Kontakt` | Pflicht bei `WebPush`: Kontakt des Betreibers für die Push-Dienste (`mailto:…` oder `https://…`) |

Das Schlüsselpaar entsteht beim ersten Start als `vapid.json` im Schlüsselordner (`Speicher:Schluessel`). Es gehört in die Datensicherung:
Geht es verloren, müssen alle ihre Geräte neu anmelden. Ziele sind nur die Push-Dienste der Browserhersteller (`Pushregeln`), weil der Server
eine vom Gerät gelieferte Adresse aufruft. Im Browser braucht Web Push HTTPS (außer auf `localhost`).

## Nachrichten an Gruppen (Modul 4)

`Gruppennachricht` (Ereignis) trägt Gruppe, Empfängerkreis, Betreff und Text; `Nachrichtenempfaenger` hält als Unterzeile fest, wer sie für
welches Mitglied bekommen hat (Nachweis, weil sich Gruppe und Familie ändern), `Lesebestaetigung` ist ein eigenes Ereignis je Person. `Fristerinnerung` (Ereignis) merkt je Person, Anlass und Stichtag, dass an
einen Nachweis oder an Pflichtstunden erinnert ist; bei Schicht, Ausleihe, Umlauf und Auswärtsfahrt steht der Vermerk als `ErinnertDurch` am Datensatz selbst.
`Nachrichtenregeln.Empfaenger` wählt deterministisch aus. Nicht gespeichert, sondern berechnet: wer benachrichtigt wurde (Postausgang am
selben Vorgang) und für welche Mitglieder niemand erfasst war (Mitgliedschaften zum Wissensstand des Versands). `Familienrechte` ist die eine
Stelle, die Sorgebeziehung, Abweichung, Volljährigkeit und Sperre zu wirksamen Befugnissen zusammenführt (Akte, Auswärtsturniere, Nachrichten).

**Haushalt** (FA-236): `Haushaltsmitgliedschaft` (bitemporal, Rolle, `Hauptwohnung`) und `Anschrift` am Haushalt reichen für Heirat, Geburt, Umzug und Trennung; es gibt keine neue Tabelle und keine Kopie der Anschrift. Einziehen, Ausziehen und
Anschrift ändern stehen nur in `Haushalte`, das `HaushaltDienst`, Aufnahme, Antrag, Import und Spenden nutzen. Welche Anschriften jemand sehen darf, prüft `Anschrift.Galt` an den eigenen Wohnzeiten.

**Mitgliederimport:** `Importlauf` (Arbeitsdaten: Dateiname, Prüfsumme) mit `Importspalte` (Ereignis: Überschrift und Bedeutung je Spalte, Vorschlag für den nächsten Import). Wen ein Import
angelegt hat, steht nicht noch einmal, sondern folgt aus dem gemeinsamen Vorgang. Zurücknehmen löscht diese Personen wirklich, solange keine andere Tabelle auf sie verweist (die einzige
Ausnahme von „Stammdaten nie löschen“); der `Importlauf` bleibt beendet als Nachweis stehen. Vorschau und Übernahme rechnen mit demselben Plan.

**Datenauskunft und Anonymisieren (FA-220, FA-221):** `Application/Datenschutz/Personendaten` ist die eine Liste aller Spalten mit Personenbezug, je
mit Überschrift für die Auskunft und Umgang beim Anonymisieren (löschen, schwärzen, behalten; abhängige Zeilen unter `Mit`). `DatenschutzTests` prüft,
dass jede Spalte, die auf `Person` zeigt, dort steht und dass alles, was auf eine zu löschende Zeile zeigt, mitgeht. Die Auskunft liest generisch über
diese Liste und löst Verweise auf Namen auf. Anonymisieren ist die zweite Ausnahme vom Löschverbot: `Datenbank.Datenschutzloeschung` erlaubt dem
`Zeitlichkeitswaechter` für genau ein Speichern, Versionen zu löschen und Spalten zu leeren; danach gilt die Regel wieder. Name und Geburtsdatum werden
als neue Version ersetzt (Jahrgang bleibt für die Statistik), die Tatsache steht in `Datenschutzschritt` (Ereignis, Art eingeschränkt, anonymisiert, angekündigt oder zurückgestellt; `Termin` ist der geplante Tag bzw. die Wiedervorlage). Den Plan der Automatik (FA-224) rechnet `DatenschutzDienst` jedes Mal aus diesen Schritten und der Frist; gespeichert wird nur, was geschah. Ausgaben von Personendaten (FA-225) stehen nur als `Vorgang` der Art „Daten ausgegeben“ (keine eigene Tabelle); `Ausgabeprotokoll` ist die eine Stelle, über die Tabellen (coreperfect `IAusgabeprotokoll`) und Datei-Endpunkte schreiben. Das Änderungsprotokoll (`Aenderungsprotokoll`, FA-216/FA-226) liest aus dem EF-Modell alle Spalten, die auf `Vorgang` zeigen, und zählt sie in einer Abfrage; Zurücknehmen geht nur bei rein bitemporalen Vorgängen und verlässt sich auf die Ausschlussbedingung, die eine Überschneidung mit späteren Angaben abweist. Vorgänge, die mehr berühren, nimmt ein `IFachlicheRuecknahme` ihrer Art zurück; das Protokoll bietet sie dann wie gewohnt an. **Zusammenführen doppelter Einträge** (FA-232, Klaus 22.12.2026) ist die dritte Ausnahme, hier von „Ereignisse und Stammsätze sind unveränderlich“: `Kern/Umhaengen` hängt alle Verweise (aus dem Modell) vom doppelten auf den bleibenden Eintrag um, bitemporale Sätze als neue Version (Erfassungsart Korrektur), Arbeitsdaten mit Vorgang, Ereignisse und Stammsätze per SQL in der Zeile. Jede umgehängte Zeile steht als `Umhaengung` (Ereignis) am Vorgang, so lässt sich genau zurücknehmen. Was am bleibenden Eintrag eine Eindeutigkeit verletzen würde (z. B. beide haben ein Wappen), bleibt beim doppelten und wird genannt. Der doppelte Eintrag endet (`BeendetDurchId`) und zeigt mit `ZusammengefuehrtInId` auf den bleibenden; `OrganisationsDienst.FindenOderAnlegenAsync` folgt dem, damit eine Meldung unter dem alten Namen den bleibenden findet. Für **Personen** (FA-233) gilt dasselbe Verfahren: Vergleich, Lücken und Ansichten kommen aus `CorePerfect.Personen` (WK-817), Tabellen und Überführen aus VereinPerfekt (`DublettenDienst`, Regeln je Tabelle). Statt am Stammsatz steht das Ergebnis in `Dublettenentscheidung` (Arbeitsdaten: verschieden oder zusammengeführt, je Paar höchstens eine geltende). Bitemporale Sätze füllen nur die Zeiten, die beim bleibenden leer sind; an die Person gebundene Geheimtexte werden dabei neu verschlüsselt. Namen von Resten beim doppelten Eintrag löst `Personenverbleib` auf. Sperren von Zugängen gibt es zweimal mit klarer Aufgabe: die technische Sperre der Anmeldung (coreperfect, Identity) und die fachliche `Zugangssperre` (bitemporal), die VereinPerfekt liest; coreperfect meldet jede Sperre über `IAnmeldeBruecke.GesperrtAsync`, damit beide gleich bleiben. Einschränken (FA-222) löscht wie Anonymisieren, schwärzt aber nicht und behält Name und Anschrift. Der Mitgliedsantrag zeigt auf keine Person; ihn finden beide über `Antragsentscheidung.PersonId` und löschen ihn ganz (`AntragDienst.AntraegeLoeschenAsync`). Geschwärzt wird mit `null`, wo die Spalte es erlaubt, sonst leer.

## Veranstaltungsrahmen (Modul 14)

Veranstaltung ist der gemeinsame Rahmen; Turnier, Laufevent, Konzert, Vorstellung, Versammlung, Ehrungen und Geselliges sind
**Programmpunkte** (FA-1408, eine Veranstaltung kann mehrere haben, z. B. Hauptversammlung mit Rahmenprogramm), die am Rahmen
hängen (eigene Tabellen mit Verweis auf die Veranstaltung, keine Typ-Spalten mit leeren Feldern). Organisation, Helfer, Catering und
Finanzen nutzen die Programmebene nicht und funktionieren für jede Art gleich.

| Tabelle | Zeitlichkeit | Inhalt |
| --- | --- | --- |
| `Veranstaltung` | Arbeitsdaten | Einheit, Name, Ort, `ErsterTag`, `Tage` (1 bis 31), Beginn; `LetzterTag` rechnet die Datenbank; beendet = abgesagt |
| `Veranstaltungsleitung` | Arbeitsdaten | zusätzlich benannte Leitung; die Leitung der Einheit, Vorstand und Geschäftsführung dürfen es ohnehin |
| `Programmpunkt` | Arbeitsdaten | Programm ohne eigene Fachtabelle (Ehrungen, Geselliges, Konzert …); `Turnier` und `Versammlung` verweisen selbst auf die Veranstaltung |
| `Aufgabe` | Arbeitsdaten | einzige Aufgabentabelle: hängt an höchstens einem von Veranstaltung, Programmpunkt, Turnier, Versammlung, Lauf, Sponsor, Förderantrag, Beschluss (Prüfbedingung); ohne Bezug ist es eine allgemeine Aufgabe |
| `Schicht` | Arbeitsdaten | Zeitfenster mit Bedarf; `Tagversatz` wie beim Programm, dazu Aufbau und Abbau bis 30 Tage davor und danach; freie Plätze werden gerechnet |
| `Schichtzusage` | Arbeitsdaten | eine geltende Zusage je Schicht und Person (eindeutiger Index); „sucht Ersatz“ und „erinnert“ als Verweis auf den Vorgang, bestätigte Minuten |
| `Servicestelle`, `Speiseangebot` | Arbeitsdaten | Stand, Ruheraum oder Fundbüro vor Ort je Veranstaltung, mit Speisekarte; alles öffentlich, daher keine Personenbezüge (FA-1415, FA-1416) |
| `Fremdwettbewerb`, `Fremdspiel`, `Einzelplatzierung` | Arbeitsdaten | Wettbewerb, den andere führen: gehört zu genau einer Mannschaft oder zu einem Auswärtsturnier; Spiele und bestätigte Plätze eigener Mitglieder (Modul 11) |
| `Wertungszahl` | Arbeitsdaten | DWZ, Elo, TTR oder Leistungsklasse eines Mitglieds zu einem Stand; jeder Stand eine Zeile, von Hand eingetragen (UC-1103) |
| `Fremdstand` mit `Fremdtabellenzeile` | Ereignis | ein Abruf oder Einfügen, bei Störung mit Meldung; Tabellenzeilen nur, wenn sich die Tabelle geändert hat |
| `Helfernachweis` | Bitemporal | Nachweis je Person und Art, unabhängig von Veranstaltungen |
| `Helferanfrage` | Ereignis | welche Einheit wann um Hilfe gebeten wurde; die Nachrichten selbst stehen im Postausgang |
| `Checklistenvorlage` | Arbeitsdaten | Name einer Vorlage; der Inhalt steht in den Fassungen |
| `Checklistenfassung`, `Checklistenpunkt` | Ereignis mit Unterzeilen | unveränderliche Fassung mit ihren Punkten, nie mit Personen; beim Anwenden entstehen eigenständige `Aufgabe`n |
| `Vorlagenanwendung` | Ereignis | aus welcher Fassung die Checkliste einer Veranstaltung entstand |

**Duplizieren** (`DuplizierDienst`, FA-1405) kopiert die Struktur einer Veranstaltung; `Veranstaltung.VorbildveranstaltungId` und `Aufgabe.VorbildaufgabeId` merken sich die
Herkunft. Vorschläge „wie im Vorjahr“ und Prüfhinweise werden daraus gerechnet und nie gespeichert. Jede Tabelle, die auf eine Veranstaltung, einen Programmpunkt, einen
Tagesordnungspunkt, eine Aufgabe oder eine Schicht verweist, steht in `DatenmodellTests` als Struktur oder als Live-Daten; eine neue Tabelle ohne diese Entscheidung lässt den Test scheitern.

`VeranstaltungsDienst` entscheidet, wer leitet und wer den Rahmen sieht; `AufgabenDienst` liefert Checkliste, Aufgabenkorb und „Heute“ aus denselben Zeilen.
Berechnet, nicht gespeichert: Datum der Frist (erster Veranstaltungstag plus `Fristtage`), Fortschritt, wer den Korb einer Rolle sieht, ob eine Rolle unbesetzt ist.

**Mehrere Tage** (FA-1420): Ein Datum steht nur an der Veranstaltung. `Programmpunkt`, `Turnier`, `Lauf`, `Versammlung`, `Kartenverkauf` und `Schicht` (`ITagespunkt`) tragen `Tagversatz` (0 = erster Tag) und einen
abweichenden Ort. Ihren Tag rechnet allein `Veranstaltung.Tag(…)`, in Abfragen `ErsterTag.AddDays(Tagversatz)`; den Ort `OrtVon(…)`. `LetzterTag` ist eine gerechnete Spalte, damit Listen ohne Kopie danach filtern.
Prüfbedingungen sichern Dauer und Vorzeichen; dass ein Versatz innerhalb der Dauer liegt, prüft `Tagesrahmen` im Dienst, weil es zwei Tabellen betrifft. `Auswaertsteilnahme` hat keinen Versatz, sie umfasst die ganze Fahrt.

| Welcher Tag zählt | Stellen |
| --- | --- |
| Tag des Teils | `VersammlungsDienst`, `SitzungsDienst`, `ProtokollDienst`, Beschlüsse, Ordnungen, Amtszeiten; `LaufDienst`, `LaufmeldeDienst`; `KartenDienst`, `KartenkaufDienst`, `AbendkasseDienst`, `EinlassDienst`; `TurnierDienst`, `MeldeDienst`, Startgeld, Adressen und Live, Löschfrist der Kaderdaten; Repertoire (Rechte, Musikfolge, Programmheft); Zusagen zu Aufführungen; „Heute“ je Teil; Sponsoren auf Folien; Alles-Suche |
| Tag der Schicht | `SchichtDienst` (Erinnerung, Mindestalter, Überschneidung), Pflichtstunden, Auswertung, Löschfrist |
| Letzter Tag oder Zeitraum | Listen, Kalender und Kalender-Abo, Absagen, `GastserviceDienst`, `FundbueroDienst`, Einladung zum Fest, Raumreservierung, Übertragen des Dienstplans, unterbesetzte Schichten, Vorabanfrage, Vergleich, Mitfahrten und Auswärtsliste, Fremdergebnisse |
| Erster Tag | Anlegen, Verlegen, Duplizieren, Checkliste, Antwortfristen, Planung und Budget, Fahrtkosten, Sortierung |

Verlegen verschiebt die einzigen festen Zeitpunkte mit: `Turnier.Meldeschluss`, `Lauf.Meldeschluss`, `Kartenverkauf.VerkaufBis` (gleiche Ortszeit, auch über die Zeitumstellung).

## Laufevents (Modul 23)

| Tabelle | Zeitlichkeit | Inhalt |
| --- | --- | --- |
| `Lauf` | Arbeitsdaten | Programmpunkt mit Meldefenster, Ausschreibung, Barrierefreiheit, Live-Takt; Tag als `Tagversatz`, Ort nur, wenn er vom Ort der Veranstaltung abweicht |
| `Laufwettbewerb`, `Startpreis` | Arbeitsdaten | Nummernkreis, Jahrgänge, Höchstzahl, Wertung; Preise als Zeilen mit Stichtag, Alter und Kontingent, der günstigste passende gilt |
| `Laufrabatt` | Arbeitsdaten | Rabattcode je Lauf in Prozent oder Euro; der `Laufstart` merkt sich nur, welcher galt |
| `Bestellung` | Arbeitsdaten | Zahler ohne Konto, für Läufe und Karten gemeinsam; Kontakt wird nach der Frist geleert (`Aufbewahrungsart.Bestellungen`, Vorgabe 90 Tage) |
| `Saalplan`, `Platzgruppe`, `Platz`, `Kartenverkauf`, `Kartenpreis`, `Karte` | Arbeitsdaten | Karten: gehalten, ausgestellt (`AusgestelltDurch`), eingelassen (`EntwertetDurch`); je Vorstellung und Platz höchstens eine gültige Karte (eindeutiger Index) |
| `Laufstart` | Arbeitsdaten | ein Startplatz; eine Begleitperson ist ein Start mit `BegleiteterStartId` |
| `Laufergebnis` | Ereignis | jede Korrektur eine neue Zeile; die Id der geltenden Zeile ist der Prüfcode der Urkunde |

Nicht gespeichert, sondern berechnet: Alter, Altersklasse, Plätze, freie Plätze, Preis vor der Anmeldung, Stand des Startgelds, Gültigkeit einer Urkunde.
`Forderung` hat genau einen Zahler, eine Person oder eine `Bestellung` (Prüfbedingung); so nutzen Startgelder Nummernkreis, GiroCode, Zahlung,
Kontoauszug und Storno der Beiträge, ohne dass Gäste als `Person` angelegt werden. `Namensfreigabe` gilt genau für eine Mannschaft oder einen Start.
Startnummern sind je Wettbewerb eindeutig (Index), die Nummernkreise eines Laufs überschneiden sich nicht (Prüfung im Dienst). Plätze, Nummern und
Ergebnisse eines Laufs laufen unter einer Sperre. `Platzabgleich` rückt jede Minute nach, gibt unbezahlte Karten frei und vergibt Nummern nach Zahlungseingang.

Der `LaufmeldeDienst` ist auf drei Dateien verteilt: Anmeldung, `Gruppe` (Tabelle) und `Umbuchung` (Ummelden, Übertragen). `Startplaetze.NeuBerechnenAsync` gleicht das Startgeld nach einer
Umbuchung an: offene Forderungen werden storniert und neu gestellt, gezahlte bleiben. `LaufausgabeDienst` und Einlass teilen sich den Kamerateil `wwwroot/kamera.js`.

Prüfung des Modells (30.12.2026): `Laufrabatt.LaufId` und der Weg vom Start über den Wettbewerb zum Lauf müssen zusammenpassen; der Dienst löst den Code nur innerhalb des Laufs auf. Das Kontingent
wird nicht gespeichert, sondern aus den belegten Plätzen gezählt. Rechnungsanschriften nutzen die Versandfelder der `Bestellung` und werden mit ihr gelöscht.

Prüfung des Modells (20.12.2026): Bewusste Doppelung: Ein Start führt über die Anmeldung und über den Wettbewerb zum Lauf; der Dienst stellt sicher, dass
beide gleich sind. Den Lauf an der Anmeldung wegzulassen ginge nicht, weil er nach dem Streichen aller Starts sonst verloren wäre. Turnier und Lauf
bleiben getrennte Tabellen: Gemeinsam sind nur Meldeschluss und Live-Takt.

## Versammlungen (Module 12 und 13)

`VersammlungsDienst` bereitet vor und lädt ein; wer zu einer Einheit gehört, wer stimmen und wer vorbereiten darf, entscheidet allein `Versammlungsrechte`.
Wer tagt, steht an der `Veranstaltung` (Verein, Abteilung, Gremium), deshalb gibt es keine eigene Spalte für die Art der Versammlung.

| Tabelle | Zeitlichkeit | Inhalt |
| --- | --- | --- |
| `Satzungsregel` | bitemporal | Frist, Quorum, Stimmrecht, Amtszeit … mit Fundstelle; ohne Zeile gilt `Satzungsregeln.Vorgabe` (⚑ Satzung) |
| `Versammlung` | Arbeitsdaten | Programmpunkt einer Veranstaltung: Form, Beginn, Onlinezugang; eröffnet und geschlossen durch Vorgang; beendet = abgesagt |
| `Versammlungsfunktion` | Arbeitsdaten | wer leitet, die Wahlen leitet oder Protokoll führt, je Aufgabe höchstens eine offene Zeile (FA-1209); beendet = abgegeben. Ersetzt zwei Spalten an `Versammlung` |
| `Tagesordnungspunkt` | Arbeitsdaten | Reihenfolge, Art, Titel, Erläuterung, Stand und Protokolltext; verweist auf einen Antrag oder den vertagten Punkt |
| `Versammlungsantrag` | Arbeitsdaten | Antrag eines Mitglieds (Person des Vorgangs); aufgenommen = ein Punkt verweist darauf |
| `Versammlungsunterlage` | Ereignis | Datei zu einem Punkt, oder Verweis auf den `Pruefbericht` (Prüfbedingung: genau eins von beiden) |
| `Versammlungsteilnahme` | Arbeitsdaten | Wer da ist, selbst, online oder mit Vollmacht vertreten; beendet = gegangen |
| `Abstimmung`, `Abstimmungsoption` | Arbeitsdaten | Wortlaut, Verfahren, Mehrheit, bei Wahlen Sitze und Amt; Antworten, Bewerbungen und Listen mit Stimmenzahl und Annahme; Personen einer Listenwahl verweisen auf ihre Liste |
| `Stimmausschluss` | Ereignis | wer bei einer Abstimmung nicht mitstimmt (§ 34 BGB, FA-1210); entsteht mit der Eröffnung, also vor jedem Stimmzettel, und sagt nichts über Stimmen |
| `Stimmurne` | Arbeitsdaten | Schlüsselpaar einer geheimen Abstimmung oder anonymen Umfrage (Prüfbedingung: genau eins). Der geheime Schlüssel liegt verschlüsselt mit dem Feldschutz und wird mit dem Ende gelöscht: Dann ist die Urne zu |
| `Stimmvermerk`, `Stimmnachweis`, `Stimmzettel`, `Stimmkreuz` | Ereignis ohne Vorgang | wer einen Stimmzettel bekommen hat; Nummer mit Unterschrift (daraus der Prüfcode); Stimmzettel und seine Kreuze. Zwischen den ersten dreien gibt es bewusst keinen Verweis. Ohne Zeitpunkt, mit zufälligen Ids |
| `Versammlungsprotokoll` | Ereignis | fertige Datei; eine Berichtigung ist eine neue Zeile mit Grund |
| `Protokollunterschrift` | Ereignis | Unterschrift auf dem Bildschirm (PNG) unter genau einer Fassung, je Person einmal (FA-1205) |
| `Beschluss` | Arbeitsdaten | gefasster Beschluss mit Stand; Wortlaut und Datum stehen an Abstimmung oder Umlauf, nur Nachträge tragen sie selbst (genau eine Herkunft, Prüfbedingung) |
| `Vertraulichkeit` | Arbeitsdaten | warum ein Beschluss nicht für alle Mitglieder lesbar ist: Thema, Person, Organisation; hängt an genau einem von Tagesordnungspunkt, Umlauf oder Beschluss. Beim Fassen bekommt der Beschluss eine eigene Zeile, weil aus einem Punkt mehrere Beschlüsse entstehen und jeder für sich aufgehoben wird; beendet = aufgehoben, mit Grund |
| `Umlaufverfahren`, `Umlaufstimme` | Arbeitsdaten | Abstimmung eines Gremiums ohne Sitzung, namentlich und bis zum Ende änderbar |
| `Ordnung`, `Ordnungsfassung` | Arbeitsdaten | Satzung und Ordnungen; Fassung mit Wortlaut, Beschluss und Tag der Eintragung im Vereinsregister, änderbar nur als Entwurf |
| `Ordnungsgeltung` | Bitemporal (je Ordnung) | welche Fassung wann gilt; ohne Geltung ist eine Fassung ein Entwurf |
| `Versammlungseinladung`, `Einladungsempfaenger` | Ereignis, Unterzeile | Nachweis je Person, für welches Mitglied und auf welchem Weg (Mail, Brief, nicht erreichbar) |

Berechnet, nicht gespeichert: ob rechtzeitig eingeladen wurde, ob ein Punkt rechtzeitig angekündigt war (es gibt eine rechtzeitige Einladung, die jünger ist als
der Punkt) und ob seit der letzten Einladung etwas geändert wurde. Damit das stimmt, lässt sich ein Punkt nach der Einladung nicht mehr umformulieren, nur ersetzen.
`AssistentDienst` legt Veranstaltungen aus mitgelieferten Vorlagen an (`Veranstaltungsvorlagen`, im Code, keine Tabelle) und ruft dafür die Fachdienste in einer Transaktion;
`Wahlregeln` berechnet fällige Wahlen aus Funktionen, angenommenen Wahlen und Amtszeiten, gespeichert wird davon nichts.
`SitzungsDienst` führt durch die Versammlung (`/versammlungen/{id}/sitzung`): Einlass mit QR-Code und Anmeldung, Beschlussfähigkeit, Abstimmung, Wahl, Mitschrift.
Das Ergebnis einer Abstimmung rechnet `Abstimmungsregeln`, gespeichert sind nur die Zahlen. Wie viele Stimmen im Saal waren, folgt aus den Zeitpunkten der Teilnahmen.

**Geheime Abstimmung (FA-1202, WK-1121):** `Wahlurne` gibt Stimmzettel aus und zählt, `StimmabgabeDienst` nimmt Stimmen an; er kennt keine angemeldete Person und hat keinen Zugang zu ihr.
1. Das Handy erzeugt eine zufällige Nummer und verdeckt sie. Der Server prüft das Stimmrecht, unterschreibt den verdeckten Wert und vermerkt die Person (`CorePerfect.Stimmgeheimnis`).
2. Das Handy deckt die Unterschrift auf und schickt Nummer, Unterschrift und Kreuze ohne Cookie an `POST stimme/{Urne}`. Geht die Antwort verloren, schickt es dasselbe noch einmal; jede Nummer zählt einmal.
3. Damit auch die Datenbank nichts verrät (Transaktionsnummer `xmin`, Speicherort, Reihenfolge), schreibt jede Ausgabe alle Vermerke der Urne gemischt neu, das Auszählen auch Nachweise und Stimmzettel.
4. Unter 5 Stimmen oder bei mehr Stimmen als ausgegebenen Stimmzetteln gilt die Abstimmung nicht, und die Urne wird geleert. Anonyme Umfragen behalten nach dem Ende nur die Summen und die Zahl der Antworten.
Der Stand vor dem 23.12.2026 trennte nur die Tabellen; in einer Probe ließen sich über `xmin` alle fünf Stimmen zuordnen. `SitzungTests` prüft, dass das nicht mehr geht.
Was bleibt: Wer den Server betreibt und während der Abstimmung mitliest, kann Uhrzeit und Internetadresse von Ausgabe und Stimme vergleichen; der Webserver führt für `/stimme/` deshalb kein Zugriffsprotokoll.
Wer das Programm verändert, kann es anders ausliefern. Wer den geheimen Schlüssel während der Abstimmung hat, kann Stimmen erfinden; das fällt nur auf, wenn es mehr werden als ausgegebene Stimmzettel. Sicherungen und das
Transaktionsprotokoll der Datenbank enthalten Zwischenstände; bei Umfragen über mehrere Tage lassen sich tägliche Sicherungen vergleichen. Wer den Browserspeicher löscht, nachdem der Stimmzettel ausgegeben ist, kann nicht mehr abstimmen.
Das Verfahren ist nicht vom BSI zertifiziert. Wahlen mit hohem Schutzbedarf gehören auf Papier (⚑ prüfen).

**Protokoll und Beschlüsse:** `ProtokollDienst` erzeugt die PDF aus Mitschrift und Ergebnissen; angenommene Beschlüsse kommen dabei in die Sammlung (`BeschlussDienst`,
`/beschluesse`). Danach lässt sich das Ergebnis nicht mehr berichtigen. Beschlüsse eines Gremiums lesen alle Mitglieder, außer sie sind
vertraulich (FA-1305, `Vertraulichkeit`); andere sieht, wer zur Einheit gehört. Im Umlauf
müssen alle zustimmen, außer die Regel „Umlauf mit Mehrheit“ ist eingetragen (⚑ § 32 Abs. 3 BGB).

**Satzung und Ordnungen (Modul 13):** `OrdnungsDienst`, `/ordnungen`. Ein Entwurf geht als PDF mit den Änderungen zu einem Tagesordnungspunkt und gilt erst mit Beschluss, bei der
Satzung erst nach der Eintragung im Vereinsregister (⚑ § 71 BGB; nicht eingetragene Vereine kreuzen das an). Gliederung und Vergleich rechnet `Ordnungstext`. Die Suche läuft
mit der deutschen Volltextsuche von PostgreSQL je Abschnitt über die heute geltenden Fassungen, ohne eigene Spalte und ohne Index: Ein Verein hat höchstens ein paar Dutzend Ordnungen.
Beschlüsse durchsucht das Programm nach Wortteilen. Die Werte für Fristen und Mehrheiten (`Satzungsregel`) trägt der Vorstand selbst ein; aus dem Text liest das Programm nichts heraus.

**Ämter nach der Wahl:** Eintragen darf nur, wer Versammlungen einberufen darf; eine Abteilungsversammlung vergibt nur Ämter ihrer Abteilung, „Systemverwaltung“ ist nicht wählbar.

Regeln aus der Satzung gelten für den Verein und seine Abteilungen; Gremien wie der Vorstand haben eigene Werte (kürzere Frist, keine Antragsfrist als Vorgabe).

Minderjährige ohne Stimmrecht bekommen die Einladung über ihre Eltern, stimmberechtigte Minderjährige und ihre Eltern beide.

## Training, Räume und Belegung (Modul 7)

Einzelne Termine werden nicht gespeichert, sondern aus vier Tabellen berechnet (`Terminplan`, reine Funktionen im Domain-Projekt):

| Tabelle | Zeitlichkeit | Inhalt |
| --- | --- | --- |
| `Raum`, `Raumangaben` | Stammsatz, bitemporal | Name, Art, übergeordneter Raum, Anschrift, Barrierefreiheit; Leeres gilt vom übergeordneten Raum |
| `Regeltermin`, `Regelterminangaben` | Stammsatz (Gruppe), bitemporal | Wochentag, Beginn, Ende, Raum; „ab Datum ändern“ ist eine neue Version, die Gültigkeit ist die Saison |
| `Gruppentermin` | Arbeitsdaten | ein einzelner Termin, über den etwas bekannt ist: Abweichung eines Regeltermins an einem Tag oder Zusatztermin; abgesagt = beendet |
| `Ferienzeit` | Arbeitsdaten | Ferien einer Einheit und ihrer Gruppen; `Importkennung` = UID der Kalenderdatei |
| `Raumsperre` | Arbeitsdaten | gesperrter Raum samt Teilen; seit 21.12.2026 von den Ferien getrennt (vorher gemeinsam in `Sperrzeit`); auf Wunsch wegen eines Mangels (`MangelId`), dann endet sie mit ihm |
| `Raumreservierung` | Arbeitsdaten | Raum, Person, Zeitraum, Zweck, Veranstaltung (optional); `FreigegebenDurchId` leer = Anfrage, die den Raum schon freihält |
| `Raumkapazitaet` | Arbeitsdaten | Personenzahl je Raum und Nutzung |
| `Merkmal`, `Merkmalauswahl`, `Raummerkmal` | Arbeitsdaten | Katalog des Vereins, seine Auswahlwerte und der Wert je Raum (Prüfbedingung: genau eine Wertspalte) |
| `Gruppeneinstellung` | bitemporal | Zusagepflicht einer Gruppe; ohne Zeile gilt Abmelden |
| `Rueckmeldung` | Ereignis | Zu- oder Absage einer Person zu einem Auswärtsturnier oder einem Termin (Prüfbedingung: genau eins); die letzte gilt |
| `Vertretungsanfrage` | Arbeitsdaten | Frage an eine Person, einen Termin zu leiten, mit Antwort; beendet = erledigt. Eindeutig: eine laufende Anfrage je Person und höchstens eine Zusage je Termin |
| `Abwesenheit` | Arbeitsdaten | Person, Gruppe (nur wenn die Leitung für ihre Gruppe einträgt), erster und letzter Tag, wer die Aufgaben sieht, ob Termine abzusagen sind (gilt auch für später angelegte); kein Grund. Beendet = „doch da“. `Rueckmeldung` und `Vertretungsanfrage` verweisen darauf, wenn sie daraus entstanden sind |
| `Abwesenheitsreihe` | Ereignis (Unterzeile) | Wen das System nacheinander fragt, einmal je Abwesenheit; wer schon gefragt ist, steht nur in `Vertretungsanfrage` |
| `Ordner`, `Datei` | Arbeitsdaten | Ablage; hängen entweder an der Einheit oder am Ordner darüber (Prüfbedingung). Der oberste Ordner ist die Einheit selbst, ohne Zeile. Beendete Datei = im Papierkorb |
| `Dateiversion` | Ereignis | Unveränderlicher Inhalt je Fassung; Größe und neueste Nummer werden gerechnet. `Text` ist der beim Ablegen entnommene Suchtext |
| `Dateifreigabe` | Arbeitsdaten | Link nach außen auf eine Datei, nur Hash des Codes, mit letztem Tag; beendet = widerrufen |
| `Freigabeabruf` | Ereignis | Datei über den Link geöffnet, ohne Person |
| `Umfrage`, `Umfragepunkt` | Arbeitsdaten | Frage an eine Einheit und ihre wählbaren Antworten (Text oder Termin, Prüfbedingung). Gefragte und Ergebnis werden gerechnet; nur bei anonymen Umfragen steht nach dem Ende die Zahl der Stimmen am Punkt. Höchstens ein festgelegter Termin je Umfrage |
| `Umfrageantwort` | Arbeitsdaten | Ja, Vielleicht oder Nein eines Mitglieds zu einem Punkt, änderbar bis zur Frist; wer für ein Kind geantwortet hat, steht im Vorgang |
| `Formular`, `Formularfeld` | Arbeitsdaten | Freies Formular an eine Einheit und seine Fragen; mit `Code` auch öffentlich. Fragen ändern sich nur ohne Antworten |
| `Formularantwort`, `Formularwert` | Arbeitsdaten | Ausgefülltes Formular, je Mitglied höchstens eins; ohne Person kam es über die öffentliche Seite. Ein Wert je beantworteter Frage, Datum und Zahl in fester Schreibweise |
| `Besetzungsposten`, `Besetzung` | Arbeitsdaten | Rolle, Stimme oder Position einer Gruppe und wer sie als Erst- oder Zweitbesetzung hat |
| `Probenabschnitt`, `Abschnittsposten` | Arbeitsdaten | Szene, Stück oder Übung mit Reihenfolge und die Posten darin; ohne Posten = ganze Gruppe |
| `Terminabschnitt` | Arbeitsdaten | Probenplan: welcher Abschnitt an welchem Termin dran ist |
| `Gast` | Arbeitsdaten | Nichtmitglied bei einer Gruppe, aus einem Mitgliedsantrag oder mit Namen (Prüfbedingung: genau eins); verschwindet mit dem letzten Besuch |
| `Gastbesuch` | Arbeitsdaten | Gast war bei diesem Termin; keine Zeile = nicht da |
| `Anwesenheit` | Arbeitsdaten | eine Zeile je Termin und Person mit Rolle und Stand; Minuten nur und immer bei anwesender Leitung (Prüfbedingung) |

- Es gibt keine gemeinsame Tabelle „Ressource“ für Räume und Gegenstände: Räume sind bitemporal und haben Teilflächen, Gegenstände Nummer, Wert und Ausleihe. Gemeinsam sind die
  Tabellen der Instandhaltung (nächster Abschnitt) und die Regeln in `CorePerfect.Ressourcen` (Überschneidung im Raumbaum, Mangelablauf, Prüfintervall), dazu die Bausteine
  `Wochenplan`, `Mangelliste`, `Pruefliste`, `Mangelmeldung` und `Objektetiketten` in `CorePerfect.Oberflaeche`; coreperfect selbst hat keine Tabellen.
- Abweichung und Zusatztermin sind eine Tabelle (Prüfbedingung: Regeltermin xor Einheit), damit spätere Angaben zum einzelnen Termin
  (Zusagen, Anwesenheit) genau ein Ziel haben. Die Zeile entsteht erst, wenn es zu dem Tag etwas zu speichern gibt.
- Wer zu einer Probe eingeladen ist, wird aus Probenplan und Besetzung berechnet und nie gespeichert. Das Repertoire (Modul 27) hängt sich an
  `Probenabschnitt` und legt keine zweite Stückliste an, siehe „Repertoire und Aufführungen“.
- `Vertretungsanfrage` ist keine `Rueckmeldung`: Gefragt ist jemand von außerhalb der Gruppe, die Zusage ist je Termin eindeutig und gibt Rechte.
- `Gast` ist keine `Person` (keine Akte, kurze Frist) und `Gastbesuch` keine `Anwesenheit`: Rolle, Stand und Minuten gibt es dort nicht, und Quoten und
  Beiträge können Gäste so nie versehentlich mitzählen. Die Zahl der Besuche wird gerechnet.
- `Rueckmeldung` ersetzt die frühere `Auswaertsrueckmeldung`: eine Tabelle für dieselbe Aussage, nicht eine je Modul.
- `Anwesenheit.Rolle` steht in der Zeile, obwohl Mitgliedschaft und Funktion bekannt sind: Sie hält fest, als was jemand an diesem Tag da war
  (z. B. Vertretung), und ändert sich nicht, wenn eine Funktion später endet. Summen und Quoten werden gerechnet, nie gespeichert.
- `Terminschluessel` (Regeltermin und Plantag bzw. Zusatztermin) benennt jeden Termin, auch ohne Zeile; daraus entsteht die
  gleichbleibende Kennung im Kalender-Abo.
- `Aufgabe` als einzige Aufgabentabelle, auch für Checklisten von Veranstaltungen (FA-1805). Die Frist einer Veranstaltungsaufgabe
  ist eine Zahl von Tagen, kein gespeichertes Datum; gerechnete Hinweise auf „Heute“ bekommen keine Zeile.
- Ein Training ist keine `Veranstaltung`: Diese trägt einmalige Anlässe mit Programmpunkten, Fundsachen und Mitfahrbörse.
- Doppelbelegung wird nach dem Schreiben in derselben Transaktion geprüft; die Sperre `raumbelegung` ordnet gleichzeitige Änderungen.
  Ohne Einverständnis wird zurückgerollt. Eine Datenbankbedingung kann das nicht leisten, weil Serien, Ausfälle und Teilflächen berechnet sind.

## Repertoire und Aufführungen (Modul 27)

Im Bau seit 27.12.2026: Alle Tabellen gibt es. Neu sind nur Werk, Teile, Programmfolge und Rechte; Besetzung, Probenplan, Inventar, Ausleihe, Veranstaltung und Verlag (`Organisation`) bleiben, wo sie sind.

| Tabelle | Zeitlichkeit | Inhalt |
| --- | --- | --- |
| `Werk` | Arbeitsdaten | Fassung, die der Verein aufführt: Art, Titel, Dauer, Schwierigkeit, Verlag (`Organisation`), Verlagsnummer, Standardnummer (ISMN oder ISBN), Jahr, ISWC, GEMA-Werknummer, Schutz laut Verein, Kennung im Katalog der DNB; beendet = ausgemustert |
| `Urheber`, `Werkbeitrag` | Arbeitsdaten | Name (Nachname, Vorname) und sein Beitrag zum Werk (Komposition, Bearbeitung, Text …). Ein Urheber ist keine `Person`: keine Akte, keine Mitgliedschaft |
| `Werkteil` | Arbeitsdaten | Stimme, Rolle oder Position eines Werks mit Reihenfolge, Gruppe und „darf fehlen“ |
| `Werkmaterial` | Arbeitsdaten | Inventarstück gehört zu einem Werk xor einem Werkteil (Prüfbedingung), Anzahl und Form (Großdruck, Braille …) |
| `Postenteil` | Arbeitsdaten | welcher `Besetzungsposten` welchen `Werkteil` übernimmt (eindeutig je Paar) |
| `Programmfolge` | Arbeitsdaten | Zeile je `Programmpunkt`: Werk xor freier Titel (Prüfbedingung), Position, Ensemble (`Einheit`), `Zugabe`, Angaben zur Meldung (Mitwirkende, Sätze, Ausschnitt, Tonträger, im Handel; nur beim Werk), Dauer beim freien Titel oder wenn anders gespielt als am Werk, `BestaetigtDurchId` = wirklich gespielt; beendet = gestrichen |
| `Musikmeldung` | Ereignis | Programmpunkt, Art (Veranstaltung, Musikfolge), Stand (erledigt, nicht nötig, doch offen), Tag und Kennung nur bei „erledigt“ (Prüfbedingung); die jüngste je Art gilt |
| `Meldevorlage` | Ereignis | leere Excel-Vorlage der GEMA als Datei mit Version; die jüngste gilt. Eigene Tabelle, weil die Ablage einer Einheit gehört und dort jemand die Datei verschieben oder löschen könnte |
| `Auffuehrungsrecht` | Arbeitsdaten | Werk, Verlag, Zeitraum, höchste Zahl der Vorstellungen, Abgabesatz, Mindestbetrag, auf Wunsch der Vertrag als `Datei` der Ablage |
| `Rechteschritt` | Ereignis | nächster Stand eines Aufführungsrechts; der geltende Stand ist der letzte Schritt (Muster `Mangelschritt`) |
| `Meldefrist` | Bitemporal | Regel des Vereins je Art (`Meldeart`, gemeinsam mit `Musikmeldung`, `Aufgabe` und `Checklistenpunkt`): Tage oder Arbeitstage vor oder nach Aufführung bzw. erster Probe; fehlt eine, gilt die Vorgabe |

Dazu Spalten an vorhandenen Tabellen:

- `Probenabschnitt.WerkId`: Ein Musikstück ist ein Abschnitt, ein Theaterstück hat viele (Szenen). `Titel` wird leer, wenn der Abschnitt das ganze Werk ist, damit der Titel nicht doppelt steht (Prüfbedingung: Titel oder Werk).
- `Ausleihe.WerkteilId`: nur die 2. Klarinette aus dem Satz. Ohne Angabe ist wie bisher das ganze Inventarstück ausgegeben. Ein Satz kann dann mehrere laufende Ausleihen haben, je Teil höchstens so viele wie `Werkmaterial.Anzahl`.
- `Aufgabe` und `Checklistenpunkt` bekommen statt der Zahl der Tage auf Wunsch die Art der `Meldefrist` (Prüfbedingung: höchstens eins von beiden), damit dieselbe Frist nicht zweimal gepflegt wird.

**Warum `Postenteil` und nicht `Werkteil` direkt besetzen?** Im Orchester besteht „1. Trompete“ dauerhaft und spielt in jedem Werk einen anderen Teil; im Theater entsteht der Posten „Räuberhauptmann“ für genau ein Stück.
Die Verknüpfung trägt beides, und die Tabelle `Besetzung` bleibt die einzige Antwort auf „wer spielt was“. Ist ein Abschnitt das ganze Werk, ergeben sich seine Posten aus `Postenteil`; nur Szenen nennen sie über `Abschnittsposten`.

**Gerechnet, nie gespeichert:** fehlendes Material, unbesetzte Teile, Gesamtdauer, zuletzt aufgeführt, Tag der Frist, überfällige Meldung, ob eine Vorstellung durch ein Aufführungsrecht gedeckt ist (Werk, Tag, Zahl der Vorstellungen).

**Geprüft nach dem Bau (27.12.2026):** `Auffuehrungsrecht` nennt den Verlag selbst, auch wenn er am `Werk` steht: Vertragspartner und heutiger Verlag sind zwei Tatsachen. `Werk.Katalogkennung` erkennt eine schon übernommene Ausgabe
wieder; Titel und Verlag gehören danach dem Verein und werden nicht nachgeführt. Weitere Doppelungen gab es nicht.

**Geprüft auf Doppeltes (26.12.2026):** `Musikmeldung` und `Auffuehrungsrecht` bleiben getrennt, weil die eine an der Aufführung und das andere am Werk hängt und nur das Recht Bedingungen hat; eine gemeinsame Tabelle „Rechte“
hätte je Art leere Spalten. Gemeinsam ist nur die Fristregel. Beim Duplizieren einer Veranstaltung ist `Programmfolge` Struktur, `BestaetigtDurchId` und `Musikmeldung` sind Live-Daten (`DatenmodellTests`).
`Urheber` und `Werkbeitrag` haben die niedrigste Schutzstufe „im Verein sichtbar“ (WK-1201). Katalogabfrage und Fristrechnung mit Arbeitstagen entstehen zuerst in coreperfect (WK-1604).

## Einladungen, Antwort-Link und Besetzungsprüfung (Modul 7)

Umgesetzt am 27.12.2026. Neu ist nur die kleine Tabelle `Zustellwunsch`; sonst wird eine vorhandene verallgemeinert, andere bekommen Spalten.

| Tabelle | Änderung |
| --- | --- |
| `Veranstaltungseinladung` → `Einladung` (Ereignis) | Ziel ist genau eins von `VeranstaltungId`, `GruppenterminId`, `ProgrammpunktId`; eingeladen ist `EinheitId` xor `PersonId` (Aushilfe, dann mit `BesetzungspostenId`). `AntwortBis` und Text wie bisher |
| `Rueckmeldung` (Ereignis) | zusätzliches Ziel `ProgrammpunktId`; `Antwort` leer = wieder offen (zurückgenommen, FA-714); `DirektAusMail` unterscheidet den Klick in der Mail von der Schaltfläche auf der Seite |
| `Zugangslink` (Arbeitsdaten) | neue Art `Antwort` mit `EinladungId`, `PersonId` (wer antwortet) und `FuerPersonId` (für wen, z. B. das Kind). Je Nachricht und Termin ein neuer Link, weil nur der Hash bleibt; bis zum Versand steht der Code verschlüsselt in `CodeGeschuetzt`. Ebenso die Art `Helfen` (Helferanfrage) mit `PersonId` und `VeranstaltungId` |
| `Besetzungsposten`, `Abschnittsposten` (Arbeitsdaten) | `Mindestzahl` und `Wunschzahl`; am Abschnitt leer = wie am Posten |
| `Besetzung` (Arbeitsdaten) | Art „kann übernehmen“; `ProbenabschnittId` leer = allgemein, sonst nur für dieses Stück |
| `Gruppeneinstellung` (bitemporal) | `EinladenTageVorher`; leer = nur von Hand |
| `Zustellwunsch` (Arbeitsdaten, neu) | höchstens eine Zeile je Person: Mitteilung, Mail oder beides für Einladungen und Erinnerungen. Keine Zeile = beides. Nicht am `Pushabo`, weil es je Gerät besteht, und nicht am `Zugang`, der ein Stammsatz ohne Merkmale ist |
| `Postausgangseintrag` | `EinladungId`, damit der Ersatz durch Mail und die Erinnerung ihre Einladung finden |

- **Mehrere Termine in einer Mail** sind mehrere `Einladung`-Zeilen desselben Vorgangs. Die Antwortseite findet die übrigen Termine über diesen Vorgang und dieselben beiden Personen; eine Tabelle „Einladungsrunde“ ist nicht nötig.
- **Wer geantwortet hat,** steht im `Vorgang` (Kanal `Zugangslink`, `ZugangslinkId`). Das Ende des Links ergibt sich aus dem Beginn des Termins und wird nicht gespeichert; Widerruf wie überall über `BeendetDurchId`.
- **Eingeladene Mitglieder** werden weiter aus Mitgliedschaft, Besetzung und Probenplan berechnet. Bei einer Aufführung sind es die Posten der Programmfolge, sonst die ganze Einheit. „Kann übernehmen“ lädt niemanden ein.
- **Gerechnet, nie gespeichert:** „gut besetzt“, „knapp“, „fehlt“, Vorschläge zum Einspringen, offene Antworten, ob eine Antwort durch eine neuere Einladung überholt ist.
- **Endpunkte ohne Anmeldung:** `/antwort/{code}` (GET, nur lesen), POST zum Antworten, `/antwort/{code}/termin.ics`. Sie stehen in `Abrufgrenzen` (WK-203) bei den Adressen „vor Ort“, weil viele aus einem Vereins-WLAN klicken können;
  `Referrer-Policy: no-referrer`, `noindex`, `no-store`, der Code nie in Protokollen. Im Postausgang steht statt des Codes ein Platzhalter mit der Id des Links; erst beim Versand setzt `Einladungspost.Einsetzen` ihn ein, danach wird `CodeGeschuetzt` geleert.
- **Ersatz durch Mail** (FA-723) stellt eine Automatik ein, nicht der Adapter: Sie liest Einladungen ohne Antwort, `Zustellversuch` und eingeschaltete Geräte. Ob ersetzt werden muss, wird gerechnet; der neue Eintrag im Postausgang ist der Nachweis und verhindert eine zweite Mail.
- **Antwort aus der Mitteilung** (FA-724): `sw.js` bekommt `actions` und im `notificationclick` den POST an `/antwort/{code}`. Der Code steht in der verschlüsselten Nutzlast; ohne Unterstützung für Schaltflächen bleibt das Antippen.
- **Duplizieren** einer Veranstaltung übernimmt weder Einladungen noch Antworten (FA-1405).
- **Zuerst in coreperfect** (WK-1604), ohne Tabellen: Antwortseite mit Skript und die Regeln aus FA-714 (auch für Termine in den anderen Anwendungen), Bedarf und Vorschläge als reine Funktion (Zuordnung ohne Doppelverplanung),
  Wahl des Wegs und Ersatzregel in `CorePerfect.Post`.
  Die Kalenderdatei gibt es dort schon (`Kalenderausgabe`). Die Regeln stehen dort als WK-1122 bis WK-1124.

**Normalformen (27.12.2026, nach dem Bau):** `Einladung` hat neben dem Ziel die `EinheitId` der Eingeladenen; bei Terminen weicht sie nie ab, bei Festen und Aufführungen schon, deshalb bleibt sie. `EinladungId` am `Postausgangseintrag` nennt bei mehreren Terminen den ersten; die übrigen ergeben sich aus dem Vorgang.

**Geprüft auf Doppeltes (27.12.2026):** „Kann übernehmen“ ist keine eigene Tabelle „Fähigkeit“, weil sie dieselben Angaben hätte wie `Besetzung` (Person, Posten, Stück). `Vertretungsanfrage` bleibt getrennt: Sie gibt der Vertretung der Leitung Rechte.

### Vorabanfrage, Spiele und „antwortet selbst“ (FA-506, FA-725 bis FA-728)

Gebaut am 27.12.2026.

| Tabelle | Änderung |
| --- | --- |
| `Terminstand` (Ereignis, neu) | `VeranstaltungId`, Stand „angefragt“ oder „zugesagt“, beim Anfragen `EntscheidungBis`. Der letzte gilt, keine Zeile = fester Termin. Abgelehnt oder zurückgezogen = `Veranstaltung` beendet wie bisher |
| `Selbstantwort` (bitemporal, neu) | je Kind der Zeitraum, in dem es selbst antwortet; wer es eingestellt hat, steht im Vorgang |
| `Einladung` | weitere Ziele `AuswaertsteilnahmeId`, `TurniermannschaftId`, `FremdspielId`; `AntwortenGelten`: Die Einladung zum festen Termin fragt nicht neu, bisherige Antworten zählen weiter |
| `Kaderbedarf` (Arbeitsdaten, neu) | `Mindestzahl` und `Wunschzahl` nur für ein Spiel, höchstens eine Zeile je Spiel. Eigene Tabelle, weil die Zahl zum Spiel gehört und nicht zu einer von mehreren Einladungen |
| `Rueckmeldung` | weitere Ziele `TurniermannschaftId`, `FremdspielId` |
| `Gruppeneinstellung` | `Mindestzahl` und `Wunschzahl` der Mannschaft |
| `Auswaertsteilnahme` | `RueckmeldungBis` und `WeitergeleitetDurchId` entfallen, beides steht an der `Einladung` |

- **Der Stand hängt am Termin, nicht an der Einladung:** Er gilt für alle Gefragten gleich, und die spätere Entscheidung ändert ihn an einer Stelle. Er steht an der `Veranstaltung`, weil Auswärtsturniere und Auftritte beide dort hängen.
- **Gerechnet, nie gespeichert:** „zugesagt (aus Vorabanfrage)“ folgt daraus, dass die Antwort älter ist als der Stand „zugesagt“; ebenso ob der Kader vollständig ist.
- **„Ich könnte“ ist keine neue Antwortart:** Gespeichert wird eine Zusage. Was sie bedeutet, sagt der Stand des Termins.
- **Wer antworten darf** entscheidet weiter eine Stelle; Zu- und Absagen bekommen dort eine eigene Prüfung, damit „antwortet selbst“ nicht auch Mitfahrten, Schichten oder Beiträge öffnet (heute nutzen sie alle `VertreteneAsync`).
- **In coreperfect:** Kalenderstatus „vorläufig“ und „bestätigt“ (`Kalendertermin.Fest`, WK-1125). Die Ein-Klick-Antwort passt unverändert, nur die Beschriftungen sind andere.

**Normalformen (27.12.2026, nach dem Bau):** `Terminstand.EntscheidungBis` hängt nur am Eintrag „angefragt“ und ist sonst leer (Prüfregel in der Datenbank). `Einladung.EinheitId` folgt bei Spielen aus dem Ziel, bleibt aber wie bei Proben, damit alle Einladungen gleich gelesen werden.
Ob der Kader vollständig ist, wer schon vor der Zusage geantwortet hat und ob ein Kind alt genug ist, wird gerechnet und nie gespeichert.

## Instandhaltung von Räumen und Gegenständen (Modul 7 und 16)

| Tabelle | Zeitlichkeit | Inhalt |
| --- | --- | --- |
| `Mangel` | Arbeitsdaten | Raum xor Gegenstand, Text, Dringlichkeit, „nicht benutzen“, freiwilliger Kontakt; beendet = behoben oder abgelehnt |
| `Mangelschritt` | Ereignis | nächster Stand mit Bemerkung (Grund im Vorgang); der Stand eines Mangels ist der letzte Schritt und wird nicht gespeichert |
| `Mangelbild` | Arbeitsdaten | Foto zum Mangel (Verweis auf `Bild`) |
| `Prueffrist`, `Pruefung` | Arbeitsdaten, Ereignis | Raum xor Gegenstand, Abstand in Monaten, fester Stichtag; Fälligkeit wird aus den Prüfungen berechnet |
| `Betreuung` | Arbeitsdaten | wer zuständig ist: genau eines von Raum, Gegenstand, Raumart, Inventarkategorie (FA-1606) |

`Raum.Code` und `Inventarstueck.Code` sind die acht Zeichen auf dem Etikett (`/o/{code}`, ohne verwechselbare Zeichen); die Inventarnummer bleibt daneben. Bot-Schutz
(`AddBotschutz`, `Rechenaufgaben`) und der Annahmeweg für Meldungen (`MapMangelmeldung`) liegen seit 21.12.2026 in `CorePerfect.Oberflaeche`; der Mitgliedsantrag nutzt sie mit.

## Eigene Auswertungen (Modul 17)

Rechnen, Verdecken kleiner Gruppen, Formular und Diagramme kommen aus `CorePerfect.Auswertung` und `CorePerfect.Oberflaeche`. Hier liegen `Vereinsauswertung` (Kennzahlen), `Auswertungsrechte` (wer welche auswertet)
und `Auswertungsspeicher`. Ergebnisse werden nirgends gespeichert.

| Tabelle | Zeitlichkeit | Inhalt |
| --- | --- | --- |
| `Auswertungsfrage` mit `Frageaufteilung`, `Fragefilter` | Ereignis | Kennzahl, Zeitraum, Darstellung; je Aufteilung und je Filterwert eine Zeile. Dieselbe Frage steht nur einmal da |
| `Auswertungsvorlage` | Arbeitsdaten | Titel, Verweis auf die Frage, geteilt, Kachel; gehört der Person des anlegenden Vorgangs |
| `Auswertungslauf` | Ereignis | wer welche Frage gestellt hat, je Tag einmal, bei Ablehnung mit Grund. Grundlage für den Vergleich mit früheren Abfragen; diese werden dafür mit heutigen Daten neu gerechnet |

Einschränkung: Der Vergleich sieht nur Abfragen derselben Person und nur die Gesamtheit der gezählten Personen; Absprachen zwischen zwei Personen erkennt er nicht.

## Einbettung in Vereinswebsites

Muster aus dem Webshop von VhsPerfekt (`docs/webshop.md`, `docs/spezifikation/buchungs-shop-plugin.md`): eine Logik in VereinPerfekt,
dünne Hüllen für jedes Websystem. Vereinswebsites laufen meist mit WordPress, Joomla, TYPO3 oder einem Baukasten (Jimdo, Wix, IONOS);
Baukästen erlauben oft nur HTML-Elemente, die als iframe dargestellt werden – deshalb gibt es jede Komponente auch als iframe.

| Baustein | Für | Inhalt |
| --- | --- | --- |
| Öffentliche API `/api/v1/oeffentlich` | alle | OpenAPI 3.1, versioniert; Katalog, Verfügbarkeit, Warenkorb, Buchen mit `Idempotency-Key`, Mitgliedsantrag; Ablehnungen mit Begründungscode und Text |
| Web-Komponenten | eigene Seiten, WordPress, Joomla, TYPO3 | ein Script-Tag, Shadow DOM, ohne Framework: `<verein-mitgliedsantrag abteilung="fussball">`, `<verein-shop>`, `<verein-sponsoren>`, `<verein-karten veranstaltung="…">`, `<verein-lauf>`, `<verein-spenden kampagne="…">`, `<verein-ergebnisse turnier="…">`; Farben und Schrift über CSS-Variablen |
| iframe-Seiten | Baukästen (Jimdo, Wix u. a.) | dieselben Komponenten als eigene Seite `/einbetten/…`, Höhe passt sich per `postMessage` an, Farben per Parameter |
| WordPress-Plugin `vereinperfekt` | WordPress | Gutenberg-Blöcke und Shortcodes (`[vereinperfekt_antrag abteilung="fussball"]`), Einstellungsseite mit Adresse und Schlüssel; lädt nur die Web-Komponente |
| TYPO3-Extension `vereinperfekt` (zuerst, Klaus 19.12.2026) | TYPO3 | Plugins für Redakteure; optional serverseitige Artikelliste über Delta-Abgleich (`?geaendertSeit=`) für Suchmaschinen wie in VhsPerfekt |
| Direktlink und QR-Code | Aushang, Social Media, ohne Website | Seite unter der VereinPerfekt-Adresse, z. B. `https://verein.example.org/antrag/fussball` |

Regeln: Die Website speichert nie Personendaten, Formulardaten gehen direkt vom Browser an VereinPerfekt. CORS nur für die im
Vereinsprofil eingetragenen Websites, Rate-Limits, Bot-Schutz ohne Drittanbieter (Rechenaufgabe im Browser wie in VhsPerfekt),
Einwilligungen mit Version und Zeitpunkt. Alle Komponenten erfüllen WCAG 2.2 AA (Q-21) auch im iframe; Kasse und Zahlung können
auf eine Seite von VereinPerfekt wechseln. Der Verwaltungsbereich erzeugt die Code-Schnipsel zum Kopieren und zeigt eine Vorschau.

Umgesetzt in I2 Teil 9 (19.12.2026) für den Mitgliedsantrag:

- `GET /api/v1/oeffentlich/beitrag?alter=9&abteilung=<id>` liefert den voraussichtlichen Jahresbeitrag (UC-310), 204 ohne Beitragsordnung; nie das Geburtsdatum übergeben.
- `GET /api/v1/oeffentlich/antrag` liefert Abteilungen (mit Schlüssel wie `fussball-e-jugend`), Fassung der Einwilligungen und eine
  signierte Rechenaufgabe (Data Protection, 30 Minuten gültig); `POST /api/v1/oeffentlich/mitgliedsantrag` prüft Aufgabe (16 Nullbits,
  mindestens drei Sekunden nach dem Laden, jede nur einmal; nach einem fachlichen Fehler wieder frei), Honigtopf-Feld und dann
  `AntragDienst.EinreichenAsync`. Antworten: `{ ok, text, code }`, fachliche Fehler mit 422.
- Webschutz aus coreperfect ist eingeschaltet (`AddWebschutz`/`UseSicherheitsheader`: CSP, `X-Frame-Options`, Rate-Limit je IP für
  `/api/v1/oeffentlich` und `/fundbuero/verlust`). `UseAntragsFreigabe` prüft den Origin gegen `Einbettungsseite`; nur dann CORS-Header,
  sonst 403. `/einbetten/mitgliedsantrag` darf nur in eingetragenen Websites im Rahmen stehen (`frame-ancestors`).
- `wwwroot/einbetten/verein.js`: Web-Komponente mit Shadow DOM und konstruiertem Stylesheet (fällt nicht unter `style-src`),
  übernimmt die Schrift der Seite, Attribute `abteilung`, `farbe`, `quelle`, `server`, `ohne-titel`; `rahmen.js`/`iframe-hoehe.js`
  melden bzw. setzen die iframe-Höhe. Dieselbe Komponente steckt in `/antrag` und `/antrag/{abteilung}`.
- TYPO3-Extension in `einbettung/typo3/vereinperfekt` (TYPO3 13.4/14, Inhaltselement mit FlexForm für Abteilung, Farbe, Server);
  in TYPO3 14.3 geprüft.
- WordPress-Plugin in `einbettung/wordpress/vereinperfekt` (ab 6.5): dynamischer Block (Editor-Skript ohne Build-Schritt) und
  Shortcode `[vereinperfekt_antrag]`, Einstellungsseite für die Serveradresse; in WordPress 6.9 geprüft.
- QR-Code (QRCoder über `CorePerfect.Sicherheit.QrCode`, kein neues Paket) und Aushang A4 zeigen auf `Verein:OeffentlicheAdresse`; steht dort
  nur der eigene Rechner, warnt die Seite.
- Eingangsbestätigung (bei Minderjährigen auch an die erziehungsberechtigte Person): `Postausgangseintrag` geht an genau einen Empfänger, `EmpfaengerPersonId` oder `MitgliedsantragId` (geprüft in der
  Datenbank), eingestellt in derselben Transaktion wie der Antrag, Kanal `OnlineAntrag`.
  Über der Mailgrenze wird der Eintrag mit `Unterdrueckt = Mailgrenze` nur dokumentiert; der Versand übergeht ihn.

## Mitglieder-App

- `HeuteDienst` sammelt Termine aus den Fachmodulen (heute Auswärtsturniere und eigene Turniere) und rechnet, für wen die angemeldete
  Person antworten darf. Die Startseite ist statisch gerendert mit einfachen Formularen, ohne Blazor-Verbindung.
- Das Kalender-Abo ist ein `Zugangslink` (Art Kalender, höchstens einer je Person gültig) und speichert nur den SHA-256-Hash; `/kalender/abo/{code}.ics` ist ohne Anmeldung abrufbar und unterliegt dem Rate-Limit.
- `wwwroot/sw.js` hält nur die Offline-Seite und die leere Seite `hinweise-offline.html` sowie die Feld-Seite ohne Daten (`feld-offline.html`, `feld.js`, `app.css`) vor, nie Seiten mit Daten. Wird sie geändert, die Nummer in `HUELLE` erhöhen.

## Live-Modul für Zuschauer (FA-906 bis FA-912)

`LiveVerteiler` (Singleton, kennt nur fertige Pakete), `Livezuschnitt` für Turniere, `Laufzuschnitt` für Läufe, `Liveschnittstelle`. Ablauf: Ergebnis gespeichert → `Turnierereignisse` → betroffene Pakete vormerken → nach dem Takt (FA-908) einmal erzeugen → Inhalt mit der letzten
Version vergleichen → bei Unterschied neue Version ablegen und ihre Nummer melden → Clients, die das Paket zeigen, laden es per HTTP.

- Pakete sind ein berechneter Zwischenspeicher im Arbeitsspeicher, keine Tabelle: Nach einem Neustart entstehen sie neu. Damit ein Client das
  erkennt, gehört zur Version eine Kennung des Serverlaufs.
- Die Adresse eines Pakets enthält seine Version und darf deshalb lange zwischengespeichert werden, auch von nginx; nur das Verzeichnis wird immer geprüft.
- Der Code in `/live/{code}` ist eine Kurzkennung aus dem Hash der Id von Turnier oder Lauf (NFA-16), kein `Zugangslink`: Die Seite ist öffentlich, und so lässt sich der
  QR-Code jederzeit wieder drucken. Es entsteht keine Tabelle; gespeichert sind nur `Turnier.LiveTaktSekunden` und `Turnier.RanglisteOeffentlich`.
- Gerechnet wird nur, wenn jemand zuschaut, und spätestens alle 60 Sekunden, falls eine Änderung keine Meldung ausgelöst hat.
- Der öffentliche Ausschnitt ist ein eigener Typ im Application-Projekt, damit kein Feld aus Versehen nach außen gelangt; ein Test hält die Feldliste fest.

Oberfläche im Ordner `web/`, aufgebaut wie in Podium (Vite, Lit, TypeScript; three.js und `@types/three` erst mit FA-913), Typprüfung `tsc --noEmit`:

- Zwei getrennte Programmpakete: die Handy-Seite nur mit Lit, Monitor und Leinwand mit three.js. Die Handy-Seite lädt nie three.js.
- **Anders als Podium keine Einzeldatei:** Der Webschutz erlaubt keine Inline-Skripte. Vite schreibt gewöhnliche Dateien mit Prüfsumme im Namen nach
  `src/VereinPerfekt.Web/wwwroot/live` und `wwwroot/anzeige`; das Plugin `vite-firmware-single-file` wird nicht gebraucht.
- Das Bauergebnis wird eingecheckt, damit `dotnet build` und die Installation ohne Node laufen. Nach jeder Änderung in `web/`: `npm install` (einmal), dann
  `npm run build`. Ein Test vergleicht die Prüfsumme der Quelle (`web/gebaut.sha256`) und schlägt an, wenn das Bauen vergessen wurde.
- Beim Entwickeln leitet der Vite-Server die Datenabrufe an das laufende ASP.NET-Programm weiter.

## Teilhabeprofil und Feldschutz (Modul 6)

`Teilhabeangabe` ist eine unveränderliche Fassung je Person und Art (was hilft, vermeiden, Kommunikation, Notfall); es gilt die jüngste. Sie ist
ein Ereignis und nicht bitemporal, weil die Familie ihre Angaben endgültig löschen darf. `Teilhabefreigabe` (Arbeitsdaten) öffnet das Profil für
die Übungsleitung einer Gruppe und wirkt nur, solange die Person dort aktiv ist; `AuchVertretung` öffnet es einer zugesagten Vertretung am Tag ihres Termins. `Teilhabezugriff` hält jede Person fest, deren Angaben jemand
außerhalb der Familie angezeigt bekam; er wird vor dem Entschlüsseln gespeichert. `TeilhabeDienst` prüft alle Rechte.

`Notfallplan` (Ereignis) enthält eine Datei; Bezeichnung und Inhalt sind verschlüsselt, das Format erkennt der Server am Inhalt. Notfallkontakte
werden nicht gespeichert, sondern aus Sorgebeziehungen, Bezugspersonen, Kontaktwegen und Sperren berechnet. Abruf von Plänen und Offline-Paket nur
per POST mit Fälschungsschutz (`TeilhabeDateien`).

Ohne Netz: `hinweise-offline.js` legt das Paket einer Gruppe in der IndexedDB des Geräts ab, erst nach einem Tipp der Übungsleitung. Gelöscht
wird beim Abmelden, sobald eine andere Person angemeldet ist und nach Ablauf der Zeit beim nächsten Öffnen. Das Paket liegt dort
unverschlüsselt; es schützt die Bildschirmsperre des Handys (⚑ prüfen).

`IFeldschutz` verschlüsselt mit AES-256-GCM. Jeder Wert trägt die Kennung seines Schlüssels und ist an seine Zeile gebunden, ein kopierter
Geheimtext lässt sich also nicht lesen. Schlüsselwechsel: neuen Hauptschlüssel ans Ende der Liste setzen; alte Werte bleiben lesbar.

| Einstellung | Bedeutung |
| --- | --- |
| `Feldschutz:Schluesseldatei` | Pfad zur Datei mit den Hauptschlüsseln (Docker Secret, systemd-Credential). Ohne Angabe entsteht `feldschutz.json` im Schlüsselordner |

**Die Schlüsseldatei gehört in die Datensicherung, getrennt von der Datenbank.** Geht sie verloren, sind alle Teilhabeangaben verloren. Bei
mehreren Vereinen je Installation hat jeder seinen eigenen Schlüsselordner und damit eigene Hauptschlüssel (WK-404).
Passen die Schlüssel nicht zu den vorhandenen Angaben, meldet das `--datenbankstand` und beim Start das Protokoll (`Schluesselprobe`); die Anwendung läuft trotzdem.

## Vereinsprofil

Umgesetzt in I1: `Profilvorlage` je Grundart (Sport, Musik, Theater, Partei) im Code mit Begriffen und Vorschlägen,
`Vereinseinstellung` (bitemporal, Änderung ab Datum) überschreibt Grundart und Altersgrenzen; `Vereinsprofil` ist das Ergebnis.
Die Bezeichnung der regelmäßigen Termine (`Terminname`, `Terminmehrzahl`, `Terminartikel`, FA-235) steht an den bitemporalen `Einheitsangaben`, beim Verein wie bei jeder Abteilung und Gruppe,
ganz oder gar nicht (Prüfbedingung); nicht an der `Vereinseinstellung`, damit es sie nur einmal gibt. Was wo an welchem Tag gilt, löst allein `Terminbegriffe` auf (eigene Angabe, eigene Prägung, übergeordnete
Einheiten, Verein, Vorgabe der Grundart): zwei Abfragen je Ansicht, keine je Zeile. Sätze bildet nur `Terminbegriff`; `TerminwortTests` findet fest verdrahtetes „Training“ oder „Probe“. Seiten fragen
`Terminbezeichnung` (je Verein eine Minute gemerkt): `FuerAsync` für eine Gruppe, `UebersichtAsync` für Menü und eigene Übersicht, `LadenAsync` für den ganzen Verein.
Die Prägung (`Einheitsangaben.Praegung`, FA-237) nimmt dieselben Werte wie die Grundart (`Vereinsart`); beim Verein bleibt sie leer (Prüfbedingung), weil dort die `Vereinseinstellung` sie sagt. `Terminbegriffe.Vorlage` liefert
daraus die Wörter einer Gruppe als `Profilvorlage`; je Wort gibt es keine Spalte. Eine eigene Bezeichnung, die schon aus der Prägung folgt, wird nicht gespeichert.
Wie das Landesprofil in SchulPerfekt: Konfiguration aus Daten (Benennungen, sichtbare Module, Altersgrenzen, Pflichtstunden, steuerliche
Regeln mit Gültigkeit). Satzungsregeln (Fristen, Mehrheiten) kommen aus Modul 13 und überschreiben die Vorschläge des Profils.

## Sicherheit und Datenschutz

Zielbild und Anforderungen `WK-…` aus coreperfect gelten. Besonderheiten von VereinPerfekt:

- **Art.-9-Daten** (Teilhabeprofil, Gesundheitshinweise, politische Meinung bei Parteien) feldverschlüsselt, Need-to-know, Zugriffsprotokoll
  für Betroffene einsehbar (FA-603).
- **Einmal-Links** für Ergebniserfassung, Schichteintrag und Kasse: zweckgebunden, ablaufend, ohne Zugriff auf Personendaten (FA-104).
- **Öffentliche Seiten** (Shop, Tickets, Ergebnisse, Monitor, Mitgliedsantrag, Verlustmeldung) datensparsam, mit Rate-Limit.
- **Monitor** ohne Anmeldung und nur lesend unter kurzer Adresse (FA-916), mit Rate-Limit; er zeigt nur Öffentliches.

## Bereitstellung

Ein Aufruf bringt die Anwendung auf einen Linux-Server: `deploy/server/deploy.ps1` mit dem Deploy-Kit aus coreperfect (Anleitung: `deploy/server/README-server.md`).
Die Anwendung erfüllt dafür den Vertrag des Kits:

| Baustein | Zweck |
|---|---|
| `PathBase` | Betrieb unter einem Pfad. Verweise sind relativ zu `<base>`, Umleitungen beginnen mit `~/`; Skripte und Offline-Seiten nennen nie einen Pfad ab `/`. |
| `Proxy:Netze` | nur aus diesen Netzen gelten X-Forwarded-For und X-Forwarded-Proto (Rate-Limit, Cookies) |
| `/gesund` | 200, sobald die Datenbank erreichbar ist |
| `--datenbankstand` | sagt vor dem Ausrollen, was ein Start mit der Datenbank täte, und ändert nichts |
| `--zugangslink <kennung>` | Link zum Setzen des Passworts für einen vorhandenen Zugang |
| `Demodaten:Anlegen`, `Instanz:Art=Lernen` | erfundener Verein beim ersten Start; Klick-Anmeldung außerhalb der Entwicklung |

Hinter einer Pfad-Basis sendet die Anwendung kein HSTS, weil es für alle Anwendungen des Hostnamens gälte. Ob Verweise unter einem Pfad stimmen, prüft
`node werkzeuge/rundgang.mjs http://localhost:5310/vereinperfekt`.

## Offene Punkte

Siehe [Entscheidungen und offene Fragen](anforderungen/10-entscheidungen-und-offene-fragen.md).
