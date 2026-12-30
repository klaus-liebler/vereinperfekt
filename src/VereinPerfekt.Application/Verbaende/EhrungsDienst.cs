using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Verbaende;

public sealed record Regelzeile(Guid Id, string Bezeichnung, int Jahre, Rolle? Rolle, string? Verband, bool MitUnterbrechung);

/// <param name="Am">Tag, an dem die Jahre voll sind.</param>
/// <param name="Verliehen">Schon geehrt, wann.</param>
public sealed record Ehrungsvorschlag(Guid PersonId, string Name, Regelzeile Regel, DateOnly Am, DateOnly? Verliehen)
{
    /// <summary>Person und Regel zusammen: Schlüssel der Zeile, nach jedem Laden derselbe.</summary>
    public Guid Id { get; } = new(SHA256.HashData([.. PersonId.ToByteArray(), .. Regel.Id.ToByteArray()]).AsSpan(0, 16));
}

public sealed record Ehrungszeile(Guid Id, Guid PersonId, string Name, string Anlass, string? Verband, DateOnly Tag);

public sealed record Urkundendruck(string Verein, string Ort, string Name, string Anlass, int? Jahre, bool Amt, string? Verband, DateOnly Tag);

/// <summary>Ehrungen nach der Ordnung des Vereins (UC-1702, FA-1703): Vorschlagsliste, Verleihen, Urkunde. Rechte wie im <see cref="MitgliederDienst"/>.</summary>
public sealed class EhrungsDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, MitgliederDienst mitglieder)
{
    private const string Vorschlaege = "/jahrestage?teil=jubilaeen";

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    /// <summary>Wer ehren darf, sieht auch die Jubiläen; alle anderen nichts davon.</summary>
    public Task<Freigabe> DarfAsync(CancellationToken abbruch = default) => mitglieder.DarfVerwaltenAsync(abbruch);

    public async Task<IReadOnlyList<Regelzeile>> RegelnAsync(CancellationToken abbruch = default)
    {
        (await mitglieder.DarfVerwaltenAsync(abbruch)).Sicherstellen();
        return (await AlleRegelnAsync(abbruch)).Where(r => r.Aktiv).Select(r => r.Zeile).ToList();
    }

    private async Task<List<(Regelzeile Zeile, bool Aktiv)>> AlleRegelnAsync(CancellationToken abbruch) =>
        (await (from r in db.Q<Ehrungsregel>()
                join o in db.Q<Organisation>() on r.OrganisationId equals o.Id into os
                from o in os.DefaultIfEmpty()
                orderby r.Rolle == null descending, r.Rolle, r.Jahre, r.Bezeichnung
                select new { r.Id, r.Bezeichnung, r.Jahre, r.Rolle, Verband = o == null ? null : o.Name, r.MitUnterbrechung, Aktiv = r.BeendetDurchId == null }).ToListAsync(abbruch))
        .Select(r => (new Regelzeile(r.Id, r.Bezeichnung, r.Jahre, r.Rolle, r.Verband, r.MitUnterbrechung), r.Aktiv)).ToList();

