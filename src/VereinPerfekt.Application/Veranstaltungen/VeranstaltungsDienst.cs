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

/// <summary>Zeitraum und Ort der Veranstaltung, aus denen ein Teil seinen Tag und seinen Ort wählt.</summary>
public sealed record Tagesrahmen(DateOnly Von, int Tage, string Ort)
{
    public IEnumerable<DateOnly> Alle => Enumerable.Range(0, Tage).Select(Von.AddDays);

    internal static Tagesrahmen Aus(Veranstaltung v) => new(v.ErsterTag, v.Tage, v.Ort);
}

/// <param name="Datum">Erster Tag.</param>
/// <param name="Tage">Dauer in Tagen.</param>
public sealed record Veranstaltungsentwurf(Guid EinheitId, string Name, string Ort, DateOnly Datum, TimeOnly? Beginn, string? Barrierefreiheit = null, int Tage = 1);

public sealed record Programmentwurf(Programmart Art, string Titel, TimeOnly? Beginn, TimeOnly? Ende, string? Ort, int Tagversatz = 0);

/// <summary>Programmpunkt jeder Art. <paramref name="Link"/> führt zu Turnier oder Versammlung; <paramref name="Eigen"/> = hier änderbar; <paramref name="Stand"/> nur bei Versammlungen; <paramref name="Ort"/> nur, wenn er vom Ort der Veranstaltung abweicht.</summary>
public sealed record Programmteil(Guid Id, string Art, string Titel, DateOnly Tag, TimeOnly? Beginn, TimeOnly? Ende, string? Ort, string? Link, Programmart? Eigen, Versammlungsstand? Stand = null)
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
public sealed record Veranstaltungszeile(Guid Id, string Name, Guid EinheitId, string Einheit, DateOnly Datum, TimeOnly? Beginn, string Ort, bool Abgesagt, bool Leite, IReadOnlyList<string> Programm, DateOnly Bis)
{
    public string Zeitraum => Veranstaltungstage.Text(Datum, Bis);
}

public sealed record Veranstaltungsliste(IReadOnlyList<Veranstaltungszeile> Kommende, IReadOnlyList<Veranstaltungszeile> Vergangene, bool DarfAnlegen);

