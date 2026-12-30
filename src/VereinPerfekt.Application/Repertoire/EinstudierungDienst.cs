using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Repertoire;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Repertoire;

public sealed record Einteilung(Guid WerkteilId, Guid PostenId);

/// <param name="Einstudiert">Es gibt eine bestätigte Einteilung.</param>
public sealed record Einstudiergruppe(Guid Id, string Name, bool Einstudiert);

/// <param name="Personen">Erst-, dann Zweitbesetzung.</param>
public sealed record Einstudierposten(Guid Id, string Name, IReadOnlyList<string> Personen);

/// <param name="Einteilung">Die bestätigte, sonst der Vorschlag über gleiche Namen.</param>
/// <param name="Vorschlag">Noch nicht bestätigt.</param>
/// <param name="Abschnitte">Was vom Werk im Probenplan der Gruppe steht; <c>null</c> = das ganze Werk.</param>
public sealed record Einstudieransicht(Werk Werk, string Gruppe, IReadOnlyList<Werkteil> Teile, IReadOnlyList<Einstudierposten> Posten, IReadOnlyList<Einteilung> Einteilung, bool Vorschlag, IReadOnlyList<string?> Abschnitte);

/// <summary>Welche Posten einer Gruppe welchen Teil eines Werks übernehmen (UC-2705, FA-2706). Festlegen darf, wer die Gruppe leitet.</summary>
public sealed class EinstudierungDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, TurnierDienst turniere)
{
    private DateOnly Heute => Vereinszeit.Heute(zeit);

    /// <summary>Gruppen, die man leitet, und ob sie das Werk einstudiert haben.</summary>
    public async Task<IReadOnlyList<Einstudiergruppe>> GruppenAsync(Guid werkId, CancellationToken abbruch = default)
    {
        var haben = await (from x in db.Q<Postenteil>()
                           join t in db.Q<Werkteil>() on x.WerkteilId equals t.Id
                           join p in db.Q<Besetzungsposten>() on x.BesetzungspostenId equals p.Id
                           where t.WerkId == werkId && x.BeendetDurchId == null && t.BeendetDurchId == null && p.BeendetDurchId == null
                           select p.EinheitId).Distinct().ToListAsync(abbruch);
        return (await turniere.EinheitenZumLeitenAsync(abbruch)).Where(e => e.Art is not (Einheitsart.Verein or Einheitsart.Gremium))
            .Select(e => new Einstudiergruppe(e.EinheitId, e.Name, haben.Contains(e.EinheitId))).ToList();
    }

