using VereinPerfekt.Application.Daten;
using VereinPerfekt.Domain.Antraege;
using VereinPerfekt.Domain.Auswaerts;
using VereinPerfekt.Domain.Fundbuero;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Infrastructure.Startdaten;

/// <summary>
/// Demodaten des erfundenen Vereins „SC26 Greven“ (Entscheidung Klaus, 19.12.2026): Abteilungen Fußball, Tischtennis, Schach und
/// Inklusionssport, Familien mit Sorgebeziehungen, eine Person mit vielen Rollen (FA-209), eine Namensänderung und ein Austritt für die
/// Datenhistorie. Alle Personen sind erfunden (öffentliches Repository).
/// </summary>
public static class Demodaten
{
    /// <summary>Person der Vorführung (Zugang „jonas.brinkmann“): Geschäftsführung, zugleich Mitglied, Trainer und Vater (FA-209).</summary>
    public static readonly Guid Vorfuehrperson = new("01900000-0000-7000-8000-000000000001");

    private static readonly DateOnly Gruendung = new(1926, 5, 1);

    /// <param name="turniertag">Tag des laufenden Vorführturniers (Standard: heute), damit Monitor und Live-Erfassung etwas zeigen.</param>
    public static async Task EinspielenAsync(Datenbank db, DateOnly? turniertag = null, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        var d = new Aufbau(db);

        var verein = d.Einheit("SC26 Greven", Einheitsart.Verein, null);
        var fussball = d.Einheit("Fußball", Einheitsart.Abteilung, verein);
        var tischtennis = d.Einheit("Tischtennis", Einheitsart.Abteilung, verein);
        var schach = d.Einheit("Schach", Einheitsart.Abteilung, verein);
        var inklusion = d.Einheit("Inklusionssport", Einheitsart.Abteilung, verein);
        var eJugend = d.Einheit("Fußball E-Jugend", Einheitsart.Gruppe, fussball);
        var inklusionsteam = d.Einheit("Inklusionsteam Fußball", Einheitsart.Gruppe, inklusion);
        var vorstand = d.Einheit("Vorstand", Einheitsart.Gremium, verein);
        d.Profil(verein, Vereinsart.Sport, stimmrechtAb: 16);

        // Familie Brinkmann: Vater mit vielen Rollen, Mutter, zwei Kinder
        var jonas = d.Person("Jonas", "Brinkmann", new(1984, 3, 12), Geschlecht.Maennlich, new(2009, 1, 1), Vorfuehrperson);
        var anna = d.Person("Anna", "Brinkmann", new(1986, 9, 2), Geschlecht.Weiblich, new(2015, 4, 1));
        var mats = d.Person("Mats", "Brinkmann", new(2016, 6, 21), Geschlecht.Maennlich, new(2022, 8, 1));
        var ida = d.Person("Ida", "Brinkmann", new(2019, 1, 30), Geschlecht.Weiblich, new(2025, 9, 1));
        d.Haushalt("Brinkmann", "Am Sportplatz 3", jonas, anna, mats, ida);
        d.Mitglied(jonas, new(2009, 1, 1), Mitgliedsstatus.Aktiv, verein, fussball);
        d.Mitglied(anna, new(2015, 4, 1), Mitgliedsstatus.Aktiv, verein, tischtennis);
        d.Mitglied(mats, new(2022, 8, 1), Mitgliedsstatus.Aktiv, verein, fussball, eJugend);
        d.Mitglied(ida, new(2025, 9, 1), Mitgliedsstatus.Aktiv, verein, schach);
        d.Funktion(jonas, verein, Rolle.Geschaeftsfuehrung, new(2021, 3, 20));
        d.Funktion(jonas, eJugend, Rolle.Uebungsleitung, new(2022, 8, 1));
        foreach (var kind in new[] { mats, ida })
        {
            d.Sorge(kind, jonas, Sorgeart.GemeinsamesSorgerecht);
            d.Sorge(kind, anna, Sorgeart.GemeinsamesSorgerecht);
        }

        // Vorstand
        var ute = d.Person("Ute", "Hoffmann", new(1968, 11, 5), Geschlecht.Weiblich, new(1990, 1, 1));
        d.Mitglied(ute, new(1990, 1, 1), Mitgliedsstatus.Aktiv, verein, tischtennis);
        d.Funktion(ute, vorstand, Rolle.Vorstand, new(2018, 3, 15));
        var bernd = d.Person("Bernd", "Albers", new(1959, 7, 14), Geschlecht.Maennlich, new(1975, 6, 1));
        d.Mitglied(bernd, new(1975, 6, 1), Mitgliedsstatus.Ehrenmitglied, verein, schach);
        d.Funktion(bernd, vorstand, Rolle.Kassenwart, new(2012, 3, 10));
        var petra = d.Person("Petra", "Lohmann", new(1972, 2, 8), Geschlecht.Weiblich, new(2001, 1, 1));
        d.Mitglied(petra, new(2001, 1, 1), Mitgliedsstatus.Aktiv, verein, inklusion);
        d.Funktion(petra, inklusion, Rolle.Abteilungsleitung, new(2019, 1, 1));
        d.Funktion(petra, verein, Rolle.Inklusionsbeauftragte, new(2020, 5, 1));

        // Namensänderung ab Datum (Heirat) für die Datenhistorie: Lena Schulte heißt seit 15.06.2024 Kemper
        var lena = d.Person("Lena", "Schulte", new(1993, 4, 17), Geschlecht.Weiblich, new(2012, 2, 1));
        d.Mitglied(lena, new(2012, 2, 1), Mitgliedsstatus.Aktiv, verein, tischtennis);
        d.Namensaenderung(lena, "Lena", "Kemper", new(2024, 6, 15), new DateTimeOffset(2024, 6, 20, 9, 30, 0, TimeSpan.Zero));
        d.Funktion(lena, tischtennis, Rolle.Uebungsleitung, new(2023, 1, 1));

        // Familie Yilmaz: alleiniges Sorgerecht, Kind im Inklusionsteam mit Begleitperson
        var derya = d.Person("Derya", "Yilmaz", new(1988, 12, 3), Geschlecht.Weiblich, new(2024, 3, 1));
        var emir = d.Person("Emir", "Yilmaz", new(2014, 10, 9), Geschlecht.Maennlich, new(2024, 3, 1));
        d.Haushalt("Yilmaz", "Lindenweg 12", derya, emir);
        d.Mitglied(derya, new(2024, 3, 1), Mitgliedsstatus.Foerdernd, verein);
        d.Mitglied(emir, new(2024, 3, 1), Mitgliedsstatus.Aktiv, verein, inklusion, inklusionsteam);
        d.Sorge(emir, derya, Sorgeart.AlleinigesSorgerecht);
        var tim = d.Person("Tim", "Rensing", new(2001, 5, 25), Geschlecht.Maennlich, null);
        d.Bezug(emir, tim, Bezugsfunktion.Begleitperson);
        d.Bezug(emir, anna, Bezugsfunktion.Notfallkontakt);

        // Erwachsener mit rechtlicher Betreuung (Inklusion, Modul 6)
        var karl = d.Person("Karl", "Westhues", new(1997, 8, 1), Geschlecht.Maennlich, new(2020, 1, 1));
        var marion = d.Person("Marion", "Westhues", new(1965, 3, 19), Geschlecht.Weiblich, null);
        d.Mitglied(karl, new(2020, 1, 1), Mitgliedsstatus.Aktiv, verein, inklusion, inklusionsteam);
        d.Sorge(karl, marion, Sorgeart.RechtlicheBetreuung);

        // Weitere Mitglieder
        var weitere = new (string V, string N, DateOnly G, Geschlecht S, DateOnly E, Mitgliedsstatus St, Guid[] Abt)[]
        {
            ("Sophie", "Terhorst", new(2007, 2, 14), Geschlecht.Weiblich, new(2017, 9, 1), Mitgliedsstatus.Aktiv, [fussball]),
            ("Lukas", "Feldkamp", new(2015, 11, 2), Geschlecht.Maennlich, new(2023, 8, 15), Mitgliedsstatus.Aktiv, [fussball, eJugend]),
            ("Noah", "Overbeck", new(2016, 3, 8), Geschlecht.Maennlich, new(2023, 8, 15), Mitgliedsstatus.Aktiv, [fussball, eJugend]),
            ("Mia", "Hölscher", new(2016, 7, 30), Geschlecht.Weiblich, new(2024, 1, 10), Mitgliedsstatus.Aktiv, [fussball, eJugend]),
            ("Günter", "Bußmann", new(1948, 1, 22), Geschlecht.Maennlich, new(1966, 4, 1), Mitgliedsstatus.Ehrenmitglied, [schach]),
            ("Elif", "Demir", new(1999, 9, 9), Geschlecht.Weiblich, new(2021, 10, 1), Mitgliedsstatus.Aktiv, [tischtennis]),
            ("Jan", "Wöstmann", new(1979, 5, 5), Geschlecht.Maennlich, new(2003, 7, 1), Mitgliedsstatus.Passiv, [fussball]),
            ("Hannah", "Ostendorf", new(2010, 12, 12), Geschlecht.Weiblich, new(2019, 2, 1), Mitgliedsstatus.Aktiv, [schach]),
            ("Paul", "Niehues", new(1991, 6, 18), Geschlecht.Maennlich, new(2018, 1, 1), Mitgliedsstatus.Ruhend, [tischtennis]),
            ("Clara", "Ahlers", new(2004, 4, 4), Geschlecht.Weiblich, new(2022, 4, 1), Mitgliedsstatus.Aktiv, [inklusion, inklusionsteam]),
        };
        var weitereIds = new Dictionary<string, Guid>();
        foreach (var w in weitere)
        {
            var p = weitereIds[w.V] = d.Person(w.V, w.N, w.G, w.S, w.E);
            d.Mitglied(p, w.E, w.St, [verein, .. w.Abt]);
        }

        // Mutter von Noah (E-Jugend), selbst kein Mitglied: sagt für ihr Kind zu und sucht eine Mitfahrgelegenheit (Modul 10)
        var kerstin = d.Person("Kerstin", "Overbeck", new(1985, 9, 9), Geschlecht.Weiblich, null);
        d.Sorge(weitereIds["Noah"], kerstin, Sorgeart.GemeinsamesSorgerecht);

        // Austritt zum Jahresende 2025 (Datenhistorie, Stichtagsliste)
        var olaf = d.Person("Olaf", "Kortmann", new(1970, 10, 10), Geschlecht.Maennlich, new(1995, 1, 1));
        d.Mitglied(olaf, new(1995, 1, 1), Mitgliedsstatus.Aktiv, verein, fussball);
        d.Austritt(olaf, new(2026, 1, 1), new DateTimeOffset(2025, 11, 3, 15, 0, 0, TimeSpan.Zero));

        // Zugänge für die Klick-Anmeldung in der Entwicklung: je eine Person pro typischer Rolle
        foreach (var (person, kennung) in new[]
                 {
                     (jonas, "jonas.brinkmann"), (ute, "ute.hoffmann"), (bernd, "bernd.albers"), (petra, "petra.lohmann"), (lena, "lena.kemper"),
                     (anna, "anna.brinkmann"), (derya, "derya.yilmaz"), (olaf, "olaf.kortmann"), (kerstin, "kerstin.overbeck"),
                 })
        {
            db.Add(new Zugang { PersonId = person, Kennung = kennung });
        }

        var tag = turniertag ?? Vereinszeit.Heute(TimeProvider.System);
        var cup = Turniere(db, tag, eJugend, tischtennis, jonas);
        Fundbuero(db, tag, cup, jonas, anna);
        Auswaerts(db, tag, eJugend, jonas, anna, kerstin, mats, weitereIds["Noah"], weitereIds["Lukas"]);
        Antraege(db, tag, inklusionsteam, tischtennis);

        await db.SaveChangesAsync(abbruch);
    }

