using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Repertoire;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Repertoire;

/// <param name="Schluessel">Aufgabe und Person; damit wählt die Leitung aus.</param>
/// <param name="Bereich">Ensemble, beim Theater das Stück.</param>
/// <param name="Aufgabe">Stimme oder Rolle.</param>
public sealed record Mitwirkung(string Schluessel, string Bereich, string Aufgabe, string Name);

/// <param name="Minderjaehrige">So viele Mitwirkende stehen nicht zur Wahl, weil sie minderjährig sind oder ihr Alter unbekannt ist.</param>
/// <param name="Insgesamt">So viele Menschen wirken nach der Besetzung mit.</param>
public sealed record Mitwirkendenwahl(IReadOnlyList<Mitwirkung> Mitwirkende, int Minderjaehrige, int Insgesamt);

/// <summary>
/// Programmheft als PDF (UC-2707). Mitwirkende stehen nur nach Auswahl darin. Minderjährige stehen nicht zur Wahl, solange es die Einwilligungen (UC-503) nicht gibt: Keine der vorhandenen
/// Einwilligungen nennt das Programmheft.
/// </summary>
public sealed class ProgrammheftDienst(Datenbank db, TimeProvider zeit, ProgrammfolgeDienst folge, VeranstaltungsDienst veranstaltungen, IPdfErzeuger pdf)
{
    private DateOnly Heute => Vereinszeit.Heute(zeit);

    public async Task<Mitwirkendenwahl> MitwirkendeAsync(Guid programmpunktId, CancellationToken abbruch = default)
    {
        var f = await folge.AnsichtAsync(programmpunktId, abbruch);
        f.Pflegen.Sicherstellen();
        var gebraucht = await Werkbesetzung.PostenJeProgrammpunktAsync(db, [programmpunktId], abbruch);
        var werke = gebraucht.Select(g => g.WerkId).Distinct().ToList();
        var theater = await db.Q<Werk>().Where(w => werke.Contains(w.Id) && w.Art == Werkart.Theater).ToDictionaryAsync(w => w.Id, w => w.Titel, abbruch);
        var rollen = await db.Q<Werkteil>().Where(t => werke.Contains(t.WerkId)).ToDictionaryAsync(t => t.Id, t => (t.Name, t.Position), abbruch);
        // Ensembles ohne Einteilung: alle Posten der Gruppe
        var ganze = f.Zeilen.Where(z => !z.Zugabe && z.EinheitId is not null && gebraucht.All(g => g.EinheitId != z.EinheitId)).Select(z => z.EinheitId!.Value).Distinct().ToList();
        var ids = gebraucht.Select(g => g.PostenId).ToHashSet();
        var posten = await db.Q<Besetzungsposten>().Where(p => p.BeendetDurchId == null && (ids.Contains(p.Id) || ganze.Contains(p.EinheitId))).ToDictionaryAsync(p => p.Id, abbruch);
        // Eine Besetzung nur für ein Stück ersetzt dort die allgemeine
        var abschnitte = (await db.Q<Probenabschnitt>().Where(a => a.WerkId != null && werke.Contains(a.WerkId.Value) && a.Titel == null && a.BeendetDurchId == null).Select(a => new { a.Id, a.EinheitId, a.WerkId }).ToListAsync(abbruch))
            .ToDictionary(a => (a.EinheitId, a.WerkId!.Value), a => (Guid?)a.Id);
        var einheiten = posten.Values.Select(p => p.EinheitId).Distinct().ToList();
        var aktiv = (await db.Gueltig<Mitgliedschaft>(f.Datum).Where(m => einheiten.Contains(m.EinheitId) && m.Status == Mitgliedsstatus.Aktiv).Select(m => new { m.EinheitId, m.PersonId }).ToListAsync(abbruch)).Select(m => (m.EinheitId, m.PersonId)).ToHashSet();
        var lage = await Besetzungslage.LadenAsync(db, posten.Keys.ToList(), abbruch);
        var besetzt = gebraucht.GroupBy(g => (g.EinheitId, g.WerkId)).SelectMany(g => lage.Fest(abschnitte.GetValueOrDefault(g.Key), g.Select(x => x.PostenId).ToHashSet()).Select(b => (g.Key.WerkId, B: b)))
            .Concat(lage.Fest(null, posten.Values.Where(p => ganze.Contains(p.EinheitId)).Select(p => p.Id).ToHashSet()).Select(b => (WerkId: Guid.Empty, B: b)))
            .Where(x => x.B.Art == Besetzungsart.Erstbesetzung && aktiv.Contains((posten[x.B.BesetzungspostenId].EinheitId, x.B.PersonId)))
            .Select(x => (x.WerkId, Posten: x.B.BesetzungspostenId, x.B.PersonId)).Distinct().ToList();
        var personen = besetzt.Select(b => b.PersonId).Distinct().ToList();
        var volljaehrig = await Familienrechte.VolljaehrigeAsync(db, Heute, personen, abbruch);
        var namen = await Personenverbleib.NamenAsync(db, Heute, volljaehrig, abbruch);
        var gruppen = await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);

