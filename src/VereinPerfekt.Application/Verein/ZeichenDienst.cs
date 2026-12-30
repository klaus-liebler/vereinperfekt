using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Verein;

/// <summary>Zeichen eines Vereins zur Pflege; <c>Farbe</c> leer = Vorgabe nach dem Namen.</summary>
public sealed record Zeichenpflege(Guid? OrganisationId, string Verein, Zeichenansicht Ansicht, string? Farbe);

/// <summary>
/// Wappen, Farbe und Schlachtruf (UC-811, FA-815): das eigene Zeichen pflegen Vorstand und Systemverwaltung, das eines Gastvereins die Turnierleitung oder der Verein
/// selbst über seinen Meldelink. Öffentlich ist ein Wappen erst, wenn der Verein an einem Turnier teilnimmt.
/// </summary>
public sealed class ZeichenDienst(Datenbank db, TurnierDienst turniere, VereinsprofilDienst profil, IAusfuehrung ausfuehrung, TimeProvider zeit, Turnierereignisse ereignisse)
{
    // ---- Eigener Verein ----

    public async Task<Zeichenpflege> EigenesAsync(CancellationToken abbruch = default)
    {
        var verein = await EigenerAsync(db, Vereinszeit.Heute(zeit), abbruch) ?? throw new FachlicherFehler("KEIN_VEREIN", "Es ist noch kein Verein angelegt.");
        return Pflege(null, verein.Name, await db.Q<Vereinszeichen>().AsNoTracking().FirstOrDefaultAsync(z => z.EinheitId == verein.EinheitId, abbruch));
    }

    public async Task<NaechsteSchritte> EigenesSpeichernAsync(string? farbe, string? schlachtruf, CancellationToken abbruch = default)
    {
        (await profil.DarfAendernAsync(abbruch)).Sicherstellen();
        return await SpeichernAsync(null, farbe, schlachtruf, null, null, abbruch);
    }

    public async Task<NaechsteSchritte> EigenesWappenAsync(byte[]? inhalt, bool rechte, CancellationToken abbruch = default)
    {
        (await profil.DarfAendernAsync(abbruch)).Sicherstellen();
        return await WappenAsync(null, inhalt, rechte, null, null, abbruch);
    }

    // ---- Gastvereine durch die Turnierleitung ----