    /// <summary>Meldelink des erfundenen Gastvereins SV Auental für den Frühjahrscup (nur Demodaten, öffentlich bekannt).</summary>
    public const string DemoMeldecode = "SVAUENTAL-DEMO";

    /// <summary>
    /// Drei Turniere: der Hallencup der E-Jugend läuft am Turniertag (ausgelost mit Startwert 2026, die ersten Spiele haben Ergebnisse,
    /// eines davon korrigiert), die Vereinsmeisterschaft Tischtennis ist vier Wochen später noch in Planung, der Frühjahrscup hat eine
    /// offene Online-Meldung. Gastvereine sind erfunden. Liefert die Id des Hallencups.
    /// </summary>
    private static Guid Turniere(Datenbank db, DateOnly tag, Guid eJugend, Guid tischtennis, Guid leitung)
    {
        var cup = new Turnier
        {
            EinheitId = eJugend, Name = "Hallencup E-Jugend", Ort = "Sporthalle am Schulzentrum", Datum = tag, Beginn = new TimeOnly(10, 0),
            Regelwerk = Regelwerk.Fussball, Felder = 2, SpieldauerMinuten = 12, WechselzeitMinuten = 3, Gruppen = 2, SpielUmPlatzDrei = true,
            AngelegtAm = Zeitpunkt(tag.AddDays(-42)), Kaderangabe = Kaderangabe.Keine, // Kinderturnier: kein Kader nötig
        };
        db.Add(cup);
        var teams = new (string Name, string Verein, string? Bemerkung)[]
        {
            ("SC26 Greven I", "SC26 Greven", null), ("SV Auental", "SV Auental", null), ("FC Wiesenau", "FC Wiesenau", null),
            ("SG Brückenhain", "SG Brückenhain", null), ("SC26 Greven II", "SC26 Greven", null), ("DJK Lehmbeck", "DJK Lehmbeck", null),
            ("SC26 Greven Inklusionsteam", "SC26 Greven", "Zwei Kinder mit Begleitperson; Wechselbank in Feldnähe, Spielzeit ohne Abpfiff-Pfiff (Geräusch)"),
            ("SC Auental 09", "SC Auental 09", null),
        };
        var mannschaften = teams.Select((t, i) => new Turniermannschaft { TurnierId = cup.Id, Name = t.Name, Verein = t.Verein, Setzplatz = i + 1, Bemerkung = t.Bemerkung })
            .ToList();
        db.AddRange(mannschaften);
        var (los, einteilung, spiele) = Application.Turniere.TurnierDienst.LosUndSpielplan(cup, mannschaften, 2026, Zeitpunkt(tag.AddDays(-7)), leitung);
        db.Add(los);
        db.AddRange(einteilung);
        db.AddRange(spiele);

        // Die ersten sechs Spiele sind gespielt; Spiel 2 wurde nach einem Übertragungsfehler korrigiert (UC-807).
        int[][] tore = [[2, 1], [0, 0], [3, 1], [1, 2], [1, 1], [0, 2]];
        var anpfiff = spiele[0].Beginn;
        for (var i = 0; i < tore.Length; i++)
        {
            db.Add(new Ergebnismeldung
            {
                SpielId = spiele[i].Id, ToreHeim = tore[i][0], ToreGast = tore[i][1], Zeitpunkt = spiele[i].Beginn.AddMinutes(13),
                HandelndePersonId = leitung, Quelle = $"Feld {spiele[i].Feld}",
            });
        }

        db.Add(new Ergebnismeldung
        {
            SpielId = spiele[1].Id, ToreHeim = 1, ToreGast = 0, Zeitpunkt = anpfiff.AddMinutes(40), HandelndePersonId = leitung,
            Quelle = "Turnierleitung", Grund = "Tor in der Schlussminute auf dem Spielbericht übersehen",
        });

        // Hinweisfolien für die Monitore (UC-903)
        db.AddRange(
            new Hinweisfolie { TurnierId = cup.Id, Reihenfolge = 1, Titel = "Hunger?", Text = "Grillstand am Eingang · Kuchenbuffet in der Halle · Getränke am Vereinsheim", Ort = "Eingang und Halle" },
            new Hinweisfolie { TurnierId = cup.Id, Reihenfolge = 2, Titel = "Fundsachen", Text = "Liegen gelassen? Fundsachen sind am Turniertisch – oder in der App unter Fundbüro.", Ort = "Turniertisch" },
            new Hinweisfolie { TurnierId = cup.Id, Reihenfolge = 3, Titel = "Ruhiger Raum", Text = "Zu laut? Im Gymnastikraum neben der Halle ist es ruhig – für alle, die eine Pause brauchen.", Ort = "Gymnastikraum" },
            new Hinweisfolie { TurnierId = cup.Id, Reihenfolge = 4, Titel = "Siegerehrung", Text = "Nach dem Finale auf Feld 1. Alle Mannschaften bekommen eine Urkunde." });

        db.Add(new Turnier
        {
            EinheitId = tischtennis, Name = "Vereinsmeisterschaft Tischtennis", Ort = "Turnhalle Lindenweg", Datum = tag.AddDays(28), Beginn = new TimeOnly(14, 0),
            Regelwerk = Regelwerk.Saetze, Felder = 4, SpieldauerMinuten = 20, WechselzeitMinuten = 5, Gruppen = 2, SpielUmPlatzDrei = false,
            AngelegtAm = Zeitpunkt(tag.AddDays(-3)),
        });

        // Frühjahrscup mit offener Online-Meldung: Gastverein SV Auental hat eine Mannschaft gemeldet, ein Kind ist zu alt (Prüfbefund).
        var fruehjahr = new Turnier
        {
            EinheitId = eJugend, Name = "Frühjahrscup E-Jugend", Ort = "Sportpark Greven-Nord", Datum = tag.AddDays(56), Beginn = new TimeOnly(10, 0),
            Regelwerk = Regelwerk.Fussball, Felder = 3, SpieldauerMinuten = 10, WechselzeitMinuten = 2, Gruppen = 2, AngelegtAm = Zeitpunkt(tag.AddDays(-10)),
            Meldeschluss = Zeitpunkt(tag.AddDays(42)), JahrgangAb = 2016, JahrgangBis = 2017, KaderHoechstzahl = 10, KaderVorlaufMinuten = 60,
        };
        db.Add(fruehjahr);
        var einladung = new Geraetezugang
        {
            TurnierId = fruehjahr.Id, Art = Geraeteart.Gastverein, Bezeichnung = "SV Auental", CodeHash = Application.Turniere.TurnierDienst.Hash(DemoMeldecode),
            AngelegtAm = Zeitpunkt(tag.AddDays(-9)), HandelndePersonId = leitung,
        };
        db.Add(einladung);
        db.Add(new Turniermannschaft { TurnierId = fruehjahr.Id, Name = "SC26 Greven E1", Verein = "SC26 Greven", Setzplatz = 1 });
        var auental = new Turniermannschaft { TurnierId = fruehjahr.Id, Name = "SV Auental E1", Verein = "SV Auental", Setzplatz = 2, GeraetezugangId = einladung.Id };
        db.Add(auental);
        var gemeldet = Zeitpunkt(tag.AddDays(-5));
        foreach (var (rolle, name, jahr, bemerkung) in new (Kaderrolle, string, int?, string?)[]
                 {
                     (Kaderrolle.Spieler, "Finn Auer", 2016, null), (Kaderrolle.Spieler, "Lea Brandt", 2016, null), (Kaderrolle.Spieler, "Ole Kruse", 2017, null),
                     (Kaderrolle.Spieler, "Jona Wiese", 2017, "nutzt Hörgeräte – bitte Handzeichen beim Abpfiff"), (Kaderrolle.Spieler, "Tom Haller", 2014, null),
                     (Kaderrolle.Betreuer, "Sandra Auer", null, null),
                 })
        {
            db.Add(new Kadermitglied { TurniermannschaftId = auental.Id, Rolle = rolle, Name = name, Geburtsjahr = jahr, Bemerkung = bemerkung, ErfasstAm = gemeldet });
        }

        return cup.Id;

        static DateTimeOffset Zeitpunkt(DateOnly d) => new(d.ToDateTime(new TimeOnly(18, 0)), TimeSpan.Zero);
    }

