using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Live;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Veranstaltungen;

namespace VereinPerfekt.Application.Veranstaltungen;

public sealed record Stellenentwurf(Servicestellenart Art, string Name, string Weg, TimeOnly? Von, TimeOnly? Bis, bool? Stufenlos, string? Hinweis);

public sealed record Speiseentwurf(string Name, int PreisCent, Kostform Kostform, string? Allergene);

public sealed record Speisezeile(Guid Id, Speiseentwurf Angaben, bool Ausverkauft);

public sealed record Stellenzeile(Guid Id, Stellenentwurf Angaben, IReadOnlyList<Speisezeile> Speisen);

/// <summary>Einer der vier Hinweise für Gäste (Wortlaut: Klaus, 20.12.2026).</summary>
/// <param name="Ziel">Relativ zur Basisadresse; dahin führt der QR-Code.</param>
public sealed record Servicepunkt(string Frage, string Ruf, string Ziel);

/// <summary>Öffentliche Serviceseite einer Veranstaltung.</summary>
/// <param name="Programm">Nur bei mehreren Tagen; Versammlungen sind nicht öffentlich und fehlen.</param>
public sealed record Serviceseite(Guid VeranstaltungId, string Name, DateOnly Datum, string Ort, string? Barrierefreiheit, IReadOnlyList<Servicepunkt> Punkte, IReadOnlyList<Stellenzeile> Stellen,
    DateOnly Bis, IReadOnlyList<Programmteil> Programm)
{
    public bool Mehrtaegig => Bis > Datum;

    public IEnumerable<Stellenzeile> Nach(Servicestellenart art) => Stellen.Where(s => s.Angaben.Art == art);
}

/// <summary>
/// Service für Gäste (UC-1411, FA-1415 bis FA-1417): Speisekarte, Ruheraum und Fundbüro vor Ort pflegt die Veranstaltungsleitung, lesen können es alle
/// ohne Anmeldung über einen kurzen Link, auf dem Monitor, im Aushang und auf der Live-Seite.
/// </summary>
public sealed class GastserviceDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, VeranstaltungsDienst veranstaltungen)
{
    /// <summary>Kurzer, dauerhafter Code; kein Geheimnis, die Seite zeigt nur Öffentliches.</summary>
    public static string Pfad(Guid veranstaltungId) => $"service/{LiveVerteiler.Code(veranstaltungId)}";

    /// <summary>
    /// Was es für Gäste gibt: Fundbüro und Mitgliedsantrag bei jeder eigenen Veranstaltung, Menü und Ruheraum nur, wenn eingetragen. Bei fremden
    /// und abgesagten Veranstaltungen nichts.
    /// </summary>
    public static async Task<IReadOnlyList<Servicepunkt>> PunkteAsync(Datenbank db, Guid veranstaltungId, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (!await db.Q<Veranstaltung>().AnyAsync(v => v.Id == veranstaltungId && v.OrganisationId == null && v.BeendetDurchId == null, abbruch))
        {
            return [];
        }

        var arten = await db.Q<Servicestelle>().Where(s => s.VeranstaltungId == veranstaltungId && s.BeendetDurchId == null).Select(s => s.Art).Distinct().ToListAsync(abbruch);
        var seite = Pfad(veranstaltungId);
        var punkte = new List<Servicepunkt> { new("Etwas verloren oder gefunden?", "Hier Fundbüro!", $"{seite}#fundbuero") };
        if (arten.Contains(Servicestellenart.Verkauf))
        {
            punkte.Add(new("Hunger oder Durst?", "Hier unser Menü!", $"{seite}#menue"));
        }

        punkte.Add(new("In den Verein eintreten?", "Hier Antrag ausfüllen!", "antrag"));
        if (arten.Contains(Servicestellenart.Ruheraum))
        {
            punkte.Add(new("Du oder Dein Kind brauchen etwas Ruhe?", "Hier entlang!", $"{seite}#ruhe"));
        }

        return punkte;
    }

    /// <summary>Öffentlich, ohne Anmeldung: eigene Veranstaltungen von gestern an; unbekannter Code = null.</summary>
    public async Task<Serviceseite?> SeiteAsync(string code, CancellationToken abbruch = default)
    {
        var ab = Vereinszeit.Heute(zeit).AddDays(-1);
        var v = (await db.Q<Veranstaltung>().AsNoTracking().Where(v => v.OrganisationId == null && v.BeendetDurchId == null && v.LetzterTag >= ab).ToListAsync(abbruch))
            .FirstOrDefault(v => LiveVerteiler.Code(v.Id) == code);
        return v is null ? null : new(v.Id, v.Name, v.ErsterTag, v.Ort, v.Barrierefreiheit, await PunkteAsync(db, v.Id, abbruch), await StellenLesenAsync(v.Id, abbruch), v.LetzterTag,
            v.Mehrtaegig ? Oeffentlich(await veranstaltungen.ProgrammAsync(v, abbruch)) : []);
    }

