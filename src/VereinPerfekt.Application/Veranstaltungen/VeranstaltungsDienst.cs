using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Application.Laeufe;
using VereinPerfekt.Application.Live;
using VereinPerfekt.Domain.Karten;
using VereinPerfekt.Domain.Laeufe;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;

namespace VereinPerfekt.Application.Veranstaltungen;

public sealed record Veranstaltungsentwurf(Guid EinheitId, string Name, string Ort, DateOnly Datum, TimeOnly? Beginn, string? Barrierefreiheit = null);

public sealed record Programmentwurf(Programmart Art, string Titel, TimeOnly? Beginn, TimeOnly? Ende, string? Ort);

/// <summary>Programmpunkt jeder Art. <paramref name="Link"/> führt zu Turnier oder Versammlung; <paramref name="Eigen"/> = hier änderbar; <paramref name="Stand"/> nur bei Versammlungen.</summary>
public sealed record Programmteil(Guid Id, string Art, string Titel, TimeOnly? Beginn, TimeOnly? Ende, string? Ort, string? Link, Programmart? Eigen, Versammlungsstand? Stand = null)
{
    /// <summary>Programmfolge eines Konzerts oder einer Vorstellung; lesen dürfen sie alle, die die Veranstaltung sehen.</summary>
    public string? Folge => Eigen is Programmart.Konzert or Programmart.Vorstellung ? $"veranstaltungen/programm/{Id}" : null;

    /// <summary>Seite der Leitung, wo <see cref="Link"/> auf die öffentliche Seite führt.</summary>
    public string? Verwalten => Art switch
    {
        Programmarten.Turnier => $"turniere/{Id}",
        Programmarten.Lauf => $"veranstaltungen/laeufe/{Id}",
        Programmarten.Kartenverkauf => $"veranstaltungen/karten/{Id}",
        _ => null,
    };
}

/// <summary>Arten von Programmpunkten mit eigener Tabelle; die übrigen heißen wie ihre <see cref="Programmart"/>.</summary>
public static class Programmarten
{
    public const string Turnier = "Turnier", Versammlung = "Versammlung", Lauf = "Lauf", Kartenverkauf = "Kartenverkauf";
}

public sealed record Personenwahl(Guid Id, string Name);

/// <param name="Programm">Welche Arten von Programmpunkten die Veranstaltung enthält, jede einmal. Die Veranstaltung selbst hat keine Art.</param>
public sealed record Veranstaltungszeile(Guid Id, string Name, Guid EinheitId, string Einheit, DateOnly Datum, TimeOnly? Beginn, string Ort, bool Abgesagt, bool Leite, IReadOnlyList<string> Programm);

public sealed record Veranstaltungsliste(IReadOnlyList<Veranstaltungszeile> Kommende, IReadOnlyList<Veranstaltungszeile> Vergangene, bool DarfAnlegen);

public sealed record Veranstaltungsansicht(Guid Id, string Einheit, Veranstaltungsentwurf Angaben, bool Abgesagt, Freigabe Leiten, Freigabe Aendern, Freigabe Absagen,
    IReadOnlyList<Programmteil> Programm, IReadOnlyList<Personenwahl> Leitung, IReadOnlyList<Personenwahl> Waehlbar);

/// <summary>Veranstaltungen als Rahmen mit Programm und Leitung (Modul 14, FA-1404, FA-1408). Aufgaben und Schichten haben eigene Dienste.</summary>
public sealed class VeranstaltungsDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, TurnierDienst turniere, Postausgang postausgang)
{
    public DateOnly Heute => Vereinszeit.Heute(zeit);

    // ---- Rechte ----

    public async Task<Freigabe> LeitenAsync(Guid id, CancellationToken abbruch = default) => await LeitenAsync(await LadenAsync(id, abbruch), abbruch);