    /// <summary>
    /// Einladung des SV Auental zum „Auental-Cup“ (Modul 10): Mats und Noah haben zugesagt, Lukas abgesagt (von der Übungsleitung eingetragen),
    /// Mia hat noch nicht geantwortet. Anna bietet drei Plätze an, Kerstin sucht einen für Noah – die Mitfahrbörse schlägt die Zuordnung vor.
    /// </summary>
    private static void Auswaerts(Datenbank db, DateOnly tag, Guid eJugend, Guid trainer, Guid anna, Guid kerstin, Guid mats, Guid noah, Guid lukas)
    {
        DateTimeOffset Am(int tage, int stunde) => new(tag.AddDays(tage).ToDateTime(new TimeOnly(stunde, 0)), TimeSpan.Zero);
        var a = new Auswaertsturnier
        {
            EinheitId = eJugend, Name = "Auental-Cup E-Jugend", Veranstalter = "SV Auental", Ort = "Auehalle, Auental", Datum = tag.AddDays(14),
            Beginn = new TimeOnly(10, 0), Treffpunkt = "Vereinsheim SC26, 8:15 Uhr", RueckmeldungBis = Am(7, 17),
            Hinweis = "Das Startgeld übernimmt der Verein. Bitte Hallenschuhe, Trikot und Trinkflasche mitbringen.",
            Meldeweg = "Meldeportal des SV Auental (Link aus deren Einladung); Kader bis 1 Stunde vor dem ersten Spiel",
            AngelegtAm = Am(-3, 18), HandelndePersonId = trainer, WeitergeleitetAm = Am(-3, 18),
        };
        db.Add(a);
        db.AddRange(
            new Auswaertsrueckmeldung { AuswaertsturnierId = a.Id, KindId = mats, Antwort = Antwort.Zusage, Zeitpunkt = Am(-3, 19), HandelndePersonId = anna },
            new Auswaertsrueckmeldung
            {
                AuswaertsturnierId = a.Id, KindId = noah, Antwort = Antwort.Zusage, Bemerkung = "kann erst ab 11 Uhr", Zeitpunkt = Am(-2, 7), HandelndePersonId = kerstin,
            },
            new Auswaertsrueckmeldung
            {
                AuswaertsturnierId = a.Id, KindId = lukas, Antwort = Antwort.Absage, Bemerkung = "Familienfeier (telefonisch)", Zeitpunkt = Am(-2, 18), HandelndePersonId = trainer,
            },
            new Kaderanpassung { AuswaertsturnierId = a.Id, PersonId = trainer, ImKader = true, Rolle = Kaderrolle.Betreuer },
            new Fahrangebot
            {
                AuswaertsturnierId = a.Id, FahrendePersonId = anna, Richtung = Fahrtrichtung.HinUndZurueck, Plaetze = 3, Kindersitze = 1, Abfahrt = "Am Sportplatz 3",
                AngebotenAm = Am(-3, 19),
            },
            new Mitfahrgesuch
            {
                AuswaertsturnierId = a.Id, KindId = noah, Richtung = Fahrtrichtung.HinUndZurueck, Plaetze = 1, Kindersitz = true, HandelndePersonId = kerstin,
                GesuchtAm = Am(-2, 7),
            });
    }

