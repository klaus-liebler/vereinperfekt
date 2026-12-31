using VereinPerfekt.Application.Daten;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Inventar;
using VereinPerfekt.Domain.Repertoire;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Infrastructure.Startdaten;

/// <summary>Repertoire (Modul 27): Blasorchester und Theatergruppe mit gemeinfreien und erfundenen Werken, einer gespielten Serenade und zwei kommenden Aufführungen.</summary>
public static partial class Demodaten
{
    private static void Repertoire(Datenbank db, DateOnly tag, Guid verein, Guid orchester, Guid theater, Guid jonas, Guid ute, Guid bernd, Dictionary<string, Guid> p)
    {
        var beginn = tag.AddDays(-300);
        var v = V(db, "Ensembles und Repertoire eingetragen", Zeitpunkt(beginn), jonas);
        void Dabei(Guid einheit, Guid leitung, params Guid[] personen)
        {
            db.AddRange(personen.Select(x => Zeitachse.Erfassen(new Mitgliedschaft { PersonId = x, EinheitId = einheit, Status = Mitgliedsstatus.Aktiv }, beginn, null, v)));
            db.Add(Zeitachse.Erfassen(new Funktion { PersonId = leitung, EinheitId = einheit, Rolle = Rolle.Abteilungsleitung }, beginn, null, v));
        }

        Dabei(orchester, ute, ute, bernd, p["Elif"], p["Clara"], p["Günter"], p["Jan"], p["Hannah"]);
        Dabei(theater, p["Sophie"], p["Sophie"], p["Clara"], p["Jan"], bernd, p["Hannah"]);

        Dictionary<string, Guid> Posten(Guid einheit, params (string Name, Guid[] Wer)[] zeilen) => zeilen.ToDictionary(z => z.Name, z =>
        {
            var posten = Neu(new Besetzungsposten { EinheitId = einheit, Name = z.Name }, v);
            db.Add(posten);
            db.AddRange(z.Wer.Select((w, i) => Neu(new Domain.Termine.Besetzung { BesetzungspostenId = posten.Id, PersonId = w, Art = Besetzungsart.Erstbesetzung }, v)));
            return posten.Id;
        });
        var stimmen = Posten(orchester, ("Flöte", [p["Hannah"]]), ("Klarinette", [p["Clara"]]), ("Trompete 1", [p["Elif"]]), ("Trompete 2", [ute]), ("Horn", [bernd]), ("Posaune", [p["Jan"]]), ("Tuba", [p["Günter"]]));
        var rollen = Posten(theater, ("Müllerin", [p["Sophie"]]), ("Bürgermeister", [bernd]), ("Fremder", [p["Jan"]]), ("Magd", [p["Clara"]]), ("Kind", [p["Hannah"]]), ("Souffleuse", []));

        var urheber = new Dictionary<(string?, string), Urheber>();
        (Werk Werk, List<Werkteil> Teile) Neues(Werkart art, string titel, int? dauer, int? schwierigkeit, Werkschutz? schutz, (Beitragsart Art, string? Vorname, string Nachname)[] wer, params (string Gruppe, string[] Teile)[] gruppen)
        {
            var w = Neu(new Werk { Art = art, Titel = titel, DauerSekunden = dauer, Schwierigkeit = schwierigkeit, Schutz = schutz }, v);
            db.Add(w);
            foreach (var x in wer)
            {
                if (!urheber.TryGetValue((x.Vorname, x.Nachname), out var u))
                {
                    db.Add(u = urheber[(x.Vorname, x.Nachname)] = Neu(new Urheber { Vorname = x.Vorname, Nachname = x.Nachname }, v));
                }

                db.Add(Neu(new Werkbeitrag { WerkId = w.Id, UrheberId = u.Id, Art = x.Art }, v));
            }

            var teile = gruppen.SelectMany(g => g.Teile.Select(n => (g.Gruppe, Name: n))).Select((t, i) => Neu(new Werkteil { WerkId = w.Id, Name = t.Name.TrimEnd('?'), Position = i + 1, Gruppe = t.Gruppe, DarfFehlen = t.Name.EndsWith('?') }, v)).ToList();
            db.AddRange(teile);
            return (w, teile);
        }

        (string, string[])[] kleine = [("Holz", ["Flöte in C?", "Klarinette in B"]), ("Blech", ["1. Trompete in B", "2. Trompete in B", "Horn in F", "Posaune", "Tuba"])];
        var radetzky = Neues(Werkart.Musik, "Radetzky-Marsch", 180, 3, Werkschutz.Gemeinfrei, [(Beitragsart.Komposition, "Johann", "Strauss (Vater)")], kleine);
        var gloria = Neues(Werkart.Musik, "Preußens Gloria", 215, 3, Werkschutz.Gemeinfrei, [(Beitragsart.Komposition, "Johann Gottfried", "Piefke")], kleine);
        var polka = Neues(Werkart.Musik, "Auentaler Polka", 200, 2, Werkschutz.Geschuetzt, [(Beitragsart.Komposition, "Nele", "Beispiel"), (Beitragsart.Bearbeitung, "Ole", "Muster")], [.. kleine, ("Schlagwerk", ["Schlagzeug"])]);
        var lied = Neues(Werkart.Musik, "Abendlied am Fluss", null, 1, null, [(Beitragsart.Bearbeitung, "Ole", "Muster")], kleine);   // Komposition und Dauer fehlen für eine Meldung
        var muehle = Neues(Werkart.Theater, "Das Rätsel der alten Mühle", 5400, null, Werkschutz.Geschuetzt, [(Beitragsart.Text, "Mia", "Muster")],
            ("1. Akt", ["Müllerin", "Bürgermeister", "Kind"]), ("2. Akt", ["Fremder", "Magd"]), ("Technik", ["Souffleuse?"]));
        var verlag = Neu(new Organisation { Name = "Theaterverlag Auental" }, v);
        db.Add(verlag);
        muehle.Werk.OrganisationId = verlag.Id;

        // Notensätze und Textbücher im Inventar; bei der Polka fehlt die Tuba
        var heim = db.Set<Raumangaben>().Local.First(r => r.Name == "Vereinsheim, Obergeschoss").RaumId;
        var nummer = db.Set<Inventarstueck>().Local.Max(s => s.Nummer);
        Inventarstueck Satz(string name, string platz)
        {
            var s = Neu(new Inventarstueck { Nummer = ++nummer, Bezeichnung = name, Kategorie = Inventarkategorie.Noten, RaumId = heim, Lagerplatz = platz, Ausleihbar = true }, v);
            db.Add(s);
            return s;
        }

        void Material(Inventarstueck s, IEnumerable<Werkteil> teile, int anzahl) => db.AddRange(teile.Select(t => Neu(new Werkmaterial { InventarstueckId = s.Id, WerkteilId = t.Id, Anzahl = anzahl }, v)));
        Material(Satz("Radetzky-Marsch, Notensatz", "Notenschrank, M 1"), radetzky.Teile, 2);
        Material(Satz("Preußens Gloria, Notensatz", "Notenschrank, M 2"), gloria.Teile, 2);
        Material(Satz("Auentaler Polka, Notensatz", "Notenschrank, P 1"), polka.Teile.Where(t => t.Name != "Tuba"), 1);
        var texte = Satz("Das Rätsel der alten Mühle, Textbücher", "Requisitenraum, Regal 1");
        db.AddRange(Neu(new Werkmaterial { InventarstueckId = texte.Id, WerkId = muehle.Werk.Id, Anzahl = 8 }, v), Neu(new Werkmaterial { InventarstueckId = texte.Id, WerkId = muehle.Werk.Id, Anzahl = 1, Form = Materialform.Grossdruck }, v));

        // Einstudiert: Radetzky-Marsch, Preußens Gloria und das Theaterstück; die Polka wartet auf die Bestätigung des Vorschlags
        var einstudiert = V(db, "Werk einstudiert", Zeitpunkt(tag.AddDays(-90)), ute);
        void Einteilen(List<Werkteil> teile, Dictionary<string, Guid> posten) => db.AddRange(Teilzuordnung.Vorschlagen(teile.Select(t => (t.Id, t.Name)), posten.Select(x => (x.Value, x.Key)))
            .Select(x => Neu(new Postenteil { WerkteilId = x.TeilId, BesetzungspostenId = x.PostenId }, einstudiert)));
        Einteilen(radetzky.Teile, stimmen);
        Einteilen(gloria.Teile, stimmen);
        Einteilen(muehle.Teile, rollen);
        db.AddRange(new[] { (orchester, radetzky.Werk.Id, (string?)null), (orchester, gloria.Werk.Id, null), (orchester, radetzky.Werk.Id, "Satzprobe Blech"), (theater, muehle.Werk.Id, null), (theater, muehle.Werk.Id, "1. Akt"), (theater, muehle.Werk.Id, "2. Akt"), (theater, muehle.Werk.Id, "Verbeugung") }
            .Select((x, i) => Neu(new Probenabschnitt { EinheitId = x.Item1, WerkId = x.Item2, Titel = x.Item3, Position = i + 1 }, einstudiert)));
        Probenplan(db, tag, orchester, theater, ute, p, heim, stimmen, rollen);

        void Auffuehrung(Guid einheit, string name, Programmart art, int tage, params (Guid? Werk, string? Titel, int? Dauer)[] folge)
        {
            var angelegt = V(db, "Veranstaltung angelegt", Zeitpunkt(tag.AddDays(-80)), jonas);
            var a = Neu(new Veranstaltung { EinheitId = einheit, Name = name, Ort = "Bürgersaal Auental", ErsterTag = tag.AddDays(tage), Beginn = new(19, 0), Barrierefreiheit = "Stufenloser Eingang an der Parkseite." }, angelegt);
            var punkt = Neu(new Programmpunkt { VeranstaltungId = a.Id, Art = art, Titel = name, Beginn = new(19, 0) }, angelegt);
            db.AddRange(a, punkt);
            db.AddRange(folge.Select((f, i) => Neu(new Programmfolge { ProgrammpunktId = punkt.Id, Position = i + 1, WerkId = f.Werk, Titel = f.Titel, DauerSekunden = f.Dauer, EinheitId = f.Werk is null ? null : einheit }, angelegt)));
        }

        Auffuehrung(orchester, "Serenade im Bürgersaal", Programmart.Konzert, -4, (null, "Begrüßung", 300), (radetzky.Werk.Id, null, null), (gloria.Werk.Id, null, null), (lied.Werk.Id, null, null));
        Auffuehrung(orchester, "Konzert des Blasorchesters", Programmart.Konzert, 33, (gloria.Werk.Id, null, null), (polka.Werk.Id, null, null), (null, "Pause", 1200), (radetzky.Werk.Id, null, null));
        Auffuehrung(theater, "Theaterabend: Das Rätsel der alten Mühle", Programmart.Vorstellung, 47, (muehle.Werk.Id, null, null));
        Auffuehrung(theater, "Zusatzvorstellung: Das Rätsel der alten Mühle", Programmart.Vorstellung, 54, (muehle.Werk.Id, null, null));

        // Der Vertrag erlaubt nur eine Vorstellung, die Zusatzvorstellung ist nicht gedeckt
        var recht = Neu(new Auffuehrungsrecht { WerkId = muehle.Werk.Id, OrganisationId = verlag.Id, Von = tag.AddDays(30), Bis = tag.AddDays(120), HoechstensVorstellungen = 1, Abgabesatz = 10, MindestbetragCent = 8000, Vertragsnummer = "TA-117" }, einstudiert);
        db.Add(recht);
        foreach (var (nach, tage) in new[] { (Rechtestand.Angefragt, -85), (Rechtestand.Erteilt, -60) })
        {
            var schritt = new Rechteschritt { AuffuehrungsrechtId = recht.Id, Nach = nach, Am = tag.AddDays(tage) };
            schritt.Durch(V(db, "Stand des Aufführungsrechts geändert", Zeitpunkt(tag.AddDays(tage)), jonas));
            db.Add(schritt);
        }
    }