public sealed record Veranstaltungsansicht(Guid Id, string Einheit, Veranstaltungsentwurf Angaben, bool Abgesagt, Freigabe Leiten, Freigabe Aendern, Freigabe Absagen,
    IReadOnlyList<Programmteil> Programm, IReadOnlyList<Personenwahl> Leitung, IReadOnlyList<Personenwahl> Waehlbar, Freigabe Verlegen)
{
    public DateOnly Bis => Angaben.Datum.AddDays(Angaben.Tage - 1);

    public bool Mehrtaegig => Angaben.Tage > 1;

    public Tagesrahmen Rahmen => new(Angaben.Datum, Angaben.Tage, Angaben.Ort);

    /// <summary>Alle Tage der Veranstaltung mit ihrem Programm, auch leere.</summary>
    public IEnumerable<(DateOnly Tag, IReadOnlyList<Programmteil> Teile)> Programmtage =>
        Enumerable.Range(0, Angaben.Tage).Select(i => Angaben.Datum.AddDays(i)).Select(t => (t, (IReadOnlyList<Programmteil>)[.. Programm.Where(p => p.Tag == t)]));
}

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
        var zeilen = sichtbar.Select(x => new Veranstaltungszeile(x.V.Id, x.V.Name, x.V.EinheitId, namen.GetValueOrDefault(x.V.EinheitId, "?"), x.V.ErsterTag, x.V.Beginn, x.V.Ort, x.V.Beendet, x.Leite, programm[x.V.Id].ToList(), x.V.LetzterTag)).ToList();
        return new(zeilen.Where(z => z.Bis >= Heute).OrderBy(z => z.Datum).ThenBy(z => z.Beginn).ToList(), zeilen.Where(z => z.Bis < Heute).OrderByDescending(z => z.Datum).ToList(),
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
        return new(id, einheit, new(v.EinheitId, v.Name, v.Ort, v.ErsterTag, v.Beginn, v.Barrierefreiheit, v.Tage), v.Beendet, offen, offen, offen.Erlaubt ? await AbsagenDarfAsync(v, abbruch) : offen,
            await ProgrammAsync(v, abbruch), leitung.Select(p => new Personenwahl(p, namen.GetValueOrDefault(p, "?"))).OrderBy(p => p.Name, StringComparer.CurrentCulture).ToList(),
            offen.Erlaubt ? await WaehlbareAsync(v, abbruch) : [], offen.Erlaubt ? await VerlegenDarfAsync(v, abbruch) : offen);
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
    /// <param name="alle">Auch Versammlungen, zu denen noch nicht eingeladen ist.</param>
    internal async Task<IReadOnlyList<Programmteil>> ProgrammAsync(Veranstaltung v, CancellationToken abbruch, bool alle = false)
    {
        var versammlungen = await db.Q<Versammlung>().AsNoTracking().Where(s => s.VeranstaltungId == v.Id && s.BeendetDurchId == null).ToListAsync(abbruch);
        var ids = versammlungen.Select(s => s.Id).ToList();
        var eingeladen = await db.Q<Versammlungseinladung>().Where(x => ids.Contains(x.VersammlungId)).Select(x => x.VersammlungId).Distinct().ToListAsync(abbruch);
        if (!alle && eingeladen.Count < ids.Count && !(await Versammlungsrechte.VorbereitenAsync(db, ausfuehrung, Heute, v.EinheitId, abbruch)).Erlaubt)
        {
            versammlungen.RemoveAll(s => !eingeladen.Contains(s.Id));   // Mitglieder sehen sie ab der Einladung
        }

        var starts = await db.Q<Laufwettbewerb>().Where(w => w.BeendetDurchId == null && db.Q<Lauf>().Any(l => l.Id == w.LaufId && l.VeranstaltungId == v.Id)).GroupBy(w => w.LaufId)
            .Select(g => new { g.Key, Erster = g.Min(w => w.Beginn) }).ToDictionaryAsync(x => x.Key, x => x.Erster, abbruch);
        var teile = (await db.Q<Turnier>().AsNoTracking().Where(t => t.VeranstaltungId == v.Id).ToListAsync(abbruch))
            .Select(t => new Programmteil(t.Id, Programmarten.Turnier, t.Bezeichnung ?? v.Name, v.Tag(t), t.Beginn, null, t.Ort, $"turniere/{t.Id}/live", null))
            .Concat(versammlungen
                .Select(s => new Programmteil(s.Id, Programmarten.Versammlung, s.Bezeichnung ?? v.Name, v.Tag(s), s.Beginn, null, s.Ort, $"versammlungen/{s.Id}", null, VersammlungsDienst.Stand(s, eingeladen.Contains(s.Id)))))
            .Concat((await db.Q<Programmpunkt>().AsNoTracking().Where(p => p.VeranstaltungId == v.Id && p.BeendetDurchId == null).ToListAsync(abbruch))
                .Select(p => new Programmteil(p.Id, Anzeige.Text(p.Art), p.Titel, v.Tag(p), p.Beginn, p.Ende, p.Ort, null, p.Art)))
            .Concat((await db.Q<Lauf>().AsNoTracking().Where(l => l.VeranstaltungId == v.Id && l.BeendetDurchId == null).ToListAsync(abbruch))
                .Select(l => new Programmteil(l.Id, Programmarten.Lauf, l.Bezeichnung, v.Tag(l), starts.TryGetValue(l.Id, out var start) ? start : v.Mehrtaegig ? null : v.Beginn, null, l.Ort, $"lauf/{LiveVerteiler.Code(l.Id)}", null)))
            .Concat((await db.Q<Kartenverkauf>().AsNoTracking().Where(k => k.VeranstaltungId == v.Id && k.BeendetDurchId == null).ToListAsync(abbruch))
                .Select(k => new Programmteil(k.Id, Programmarten.Kartenverkauf, k.Bezeichnung, v.Tag(k), k.Beginn, null, k.Ort, $"karten/{LiveVerteiler.Code(k.Id)}", null)));
        return teile.OrderBy(t => t.Tag).ThenBy(t => t.Beginn ?? TimeOnly.MaxValue).ThenBy(t => t.Titel, StringComparer.CurrentCulture).ThenBy(t => t.Art == Programmarten.Kartenverkauf).ToList();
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
        var v = new Veranstaltung { EinheitId = e.EinheitId, Name = e.Name.Trim(), Ort = e.Ort.Trim(), ErsterTag = e.Datum, Tage = e.Tage, Beginn = e.Beginn };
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
        Pruefen(e, v);
        var verlegt = v.ErsterTag != e.Datum;
        if (verlegt)
        {
            (await VerlegenDarfAsync(v, abbruch)).Sicherstellen();
        }

        await VerkuerzenPruefenAsync(v, e.Tage, abbruch);
        var versammlung = await db.Q<Versammlung>().FirstOrDefaultAsync(s => s.VeranstaltungId == id && s.BeendetDurchId == null, abbruch);
        var betrifftVersammlung = versammlung is not null && (verlegt || (versammlung.Bezeichnung is null && v.Name != e.Name.Trim()) || (versammlung.Ort is null && v.Ort != e.Ort.Trim()));
        if (betrifftVersammlung)
        {
            (await Versammlungsrechte.VorbereitenAsync(db, ausfuehrung, Heute, v.EinheitId, abbruch)).Sicherstellen();   // die Ladungsfrist hängt daran
        }

        var tage = e.Datum.DayNumber - v.ErsterTag.DayNumber;
        (v.Name, v.Ort, v.ErsterTag, v.Tage, v.Beginn) = (e.Name.Trim(), e.Ort.Trim(), e.Datum, e.Tage, e.Beginn);
        var vorgang = db.NeuerVorgang("Veranstaltung geändert", ausfuehrung, zeit);
        if (verlegt)
        {
            await FristenVerlegenAsync(id, tage, vorgang, abbruch);
        }

        if (betrifftVersammlung)
        {
            versammlung!.GeaendertVon(vorgang);   // damit verlangt sie einen Nachtrag zur Einladung
        }

        BarrierefreiheitSetzen(v, e.Barrierefreiheit, vorgang);
        v.GeaendertVon(vorgang);
        var helfer = verlegt ? await SchichtDienst.AlleHelferAsync(db, postausgang, vorgang, Heute, v, $"Verlegt: {v.Name}",
            $"„{v.Name}“ {Verlegt(v)}, Ihre Schicht wandert mit. Wenn Sie da nicht können, tragen Sie sich bitte aus.", abbruch) : 0;
        var gaeste = verlegt ? await BestellDienst.AlleBenachrichtigenAsync(db, postausgang, vorgang, v.Id, $"Verlegt: {v.Name}",
            $"„{v.Name}“ {Verlegt(v)}, Ihre Anmeldung und Ihre Karten gelten weiter. Wenn Sie da nicht können, sagen Sie bitte über Ihren persönlichen Link ab.", abbruch) : 0;
        await db.SaveChangesAsync(abbruch);
        var nachtrag = betrifftVersammlung && await db.Q<Versammlungseinladung>().AnyAsync(x => x.VersammlungId == versammlung!.Id, abbruch) ? " Zur Versammlung ist schon eingeladen; bitte dort einen Nachtrag senden." : "";
        return Schritte(id, verlegt ? $"„{v.Name}“ {Verlegt(v)}. {(v.Mehrtaegig ? "Programm, " : "")}Checkliste, Schichten und Anmeldefristen sind mitgewandert.{(helfer > 0 ? $" Helfer benachrichtigt: {helfer}." : "")}{(gaeste > 0 ? $" Gäste benachrichtigt: {gaeste}; bitte Meldeschluss und Verkaufszeit prüfen." : "")}{(await HatRaeumeAsync(id, abbruch) ? " Die reservierten Räume wandern nicht mit; bitte neu reservieren." : "")}{nachtrag}" : $"Die Angaben sind gespeichert.{nachtrag}");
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
        var helfer = await SchichtDienst.AlleHelferAsync(db, postausgang, vorgang, Heute, v, $"Abgesagt: {v.Name}", $"„{v.Name}“ {v.ImSatz()} fällt aus, Ihre Schicht entfällt. Grund: {grund}", abbruch);
        var gaeste = await BestellDienst.AlleBenachrichtigenAsync(db, postausgang, vorgang, v.Id, $"Abgesagt: {v.Name}", $"„{v.Name}“ {v.ImSatz()} fällt leider aus. Grund: {grund}\n\nWie es mit schon gezahltem Geld weitergeht, sagt Ihnen der Verein.", abbruch);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"„{v.Name}“ ist abgesagt.{(helfer > 0 ? $" Helfer benachrichtigt: {helfer}." : "")}{(gaeste > 0 ? $" Gäste benachrichtigt: {gaeste}." : "")}{(lage is null ? "" : " Bitte auch dem Veranstalter absagen.")}{(await HatRaeumeAsync(id, abbruch) ? " Dafür sind noch Räume reserviert; bitte aufheben." : "")}", new Folgeschritt("Veranstaltungen", "/veranstaltungen", true));
    }

    /// <summary>Meldeschluss und Verkaufsende hängen am Tag und behalten dabei ihre Uhrzeit, auch über die Zeitumstellung.</summary>
    private async Task FristenVerlegenAsync(Guid id, int tage, Vorgang vorgang, CancellationToken abbruch)
    {
        foreach (var t in await db.Q<Turnier>().Where(t => t.VeranstaltungId == id && t.Meldeschluss != null).ToListAsync(abbruch))
        {
            t.Meldeschluss = DuplizierDienst.Verschoben(t.Meldeschluss, tage);
            t.GeaendertVon(vorgang);
        }

        foreach (var l in await db.Q<Lauf>().Where(l => l.VeranstaltungId == id && l.BeendetDurchId == null).ToListAsync(abbruch))
        {
            l.Meldeschluss = DuplizierDienst.Verschoben(l.Meldeschluss, tage)!.Value;
            l.GeaendertVon(vorgang);
        }

        foreach (var k in await db.Q<Kartenverkauf>().Where(k => k.VeranstaltungId == id && k.BeendetDurchId == null).ToListAsync(abbruch))
        {
            k.VerkaufBis = DuplizierDienst.Verschoben(k.VerkaufBis, tage)!.Value;
            k.GeaendertVon(vorgang);
        }
    }

    private static string Verlegt(Veranstaltung v) => v.Mehrtaegig ? $"ist auf den Zeitraum {v.Zeitraum()} verlegt" : $"ist auf den {v.ErsterTag:dd.MM.yyyy} verlegt";

    /// <summary>Beim Verlegen wandert alles mit. Was schon an einem Datum hängt, hält die Veranstaltung fest.</summary>
    private async Task<Freigabe> VerlegenDarfAsync(Veranstaltung v, CancellationToken abbruch) =>
        v.ErsterTag < Heute ? Freigabe.Nein("BEGONNEN", "Die Veranstaltung hat schon begonnen.")
            : await db.Q<Versammlung>().AnyAsync(s => s.VeranstaltungId == v.Id && s.BeendetDurchId == null && s.EroeffnetDurchId != null, abbruch) ? Freigabe.Nein("VERSAMMLUNG", "Die Versammlung ist schon eröffnet.")
            : await db.Q<Spiel>().AnyAsync(s => db.Q<Turnier>().Any(t => t.Id == s.TurnierId && t.VeranstaltungId == v.Id), abbruch)
                ? Freigabe.Nein("SPIELPLAN_STEHT", "Das Turnier ist schon ausgelost, der Spielplan hängt an Tag und Uhrzeit.") : Freigabe.Ja;

    internal async Task<Freigabe> AbsagenDarfAsync(Veranstaltung v, CancellationToken abbruch) =>
        v.LetzterTag < Heute ? Freigabe.Nein("VORBEI", "Die Veranstaltung ist vorbei.")
            : await db.Q<Versammlung>().AnyAsync(s => s.VeranstaltungId == v.Id && s.BeendetDurchId == null, abbruch) ? Freigabe.Nein("VERSAMMLUNG", "Sagen Sie zuerst die Versammlung ab, die Eingeladenen bekommen dann Bescheid.")
            : await db.Q<Turnier>().AnyAsync(t => t.VeranstaltungId == v.Id, abbruch) ? Freigabe.Nein("TURNIER", "Zu dieser Veranstaltung gehört ein Turnier. Das lässt sich noch nicht absagen.") : Freigabe.Ja;

    // ---- Programm und Leitung ----

    public async Task<NaechsteSchritte> ProgrammpunktAnlegenAsync(Guid id, Programmentwurf e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        var v = await ZumLeitenAsync(id, abbruch);
        var p = new Programmpunkt { VeranstaltungId = id };
        Uebernehmen(p, e, v);
        p.AngelegtVon(db.NeuerVorgang("Programmpunkt angelegt", ausfuehrung, zeit));
        db.Add(p);
        await db.SaveChangesAsync(abbruch);
        return Schritte(id, $"„{p.Titel}“ steht im Programm.");
    }

    public async Task<NaechsteSchritte> ProgrammpunktAendernAsync(Guid punktId, Programmentwurf e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        var (p, v) = await PunktZumLeitenAsync(punktId, abbruch);
        Uebernehmen(p, e, v);
        p.GeaendertVon(db.NeuerVorgang("Programmpunkt geändert", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return Schritte(p.VeranstaltungId, "Der Programmpunkt ist geändert.");
    }

    /// <summary>Streicht den Programmpunkt; seine Aufgaben entfallen mit ihm.</summary>
    public async Task<NaechsteSchritte> ProgrammpunktEntfernenAsync(Guid punktId, CancellationToken abbruch = default)
    {
        var (p, _) = await PunktZumLeitenAsync(punktId, abbruch);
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

    private async Task<(Programmpunkt P, Veranstaltung V)> PunktZumLeitenAsync(Guid id, CancellationToken abbruch)
    {
        var p = await db.Q<Programmpunkt>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diesen Programmpunkt gibt es nicht mehr.");
        return (p, await ZumLeitenAsync(p.VeranstaltungId, abbruch));
    }

    private static void Uebernehmen(Programmpunkt p, Programmentwurf e, Veranstaltung v)
    {
        if (!Enum.IsDefined(e.Art) || (e.Ende is not null && (e.Beginn is null || e.Ende == e.Beginn)))
        {
            throw new FachlicherFehler("PROGRAMMPUNKT_UNVOLLSTAENDIG", "Zu einem Ende gehört ein Beginn, der davon abweicht.");
        }

        (p.Art, p.Titel, p.Beginn, p.Ende) = (e.Art, VersammlungsDienst.Kurz(e.Titel, "Bitte sagen, was stattfindet"), e.Beginn, e.Ende);
        (p.Tagversatz, p.Ort) = TagUndOrt(v, e.Tagversatz, e.Ort);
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

    /// <summary>Tag und Ort eines Teils der Veranstaltung: Der Tag liegt in ihrem Zeitraum; der Ort steht nur dabei, wenn er abweicht.</summary>
    internal static (int Tagversatz, string? Ort) TagUndOrt(Veranstaltung v, int tagversatz, string? ort)
    {
        if (tagversatz < 0 || tagversatz >= v.Tage)
        {
            throw new FachlicherFehler("TAG_AUSSERHALB", $"„{v.Name}“ ist {v.ImSatz()}. Bitte einen Tag daraus wählen oder zuerst die Dauer der Veranstaltung ändern.", abhilfe: new("Zur Veranstaltung", $"veranstaltungen/{v.Id}"));
        }

        ort = VersammlungsDienst.Leer(ort);
        return ort?.Length > 200 ? throw new FachlicherFehler("ZU_LANG", "Der Ort darf höchstens 200 Zeichen haben.") : (tagversatz, ort == v.Ort ? null : ort);
    }

    /// <summary>Tage fallen nur weg, wenn dort nichts mehr liegt; die Meldung nennt, was zuerst zu verschieben oder zu streichen ist.</summary>
    private async Task VerkuerzenPruefenAsync(Veranstaltung v, int tage, CancellationToken abbruch)
    {
        if (tage >= v.Tage)
        {
            return;
        }

        var liegt = (await ProgrammAsync(v, abbruch, alle: true)).Where(p => p.Tag >= v.ErsterTag.AddDays(tage)).Select(p => (p.Tag, Was: $"„{p.Titel}“"))
            .Concat((await db.Q<Schicht>().Where(s => s.VeranstaltungId == v.Id && s.BeendetDurchId == null && s.Tagversatz >= tage && s.Tagversatz < v.Tage).Select(s => new { s.Tagversatz, s.Titel }).ToListAsync(abbruch))
                .Select(s => (Tag: v.ErsterTag.AddDays(s.Tagversatz), Was: $"Schicht „{s.Titel}“")))
            .OrderBy(x => x.Tag).ToList();
        var ab = Vereinszeit.Zeitpunkt(v.ErsterTag.AddDays(tage).ToDateTime(TimeOnly.MinValue));
        var bis = Vereinszeit.Zeitpunkt(v.LetzterTag.AddDays(1).ToDateTime(TimeOnly.MinValue));
        if (await db.Q<Domain.Termine.Raumreservierung>().AnyAsync(r => r.VeranstaltungId == v.Id && r.BeendetDurchId == null && r.Ende > ab && r.Beginn < bis, abbruch))
        {
            liegt.Add((v.ErsterTag.AddDays(tage), "ein reservierter Raum"));
        }

        if (liegt.Count > 0)
        {
            var mehr = liegt.Count > 5 ? $" und {liegt.Count - 5} weitere" : "";
            throw new FachlicherFehler("TAGE_BELEGT", $"So kurz geht es noch nicht. An den wegfallenden Tagen liegen: {string.Join(", ", liegt.Take(5).Select(x => $"{x.Was} am {x.Tag:dd.MM.}"))}{mehr}. Bitte zuerst verschieben oder streichen.");
        }
    }

    internal void Pruefen(Veranstaltungsentwurf e, Veranstaltung? bisher = null)
    {
        VersammlungsDienst.Kurz(e.Name, "Bitte einen Namen angeben, z. B. „Sommerfest“");
        VersammlungsDienst.Kurz(e.Ort, "Bitte einen Ort angeben");
        if (e.Tage is < 1 or > Veranstaltungstage.Hoechstens)
        {
            throw new FachlicherFehler("DAUER_UNGUELTIG", $"Der letzte Tag liegt nicht vor dem ersten, und eine Veranstaltung dauert höchstens {Veranstaltungstage.Hoechstens} Tage. Längeres bitte als mehrere Veranstaltungen anlegen.");
        }

        var laeuft = bisher is { Mehrtaegig: true } && bisher.ErsterTag == e.Datum && bisher.LetzterTag >= Heute;   // am zweiten Tag lässt sich noch etwas ändern
        if ((e.Datum < Heute && !laeuft) || e.Datum > Heute.AddYears(5))
        {
            throw new FachlicherFehler("TAG_UNGUELTIG", "Bitte einen Tag ab heute angeben.");
        }
    }

    private Guid Angemeldet() => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    internal static NaechsteSchritte Schritte(Guid id, string meldung, string weiter = "Zur Veranstaltung") => NaechsteSchritte.Mit(meldung, new Folgeschritt(weiter, $"/veranstaltungen/{id}", true));
}