    /// <summary>
    /// Fundbüro (Modul 20): drei offene Fundsachen (eine vom Hallencup, eine Wertsache), eine schon ausgegebene; eine Verlustmeldung
    /// eines Gastes, die zur Trainingsjacke passt, und eine dringende eines Mitglieds (Sportbrille) ohne Treffer.
    /// </summary>
    /// <summary>Zwei offene Online-Anträge (über die TYPO3-Website und die eigene Seite) und die eingetragene Vereinswebsite.</summary>
    private static void Antraege(Datenbank db, DateOnly tag, Guid inklusionsteam, Guid tischtennis)
    {
        var abend = new DateTimeOffset(tag.AddDays(-2).ToDateTime(new TimeOnly(19, 40)), TimeSpan.Zero);
        db.Add(new Einbettungsseite { Adresse = "https://www.verein.example.org", Bezeichnung = "Vereinswebsite (TYPO3)", AngelegtAm = abend.AddDays(-30) });
        var finn = new Mitgliedsantrag
        {
            EingegangenAm = abend, Vorname = "Finn", Nachname = "Gerdes", Geburtsdatum = new(2015, 5, 11), Geschlecht = Geschlecht.Maennlich,
            Mail = "familie.gerdes@verein.example.org", Strasse = "Mühlenweg 4", Postleitzahl = "48268", Ort = "Greven",
            ErziehungsberechtigtName = "Sabine Gerdes", ErziehungsberechtigtMail = "familie.gerdes@verein.example.org",
            Unterstuetzung = "Finn braucht bei neuen Situationen etwas Vorlauf. In den ersten Wochen kommt seine Schulbegleitung mit.",
            Probetraining = true, Quelle = "typo3", Herkunft = "https://www.verein.example.org",
        };
        var tobias = new Mitgliedsantrag
        {
            EingegangenAm = abend.AddHours(20), Vorname = "Tobias", Nachname = "Kröger", Geburtsdatum = new(1990, 2, 27), Geschlecht = Geschlecht.Maennlich,
            Mail = "tobias.kroeger@verein.example.org", Telefon = "0171 0000000", Strasse = "Kirchstraße 9", Postleitzahl = "48268", Ort = "Greven",
            Quelle = "direkt",
        };
        db.AddRange(finn, tobias);
        db.Add(new Antragsabteilung { MitgliedsantragId = finn.Id, EinheitId = inklusionsteam });
        db.Add(new Antragsabteilung { MitgliedsantragId = tobias.Id, EinheitId = tischtennis });
        foreach (var (antrag, arten) in new[]
                 {
                     (finn, new[] { Einwilligungsart.Datenschutz, Einwilligungsart.Satzung, Einwilligungsart.Fotos, Einwilligungsart.Erziehungsberechtigte }),
                     (tobias, new[] { Einwilligungsart.Datenschutz, Einwilligungsart.Satzung, Einwilligungsart.Veroeffentlichung }),
                 })
        {
            foreach (var art in Enum.GetValues<Einwilligungsart>().Where(a => a != Einwilligungsart.Erziehungsberechtigte || antrag == finn))
            {
                db.Add(new Antragseinwilligung
                {
                    MitgliedsantragId = antrag.Id, Art = art, Erteilt = arten.Contains(art), Fassung = Antragsregeln.Fassung, Zeitpunkt = antrag.EingegangenAm,
                });
            }
        }
    }

