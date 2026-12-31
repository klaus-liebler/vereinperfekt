using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Teilhabe;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Antraege;
using VereinPerfekt.Domain.Auswaerts;
using VereinPerfekt.Domain.Fremdergebnisse;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Fundbuero;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Instandhaltung;
using VereinPerfekt.Domain.Inventar;
using VereinPerfekt.Domain.Sponsoring;
using VereinPerfekt.Domain.Karten;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Laeufe;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Shop;
using VereinPerfekt.Domain.Teilhabe;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Formulare;
using VereinPerfekt.Domain.Umfragen;
using CorePerfect.Abstimmungen;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;
using CorePerfect.Ressourcen;

namespace VereinPerfekt.Infrastructure.Startdaten;

/// <summary>
/// Demodaten des erfundenen Vereins „SC26 Greven“ (Entscheidung Klaus, 19.12.2026): Abteilungen Fußball, Tischtennis, Schach und
/// Inklusionssport, Familien mit Sorgebeziehungen, eine Person mit vielen Rollen (FA-209), eine Namensänderung und ein Austritt für die
/// Datenhistorie. Alle Personen sind erfunden (öffentliches Repository).
/// </summary>
public static partial class Demodaten
{
    /// <summary>Person der Vorführung (Zugang „jonas.brinkmann“): Geschäftsführung, zugleich Mitglied, Trainer und Vater (FA-209).</summary>
    public static readonly Guid Vorfuehrperson = new("01900000-0000-7000-8000-000000000001");

    private static readonly DateOnly Gruendung = new(1926, 5, 1);

    /// <param name="turniertag">Tag des laufenden Vorführturniers (Standard: heute), damit Monitor und Live-Erfassung etwas zeigen.</param>
    /// <param name="feldschutz">Verschlüsselt das Teilhabeprofil der Demodaten; ohne ihn gibt es keines.</param>
    /// <param name="vollstaendig">Mit Familie Reuter und den Vereinstagen im Stadion; die Tests der Dienste rechnen ohne beide.</param>
    public static async Task EinspielenAsync(Datenbank db, DateOnly? turniertag = null, IFeldschutz? feldschutz = null, bool vollstaendig = true, CancellationToken abbruch = default)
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
        d.Funktion(petra, inklusion, Rolle.Kassenfuehrung, new(2021, 1, 1));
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
        d.Telefon(derya, "0171 0000001");
        d.Telefon(tim, "0171 0000002");
        d.Telefon(anna, "0171 0000003");

        // Erwachsener mit rechtlicher Betreuung (Inklusion, Modul 6)
        var karl = d.Person("Karl", "Westhues", new(1997, 8, 1), Geschlecht.Maennlich, new(2020, 1, 1));
        var marion = d.Person("Marion", "Westhues", new(1965, 3, 19), Geschlecht.Weiblich, null);
        d.Mitglied(karl, new(2020, 1, 1), Mitgliedsstatus.Aktiv, verein, inklusion, inklusionsteam);
        d.Sorge(karl, marion, Sorgeart.RechtlicheBetreuung);
        // Übungsleiterin des Inklusionsteams, selbst kein Mitglied
        var nina = d.Person("Nina", "Rolfes", new(1995, 5, 11), Geschlecht.Weiblich, null);
        d.Funktion(nina, inklusionsteam, Rolle.Uebungsleitung, new(2025, 1, 1));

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

        d.Funktion(weitereIds["Günter"], vorstand, Rolle.Kassenpruefung, new(2020, 3, 12));
        d.Funktion(weitereIds["Günter"], verein, Rolle.Geraetewart, new(2022, 1, 1));
        d.Funktion(weitereIds["Günter"], verein, Rolle.Objektbetreuung, new(2025, 1, 1));

        // Mutter von Noah (E-Jugend), selbst kein Mitglied: sagt für ihr Kind zu und sucht eine Mitfahrgelegenheit (Modul 10)
        var kerstin = d.Person("Kerstin", "Overbeck", new(1985, 9, 9), Geschlecht.Weiblich, null);
        d.Sorge(weitereIds["Noah"], kerstin, Sorgeart.GemeinsamesSorgerecht);

        // Hannah ist 15 und sagt selbst zu und ab (FA-506)
        d.Selbstantwort(weitereIds["Hannah"], new(2025, 9, 1));

        // Doppelt erfasst (UC-207): Elif ist Mitglied und steht unter ihrem neuen Namen noch einmal als Notfallkontakt von Clara
        var elifDoppelt = d.Person("Elif", "Demir-Kaya", new(1999, 9, 9), Geschlecht.Weiblich, null);
        d.Bezug(weitereIds["Clara"], elifDoppelt, Bezugsfunktion.Notfallkontakt);
        d.Telefon(elifDoppelt, "0171 0000004");

        // Beitragsordnung (erfundene Beträge) mit Familienhöchstbetrag; Elif studiert, für Anna zahlt Jonas mit
        d.Beitragsordnung(verein, (tischtennis, 2400), (schach, 1200));
        d.Pflichtstunden(verein, befreit: ute, gutschriften: [(jonas, new(2025, 4, 12), 300), (anna, new(2025, 9, 20), 240), (lena, new(2025, 9, 20), 480)]);
        d.Ermaessigung(weitereIds["Elif"], Ermaessigungsart.Studium, new(2025, 10, 1), new(2027, 10, 1));
        d.Zahler(anna, jonas);
        // Veröffentlichte Beispielnummern, keine echten Konten
        d.Vereinskonto(verein, "SC26 Greven e. V.", "DE89370400440532013000", "DE98ZZZ09999999999");
        d.Buchhaltung(verein, inklusion);
        d.Mandat(jonas, "VP-00001", "Jonas Brinkmann", "DE02120300000000202051");
        d.Mandat(ute, "VP-00002", "Ute Hoffmann", "DE02500105170137075030");

        // Austritt zum Jahresende 2025 (Datenhistorie, Stichtagsliste)
        var olaf = d.Person("Olaf", "Kortmann", new(1970, 10, 10), Geschlecht.Maennlich, new(1995, 1, 1));
        d.Mitglied(olaf, new(1995, 1, 1), Mitgliedsstatus.Aktiv, verein, fussball);
        d.Austritt(olaf, new(2026, 1, 1), new DateTimeOffset(2025, 11, 3, 15, 0, 0, TimeSpan.Zero));

        // Zugänge für die Klick-Anmeldung in der Entwicklung: je eine Person pro typischer Rolle
        foreach (var (person, kennung) in new[]
                 {
                     (jonas, "jonas.brinkmann"), (ute, "ute.hoffmann"), (bernd, "bernd.albers"), (petra, "petra.lohmann"), (lena, "lena.kemper"),
                     (anna, "anna.brinkmann"), (derya, "derya.yilmaz"), (olaf, "olaf.kortmann"), (kerstin, "kerstin.overbeck"),
                     (nina, "nina.rolfes"), (weitereIds["Günter"], "guenter.bussmann"),
                 })
        {
            db.Add(new Zugang { PersonId = person, Kennung = kennung });
        }

        var tag = turniertag ?? Vereinszeit.Heute(TimeProvider.System);
        var (hallencup, auental) = Turniere(db, tag, feldschutz, verein, eJugend, tischtennis, jonas);
        Fundbuero(db, tag, hallencup, jonas, anna);
        Liga(db, tag, eJugend, jonas);
        Wertungen(db, tag, lena, (anna, 1187, 1204), (weitereIds["Elif"], 1342, 1329));
        Auswaerts(db, tag, eJugend, auental, jonas, anna, kerstin, mats, weitereIds["Noah"], weitereIds["Lukas"], weitereIds["Mia"]);
        Antraege(db, tag, inklusionsteam, tischtennis);
        Training(db, tag, verein, eJugend, inklusionsteam, tischtennis, jonas, nina, lena, [mats, weitereIds["Noah"], weitereIds["Lukas"]], [anna, ute, weitereIds["Elif"]]);
        d.Terminbeitrag(tischtennis, befreit: ute);
        Nachricht(db, tag, eJugend, jonas, anna, kerstin, mats, weitereIds["Noah"]);
        Teilhabe(db, tag, feldschutz, derya, emir, inklusionsteam);
        Versammlungen(db, tag, verein, vorstand, jonas, ute, bernd);
        Sommerfest(db, tag, verein, jonas, ute, anna, lena, bernd, petra, nina, kerstin);
        Laeufe(db, tag, verein, jonas);
        Konzert(db, tag, verein, jonas, anna);
        Shop(db, tag, verein, bernd, anna, mats, eJugend, jonas);
        Turnierstartgeld(db, tag);
        Inventar(db, tag, feldschutz, jonas, anna, eJugend);
        Verguetung(db, tag, feldschutz, inklusionsteam, tischtennis, ute, petra, nina, lena);
        Jahresplan(db, tag, vorstand, fussball, tischtennis, inklusion, ute, bernd);
        Verbaende(db, tag, jonas, anna, mats, verein, [fussball, tischtennis, schach], bernd, ute);
        Sponsoren(db, tag, ute, bernd, inklusionsteam);
        Repertoire(db, tag, verein, d.Einheit("Blasorchester", Einheitsart.Ensemble, verein, Vereinsart.Musik), d.Einheit("Theatergruppe", Einheitsart.Ensemble, verein, Vereinsart.Theater), jonas, ute, bernd, weitereIds);
        if (vollstaendig)
        {
            Familie(d, tag, verein, tischtennis, fussball, schach);
            Festtage(db, tag, verein, [fussball, tischtennis, schach], jonas, ute, petra, lena, bernd);
        }