    public async Task<Einstudieransicht> AnsichtAsync(Guid einheitId, Guid werkId, CancellationToken abbruch = default)
    {
        (await Terminplanlader.DarfLeitenAsync(turniere, einheitId, abbruch)).Sicherstellen();
        var w = await db.Q<Werk>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == werkId && x.BeendetDurchId == null, abbruch) ?? throw WerkDienst.Unbekannt();
        var gruppe = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.EinheitId == einheitId).Select(e => e.Name).FirstOrDefaultAsync(abbruch) ?? "Gruppe";
        var teile = await db.Q<Werkteil>().AsNoTracking().Where(t => t.WerkId == werkId && t.BeendetDurchId == null).OrderBy(t => t.Position).ThenBy(t => t.Name).ToListAsync(abbruch);
        var posten = await db.Q<Besetzungsposten>().Where(p => p.EinheitId == einheitId && p.BeendetDurchId == null).Select(p => new { p.Id, p.Name }).ToListAsync(abbruch);
        var ids = posten.Select(p => p.Id).ToList();
        var ganzes = await db.Q<Probenabschnitt>().Where(a => a.EinheitId == einheitId && a.WerkId == werkId && a.Titel == null && a.BeendetDurchId == null).Select(a => (Guid?)a.Id).FirstOrDefaultAsync(abbruch);
        var aktiv = await db.Gueltig<Mitgliedschaft>(Heute).Where(m => m.EinheitId == einheitId && m.Status == Mitgliedsstatus.Aktiv).Select(m => m.PersonId).ToHashSetAsync(abbruch);
        var besetzt = (await Besetzungslage.LadenAsync(db, ids, abbruch)).Fest(ganzes, ids.ToHashSet()).Where(b => aktiv.Contains(b.PersonId)).ToList();
        var namen = await Personen.Personenverbleib.NamenAsync(db, Heute, besetzt.Select(b => b.PersonId).ToList(), abbruch);
        var laufend = (await LaufendeAsync(einheitId, werkId, abbruch)).Select(x => new Einteilung(x.WerkteilId, x.BesetzungspostenId)).ToList();
        var abschnitte = await db.Q<Probenabschnitt>().Where(a => a.EinheitId == einheitId && a.WerkId == werkId && a.BeendetDurchId == null).OrderBy(a => a.Position).Select(a => a.Titel).ToListAsync(abbruch);
        return new(w, gruppe, teile,
            posten.OrderBy(p => p.Name, StringComparer.CurrentCulture).Select(p => new Einstudierposten(p.Id, p.Name, besetzt.Where(b => b.BesetzungspostenId == p.Id)
                .Select(b => (b.Art, Name: namen.GetValueOrDefault(b.PersonId, "?"))).OrderBy(b => b.Art).ThenBy(b => b.Name, StringComparer.CurrentCulture).Select(b => b.Name).ToList())).ToList(),
            laufend.Count > 0 ? laufend : Teilzuordnung.Vorschlagen(teile.Select(t => (t.Id, t.Name)), posten.Select(p => (p.Id, p.Name))).Select(v => new Einteilung(v.TeilId, v.PostenId)).ToList(),
            laufend.Count == 0, abschnitte);
    }

    /// <summary>
    /// Nimmt das ganze Werk und Abschnitte daraus in den Probenplan der Gruppe auf (UC-704). Heißt ein Abschnitt wie eine Gruppe von Teilen („1. Akt“), kommen gleich die Posten vor, die diese Teile
    /// übernehmen; sonst ist es die ganze Gruppe.
    /// </summary>
    /// <param name="titel">Je Zeile ein Abschnitt.</param>
    public async Task<NaechsteSchritte> ProbenplanAsync(Guid einheitId, Guid werkId, bool ganzesWerk, string? titel, CancellationToken abbruch = default)
    {
        (await Terminplanlader.DarfLeitenAsync(turniere, einheitId, abbruch)).Sicherstellen();
        var gewuenscht = (titel ?? "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.CurrentCultureIgnoreCase).Cast<string?>().ToList();
        if (gewuenscht.Any(s => s!.Length > 200) || gewuenscht.Count > 100 || (gewuenscht.Count == 0 && !ganzesWerk))
        {
            throw new FachlicherFehler("ABSCHNITTE", "Bitte das ganze Werk wählen oder je Zeile einen Abschnitt nennen (höchstens 200 Zeichen).");
        }

        var plan = (await Verein.VereinsprofilDienst.TerminAsync(db, einheitId, Vereinszeit.Heute(zeit), abbruch)).Plan;
        return await Repertoirespeicher.SpeichernAsync(db, ausfuehrung, zeit, "Abschnitte aus einem Werk", async vorgang =>
        {
            var w = await db.Q<Werk>().FirstOrDefaultAsync(x => x.Id == werkId && x.BeendetDurchId == null, abbruch) ?? throw WerkDienst.Unbekannt();
            var da = await db.Q<Probenabschnitt>().Where(a => a.EinheitId == einheitId && a.WerkId == werkId && a.BeendetDurchId == null).Select(a => a.Titel).ToListAsync(abbruch);
            var neu = (ganzesWerk ? gewuenscht.Prepend(null) : gewuenscht).Where(s => !da.Contains(s, StringComparer.CurrentCultureIgnoreCase)).ToList();
            var teile = await db.Q<Werkteil>().Where(t => t.WerkId == werkId && t.BeendetDurchId == null && t.Gruppe != null).ToListAsync(abbruch);
            var einteilung = await LaufendeAsync(einheitId, werkId, abbruch);
            var position = await db.Q<Probenabschnitt>().Where(a => a.EinheitId == einheitId && a.BeendetDurchId == null).MaxAsync(a => (int?)a.Position, abbruch) ?? 0;
            foreach (var s in neu)
            {
                var abschnitt = Repertoirespeicher.Anlegen(db, new Probenabschnitt { EinheitId = einheitId, WerkId = werkId, Titel = s, Position = ++position }, vorgang.Value);
                var dabei = teile.Where(t => s is not null && string.Equals(t.Gruppe, s, StringComparison.CurrentCultureIgnoreCase)).Select(t => t.Id).ToHashSet();
                foreach (var p in einteilung.Where(x => dabei.Contains(x.WerkteilId)).Select(x => x.BesetzungspostenId).Distinct())
                {
                    Repertoirespeicher.Anlegen(db, new Abschnittsposten { ProbenabschnittId = abschnitt.Id, BesetzungspostenId = p }, vorgang.Value);
                }
            }

            return NaechsteSchritte.Mit(neu.Count == 0 ? $"Das steht schon im {plan}." : $"Im {plan}: {string.Join(", ", neu.Select(s => s ?? w.Titel))}. Am einzelnen Termin wählen Sie aus, was dran ist.",
                new Folgeschritt("Termine der Gruppe", $"/regeltermin?gruppe={einheitId}", true), new Folgeschritt("Wer kommt vor?", $"/regeltermin/besetzung/{einheitId}"));
        }, abbruch);
    }

    /// <summary>Laufende Einteilung der Gruppe für das Werk; nur für die Leitung.</summary>
    public async Task<IReadOnlyList<Einteilung>> EinteilungAsync(Guid einheitId, Guid werkId, CancellationToken abbruch = default)
    {
        (await Terminplanlader.DarfLeitenAsync(turniere, einheitId, abbruch)).Sicherstellen();
        return (await LaufendeAsync(einheitId, werkId, abbruch)).Select(x => new Einteilung(x.WerkteilId, x.BesetzungspostenId)).ToList();
    }

    /// <summary>Legt die Einteilung vollständig fest: Was fehlt, endet. Eine leere Einteilung beendet die Einstudierung.</summary>
    public async Task<NaechsteSchritte> EinteilenAsync(Guid einheitId, Guid werkId, IReadOnlyCollection<Einteilung> einteilung, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(einteilung);
        (await Terminplanlader.DarfLeitenAsync(turniere, einheitId, abbruch)).Sicherstellen();
        return await Repertoirespeicher.SpeichernAsync(db, ausfuehrung, zeit, "Werk einstudiert", async vorgang =>
        {
            var w = await db.Q<Werk>().FirstOrDefaultAsync(x => x.Id == werkId && x.BeendetDurchId == null, abbruch) ?? throw WerkDienst.Unbekannt();
            var teile = await db.Q<Werkteil>().Where(t => t.WerkId == werkId && t.BeendetDurchId == null).Select(t => t.Id).ToListAsync(abbruch);
            var posten = await db.Q<Besetzungsposten>().Where(p => p.EinheitId == einheitId && p.BeendetDurchId == null).Select(p => p.Id).ToListAsync(abbruch);
            var gewuenscht = einteilung.ToHashSet();
            if (gewuenscht.Any(e => !teile.Contains(e.WerkteilId) || !posten.Contains(e.PostenId)))
            {
                throw Repertoirespeicher.Unbekannt();
            }

            var bisher = await LaufendeAsync(einheitId, werkId, abbruch);
            bisher.Where(x => !gewuenscht.Contains(new(x.WerkteilId, x.BesetzungspostenId))).ToList().ForEach(x => x.BeendetVon(vorgang.Value));
            foreach (var e in gewuenscht.Except(bisher.Select(x => new Einteilung(x.WerkteilId, x.BesetzungspostenId))))
            {
                Repertoirespeicher.Anlegen(db, new Postenteil { WerkteilId = e.WerkteilId, BesetzungspostenId = e.PostenId }, vorgang.Value);
            }

            var offen = teile.Count(t => gewuenscht.All(e => e.WerkteilId != t));
            return NaechsteSchritte.Mit($"„{w.Titel}“: Die Einteilung ist gespeichert.{(offen > 0 ? $" Ohne Posten: {(offen == 1 ? "1 Teil" : $"{offen} Teile")}." : "")}",
                new Folgeschritt("Besetzung der Gruppe", $"/regeltermin/besetzung/{einheitId}", true));
        }, abbruch);
    }

    private Task<List<Postenteil>> LaufendeAsync(Guid einheitId, Guid werkId, CancellationToken abbruch) =>
        (from x in db.Q<Postenteil>()
         join t in db.Q<Werkteil>() on x.WerkteilId equals t.Id
         join p in db.Q<Besetzungsposten>() on x.BesetzungspostenId equals p.Id
         where t.WerkId == werkId && p.EinheitId == einheitId && x.BeendetDurchId == null && t.BeendetDurchId == null && p.BeendetDurchId == null
         select x).ToListAsync(abbruch);
}