    /// <summary>Die Gastvereine eines Turniers mit ihren Zeichen.</summary>
    public async Task<IReadOnlyList<Zeichenpflege>> GastvereineAsync(Guid turnierId, CancellationToken abbruch = default)
    {
        (await turniere.DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        var vereine = await db.Q<Organisation>().AsNoTracking().Where(o => db.Q<Turniermannschaft>().Any(m => m.TurnierId == turnierId && m.OrganisationId == o.Id && m.BeendetDurchId == null)).OrderBy(o => o.Name).ToListAsync(abbruch);
        var ids = vereine.Select(o => (Guid?)o.Id).ToList();
        var zeichen = await db.Q<Vereinszeichen>().AsNoTracking().Where(z => ids.Contains(z.OrganisationId)).ToListAsync(abbruch);
        return vereine.Select(o => Pflege(o.Id, o.Name, zeichen.FirstOrDefault(z => z.OrganisationId == o.Id))).ToList();
    }

    public async Task<NaechsteSchritte> GastSpeichernAsync(Guid turnierId, Guid organisationId, string? farbe, string? schlachtruf, CancellationToken abbruch = default)
    {
        await GastPruefenAsync(turnierId, organisationId, abbruch);
        return await SpeichernAsync(organisationId, farbe, schlachtruf, turnierId, null, abbruch);
    }

    public async Task<NaechsteSchritte> GastWappenAsync(Guid turnierId, Guid organisationId, byte[]? inhalt, bool rechte, CancellationToken abbruch = default)
    {
        await GastPruefenAsync(turnierId, organisationId, abbruch);
        return await WappenAsync(organisationId, inhalt, rechte, turnierId, null, abbruch);
    }

    // ---- Gastverein selbst, über den Meldelink ohne Konto ----

    public async Task<Zeichenpflege?> PortalAsync(string code, CancellationToken abbruch = default)
    {
        if (await turniere.GeraetAsync(code, Zugangslinkart.Gastverein, abbruch) is not { OrganisationId: { } id })
        {
            return null;
        }

        var name = await db.Q<Organisation>().Where(o => o.Id == id).Select(o => o.Name).FirstAsync(abbruch);
        return Pflege(id, name, await db.Q<Vereinszeichen>().AsNoTracking().FirstOrDefaultAsync(z => z.OrganisationId == id, abbruch));
    }

    public async Task<NaechsteSchritte> PortalSpeichernAsync(string code, string? farbe, string? schlachtruf, CancellationToken abbruch = default)
    {
        var link = await LinkAsync(code, abbruch);
        return await SpeichernAsync(link.OrganisationId, farbe, schlachtruf, link.TurnierId, link.Id, abbruch);
    }

    public async Task<NaechsteSchritte> PortalWappenAsync(string code, byte[]? inhalt, bool rechte, CancellationToken abbruch = default)
    {
        var link = await LinkAsync(code, abbruch);
        return await WappenAsync(link.OrganisationId, inhalt, rechte, link.TurnierId, link.Id, abbruch);
    }

    // ---- Lesen ----

    /// <summary>Öffentliches Wappen: das eigene oder das eines Vereins, der an einem Turnier teilnimmt.</summary>
    public async Task<(Dateiformat Format, byte[] Inhalt)?> BildAsync(Guid bildId, CancellationToken abbruch = default) =>
        await db.Q<Vereinszeichen>().AnyAsync(z => z.BildId == bildId && (z.EinheitId != null || db.Q<Turniermannschaft>().Any(m => m.OrganisationId == z.OrganisationId && m.BeendetDurchId == null)), abbruch)
            ? await Bilder.LadenAsync(db, bildId, abbruch) : null;

    /// <summary>Zeichen je Mannschaft; Teilnehmende ohne Verein haben keins.</summary>
    internal static async Task<IReadOnlyDictionary<Guid, Zeichenansicht>> JeMannschaftAsync(Datenbank db, IReadOnlyList<Turniermannschaft> mannschaften, IReadOnlyDictionary<Guid, string> vereine,
        DateOnly heute, CancellationToken abbruch)
    {
        var fremde = mannschaften.Select(m => m.OrganisationId).Where(o => o is not null).Distinct().ToList();
        var eigener = mannschaften.Any(m => m.EinheitId is not null) ? (await EigenerAsync(db, heute, abbruch))?.EinheitId : null;
        var zeichen = await db.Q<Vereinszeichen>().AsNoTracking().Where(z => fremde.Contains(z.OrganisationId) || (eigener != null && z.EinheitId == eigener)).ToListAsync(abbruch);
        return mannschaften.Where(m => m.OrganisationId is not null || m.EinheitId is not null).ToDictionary(m => m.Id,
            m => Zeichenregeln.Ansicht(vereine[m.Id], zeichen.FirstOrDefault(z => m.OrganisationId is { } o ? z.OrganisationId == o : z.EinheitId is not null)));
    }

    // ---- intern ----

    /// <summary>Ersetzt das Bild (<c>null</c> = entfernen); gespeichert wird beim Aufrufer, der danach das alte Bild löscht.</summary>
    internal static async Task<Guid?> BildSetzenAsync(Datenbank db, Guid? organisationId, Guid? einheitId, byte[]? inhalt, string? alternativtext, Vorgang vorgang, CancellationToken abbruch)
    {
        var z = await ZeileAsync(db, organisationId, einheitId, vorgang, abbruch);
        var alt = z.BildId;
        z.BildId = Bilder.Neu(db, vorgang, inhalt, alternativtext);
        return alt;
    }

    private static async Task<Vereinszeichen> ZeileAsync(Datenbank db, Guid? organisationId, Guid? einheitId, Vorgang vorgang, CancellationToken abbruch)
    {
        if (await db.Q<Vereinszeichen>().FirstOrDefaultAsync(z => z.OrganisationId == organisationId && z.EinheitId == einheitId, abbruch) is { } da)
        {
            da.GeaendertVon(vorgang);
            return da;
        }

        var neu = new Vereinszeichen { OrganisationId = organisationId, EinheitId = einheitId };
        neu.AngelegtVon(vorgang);
        db.Add(neu);
        return neu;
    }

    private async Task<NaechsteSchritte> SpeichernAsync(Guid? organisationId, string? farbe, string? schlachtruf, Guid? turnierId, Guid? link, CancellationToken abbruch)
    {
        farbe = string.IsNullOrWhiteSpace(farbe) ? null : farbe.Trim();
        schlachtruf = string.IsNullOrWhiteSpace(schlachtruf) ? null : schlachtruf.Trim();
        if (farbe is not null && !Zeichenregeln.Gueltig(farbe))
        {
            throw new FachlicherFehler("FARBE", "Bitte die Farbe über die Farbauswahl wählen.");
        }

        if (schlachtruf?.Length > Zeichenregeln.SchlachtrufHoechstens)
        {
            throw new FachlicherFehler("SCHLACHTRUF", $"Der Schlachtruf hat höchstens {Zeichenregeln.SchlachtrufHoechstens} Zeichen.");
        }

        var einheit = organisationId is null ? await EigeneEinheitAsync(abbruch) : (Guid?)null;
        var z = await ZeileAsync(db, organisationId, einheit, db.NeuerVorgang("Vereinszeichen gespeichert", ausfuehrung, zeit, zugangslink: link), abbruch);
        (z.Farbe, z.Schlachtruf) = (farbe?.ToLowerInvariant(), schlachtruf);
        await db.SaveChangesAsync(abbruch);
        Melden(turnierId);
        return NaechsteSchritte.Mit("Farbe und Schlachtruf sind gespeichert.");
    }

    private async Task<NaechsteSchritte> WappenAsync(Guid? organisationId, byte[]? inhalt, bool rechte, Guid? turnierId, Guid? link, CancellationToken abbruch)
    {
        if (inhalt is not null && !rechte)
        {
            throw new FachlicherFehler("RECHTE", "Bitte bestätigen, dass der Verein dieses Wappen hier zeigen darf.");
        }

        var einheit = organisationId is null ? await EigeneEinheitAsync(abbruch) : (Guid?)null;
        var name = organisationId is { } o ? await db.Q<Organisation>().Where(x => x.Id == o).Select(x => x.Name).FirstAsync(abbruch) : await VereinsprofilDienst.VereinsnameAsync(db, Vereinszeit.Heute(zeit), abbruch);
        var vorgang = db.NeuerVorgang(inhalt is null ? "Wappen entfernt" : "Wappen gespeichert", ausfuehrung, zeit, inhalt is null ? null : "Nutzungsrecht am Wappen bestätigt", zugangslink: link);
        var alt = await BildSetzenAsync(db, organisationId, einheit, inhalt, VersammlungsDienst.Kurz($"Wappen {name}", "Der Vereinsname ist zu lang"), vorgang, abbruch);
        await db.SaveChangesAsync(abbruch);
        await Bilder.LoeschenAsync(db, alt, abbruch);
        Melden(turnierId);
        return NaechsteSchritte.Mit(inhalt is null ? "Das Wappen ist entfernt, es erscheinen die Initialen." : "Das Wappen ist gespeichert und erscheint auf Monitor und Live-Seite.");
    }

    private void Melden(Guid? turnierId)
    {
        if (turnierId is { } t)
        {
            ereignisse.Melden(t);
        }
    }

    private async Task GastPruefenAsync(Guid turnierId, Guid organisationId, CancellationToken abbruch)
    {
        (await turniere.DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        if (!await db.Q<Turniermannschaft>().AnyAsync(m => m.TurnierId == turnierId && m.OrganisationId == organisationId && m.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("UNBEKANNT", "Dieser Verein nimmt an diesem Turnier nicht teil.");
        }
    }

    private async Task<Zugangslink> LinkAsync(string code, CancellationToken abbruch) =>
        await turniere.GeraetAsync(code, Zugangslinkart.Gastverein, abbruch) is { OrganisationId: not null } link ? link
            : throw new FachlicherFehler("LINK_UNGUELTIG", "Dieser Meldelink gilt nicht (mehr). Bitte bei der Turnierleitung nachfragen.");

    private async Task<Guid> EigeneEinheitAsync(CancellationToken abbruch) =>
        (await EigenerAsync(db, Vereinszeit.Heute(zeit), abbruch))?.EinheitId ?? throw new FachlicherFehler("KEIN_VEREIN", "Es ist noch kein Verein angelegt.");

    private static Task<Einheitsangaben?> EigenerAsync(Datenbank db, DateOnly heute, CancellationToken abbruch) =>
        db.Gueltig<Einheitsangaben>(heute).Where(e => e.Art == Einheitsart.Verein).FirstOrDefaultAsync(abbruch);

    private static Zeichenpflege Pflege(Guid? organisationId, string verein, Vereinszeichen? z) => new(organisationId, verein, Zeichenregeln.Ansicht(verein, z), z?.Farbe);
}