    private static void Fundbuero(Datenbank db, DateOnly tag, Guid cup, Guid finder, Guid mitglied)
    {
        DateTimeOffset Am(int tage, int stunde, int minute = 0) => new(tag.AddDays(tage).ToDateTime(new TimeOnly(stunde, minute)), TimeSpan.Zero);

        var flasche = new Fundsache
        {
            Kategorie = Fundkategorie.Trinkflasche, Beschreibung = "Blaue Trinkflasche mit Einhorn-Aufkleber", Fundort = "Tribüne Sporthalle", GefundenAm = Am(0, 8, 45),
            TurnierId = cup, Aufbewahrungsort = "Kiste am Turniertisch", ErfassendePersonId = finder,
        };
        var jacke = new Fundsache
        {
            Kategorie = Fundkategorie.Kleidung, Beschreibung = "Schwarze Trainingsjacke Größe 140, Initiale „J. W.“ im Kragen", Fundort = "Umkleide 2 (Gäste)",
            GefundenAm = Am(-3, 17, 30), Aufbewahrungsort = "Geräteraum, Fundkiste", ErfassendePersonId = finder,
        };
        var kopfhoerer = new Fundsache
        {
            Kategorie = Fundkategorie.Elektronik, Beschreibung = "Weiße kabellose Kopfhörer im Ladeetui mit Kratzer", Fundort = "Tribüne Sporthalle",
            GefundenAm = Am(-2, 19, 0), Aufbewahrungsort = "Geschäftsstelle, abschließbarer Schrank", ErfassendePersonId = finder,
        };
        var schuhe = new Fundsache
        {
            Kategorie = Fundkategorie.Schuhe, Beschreibung = "Graue Hallenschuhe Größe 33", Fundort = "Halle, Bank Feld 1", GefundenAm = Am(-12, 16, 0),
            Aufbewahrungsort = "Geräteraum, Fundkiste", ErfassendePersonId = finder,
        };
        db.AddRange(flasche, jacke, kopfhoerer, schuhe);
        db.Add(new Fundsachenausgabe { FundsacheId = schuhe.Id, Zeitpunkt = Am(-10, 17, 0), AnWen = "Vater von Ben (E-Jugend)", HandelndePersonId = finder });

        db.AddRange(
            new Verlustmeldung
            {
                Kategorie = Fundkategorie.Kleidung, Beschreibung = "Trainingsjacke schwarz, Größe 140", VermutlicherOrt = "Umkleide Gäste", VerlorenAm = Am(-3, 16, 0),
                GemeldetAm = Am(-2, 8, 0), Name = "Sandra Wiese (Gast, SV Auental)", Kontakt = "wiese@verein.example.org",
            },
            new Verlustmeldung
            {
                Kategorie = Fundkategorie.Brille, Beschreibung = "Kinder-Sportbrille mit rotem Gummiband", VermutlicherOrt = "Halle, Training E-Jugend",
                VerlorenAm = Am(-1, 16, 30), GemeldetAm = Am(-1, 19, 0), MeldendePersonId = mitglied,
            });
    }