        await db.SaveChangesAsync(abbruch);
    }

    /// <summary>Meldelink des erfundenen Gastvereins SV Auental für den Frühjahrscup (nur Demodaten, öffentlich bekannt).</summary>
    public const string DemoMeldecode = "SVAUENTAL-DEMO";

    /// <summary>Monitoradressen des Hallencups: <c>/m/HALLE</c> und <c>/m/HALLE/1</c> (nur Demodaten).</summary>
    public const string DemoMonitorcode = "HALLE";

    /// <summary>Spielsteuerung für ein Feld des Hallencups: <c>/feld/FELD1-DEMO</c> (nur Demodaten, öffentlich bekannt).</summary>
    public static string DemoFeldcode(int feld) => $"FELD{feld}-DEMO";

    /// <summary>Je Feld ein Link zur Spielsteuerung (FA-804), ohne Feldschutz keiner.</summary>
    private static void Feldlinks(Datenbank db, IFeldschutz? feldschutz, Turnier turnier, Vorgang anlage, Func<int, string>? code = null)
    {
        if (feldschutz is not null)
        {
            db.AddRange(Enumerable.Range(1, turnier.Felder).Select(f => Turniercodes.Geraet(feldschutz, turnier.Id, Zugangslinkart.Feld, f, anlage, code?.Invoke(f))));
        }
    }

    /// <summary>Service für Gäste beim Hallencup (FA-1415, FA-1416): zwei Stände mit Karte, Ruheraum und Fundbüro vor Ort.</summary>
    private static void Gastservice(Datenbank db, Guid veranstaltung, Vorgang anlage)
    {
        Servicestelle Stelle(Servicestellenart art, string name, string weg, TimeOnly von, TimeOnly bis, string? hinweis)
        {
            var s = Neu(new Servicestelle { VeranstaltungId = veranstaltung, Art = art, Name = name, Weg = weg, Von = von, Bis = bis, Stufenlos = true, Hinweis = hinweis }, anlage);
            db.Add(s);
            return s;
        }

        void Karte(Servicestelle stand, params (string Name, int Cent, Kostform Form, string? Allergene, bool Weg)[] speisen) => db.AddRange(speisen.Select(x => Neu(new Speiseangebot
        {
            ServicestelleId = stand.Id, Name = x.Name, PreisCent = x.Cent, Kostform = x.Form, Allergene = x.Allergene, Ausverkauft = x.Weg,
        }, anlage)));

        Karte(Stelle(Servicestellenart.Verkauf, "Kuchenbuffet", "Im Foyer, rechts neben dem Eingang", new(9, 30), new(16, 0), "Der Erlös geht an die Jugend. Bezahlen bar oder mit Karte."),
            ("Waffel mit Puderzucker", 200, Kostform.Vegetarisch, "Weizen, Ei, Milch", false), ("Apfelkuchen", 250, Kostform.Vegan, "Weizen", false),
            ("Käsekuchen", 250, Kostform.Vegetarisch, "Weizen, Ei, Milch", true), ("Kaffee, Tee", 150, Kostform.Vegan, null, false));
        Karte(Stelle(Servicestellenart.Verkauf, "Grill und Getränke", "Auf dem Schulhof, durch die Glastür hinter Feld 2", new(11, 0), new(15, 30), null),
            ("Bratwurst im Brötchen", 350, Kostform.OhneAngabe, "Weizen, Senf", false), ("Grillkäse im Brötchen", 350, Kostform.Vegetarisch, "Weizen, Milch", false),
            ("Mineralwasser 0,5 l", 150, Kostform.Vegan, null, false), ("Apfelschorle 0,5 l", 200, Kostform.Vegan, null, false));
        Stelle(Servicestellenart.Ruheraum, "Ruheraum in der Schulbücherei", "Vom Foyer den Flur geradeaus, dritte Tür links. Dem blauen Streifen auf dem Boden folgen.", new(9, 30), new(16, 30),
            "Gedimmtes Licht, Sitzsäcke und Gehörschutz zum Ausleihen. Petra vom Inklusionsteam hilft gern weiter.");
        Stelle(Servicestellenart.Fundbuero, "Turniertisch", "In der Halle zwischen Feld 1 und Feld 2", new(9, 30), new(17, 0), null);
    }

    /// <summary>
    /// Drei Turniere: der Hallencup der E-Jugend läuft am Turniertag (ausgelost mit Startwert 2026, die ersten Spiele haben Ergebnisse,
    /// eines davon korrigiert), die Vereinsmeisterschaft Tischtennis ist vier Wochen später noch in Planung, der Frühjahrscup hat eine
    /// offene Online-Meldung. Gastvereine sind erfunden. Liefert die Veranstaltung des Hallencups und den SV Auental.
    /// </summary>
    private static (Guid Hallencup, Guid Auental) Turniere(Datenbank db, DateOnly tag, IFeldschutz? feldschutz, Guid verein, Guid eJugend, Guid tischtennis, Guid leitung)
    {
        var anlage = V(db, "Turnier angelegt", Zeitpunkt(tag.AddDays(-42)), leitung);
        var gastvereine = new[] { "SV Auental", "FC Wiesenau", "SG Brückenhain", "DJK Lehmbeck", "SC Auental 09" }
            .ToDictionary(n => n, n => Neu(new Organisation { Name = n }, anlage));
        db.AddRange(gastvereine.Values);
        db.Add(Neu(new Vereinszeichen { EinheitId = verein, BildId = Foto(db, anlage, "wappen-sc26", "Wappen SC26 Greven"), Farbe = "#1d5c3a", Schlachtruf = "Sechsundzwanzig, hier sind wir!" }, anlage));

        // Erfundene, selbst gezeichnete Wappen (FA-815); der SG Brückenhain fehlt eins, dort stehen die Initialen
        foreach (var (gast, datei, farbe, ruf) in new[]
                 {
                     ("SV Auental", "wappen-auental", "#1f4e8c", "Auental, stark wie Stahl!"), ("FC Wiesenau", "wappen-wiesenau", "#2f7d32", "Wiese, Wiese, Wiesenau!"),
                     ("SG Brückenhain", null, "#8a4b00", "Brücken bauen, Tore schauen!"), ("DJK Lehmbeck", "wappen-lehmbeck", "#a3262a", null), ("SC Auental 09", "wappen-auental09", "#6a3d8f", "Null-neun, wir freun uns!"),
                 })
        {
            db.Add(Neu(new Vereinszeichen { OrganisationId = gastvereine[gast].Id, BildId = datei is null ? null : Foto(db, anlage, datei, $"Wappen {gast}"), Farbe = farbe, Schlachtruf = ruf }, anlage));
        }

        var halle = Neu(new Veranstaltung { EinheitId = eJugend, Name = "Hallencup E-Jugend", Ort = "Sporthalle am Schulzentrum", ErsterTag = tag, Beginn = new TimeOnly(9, 30) },
            anlage);
        var cup = Neu(new Turnier
        {
            VeranstaltungId = halle.Id, Beginn = new TimeOnly(10, 0), Regelwerk = Regelwerk.Fussball, Felder = 2, SpieldauerMinuten = 12, WechselzeitMinuten = 3,
            Gruppen = 2, SpielUmPlatzDrei = true, Monitorcode = DemoMonitorcode, Kaderangabe = Kaderangabe.Keine, // Kinderturnier: kein Kader nötig
        }, anlage);
        db.AddRange(halle, cup);
        Feldlinks(db, feldschutz, cup, anlage, DemoFeldcode);
        Gastservice(db, halle.Id, anlage);
        var teams = new (string Name, string? Gast, string? Bemerkung)[]
        {
            ("SC26 Greven I", null, null), ("SV Auental", "SV Auental", null), ("FC Wiesenau", "FC Wiesenau", null),
            ("SG Brückenhain", "SG Brückenhain", null), ("SC26 Greven II", null, null), ("DJK Lehmbeck", "DJK Lehmbeck", null),
            ("SC26 Greven Inklusionsteam", null, "Zwei Kinder mit Begleitperson; Wechselbank in Feldnähe, Spielzeit ohne Abpfiff-Pfiff (Geräusch)"),
            ("SC Auental 09", "SC Auental 09", null),
        };
        var mannschaften = teams.Select((t, i) => Neu(new Turniermannschaft
        {
            TurnierId = cup.Id, Name = t.Name, OrganisationId = t.Gast is { } g ? gastvereine[g].Id : null, EinheitId = t.Gast is null ? eJugend : null,
            Setzplatz = i + 1, Bemerkung = t.Bemerkung,
        }, anlage)).ToList();
        db.AddRange(mannschaften);
        var vereine = mannschaften.ToDictionary(m => m.Id, m => m.OrganisationId is { } o ? gastvereine.Values.First(x => x.Id == o).Name : "SC26 Greven");
        var (los, einteilung, spiele) = Application.Turniere.TurnierDienst.LosUndSpielplan(cup, halle.ErsterTag, mannschaften, vereine, 2026,
            V(db, "Gruppen ausgelost", Zeitpunkt(tag.AddDays(-7)), leitung));
        db.Add(los);
        db.AddRange(einteilung);
        db.AddRange(spiele);

        // Die ersten sechs Spiele sind gespielt; Spiel 2 wurde nach einem Übertragungsfehler korrigiert (UC-807).
        int[][] tore = [[2, 1], [0, 0], [3, 1], [1, 2], [1, 1], [0, 2]];
        var anpfiff = spiele[0].Beginn;
        for (var i = 0; i < tore.Length; i++)
        {
            var meldung = new Ergebnismeldung { SpielId = spiele[i].Id, ToreHeim = tore[i][0], ToreGast = tore[i][1] };
            // tatsächliche Zeiten: eine Minute nach Plan angepfiffen
            var (beginn, ende) = (V(db, "Spiel angepfiffen", spiele[i].Beginn.AddMinutes(1), leitung), V(db, "Ergebnis gemeldet", spiele[i].Beginn.AddMinutes(14), leitung));
            foreach (var (art, vorgang) in new[] { (Ablaufart.Anpfiff, beginn), (Ablaufart.Abpfiff, ende) })
            {
                var ablauf = new Spielablauf { SpielId = spiele[i].Id, Art = art, Geschehen = vorgang.Zeitpunkt };
                ablauf.Durch(vorgang);
                db.Add(ablauf);
            }

            meldung.Durch(ende);
            db.Add(meldung);
        }

        var korrektur = new Ergebnismeldung { SpielId = spiele[1].Id, ToreHeim = 1, ToreGast = 0 };
        korrektur.Durch(V(db, "Ergebnis korrigiert", anpfiff.AddMinutes(40), leitung, "Tor in der Schlussminute auf dem Spielbericht übersehen"));
        db.Add(korrektur);

        // Hinweisfolien für die Monitore (UC-903)
        cup.LageplanId = Foto(db, anlage, "lageplan", "Lageplan: Sporthalle in der Mitte mit Eingang unten, Grill rechts vor dem Eingang, Gymnastikraum rechts, Parkplatz links unten");
        db.AddRange(new[]
        {
            new Hinweisfolie { TurnierId = cup.Id, Reihenfolge = 1, Titel = "Hunger?", Text = "Grillstand am Eingang · Kuchenbuffet in der Halle · Getränke am Vereinsheim", Ort = "Eingang und Halle", BildId = Foto(db, anlage, "grill", "Grill mit Würstchen"), Planfeld = "H8" },
            new Hinweisfolie { TurnierId = cup.Id, Reihenfolge = 2, Titel = "Fundsachen", Text = "Liegen gelassen? Fundsachen sind am Turniertisch – oder in der App unter Fundbüro.", Ort = "Turniertisch" },
            new Hinweisfolie { TurnierId = cup.Id, Reihenfolge = 3, Titel = "Ruhiger Raum", Text = "Zu laut? Im Gymnastikraum neben der Halle ist es ruhig – für alle, die eine Pause brauchen.", Ort = "Gymnastikraum", Planfeld = "I4" },
            new Hinweisfolie { TurnierId = cup.Id, Reihenfolge = 4, Titel = "Siegerehrung", Text = "Nach dem Finale auf Feld 1. Alle Mannschaften bekommen eine Urkunde." },
        }.Select(h => Neu(h, anlage)));

        var planung = V(db, "Turnier angelegt", Zeitpunkt(tag.AddDays(-3)), leitung);
        var meisterschaft = Neu(new Veranstaltung
        {
            EinheitId = tischtennis, Name = "Vereinsmeisterschaft Tischtennis", Ort = "Turnhalle Lindenweg", ErsterTag = tag.AddDays(28), Beginn = new TimeOnly(14, 0),
        }, planung);
        var tischtennisturnier = Neu(new Turnier
        {
            VeranstaltungId = meisterschaft.Id, Beginn = new TimeOnly(14, 0), Regelwerk = Regelwerk.Saetze, Einzelturnier = true, Felder = 4, SpieldauerMinuten = 20, WechselzeitMinuten = 5,
            Gruppen = 2, SpielUmPlatzDrei = false, Monitorcode = "TENNS",
        }, planung);
        db.AddRange(meisterschaft, tischtennisturnier);
        Feldlinks(db, feldschutz, tischtennisturnier, planung);
        // Zwei Mitglieder sind gemeldet; Elif zeigt ihren Namen, Anna hat noch nicht entschieden (FA-912)
        var elifMeldung = Neu(new Turniermannschaft { TurnierId = tischtennisturnier.Id, Name = "Elif Demir", PersonId = Spielerin("Elif"), EinheitId = tischtennis, Setzplatz = 1 }, planung);
        var freigabe = new Namensfreigabe { TurniermannschaftId = elifMeldung.Id, Einwilligung = Einwilligende.Selbst, Fassung = Namensregeln.Fassung };
        freigabe.Durch(planung);
        db.AddRange(elifMeldung, freigabe, Neu(new Turniermannschaft { TurnierId = tischtennisturnier.Id, Name = "Anna Brinkmann", PersonId = Spielerin("Anna"), EinheitId = tischtennis, Setzplatz = 2 }, planung));
        Guid Spielerin(string vorname) => db.Set<Mitgliedschaft>().Local.Where(m => m.EinheitId == tischtennis).Select(m => m.PersonId).First(p => db.Set<Personenname>().Local.Any(n => n.PersonId == p && n.Vorname == vorname));

        // Frühjahrscup mit offener Online-Meldung: Gastverein SV Auental hat eine Mannschaft gemeldet, ein Kind ist zu alt (Prüfbefund).
        var ausschreibung = V(db, "Turnier angelegt", Zeitpunkt(tag.AddDays(-10)), leitung);
        var nord = Neu(new Veranstaltung { EinheitId = eJugend, Name = "Frühjahrscup E-Jugend", Ort = "Sportpark Greven-Nord", ErsterTag = tag.AddDays(56) }, ausschreibung);
        var fruehjahr = Neu(new Turnier
        {
            VeranstaltungId = nord.Id, Beginn = new TimeOnly(10, 0), Regelwerk = Regelwerk.Fussball, Felder = 3, SpieldauerMinuten = 10, WechselzeitMinuten = 2, Gruppen = 2, StartgeldCent = 3500,
            Meldeschluss = Zeitpunkt(tag.AddDays(42)), JahrgangAb = 2016, JahrgangBis = 2017, KaderHoechstzahl = 10, KaderVorlaufMinuten = 60,
            Monitorcode = "FRUEH", RanglisteOeffentlich = false, // Kinder: Vorgabe nach FA-912; der Hallencup zeigt seine Tabellen bewusst
        }, ausschreibung);
        db.AddRange(nord, fruehjahr);
        Feldlinks(db, feldschutz, fruehjahr, ausschreibung);
        var auental = gastvereine["SV Auental"];
        var einladung = Neu(new Zugangslink
        {
            Art = Zugangslinkart.Gastverein, TurnierId = fruehjahr.Id, OrganisationId = auental.Id, CodeHash = Zugangslink.Hash(DemoMeldecode),
        }, V(db, "Gastverein eingeladen", Zeitpunkt(tag.AddDays(-9)), leitung));
        db.Add(einladung);
        db.Add(Neu(new Turniermannschaft { TurnierId = fruehjahr.Id, Name = "SC26 Greven E1", EinheitId = eJugend, Setzplatz = 1 }, ausschreibung));
        var gemeldet = V(db, "Mannschaft gemeldet", Zeitpunkt(tag.AddDays(-5)), null);
        (gemeldet.Kanal, gemeldet.ZugangslinkId) = (Kanal.Zugangslink, einladung.Id);
        var auentalE1 = Neu(new Turniermannschaft { TurnierId = fruehjahr.Id, Name = "SV Auental E1", OrganisationId = auental.Id, Setzplatz = 2 }, gemeldet);
        db.Add(auentalE1);
        foreach (var (rolle, name, jahr, bemerkung) in new (Kaderrolle, string, int?, string?)[]
                 {
                     (Kaderrolle.Spieler, "Finn Auer", 2016, null), (Kaderrolle.Spieler, "Lea Brandt", 2016, null), (Kaderrolle.Spieler, "Ole Kruse", 2017, null),
                     (Kaderrolle.Spieler, "Jona Wiese", 2017, "nutzt Hörgeräte – bitte Handzeichen beim Abpfiff"), (Kaderrolle.Spieler, "Tom Haller", 2014, null),
                     (Kaderrolle.Betreuer, "Sandra Auer", null, null),
                 })
        {
            db.Add(Neu(new Kadereintrag { TurniermannschaftId = auentalE1.Id, Rolle = rolle, Name = name, Geburtsjahr = jahr, Bemerkung = bemerkung }, gemeldet));
        }

        return (halle.Id, auental.Id);
    }

    /// <summary>Wertungszahlen im Tischtennis, frei erfunden (UC-1103).</summary>
    private static void Wertungen(Datenbank db, DateOnly tag, Guid leitung, params (Guid Person, decimal Vorher, decimal Jetzt)[] werte)
    {
        var v = V(db, "Wertungszahl eingetragen", new(tag.AddDays(-12).ToDateTime(new TimeOnly(19, 0)), TimeSpan.Zero), leitung);
        foreach (var (person, vorher, jetzt) in werte)
        {
            db.Add(Neu(new Wertungszahl { PersonId = person, Art = Wertungsart.Ttr, Wert = vorher, Stand = tag.AddDays(-104) }, v));
            db.Add(Neu(new Wertungszahl { PersonId = person, Art = Wertungsart.Ttr, Wert = jetzt, Stand = tag.AddDays(-13) }, v));
        }
    }

    /// <summary>Hallenkreisliga der E-Jugend (Modul 11), eingefügt von der Übungsleitung: gespielte und kommende Spiele und die Tabelle, alles erfunden.</summary>
    private static void Liga(Datenbank db, DateOnly tag, Guid eJugend, Guid trainer)
    {
        var v = V(db, "Fremdergebnisse eingefügt", new(tag.AddDays(-2).ToDateTime(new TimeOnly(19, 0)), TimeSpan.Zero), trainer);
        var liga = Neu(new Fremdwettbewerb { EinheitId = eJugend, Bezeichnung = "Hallenkreisliga E-Jugend", EigenerName = "SC26 Greven" }, v);
        db.Add(liga);
        void Spiel(int tage, int stunde, string heim, string gast, int? h = null, int? g = null) => db.Add(Neu(new Fremdspiel
        {
            FremdwettbewerbId = liga.Id, Tag = tag.AddDays(tage), Beginn = new(stunde, 0), Heim = heim, Gast = gast, PunkteHeim = h, PunkteGast = g,
        }, v));
        Spiel(-16, 10, "SC26 Greven", "TV Emsauen 08", 4, 2);
        Spiel(-16, 11, "SG Brückenhain", "DJK Lehmbeck", 1, 1);
        Spiel(-9, 10, "DJK Lehmbeck", "SC26 Greven", 2, 2);
        Spiel(-9, 12, "TV Emsauen 08", "SG Brückenhain", 0, 3);
        Spiel(5, 10, "SC26 Greven", "SG Brückenhain");
        Spiel(5, 11, "DJK Lehmbeck", "TV Emsauen 08");
        var stand = new Fremdstand { FremdwettbewerbId = liga.Id };
        stand.Durch(v);
        db.Add(stand);
        db.AddRange(new[] { ("SG Brückenhain", "4"), ("SC26 Greven", "4"), ("DJK Lehmbeck", "2"), ("TV Emsauen 08", "0") }
            .Select((x, i) => new Fremdtabellenzeile { FremdstandId = stand.Id, Platz = i + 1, Mannschaft = x.Item1, Spiele = 2, Wertung = x.Item2 }));
    }

    /// <summary>
    /// Einladung des SV Auental zum „Auental-Cup“ (Modul 10): Mats und Noah haben zugesagt, Lukas abgesagt (von der Übungsleitung eingetragen),
    /// Mia hat noch nicht geantwortet, deshalb fehlen im Kader noch zwei und ein Kind im Tor (UC-716). Anna bietet drei Plätze an, Kerstin sucht einen für Noah – die Mitfahrbörse schlägt die Zuordnung vor.
    /// Zum Sommerturnier des FC Wiesenau ist noch nicht zugesagt: eine Vorabanfrage (UC-715). Zum nächsten Ligaspiel ist eingeladen.
    /// </summary>
    private static void Auswaerts(Datenbank db, DateOnly tag, Guid eJugend, Guid auental, Guid trainer, Guid anna, Guid kerstin, Guid mats, Guid noah, Guid lukas, Guid mia)
    {
        DateTimeOffset Am(int tage, int stunde) => new(tag.AddDays(tage).ToDateTime(new TimeOnly(stunde, 0)), TimeSpan.Zero);
        var eingestellt = V(db, "Einladung eingestellt", Am(-3, 18), trainer);
        var cup = Neu(new Veranstaltung
        {
            EinheitId = eJugend, OrganisationId = auental, Name = "Auental-Cup E-Jugend", Ort = "Auehalle, Auental", ErsterTag = tag.AddDays(14), Beginn = new TimeOnly(10, 0),
        }, eingestellt);
        var a = Neu(new Auswaertsteilnahme
        {
            VeranstaltungId = cup.Id, Treffpunkt = "Vereinsheim SC26, 8:15 Uhr",
            Hinweis = "Das Startgeld übernimmt der Verein. Bitte Hallenschuhe, Trikot und Trinkflasche mitbringen.",
            Meldeweg = "Meldeportal des SV Auental (Link aus deren Einladung); Kader bis 1 Stunde vor dem ersten Spiel",
        }, eingestellt);
        db.AddRange(cup, a, Stand(cup, Terminzusage.Zugesagt, null, eingestellt));
        db.Add(Neu(new Fahrteinwilligung { KindId = noah }, V(db, "Einwilligung in Mitfahrten im Privat-Pkw erteilt", Am(-40, 19), kerstin, kanal: Kanal.App)));

        // Vier Kinder braucht die E-Jugend mindestens; das Tor hütet Lukas, Noah kann einspringen (UC-716)
        db.Add(Zeitachse.Erfassen(new Gruppeneinstellung { EinheitId = eJugend, Mindestzahl = 4, Wunschzahl = 7 }, tag.AddDays(-3), null, eingestellt));
        var tor = Neu(new Besetzungsposten { EinheitId = eJugend, Name = "Tor", Mindestzahl = 1 }, eingestellt);
        db.AddRange(tor, Neu(new Domain.Termine.Besetzung { BesetzungspostenId = tor.Id, PersonId = lukas, Art = Besetzungsart.Erstbesetzung }, eingestellt),
            Neu(new Domain.Termine.Besetzung { BesetzungspostenId = tor.Id, PersonId = noah, Art = Besetzungsart.KannUebernehmen }, eingestellt));

        // Vorabanfrage: Ob die Mannschaft fährt, entscheidet sich nächste Woche
        var gefragt = V(db, "Einladung eingestellt", Am(-1, 18), trainer);
        var wiesenau = Neu(new Veranstaltung
        {
            EinheitId = eJugend, OrganisationId = db.Set<Organisation>().Local.First(o => o.Name == "FC Wiesenau").Id, Name = "Wiesenauer Kleinfeldturnier", Ort = "Sportplatz Wiesenau", ErsterTag = tag.AddDays(35), Beginn = new TimeOnly(11, 0),
        }, gefragt);
        var klein = Neu(new Auswaertsteilnahme { VeranstaltungId = wiesenau.Id, Hinweis = "Gespielt wird mit fünf Feldspielern und Torwart.", Meldeweg = "Antwort an die Turnierleitung des FC Wiesenau", Uebernachtung = true }, gefragt);
        db.AddRange(wiesenau, klein, Stand(wiesenau, Terminzusage.Angefragt, tag.AddDays(8), gefragt));
        var spiel = db.Set<Fremdspiel>().Local.First(s => s.Tag == tag.AddDays(5) && s.Heim == "SC26 Greven");
        db.AddRange(Eingeladen(new() { AuswaertsteilnahmeId = a.Id, AntwortBis = tag.AddDays(7) }, eingestellt),
            Eingeladen(new() { AuswaertsteilnahmeId = klein.Id, AntwortBis = tag.AddDays(6), Text = "Hättet ihr Lust? Erst wenn genug können, sagen wir zu." }, gefragt),
            Eingeladen(new() { FremdspielId = spiel.Id, AntwortBis = tag.AddDays(4) }, gefragt));
        foreach (var kind in new[] { mats, mia })
        {
            var r = new Rueckmeldung { AuswaertsteilnahmeId = klein.Id, PersonId = kind, Antwort = Domain.Termine.Antwort.Zusage };
            r.Durch(V(db, "Rückmeldung eingetragen", Am(-1, 19), trainer));
            db.Add(r);
        }

        Einladung Eingeladen(Einladung e, Vorgang v)
        {
            e.EinheitId = eJugend;
            e.Durch(v);
            return e;
        }

        static Terminstand Stand(Veranstaltung v, Terminzusage wie, DateOnly? bis, Vorgang vorgang)
        {
            var s = new Terminstand { VeranstaltungId = v.Id, Stand = wie, EntscheidungBis = bis };
            s.Durch(vorgang);
            return s;
        }

        Rueckmeldung Antwort(Guid person, Antwort antwort, string? bemerkung, Vorgang v)
        {
            var r = new Rueckmeldung { AuswaertsteilnahmeId = a.Id, PersonId = person, Antwort = antwort, Bemerkung = bemerkung };
            r.Durch(v);
            return r;
        }

        var annaAbend = V(db, "Rückmeldung und Fahrangebot", Am(-3, 19), anna, kanal: Kanal.App);
        var kerstinMorgen = V(db, "Rückmeldung und Mitfahrgesuch", Am(-2, 7), kerstin, kanal: Kanal.App);
        db.AddRange(
            Antwort(mats, Domain.Termine.Antwort.Zusage, null, annaAbend),
            Antwort(noah, Domain.Termine.Antwort.Zusage, "kann erst ab 11 Uhr", kerstinMorgen),
            Antwort(lukas, Domain.Termine.Antwort.Absage, "Familienfeier (telefonisch)", V(db, "Rückmeldung eingetragen", Am(-2, 18), trainer)));
        db.Add(Neu(new Kadereintrag { AuswaertsteilnahmeId = a.Id, PersonId = trainer, Rolle = Kaderrolle.Betreuer }, eingestellt));
        db.Add(Neu(new Fahrangebot
        {
            VeranstaltungId = cup.Id, FahrendePersonId = anna, Richtung = Fahrtrichtung.HinUndZurueck, Plaetze = 3, Kindersitze = 1, Abfahrt = "Am Sportplatz 3",
        }, annaAbend));
        db.Add(Neu(new Mitfahrgesuch { VeranstaltungId = cup.Id, MitfahrendePersonId = noah, Richtung = Fahrtrichtung.HinUndZurueck, Plaetze = 1, Kindersitz = true },
            kerstinMorgen));
    }

    /// <summary>Zwei offene Online-Anträge (über die TYPO3-Website und die eigene Seite) und die eingetragene Vereinswebsite.</summary>
    private static void Antraege(Datenbank db, DateOnly tag, Guid inklusionsteam, Guid tischtennis)
    {
        var abend = new DateTimeOffset(tag.AddDays(-2).ToDateTime(new TimeOnly(19, 40)), TimeSpan.Zero);
        db.Add(Neu(new Einbettungsseite { Adresse = "https://www.verein.example.org", Bezeichnung = "Vereinswebsite (TYPO3)" },
            V(db, "Website für Einbettung eingetragen", abend.AddDays(-30), Vorfuehrperson)));
        var finn = new Mitgliedsantrag
        {
            Vorname = "Finn", Nachname = "Gerdes", Geburtsdatum = new(2015, 5, 11), Geschlecht = Geschlecht.Maennlich,
            Mail = "familie.gerdes@verein.example.org", Strasse = "Mühlenweg 4", Postleitzahl = "48268", Ort = "Greven",
            ErziehungsberechtigtName = "Sabine Gerdes", ErziehungsberechtigtMail = "familie.gerdes@verein.example.org",
            Unterstuetzung = "Finn braucht bei neuen Situationen etwas Vorlauf. In den ersten Wochen kommt seine Schulbegleitung mit.",
            Probetraining = true, Quelle = "typo3", Herkunft = "https://www.verein.example.org",
        };
        finn.Durch(V(db, "Mitgliedsantrag eingegangen", abend, null, kanal: Kanal.OnlineAntrag));
        var tobias = new Mitgliedsantrag
        {
            Vorname = "Tobias", Nachname = "Kröger", Geburtsdatum = new(1990, 2, 27), Geschlecht = Geschlecht.Maennlich,
            Mail = "tobias.kroeger@verein.example.org", Telefon = "0171 0000000", Strasse = "Kirchstraße 9", Postleitzahl = "48268", Ort = "Greven",
            Quelle = "direkt",
        };
        tobias.Durch(V(db, "Mitgliedsantrag eingegangen", abend.AddHours(20), null, kanal: Kanal.OnlineAntrag));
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
                db.Add(new Antragseinwilligung { MitgliedsantragId = antrag.Id, Art = art, Erteilt = arten.Contains(art), Fassung = Antragsregeln.Fassung });
            }
        }
    }

    /// <summary>
    /// Fundbüro (Modul 20): drei offene Fundsachen (eine vom Hallencup, eine Wertsache), eine schon ausgegebene; eine Verlustmeldung
    /// eines Gastes, die zur Trainingsjacke passt, und eine dringende eines Mitglieds (Sportbrille) ohne Treffer.
    /// </summary>
    private static void Fundbuero(Datenbank db, DateOnly tag, Guid hallencup, Guid finder, Guid mitglied)
    {
        DateTimeOffset Am(int tage, int stunde, int minute = 0) => new(tag.AddDays(tage).ToDateTime(new TimeOnly(stunde, minute)), TimeSpan.Zero);
        Fundsache Fund(Fundkategorie k, string beschreibung, string fundort, DateTimeOffset gefunden, string aufbewahrung, Guid? veranstaltung = null) =>
            Neu(new Fundsache
            {
                Kategorie = k, Beschreibung = beschreibung, Fundort = fundort, GefundenAm = gefunden, VeranstaltungId = veranstaltung, Aufbewahrungsort = aufbewahrung,
            }, V(db, "Fundsache erfasst", gefunden.AddMinutes(10), finder));

        var flasche = Fund(Fundkategorie.Trinkflasche, "Blaue Trinkflasche mit Stern", "Tribüne Sporthalle", Am(0, 8, 45), "Kiste am Turniertisch",
            hallencup);
        var jacke = Fund(Fundkategorie.Kleidung, "Schwarze Trainingsjacke Größe 140, Initiale „J. W.“ im Kragen", "Umkleide 2 (Gäste)", Am(-3, 17, 30),
            "Geräteraum, Fundkiste");
        var kopfhoerer = Fund(Fundkategorie.Elektronik, "Weiße kabellose Kopfhörer im Ladeetui mit Kratzer", "Tribüne Sporthalle", Am(-2, 19, 0),
            "Geschäftsstelle, abschließbarer Schrank");
        var schuhe = Fund(Fundkategorie.Schuhe, "Graue Hallenschuhe Größe 33", "Halle, Bank Feld 1", Am(-12, 16, 0), "Geräteraum, Fundkiste");
        db.AddRange(flasche, jacke, kopfhoerer, schuhe);
        flasche.BildId = Foto(db, V(db, "Foto der Fundsache", Am(0, 8, 55), finder), "trinkflasche", "Blaue Trinkflasche mit Stern");
        var ausgabe = new Fundsachenausgabe { FundsacheId = schuhe.Id, AnWen = "Vater von Ben (E-Jugend)" };
        ausgabe.Durch(V(db, "Fundsache ausgegeben", Am(-10, 17, 0), finder));
        db.Add(ausgabe);

        db.Add(Neu(new Verlustmeldung
        {
            Kategorie = Fundkategorie.Kleidung, Beschreibung = "Trainingsjacke schwarz, Größe 140", VermutlicherOrt = "Umkleide Gäste", VerlorenAm = Am(-3, 16, 0),
            Name = "Sandra Wiese (Gast, SV Auental)", Kontakt = "wiese@verein.example.org",
        }, V(db, "Verlust gemeldet", Am(-2, 8, 0), null, kanal: Kanal.Oeffentlich)));
        db.Add(Neu(new Verlustmeldung
        {
            Kategorie = Fundkategorie.Brille, Beschreibung = "Kinder-Sportbrille mit rotem Gummiband", VermutlicherOrt = "Halle, Training E-Jugend",
            VerlorenAm = Am(-1, 16, 30),
        }, V(db, "Verlust gemeldet", Am(-1, 19, 0), mitglied, kanal: Kanal.App)));
    }

    private static DateTimeOffset Zeitpunkt(DateOnly d) => new(d.ToDateTime(new TimeOnly(18, 0)), TimeSpan.Zero);

    /// <summary>Vorgang der Demodaten mit erfundenem Zeitpunkt.</summary>
    /// <summary>Nachricht an die E-Jugend (UC-403): Anna hat sie gelesen, Kerstin noch nicht; für Lukas und Mia sind keine Eltern erfasst.</summary>
    private static void Versammlungen(Datenbank db, DateOnly tag, Guid verein, Guid vorstand, Guid jonas, Guid ute, Guid bernd)
    {
        var regeln = V(db, "Regel aus der Satzung geändert", Zeitpunkt(tag.AddDays(-60)), ute);
        db.AddRange(
            Zeitachse.Erfassen(new Satzungsregel { EinheitId = verein, Art = Satzungsregelart.Ladungsfrist, Wert = 14, Fundstelle = "§ 9 Abs. 2" }, new(2025, 1, 1), null, regeln),
            Zeitachse.Erfassen(new Satzungsregel { EinheitId = verein, Art = Satzungsregelart.Antragsfrist, Wert = 7, Fundstelle = "§ 9 Abs. 3" }, new(2025, 1, 1), null, regeln),
            Zeitachse.Erfassen(new Satzungsregel { EinheitId = verein, Art = Satzungsregelart.AmtszeitVorstand, Wert = 2, Fundstelle = "§ 8 Abs. 3" }, new(2025, 1, 1), null, regeln),
            Zeitachse.Erfassen(new Satzungsregel { EinheitId = verein, Art = Satzungsregelart.AmtszeitKassenpruefung, Wert = 2, Fundstelle = "§ 11" }, new(2025, 1, 1), null, regeln));

        Ordnungen(db, tag, verein, ute);

        // Vorstandssitzung heute Abend, eingeladen vor acht Tagen; die Hauptversammlung ist noch in Vorbereitung
        var anlage = V(db, "Versammlung angelegt", Zeitpunkt(tag.AddDays(-16)), jonas);
        Guid Anlegen(Guid einheit, string name, string ort, DateOnly datum, params (Punktart, string, string?)[] punkte)
        {
            var r = Neu(new Veranstaltung { EinheitId = einheit, Name = name, Ort = ort, ErsterTag = datum, Beginn = new(19, 30) }, anlage);
            var v = Neu(new Versammlung { VeranstaltungId = r.Id, Beginn = new(19, 30) }, anlage);
            db.AddRange(r, v);
            db.AddRange(punkte.Select((p, i) => Neu(new Tagesordnungspunkt { VersammlungId = v.Id, Reihenfolge = i + 1, Art = p.Item1, Titel = p.Item2, Text = p.Item3 }, anlage)));
            if (einheit == verein)
            {
                db.Add(Neu(new Programmpunkt { VeranstaltungId = r.Id, Art = Programmart.Ehrungen, Beginn = new(21, 0), Titel = "Ehrungen und gemeinsamer Imbiss" }, anlage));
            }

            return v.Id;
        }

        var sitzung = Anlegen(vorstand, "Vorstandssitzung", "Vereinsheim", tag, (Punktart.Formalie, "Begrüßung und Beschlussfähigkeit", null),
            (Punktart.Bericht, "Bericht aus den Abteilungen", null), (Punktart.Antrag, "Neue Ballmaschine für Tischtennis", "Angebot über 1.450 Euro, Zuschuss ist beantragt."), (Punktart.Wahl, "Wahl der Jugendleitung bis zur Hauptversammlung", null), (Punktart.Verschiedenes, "Verschiedenes", null));
        Anlegen(verein, "Jahreshauptversammlung", "Vereinsheim, großer Saal", tag.AddDays(35), (Punktart.Formalie, "Begrüßung, Feststellung der ordnungsgemäßen Einladung und der Beschlussfähigkeit", null),
            (Punktart.Bericht, "Bericht des Vorstands", null), (Punktart.Bericht, "Kassenbericht", null), (Punktart.Bericht, "Bericht der Kassenprüfung", null), (Punktart.Entlastung, "Entlastung des Vorstands", null),
            (Punktart.Wahl, "Wahl der Kassenprüfung", null), (Punktart.Satzungsaenderung, "Änderung der Satzung, § 12 Jugendvertretung", "Die Jugend bekommt einen Sitz im Vorstand. Den neuen Wortlaut finden Sie in den Unterlagen."),
            (Punktart.Verschiedenes, "Verschiedenes", null));
        var einladung = new Versammlungseinladung { VersammlungId = sitzung };
        einladung.Durch(V(db, "Einladung zur Versammlung", Zeitpunkt(tag.AddDays(-8)), jonas));
        db.Add(einladung);
        db.AddRange(new[] { ute, bernd }.Select(p => new Einladungsempfaenger { VersammlungseinladungId = einladung.Id, PersonId = p, FuerPersonId = p, Weg = Einladungsweg.Mail }));
    }

    /// <summary>Sommerfest in fünf Wochen: Anna leitet mit, ein Teil der Checkliste ist erledigt, eine Aufgabe überfällig, zwei liegen in Körben.</summary>
    private static void Sommerfest(Datenbank db, DateOnly tag, Guid verein, Guid jonas, Guid ute, Guid anna, Guid lena, Guid bernd, Guid petra, Guid nina, Guid kerstin)
    {
        var anlage = V(db, "Veranstaltung angelegt", Zeitpunkt(tag.AddDays(-50)), jonas);
        // Derselbe Wochentag im vorigen Kalenderjahr, an welchem Tag die Demodaten auch beginnen
        var damals = tag.AddDays(36 - 364);
        while (damals.Year >= tag.Year)
        {
            damals = damals.AddDays(-364);
        }

        var vorjahr = V(db, "Veranstaltung angelegt", Zeitpunkt(damals.AddDays(-60)), jonas);
        var letztes = Neu(new Veranstaltung { EinheitId = verein, Name = $"Sommerfest {damals.Year}", Ort = "Vereinsheim", ErsterTag = damals, Beginn = new(14, 0) }, vorjahr);
        var einsatz = Neu(new Schicht { VeranstaltungId = letztes.Id, Titel = "Aufbau und Grill", Beginn = new(12, 0), Ende = new(18, 0), Bedarf = 5 }, vorjahr);
        db.AddRange(letztes, einsatz);
        // Nicht Jonas, Anna, Lena oder Ute: Ihre Stundenkonten des Vorjahres stehen bei den Pflichtstunden, diese Stunden kämen dort dazu
        db.AddRange(new[] { kerstin, bernd, petra, nina }.Select(p => Neu(new Schichtzusage { SchichtId = einsatz.Id, PersonId = p, GeleisteteMinuten = p == nina ? 180 : 360 }, vorjahr)));
        var fest = Neu(new Veranstaltung { EinheitId = verein, Name = "Sommerfest", Ort = "Vereinsheim und Kunstrasenplatz", ErsterTag = tag.AddDays(36), Beginn = new(14, 0), VorbildveranstaltungId = letztes.Id }, anlage);
        var spiele = Neu(new Programmpunkt { VeranstaltungId = fest.Id, Art = Programmart.Geselliges, Titel = "Spielenachmittag für alle", Beginn = new(14, 0), Ende = new(17, 0) }, anlage);
        var musik = Neu(new Programmpunkt { VeranstaltungId = fest.Id, Art = Programmart.Konzert, Titel = "Musik am Grill", Beginn = new(18, 0), Ende = new(22, 0), Ort = "Terrasse" }, anlage);
        db.AddRange(fest, spiele, musik, Neu(new Veranstaltungsleitung { VeranstaltungId = fest.Id, PersonId = anna }, anlage));
        var erledigt = V(db, "Aufgabe erledigt", Zeitpunkt(tag.AddDays(-30)), ute);
        var i = 0;
        void Aufgabe(Veranstaltungsebene ebene, string text, int tage, Guid? person = null, Rolle? rolle = null, Programmpunkt? punkt = null, bool fertig = false)
        {
            var a = Neu(new Aufgabe { VeranstaltungId = punkt is null ? fest.Id : null, ProgrammpunktId = punkt?.Id, Ebene = ebene, Reihenfolge = ++i, Text = text, Fristtage = tage, PersonId = person, Rolle = rolle }, anlage);
            if (fertig)
            {
                a.GeaendertVon(erledigt);
                (a.ErledigtDurch, a.ErledigtDurchId) = (erledigt, erledigt.Id);
            }

            db.Add(a);
        }

        Aufgabe(Veranstaltungsebene.Organisation, "Termin mit der Gemeinde abstimmen", -70, ute, fertig: true);
        Aufgabe(Veranstaltungsebene.Organisation, "Ausschank anzeigen (Vorgaben der Gemeinde prüfen)", -38, anna);
        Aufgabe(Veranstaltungsebene.Organisation, "Barrierefreien Zugang und Toilette prüfen", -28, rolle: Rolle.Inklusionsbeauftragte);
        Aufgabe(Veranstaltungsebene.Helfer, "Helferinnen und Helfer ansprechen", -28, anna);
        Aufgabe(Veranstaltungsebene.Catering, "Getränke bestellen", -14, lena);
        Aufgabe(Veranstaltungsebene.Finanzen, "Wechselgeld holen", -2, rolle: Rolle.Kassenwart);
        Aufgabe(Veranstaltungsebene.Programm, "Tontechnik leihen", -21, punkt: musik);

        var plan = new[]
        {
            (S: new Schicht { Titel = "Aufbau", Tagversatz = -1, Beginn = new(17, 0), Ende = new(20, 0), Bedarf = 4 }, Dabei: new[] { jonas, ute }),
            (S: new Schicht { Titel = "Kuchen und Kaffee", Beginn = new(13, 30), Ende = new(17, 0), Bedarf = 3, Qualifikation = Qualifikation.Hygienebelehrung, Bemerkung = "Geht auch im Sitzen." }, Dabei: [anna]),
            (S: new Schicht { Titel = "Grill", Beginn = new(16, 30), Ende = new(20, 0), Bedarf = 2, Mindestalter = 16, Qualifikation = Qualifikation.Hygienebelehrung }, Dabei: [lena]),
            (S: new Schicht { Titel = "Getränke", Beginn = new(20, 0), Ende = new(0, 30), Bedarf = 2, Mindestalter = 18, Qualifikation = Qualifikation.Jugendschutz }, Dabei: [jonas]),
        };
        foreach (var (s, dabei) in plan)
        {
            s.VeranstaltungId = fest.Id;
            db.Add(Neu(s, anlage));
            db.AddRange(dabei.Select(p => Neu(new Schichtzusage { SchichtId = s.Id, PersonId = p }, anlage)));
        }

        db.Add(Zeitachse.Erfassen(new Qualifikationsnachweis { PersonId = anna, Qualifikation = Qualifikation.Hygienebelehrung }, tag.AddDays(-100), null, anlage));
    }

    /// <summary>Der SV Auental hat sein Startgeld für den Frühjahrscup noch nicht überwiesen (FA-819).</summary>
    private static void Turnierstartgeld(Datenbank db, DateOnly tag)
    {
        var turnier = db.Set<Turnier>().Local.Single(t => t.StartgeldCent != null);
        var m = db.Set<Turniermannschaft>().Local.Single(x => x.TurnierId == turnier.Id && x.OrganisationId != null);
        var vorgang = db.Set<Vorgang>().Local.Single(v => v.Id == m.AngelegtDurchId);
        var b = Neu(new Bestellung { Zahlweg = Zahlweg.Ueberweisung }, vorgang);
        var f = new Forderung { Nummer = db.Set<Forderung>().Local.Select(x => x.Nummer).DefaultIfEmpty().Max() + 1, BestellungId = b.Id, Faellig = tag.AddDays(9) };
        f.Durch(vorgang);
        db.AddRange(b, f, new Forderungsposition { ForderungId = f.Id, TurniermannschaftId = m.Id, Art = Positionsart.Startgeld, BetragCent = turnier.StartgeldCent!.Value, Text = $"Startgeld {m.Name}" });
    }

    /// <summary>Abendlauf von gestern mit Ergebnissen und der Sonnenwendlauf in sieben Wochen mit offener Anmeldung; alle Teilnehmenden erfunden.</summary>
    private static void Laeufe(Datenbank db, DateOnly tag, Guid verein, Guid jonas)
    {
        const string Bedingungen = "Mit der Anmeldung bestätigen Sie, dass Sie gesund und ausreichend vorbereitet sind. Sie starten auf eigene Verantwortung.\n\n"
                                   + "Wer bis eine Woche vor dem Lauf absagt, bekommt das Startgeld zurück. Fällt der Lauf wegen Unwetter aus, spenden wir es der Jugendabteilung.";
        var anlage = V(db, "Lauf angelegt", Zeitpunkt(tag.AddDays(-45)), jonas);
        Laufwettbewerb[] Lauf(string name, DateOnly am, string ort, params Laufwettbewerb[] wettbewerbe)
        {
            var v = Neu(new Veranstaltung { EinheitId = verein, Name = name, Ort = ort, ErsterTag = am, Beginn = new(17, 0),
                Barrierefreiheit = "Parkplätze und rollstuhlgerechtes WC direkt am Start. Ruheraum im Vereinsheim. Assistenzhunde sind willkommen." }, anlage);
            var l = Neu(new Lauf
            {
                VeranstaltungId = v.Id, Bezeichnung = name, MeldungAb = Zeitpunkt(tag.AddDays(-44)), Meldeschluss = Zeitpunkt(am.AddDays(-2)), Text = Bedingungen,
                Spendenzweck = "Schwimmkurse für Kinder", Urkundenunterschrift = "Jonas Brinkmann, Geschäftsführung",
            }, anlage);
            db.AddRange(v, l);
            foreach (var w in wettbewerbe)
            {
                w.LaufId = l.Id;
                db.Add(Neu(w, anlage));
            }

            return wettbewerbe;
        }

        var jahr = tag.AddDays(-1).Year;
        var gestern = Lauf("Auentaler Abendlauf", tag.AddDays(-1), "Sportplatz Auental",
            new() { Name = "5 km", Beginn = new(18, 0), NummerVon = 101, NummerBis = 399, Strecke = "Asphalt, flach, zwei Runden, für Rollstuhl und Handbike geeignet" },
            new() { Name = "10 km", Beginn = new(19, 0), NummerVon = 401, NummerBis = 699, Strecke = "Asphalt und fester Waldweg" },
            new() { Name = "Kinderlauf 800 m", Beginn = new(17, 0), NummerVon = 1, NummerBis = 99, JahrgangAb = jahr - 11, Zeitwertung = false, RanglisteOeffentlich = false, Strecke = "Rasen, eine Runde" });
        var kommend = Lauf("Sonnenwendlauf", tag.AddDays(49), "Vereinsheim",
            new() { Name = "10 km", Beginn = new(18, 0), NummerVon = 401, NummerBis = 799, Hoechstzahl = 300 },
            new() { Name = "Walking 5 km", Beginn = new(17, 30), NummerVon = 101, NummerBis = 399, Zeitwertung = false },
            new() { Name = "Bambini 400 m", Beginn = new(17, 0), NummerVon = 1, NummerBis = 99, JahrgangAb = tag.AddDays(49).Year - 8, Zeitwertung = false, RanglisteOeffentlich = false });
        foreach (var (w, bis, alter, cent) in new (Laufwettbewerb, DateOnly?, int?, int)[] { (kommend[0], null, null, 1400), (kommend[0], tag.AddDays(20), null, 1100), (kommend[0], null, 17, 700), (kommend[1], null, null, 800) })
        {
            db.Add(Neu(new Startpreis { LaufwettbewerbId = w.Id, Bis = bis, BisAlter = alter, BetragCent = cent }, anlage));
        }

        db.AddRange(
            Neu(new Startpreis { LaufwettbewerbId = kommend[1].Id, Kontingent = 50, BetragCent = 600 }, anlage),
            Neu(new Laufrabatt { LaufId = kommend[0].LaufId, Code = "SCHULE26", Zweck = "Schulen aus dem Ort", Prozent = 50, Hoechstens = 100 }, anlage),
            Neu(new Zugangslink { Art = Zugangslinkart.Startunterlagen, LaufId = kommend[0].LaufId, CodeHash = Zugangslink.Hash(DemoStartunterlagencode) }, anlage));

        string[] frauen = ["Amelie", "Birte", "Clara", "Dunja", "Elif", "Frieda", "Greta", "Hanna", "Ida", "Jule"], maenner = ["Anton", "Bela", "Cem", "David", "Emil", "Fiete", "Gero", "Henri", "Ilja", "Jannis"];
        string[] namen = ["Ahlers", "Bremer", "Claasen", "Dirks", "Evers", "Fehrmann", "Gosling", "Harms", "Ihben", "Janssen", "Kolthoff", "Lampe", "Möhring"];
        var eingang = V(db, "Zum Lauf angemeldet", Zeitpunkt(tag.AddDays(-20)), null, kanal: Kanal.Oeffentlich);
        var ergebnis = V(db, "Laufergebnisse eingetragen", Zeitpunkt(tag.AddDays(-1)), jonas);
        for (var i = 0; i < 84; i++)
        {
            var w = gestern[i < 46 ? 0 : i < 70 ? 1 : 2];
            var nummer = w.NummerVon + (i < 46 ? i : i < 70 ? i - 46 : i - 70);
            var frau = i % 2 == 0;
            var kind = w == gestern[2];
            var (vorname, nachname) = ((frau ? frauen : maenner)[i * 7 % 10], namen[i * 5 % 13]);
            var m = Neu(new Bestellung { Name = $"{vorname} {nachname}", Mail = $"lauf{i}@verein.example.org" }, eingang);
            var s = Neu(new Laufstart
            {
                BestellungId = m.Id, LaufwettbewerbId = w.Id, Vorname = vorname, Nachname = nachname, Geburtsjahr = kind ? jahr - 6 - i % 5 : jahr - 14 - i * 11 % 55, Startnummer = nummer,
                Wertung = i == 9 ? Laufwertung.Offen : frau ? Laufwertung.Frauen : Laufwertung.Maenner, Startart = i is 3 or 8 ? Startart.Rollstuhl : Startart.ZuFuss,
                Verein = i % 3 == 0 ? "LG Auental" : i % 3 == 1 ? "FC Wiesenau Lauftreff" : null, Zustimmung = Einwilligende.Selbst,
            }, eingang);
            s.Zustimmung = Laufregeln.KannMinderjaehrigSein(s.Geburtsjahr, jahr) ? Einwilligende.Vertretung : Einwilligende.Selbst;
            db.AddRange(m, s);
            if (i % 4 != 1)
            {
                var f = new Namensfreigabe { LaufstartId = s.Id, Einwilligung = s.Zustimmung, Fassung = Namensregeln.Fassung };
                f.Durch(eingang);
                db.Add(f);
            }

            if (i == 5)   // Guide für einen Läufer mit Sehbehinderung
            {
                db.Add(Neu(new Laufstart { BestellungId = m.Id, LaufwettbewerbId = w.Id, Vorname = "Keno", Nachname = "Lampe", Geburtsjahr = jahr - 41, Wertung = Laufwertung.Offen, BegleiteterStartId = s.Id }, eingang));
            }

            if (i % 23 != 22)
            {
                var aus = i is 12 or 51;
                var e = new Laufergebnis { LaufstartId = s.Id, Stand = aus ? Zielstand.Aufgegeben : Zielstand.ImZiel, ZeitMs = aus || kind ? null : (w == gestern[0] ? 1_120_000 : 2_380_000) + (i * i * 7 + i * 5) % 47 * 24_300 };
                e.Durch(ergebnis);
                db.Add(e);
            }
        }

        (gestern[0].ErgebnisseFreigegebenDurchId, gestern[0].GeaendertDurchId) = (ergebnis.Id, ergebnis.Id);
        (gestern[2].ErgebnisseFreigegebenDurchId, gestern[2].GeaendertDurchId) = (ergebnis.Id, ergebnis.Id);
    }

    /// <summary>Belegungsplan am Bildschirm: <c>/belegung/HEIM-DEMO</c> (nur Demodaten, öffentlich bekannt).</summary>
    public const string DemoBelegungscode = "HEIM-DEMO";

    /// <summary>Einlass-Link des Konzerts (nur Demodaten, öffentlich bekannt).</summary>
    public const string DemoEinlasscode = "KONZERT-DEMO";

    /// <summary>Ausgabe der Startunterlagen beim Sonnenwendlauf (nur Demodaten, öffentlich bekannt).</summary>
    public const string DemoStartunterlagencode = "START-DEMO";

    public const string DemoVorverkaufscode = "LADEN-DEMO";

    /// <summary>Konzert des befreundeten Musikvereins in zwölf Tagen: Saalplan mit Rollstuhlplätzen, offener Verkauf, einige Karten verkauft oder reserviert.</summary>
    private static void Konzert(Datenbank db, DateOnly tag, Guid verein, Guid jonas, Guid anna)
    {
        var anlage = V(db, "Kartenverkauf angelegt", Zeitpunkt(tag.AddDays(-25)), jonas);
        var plan = Neu(new Saalplan { Name = "Bürgersaal Auental" }, anlage);
        var parkett = Neu(new Platzgruppe { SaalplanId = plan.Id, Name = "Parkett", Reihenfolge = 0 }, anlage);
        var empore = Neu(new Platzgruppe { SaalplanId = plan.Id, Name = "Empore", Reihenfolge = 1 }, anlage);
        db.AddRange(plan, parkett, empore);
        var plaetze = new List<Platz>();
        for (var r = 0; r < 11; r++)
        {
            var oben = r >= 8;
            for (var n = 1; n <= 14; n++)
            {
                plaetze.Add(Neu(new Platz
                {
                    SaalplanId = plan.Id, PlatzgruppeId = oben ? empore.Id : parkett.Id, Reihe = $"{(char)('A' + r)}", Nummer = n, X = n - 1 + (n > 7 ? 1 : 0), Y = r,
                    Art = r > 0 ? Platzart.Sitzplatz : n is 1 or 14 ? Platzart.Rollstuhl : n is 2 or 13 ? Platzart.Begleitung : Platzart.Sitzplatz, AmAusgang = r == 7 && (n is 1 or 14),
                }, anlage));
            }
        }

        db.AddRange(plaetze);
        var v = Neu(new Veranstaltung { EinheitId = verein, Name = "Frühjahrskonzert im Bürgersaal", Ort = "Bürgersaal Auental", ErsterTag = tag.AddDays(12), Beginn = new(18, 30),
            Barrierefreiheit = "Stufenloser Eingang an der Parkseite, rollstuhlgerechtes WC im Erdgeschoss. Die Empore ist nur über eine Treppe erreichbar." }, anlage);
        var k = Neu(new Kartenverkauf
        {
            VeranstaltungId = v.Id, Bezeichnung = "Frühjahrskonzert mit dem Musikverein Auental", Beginn = new(19, 30), Einlass = new(18, 45), SaalplanId = plan.Id, VerkaufAb = Zeitpunkt(tag.AddDays(-20)),
            VerkaufBis = Zeitpunkt(tag.AddDays(12)), Reservierung = true, AbholungMinuten = Kartenregeln.AbholungVorgabe, BarkasseId = db.Set<Barkasse>().Local.Single(k => k.EinheitId == null).Id,
            BuchungskategorieId = db.Set<Buchungskategorie>().Local.Single(x => x.Name == "Eintritte").Id,
            Text = "Filmmusik und Märsche, rund zwei Stunden mit Pause. In der Pause verkauft die Jugend Brezeln und Getränke.",
        }, anlage);
        Kartenpreis Preis(Platzgruppe? g, Kartenart art, string name, int cent) => Neu(new Kartenpreis { KartenverkaufId = k.Id, PlatzgruppeId = g?.Id, Art = art, Name = name, BetragCent = cent }, anlage);
        var (unten, jugend, hoch) = (Preis(parkett, Kartenart.Normal, "Erwachsene", 1200), Preis(parkett, Kartenart.Ermaessigt, "Ermäßigt", 600), Preis(empore, Kartenart.Normal, "Erwachsene", 900));
        db.AddRange(v, k, Neu(new Veranstaltungsleitung { VeranstaltungId = v.Id, PersonId = anna }, anlage), unten, jugend, hoch, Preis(empore, Kartenart.Ermaessigt, "Ermäßigt", 450),
            Preis(null, Kartenart.Begleitung, "Begleitperson", 0), Preis(null, Kartenart.Freikarte, "Freikarte", 0),
            Neu(new Zugangslink { Art = Zugangslinkart.Einlass, KartenverkaufId = k.Id, CodeHash = Zugangslink.Hash(DemoEinlasscode) }, anlage));

        // Vorverkaufsstelle: der Laden hat zwei Karten verkauft und noch nicht abgerechnet (FA-2513)
        var laden = Neu(new Organisation { Name = "Buchhandlung Lesezeichen" }, anlage);
        var stelle = Neu(new Vorverkaufsstelle { KartenverkaufId = k.Id, OrganisationId = laden.Id, Kontingent = 40 }, anlage);
        var link = Neu(new Zugangslink { Art = Zugangslinkart.Vorverkauf, VorverkaufsstelleId = stelle.Id, CodeHash = Zugangslink.Hash(DemoVorverkaufscode) }, anlage);
        var verkauft = Vorgang.Neu("Karten im Vorverkauf verkauft", Zeitpunkt(tag.AddDays(-1)), Kanal.Zugangslink, zugangslink: link.Id);
        var sammlung = Neu(new Bestellung { Name = laden.Name, Zahlweg = Zahlweg.Ueberweisung, VorverkaufsstelleId = stelle.Id }, verkauft);
        db.AddRange(laden, stelle, link, verkauft, sammlung);
        db.AddRange(plaetze.Where(p => p is { Reihe: "G", Nummer: 5 or 6 }).Select(p =>
            Neu(new Karte { BestellungId = sammlung.Id, KartenverkaufId = k.Id, KartenpreisId = unten.Id, PlatzId = p.Id, Code = Kartenregeln.NeuerCode(), AusgestelltDurch = verkauft, AusgestelltDurchId = verkauft.Id }, verkauft)));

        var kaeufe = new (string Name, string Reihe, int Ab, int Anzahl, bool Bezahlt)[]
        {
            ("Familie Harms", "B", 4, 4, true), ("Dörte Claasen", "C", 6, 2, true), ("Gero Ihben", "C", 9, 2, false), ("Hanna Lampe", "D", 1, 3, true),
            ("Enno Bremer", "E", 8, 5, false), ("Frieda Möhring", "I", 6, 2, true), ("Ilja Gosling", "F", 3, 2, true), ("Jule Evers", "J", 7, 4, true),
        };
        // Im Vereinsheim gekauft und mit Karte bezahlt: Die Auszahlung des Kartengeräts kommt erst mit dem nächsten Kontoauszug (FA-322)
        string[] tresen = ["Dörte Claasen", "Hanna Lampe", "Ilja Gosling"];
        var nummer = 0;
        foreach (var x in kaeufe)
        {
            var vorgang = V(db, "Karten bestellt", Zeitpunkt(tag.AddDays(-12 + nummer)), null, kanal: Kanal.Oeffentlich);
            var b = Neu(new Bestellung { Name = x.Name, Mail = $"konzert{++nummer}@verein.example.org", Zahlweg = x.Bezahlt && !tresen.Contains(x.Name) ? Zahlweg.Ueberweisung : Zahlweg.VorOrt }, vorgang);
            var f = new Forderung { Nummer = nummer, BestellungId = b.Id, Faellig = v.ErsterTag };
            f.Durch(vorgang);
            db.AddRange(b, f);
            var summe = 0;
            foreach (var p in plaetze.Where(p => p.Reihe == x.Reihe && p.Nummer >= x.Ab && p.Nummer < x.Ab + x.Anzahl))
            {
                var preis = p.PlatzgruppeId == empore.Id ? hoch : p.Nummer == x.Ab + 2 ? jugend : unten;
                var karte = Neu(new Karte { BestellungId = b.Id, KartenverkaufId = k.Id, KartenpreisId = preis.Id, PlatzId = p.Id }, vorgang);
                if (x.Bezahlt)
                {
                    (karte.Code, karte.AusgestelltDurch, karte.AusgestelltDurchId) = (Kartenregeln.NeuerCode(), vorgang, vorgang.Id);
                }

                summe += preis.BetragCent;
                db.AddRange(karte, new Forderungsposition { ForderungId = f.Id, KarteId = karte.Id, Art = Positionsart.Eintritt, BetragCent = preis.BetragCent, Text = "Eintrittskarte" });
            }

            if (x.Bezahlt)
            {
                var z = new Domain.Finanzen.Zahlung { ForderungId = f.Id, Art = tresen.Contains(x.Name) ? Zahlungsart.Karte : Zahlungsart.Ueberweisung, BetragCent = summe, Buchungstag = DateOnly.FromDateTime(Vereinszeit.Lokal(vorgang.Zeitpunkt)) };
                z.Durch(vorgang);
                db.Add(z);
            }
        }
    }

    /// <summary>Foto aus den eingebetteten, selbst gezeichneten Bildern.</summary>
    private static Guid Foto(Datenbank db, Vorgang vorgang, string datei, string alternativ)
    {
        using var quelle = typeof(Demodaten).Assembly.GetManifestResourceStream($"VereinPerfekt.Bilder.{datei}.png")!;
        using var inhalt = new MemoryStream();
        quelle.CopyTo(inhalt);
        var foto = Neu(new Bild { Alternativtext = alternativ, Format = Dateiformat.Png, Inhalt = inhalt.ToArray() }, vorgang);
        db.Add(foto);
        return foto.Id;
    }

    /// <summary>Zwei erfundene Sponsoren mit Vertrag, eine Anfrage, eine Spendenaktion und ein bewilligter Förderantrag.</summary>
    private static void Sponsoren(Datenbank db, DateOnly tag, Guid ute, Guid bernd, Guid inklusionsteam)
    {
        var v = V(db, "Sponsoring eingerichtet", Zeitpunkt(tag.AddDays(-400)), ute);
        var werbung = db.Set<Buchungskategorie>().Local.Single(k => k.Name == "Werbung und Sponsoring").Id;
        var spenden = db.Set<Buchungskategorie>().Local.Single(k => k.Name == "Spenden").Id;
        Guid Paket(string name, string text, int euro, int? kontingent, params (Leistungsart Art, string Text)[] leistungen)
        {
            var p = new Sponsoringpaket();
            db.AddRange(p, Zeitachse.Erfassen(new Paketangaben { SponsoringpaketId = p.Id, Bezeichnung = name, Text = text, JahrespreisCent = euro * 100, Kontingent = kontingent, BuchungskategorieId = werbung }, tag.AddDays(-400), null, v));
            foreach (var (art, was) in leistungen)
            {
                db.Add(Neu(new Paketleistung { SponsoringpaketId = p.Id, Art = art, Text = was }, v));
            }

            return p.Id;
        }

        Organisation Firma(string name, string strasse, string? logo, string? alternativ, (string Vor, string Nach, string Bereich, string Telefon) partner)
        {
            var o = Neu(new Organisation { Name = name, Strasse = strasse, Postleitzahl = "48268", Ort = "Greven", BetreuendePersonId = ute }, v);
            if (logo is not null)
            {
                db.Add(Neu(new Vereinszeichen { OrganisationId = o.Id, BildId = Foto(db, v, logo, alternativ!) }, v));
            }

            var person = new Person();
            db.AddRange(o, person, Zeitachse.Erfassen(new Personenname { PersonId = person.Id, Vorname = partner.Vor, Nachname = partner.Nach }, tag.AddDays(-400), null, v),
                Zeitachse.Erfassen(new Kontaktweg { PersonId = person.Id, Art = Kontaktart.TelefonFest, Wert = partner.Telefon }, tag.AddDays(-400), null, v),
                Neu(new Ansprechpartner { OrganisationId = o.Id, PersonId = person.Id, Aufgabenbereich = partner.Bereich }, v));
            return o;
        }

        void Kontakt(Organisation o, int vorTagen, Kontaktanlass anlass, string text)
        {
            var k = new Sponsorkontakt { OrganisationId = o.Id, Tag = tag.AddDays(-vorTagen), Anlass = anlass, Text = text };
            k.Durch(V(db, "Kontakt mit Sponsor notiert", Zeitpunkt(tag.AddDays(-vorTagen)), ute));
            db.Add(k);
        }

        List<Gegenleistung> Vertrag(Organisation o, Guid paket, DateOnly ab, int euro, Zahlungsrhythmus rhythmus)
        {
            var vertrag = new Sponsoringvertrag { OrganisationId = o.Id, SponsoringpaketId = paket };
            db.AddRange(vertrag, Zeitachse.Erfassen(new Vertragsangaben { SponsoringvertragId = vertrag.Id, JahresbetragCent = euro * 100, Rhythmus = rhythmus }, ab, ab.AddMonths(12), v));
            var leistungen = db.Set<Paketleistung>().Local.Where(l => l.SponsoringpaketId == paket).Select(l => Neu(new Gegenleistung { SponsoringvertragId = vertrag.Id, Art = l.Art, Text = l.Text }, v)).ToList();
            db.AddRange(leistungen);
            return leistungen;
        }

        var partner = Paket("Turnierpartner", "Ihr Logo auf den Bildschirmen aller Heimturniere, dazu eine Bande am Platz.", 600, null,
            (Leistungsart.Monitor, "Logo auf dem Monitor bei allen Heimturnieren"), (Leistungsart.Bande, "Bande am Hauptplatz, 3 m"), (Leistungsart.Freikarten, "4 Freikarten für das Sommerfest"),
            (Leistungsart.Urkunde, "Logo auf den Urkunden unserer Läufe"), (Leistungsart.Website, "Logo auf unserer Website"), (Leistungsart.Programmheft, "Logo in den Programmheften"));
        var bande = Paket("Bande", "Eine Bande am Hauptplatz für ein Jahr.", 250, 12, (Leistungsart.Bande, "Bande am Hauptplatz, 3 m"), (Leistungsart.Monitor, "Logo auf dem Monitor beim Hallencup"));
        Paket("Trikotsponsor", "Ihr Name auf den Trikots einer Jugendmannschaft.", 900, 2, (Leistungsart.Trikot, "Schriftzug auf 14 Trikots"), (Leistungsart.Website, "Nennung auf der Website"));
        var baeckerei = Firma("Bäckerei Ährengold", "Backgasse 3", "logo-baeckerei", "Logo: Ähre, daneben Bäckerei Ährengold", ("Frida", "Korn", "Inhaberin", "02571 000101"));
        var elektro = Firma("Elektro Funkenflug", "Stromweg 8", "logo-elektro", "Logo: gelber Blitz, daneben Elektro Funkenflug", ("Volker", "Watt", "Geschäftsführung", "02571 000102"));
        var autohaus = Firma("Autohaus Beispiel", "Ringstraße 40", null, null, ("Carla", "Lenker", "Marketing", "02571 000103"));
        var erbracht = Vertrag(baeckerei, partner, tag.AddDays(40).AddMonths(-12), 600, Zahlungsrhythmus.Halbjaehrlich)[1];
        Vertrag(elektro, bande, tag.AddMonths(-4), 250, Zahlungsrhythmus.Jaehrlich);
        var nachweis = new Leistungsnachweis { GegenleistungId = erbracht.Id, Tag = tag.AddDays(-200), Text = "Bande hängt links neben der Anzeigetafel." };
        nachweis.Durch(V(db, "Gegenleistung nachgewiesen", Zeitpunkt(tag.AddDays(-200)), ute));
        db.Add(nachweis);
        Kontakt(baeckerei, 30, Kontaktanlass.Gespraech, "Frau Korn war mit dem letzten Turnier sehr zufrieden und möchte über die Verlängerung sprechen.");
        Kontakt(autohaus, 12, Kontaktanlass.Telefonat, "Interesse an den Trikots der E-Jugend. Möchte ein schriftliches Angebot.");
        db.Add(Neu(new Aufgabe { Text = "Angebot für Trikotsponsor schicken", FesteFrist = tag.AddDays(5), PersonId = ute, OrganisationId = autohaus.Id }, V(db, "Aufgabe angelegt", Zeitpunkt(tag.AddDays(-12)), ute)));

        // Spendenaktion: drei gebuchte Spenden, eine davon mit Namen
        db.Add(Neu(new Spendenkampagne
        {
            Bezeichnung = "Zwei neue Tischtennisplatten", Kennwort = "platten", ZielCent = 180000, Ab = tag.AddDays(-45), Bis = tag.AddDays(60),
            Text = "Unsere Platten sind 20 Jahre alt und wackeln. Mit zwei neuen, unterfahrbaren Platten können auch Menschen im Rollstuhl mitspielen.",
        }, V(db, "Spendenaktion begonnen", Zeitpunkt(tag.AddDays(-45)), ute)));
        var kasse = db.Set<Barkasse>().Local.Single(k => k.EinheitId == null).Id;
        var letztes = db.Set<Veranstaltung>().Local.Single(x => x.Id == db.Set<Veranstaltung>().Local.Single(f => f.Name == "Sommerfest").VorbildveranstaltungId);
        foreach (var (kategorie, cent, text, i) in new[] { ("Speisen und Getränke", 118650, "Einnahmen am Grill und Kuchenstand", 1), ("Wareneinkauf", -48720, "Grillgut und Getränke", 2) })
        {
            var buchung = new Buchung { Nummer = i, Tag = letztes.ErsterTag, BetragCent = cent, Text = text, BuchungskategorieId = db.Set<Buchungskategorie>().Local.Single(k => k.Name == kategorie).Id, VeranstaltungId = letztes.Id, BarkasseId = kasse };
            buchung.Durch(V(db, "Bar gebucht", Zeitpunkt(letztes.ErsterTag), bernd));
            db.Add(buchung);
        }

        foreach (var (euro, vorTagen, wer, i) in new[] { (500, 40, elektro.Id, 3), (250, 25, baeckerei.Id, 4), (120, 8, (Guid?)null, 5) })
        {
            var buchung = new Buchung { Nummer = i, Tag = tag.AddDays(-vorTagen), BetragCent = euro * 100, Text = "Spende Platten", BuchungskategorieId = spenden, BarkasseId = kasse };
            var vorgang = V(db, "Bar gebucht", Zeitpunkt(tag.AddDays(-vorTagen)), bernd);
            buchung.Durch(vorgang);
            db.Add(buchung);
            if (wer is { } o)
            {
                db.Add(Neu(new Spende { BuchungId = buchung.Id, OrganisationId = o, NennungErlaubt = i == 3 }, vorgang));
            }
        }

        // Sachspende mit Nachweis, noch ohne Dank und Bestätigung
        var gespendet = V(db, "Sachspende erfasst", Zeitpunkt(tag.AddDays(-6)), bernd);
        var sache = Neu(new Sachspende
        {
            Tag = tag.AddDays(-7), OrganisationId = elektro.Id, Bezeichnung = "Lautsprecher mit Funkmikrofon", Zustand = "2 Jahre alt, sehr gut erhalten, neu 480 €", WertCent = 26000,
            Wertermittlung = "Rechnung und Preise gebrauchter Geräte", Herkunft = Sachherkunft.Betriebsvermoegen, Zweck = "Training in der Halle",
        }, gespendet);
        var rechnung = new Buchungsbeleg { SachspendeId = sache.Id, Dateiname = "rechnung.png", Format = Dateiformat.Png, Inhalt = Musterbeleg };
        rechnung.Durch(gespendet);
        db.AddRange(sache, rechnung);

        var abteilungskasse = db.Set<Barkasse>().Local.Single(k => k.EinheitId != null);
        var fuehrung = db.Set<Funktion>().Local.Single(f => f.Rolle == Rolle.Kassenfuehrung).PersonId;
        foreach (var (kategorie, cent, text, vorTagen, i) in new[] { ("Speisen und Getränke", 8450, "Kuchenverkauf beim Spieletag", 21, 6), ("Wareneinkauf", -1890, "Kaffee und Becher", 20, 7) })
        {
            var buchung = new Buchung { Nummer = i, Tag = tag.AddDays(-vorTagen), BetragCent = cent, Text = text, BuchungskategorieId = db.Set<Buchungskategorie>().Local.Single(k => k.Name == kategorie).Id, EinheitId = abteilungskasse.EinheitId, BarkasseId = abteilungskasse.Id };
            buchung.Durch(V(db, "Bar gebucht", Zeitpunkt(tag.AddDays(-vorTagen)), fuehrung));
            db.Add(buchung);
        }

        var stadt = Neu(new Organisation { Name = "Stadt Auental", Ort = "Auental" }, v);
        var antrag = Neu(new Foerderantrag
        {
            OrganisationId = stadt.Id, Bezeichnung = "Rampe am Vereinsheim", EinheitId = inklusionsteam, Text = "Programm „Sport ohne Stufen“. Auflage: mindestens 20 % Eigenanteil, Belege fünf Jahre aufbewahren.",
        }, V(db, "Förderung beantragt", Zeitpunkt(tag.AddDays(-90)), ute));
        db.AddRange(stadt, antrag);
        foreach (var (art, vorTagen, euro) in new[] { (Foerderschrittart.Beantragt, 90, 6000), (Foerderschrittart.Bewilligt, 20, 5000) })
        {
            var schritt = new Foerderschritt { FoerderantragId = antrag.Id, Art = art, Tag = tag.AddDays(-vorTagen), BetragCent = euro * 100 };
            schritt.Durch(V(db, "Förderung " + (art == Foerderschrittart.Beantragt ? "beantragt" : "bewilligt"), Zeitpunkt(tag.AddDays(-vorTagen)), ute));
            db.Add(schritt);
        }

        db.Add(Neu(new Aufgabe { Text = "Verwendungsnachweis einreichen", FesteFrist = tag.AddDays(120), PersonId = ute, FoerderantragId = antrag.Id }, V(db, "Aufgabe angelegt", Zeitpunkt(tag.AddDays(-20)), ute)));
    }

    /// <summary>Verbände mit erfundenen Nummern, Ehrungsregeln, eine frühere Ehrung und die Bestandsmeldung zum Jahresanfang.</summary>
    private static void Verbaende(Datenbank db, DateOnly tag, Guid jonas, Guid anna, Guid mats, Guid verein, Guid[] abteilungen, Guid bernd, Guid ute)
    {
        var v = V(db, "Verbände und Ehrungen eingetragen", Zeitpunkt(tag.AddDays(-85)), jonas);
        Organisation Verband(string name)
        {
            var o = Neu(new Organisation { Name = name, Ort = "Auental" }, v);
            db.Add(o);
            return o;
        }

        var sportbund = Verband("Landessportbund Auenland");
        db.Add(Zeitachse.Erfassen(new Verbandszugehoerigkeit { EinheitId = verein, OrganisationId = sportbund.Id, Vereinsnummer = "900123" }, new(1975, 1, 1), null, v));
        foreach (var (einheit, name, code) in abteilungen.Zip(["Fußballverband Auenland", "Tischtennisverband Auenland", "Schachbund Auenland"], ["901", "902", "903"]))
        {
            db.Add(Zeitachse.Erfassen(new Verbandszugehoerigkeit { EinheitId = einheit, OrganisationId = Verband(name).Id, Fachcode = code }, new(1990, 1, 1), null, v));
        }

        Ehrungsregel Regel(string name, int jahre, Rolle? rolle = null, Guid? von = null, bool mitUnterbrechung = false)
        {
            var r = Neu(new Ehrungsregel { Bezeichnung = name, Jahre = jahre, Rolle = rolle, OrganisationId = von, MitUnterbrechung = mitUnterbrechung }, v);
            db.Add(r);
            return r;
        }

        Regel("Silberne Ehrennadel", 25);
        Regel("Goldene Ehrennadel", 40);
        var fuenfzig = Regel("50 Jahre Mitgliedschaft", 50);
        Regel("60 Jahre Mitgliedschaft", 60);
        Regel("Verdienstnadel für Kassenführung", 15, Rolle.Kassenwart, sportbund.Id, true);
        db.Add(Neu(new Ehrung { PersonId = bernd, EhrungsregelId = fuenfzig.Id, Tag = new(2025, 6, 14) }, v));
        db.Add(Neu(new Ehrung { PersonId = ute, Anlass = "Ehrennadel für das Jugendzeltlager", Tag = new(2024, 3, 8) }, v));

        var meldung = new Bestandsmeldung { OrganisationId = sportbund.Id, Stichtag = new(tag.Year, 1, 1) };
        meldung.Durch(V(db, "Bestand gemeldet", Zeitpunkt(tag.AddDays(-70)), jonas));
        db.Add(meldung);
        foreach (var person in new[] { anna, mats })
        {
            var f = new Geburtstagsfreigabe { PersonId = person, Erteilt = true, Fassung = Ehrungsregeln.Geburtstagsfassung };
            f.Durch(V(db, "Geburtstag freigegeben", Zeitpunkt(tag.AddDays(-40)), anna));
            db.Add(f);
        }
    }

    /// <summary>Vergütung: Nina Rolfes hat den Vormonat noch nicht abgerechnet, Lena Kemper wartet auf die Freigabe, der Monat davor ist freigegeben.</summary>
    private static void Verguetung(Datenbank db, DateOnly tag, IFeldschutz? feldschutz, Guid inklusionsteam, Guid tischtennis, Guid ute, Guid petra, Guid nina, Guid lena)
    {
        // Umfragen (UC-407): ein Termin für die Gruppe und eine anonyme Frage an die Abteilung Tischtennis
        var gefragt = V(db, "Umfrage gestartet", Zeitpunkt(tag.AddDays(-2)), nina);
        var saison = Neu(new Umfrage { EinheitId = inklusionsteam, Titel = "Wann feiern wir den Saisonabschluss?", Bemerkung = "Wir grillen am Vereinsheim, Familien sind herzlich eingeladen.", Art = Umfrageart.Termin, Frist = tag.AddDays(5) }, gefragt);
        db.Add(saison);
        foreach (var (reihe, tage, um) in new[] { (1, 20, new TimeOnly(17, 0)), (2, 21, new TimeOnly(15, 0)), (3, 27, new TimeOnly(17, 0)) })
        {
            db.Add(Neu(new Umfragepunkt { UmfrageId = saison.Id, Reihenfolge = reihe, Tag = tag.AddDays(tage), Beginn = um }, gefragt));
        }

        // Formulare (FA-408): Trikots für die Gruppe; die Anmeldung zum Schnuppertag geht auch ohne Zugang
        void Formular(string titel, string bemerkung, int frist, string? code, params (string Frage, Feldart Art, bool Pflicht, string? Auswahl)[] fragen)
        {
            var formular = Neu(new Formular { EinheitId = inklusionsteam, Titel = titel, Bemerkung = bemerkung, Frist = tag.AddDays(frist), Kreis = code is null ? Formularkreis.Mitglieder : Formularkreis.NurLink, Code = code }, gefragt);
            db.Add(formular);
            foreach (var (reihe, x) in fragen.Index())
            {
                db.Add(Neu(new Formularfeld { FormularId = formular.Id, Reihenfolge = reihe + 1, Bezeichnung = x.Frage, Art = x.Art, Pflicht = x.Pflicht, Auswahl = x.Auswahl }, gefragt));
            }
        }

        Formular("Neue Trikots", "Wir bestellen neue Trikots. Bitte bei jedem Kind die Größe angeben.", 8, null,
            ("Größe", Feldart.Auswahl, true, "128\n140\n152\n164\nS\nM\nL"), ("Wunschnummer", Feldart.Zahl, false, null), ("Name auf dem Trikot", Feldart.Text, false, null));
        Formular("Anmeldung zum Schnuppertag", "Beim Schnuppertag können alle mitspielen, mit und ohne Behinderung. Sportsachen genügen.", 12, "schnuppertag",
            ("Name des Kindes", Feldart.Text, true, null), ("Geburtstag", Feldart.Datum, true, null), ("Telefon für Rückfragen", Feldart.Text, true, null), ("Kommt eine Begleitperson mit?", Feldart.JaNein, true, null),
            ("Was sollen wir wissen?", Feldart.Langtext, false, null));

        if (feldschutz is not null)   // der Schlüssel der Urne liegt verschlüsselt (WK-1121)
        {
            var anonym = V(db, "Umfrage gestartet", Zeitpunkt(tag.AddDays(-3)), lena);
            var zeiten = Neu(new Umfrage { EinheitId = tischtennis, Titel = "Wie zufrieden seid ihr mit den Trainingszeiten?", Art = Umfrageart.Auswahl, Anonym = true, Frist = tag.AddDays(4) }, anonym);
            db.Add(zeiten);
            foreach (var (reihe, text) in new[] { (1, "Passt gut"), (2, "Lieber früher"), (3, "Lieber später") })
            {
                db.Add(Neu(new Umfragepunkt { UmfrageId = zeiten.Id, Reihenfolge = reihe, Bezeichnung = text }, anonym));
            }
            new Application.Versammlungen.Wahlurne(db, feldschutz).Aufstellen(anonym, umfrage: zeiten.Id);
        }

        // Bleibt liegen: zeigt die Weitergabe an den Vorstand (UC-1801)
        db.Add(Neu(new Aufgabe { Text = "Schlüsselliste der Trainerinnen und Trainer abgleichen", FesteFrist = tag.AddDays(-9), PersonId = lena }, V(db, "Aufgabe angelegt", Zeitpunkt(tag.AddDays(-30)), petra)));

        var ab = new DateOnly(tag.Year - 1, 1, 1);
        var v = V(db, "Vergütung vereinbart", Zeitpunkt(tag.AddDays(-80)), ute);
        Guid Stufe(string name, Qualifikation? nachweis, int cent)
        {
            var s = Neu(new Verguetungsstufe { Name = name, Qualifikation = nachweis }, v);
            db.AddRange(s, Zeitachse.Erfassen(new Stufensatz { VerguetungsstufeId = s.Id, SatzCent = cent }, ab, null, v));
            return s.Id;
        }

        Stufe("ohne Lizenz", null, 1200);
        var stufeC = Stufe("mit C-Lizenz", Qualifikation.LizenzC, 1800);
        var stufeB = Stufe("mit B-Lizenz", Qualifikation.LizenzB, 2400);
        foreach (var (person, einheit, stufe, nachweis, bis, name, iban) in new[]
                 {
                     (nina, inklusionsteam, stufeB, Qualifikation.LizenzB, tag.AddDays(500), "Nina Rolfes", "DE75512108001245126199"),
                     (lena, tischtennis, stufeC, Qualifikation.LizenzC, tag.AddDays(60), "Lena Kemper", "DE12500105170648489890"),
                 })
        {
            db.AddRange(Zeitachse.Erfassen(new Verguetungsvereinbarung { PersonId = person, EinheitId = einheit, Art = Verguetungsart.Uebungsleiterpauschale, Satzart = Satzart.Stunde, VerguetungsstufeId = stufe }, ab, null, v),
                Zeitachse.Erfassen(new Qualifikationsnachweis { PersonId = person, Qualifikation = nachweis }, tag.AddDays(-700), bis, v),
                Zeitachse.Erfassen(new Auszahlungskonto { PersonId = person, Kontoinhaber = name, Iban = iban }, tag.AddDays(-80), null, V(db, "Auszahlungskonto geändert", Zeitpunkt(tag.AddDays(-80)), person)));
            var erklaerung = new Freibetragserklaerung { PersonId = person, Jahr = tag.Year, Art = Verguetungsart.Uebungsleiterpauschale, AnderweitigCent = person == lena ? 60000 : 0 };
            erklaerung.Durch(V(db, "Nutzung des Freibetrags erklärt", Zeitpunkt(tag.AddDays(-75)), person));
            db.Add(erklaerung);
        }

        var vormonat = new DateOnly(tag.Year, tag.Month, 1).AddMonths(-1);
        var regel = db.Set<Regeltermin>().Local.First(r => r.EinheitId == inklusionsteam).Id;
        for (var d = tag.AddDays(3 - 7); d >= vormonat; d = d.AddDays(-7))
        {
            if (d.Month == vormonat.Month)
            {
                var da = V(db, "Anwesenheit eingetragen", Zeitpunkt(d), nina);
                var g = Neu(new Gruppentermin { RegelterminId = regel, Datum = d }, da);
                db.AddRange(g, Neu(new Anwesenheit { GruppenterminId = g.Id, PersonId = nina, Rolle = Anwesenheitsrolle.Leitung, Minuten = 90 }, da));
            }
        }

        void Abrechnen(Guid person, Guid einheit, DateOnly monat, int satz, int termine, int minuten, Guid? freigabe)
        {
            var a = Neu(new Verguetungsabrechnung { PersonId = person, Monat = monat }, V(db, "Abrechnung eingereicht", Zeitpunkt(tag.AddDays(-12)), person));
            if (freigabe is not null)
            {
                a.FreigegebenDurch = V(db, "Abrechnung freigegeben", Zeitpunkt(tag.AddDays(-10)), freigabe);
                a.GeaendertVon(a.FreigegebenDurch);
            }

            db.Add(a);
            db.AddRange(Enumerable.Range(0, termine).Select(i => new Abrechnungsposition
            {
                VerguetungsabrechnungId = a.Id, EinheitId = einheit, Tag = monat.AddDays(2 + 7 * i), Art = Verguetungsart.Uebungsleiterpauschale, Text = "Termin geleitet", Minuten = minuten, BetragCent = satz * minuten / 60,
            }));
        }

        Abrechnen(nina, inklusionsteam, vormonat.AddMonths(-1), 2400, 4, 90, petra);
        Abrechnen(lena, tischtennis, vormonat.AddMonths(-1), 1800, 4, 150, ute);
        Abrechnen(lena, tischtennis, vormonat, 1800, 4, 150, null);

        // Auslagen: eine freigegeben, zwei warten, eine wird gespendet statt erstattet; dazu ein Platzhalter-Beleg
        void Auslegen(Guid person, Guid einheit, int vorTagen, string zweck, long cent, Guid? freigabe, bool verzicht = false)
        {
            var eingereicht = V(db, "Auslage eingereicht", Zeitpunkt(tag.AddDays(-vorTagen)), person);
            var x = Neu(new Auslage { PersonId = person, EinheitId = einheit, Tag = tag.AddDays(-vorTagen - 1), Zweck = zweck, BetragCent = cent }, eingereicht);
            if (freigabe is not null)
            {
                x.FreigegebenDurch = V(db, "Auslage freigegeben", Zeitpunkt(tag.AddDays(-vorTagen + 1)), freigabe);
                x.GeaendertVon(x.FreigegebenDurch);
            }

            if (verzicht)
            {
                x.VerzichtDurch = V(db, "Auf Erstattung verzichtet", Zeitpunkt(tag.AddDays(-vorTagen + 2)), person);
                x.GeaendertVon(x.VerzichtDurch);
            }

            var beleg = new Buchungsbeleg { AuslageId = x.Id, Dateiname = "kassenbon.png", Format = Dateiformat.Png, Inhalt = Musterbeleg };
            beleg.Durch(eingereicht);
            db.AddRange(x, beleg);
        }

        Auslegen(nina, inklusionsteam, 6, "Weiche Bälle für die Halle", 3480, petra);
        Auslegen(nina, inklusionsteam, 2, "Obst für das Miniturnier", 1865, null);
        Auslegen(lena, tischtennis, 5, "Netzgarnitur für die Halle", 2990, ute, verzicht: true);
        Auslegen(lena, tischtennis, 1, "Tischtennisbälle, 2 Packungen", 4590, null);
    }

    /// <summary>Beschlossener Jahresplan mit Vormerkungen (Modul 3).</summary>
    private static void Jahresplan(Datenbank db, DateOnly tag, Guid vorstand, Guid fussball, Guid tischtennis, Guid inklusion, Guid ute, Guid bernd)
    {
        var beschluss = Neu(new Beschluss { EinheitId = vorstand, Datum = tag.AddDays(-100), Text = $"Der Jahresplan {tag.Year} gilt wie vorgelegt." }, V(db, "Beschluss eingetragen", Zeitpunkt(tag.AddDays(-100)), ute));
        var plan = Neu(new Planfassung { Jahr = tag.Year, Nummer = 1, BeschlussId = beschluss.Id }, V(db, "Jahresplan entworfen", Zeitpunkt(tag.AddDays(-120)), bernd));
        plan.FestgelegtDurch = V(db, "Jahresplan festgelegt", Zeitpunkt(tag.AddDays(-99)), bernd);
        plan.GeaendertVon(plan.FestgelegtDurch);
        db.AddRange(beschluss, plan);
        var kategorien = db.Set<Buchungskategorie>().Local.ToDictionary(k => k.Name, k => k.Id);
        var geplant = V(db, "Posten geplant", Zeitpunkt(tag.AddDays(-119)), bernd);
        var fest = db.Set<Veranstaltung>().Local.Single(v => v.Name == "Sommerfest").Id;
        var cup = db.Set<Veranstaltung>().Local.Single(v => v.Name == "Frühjahrscup E-Jugend").Id;
        void Posten(string? kategorie, Guid? einheit, int euro, string? text = null, Guid? veranstaltung = null, Zahlungsquelle quelle = Zahlungsquelle.Mitgliedsbeitraege) => db.Add(Neu(new Planposten
        {
            PlanfassungId = plan.Id, BuchungskategorieId = kategorie is null ? null : kategorien[kategorie], Quelle = kategorie is null ? quelle : null, EinheitId = einheit, VeranstaltungId = veranstaltung, BetragCent = euro * 100, Text = text,
        }, geplant));

        Posten(null, null, 2600);
        Posten("Spenden", null, 1800, "Aktion für zwei Tischtennisplatten");
        Posten("Zuschüsse", inklusion, 5000, "Rampe am Vereinsheim");
        Posten("Startgelder", fussball, 600);
        Posten("Verbandsbeiträge und Versicherungen", null, -900);
        Posten("Verwaltung und Porto", null, -300);
        Posten("Übungsleitung und Dirigat", inklusion, -1800);
        Posten("Übungsleitung und Dirigat", tischtennis, -1500);
        Posten("Geräte, Instrumente und Material", tischtennis, -1700, "2 unterfahrbare Platten");
        Posten("Geräte, Instrumente und Material", fussball, -600, "Trikots E-Jugend");
        Posten("Geräte, Instrumente und Material", inklusion, -250, "Weiche Bälle, Leibchen");
        Posten("Speisen und Getränke", null, 1400, "Kuchen, Grill, Getränke", fest);
        Posten("Wareneinkauf", null, -550, "Grillgut und Getränke", fest);
        Posten("Veranstaltungskosten", null, -350, "Tontechnik und Geschirrmobil", fest);
        Posten(null, fussball, 210, "6 Gastmannschaften", cup, Zahlungsquelle.Startgelder);
        Posten("Veranstaltungskosten", fussball, -120, "Medaillen und Obst", cup);

        var jahresende = new DateOnly(tag.Year, 12, 31);
        void Vormerken(string bezeichnung, string kategorie, Guid? einheit, int euro, int inTagen, Guid? veranstaltung = null) => db.Add(Neu(new Vormerkung
        {
            Bezeichnung = bezeichnung, BuchungskategorieId = kategorien[kategorie], EinheitId = einheit, VeranstaltungId = veranstaltung, BetragCent = euro * 100, Faellig = tag.AddDays(inTagen) < jahresende ? tag.AddDays(inTagen) : jahresende,
        }, V(db, "Betrag vorgemerkt", Zeitpunkt(tag.AddDays(-5)), bernd)));

        Vormerken("Zwei Tischtennisplatten bestellt", "Geräte, Instrumente und Material", tischtennis, -1780, 14);
        Vormerken("Zuschuss für die Rampe bewilligt", "Zuschüsse", inklusion, 5000, 30);
        Vormerken("Trikots E-Jugend bestellt", "Geräte, Instrumente und Material", fussball, -480, 21);
        Vormerken("Geschirrmobil und Tontechnik reserviert", "Veranstaltungskosten", null, -290, 36, fest);
    }

    /// <summary>Kleines graues Bild als Beleg der Demodaten.</summary>
    private static readonly byte[] Musterbeleg = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAHgAAAC0CAAAAAB6JbfBAAAAt0lEQVR42u3awQ2AIBAAQeqk/z7wx0NFMNG7B0MBTogmGw5LS1oFDAaDwWAwOBeu36zh8/6GO7MM+7jAYDB4mzr1JiTV6aGX3jEYDAZvX6caVqfzrtQJDAaD1WlYifCzkzqBwWCwOk0rYbIHBoPB4C0ne/e7UicwGAxWp2ElAs9O6gQGg8HqtFiJhMmeOoHBYLA6TSrh3gkMBoPBm/5R3tw7gcFgsDq9qUTo2UmdwGAwGAwGgy/wAecrOXhdtLJUAAAAAElFTkSuQmCC");

    /// <summary>Inventar: verliehen, überfällig, reserviert, mit Mangel und mit fälliger Prüfung.</summary>
    private static void Inventar(Datenbank db, DateOnly tag, IFeldschutz? feldschutz, Guid jonas, Guid anna, Guid eJugend)
    {
        var v = V(db, "Gegenstand ins Inventar aufgenommen", Zeitpunkt(tag.AddDays(-60)), jonas);
        var halle = db.Set<Raumangaben>().Local.First(r => r.Name == "Sporthalle Lindenweg").RaumId;
        var heim = db.Set<Raumangaben>().Local.First(r => r.Name == "Vereinsheim, Obergeschoss").RaumId;
        var nummer = 0;
        Inventarstueck Neues(string name, Inventarkategorie art, Guid raum, string platz, bool ausleihbar, int? cent = null, int? jahre = null, int teile = 1, string? modell = null, string? text = null)
        {
            var s = Neu(new Inventarstueck
            {
                Nummer = ++nummer, Bezeichnung = name, Kategorie = art, RaumId = raum, Lagerplatz = platz, Ausleihbar = ausleihbar, Teile = teile, Modell = modell, Text = text,
                AnschaffungCent = cent, AngeschafftAm = cent is null ? null : new(2025, 3, 1), Nutzungsjahre = jahre,
            }, v);
            db.Add(s);
            return s;
        }

        var ballmaschine = Neues("Ballmaschine Tischtennis", Inventarkategorie.Sportgeraet, halle, "Geräteraum, links", false, 129900, 8, text: "Netzteil und Fangnetz gehören dazu. Nach dem Training leeren.");
        ballmaschine.BildId = Foto(db, v, "ballmaschine", "Ballmaschine mit gelben Bällen im Trichter");
        var defi = Neues("Defibrillator", Inventarkategorie.Sicherheit, halle, "Eingang, Wandkasten", false, 159000, 10, text: "Im Notfall 112 rufen, einschalten und den Ansagen folgen.");
        defi.BildId = Foto(db, v, "defibrillator", "Grüner Koffer mit Herz und Blitz");
        var trikots = Neues("Trikotsatz E-Jugend, grün", Inventarkategorie.Kleidung, heim, "Schrank 1", false, 48000, teile: 14);
        trikots.BildId = Foto(db, v, "trikot", "Grünes Trikot mit goldenem Streifen");
        var schach = Neues("Schachuhr, digital", Inventarkategorie.Spielmaterial, heim, "Schrank 2, oben", true, 4500);
        Neues("Schachbretter mit Figuren", Inventarkategorie.Spielmaterial, heim, "Schrank 2, unten", true, 36000, teile: 12);
        var box = Neues("Lautsprecher mit Funkmikrofon", Inventarkategorie.Technik, heim, "Regal hinten", true, 38900, 5);

        void Verleihen(Inventarstueck s, int vorTagen, Guid? person, Guid? gruppe, DateOnly? bis, int? kaution = null) =>
            db.Add(Neu(new Ausleihe { InventarstueckId = s.Id, PersonId = person, EinheitId = gruppe, RueckgabeBis = bis, KautionCent = kaution }, V(db, "Gegenstand ausgegeben", Zeitpunkt(tag.AddDays(-vorTagen)), jonas)));
        Verleihen(trikots, 50, null, eJugend, null);
        Verleihen(schach, 20, anna, null, tag.AddDays(2), 2000);
        Verleihen(box, 12, jonas, null, tag.AddDays(-3));
        var tischtennis = db.Set<Regeltermin>().Local.First(r => r.EinheitId != eJugend && db.Set<Regelterminangaben>().Local.Any(a => a.RegelterminId == r.Id && a.Beginn == new TimeOnly(19, 0)));
        db.Add(Neu(new Inventarreservierung { InventarstueckId = ballmaschine.Id, RegelterminId = tischtennis.Id }, v));
        db.Add(Neu(new Mangel { InventarstueckId = ballmaschine.Id, Text = "Fangnetz hat ein Loch", Dringlichkeit = Dringlichkeit.Normal }, V(db, "Mangel gemeldet", Zeitpunkt(tag.AddDays(-5)), anna)));
        db.Add(Neu(new Prueffrist { InventarstueckId = defi.Id, Name = "Batterie und Elektroden", Monate = 6, ErstesMal = tag.AddDays(12) }, v));
        var strom = Neu(new Prueffrist { InventarstueckId = ballmaschine.Id, Name = "Elektroprüfung", Monate = 24, ErstesMal = tag.AddDays(-40) }, v);
        var pruefung = new Pruefung { PrueffristId = strom.Id, GeprueftAm = tag.AddDays(-45), Bestanden = true };
        pruefung.Durch(V(db, "Gegenstand geprüft", Zeitpunkt(tag.AddDays(-45)), jonas, "Elektro Beispiel GmbH, keine Mängel"));
        db.AddRange(strom, pruefung);

        // Zuständige: Jonas für die Halle, Günter mit der Rolle für alles Übrige; feste Codes für die Vorführung der Etiketten
        db.Add(Neu(new Betreuung { RaumId = halle, PersonId = jonas }, v));
        db.Set<Raum>().Local.First(r => r.Id == halle).Code = "HALLEDEM";
        ballmaschine.Code = "BALLDEM2";

        // Räume: Mangel an die Stadt gegeben, jährliche Prüfung mit festem Stichtag, eine Reservierung und eine Anfrage
        var gemeldet = V(db, "Mangel gemeldet", Zeitpunkt(tag.AddDays(-6)), anna);
        var licht = Neu(new Mangel { RaumId = halle, Text = "Zwei Lampen über Drittel B flackern", Dringlichkeit = Dringlichkeit.Hoch }, gemeldet);
        var weiter = new Mangelschritt { MangelId = licht.Id, Nach = Mangelstatus.Weitergegeben };
        weiter.Durch(V(db, "Mangel: weitergegeben", Zeitpunkt(tag.AddDays(-4)), jonas, "an die Stadt als Eigentümerin, Termin folgt"));
        db.AddRange(licht, weiter, Neu(new Prueffrist { RaumId = halle, Name = "Sportgeräte und Tore", Monate = 12, ErstesMal = tag.AddDays(20), FesterStichtag = true }, v));
        void Reservieren(int inTagen, int von, int bis, string zweck, Guid person, bool frei, Guid? fest = null)
        {
            var vorgang = V(db, frei ? "Raum reserviert" : "Raum angefragt", Zeitpunkt(tag.AddDays(-2)), person);
            var am = tag.AddDays(inTagen);
            DateTimeOffset Um(int stunde) => am.ToDateTime(new(stunde, 0)) is var o ? new DateTimeOffset(o, Vereinszeit.Zone.GetUtcOffset(o)).ToUniversalTime() : default;
            db.Add(Neu(new Raumreservierung { RaumId = heim, PersonId = person, Beginn = Um(von), Ende = Um(bis), Zweck = zweck, VeranstaltungId = fest, FreigegebenDurch = frei ? vorgang : null, FreigegebenDurchId = frei ? vorgang.Id : null }, vorgang));
        }

        Reservieren(3, 19, 21, "Vorstandssitzung", jonas, true);
        Reservieren(6, 15, 18, "Elterncafé der E-Jugend", anna, false);
        Reservieren(36, 10, 23, "Sommerfest mit Auf- und Abbau", jonas, true, db.Set<Veranstaltung>().Local.First(x => x.Name == "Sommerfest").Id);
        if (feldschutz is not null)
        {
            db.Add(Turniercodes.Geraet(feldschutz, new Zugangslink { Art = Zugangslinkart.Belegung }, v, DemoBelegungscode));
        }
    }

    /// <summary>Vereinsshop: Schal und Tasse ab Lager, Trikots als laufende Sammelbestellung, drei Bestellungen.</summary>
    private static void Shop(Datenbank db, DateOnly tag, Guid verein, Guid bernd, Guid anna, Guid kind, Guid gruppe, Guid leitung)
    {
        var anlage = V(db, "Vereinsshop eingerichtet", Zeitpunkt(tag.AddDays(-30)), bernd);
        db.Add(Zeitachse.Erfassen(new Shopangaben
        {
            EinheitId = verein, Offen = true, Abholung = "dienstags 18 bis 19 Uhr in der Geschäftsstelle, Am Sportpark 26",
            Text = "Sie können Ihre Bestellung 14 Tage lang nach der Abholung ohne Angabe von Gründen widerrufen. Bringen Sie die Ware ungetragen zurück, dann bekommen Sie Ihr Geld wieder. Bedruckte Trikots sind für Sie angefertigt und lassen sich nicht zurückgeben.",
            BuchungskategorieId = db.Set<Buchungskategorie>().Local.Single(k => k.Name == "Fanartikel und Vereinskleidung").Id, BarkasseId = db.Set<Barkasse>().Local.Single(k => k.EinheitId == null).Id, VersandCent = 490,
        }, tag.AddDays(-30), null, anlage));
        (Artikel Artikel, Dictionary<string, (Artikelvariante Variante, Artikelpreis Preis, Artikelpreis Mitglied)> Varianten) Neuer(Artikel a, string bild, string alternativ, int cent, int mitglied, int bestand, params string[] namen)
        {
            a.Veroeffentlicht = true;
            a.BildId = Foto(db, anlage, bild, alternativ);
            db.Add(Neu(a, anlage));
            var varianten = new Dictionary<string, (Artikelvariante, Artikelpreis, Artikelpreis)>();
            foreach (var (name, i) in namen.Select((n, i) => (n, i)))
            {
                var v = Neu(new Artikelvariante { ArtikelId = a.Id, Name = name, Reihenfolge = i, Warnschwelle = bestand > 0 ? 5 : null }, anlage);
                var (p, m) = (Neu(new Artikelpreis { ArtikelvarianteId = v.Id, Gruppe = Preisgruppe.Normal, BetragCent = cent }, anlage), Neu(new Artikelpreis { ArtikelvarianteId = v.Id, Gruppe = Preisgruppe.Mitglied, BetragCent = mitglied }, anlage));
                db.AddRange(v, p, m);
                varianten[name] = (v, p, m);
                if (bestand > 0)
                {
                    var b = new Bestandsbewegung { ArtikelvarianteId = v.Id, Art = Bewegungsart.Eingang, Menge = bestand, EinkaufCent = cent * 55 / 100 };
                    b.Durch(anlage);
                    db.Add(b);
                }
            }

            return (a, varianten);
        }

        var schal = Neuer(new() { Name = "Vereinsschal", Text = "Gestrickt, grün und gold, 140 cm lang." }, "schal", "Grüner Strickschal mit goldenen Streifen und Fransen", 1600, 1300, 24, "Standard");
        var tasse = Neuer(new() { Name = "Tasse „SC26“", Text = "Steingut, 300 ml, spülmaschinenfest." }, "tasse", "Weiße Tasse mit grünem Band und goldenem Punkt", 900, 750, 6, "Standard");
        var trikot = Neuer(new() { Name = "Heimtrikot der neuen Saison", Text = "Größe 140: Brustweite 42 cm, Länge 56 cm\nGröße 152: 45 cm, 60 cm\nGröße S: 50 cm, 68 cm\nGröße M: 53 cm, 71 cm\nGröße L: 56 cm, 74 cm", BestellungBis = tag.AddDays(14),
            Mindestmenge = 20, Aufdruck = true }, "trikot", "Grünes Trikot mit goldenem Kragen und goldenem Streifen", 3900, 3200, 0, "140", "152", "S", "M", "L");

        // Kinderpreis fürs Trikot, Staffel für den Schal, dazu Gutscheine als Artikel und zwei aus der Tombola.
        db.AddRange(trikot.Varianten.Values.Select(v => Neu(new Artikelpreis { ArtikelvarianteId = v.Variante.Id, Gruppe = Preisgruppe.Kind, BetragCent = 2900 }, anlage)));
        db.Add(Neu(new Artikelpreis { ArtikelvarianteId = schal.Varianten["Standard"].Variante.Id, Gruppe = Preisgruppe.Normal, AbMenge = 5, BetragCent = 1400 }, anlage));
        var gutschein = Neu(new Artikel { Name = "Gutschein", Text = "Für Fanartikel und Eintrittskarten. Der Code steht gleich nach der Zahlung auf Ihrer persönlichen Seite, auch zum Ausdrucken.", Gutschein = true, Veroeffentlicht = true }, anlage);
        db.Add(gutschein);
        foreach (var (euro, i) in new[] { 10, 25, 50 }.Select((e, i) => (e, i)))
        {
            var v = Neu(new Artikelvariante { ArtikelId = gutschein.Id, Name = $"{euro} Euro", Reihenfolge = i }, anlage);
            db.AddRange(v, Neu(new Artikelpreis { ArtikelvarianteId = v.Id, Gruppe = Preisgruppe.Normal, BetragCent = euro * 100 }, anlage));
        }

        var tombola = V(db, "Gutscheine verschenkt", Zeitpunkt(tag.AddDays(-8)), bernd, "Tombola Sommerfest");
        db.AddRange(new[] { "TMBA-2222-DEMA", "TMBA-3333-DEMA" }.Select(c => Neu(new Gutschein { Code = c, NennwertCent = 2000, GueltigBis = Gutschein.Frist(tag.AddDays(-8), 3) }, tombola)));

        void Bestellen(int vorTagen, string? name, Guid? person, Zahlweg weg, bool bezahlt, params (Artikelvariante Variante, Artikelpreis Preis, int Menge, string? Aufdruck, int? Nummer, string Artikel)[] posten)
        {
            var vorgang = V(db, "Im Vereinsshop bestellt", Zeitpunkt(tag.AddDays(-vorTagen)), person, kanal: person is null ? Kanal.Oeffentlich : Kanal.App);
            var b = Neu(new Bestellung { Name = name, Mail = name is null ? null : $"shop{vorTagen}@verein.example.org", PersonId = person, Zahlweg = weg }, vorgang);
            var f = new Forderung { Nummer = db.Set<Forderung>().Local.Select(x => x.Nummer).DefaultIfEmpty().Max() + 1, BestellungId = person is null ? b.Id : null, ZahlerPersonId = person, Faellig = tag.AddDays(14 - vorTagen) };
            f.Durch(vorgang);
            db.AddRange(b, f);
            foreach (var p in posten)
            {
                var zeile = Neu(new Artikelposten { BestellungId = b.Id, ArtikelvarianteId = p.Variante.Id, ArtikelpreisId = p.Preis.Id, Menge = p.Menge, Aufdruck = p.Aufdruck, Rueckennummer = p.Nummer, FuerPersonId = person is null ? null : kind }, vorgang);
                db.AddRange(zeile, new Forderungsposition { ForderungId = f.Id, ArtikelpostenId = zeile.Id, PersonId = zeile.FuerPersonId, Art = Positionsart.Ware, BetragCent = p.Menge * p.Preis.BetragCent, Text = $"{p.Menge} × {p.Artikel}" });
            }

            if (bezahlt)
            {
                var z = new Domain.Finanzen.Zahlung { ForderungId = f.Id, Art = Zahlungsart.Ueberweisung, BetragCent = posten.Sum(p => (long)p.Menge * p.Preis.BetragCent), Buchungstag = tag.AddDays(-vorTagen) };
                z.Durch(vorgang);
                db.Add(z);
            }
        }

        var (s, t, m152, mM) = (schal.Varianten["Standard"], tasse.Varianten["Standard"], trikot.Varianten["152"], trikot.Varianten["M"]);
        Bestellen(6, "Hilke Petersen", null, Zahlweg.Ueberweisung, true, (s.Variante, s.Preis, 2, null, null, "Vereinsschal"), (t.Variante, t.Preis, 1, null, null, "Tasse „SC26“"));
        Bestellen(4, "Ole Janssen", null, Zahlweg.Ueberweisung, true, (mM.Variante, mM.Preis, 1, "OLE", 7, "Heimtrikot der neuen Saison"));
        Bestellen(2, null, anna, Zahlweg.Beitragskonto, false, (m152.Variante, m152.Mitglied, 1, "MATS", 10, "Heimtrikot der neuen Saison"));

        // Teambestellung für die Gruppe: ein Kind hat bestellt, die anderen Familien sehen den Vorschlag; Zuschuss seit gestern (UC-2505)
        var vorschlag = V(db, "Teambestellung vorgeschlagen", Zeitpunkt(tag.AddDays(-3)), leitung);
        var team = Neu(new Teambestellung { ArtikelId = trikot.Artikel.Id, EinheitId = gruppe, Frist = tag.AddDays(10), ZuschussCent = 500, Text = "Bitte lieber eine Nummer größer wählen, die Trikots halten zwei Jahre." }, vorschlag);
        db.Add(team);
        db.Set<Artikelposten>().Local.Single(p => p.FuerPersonId == kind).TeambestellungId = team.Id;
    }

    /// <summary>Satzung mit einer früheren und der geltenden Fassung, Entwurf für die Hauptversammlung, dazu eine Hallenordnung.</summary>
    private static void Ordnungen(Datenbank db, DateOnly tag, Guid verein, Guid ute)
    {
        var v = V(db, "Ordnungen eingetragen", Zeitpunkt(tag.AddDays(-60)), ute);
        static string Satzung(string vorstand, string jugend) => $"""
            § 1 Name und Sitz
            Der Verein heißt SC26 Greven und hat seinen Sitz in Greven.
            § 5 Austritt
            Der Austritt ist zum Ende eines Kalenderjahres möglich. Die Kündigung muss bis zum 30. November beim Vorstand eingehen.
            § 8 Vorstand
            {vorstand}
            § 9 Mitgliederversammlung
            Die Mitgliederversammlung findet einmal im Jahr statt.
            Der Vorstand beruft sie mit einer Frist von zwei Wochen per Mail oder Brief ein.
            Anträge sind spätestens eine Woche vorher beim Vorstand einzureichen.
            § 12 Jugendvertretung
            {jugend}
            """;
        void Fassung(Ordnung o, string text, DateOnly? beschlossen, DateOnly? eingetragen, DateOnly ab, DateOnly? bis)
        {
            var f = Neu(new Ordnungsfassung { OrdnungId = o.Id, Text = text, EingetragenAm = eingetragen }, v);
            if (beschlossen is { } am)
            {
                var b = Neu(new Beschluss { EinheitId = verein, Datum = am, Text = $"{o.Name}: neue Fassung beschlossen." }, v);
                db.Add(b);
                f.BeschlussId = b.Id;
                db.Add(Zeitachse.Erfassen(new Ordnungsgeltung { OrdnungId = o.Id, OrdnungsfassungId = f.Id }, ab, bis, v));
            }

            db.Add(f);
        }

        var satzung = Neu(new Ordnung { Art = Ordnungsart.Satzung, Name = "Satzung" }, v);
        var halle = Neu(new Ordnung { Art = Ordnungsart.Hallenordnung, Name = "Hallen- und Platzordnung" }, v);
        db.AddRange(satzung, halle);
        Fassung(satzung, Satzung("Der Vorstand besteht aus zwei Personen.", "Die Jugend wählt eine Sprecherin oder einen Sprecher."), new(2018, 3, 9), new(2018, 5, 2), new(2018, 5, 2), new(2024, 6, 3));
        Fassung(satzung, Satzung("Der Vorstand besteht aus Vorsitz, Kasse und Jugendleitung.", "Die Jugend wählt eine Sprecherin oder einen Sprecher."), new(2024, 3, 15), new(2024, 6, 3), new(2024, 6, 3), null);
        Fassung(satzung, Satzung("Der Vorstand besteht aus Vorsitz, Kasse, Jugendleitung und der Jugendvertretung.", "Die Jugend wählt eine Sprecherin oder einen Sprecher mit Sitz und Stimme im Vorstand."), null, null, tag, null);
        Fassung(halle, """
            § 1 Schuhe
            Die Halle wird nur mit hellen Sohlen betreten.
            § 2 Schlüssel
            Wer zuletzt geht, schaltet das Licht aus und schließt ab.
            """, new(2022, 10, 4), null, new(2022, 11, 1), null);
    }

    private static void Nachricht(Datenbank db, DateOnly tag, Guid eJugend, Guid trainer, Guid anna, Guid kerstin, Guid mats, Guid noah)
    {
        DateTimeOffset Am(int tage, int stunde) => new(tag.AddDays(tage).ToDateTime(new TimeOnly(stunde, 0)), TimeSpan.Zero);
        var n = new Gruppennachricht
        {
            EinheitId = eJugend, Kreis = Empfaengerkreis.Alle, Betreff = "Trikots und Helfer für den Hallencup",
            Text = "Liebe Eltern, liebe Kinder,\n\nbitte bringt zum Hallencup das blaue Trikot mit. Am Kuchenstand fehlen noch zwei Helfer.\n\nViele Grüße\nJonas",
        };
        n.Durch(V(db, "Nachricht an Gruppe", Am(-1, 18), trainer));
        var gelesen = new Lesebestaetigung { GruppennachrichtId = n.Id, PersonId = anna };
        gelesen.Durch(V(db, "Nachricht gelesen", Am(-1, 19), anna, kanal: Kanal.App));
        db.AddRange(n, gelesen);
        foreach (var (person, fuer) in new[] { (trainer, trainer), (trainer, mats), (anna, mats), (kerstin, noah) })
        {
            db.Add(new Nachrichtenempfaenger { GruppennachrichtId = n.Id, PersonId = person, FuerPersonId = fuer });
        }
    }

    /// <summary>Teilhabeprofil für Emir (UC-601), von seiner Mutter angelegt und für das Inklusionsteam freigegeben.</summary>
    private static void Teilhabe(Datenbank db, DateOnly tag, IFeldschutz? feldschutz, Guid derya, Guid emir, Guid inklusionsteam)
    {
        if (feldschutz is null)
        {
            return;
        }

        var v = V(db, "Teilhabeprofil gespeichert (mit Einwilligung)", new(tag.AddDays(-10).ToDateTime(new TimeOnly(20, 0)), TimeSpan.Zero), derya, kanal: Kanal.App);
        foreach (var (art, text) in new[]
                 {
                     (Teilhabeart.Hilft, "Braucht eine Ankündigung vor jedem Übungswechsel. Eine feste Bezugsperson (Tim) und kurze Pausen helfen."),
                     (Teilhabeart.Vermeiden, "Laute Pfiffe und Gedränge am Eingang."),
                     (Teilhabeart.Notfall, "Notfallset im blauen Rucksack, Plan liegt bei. Danach sofort die Mutter anrufen."),
                 })
        {
            var a = new Teilhabeangabe { PersonId = emir, Art = art, Sicht = Teilhaberegeln.Vorschlag(art) };
            a.Geheimtext = feldschutz.Verschluesseln(text, a.Bindung);
            a.Durch(v);
            db.Add(a);
        }

        db.Add(Neu(new Teilhabefreigabe { PersonId = emir, EinheitId = inklusionsteam }, v));
    }

    /// <summary>Räume mit Teilflächen, wöchentliche Trainings, ein Ausfall und Ferien (Modul 7).</summary>
    private static void Training(Datenbank db, DateOnly tag, Guid verein, Guid eJugend, Guid inklusionsteam, Guid tischtennis, Guid leitung, Guid teamleitung, Guid gefragt, Guid[] spieler, Guid[] tischtennisspieler)
    {
        var saison = tag.AddDays(-90);
        var v = V(db, "Räume und Trainingszeiten eingetragen", Zeitpunkt(saison), leitung);
        Guid Raum(string name, Raumart art, Guid? teilVon = null, string? adresse = null, bool? stufenlos = null, bool? wc = null, string? hinweis = null)
        {
            var r = new Raum();
            db.Add(r);
            db.Add(Zeitachse.Erfassen(new Raumangaben
            {
                RaumId = r.Id, Name = name, Art = art, UebergeordneterRaumId = teilVon, Adresse = adresse, Stufenlos = stufenlos, RollstuhlWc = wc, Hinweis = hinweis,
            }, saison, null, v));
            return r.Id;
        }

        var halle = Raum("Sporthalle Lindenweg", Raumart.Halle, adresse: "Lindenweg 20, Greven", stufenlos: true, wc: true, hinweis: "Stufenloser Eingang auf der Rückseite");
        var drittelA = Raum("Drittel A", Raumart.Hallenteil, halle);
        var drittelB = Raum("Drittel B", Raumart.Hallenteil, halle);
        var platz = Raum("Kunstrasenplatz", Raumart.Platz, adresse: "Am Sportplatz 1, Greven", stufenlos: true, wc: false);
        var heim = Raum("Vereinsheim, Obergeschoss", Raumart.Raum, adresse: "Am Sportplatz 1, Greven", stufenlos: false);

        void Platz(Guid raum, params (Raumnutzung Nutzung, int Personen)[] werte) => db.AddRange(werte.Select(w => Neu(new Raumkapazitaet { RaumId = raum, Nutzung = w.Nutzung, Personen = w.Personen }, v)));
        Platz(halle, (Raumnutzung.Training, 90), (Raumnutzung.Wettkampf, 199), (Raumnutzung.Sitzreihen, 199));
        Platz(drittelA, (Raumnutzung.Training, 30));
        Platz(drittelB, (Raumnutzung.Training, 30));
        Platz(platz, (Raumnutzung.Training, 60));
        Platz(heim, (Raumnutzung.Sitzung, 24), (Raumnutzung.Sitzreihen, 40), (Raumnutzung.Feier, 50));
        Merkmal Neues(string name, Merkmalstyp typ, bool teile, string? einheit = null)
        {
            var m = Neu(new Merkmal { Name = name, Typ = typ, Einheit = einheit, GiltFuerTeile = teile }, v);
            db.Add(m);
            return m;
        }

        var (boden, flaeche, beamer, kueche) = (Neues("Boden", Merkmalstyp.Auswahl, true), Neues("Fläche", Merkmalstyp.Zahl, false, "m²"), Neues("Beamer", Merkmalstyp.JaNein, false), Neues("Küche", Merkmalstyp.JaNein, false));
        var werteBoden = new[] { "Sportboden", "Kunstrasen", "Laminat" }.Select(n => Neu(new Merkmalauswahl { MerkmalId = boden.Id, Name = n }, v)).ToList();
        db.AddRange(werteBoden);
        void Hat(Guid raum, Merkmal m, bool? ja = null, int? zahl = null, int? wahl = null) =>
            db.Add(Neu(new Raummerkmal { RaumId = raum, MerkmalId = m.Id, JaNein = ja, Zahl = zahl, MerkmalauswahlId = wahl is { } i ? werteBoden[i].Id : null }, v));
        Hat(halle, boden, wahl: 0);
        Hat(halle, flaeche, zahl: 1215);
        Hat(platz, boden, wahl: 1);
        Hat(platz, flaeche, zahl: 6500);
        Hat(heim, boden, wahl: 2);
        Hat(heim, beamer, ja: true);
        Hat(heim, kueche, ja: true);

        Guid Woche(Guid gruppe, Wochentag am, TimeOnly von, TimeOnly bis, Guid raum)
        {
            var r = new Regeltermin { EinheitId = gruppe };
            db.Add(r);
            db.Add(Zeitachse.Erfassen(new Regelterminangaben { RegelterminId = r.Id, Wochentag = am, Beginn = von, Ende = bis, RaumId = raum }, saison, null, v));
            return r.Id;
        }

        // Drei Tage nach dem Turniertag, damit die Vorführung immer einen Ausfall und ein stattfindendes Training zeigt
        var ausfall = tag.AddDays(3);
        var training = Woche(eJugend, Terminplan.Tag(ausfall), new(17, 0), new(18, 30), drittelA);
        var team = Woche(inklusionsteam, Terminplan.Tag(ausfall), new(17, 30), new(19, 0), drittelB);
        var tischtennistraining = Woche(tischtennis, Terminplan.Tag(tag.AddDays(4)), new(19, 0), new(21, 30), halle);
        var abgesagt = V(db, "Termin fällt aus", Zeitpunkt(tag.AddDays(-1)), leitung, "Halle wegen Schulaufführung belegt");
        var g = Neu(new Gruppentermin { RegelterminId = training, Datum = ausfall }, abgesagt);
        g.BeendetVon(abgesagt);
        db.Add(g);

        // Die letzten beiden Wochen mit Anwesenheit: einer fehlte einmal entschuldigt
        foreach (var woche in new[] { 1, 2 })
        {
            var am = ausfall.AddDays(-7 * woche);
            var eingetragen = V(db, "Anwesenheit eingetragen", Zeitpunkt(am), leitung);
            var termin = Neu(new Gruppentermin { RegelterminId = training, Datum = am }, eingetragen);
            db.Add(termin);
            db.AddRange(spieler.Select((p, i) => Neu(new Anwesenheit
            {
                GruppenterminId = termin.Id, PersonId = p, Stand = i == woche ? Anwesenheitsstand.Entschuldigt : Anwesenheitsstand.Anwesend,
            }, eingetragen)));
            db.Add(Neu(new Anwesenheit { GruppenterminId = termin.Id, PersonId = leitung, Rolle = Anwesenheitsrolle.Leitung, Minuten = 90 }, eingetragen));
        }

        // Tischtennis seit Saisonbeginn, Grundlage für den Beitrag je Termin (UC-311); der letzte Termin ist noch nicht eingetragen
        var woche0 = tag.AddDays(-3);
        for (var am = woche0.AddDays(-7); am >= saison; am = am.AddDays(-7))
        {
            var nummer = (woche0.DayNumber - am.DayNumber) / 7;
            var eingetragen = V(db, "Anwesenheit eingetragen", Zeitpunkt(am), gefragt);
            var termin = Neu(new Gruppentermin { RegelterminId = tischtennistraining, Datum = am }, eingetragen);
            db.Add(termin);
            db.AddRange(tischtennisspieler.Select((p, i) => Neu(new Anwesenheit
            {
                GruppenterminId = termin.Id, PersonId = p, Stand = nummer % 4 == i ? Anwesenheitsstand.Entschuldigt : Anwesenheitsstand.Anwesend,
            }, eingetragen)));
        }

        // Tischtennis: nächster Termin mit Einladung; am Zählgerät fehlt jemand, Ute kann einspringen (UC-712)
        var (anna, ute, elif) = (tischtennisspieler[0], tischtennisspieler[1], tischtennisspieler[2]);
        var eingeteilt = V(db, "Besetzung eingetragen", Zeitpunkt(tag.AddDays(-20)), gefragt);
        Guid Posten(string name, int mindestens, int? wunsch, params (Guid Person, Besetzungsart Art)[] wer)
        {
            var p = Neu(new Besetzungsposten { EinheitId = tischtennis, Name = name, Mindestzahl = mindestens, Wunschzahl = wunsch }, eingeteilt);
            db.Add(p);
            db.AddRange(wer.Select(w => Neu(new Domain.Termine.Besetzung { BesetzungspostenId = p.Id, PersonId = w.Person, Art = w.Art }, eingeteilt)));
            return p.Id;
        }

        Posten("Einzel", 2, 3, (anna, Besetzungsart.Erstbesetzung), (ute, Besetzungsart.Erstbesetzung), (gefragt, Besetzungsart.Erstbesetzung));
        Posten("Zählgerät", 1, null, (elif, Besetzungsart.Erstbesetzung), (ute, Besetzungsart.KannUebernehmen));
        var naechstes = Neu(new Gruppentermin { RegelterminId = tischtennistraining, Datum = tag.AddDays(4) }, eingeteilt);
        var einladung = new Einladung { GruppenterminId = naechstes.Id, EinheitId = tischtennis, AntwortBis = tag.AddDays(3), Text = "Wir spielen gegen die Gäste aus Wiesenau. Bitte sagt kurz Bescheid." };
        einladung.Durch(V(db, "Zu Terminen eingeladen", Zeitpunkt(tag.AddDays(-2)), gefragt));
        db.AddRange(naechstes, einladung);
        foreach (var (person, antwort) in new[] { (ute, Antwort.Zusage), (gefragt, Antwort.Zusage), (elif, Antwort.Absage) })
        {
            var r = new Rueckmeldung { GruppenterminId = naechstes.Id, PersonId = person, Antwort = antwort };
            r.Durch(V(db, "Rückmeldung zu einem Termin", Zeitpunkt(tag.AddDays(-1)), person));
            db.Add(r);
        }

        // Offene Anfrage: Wer vertritt das Inklusionsteam in gut zwei Wochen?
        var anfrage = V(db, "Vertretung angefragt", Zeitpunkt(tag.AddDays(-1)), teamleitung);
        var gesucht = Neu(new Gruppentermin { RegelterminId = team, Datum = ausfall.AddDays(14) }, anfrage);
        db.Add(gesucht);
        db.Add(Neu(new Vertretungsanfrage { GruppenterminId = gesucht.Id, PersonId = gefragt, Bemerkung = "Schlüssel liegt im Vereinsheim." }, anfrage));

        db.Add(Neu(new Ferienzeit { EinheitId = verein, Bezeichnung = "Trainingsfreie Ferienwoche", Von = tag.AddDays(28), Bis = tag.AddDays(34) }, v));
    }

    private static Vorgang V(Datenbank db, string art, DateTimeOffset zeitpunkt, Guid? person, string? grund = null, Kanal kanal = Kanal.Verwaltung)
    {
        var v = Vorgang.Neu(art, zeitpunkt, kanal, person, grund);
        db.Add(v);
        return v;
    }

    private static T Neu<T>(T zeile, Vorgang vorgang) where T : Arbeitsdatensatz
    {
        zeile.AngelegtVon(vorgang);
        return zeile;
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
        private readonly Dictionary<Guid, DateOnly> geboren = [];
        private readonly Dictionary<Guid, Haushaltsmitgliedschaft> wohnen = [];
        private readonly Dictionary<Guid, Anschrift> anschriften = [];
        private int nummer = 1000;

        public Aufbau(Datenbank db)
        {
            this.db = db;
            db.Add(start);
        }

        public Guid Einheit(string name, Einheitsart art, Guid? uebergeordnet, Vereinsart? praegung = null)
        {
            var e = new Einheit();
            db.Add(e);
            db.Add(Zeitachse.Erfassen(new Einheitsangaben { EinheitId = e.Id, Name = name, Art = art, UebergeordneteEinheitId = uebergeordnet, Praegung = praegung },
                Gruendung, null, start));
            return e.Id;
        }

        public void Profil(Guid verein, Vereinsart art, int stimmrechtAb) =>
            db.Add(Zeitachse.Erfassen(new Vereinseinstellung { EinheitId = verein, Art = art, StimmrechtAb = stimmrechtAb, KilometersatzCent = 30, Bundesland = CorePerfect.Kalender.Bundesland.NordrheinWestfalen }, Gruendung, null, start));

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
            geboren[p.Id] = geburt;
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

        public void Selbstantwort(Guid kind, DateOnly ab) => db.Add(Zeitachse.Erfassen(new Selbstantwort { KindId = kind }, ab, null, start));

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

        public Guid Haushalt(string name, string strasse, params Guid[] personen)
        {
            var h = new Haushalt { Bezeichnung = $"Haushalt {name}" };
            db.Add(h);
            db.Add(anschriften[h.Id] = Zeitachse.Erfassen(new Anschrift { HaushaltId = h.Id, Strasse = strasse, Postleitzahl = "48268", Ort = "Greven" }, new(2010, 1, 1), null, start));
            foreach (var p in personen)
            {
                Einziehen(p, h.Id, geboren[p] > new DateOnly(2010, 1, 1) ? geboren[p] : new(2010, 1, 1), start);
            }

            return h.Id;
        }

        private void Einziehen(Guid person, Guid haushalt, DateOnly ab, Vorgang vorgang)
        {
            var h = Zeitachse.Erfassen(new Haushaltsmitgliedschaft { HaushaltId = haushalt, PersonId = person, Rolle = geboren[person].Year < 2008 ? Haushaltsrolle.Erwachsen : Haushaltsrolle.Kind }, ab, null, vorgang);
            wohnen[person] = h;
            db.Add(h);
        }

        /// <summary>Vorgang der Geschäftsführung am Abend des Tages.</summary>
        private Vorgang Erfasst(string art, DateOnly am)
        {
            var v = Vorgang.Neu(art, new DateTimeOffset(am.ToDateTime(new TimeOnly(18, 0)), TimeSpan.Zero), Kanal.Verwaltung, Vorfuehrperson);
            db.Add(v);
            return v;
        }

        public void Heirat(Guid person, Guid alterHaushalt, Guid neuerHaushalt, string nachname, DateOnly ab)
        {
            var v = Erfasst("Partner/in in die Familie aufgenommen", ab);
            db.AddRange(Zeitachse.Setzen([wohnen[person]], null, ab, null, v, Erfassungsart.AenderungAbDatum).Neu.Where(h => h.HaushaltId == alterHaushalt));
            Einziehen(person, neuerHaushalt, ab, v);
            var alt = namen[person][0];
            db.AddRange(Zeitachse.Setzen(namen[person], new Personenname { PersonId = person, Vorname = alt.Vorname, Nachname = nachname, Geburtsname = alt.Nachname }, ab, null, v, Erfassungsart.AenderungAbDatum).Neu);
        }

        public void Umzug(Guid haushalt, string strasse, DateOnly ab) =>
            db.AddRange(Zeitachse.Setzen([anschriften[haushalt]], new Anschrift { HaushaltId = haushalt, Strasse = strasse, Postleitzahl = "48268", Ort = "Greven" }, ab, null, Erfasst("Anschrift geändert", ab), Erfassungsart.AenderungAbDatum).Neu);

        /// <summary>Kind ohne Mitgliedschaft, im selben Vorgang mit Haushalt und gemeinsamem Sorgerecht.</summary>
        public void Geburt(string vorname, string nachname, DateOnly geburt, Guid haushalt, params Guid[] eltern)
        {
            var v = Erfasst("Kind in die Familie aufgenommen", geburt.AddDays(6));
            var kind = new Person();
            geboren[kind.Id] = geburt;
            db.AddRange(kind, Zeitachse.Erfassen(new Personenname { PersonId = kind.Id, Vorname = vorname, Nachname = nachname }, geburt, null, v),
                Zeitachse.Erfassen(new Personenkern { PersonId = kind.Id, Geburtsdatum = geburt, Geschlecht = Geschlecht.OhneAngabe }, geburt, null, v));
            Einziehen(kind.Id, haushalt, geburt, v);
            foreach (var e in eltern)
            {
                var s = new Sorgebeziehung { KindId = kind.Id, PersonId = e };
                db.AddRange(s, Zeitachse.Erfassen(new Sorgebeziehungsversion { SorgebeziehungId = s.Id, Art = Sorgeart.GemeinsamesSorgerecht }, geburt, null, v));
            }
        }

        public void Beitragsordnung(Guid verein, params (Guid Abteilung, long JahrCent)[] abteilungen)
        {
            DateOnly ab = new(2025, 1, 1);
            db.Add(Zeitachse.Erfassen(new Beitragsordnung
            {
                EinheitId = verein, Zeitraum = Beitragszeitraum.Halbjahr, Anteilig = true, AufnahmegebuehrCent = 1000, FamilieHoechstensCent = 24000,
            }, ab, null, start));
            foreach (var (einheit, status, alter, cent) in new (Guid, Mitgliedsstatus, int, long)[]
                     {
                         (verein, Mitgliedsstatus.Aktiv, 0, 6000), (verein, Mitgliedsstatus.Aktiv, 18, 12000), (verein, Mitgliedsstatus.Passiv, 0, 4800),
                         (verein, Mitgliedsstatus.Foerdernd, 0, 3600), (verein, Mitgliedsstatus.Ehrenmitglied, 0, 0), (verein, Mitgliedsstatus.Ruhend, 0, 0),
                     }.Concat(abteilungen.Select(a => (a.Abteilung, Mitgliedsstatus.Aktiv, 0, a.JahrCent))))
            {
                db.Add(Zeitachse.Erfassen(new Beitragssatz { EinheitId = einheit, Status = status, AbAlter = alter, JahresbetragCent = cent }, ab, null, start));
            }

            foreach (var art in new[] { Ermaessigungsart.Studium, Ermaessigungsart.Ausbildung, Ermaessigungsart.Freiwilligendienst, Ermaessigungsart.OhneEinkommen })
            {
                db.Add(Zeitachse.Erfassen(new Ermaessigungssatz { EinheitId = verein, Art = art, Prozent = 50 }, ab, null, start));
            }
        }

        /// <summary>Vorjahr und laufendes Jahr: 8 Stunden ab 16, ab 65 keine, 12 € je fehlender Stunde, in der Familie gemeinsam.</summary>
        public void Pflichtstunden(Guid verein, Guid befreit, params (Guid Person, DateOnly Tag, int Minuten)[] gutschriften)
        {
            DateOnly ab = new(2025, 1, 1);
            db.Add(Zeitachse.Erfassen(new Pflichtstundenregel { EinheitId = verein, ErsatzCentJeStunde = 1200, FamilieGemeinsam = true }, ab, null, start));
            foreach (var (alter, minuten) in new[] { (16, 480), (65, 0) })
            {
                db.Add(Zeitachse.Erfassen(new Pflichtstundensatz { EinheitId = verein, Status = Mitgliedsstatus.Aktiv, AbAlter = alter, Minuten = minuten }, ab, null, start));
            }

            db.Add(Zeitachse.Erfassen(new Befreiung { PersonId = befreit, Art = Befreiungsart.Pflichtstunden, Grundart = Befreiungsgrund.Ehrenamt }, ab, null, start));
            foreach (var (person, tag, minuten) in gutschriften)
            {
                var g = new Stundengutschrift { PersonId = person, Datum = tag, Minuten = minuten, Taetigkeit = "Platzpflege" };
                g.AngelegtVon(start);
                db.Add(g);
            }
        }

        /// <summary>1,50 € je besuchtem Termin ab 16, höchstens 5 € im Monat (UC-311).</summary>
        public void Terminbeitrag(Guid gruppe, Guid befreit)
        {
            DateOnly ab = new(2025, 1, 1);
            db.AddRange(Zeitachse.Erfassen(new Terminbeitrag { EinheitId = gruppe, BetragCent = 150, AbAlter = 16, MonatHoechstensCent = 500 }, ab, null, start),
                Zeitachse.Erfassen(new Befreiung { PersonId = befreit, Art = Befreiungsart.Terminbeitrag, Grundart = Befreiungsgrund.Ehrenamt }, ab, null, start));
        }

        public void Ermaessigung(Guid person, Ermaessigungsart art, DateOnly von, DateOnly bis) =>
            db.Add(Zeitachse.Erfassen(new Ermaessigung { PersonId = person, Art = art }, von, bis, start));

        public void Buchhaltung(Guid verein, Guid abteilung)
        {
            Application.Finanzen.BuchhaltungsDienst.Vorrat(db, start);
            var kasse = new Barkasse { Name = "Vereinskasse" };
            kasse.AngelegtVon(start);
            db.Add(kasse);
            var abteilungskasse = new Barkasse { Name = "Kasse Inklusionssport", EinheitId = abteilung };
            abteilungskasse.AngelegtVon(start);
            db.Add(abteilungskasse);
            // Erfundener Bescheid, erfundene Steuernummer
            db.Add(Zeitachse.Erfassen(new Gemeinnuetzigkeit
            {
                EinheitId = verein, Bescheid = Bescheidart.Freistellung, Finanzamt = "Steinfurt", Steuernummer = "311/0000/0000", BescheidVom = new(2025, 3, 14),
                Veranlagungszeitraum = "2021 bis 2023", Zwecke = "des Sports",
                ErstattungLaut = "§ 12 Abs. 3 der Satzung", ErstattungSeit = new(2024, 3, 1),
            }, new(2025, 4, 1), null, start));
            db.Add(Zeitachse.Erfassen(new Vereinsanschrift { EinheitId = verein, Strasse = "Am Sportpark 26", Postleitzahl = "48268", Ort = "Greven" }, new(2025, 1, 1), null, start));
        }

        public void Vereinskonto(Guid verein, string inhaber, string iban, string glaeubigerId) =>
            db.Add(Zeitachse.Erfassen(new Vereinskonto { EinheitId = verein, Kontoinhaber = inhaber, Iban = iban, GlaeubigerId = glaeubigerId }, new(2025, 1, 1), null, start));

        public void Mandat(Guid person, string referenz, string inhaber, string iban)
        {
            var mandat = new SepaMandat { PersonId = person, Referenz = referenz, Kontoinhaber = inhaber, Iban = iban, UnterschriebenAm = new(2025, 1, 10) };
            mandat.AngelegtVon(start);
            db.Add(mandat);
        }

        public void Zahler(Guid person, Guid zahler) =>
            db.Add(Zeitachse.Erfassen(new Beitragszahler { PersonId = person, ZahlerPersonId = zahler }, new(2025, 1, 1), null, start));

        public void Sorge(Guid kind, Guid person, Sorgeart art)
        {
            var s = new Sorgebeziehung { KindId = kind, PersonId = person };
            db.Add(s);
            // Sorge beginnt nie vor der Geburt (FA-229); bei Älteren ab 2010
            var geboren = db.Set<Personenkern>().Local.Where(k => k.PersonId == kind).Select(k => (DateOnly?)k.Geburtsdatum).FirstOrDefault();
            var ab = geboren is { } g && g > new DateOnly(2010, 1, 1) ? g : new DateOnly(2010, 1, 1);
            db.Add(Zeitachse.Erfassen(new Sorgebeziehungsversion { SorgebeziehungId = s.Id, Art = art }, ab, null, start));
        }

        public void Telefon(Guid person, string nummer) =>
            db.Add(Zeitachse.Erfassen(new Kontaktweg { PersonId = person, Art = Kontaktart.TelefonMobil, Wert = nummer, Reihenfolge = 1 }, new(2024, 3, 1), null, start));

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
