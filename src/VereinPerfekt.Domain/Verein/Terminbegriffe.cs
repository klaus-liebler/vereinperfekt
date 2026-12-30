using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Verein;

/// <summary>
/// Welche Wörter in einer Einheit an einem Tag gelten (FA-235, FA-237); die einzige Stelle, die das auflöst. Regelmäßige Termine: eigene Bezeichnung, sonst die der eigenen Prägung, dann ebenso
/// die übergeordneten Einheiten, der Verein und zuletzt seine Grundart. Alles andere (Stimmen, Stücke …) folgt der Prägung. Rechnet auf einmal geladenen Versionen, also ohne Abfrage je Zeile.
/// </summary>
/// <param name="einheiten">Alle aktuellen (nicht ersetzten) Versionen, auch frühere und geplante.</param>
/// <param name="einstellungen">Ebenso; nur die Vereinsart zählt.</param>
public sealed class Terminbegriffe(IEnumerable<Einheitsangaben> einheiten, IEnumerable<Vereinseinstellung> einstellungen)
{
    private readonly Dictionary<Guid, List<Einheitsangaben>> je = einheiten.GroupBy(e => e.EinheitId).ToDictionary(g => g.Key, g => g.OrderBy(e => e.GueltigVon).ToList());
    private readonly List<Vereinseinstellung> profile = [.. einstellungen.OrderBy(e => e.GueltigVon)];

    /// <summary>Bezeichnung des Vereins, für alles, was mehrere Einheiten betrifft.</summary>
    public Terminbegriff Verein(DateOnly tag)
    {
        var verein = je.Values.Select(v => Stand(v, tag)).FirstOrDefault(e => e?.Art == Einheitsart.Verein);
        return verein?.Termin ?? Profilvorlage.Fuer(Grundart(tag)).Termin;
    }

    private Vereinsart Grundart(DateOnly tag) => Stand(profile, tag)?.Art ?? Vereinsart.Sport;

    /// <summary>Was die Einheit selbst festlegt, als eigene Bezeichnung oder über ihre Prägung.</summary>
    private static Terminbegriff? Eigene(Einheitsangaben e) => e.Termin ?? (e.Praegung is { } p ? Profilvorlage.Fuer(p).Termin : null);

    /// <summary>Alle Begriffe einer Einheit am Tag des Termins, samt Bezeichnung der regelmäßigen Termine. Nur Wörter; Regeln und Altersgrenzen stehen im <see cref="Vereinsprofil"/>.</summary>
    public Profilvorlage Vorlage(Guid einheit, DateOnly tag) =>
        Profilvorlage.Fuer(Aufwaerts(einheit, tag).Select(e => e.Praegung).FirstOrDefault(p => p is not null) ?? Grundart(tag)) with { Termin = Fuer(einheit, tag) };

    /// <summary>Bezeichnung einer Einheit am Tag des Termins.</summary>
    public Terminbegriff Fuer(Guid einheit, DateOnly tag) => Aufwaerts(einheit, tag).Select(Eigene).FirstOrDefault(t => t is not null) ?? Verein(tag);

    /// <summary>Die Einheit und alles darüber; ein Kreis endet, wo er sich schließt.</summary>
    private IEnumerable<Einheitsangaben> Aufwaerts(Guid einheit, DateOnly tag)
    {
        var besucht = new HashSet<Guid>();
        for (Guid? id = einheit; id is { } e && besucht.Add(e) && je.TryGetValue(e, out var versionen);)
        {
            var angaben = Stand(versionen, tag)!;
            yield return angaben;
            id = angaben.UebergeordneteEinheitId;
        }
    }

    /// <summary>Die gemeinsame Bezeichnung mehrerer Einheiten; sind sie verschieden oder ist keine dabei, die des Vereins. Verein und Gremien zählen nicht mit.</summary>
    public Terminbegriff Gemeinsam(IEnumerable<Guid> mehrere, DateOnly tag)
    {
        ArgumentNullException.ThrowIfNull(mehrere);
        var begriffe = mehrere.Where(e => je.TryGetValue(e, out var v) && Stand(v, tag)!.Art is not (Einheitsart.Verein or Einheitsart.Gremium)).Select(e => Fuer(e, tag)).Distinct().Take(2).ToList();
        return begriffe.Count == 1 ? begriffe[0] : Verein(tag);
    }

    /// <summary>Alle Bezeichnungen, die an dem Tag im Verein vorkommen, z. B. für die Suche.</summary>
    public IReadOnlyList<Terminbegriff> Alle(DateOnly tag) =>
        [.. je.Values.SelectMany(v => v).Where(e => e.GiltAm(tag)).Select(Eigene).OfType<Terminbegriff>().Prepend(Verein(tag)).Distinct()];

    /// <summary>Gilt an dem Tag nichts, dann die erste spätere oder die letzte frühere Version: Eine Gruppe, die erst beginnt, heißt vorher schon so.</summary>
    private static T? Stand<T>(List<T> versionen, DateOnly tag) where T : BitemporaleVersion =>
        versionen.FirstOrDefault(v => v.GiltAm(tag)) ?? versionen.FirstOrDefault(v => v.GueltigVon > tag) ?? versionen.LastOrDefault();
}