    /// <summary>Hilfsaufbau mit einem gemeinsamen Startdaten-Vorgang.</summary>
    private sealed class Aufbau
    {
        private readonly Datenbank db;
        // Übernahme des Altbestands; wer danach eingetreten ist, hat einen eigenen Aufnahme-Vorgang (Wissenszeit passt zur Geschichte).
        private static readonly DateOnly Uebernahme = new(2023, 1, 2);
        private readonly Vorgang start = Vorgang.Neu("Übernahme aus Altbestand", new DateTimeOffset(2023, 1, 2, 8, 0, 0, TimeSpan.Zero), Kanal.Startdaten);
        private readonly Dictionary<Guid, Vorgang> aufnahme = [];
        private readonly Dictionary<Guid, List<Mitgliedschaft>> mitgliedschaften = [];
        private readonly Dictionary<Guid, List<Personenname>> namen = [];
        private int nummer = 1000;

        public Aufbau(Datenbank db)
        {
            this.db = db;
            db.Add(start);
        }

        public Guid Einheit(string name, Einheitsart art, Guid? uebergeordnet)
        {
            var e = new Einheit();
            db.Add(e);
            db.Add(Zeitachse.Erfassen(new Einheitsangaben { EinheitId = e.Id, Name = name, Art = art, UebergeordneteEinheitId = uebergeordnet },
                Gruendung, null, start));
            return e.Id;
        }

