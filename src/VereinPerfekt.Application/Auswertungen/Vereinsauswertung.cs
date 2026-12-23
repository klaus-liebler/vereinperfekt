using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using CorePerfect.Auswertung;

namespace VereinPerfekt.Application.Auswertungen;

/// <summary>
/// Kennzahlen des Vereins für den Baustein <c>CorePerfect.Auswertung</c> (FA-1704). Rechte wie im <see cref="MitgliederDienst"/>: Wer den Verein nicht
/// verwaltet, bekommt einen leeren Katalog. Eine neue Kennzahl braucht nur einen Eintrag im Katalog und ihre Abfrage.
/// </summary>
public sealed class Vereinsauswertung(Datenbank db, TimeProvider zeit, MitgliederDienst mitglieder) : IAuswertungsquelle
{
    public const string Mitglieder = "mitglieder";
    public const string Eintritte = "eintritte";
    public const string Austritte = "austritte";
    public const string Beteiligung = "beteiligung";
    public const string Helferstunden = "helferstunden";

    public const string Abteilung = "abteilung";
    public const string Gruppe = "gruppe";
    public const string Alter = "altersgruppe";
    public const string Geschlechter = "geschlecht";
    public const string Status = "status";

    private static readonly string[] Person = [Alter, Geschlechter];
    private static readonly string[] Zeit = [Zeitdimension.Monat, Zeitdimension.Jahr];

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    public async Task<Auswertungskatalog> KatalogAsync(CancellationToken abbruch = default)
    {
        if (!(await mitglieder.DarfVerwaltenAsync(abbruch)).Erlaubt)
        {
            return new([], []);
        }

        var einheiten = await db.Gueltig<Einheitsangaben>(Heute).AsNoTracking().ToListAsync(abbruch);
        List<string> Namen(Func<Einheitsangaben, bool> welche) => [.. einheiten.Where(welche).Select(e => e.Name).Distinct().Order(StringComparer.CurrentCulture)];

        // Die Mitgliederliste zeigt der Verwaltung jede Person einzeln, Anwesenheit und Arbeitsstunden aller nicht
        return new(
            [
                new(Mitglieder, "Mitglieder", "Personen", "Bestand an einem Tag. Wer in mehreren Abteilungen ist, zählt in jeder, in der Summe einmal.", Zusammenfassung.Personen,
                    [Abteilung, .. Person, Status], Stichtag: true, EinzelnSichtbar: true),
                new(Eintritte, "Eintritte", "Personen", "Wer in den Verein eingetreten ist; ein Wechsel des Status zählt nicht.", Zusammenfassung.Personen,
                    [Zeitdimension.Monat, Zeitdimension.Jahr, Abteilung, .. Person], EinzelnSichtbar: true),
                new(Austritte, "Austritte", "Personen", "Wer den Verein verlassen hat, am letzten Tag der Mitgliedschaft.", Zusammenfassung.Personen,
                    [Zeitdimension.Monat, Zeitdimension.Jahr, Abteilung, .. Person], EinzelnSichtbar: true),
                new(Beteiligung, "Beteiligung an Training und Proben", "Prozent", "Anteil der Anwesenden an allen Erfassten, um Zeiten und Gruppen zu planen. Reicht so weit zurück wie die Aufbewahrungsfrist.",
                    Zusammenfassung.Mittel, [Gruppe, .. Zeit, Zeitdimension.Wochentag, .. Person]),
                new(Helferstunden, "Geleistete Arbeitsstunden", "Stunden", "Bestätigte Schichten und Gutschriften, um Arbeitseinsätze zu planen.", Zusammenfassung.Summe, [.. Zeit, .. Person]),
            ],
            [
                new(Abteilung, "Abteilung", Namen(IstAbteilung), WerteVertraulich: true),
                new(Gruppe, "Gruppe", Namen(e => e.Art != Einheitsart.Verein), WerteVertraulich: true),
                new(Alter, "Altersgruppe", Texte<Altersgruppe>()),
                new(Geschlechter, "Geschlecht", [.. Texte<Geschlecht>().Where(t => t != Auswertungsrechner.OhneAngabe)]),
                new(Status, "Status", Texte<Mitgliedsstatus>()),
            ]);
    }

