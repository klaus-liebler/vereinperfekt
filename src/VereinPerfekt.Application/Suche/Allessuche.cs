using System.ComponentModel;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Auswaerts;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Fundbuero;
using VereinPerfekt.Application.Inventar;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Application.Shop;
using VereinPerfekt.Application.Sponsoring;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using CorePerfect.Suche;

namespace VereinPerfekt.Application.Suche;

/// <summary>Was die Alles-Suche findet (Q-05); die Beschriftung ist die Überschrift der Gruppe.</summary>
public enum Suchart
{
    [Description("Personen")]
    Person,
    [Description("Gruppen")]
    Gruppe,
    [Description("Meine Termine")]
    Termin,
    [Description("Veranstaltungen")]
    Veranstaltung,
    [Description("Turniere")]
    Turnier,
    [Description("Auswärtsturniere")]
    Auswaertsturnier,
    [Description("Liga und Ergebnisse")]
    Fremdwettbewerb,
    [Description("Beschlüsse")]
    Beschluss,
    [Description("Satzung und Ordnungen")]
    Ordnung,
    [Description("Dateien")]
    Datei,
    [Description("Umfragen")]
    Umfrage,
    [Description("Aufgaben")]
    Aufgabe,
    [Description("Offene Rechnungen")]
    Rechnung,
    [Description("Repertoire")]
    Werk,
    [Description("Inventar")]
    Inventar,
    [Description("Shop")]
    Artikel,
    [Description("Sponsoren")]
    Sponsor,
    [Description("Spendenaktionen")]
    Spendenaktion,
    [Description("Fördermittel")]
    Foerderung,
    [Description("Fundsachen")]
    Fundsache,
    [Description("Räume und Plätze")]
    Raum,
}

/// <param name="Zusatz">Zur Unterscheidung gleicher Titel, z. B. Anschrift oder Datum.</param>
/// <param name="Ziel">Adresse der Seite, relativ.</param>
/// <param name="Bewertung">0 bis 100, gleicher Maßstab wie die Befehlssuche.</param>
public sealed record Suchtreffer(string Titel, string? Zusatz, string Ziel, int Bewertung);

/// <param name="Anzahl">Alle Treffer, die die Person lesen darf, auch die nicht mitgelieferten.</param>
public sealed record Suchgruppe(Suchart Art, int Anzahl, IReadOnlyList<Suchtreffer> Treffer);