        public void Profil(Guid verein, Vereinsart art, int stimmrechtAb) =>
            db.Add(Zeitachse.Erfassen(new Vereinseinstellung { EinheitId = verein, Art = art, StimmrechtAb = stimmrechtAb }, Gruendung, null, start));

        public Guid Person(string vorname, string nachname, DateOnly geburt, Geschlecht geschlecht, DateOnly? eintritt, Guid? id = null)
        {
            var p = new Person { Id = id ?? Ids.Neu() };
            db.Add(p);
            var von = eintritt ?? geburt;
            var vorgang = start;
            if (eintritt is { } e && e > Uebernahme)
            {
                vorgang = Vorgang.Neu("Mitglied aufgenommen", new DateTimeOffset(e.ToDateTime(new TimeOnly(18, 0)), TimeSpan.Zero), Kanal.Startdaten,
                    Vorfuehrperson);
                db.Add(vorgang);
            }

            aufnahme[p.Id] = vorgang;
            var name = Zeitachse.Erfassen(new Personenname { PersonId = p.Id, Vorname = vorname, Nachname = nachname }, von, null, vorgang);
            namen[p.Id] = [name];
            db.Add(name);
            db.Add(Zeitachse.Erfassen(new Personenkern { PersonId = p.Id, Geburtsdatum = geburt, Geschlecht = geschlecht }, von, null, vorgang));
            db.Add(Zeitachse.Erfassen(new Kontaktweg
            {
                PersonId = p.Id, Art = Kontaktart.Mail, Wert = $"{Suchname(vorname)}.{Suchname(nachname)}@verein.example.org",
            }, von, null, vorgang));
            return p.Id;
        }

