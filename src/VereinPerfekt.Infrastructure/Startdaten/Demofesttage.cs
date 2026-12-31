using VereinPerfekt.Application.Daten;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Karten;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;

namespace VereinPerfekt.Infrastructure.Startdaten;

/// <summary>Erfundene dreitägige Veranstaltung mit Teilen verschiedener Art (UC-1414, FA-1420).</summary>
public static partial class Demodaten
{
    /// <summary>Freitag bis Sonntag in gut dreizehn Wochen: Konzert, Turnier, Führung mit Anmeldung, gemeinsamer Abend und Vereinsversammlung ohne Wahlen, dazu Schichten und Räume an allen Tagen.</summary>
    private static void Festtage(Datenbank db, DateOnly tag, Guid verein, Guid[] abteilungen, Guid jonas, Guid ute, Guid petra, Guid lena, Guid bernd)
    {
        var freitag = tag.AddDays(91);
        while (freitag.DayOfWeek != DayOfWeek.Friday)
        {
            freitag = freitag.AddDays(1);
        }

        var v = V(db, "Veranstaltung angelegt", Zeitpunkt(tag.AddDays(-12)), jonas);
        var tage = Neu(new Veranstaltung
        {
            EinheitId = verein, Name = "Vereinstage im Stadion", Ort = "Stadion am Lindenweg", ErsterTag = freitag, Tage = 3, Beginn = new(17, 0),
            Barrierefreiheit = "Rollstuhlplätze und WC an der Haupttribüne, Parkplätze direkt am Eingang. Die Führung geht stufenlos, die Technikräume liegen an einem Aufzug.",
        }, v);
        Programmpunkt Punkt(int am, Programmart art, string titel, TimeOnly von, TimeOnly bis, string? ort = null) =>
            Neu(new Programmpunkt { VeranstaltungId = tage.Id, Tagversatz = am, Art = art, Titel = titel, Beginn = von, Ende = bis, Ort = ort }, v);
        db.AddRange(tage, Neu(new Veranstaltungsleitung { VeranstaltungId = tage.Id, PersonId = petra }, v),
            Punkt(0, Programmart.Sonstiges, "Eröffnung und Grußworte", new(17, 0), new(18, 0)),
            Punkt(0, Programmart.Konzert, "Konzert unter Flutlicht", new(19, 30), new(21, 30)),
            Punkt(1, Programmart.Sonstiges, "Technikführung: Flutlicht, Rasenheizung, Leitstand", new(15, 0), new(16, 30), "Treffpunkt Haupttribüne"),
            Punkt(1, Programmart.Geselliges, "Gemeinsamer Abend", new(19, 0), new(23, 0), "Vereinsheim"),
            Punkt(2, Programmart.Geselliges, "Mittagessen und Ausklang", new(12, 30), new(14, 30), "Vereinsheim"));

        var turnier = Neu(new Turnier
        {
            VeranstaltungId = tage.Id, Tagversatz = 1, Bezeichnung = "Kleinfeldturnier der Abteilungen", Beginn = new(10, 30), Regelwerk = Regelwerk.Fussball, Felder = 2, SpieldauerMinuten = 12, WechselzeitMinuten = 3,
            Gruppen = 1, SpielUmPlatzDrei = true, Monitorcode = "STADN",
        }, v);
        db.Add(turnier);
        db.AddRange(new[] { "Fußball", "Tischtennis", "Schach", "Vorstand und Freunde" }.Select((name, i) =>
            Neu(new Turniermannschaft { TurnierId = turnier.Id, Name = name, EinheitId = i < abteilungen.Length ? abteilungen[i] : verein, Setzplatz = i + 1 }, v)));

        // Führung mit kostenloser Anmeldung, 25 Plätze
        var fuehrung = Neu(new Kartenverkauf
        {
            VeranstaltungId = tage.Id, Tagversatz = 1, Ort = "Treffpunkt Haupttribüne", Bezeichnung = "Technikführung: Flutlicht, Rasenheizung, Leitstand", Beginn = new(15, 0), Kontingent = 25, VerkaufAb = Zeitpunkt(tag.AddDays(-5)),
            VerkaufBis = Vereinszeit.Zeitpunkt(freitag.ToDateTime(new(20, 0))), Reservierung = true, AbholungMinuten = 0, BuchungskategorieId = db.Set<Buchungskategorie>().Local.Single(x => x.Name == "Eintritte").Id,
            Text = "Kostenlos, bitte mit Anmeldung. Festes Schuhwerk ist sinnvoll, Kinder kommen in Begleitung.",
        }, v);
        db.AddRange(fuehrung, Neu(new Kartenpreis { KartenverkaufId = fuehrung.Id, Art = Kartenart.Normal, Name = "Teilnahme", BetragCent = 0 }, v));

        // Aussprache, nicht die Jahreshauptversammlung: Berichte und Antrag, keine Wahlen und keine Entlastung
        var versammlung = Neu(new Versammlung { VeranstaltungId = tage.Id, Tagversatz = 2, Bezeichnung = "Vereinsversammlung: Unser Stadion 2035", Ort = "Vereinsheim, großer Saal", Beginn = new(10, 30) }, v);
        db.Add(versammlung);
        db.AddRange(new (Punktart Art, string Titel)[]
        {
            (Punktart.Formalie, "Begrüßung, Feststellung der Einladung und der Beschlussfähigkeit"), (Punktart.Bericht, "Ergebnisse der Technikführung: was erneuert werden muss"),
            (Punktart.Antrag, "Arbeitsgruppe Stadion einsetzen"), (Punktart.Verschiedenes, "Verschiedenes"),
        }.Select((p, i) => Neu(new Tagesordnungspunkt { VersammlungId = versammlung.Id, Reihenfolge = i + 1, Art = p.Art, Titel = p.Titel }, v)));

        var plan = new (string Titel, int Tag, TimeOnly Von, TimeOnly Bis, int Bedarf, Guid[] Dabei)[]
        {
            ("Aufbau Bühne und Zelte", -1, new(16, 0), new(20, 0), 8, [jonas, bernd]), ("Einlass und Auskunft", 0, new(16, 30), new(20, 0), 3, [petra]), ("Getränke", 0, new(18, 0), new(22, 30), 4, [lena]),
            ("Spielfelder und Kampfgericht", 1, new(9, 30), new(14, 30), 4, [jonas]), ("Begleitung der Technikführung", 1, new(14, 30), new(17, 0), 2, [bernd]), ("Getränke", 1, new(19, 0), new(0, 30), 4, []),
            ("Saal und Mittagessen", 2, new(9, 0), new(14, 30), 5, [ute]), ("Abbau", 2, new(14, 30), new(18, 0), 8, []),
        };
        foreach (var x in plan)
        {
            var s = Neu(new Schicht { VeranstaltungId = tage.Id, Titel = x.Titel, Tagversatz = x.Tag, Beginn = x.Von, Ende = x.Bis, Bedarf = x.Bedarf }, v);
            db.Add(s);
            db.AddRange(x.Dabei.Select(p => Neu(new Schichtzusage { SchichtId = s.Id, PersonId = p }, v)));
        }

        // Kunstrasenplatz durchgehend, das Vereinsheim nur Samstagabend und Sonntag
        void Raum(string name, DateTime von, DateTime bis) => db.Add(Neu(new Raumreservierung
        {
            RaumId = db.Set<Raumangaben>().Local.First(r => r.Name == name).RaumId, PersonId = jonas, Beginn = Vereinszeit.Zeitpunkt(von), Ende = Vereinszeit.Zeitpunkt(bis), Zweck = tage.Name, VeranstaltungId = tage.Id,
            FreigegebenDurch = v, FreigegebenDurchId = v.Id,
        }, v));
        Raum("Kunstrasenplatz", freitag.ToDateTime(new(12, 0)), freitag.AddDays(2).ToDateTime(new(18, 0)));
        Raum("Vereinsheim, Obergeschoss", freitag.AddDays(1).ToDateTime(new(17, 0)), freitag.AddDays(1).ToDateTime(new(23, 59)));
        Raum("Vereinsheim, Obergeschoss", freitag.AddDays(2).ToDateTime(new(9, 0)), freitag.AddDays(2).ToDateTime(new(15, 0)));

        db.AddRange(new (Veranstaltungsebene Ebene, string Text, int Frist, Guid Wer)[]
        {
            (Veranstaltungsebene.Organisation, "Zeitplan mit dem Stadionbetrieb abstimmen", -42, jonas), (Veranstaltungsebene.Programm, "Technikführung: Sicherheitseinweisung klären", -28, petra),
            (Veranstaltungsebene.Organisation, "Zur Vereinsversammlung einladen", -21, ute), (Veranstaltungsebene.Catering, "Getränke für drei Tage bestellen", -14, lena),
        }.Select((a, i) => Neu(new Aufgabe { VeranstaltungId = tage.Id, Ebene = a.Ebene, Reihenfolge = i + 1, Text = a.Text, Fristtage = a.Frist, PersonId = a.Wer }, v)));
    }
}