    /// <summary>Ohne Versammlungen. Karten oder Anmeldung zu einem Programmpunkt mit gleichem Titel und Beginn sind dessen Verweis, keine zweite Zeile.</summary>
    private static List<Programmteil> Oeffentlich(IReadOnlyList<Programmteil> programm)
    {
        var karten = programm.Where(p => p.Art == Programmarten.Kartenverkauf).ToLookup(p => (p.Tag, p.Beginn, p.Titel));
        var punkte = programm.Where(p => p.Eigen is not null).Select(p => (p.Tag, p.Beginn, p.Titel)).ToHashSet();
        return [.. programm.Where(p => p.Art != Programmarten.Versammlung && !(p.Art == Programmarten.Kartenverkauf && punkte.Contains((p.Tag, p.Beginn, p.Titel))))
            .Select(p => p.Eigen is not null && karten[(p.Tag, p.Beginn, p.Titel)].FirstOrDefault() is { } k ? p with { Link = k.Link } : p)];
    }

    /// <summary>Für die Pflege auf der Seite der Veranstaltung; null, wenn man nicht leitet oder ein anderer Verein ausrichtet.</summary>
    public async Task<IReadOnlyList<Stellenzeile>?> StellenAsync(Guid veranstaltungId, CancellationToken abbruch = default) =>
        (await veranstaltungen.LeitenAsync(veranstaltungId, abbruch)).Erlaubt && (await PunkteAsync(db, veranstaltungId, abbruch)).Count > 0
            ? await StellenLesenAsync(veranstaltungId, abbruch) : null;

    public async Task<NaechsteSchritte> StelleAnlegenAsync(Guid veranstaltungId, Stellenentwurf e, CancellationToken abbruch = default)
    {
        await veranstaltungen.ZumLeitenAsync(veranstaltungId, abbruch);
        var s = new Servicestelle { VeranstaltungId = veranstaltungId };
        Uebernehmen(s, e);
        s.AngelegtVon(db.NeuerVorgang("Servicestelle angelegt", ausfuehrung, zeit));
        db.Add(s);
        return await FertigAsync($"„{s.Name}“ steht auf der Serviceseite.", abbruch);
    }