    public async Task<IReadOnlyList<Fakt>> FaktenAsync(Kennzahl kennzahl, DateOnly von, DateOnly bis, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(kennzahl);
        (await mitglieder.DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var kerne = (await db.Q<Personenkern>().AsNoTracking().Where(k => k.ErsetztDurchId == null).ToListAsync(abbruch)).ToLookup(k => k.PersonId);
        return kennzahl.Schluessel switch
        {
            Mitglieder or Eintritte or Austritte => await MitgliedschaftenAsync(kennzahl.Schluessel, von, bis, kerne, abbruch),
            Beteiligung => await BeteiligungAsync(von, bis, kerne, abbruch),
            Helferstunden => await StundenAsync(von, bis, kerne, abbruch),
            _ => throw new ArgumentOutOfRangeException(nameof(kennzahl)),
        };
    }

    private static bool IstAbteilung(Einheitsangaben e) => e.Art is Einheitsart.Abteilung or Einheitsart.Ensemble;

    private static List<string> Texte<T>() where T : struct, Enum => [.. Enum.GetValues<T>().Select(w => Anzeige.Text(w))];

    /// <summary>Alter und Geschlecht am Tag des Sachverhalts.</summary>
    private static Dictionary<string, string> Merkmale(ILookup<Guid, Personenkern> kerne, Guid person, DateOnly tag)
    {
        var merkmale = new Dictionary<string, string>();
        if ((kerne[person].FirstOrDefault(k => k.GiltAm(tag)) ?? kerne[person].MaxBy(k => k.GueltigVon)) is { } kern)
        {
            merkmale[Alter] = Anzeige.Text(Altersgruppen.Von(Lebensalter.Alter(kern.Geburtsdatum, tag)));
            merkmale[Geschlechter] = Anzeige.Text(kern.Geschlecht);
        }

        return merkmale;
    }

    private async Task<List<Fakt>> MitgliedschaftenAsync(string kennzahl, DateOnly von, DateOnly bis, ILookup<Guid, Personenkern> kerne, CancellationToken abbruch)
    {
        var einheiten = await db.Q<Einheitsangaben>().AsNoTracking().Where(e => e.ErsetztDurchId == null).ToListAsync(abbruch);
        var vereine = einheiten.Where(e => e.Art == Einheitsart.Verein).Select(e => e.EinheitId).ToHashSet();
        var abteilungen = einheiten.Where(IstAbteilung).ToLookup(e => e.EinheitId);
        var zeiten = await db.Q<Mitgliedschaft>().AsNoTracking().Where(m => m.ErsetztDurchId == null).ToListAsync(abbruch);
        var imVerein = zeiten.Where(m => vereine.Contains(m.EinheitId)).ToList();
        var inAbteilung = zeiten.Where(m => abteilungen.Contains(m.EinheitId)).ToLookup(m => m.PersonId);

        // Schließt eine Version lückenlos an, hat nur der Status gewechselt. „Gültig bis“ ist der erste Tag danach.
        var anfaenge = imVerein.Select(m => (m.PersonId, m.GueltigVon)).ToHashSet();
        var enden = imVerein.Where(m => m.GueltigBis is not null).Select(m => (m.PersonId, m.GueltigBis!.Value)).ToHashSet();
        var treffer = kennzahl switch
        {
            Mitglieder => imVerein.Where(m => m.GiltAm(bis)).Select(m => (m.PersonId, Tag: bis, m.Status)),
            Eintritte => imVerein.Where(m => m.GueltigVon >= von && m.GueltigVon <= bis && !enden.Contains((m.PersonId, m.GueltigVon))).Select(m => (m.PersonId, Tag: m.GueltigVon, m.Status)),
            _ => imVerein.Where(m => m.GueltigBis is { } ende && ende.AddDays(-1) >= von && ende.AddDays(-1) <= bis && !anfaenge.Contains((m.PersonId, ende)))
                .Select(m => (m.PersonId, Tag: m.GueltigBis!.Value.AddDays(-1), m.Status)),
        };
        var fakten = new List<Fakt>();
        foreach (var (person, tag, status) in treffer)
        {
            var merkmale = Merkmale(kerne, person, tag);
            merkmale[Status] = Anzeige.Text(status);
            var namen = inAbteilung[person].Where(m => m.GiltAm(tag))
                .Select(m => (abteilungen[m.EinheitId].FirstOrDefault(e => e.GiltAm(Heute)) ?? abteilungen[m.EinheitId].MaxBy(e => e.GueltigVon)!).Name).Distinct().ToList();
            fakten.AddRange(namen.Count == 0 ? [new(person.ToString("N"), tag, merkmale)]
                : namen.Select(n => new Fakt(person.ToString("N"), tag, new Dictionary<string, string>(merkmale) { [Abteilung] = n })));
        }

        return fakten;
    }

    private async Task<List<Fakt>> BeteiligungAsync(DateOnly von, DateOnly bis, ILookup<Guid, Personenkern> kerne, CancellationToken abbruch)
    {
        var zeilen = await (from a in db.Q<Anwesenheit>()
                            join g in db.Q<Gruppentermin>() on a.GruppenterminId equals g.Id
                            join r in db.Q<Regeltermin>() on g.RegelterminId equals r.Id into rs
                            from r in rs.DefaultIfEmpty()
                            let tag = g.NeuesDatum ?? g.Datum
                            where a.Rolle == Anwesenheitsrolle.Teilnehmend && tag >= von && tag <= bis
                            select new { Einheit = g.EinheitId ?? r!.EinheitId, Tag = tag, a.PersonId, Da = a.Stand == Anwesenheitsstand.Anwesend }).ToListAsync(abbruch);
        var namen = await db.Gueltig<Einheitsangaben>(Heute).AsNoTracking().ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);
        return [.. zeilen.Select(z => new Fakt(z.PersonId.ToString("N"), z.Tag,
            new Dictionary<string, string>(Merkmale(kerne, z.PersonId, z.Tag)) { [Gruppe] = namen.GetValueOrDefault(z.Einheit, "frühere Gruppe") }, z.Da ? 100 : 0))];
    }

    private async Task<List<Fakt>> StundenAsync(DateOnly von, DateOnly bis, ILookup<Guid, Personenkern> kerne, CancellationToken abbruch)
    {
        var schichten = await (from z in db.Q<Schichtzusage>()
                               join s in db.Q<Schicht>() on z.SchichtId equals s.Id
                               join v in db.Q<Veranstaltung>() on s.VeranstaltungId equals v.Id
                               where z.BeendetDurchId == null && z.GeleisteteMinuten > 0 && v.Datum >= von && v.Datum <= bis
                               select new { z.PersonId, v.Datum, Minuten = z.GeleisteteMinuten!.Value }).ToListAsync(abbruch);
        var gutschriften = await db.Q<Stundengutschrift>().Where(g => g.BeendetDurchId == null && g.Datum >= von && g.Datum <= bis)
            .Select(g => new { g.PersonId, g.Datum, g.Minuten }).ToListAsync(abbruch);
        return [.. schichten.Concat(gutschriften).Select(x => new Fakt(x.PersonId.ToString("N"), x.Datum, Merkmale(kerne, x.PersonId, x.Datum), x.Minuten / 60m))];
    }
}