    /// <summary>Leitung: benannte Personen und die Leitung der verantwortlichen Einheit, dazu Vorstand und Geschäftsführung.</summary>
    internal async Task<Freigabe> LeitenAsync(Veranstaltung v, CancellationToken abbruch)
    {
        if (ausfuehrung.PersonId is not { } ich)
        {
            return Freigabe.Nein("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
        }

        return await db.Q<Veranstaltungsleitung>().AnyAsync(l => l.VeranstaltungId == v.Id && l.PersonId == ich && l.BeendetDurchId == null, abbruch)
               || (await turniere.DarfEinheitLeitenAsync(v.EinheitId, abbruch)).Erlaubt
            ? Freigabe.Ja
            : Freigabe.Nein("KEINE_VERANSTALTUNGSLEITUNG", "Das macht die Veranstaltungsleitung.", "Veranstaltungsleitung, Leitung der Abteilung oder Gruppe, Vorstand, Geschäftsführung");
    }

    /// <summary>Lädt zum Ändern; abgesagte Veranstaltungen bleiben, wie sie sind.</summary>
    internal async Task<Veranstaltung> ZumLeitenAsync(Guid id, CancellationToken abbruch)
    {
        var v = await LadenAsync(id, abbruch);
        (await LeitenAsync(v, abbruch)).Sicherstellen();
        return v.Beendet ? throw new FachlicherFehler("ABGESAGT", "Diese Veranstaltung ist abgesagt.") : v;
    }

    /// <summary>Gremien, deren Veranstaltungen nur ihre Mitglieder sehen, und Veranstaltungen mit einer Versammlung, zu der noch nicht eingeladen ist.</summary>
    private static async Task<(HashSet<Guid> Gremien, HashSet<Guid> Uneingeladen)> VerdeckteAsync(Datenbank db, DateOnly heute, IReadOnlyCollection<Guid> ids, CancellationToken abbruch)
    {
        var gremien = (await db.Gueltig<Einheitsangaben>(heute).Where(e => e.Art == Einheitsart.Gremium).Select(e => e.EinheitId).ToListAsync(abbruch)).ToHashSet();
        var uneingeladen = (await db.Q<Versammlung>().Where(s => ids.Contains(s.VeranstaltungId) && !db.Q<Versammlungseinladung>().Any(e => e.VersammlungId == s.Id))
            .Select(s => s.VeranstaltungId).ToListAsync(abbruch)).ToHashSet();
        var programm = await ProgrammartenAsync(db, uneingeladen, abbruch);
        uneingeladen.RemoveWhere(id => programm[id].Any(a => a != Programmarten.Versammlung) || !programm.Contains(id));   // es findet auch anderes statt
        return (gremien, uneingeladen);
    }

    /// <summary>Namen der Veranstaltungen, die jedes Mitglied sieht, z. B. für den Belegungsplan.</summary>
    internal static async Task<Dictionary<Guid, string>> FuerAlleSichtbarAsync(Datenbank db, DateOnly heute, IReadOnlyCollection<Guid> ids, CancellationToken abbruch)
    {
        var (gremien, uneingeladen) = await VerdeckteAsync(db, heute, ids, abbruch);
        return await db.Q<Veranstaltung>().Where(v => ids.Contains(v.Id) && !gremien.Contains(v.EinheitId) && !uneingeladen.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.Name, abbruch);
    }

    /// <summary>Hängen noch Räume an der Veranstaltung? Sie wandern nicht mit und fallen nicht von selbst weg.</summary>
    private Task<bool> HatRaeumeAsync(Guid id, CancellationToken abbruch)
    {
        var jetzt = zeit.GetUtcNow();
        return db.Q<Domain.Termine.Raumreservierung>().AnyAsync(r => r.VeranstaltungId == id && r.BeendetDurchId == null && r.Ende > jetzt, abbruch);
    }

    /// <summary>
    /// Den Rahmen sehen alle Angemeldeten; bei Gremien nur deren Mitglieder und die Leitung, vor der Einladung zu einer Versammlung nur die Leitung,
    /// wenn sonst nichts im Programm steht.
    /// Wer eine Aufgabe hat, sieht ihn immer.
    /// </summary>
    private async Task<List<(Veranstaltung V, bool Leite)>> SichtbareAsync(IReadOnlyCollection<Veranstaltung> alle, CancellationToken abbruch)
    {
        var ich = Angemeldet();
        var ids = alle.Select(v => v.Id).ToList();
        var leite = (await db.Q<Veranstaltungsleitung>().Where(l => l.PersonId == ich && l.BeendetDurchId == null).Select(l => l.VeranstaltungId).ToListAsync(abbruch)).ToHashSet();
        var einheiten = (await turniere.EinheitenZumLeitenAsync(abbruch)).Select(e => e.EinheitId).ToHashSet();
        var meine = await Versammlungsrechte.MeineEinheitenAsync(db, ich, Heute, abbruch);
        var (gremien, uneingeladen) = await VerdeckteAsync(db, Heute, ids, abbruch);
        var aufgaben = await db.Q<Aufgabe>().AsNoTracking().Where(a => a.PersonId == ich && a.BeendetDurchId == null && a.Ebene != null).ToListAsync(abbruch);
        var mitAufgabe = (await Aufgabenbezug.VeranstaltungenAsync(db, aufgaben, abbruch)).Values.Select(b => b.Veranstaltung.Id).ToHashSet();
        return alle.Select(v => (V: v, Leite: leite.Contains(v.Id) || einheiten.Contains(v.EinheitId)))
            .Where(x => x.Leite || mitAufgabe.Contains(x.V.Id) || (!uneingeladen.Contains(x.V.Id) && (!gremien.Contains(x.V.EinheitId) || meine.Contains(x.V.EinheitId)))).ToList();
    }

    // ---- Lesen ----

    public async Task<Veranstaltungsliste> ListeAsync(CancellationToken abbruch = default)
    {
        Angemeldet();
        var alle = await db.Q<Veranstaltung>().AsNoTracking().Where(v => v.OrganisationId == null).ToListAsync(abbruch);
        var namen = await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);
        var sichtbar = await SichtbareAsync(alle, abbruch);
        var programm = await ProgrammartenAsync(db, sichtbar.Select(x => x.V.Id).ToList(), abbruch);
        var zeilen = sichtbar.Select(x => new Veranstaltungszeile(x.V.Id, x.V.Name, x.V.EinheitId, namen.GetValueOrDefault(x.V.EinheitId, "?"), x.V.Datum, x.V.Beginn, x.V.Ort, x.V.Beendet, x.Leite, programm[x.V.Id].ToList())).ToList();
        return new(zeilen.Where(z => z.Datum >= Heute).OrderBy(z => z.Datum).ThenBy(z => z.Beginn).ToList(), zeilen.Where(z => z.Datum < Heute).OrderByDescending(z => z.Datum).ToList(),
            (await turniere.DarfAnlegenAsync(abbruch)).Erlaubt);
    }

