using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Inventar;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Domain.Instandhaltung;
using VereinPerfekt.Domain.Inventar;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;
using CorePerfect.Ressourcen;

namespace VereinPerfekt.Application.Instandhaltung;

/// <summary>Wer für welchen Raum und welchen Gegenstand zuständig ist (UC-1607), einmal geladen für beliebig viele Objekte.</summary>
internal sealed class Betreuungen
{
    private static readonly Rolle[] Rueckfall = [Rolle.Geschaeftsfuehrung, Rolle.Vorstand];

    private readonly List<Betreuung> eintraege;
    private readonly ILookup<Rolle, Guid> rollen;
    private readonly Dictionary<Guid, Raumangaben> raeume;
    private readonly Raumbaum baum;
    private readonly Dictionary<Guid, Inventarkategorie> stuecke;

    private Betreuungen(List<Betreuung> eintraege, ILookup<Rolle, Guid> rollen, Dictionary<Guid, Raumangaben> raeume, Dictionary<Guid, Inventarkategorie> stuecke)
    {
        (this.eintraege, this.rollen, this.raeume, this.stuecke) = (eintraege, rollen, raeume, stuecke);
        baum = new(raeume.ToDictionary(r => r.Key, r => r.Value.UebergeordneterRaumId));
    }

    public static async Task<Betreuungen> LadenAsync(Datenbank db, DateOnly heute, CancellationToken abbruch) => new(
        await db.Q<Betreuung>().AsNoTracking().Where(b => b.BeendetDurchId == null).ToListAsync(abbruch),
        (await db.Gueltig<Funktion>(heute).Select(f => new { f.Rolle, f.PersonId }).ToListAsync(abbruch)).ToLookup(f => f.Rolle, f => f.PersonId),
        await db.Gueltig<Raumangaben>(heute).ToDictionaryAsync(r => r.RaumId, abbruch),
        await db.Q<Inventarstueck>().ToDictionaryAsync(s => s.Id, s => s.Kategorie, abbruch));

    /// <summary>Eigene Einträge am Raum, dann am Ganzen, dann an der Raumart; beim Gegenstand am Stück, dann an der Kategorie. Zuletzt die Rolle, sonst Geschäftsführung und Vorstand.</summary>
    public IReadOnlyCollection<Guid> Fuer(Ziel z) => Zustaendigkeit.Erste(Eigene(z).Concat([MitRolle(z), Mit(Rueckfall)]));

    /// <summary>Bei Gefahr zusätzlich, falls die eingetragene Person gerade nicht hinsieht.</summary>
    public IReadOnlyCollection<Guid> BeiGefahr(Ziel z) => Fuer(z).Concat(MitRolle(z)).Concat(Mit(Rueckfall)).Distinct().ToList();

    /// <summary>Mängel und Prüfungen bearbeiten: wer zuständig ist und wer den ganzen Bereich pflegt.</summary>
    public bool Darf(Ziel z, Guid ich) => Mit(z.StueckId is null ? RaumDienst.Pflegend : InventarDienst.Pflegende).Contains(ich) || Fuer(z).Contains(ich);

    private IEnumerable<IReadOnlyCollection<Guid>> Eigene(Ziel z)
    {
        if (z.StueckId is { } s)
        {
            yield return Personen(b => b.InventarstueckId == s);
            yield return stuecke.TryGetValue(s, out var k) ? Personen(b => b.Kategorie == k) : [];
            yield break;
        }

        foreach (var r in baum.Aufwaerts(z.RaumId!.Value))
        {
            yield return Personen(b => b.RaumId == r);
        }

        yield return raeume.TryGetValue(z.RaumId.Value, out var a) ? Personen(b => b.Raumart == a.Art) : [];
    }

    private List<Guid> Personen(Func<Betreuung, bool> wofuer) => eintraege.Where(wofuer).Select(b => b.PersonId).Distinct().ToList();

    private List<Guid> MitRolle(Ziel z) => Mit(z.StueckId is null ? [Rolle.Objektbetreuung] : [Rolle.Geraetewart, Rolle.Objektbetreuung]);

    private List<Guid> Mit(IEnumerable<Rolle> welche) => welche.SelectMany(r => rollen[r]).Distinct().ToList();
}