/// <summary>
/// Alles-Suche (Q-05, FA-205): ein Suchtext, alle Datenarten. Sie liest nur über die Listen der Fachdienste, also genau das, was die Person dort
/// auch sähe; wo ein Recht fehlt, gibt es weder Treffer noch eine Anzahl. Teilhabeprofile, Nachrichten, Spenden einzelner Personen und Beträge
/// sind bewusst nicht dabei.
/// </summary>
public sealed class Allessuche(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, MitgliederDienst mitglieder, HeuteDienst heute, VeranstaltungsDienst veranstaltungen,
    AuswaertsDienst auswaerts, BeschlussDienst beschluesse, OrdnungsDienst ordnungen, AufgabenDienst aufgaben, ZahlungsDienst zahlungen,
    InventarDienst inventar, ShopDienst shop, SponsorDienst sponsoren, KampagnenDienst kampagnen, FoerderDienst foerderung, FundbueroDienst fundbuero, RaumDienst raeume, Fremdergebnisse.FremdergebnisDienst ergebnisse, Ablage.AblageDienst ablage, Umfragen.UmfrageDienst umfragen, Repertoire.WerkDienst werke)
{
    public const int JeGruppe = 5, Hoechstens = 100, Mindestlaenge = 2, Hoechstlaenge = 100, Terminvorschau = 90;

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    /// <param name="nur">Nur diese Art, dafür bis zu <see cref="Hoechstens"/> Treffer („mehr Treffer“).</param>
    public async Task<IReadOnlyList<Suchgruppe>> SuchenAsync(string? text, Suchart? nur = null, CancellationToken abbruch = default)
    {
        var ich = ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
        text = text?.Trim() ?? string.Empty;
        var suche = new Suchanfrage(text);
        if (text.Length is < Mindestlaenge or > Hoechstlaenge || suche.Leer)
        {
            return [];
        }

        var gruppen = new List<Suchgruppe>();
        foreach (var art in nur is { } n ? [n] : Enum.GetValues<Suchart>())
        {
            IReadOnlyList<Fund> funde;
            try
            {
                funde = await LesenAsync(art, ich, text, suche, abbruch);
            }
            catch (FachlicherFehler)
            {
                continue;   // kein Leserecht: als gäbe es die Datenart nicht
            }

            var treffer = funde.Select(f => new Suchtreffer(f.Titel, f.Zusatz, f.Ziel, f.Sicher ?? suche.Bewerten(f.Titel, $"{f.Zusatz} {f.Auch}")))
                .Where(t => t.Bewertung > 0).OrderByDescending(t => t.Bewertung).ToList();   // gleich gut: Reihenfolge des Fachdienstes
            if (treffer.Count > 0)
            {
                gruppen.Add(new(art, treffer.Count, await ErgaenztAsync(art, treffer.Take(nur is null ? JeGruppe : Hoechstens).ToList(), abbruch)));
            }
        }

        return gruppen.OrderByDescending(g => g.Treffer[0].Bewertung).ThenBy(g => g.Art).ToList();
    }

    /// <param name="Auch">Wird durchsucht, aber nicht gezeigt.</param>
    /// <param name="Sicher">Der Fachdienst hat selbst gesucht; seine Bewertung gilt.</param>
    private sealed record Fund(string Titel, string? Zusatz, string Ziel, string? Auch = null, int? Sicher = null);

    private async Task<IReadOnlyList<Fund>> LesenAsync(Suchart art, Guid ich, string text, Suchanfrage suche, CancellationToken abbruch) => art switch
    {
        Suchart.Person => (await mitglieder.ListeAsync(Heute, abbruch: abbruch))
            .Select(m => new Fund(m.Anzeigename, Reihe([m.Nummer is { } nr ? $"Nr. {nr}" : null, .. m.Einheiten]), $"personen/{m.PersonId}", m.Sortiername)).ToList(),
        Suchart.Gruppe => (await mitglieder.EinheitenAsync(Heute, abbruch)).Where(e => e.Art is Einheitsart.Abteilung or Einheitsart.Gruppe or Einheitsart.Ensemble)
            .Select(e => new Fund(e.Name, Anzeige.Text(e.Art), $"regeltermin?gruppe={e.EinheitId}")).ToList(),
        Suchart.Termin => (await heute.TermineAsync(ich, Heute, Heute.AddDays(Terminvorschau), abbruch)).Where(t => t.Art is Terminart.Training or Terminart.Schicht)
            .OrderBy(t => t.Datum).ThenBy(t => t.Beginn).DistinctBy(t => (t.Art, t.Titel, t.Mannschaft))   // vom wöchentlichen Training nur das nächste
            .Select(t => new Fund(t.Titel, Reihe([t.Mannschaft, Tag(t.Datum), t.Ort]), t.Link)).ToList(),
        Suchart.Veranstaltung => await VeranstaltungenAsync(abbruch),
        Suchart.Turnier => (await (from t in db.Q<Turnier>() join v in db.Q<Veranstaltung>() on t.VeranstaltungId equals v.Id orderby v.ErsterTag.AddDays(t.Tagversatz) descending
                                   select new { t.Id, v.Name, Datum = v.ErsterTag.AddDays(t.Tagversatz), Ort = t.Ort ?? v.Ort }).ToListAsync(abbruch))   // Turniere sind öffentlich
            .Select(t => new Fund(t.Name, Reihe([Tag(t.Datum), t.Ort]), $"turniere/{t.Id}")).ToList(),
        Suchart.Auswaertsturnier => (await auswaerts.ListeAsync(abbruch)).Select(a => new Fund(a.Name, Reihe([Tag(a.Datum), a.Mannschaft, a.Veranstalter]), $"auswaerts/{a.Id}")).ToList(),
        Suchart.Fremdwettbewerb => (await ergebnisse.ListeAsync(abbruch)).Select(w => new Fund(w.Bezeichnung, w.Mannschaft, $"ergebnisse/{w.Id}")).ToList(),
        Suchart.Beschluss => (await beschluesse.LageAsync(abbruch: abbruch)).Beschluesse
            .Select(b => new Fund(b.Text, Reihe([Tag(b.Datum), b.Einheit, b.Vertraulich is null ? null : "vertraulich"]), $"beschluesse#beschluss-{b.Id}")).ToList(),
        Suchart.Ordnung => await OrdnungenAsync(text, suche, abbruch),
        Suchart.Datei => (await ablage.SuchenAsync(text, abbruch))!.Select(d => new Fund(d.Name, Reihe([d.Pfad, d.Ausschnitt]), $"ablage?ordner={d.Ordner}", Sicher: d.Ausschnitt is null ? null : Math.Max(50, suche.Bewerten(d.Name)))).ToList(),
        Suchart.Umfrage => (await umfragen.UmfragenAsync(abbruch)).Zeilen.Select(u => new Fund(u.Titel, Reihe([u.Kreis, u.Beendet ? "beendet" : $"bis {Tag(u.Frist)}"]), $"umfragen/{u.Id}")).ToList(),
        Suchart.Aufgabe => await AufgabenAsync(abbruch),
        Suchart.Rechnung => (await zahlungen.ForderungenAsync(abbruch: abbruch))
            .Select(f => new Fund($"Rechnung {f.Nummer}", Reihe([f.Zahler, $"fällig {Tag(f.Faellig)}"]), f.ZahlerPersonId is { } p ? $"finanzen/person/{p}" : "finanzen/offen")).ToList(),
        Suchart.Werk => (await werke.KurzlisteAsync(abbruch)).Select(w => new Fund(w.Titel, Reihe([w.Untertitel, w.Urheber]), $"repertoire/{w.Id}", Domain.Repertoire.Werkbegriffe.Fuer(w.Art).Werk)).ToList(),
        Suchart.Inventar => (await inventar.AnsichtAsync(abbruch)).Stuecke
            .Select(s => new Fund(s.Stueck.Bezeichnung, Reihe([s.Nummer, s.Stueck.Modell, s.Ort]), $"inventar/{s.Stueck.Id}", $"{s.Stueck.Nummer} {Anzeige.Text(s.Stueck.Kategorie)} {s.Stueck.Text}")).ToList(),
        Suchart.Artikel => await ArtikelAsync(abbruch),
        Suchart.Sponsor => (await sponsoren.ListeAsync(abbruch)).Select(s => new Fund(s.Name, s.Ort, $"sponsoren/{s.Id}")).ToList(),
        Suchart.Spendenaktion => (await kampagnen.ListeAsync(abbruch)).Select(k => new Fund(k.Angaben.Bezeichnung, $"Kennwort {k.Angaben.Kennwort}", "spendenaktionen")).ToList(),
        Suchart.Foerderung => (await foerderung.ListeAsync(abbruch)).Select(f => new Fund(f.Bezeichnung, Reihe([f.Geber, Anzeige.Text(f.Stand)]), $"foerderung/{f.Id}")).ToList(),
        Suchart.Fundsache => (await fundbuero.AnsichtAsync(abbruch)).Offen
            .Select(f => new Fund(f.Beschreibung ?? Anzeige.Text(f.Kategorie), Reihe([f.Fundort, Tag(DateOnly.FromDateTime(Vereinszeit.Lokal(f.GefundenAm)))]), "fundbuero", Anzeige.Text(f.Kategorie))).ToList(),
        Suchart.Raum => (await raeume.ListeAsync(abbruch)).Select(r => new Fund(r.Pfad, r.Adresse, $"raeume/{r.Id}")).ToList(),
        _ => throw new ArgumentOutOfRangeException(nameof(art), art, null),
    };

    private async Task<IReadOnlyList<Fund>> VeranstaltungenAsync(CancellationToken abbruch)
    {
        var l = await veranstaltungen.ListeAsync(abbruch);
        return l.Kommende.Concat(l.Vergangene).Select(v => new Fund(v.Name, Reihe([Tag(v.Datum), string.Join(", ", v.Programm), v.Einheit, v.Ort, v.Abgesagt ? "abgesagt" : null]), $"veranstaltungen/{v.Id}")).ToList();
    }

    /// <summary>Zuerst die Ordnungen nach Namen, dann Abschnitte, in denen der Text vorkommt.</summary>
    private async Task<IReadOnlyList<Fund>> OrdnungenAsync(string text, Suchanfrage suche, CancellationToken abbruch)
    {
        var namen = (await ordnungen.ListeAsync(abbruch)).Select(o => new Fund(o.Name, Anzeige.Text(o.Art), $"ordnungen/{o.Id}"));
        return namen.Concat((await ordnungen.SuchenAsync(text, abbruch)).Select(t => new Fund(t.Titel, t.Ordnung, $"ordnungen/{t.OrdnungId}", Sicher: Math.Max(50, suche.Bewerten(t.Titel))))).ToList();
    }

    private async Task<IReadOnlyList<Fund>> AufgabenAsync(CancellationToken abbruch)
    {
        var korb = await aufgaben.KorbAsync(abbruch);
        return korb.Meine.Concat(korb.Koerbe).Concat(korb.Vergeben).DistinctBy(a => a.Id)
            .Select(a => new Fund(a.Angaben.Text, Reihe([a.Veranstaltung, a.Frist is { } f ? $"bis {Tag(f)}" : null, a.Erledigt ? "erledigt" : null]), "aufgaben")).ToList();
    }

    /// <summary>Wer den Shop pflegt, findet auch Entwürfe; alle anderen, was veröffentlicht ist.</summary>
    private async Task<IReadOnlyList<Fund>> ArtikelAsync(CancellationToken abbruch)
    {
        var pflegt = (await shop.DarfAsync(abbruch)).Erlaubt;
        return (await ShopDienst.ArtikelAsync(db, nurOeffentlich: !pflegt, abbruch))
            .Select(a => new Fund(a.Name, pflegt && !a.Veroeffentlicht ? "Entwurf" : null, pflegt ? $"shop/verwaltung/{a.Id}" : "shop", a.Text)).ToList();
    }

    /// <summary>Anschriften nur für die gezeigten Personen; wer die Liste lesen darf, sieht sie auch in der Akte.</summary>
    private async Task<IReadOnlyList<Suchtreffer>> ErgaenztAsync(Suchart art, List<Suchtreffer> treffer, CancellationToken abbruch)
    {
        if (art != Suchart.Person)
        {
            return treffer;
        }

        static Guid Person(Suchtreffer t) => Guid.Parse(t.Ziel["personen/".Length..], CultureInfo.InvariantCulture);
        var anschriften = await Briefe.AnschriftenAsync(db, Heute, treffer.Select(Person).ToList(), abbruch);
        return treffer.Select(t => anschriften.TryGetValue(Person(t), out var a) ? t with { Zusatz = Reihe([$"{a.Strasse}, {a.Ort}", t.Zusatz]) } : t).ToList();
    }

    private static string Tag(DateOnly tag) => tag.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    private static string? Reihe(IEnumerable<string?> teile) => string.Join(" · ", teile.Where(t => !string.IsNullOrWhiteSpace(t))) is { Length: > 0 } s ? s : null;
}