    /// <summary>Einheiten, für die die angemeldete Person Veranstaltungen anlegen darf.</summary>
    public Task<IReadOnlyList<Einheitsangaben>> EinheitenAsync(CancellationToken abbruch = default) => turniere.EinheitenZumLeitenAsync(abbruch);

    public async Task<Veranstaltungsansicht> AnsichtAsync(Guid id, CancellationToken abbruch = default)
    {
        var v = await SehenAsync(id, abbruch);
        var leiten = await LeitenAsync(v, abbruch);
        var einheit = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.EinheitId == v.EinheitId).Select(e => e.Name).FirstOrDefaultAsync(abbruch) ?? "?";
        var leitung = await db.Q<Veranstaltungsleitung>().Where(l => l.VeranstaltungId == id && l.BeendetDurchId == null).Select(l => l.PersonId).ToListAsync(abbruch);
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, leitung, abbruch);
        var offen = leiten.Erlaubt && v.Beendet ? Freigabe.Nein("ABGESAGT", "Diese Veranstaltung ist abgesagt.") : leiten;
        return new(id, einheit, new(v.EinheitId, v.Name, v.Ort, v.Datum, v.Beginn, v.Barrierefreiheit), v.Beendet, offen, offen.Erlaubt ? await AendernDarfAsync(v, abbruch) : offen, offen.Erlaubt ? await AbsagenDarfAsync(v, abbruch) : offen,
            await ProgrammAsync(v, abbruch), leitung.Select(p => new Personenwahl(p, namen.GetValueOrDefault(p, "?"))).OrderBy(p => p.Name, StringComparer.CurrentCulture).ToList(),
            offen.Erlaubt ? await WaehlbareAsync(v, abbruch) : []);
    }

    /// <summary>
    /// Welche Arten von Programmpunkten in den Veranstaltungen stecken, jede einmal. Eine abgesagte Versammlung zählt mit, wenn die ganze Veranstaltung
    /// abgesagt ist; sonst fände niemand die abgesagte Sitzung wieder.
    /// </summary>
    internal static async Task<ILookup<Guid, string>> ProgrammartenAsync(Datenbank db, IReadOnlyCollection<Guid> ids, CancellationToken abbruch)
    {
        var alle = (await db.Q<Versammlung>().Where(s => ids.Contains(s.VeranstaltungId) && (s.BeendetDurchId == null || db.Q<Veranstaltung>().Any(v => v.Id == s.VeranstaltungId && v.BeendetDurchId != null)))
                .Select(s => s.VeranstaltungId).ToListAsync(abbruch)).Select(id => (Id: id, Art: Programmarten.Versammlung))
            .Concat((await db.Q<Turnier>().Where(t => ids.Contains(t.VeranstaltungId)).Select(t => t.VeranstaltungId).ToListAsync(abbruch)).Select(id => (Id: id, Art: Programmarten.Turnier)))
            .Concat((await db.Q<Lauf>().Where(l => ids.Contains(l.VeranstaltungId) && l.BeendetDurchId == null).Select(l => l.VeranstaltungId).ToListAsync(abbruch)).Select(id => (Id: id, Art: Programmarten.Lauf)))
            .Concat((await db.Q<Programmpunkt>().Where(p => ids.Contains(p.VeranstaltungId) && p.BeendetDurchId == null).Select(p => new { p.VeranstaltungId, p.Art }).ToListAsync(abbruch)).Select(p => (Id: p.VeranstaltungId, Art: Anzeige.Text(p.Art))))
            .Concat((await db.Q<Kartenverkauf>().Where(k => ids.Contains(k.VeranstaltungId) && k.BeendetDurchId == null).Select(k => k.VeranstaltungId).ToListAsync(abbruch)).Select(id => (Id: id, Art: Programmarten.Kartenverkauf)));
        return alle.Distinct().ToLookup(x => x.Id, x => x.Art);
    }

    /// <summary>Das ganze Programm: Turniere, Versammlungen und einfache Programmpunkte.</summary>
    private async Task<IReadOnlyList<Programmteil>> ProgrammAsync(Veranstaltung v, CancellationToken abbruch)
    {
        var versammlungen = await db.Q<Versammlung>().AsNoTracking().Where(s => s.VeranstaltungId == v.Id && s.BeendetDurchId == null).ToListAsync(abbruch);
        var ids = versammlungen.Select(s => s.Id).ToList();
        var eingeladen = await db.Q<Versammlungseinladung>().Where(x => ids.Contains(x.VersammlungId)).Select(x => x.VersammlungId).Distinct().ToListAsync(abbruch);
        if (eingeladen.Count < ids.Count && !(await Versammlungsrechte.VorbereitenAsync(db, ausfuehrung, Heute, v.EinheitId, abbruch)).Erlaubt)
        {
            versammlungen.RemoveAll(s => !eingeladen.Contains(s.Id));   // Mitglieder sehen sie ab der Einladung
        }

        var teile = (await db.Q<Turnier>().AsNoTracking().Where(t => t.VeranstaltungId == v.Id).ToListAsync(abbruch))
            .Select(t => new Programmteil(t.Id, Programmarten.Turnier, t.Bezeichnung ?? v.Name, t.Beginn, null, null, $"turniere/{t.Id}/live", null))
            .Concat(versammlungen
                .Select(s => new Programmteil(s.Id, Programmarten.Versammlung, v.Name, s.Beginn, null, null, $"versammlungen/{s.Id}", null, VersammlungsDienst.Stand(s, eingeladen.Contains(s.Id)))))
            .Concat((await db.Q<Programmpunkt>().AsNoTracking().Where(p => p.VeranstaltungId == v.Id && p.BeendetDurchId == null).ToListAsync(abbruch))
                .Select(p => new Programmteil(p.Id, Anzeige.Text(p.Art), p.Titel, p.Beginn, p.Ende, p.Ort, null, p.Art)))
            .Concat((await db.Q<Lauf>().AsNoTracking().Where(l => l.VeranstaltungId == v.Id && l.BeendetDurchId == null).ToListAsync(abbruch))
                .Select(l => new Programmteil(l.Id, Programmarten.Lauf, l.Bezeichnung, v.Beginn, null, null, $"lauf/{LiveVerteiler.Code(l.Id)}", null)))
            .Concat((await db.Q<Kartenverkauf>().AsNoTracking().Where(k => k.VeranstaltungId == v.Id && k.BeendetDurchId == null).ToListAsync(abbruch))
                .Select(k => new Programmteil(k.Id, Programmarten.Kartenverkauf, k.Bezeichnung, k.Beginn, null, null, $"karten/{LiveVerteiler.Code(k.Id)}", null)));
        return teile.OrderBy(t => t.Beginn ?? TimeOnly.MaxValue).ThenBy(t => t.Titel, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>Wer Leitung oder Aufgaben übernehmen kann: volljährige Mitglieder der Einheit und der übergeordneten, deren Funktionen und Eltern von Mitgliedern der Einheit.</summary>
    internal async Task<IReadOnlyList<Personenwahl>> WaehlbareAsync(Veranstaltung v, CancellationToken abbruch)
    {
        var um = await EinheitenUmAsync(db, Heute, v.EinheitId, abbruch);
        var mitglieder = await db.Gueltig<Mitgliedschaft>(Heute).Where(m => um.Contains(m.EinheitId)).Select(m => new { m.PersonId, m.EinheitId }).ToListAsync(abbruch);
        var funktionen = await db.Gueltig<Funktion>(Heute).Where(f => um.Contains(f.EinheitId)).Select(f => f.PersonId).ToListAsync(abbruch);
        var kinder = mitglieder.Where(m => m.EinheitId == v.EinheitId).Select(m => m.PersonId).ToList();
        var eltern = (await Familienrechte.ZustellberechtigteAsync(db, Heute, kinder, abbruch)).SelectMany(g => g);
        var alle = mitglieder.Select(m => m.PersonId).Concat(funktionen).Concat(eltern).Distinct().ToList();
        var erwachsene = await Familienrechte.VolljaehrigeAsync(db, Heute, alle, abbruch);
        return (await Versammlungsrechte.NamenAsync(db, Heute, erwachsene, abbruch)).Select(n => new Personenwahl(n.Key, n.Value)).OrderBy(p => p.Name, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>Die Einheit, alle übergeordneten und deren Gremien: Dort sitzen die Rollen, die eine Veranstaltung der Einheit betreffen.</summary>
    internal static async Task<HashSet<Guid>> EinheitenUmAsync(Datenbank db, DateOnly heute, Guid einheitId, CancellationToken abbruch)
    {
        var alle = await db.Gueltig<Einheitsangaben>(heute).ToDictionaryAsync(e => e.EinheitId, abbruch);
        var um = new HashSet<Guid>();
        for (Guid? e = einheitId; e is { } id && um.Add(id); e = alle.GetValueOrDefault(id)?.UebergeordneteEinheitId)
        {
        }

        um.UnionWith(alle.Values.Where(e => e.Art == Einheitsart.Gremium && e.UebergeordneteEinheitId is { } o && um.Contains(o)).Select(e => e.EinheitId).ToList());
        return um;
    }

    // ---- Anlegen und Ändern ----

    public async Task<(Guid Id, NaechsteSchritte Schritte)> AnlegenAsync(Veranstaltungsentwurf e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        await AnlegenSicherstellenAsync(e.EinheitId, abbruch);
        Pruefen(e);
        var v = new Veranstaltung { EinheitId = e.EinheitId, Name = e.Name.Trim(), Ort = e.Ort.Trim(), Datum = e.Datum, Beginn = e.Beginn };
        var vorgang = db.NeuerVorgang("Veranstaltung angelegt", ausfuehrung, zeit);
        v.AngelegtVon(vorgang);
        BarrierefreiheitSetzen(v, e.Barrierefreiheit, vorgang);
        db.Add(v);
        await db.SaveChangesAsync(abbruch);
        return (v.Id, Schritte(v.Id, $"„{v.Name}“ ist angelegt.", "Programm und Checkliste füllen"));
    }

    internal async Task AnlegenSicherstellenAsync(Guid einheitId, CancellationToken abbruch)
    {
        if (!(await turniere.DarfEinheitLeitenAsync(einheitId, abbruch)).Erlaubt)
        {
            throw new FachlicherFehler("NICHT_ANLEGEN", "Veranstaltungen legen Vorstand, Geschäftsführung und die Leitung der Abteilung oder Gruppe an.", "Vorstand, Geschäftsführung, Abteilungsleitung");
        }
    }

    public async Task<NaechsteSchritte> AendernAsync(Guid id, Veranstaltungsentwurf e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        var v = await ZumLeitenAsync(id, abbruch);
        (await AendernDarfAsync(v, abbruch)).Sicherstellen();
        Pruefen(e);
        var verlegt = v.Datum != e.Datum;
        (v.Name, v.Ort, v.Datum, v.Beginn) = (e.Name.Trim(), e.Ort.Trim(), e.Datum, e.Beginn);
        var vorgang = db.NeuerVorgang("Veranstaltung geändert", ausfuehrung, zeit);
        BarrierefreiheitSetzen(v, e.Barrierefreiheit, vorgang);
        v.GeaendertVon(vorgang);
        var helfer = verlegt ? await SchichtDienst.AlleHelferAsync(db, postausgang, vorgang, Heute, v, $"Verlegt: {v.Name}",
            $"„{v.Name}“ ist auf den {v.Datum:dd.MM.yyyy} verlegt, Ihre Schicht wandert mit. Wenn Sie da nicht können, tragen Sie sich bitte aus.", abbruch) : 0;
        var gaeste = verlegt ? await BestellDienst.AlleBenachrichtigenAsync(db, postausgang, vorgang, v.Id, $"Verlegt: {v.Name}",
            $"„{v.Name}“ ist auf den {v.Datum:dd.MM.yyyy} verlegt, Ihre Anmeldung und Ihre Karten gelten weiter. Wenn Sie da nicht können, sagen Sie bitte über Ihren persönlichen Link ab.", abbruch) : 0;
        await db.SaveChangesAsync(abbruch);
        return Schritte(id, verlegt ? $"„{v.Name}“ ist auf den {v.Datum:dd.MM.yyyy} verlegt. Checkliste und Schichten sind mitgewandert.{(helfer > 0 ? $" Helfer benachrichtigt: {helfer}." : "")}{(gaeste > 0 ? $" Gäste benachrichtigt: {gaeste}; bitte Meldeschluss und Verkaufszeit prüfen." : "")}{(await HatRaeumeAsync(id, abbruch) ? " Die reservierten Räume wandern nicht mit; bitte neu reservieren." : "")}" : "Die Angaben sind gespeichert.");
    }

    public async Task<NaechsteSchritte> AbsagenAsync(Guid id, string? grund, CancellationToken abbruch = default)
    {
        var v = await ZumLeitenAsync(id, abbruch);
        (await AbsagenDarfAsync(v, abbruch)).Sicherstellen();
        var lage = (await Termine.Terminstaende.LadenAsync(db, [id], abbruch)).GetValueOrDefault(id);
        if (lage?.Stand == Domain.Termine.Terminzusage.Angefragt)
        {
            throw new FachlicherFehler("VORABANFRAGE", "Das ist noch eine Vorabanfrage. Bitte dort „Nicht teilnehmen“ wählen, dann bekommen alle Gefragten Bescheid.");
        }

        grund = VersammlungsDienst.Kurz(grund, "Bitte einen Grund angeben, die Helfer lesen ihn");
        var vorgang = db.NeuerVorgang("Veranstaltung abgesagt", ausfuehrung, zeit, grund);
        v.BeendetVon(vorgang);
        var helfer = await SchichtDienst.AlleHelferAsync(db, postausgang, vorgang, Heute, v, $"Abgesagt: {v.Name}", $"„{v.Name}“ am {v.Datum:dd.MM.yyyy} fällt aus, Ihre Schicht entfällt. Grund: {grund}", abbruch);
        var gaeste = await BestellDienst.AlleBenachrichtigenAsync(db, postausgang, vorgang, v.Id, $"Abgesagt: {v.Name}", $"„{v.Name}“ am {v.Datum:dd.MM.yyyy} fällt leider aus. Grund: {grund}\n\nWie es mit schon gezahltem Geld weitergeht, sagt Ihnen der Verein.", abbruch);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"„{v.Name}“ ist abgesagt.{(helfer > 0 ? $" Helfer benachrichtigt: {helfer}." : "")}{(gaeste > 0 ? $" Gäste benachrichtigt: {gaeste}." : "")}{(lage is null ? "" : " Bitte auch dem Veranstalter absagen.")}{(await HatRaeumeAsync(id, abbruch) ? " Dafür sind noch Räume reserviert; bitte aufheben." : "")}", new Folgeschritt("Veranstaltungen", "/veranstaltungen", true));
    }

    private async Task<Freigabe> AendernDarfAsync(Veranstaltung v, CancellationToken abbruch) =>
        await db.Q<Versammlung>().AnyAsync(s => s.VeranstaltungId == v.Id && s.BeendetDurchId == null, abbruch)
            ? Freigabe.Nein("VERSAMMLUNG", "Tag, Ort und Name ändern Sie bei der Versammlung, weil davon die Ladungsfrist abhängt.")
            : await db.Q<Spiel>().AnyAsync(s => db.Q<Turnier>().Any(t => t.Id == s.TurnierId && t.VeranstaltungId == v.Id), abbruch)
                ? Freigabe.Nein("SPIELPLAN_STEHT", "Das Turnier ist schon ausgelost, der Spielplan hängt an Tag und Uhrzeit.") : Freigabe.Ja;

    internal async Task<Freigabe> AbsagenDarfAsync(Veranstaltung v, CancellationToken abbruch) =>
        v.Datum < Heute ? Freigabe.Nein("VORBEI", "Die Veranstaltung ist vorbei.")
            : await db.Q<Versammlung>().AnyAsync(s => s.VeranstaltungId == v.Id && s.BeendetDurchId == null, abbruch) ? Freigabe.Nein("VERSAMMLUNG", "Sagen Sie zuerst die Versammlung ab, die Eingeladenen bekommen dann Bescheid.")
            : await db.Q<Turnier>().AnyAsync(t => t.VeranstaltungId == v.Id, abbruch) ? Freigabe.Nein("TURNIER", "Zu dieser Veranstaltung gehört ein Turnier. Das lässt sich noch nicht absagen.") : Freigabe.Ja;

    // ---- Programm und Leitung ----

    public async Task<NaechsteSchritte> ProgrammpunktAnlegenAsync(Guid id, Programmentwurf e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        await ZumLeitenAsync(id, abbruch);
        var p = new Programmpunkt { VeranstaltungId = id };
        Uebernehmen(p, e);
        p.AngelegtVon(db.NeuerVorgang("Programmpunkt angelegt", ausfuehrung, zeit));
        db.Add(p);
        await db.SaveChangesAsync(abbruch);
        return Schritte(id, $"„{p.Titel}“ steht im Programm.");
    }

    public async Task<NaechsteSchritte> ProgrammpunktAendernAsync(Guid punktId, Programmentwurf e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        var p = await PunktZumLeitenAsync(punktId, abbruch);
        Uebernehmen(p, e);
        p.GeaendertVon(db.NeuerVorgang("Programmpunkt geändert", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return Schritte(p.VeranstaltungId, "Der Programmpunkt ist geändert.");
    }

    /// <summary>Streicht den Programmpunkt; seine Aufgaben entfallen mit ihm.</summary>
    public async Task<NaechsteSchritte> ProgrammpunktEntfernenAsync(Guid punktId, CancellationToken abbruch = default)
    {
        var p = await PunktZumLeitenAsync(punktId, abbruch);
        p.BeendetVon(db.NeuerVorgang("Programmpunkt gestrichen", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return Schritte(p.VeranstaltungId, $"„{p.Titel}“ ist aus dem Programm genommen.");
    }

    public async Task<NaechsteSchritte> LeitungBenennenAsync(Guid id, Guid personId, CancellationToken abbruch = default)
    {
        var v = await ZumLeitenAsync(id, abbruch);
        if ((await WaehlbareAsync(v, abbruch)).FirstOrDefault(p => p.Id == personId) is not { } person)
        {
            throw new FachlicherFehler("PERSON_PASST_NICHT", "Leiten können volljährige Mitglieder, Eltern und Funktionsträger.");
        }

        if (await db.Q<Veranstaltungsleitung>().AnyAsync(l => l.VeranstaltungId == id && l.PersonId == personId && l.BeendetDurchId == null, abbruch))
        {
            return Schritte(id, $"{person.Name} gehört schon zur Leitung.");
        }

        var l = new Veranstaltungsleitung { VeranstaltungId = id, PersonId = personId };
        l.AngelegtVon(db.NeuerVorgang("Veranstaltungsleitung benannt", ausfuehrung, zeit));
        db.Add(l);
        await db.SaveChangesAsync(abbruch);
        return Schritte(id, $"{person.Name} leitet die Veranstaltung jetzt mit.");
    }

    public async Task<NaechsteSchritte> LeitungBeendenAsync(Guid id, Guid personId, CancellationToken abbruch = default)
    {
        await ZumLeitenAsync(id, abbruch);
        if (await db.Q<Veranstaltungsleitung>().FirstOrDefaultAsync(l => l.VeranstaltungId == id && l.PersonId == personId && l.BeendetDurchId == null, abbruch) is { } leitung)
        {
            leitung.BeendetVon(db.NeuerVorgang("Veranstaltungsleitung beendet", ausfuehrung, zeit));
            await db.SaveChangesAsync(abbruch);
        }

        return Schritte(id, "Die Leitung ist geändert.");
    }

    // ---- Helfer ----

    internal async Task<Veranstaltung> SehenAsync(Guid id, CancellationToken abbruch)
    {
        var v = await LadenAsync(id, abbruch);
        return (await SichtbareAsync([v], abbruch)).Count > 0 ? v
            : throw new FachlicherFehler("NICHT_SICHTBAR", "Diese Veranstaltung sehen nur die Beteiligten.", abhilfe: new("Veranstaltungen", "veranstaltungen"));
    }

    internal async Task<Veranstaltung> LadenAsync(Guid id, CancellationToken abbruch) =>
        await db.Q<Veranstaltung>().FirstOrDefaultAsync(v => v.Id == id && v.OrganisationId == null, abbruch)
        ?? throw new FachlicherFehler("VERANSTALTUNG_UNBEKANNT", "Diese Veranstaltung gibt es nicht.", abhilfe: new("Veranstaltungen", "veranstaltungen"));

    private async Task<Programmpunkt> PunktZumLeitenAsync(Guid id, CancellationToken abbruch)
    {
        var p = await db.Q<Programmpunkt>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diesen Programmpunkt gibt es nicht mehr.");
        await ZumLeitenAsync(p.VeranstaltungId, abbruch);
        return p;
    }

    private static void Uebernehmen(Programmpunkt p, Programmentwurf e)
    {
        if (!Enum.IsDefined(e.Art) || (e.Ende is not null && (e.Beginn is null || e.Ende == e.Beginn)) || e.Ort?.Length > 200)
        {
            throw new FachlicherFehler("PROGRAMMPUNKT_UNVOLLSTAENDIG", "Zu einem Ende gehört ein Beginn, der davon abweicht.");
        }

        (p.Art, p.Titel, p.Beginn, p.Ende, p.Ort) = (e.Art, VersammlungsDienst.Kurz(e.Titel, "Bitte sagen, was stattfindet"), e.Beginn, e.Ende, VersammlungsDienst.Leer(e.Ort));
    }

    /// <summary>Auch Lauf und Kartenverkauf zeigen und ändern diese Angabe.</summary>
    internal static void BarrierefreiheitSetzen(Veranstaltung v, string? text, Vorgang vorgang)
    {
        text = VersammlungsDienst.Leer(text);
        if (text?.Length > 400)
        {
            throw new FachlicherFehler("ZU_LANG", "Hinweise dürfen höchstens 400 Zeichen haben.");
        }

        if (text != v.Barrierefreiheit)
        {
            v.Barrierefreiheit = text;
            v.GeaendertVon(vorgang);
        }
    }

    internal void Pruefen(Veranstaltungsentwurf e)
    {
        VersammlungsDienst.Kurz(e.Name, "Bitte einen Namen angeben, z. B. „Sommerfest“");
        VersammlungsDienst.Kurz(e.Ort, "Bitte einen Ort angeben");
        if (e.Datum < Heute || e.Datum > Heute.AddYears(5))
        {
            throw new FachlicherFehler("TAG_UNGUELTIG", "Bitte einen Tag ab heute angeben.");
        }
    }

    private Guid Angemeldet() => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    internal static NaechsteSchritte Schritte(Guid id, string meldung, string weiter = "Zur Veranstaltung") => NaechsteSchritte.Mit(meldung, new Folgeschritt(weiter, $"/veranstaltungen/{id}", true));
}