    /// <summary>Wöchentliche Proben, Zweitbesetzungen und wer bei welchem Abschnitt gebraucht wird: beim Theater nach Akten, beim Orchester mit einer Satzprobe (UC-704, UC-705).</summary>
    private static void Probenplan(Datenbank db, DateOnly tag, Guid orchester, Guid theater, Guid ute, Dictionary<string, Guid> p, Guid raum, Dictionary<string, Guid> stimmen, Dictionary<string, Guid> rollen)
    {
        var v = V(db, "Probenplan eingetragen", Zeitpunkt(tag.AddDays(-20)), p["Sophie"]);
        void Besetzt(Guid posten, Guid person, Besetzungsart art) => db.Add(Neu(new Domain.Termine.Besetzung { BesetzungspostenId = posten, PersonId = person, Art = art }, v));
        Besetzt(rollen["Müllerin"], p["Clara"], Besetzungsart.Zweitbesetzung);
        Besetzt(rollen["Bürgermeister"], p["Jan"], Besetzungsart.KannUebernehmen);
        Besetzt(stimmen["Trompete 2"], p["Jan"], Besetzungsart.KannUebernehmen);

        var abschnitte = db.Set<Probenabschnitt>().Local.Where(a => a.EinheitId == orchester || a.EinheitId == theater).ToList();
        Probenabschnitt Abschnitt(string titel) => abschnitte.Single(a => a.Titel == titel);
        void Braucht(string titel, Dictionary<string, Guid> posten, params string[] namen) => db.AddRange(namen.Select(n => Neu(new Abschnittsposten { ProbenabschnittId = Abschnitt(titel).Id, BesetzungspostenId = posten[n] }, v)));
        Braucht("1. Akt", rollen, "Müllerin", "Bürgermeister", "Kind", "Souffleuse");
        Braucht("2. Akt", rollen, "Müllerin", "Fremder", "Magd", "Souffleuse");
        Braucht("Satzprobe Blech", stimmen, "Trompete 1", "Trompete 2", "Horn", "Posaune", "Tuba");

        // Der Wochentag folgt dem Turniertag, damit immer Proben bevorstehen
        void Proben(Guid einheit, int inTagen, TimeOnly von, TimeOnly bis, Guid wer, params string[][] plan)
        {
            var erste = tag.AddDays(inTagen);
            var r = new Regeltermin { EinheitId = einheit };
            var eingetragen = V(db, "Regeltermin angelegt", Zeitpunkt(tag.AddDays(-80)), wer);
            db.AddRange(r, Zeitachse.Erfassen(new Regelterminangaben { RegelterminId = r.Id, Wochentag = Terminplan.Tag(erste), Beginn = von, Ende = bis, RaumId = raum }, tag.AddDays(-80), null, eingetragen));
            foreach (var (titel, woche) in plan.Select((t, i) => (t, i)))
            {
                var termin = Neu(new Gruppentermin { RegelterminId = r.Id, Datum = erste.AddDays(7 * woche) }, v);
                db.Add(termin);
                db.AddRange(titel.Select(t => Neu(new Terminabschnitt { GruppenterminId = termin.Id, ProbenabschnittId = Abschnitt(t).Id }, v)));
            }
        }

        Proben(theater, 2, new(19, 0), new(21, 0), p["Sophie"], ["1. Akt"], ["2. Akt"], ["1. Akt", "2. Akt", "Verbeugung"]);
        Proben(orchester, 1, new(19, 30), new(21, 30), ute, ["Satzprobe Blech"]);
    }
}