    public async Task<NaechsteSchritte> StelleAendernAsync(Guid stelleId, Stellenentwurf e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        var s = await StelleZumLeitenAsync(stelleId, abbruch);
        if (s.Art == Servicestellenart.Verkauf && e.Art != s.Art && await db.Q<Speiseangebot>().AnyAsync(x => x.ServicestelleId == stelleId && x.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("SPEISEN_VORHANDEN", "Dieser Stand hat noch Speisen. Nehmen Sie sie zuerst von der Karte.");
        }

        Uebernehmen(s, e);
        s.GeaendertVon(db.NeuerVorgang("Servicestelle geändert", ausfuehrung, zeit));
        return await FertigAsync($"„{s.Name}“ ist geändert.", abbruch);
    }

    public async Task<NaechsteSchritte> StelleEntfernenAsync(Guid stelleId, CancellationToken abbruch = default)
    {
        var s = await StelleZumLeitenAsync(stelleId, abbruch);
        s.BeendetVon(db.NeuerVorgang("Servicestelle entfernt", ausfuehrung, zeit));
        return await FertigAsync($"„{s.Name}“ ist von der Serviceseite genommen.", abbruch);
    }

    public async Task<NaechsteSchritte> SpeiseAnlegenAsync(Guid stelleId, Speiseentwurf e, CancellationToken abbruch = default)
    {
        var s = await StelleZumLeitenAsync(stelleId, abbruch);
        if (s.Art != Servicestellenart.Verkauf)
        {
            throw new FachlicherFehler("KEIN_STAND", "Speisen und Getränke gehören zu einem Stand für Essen und Trinken.");
        }

        var a = new Speiseangebot { ServicestelleId = stelleId };
        Uebernehmen(a, e);
        a.AngelegtVon(db.NeuerVorgang("Speise auf die Karte genommen", ausfuehrung, zeit));
        db.Add(a);
        return await FertigAsync($"„{a.Name}“ steht auf der Karte.", abbruch);
    }

    public async Task<NaechsteSchritte> SpeiseAendernAsync(Guid speiseId, Speiseentwurf e, CancellationToken abbruch = default)
    {
        var a = await SpeiseZumLeitenAsync(speiseId, abbruch);
        Uebernehmen(a, e);
        a.GeaendertVon(db.NeuerVorgang("Speise geändert", ausfuehrung, zeit));
        return await FertigAsync($"„{a.Name}“ ist geändert.", abbruch);
    }

    public async Task<NaechsteSchritte> AusverkauftAsync(Guid speiseId, bool ausverkauft, CancellationToken abbruch = default)
    {
        var a = await SpeiseZumLeitenAsync(speiseId, abbruch);
        a.Ausverkauft = ausverkauft;
        a.GeaendertVon(db.NeuerVorgang(ausverkauft ? "Speise ausverkauft" : "Speise wieder da", ausfuehrung, zeit));
        return await FertigAsync(ausverkauft ? $"„{a.Name}“ ist als ausverkauft markiert." : $"„{a.Name}“ gibt es wieder.", abbruch);
    }

    public async Task<NaechsteSchritte> SpeiseEntfernenAsync(Guid speiseId, CancellationToken abbruch = default)
    {
        var a = await SpeiseZumLeitenAsync(speiseId, abbruch);
        a.BeendetVon(db.NeuerVorgang("Speise von der Karte genommen", ausfuehrung, zeit));
        return await FertigAsync($"„{a.Name}“ ist von der Karte genommen.", abbruch);
    }

    private async Task<IReadOnlyList<Stellenzeile>> StellenLesenAsync(Guid veranstaltungId, CancellationToken abbruch)
    {
        var stellen = await db.Q<Servicestelle>().AsNoTracking().Where(s => s.VeranstaltungId == veranstaltungId && s.BeendetDurchId == null).OrderBy(s => s.Art).ThenBy(s => s.Id).ToListAsync(abbruch);
        var ids = stellen.Select(s => s.Id).ToList();
        var speisen = (await db.Q<Speiseangebot>().AsNoTracking().Where(a => ids.Contains(a.ServicestelleId) && a.BeendetDurchId == null).OrderBy(a => a.Id).ToListAsync(abbruch)).ToLookup(a => a.ServicestelleId);
        return stellen.Select(s => new Stellenzeile(s.Id, new(s.Art, s.Name, s.Weg, s.Von, s.Bis, s.Stufenlos, s.Hinweis),
            speisen[s.Id].Select(a => new Speisezeile(a.Id, new(a.Name, a.PreisCent, a.Kostform, a.Allergene), a.Ausverkauft)).ToList())).ToList();
    }

    private async Task<Servicestelle> StelleZumLeitenAsync(Guid id, CancellationToken abbruch)
    {
        var s = await db.Q<Servicestelle>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch)
                ?? throw new FachlicherFehler("UNBEKANNT", "Diesen Eintrag gibt es nicht (mehr).");
        await veranstaltungen.ZumLeitenAsync(s.VeranstaltungId, abbruch);
        return s;
    }

    private async Task<Speiseangebot> SpeiseZumLeitenAsync(Guid id, CancellationToken abbruch)
    {
        var a = await db.Q<Speiseangebot>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch)
                ?? throw new FachlicherFehler("UNBEKANNT", "Diesen Eintrag gibt es nicht (mehr).");
        await StelleZumLeitenAsync(a.ServicestelleId, abbruch);
        return a;
    }

    private async Task<NaechsteSchritte> FertigAsync(string meldung, CancellationToken abbruch)
    {
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit(meldung);
    }

    private static void Uebernehmen(Servicestelle s, Stellenentwurf e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (string.IsNullOrWhiteSpace(e.Name) || string.IsNullOrWhiteSpace(e.Weg) || e.Name.Trim().Length > 100 || e.Weg.Trim().Length > 300 || e.Hinweis?.Trim().Length > 500)
        {
            throw new FachlicherFehler("STELLE_UNVOLLSTAENDIG", "Bitte Name (höchstens 100 Zeichen) und Weg dorthin (höchstens 300 Zeichen) angeben.");
        }

        (s.Art, s.Name, s.Weg, s.Von, s.Bis, s.Stufenlos, s.Hinweis) = (e.Art, e.Name.Trim(), e.Weg.Trim(), e.Von, e.Bis, e.Stufenlos, Leer(e.Hinweis));
    }

    private static void Uebernehmen(Speiseangebot a, Speiseentwurf e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (string.IsNullOrWhiteSpace(e.Name) || e.Name.Trim().Length > 100 || e.PreisCent is < 0 or > 100_000 || e.Allergene?.Trim().Length > 200)
        {
            throw new FachlicherFehler("SPEISE_UNVOLLSTAENDIG", "Bitte Name (höchstens 100 Zeichen) und Preis (0 bis 1.000 €) angeben.");
        }

        (a.Name, a.PreisCent, a.Kostform, a.Allergene) = (e.Name.Trim(), e.PreisCent, e.Kostform, Leer(e.Allergene));
    }

    private static string? Leer(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