    public async Task<NaechsteSchritte> RegelAnlegenAsync(string? bezeichnung, int jahre, Rolle? rolle, string? verband, bool mitUnterbrechung, CancellationToken abbruch = default)
    {
        (await mitglieder.DarfVerwaltenAsync(abbruch)).Sicherstellen();
        if (string.IsNullOrWhiteSpace(bezeichnung) || jahre is < 1 or > 100)
        {
            throw new FachlicherFehler("REGEL_UNVOLLSTAENDIG", "Bitte eine Bezeichnung und 1 bis 100 Jahre angeben.");
        }

        var vorgang = db.NeuerVorgang("Ehrungsregel angelegt", ausfuehrung, zeit);
        var von = string.IsNullOrWhiteSpace(verband) ? null : await Verein.OrganisationsDienst.FindenOderAnlegenAsync(db, verband, vorgang, abbruch);
        Anlegen(bezeichnung.Trim(), jahre, rolle, von?.Id, mitUnterbrechung, vorgang);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"„{bezeichnung.Trim()}“ gilt ab sofort.", new Folgeschritt("Vorschläge ansehen", Vorschlaege, true));
    }

    /// <summary>Übliche Jubiläen für Vereine ohne eigene Ehrungsordnung.</summary>
    public async Task<NaechsteSchritte> UeblicheAnlegenAsync(CancellationToken abbruch = default)
    {
        (await mitglieder.DarfVerwaltenAsync(abbruch)).Sicherstellen();
        if (await db.Q<Ehrungsregel>().AnyAsync(r => r.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("REGELN_VORHANDEN", "Es gibt schon Regeln. Fehlende bitte einzeln anlegen.");
        }

        var vorgang = db.NeuerVorgang("Übliche Jubiläen angelegt", ausfuehrung, zeit);
        foreach (var jahre in Ehrungsregeln.Ueblich)
        {
            Anlegen($"{jahre} Jahre Mitgliedschaft", jahre, null, null, false, vorgang);
        }

        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Die üblichen Jubiläen sind angelegt.", new Folgeschritt("Vorschläge ansehen", Vorschlaege, true));
    }

    private void Anlegen(string bezeichnung, int jahre, Rolle? rolle, Guid? verband, bool mitUnterbrechung, Vorgang vorgang)
    {
        var r = new Ehrungsregel { Bezeichnung = bezeichnung, Jahre = jahre, Rolle = rolle, OrganisationId = verband, MitUnterbrechung = mitUnterbrechung };
        r.AngelegtVon(vorgang);
        db.Add(r);
    }

    public async Task<NaechsteSchritte> RegelBeendenAsync(Guid id, CancellationToken abbruch = default)
    {
        (await mitglieder.DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var r = await db.Q<Ehrungsregel>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw Unbekannt();
        r.BeendetVon(db.NeuerVorgang("Ehrungsregel beendet", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"„{r.Bezeichnung}“ wird nicht mehr vorgeschlagen. Frühere Ehrungen bleiben.");
    }

    /// <summary>Wer in diesem Jahr nach einer Regel zu ehren ist.</summary>
    public async Task<IReadOnlyList<Ehrungsvorschlag>> VorschlaegeAsync(int jahr, CancellationToken abbruch = default)
    {
        var regeln = await RegelnAsync(abbruch);
        var verein = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art == Einheitsart.Verein).Select(e => e.EinheitId).FirstAsync(abbruch);
        var mitglied = (await db.Q<Mitgliedschaft>().Where(m => m.EinheitId == verein && m.ErsetztDurchId == null).Select(m => new { m.PersonId, m.GueltigVon, m.GueltigBis }).ToListAsync(abbruch))
            .ToLookup(m => m.PersonId, m => (m.GueltigVon, m.GueltigBis));
        var rollen = regeln.Select(r => r.Rolle).OfType<Rolle>().Distinct().ToList();
        var aemter = (await db.Q<Funktion>().Where(f => rollen.Contains(f.Rolle) && f.ErsetztDurchId == null).Select(f => new { f.PersonId, f.Rolle, f.GueltigVon, f.GueltigBis }).ToListAsync(abbruch))
            .ToLookup(f => f.Rolle);
        var liste = new List<(Guid Person, Regelzeile Regel, DateOnly Am)>();
        foreach (var r in regeln)
        {
            var je = r.Rolle is { } rolle ? aemter[rolle].ToLookup(f => f.PersonId, f => (f.GueltigVon, f.GueltigBis)) : mitglied;
            foreach (var zeiten in je)
            {
                if (Ehrungsregeln.ErreichtAm(zeiten, r.Jahre, r.MitUnterbrechung) is { } am && am.Year == jahr)
                {
                    liste.Add((zeiten.Key, r, am));
                }
            }
        }

        var personen = liste.Select(l => l.Person).Distinct().ToList();
        var verliehen = (await db.Q<Ehrung>().Where(e => e.BeendetDurchId == null && e.EhrungsregelId != null && personen.Contains(e.PersonId))
            .Select(e => new { e.PersonId, e.EhrungsregelId, e.Tag }).ToListAsync(abbruch)).ToLookup(e => (e.PersonId, e.EhrungsregelId!.Value), e => e.Tag);
        var namen = await NamenAsync(personen, abbruch);
        return liste.Select(l => new Ehrungsvorschlag(l.Person, namen.GetValueOrDefault(l.Person, "?"), l.Regel, l.Am, verliehen[(l.Person, l.Regel.Id)].Select(t => (DateOnly?)t).FirstOrDefault()))
            .OrderBy(v => v.Regel.Rolle is not null).ThenByDescending(v => v.Regel.Jahre).ThenBy(v => v.Am).ThenBy(v => v.Name, StringComparer.CurrentCulture).ToList();
    }

    public async Task<IReadOnlyList<Ehrungszeile>> VerlieheneAsync(Guid? personId = null, CancellationToken abbruch = default)
    {
        (await mitglieder.DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var regeln = (await AlleRegelnAsync(abbruch)).ToDictionary(r => r.Zeile.Id, r => r.Zeile);
        var liste = await db.Q<Ehrung>().AsNoTracking().Where(e => e.BeendetDurchId == null && (personId == null || e.PersonId == personId)).OrderByDescending(e => e.Tag).Take(200).ToListAsync(abbruch);
        var namen = await NamenAsync(liste.Select(e => e.PersonId).Distinct().ToList(), abbruch);
        return liste.Select(e =>
        {
            var r = e.EhrungsregelId is { } id ? regeln.GetValueOrDefault(id) : null;
            return new Ehrungszeile(e.Id, e.PersonId, namen.GetValueOrDefault(e.PersonId, "?"), r?.Bezeichnung ?? e.Anlass ?? "?", r?.Verband, e.Tag);
        }).ToList();
    }

    /// <param name="regelId">Nach dieser Regel, sonst <paramref name="anlass"/>.</param>
    public async Task<Ergebnis<Guid>> VerleihenAsync(Guid personId, Guid? regelId, string? anlass, DateOnly tag, CancellationToken abbruch = default)
    {
        (await mitglieder.DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var name = (await NamenAsync([personId], abbruch)).GetValueOrDefault(personId) ?? throw new FachlicherFehler("PERSON_UNBEKANNT", "Diese Person gibt es nicht.");
        if (regelId is { } r ? !await db.Q<Ehrungsregel>().AnyAsync(x => x.Id == r && x.BeendetDurchId == null, abbruch) : string.IsNullOrWhiteSpace(anlass))
        {
            throw new FachlicherFehler("ANLASS_FEHLT", "Bitte angeben, wofür geehrt wird.");
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync($"ehrung-{personId}", abbruch);
        if (regelId is not null && await db.Q<Ehrung>().AnyAsync(e => e.PersonId == personId && e.EhrungsregelId == regelId && e.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("SCHON_GEEHRT", $"{name} hat diese Ehrung schon bekommen.");
        }

        var e = new Ehrung { PersonId = personId, EhrungsregelId = regelId, Anlass = regelId is null ? anlass!.Trim() : null, Tag = tag };
        e.AngelegtVon(db.NeuerVorgang("Ehrung eingetragen", ausfuehrung, zeit));
        db.Add(e);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return new(e.Id, NaechsteSchritte.Mit($"Die Ehrung für {name} am {tag:dd.MM.yyyy} ist eingetragen.", new Folgeschritt("Urkunde drucken", $"/jahrestage/ehrungen/{e.Id}/urkunde", true)));
    }

    public async Task<NaechsteSchritte> ZuruecknehmenAsync(Guid id, CancellationToken abbruch = default)
    {
        (await mitglieder.DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var e = await db.Q<Ehrung>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw Unbekannt();
        e.BeendetVon(db.NeuerVorgang("Ehrung zurückgenommen", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Der Eintrag ist zurückgenommen.");
    }

    public async Task<Urkundendruck> UrkundeAsync(Guid id, CancellationToken abbruch = default)
    {
        (await mitglieder.DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var e = await db.Q<Ehrung>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw Unbekannt();
        var regel = (await AlleRegelnAsync(abbruch)).Select(r => r.Zeile).FirstOrDefault(r => r.Id == e.EhrungsregelId);
        var verein = await db.Gueltig<Einheitsangaben>(Heute).Where(x => x.Art == Einheitsart.Verein).Select(x => x.Name).FirstAsync(abbruch);
        return new(verein, (await Briefe.BriefkopfAsync(db, Heute, abbruch)).Ort, (await NamenAsync([e.PersonId], abbruch)).GetValueOrDefault(e.PersonId, "?"), regel?.Bezeichnung ?? e.Anlass!, regel?.Jahre, regel?.Rolle is not null, regel?.Verband, e.Tag);
    }

    /// <summary>Mitglieder zum Auswählen für eine Ehrung ohne Regel.</summary>
    public async Task<IReadOnlyList<(Guid Id, string Name)>> PersonenAsync(CancellationToken abbruch = default)
    {
        (await mitglieder.DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var ids = await db.Gueltig<Mitgliedschaft>(Heute).Select(m => m.PersonId).Distinct().ToListAsync(abbruch);
        return (await NamenAsync(ids, abbruch)).Select(n => (n.Key, n.Value)).OrderBy(n => n.Value, StringComparer.CurrentCulture).ToList();
    }

    private async Task<Dictionary<Guid, string>> NamenAsync(List<Guid> personen, CancellationToken abbruch) =>
        (await db.Gueltig<Personenname>(Heute).Where(n => personen.Contains(n.PersonId)).ToListAsync(abbruch)).ToDictionary(n => n.PersonId, n => n.Anzeigename);

    private static FachlicherFehler Unbekannt() => new("EHRUNG_UNBEKANNT", "Diesen Eintrag gibt es nicht mehr.");
}