        // Beim Theater zählt die Rolle je Stück, sonst die Stimme je Ensemble über alle Werke
        IEnumerable<(string Bereich, string Aufgabe, int Position, Guid Id, Guid WerkId, Guid PostenId)> aufgaben = gebraucht.Select(g => theater.TryGetValue(g.WerkId, out var stueck)
                ? (stueck, rollen[g.WerkteilId].Name, rollen[g.WerkteilId].Position, g.WerkteilId, g.WerkId, g.PostenId)
                : (gruppen.GetValueOrDefault(g.EinheitId, "Gruppe"), posten[g.PostenId].Name, rollen[g.WerkteilId].Position, g.PostenId, g.WerkId, g.PostenId))
            .Concat(posten.Values.Where(p => ganze.Contains(p.EinheitId)).Select(p => (gruppen.GetValueOrDefault(p.EinheitId, "Gruppe"), p.Name, int.MaxValue, p.Id, Guid.Empty, p.Id)));
        var jePosten = besetzt.Where(b => namen.ContainsKey(b.PersonId)).ToLookup(b => (b.WerkId, b.Posten), b => b.PersonId);
        return new(aufgaben.OrderBy(a => a.Bereich, StringComparer.CurrentCulture).ThenBy(a => a.Position).ThenBy(a => a.Aufgabe, StringComparer.CurrentCulture)
            .SelectMany(a => jePosten[(a.WerkId, a.PostenId)].Select(p => new Mitwirkung($"{a.Id:N}.{p:N}", a.Bereich, a.Aufgabe, namen[p])).OrderBy(m => m.Name, StringComparer.CurrentCulture)).DistinctBy(m => m.Schluessel).ToList(),
            personen.Count(p => !volljaehrig.Contains(p)), personen.Count);
    }

    /// <param name="gewaehlt">Schlüssel aus <see cref="MitwirkendeAsync"/>; was dort nicht zur Wahl steht, bleibt weg.</param>
    /// <param name="falten">Zwei Seiten je A4-Blattseite, zum Falten und Heften.</param>
    public async Task<(byte[] Inhalt, string Name)> HeftAsync(Guid programmpunktId, IReadOnlyCollection<string> gewaehlt, bool falten = false, CancellationToken abbruch = default)
    {
        var wahl = await MitwirkendeAsync(programmpunktId, abbruch);   // prüft die Rechte
        var f = await folge.AnsichtAsync(programmpunktId, abbruch);
        var zeilen = f.Zeilen.Where(z => !z.Zugabe).ToList();
        if (zeilen.Count == 0)
        {
            throw new FachlicherFehler("PROGRAMM_LEER", "Das Programm ist noch leer.");
        }

        var v = await veranstaltungen.SehenAsync(f.VeranstaltungId, abbruch);
        var p = await db.Q<Programmpunkt>().AsNoTracking().SingleAsync(x => x.Id == programmpunktId, abbruch);
        var beginn = p.Beginn ?? v.Beginn;
        var heft = new Programmheft(await VereinsprofilDienst.VereinsnameAsync(db, Heute, abbruch), f.Titel == v.Name ? null : v.Name, f.Titel, $"{v.Datum:dd.MM.yyyy}{(beginn is { } b ? $", {b:HH:mm} Uhr" : "")}", p.Ort ?? v.Ort,
            f.OhneDauer == 0 ? $"Dauer etwa {Math.Max(1, (int)Math.Round(f.DauerSekunden / 60.0))} Minuten" : null, v.Barrierefreiheit,
            zeilen.Select(z => new Heftzeile(z.Titel, z.Urheber, z.Ensemble)).ToList(),
            wahl.Mitwirkende.Where(m => gewaehlt.Contains(m.Schluessel)).GroupBy(m => m.Bereich)
                .Select(g => new Heftgruppe(g.Key, g.GroupBy(m => m.Aufgabe).Select(a => (a.Key, string.Join(", ", a.Select(m => m.Name)))).ToList())).ToList(),
            await Sponsoring.SponsoringDienst.BilderAsync(db, v.Datum, Domain.Sponsoring.Leistungsart.Programmheft, abbruch));
        var seiten = pdf.Programmheft(heft);
        return (falten ? pdf.ZumFalten(seiten) : seiten, $"programmheft-{v.Datum:yyyy-MM-dd}{(falten ? "-zum-falten" : "")}.pdf");
    }
}