        public void Mitglied(Guid person, DateOnly eintritt, Mitgliedsstatus status, params Guid[] einheiten)
        {
            db.Add(new Mitgliedsnummer { PersonId = person, Nummer = ++nummer });
            var liste = mitgliedschaften[person] = [];
            foreach (var e in einheiten)
            {
                var m = Zeitachse.Erfassen(new Mitgliedschaft { PersonId = person, EinheitId = e, Status = status }, eintritt, null, aufnahme[person]);
                liste.Add(m);
                db.Add(m);
            }
        }

        public void Funktion(Guid person, Guid einheit, Rolle rolle, DateOnly von) =>
            db.Add(Zeitachse.Erfassen(new Funktion { PersonId = person, EinheitId = einheit, Rolle = rolle }, von, null, start));

        public void Haushalt(string name, string strasse, params Guid[] personen)
        {
            var h = new Haushalt { Bezeichnung = $"Haushalt {name}" };
            db.Add(h);
            db.Add(Zeitachse.Erfassen(new Anschrift { HaushaltId = h.Id, Strasse = strasse, Postleitzahl = "48268", Ort = "Greven" },
                new(2010, 1, 1), null, start));
            foreach (var p in personen)
            {
                db.Add(Zeitachse.Erfassen(new Haushaltsmitgliedschaft { HaushaltId = h.Id, PersonId = p }, new(2010, 1, 1), null, start));
            }
        }

        public void Sorge(Guid kind, Guid person, Sorgeart art)
        {
            var s = new Sorgebeziehung { KindId = kind, PersonId = person };
            db.Add(s);
            db.Add(Zeitachse.Erfassen(new Sorgebeziehungsversion { SorgebeziehungId = s.Id, Art = art }, new(2010, 1, 1), null, start));
        }

        public void Bezug(Guid kind, Guid person, Bezugsfunktion funktion) =>
            db.Add(Zeitachse.Erfassen(new Bezugsperson { KindId = kind, PersonId = person, Funktion = funktion }, new(2024, 3, 1), null, start));

        public void Namensaenderung(Guid person, string vorname, string nachname, DateOnly ab, DateTimeOffset erfasst)
        {
            var v = Vorgang.Neu("Name geändert", erfasst, Kanal.Verwaltung, Vorfuehrperson, "Heirat");
            db.Add(v);
            var a = Zeitachse.Setzen(namen[person], new Personenname { PersonId = person, Vorname = vorname, Nachname = nachname }, ab, null, v,
                Erfassungsart.AenderungAbDatum);
            db.AddRange(a.Neu);
        }

        public void Austritt(Guid person, DateOnly zum, DateTimeOffset erfasst)
        {
            var v = Vorgang.Neu("Austritt", erfasst, Kanal.Verwaltung, Vorfuehrperson, "Kündigung zum Jahresende");
            db.Add(v);
            foreach (var m in mitgliedschaften[person].ToList())
            {
                db.AddRange(Zeitachse.Setzen([m], null, zum, null, v, Erfassungsart.AenderungAbDatum).Neu);
            }
        }

        private static string Suchname(string s) => Application.Kern.Suchtext.Normalisieren(s).Replace(' ', '-');
    }
}
