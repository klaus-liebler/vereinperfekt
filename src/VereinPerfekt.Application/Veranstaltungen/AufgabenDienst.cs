using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Laeufe;
using VereinPerfekt.Domain.Sponsoring;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;

namespace VereinPerfekt.Application.Veranstaltungen;

/// <summary>Wozu eine Aufgabe gehört: die Veranstaltung und, wenn es einer ist, der Programmpunkt.</summary>
internal sealed record Aufgabenbezug(Veranstaltung Veranstaltung, Guid? PunktId, string? Punkt, bool Gestrichen)
{
    /// <summary>Bezug je Aufgabe einer Veranstaltung; allgemeine Aufgaben fehlen.</summary>
    public static async Task<Dictionary<Guid, Aufgabenbezug>> VeranstaltungenAsync(Datenbank db, IReadOnlyCollection<Aufgabe> aufgaben, CancellationToken abbruch)
    {
        var ids = aufgaben.Select(PunktVon).OfType<Guid>().Distinct().ToList();
        var punkte = (await db.Q<Programmpunkt>().Where(p => ids.Contains(p.Id)).Select(p => new { p.Id, p.VeranstaltungId, p.Titel, Weg = p.BeendetDurchId != null }).ToListAsync(abbruch))
            .Concat(await db.Q<Turnier>().Where(t => ids.Contains(t.Id)).Select(t => new { t.Id, t.VeranstaltungId, Titel = t.Bezeichnung ?? "Turnier", Weg = false }).ToListAsync(abbruch))
            .Concat(await db.Q<Versammlung>().Where(v => ids.Contains(v.Id)).Select(v => new { v.Id, v.VeranstaltungId, Titel = "Versammlung", Weg = v.BeendetDurchId != null }).ToListAsync(abbruch))
            .Concat(await db.Q<Lauf>().Where(l => ids.Contains(l.Id)).Select(l => new { l.Id, l.VeranstaltungId, Titel = l.Bezeichnung, Weg = l.BeendetDurchId != null }).ToListAsync(abbruch))
            .ToDictionary(p => p.Id);
        var rahmen = aufgaben.Select(a => a.VeranstaltungId).OfType<Guid>().Concat(punkte.Values.Select(p => p.VeranstaltungId)).Distinct().ToList();
        var veranstaltungen = await db.Q<Veranstaltung>().AsNoTracking().Where(v => rahmen.Contains(v.Id)).ToDictionaryAsync(v => v.Id, abbruch);
        return aufgaben.Where(a => a.Ebene is not null).ToDictionary(a => a.Id, a =>
        {
            var punkt = PunktVon(a) is { } id ? punkte[id] : null;
            var v = veranstaltungen[punkt?.VeranstaltungId ?? a.VeranstaltungId!.Value];
            return new Aufgabenbezug(v, punkt?.Id, punkt?.Titel, v.Beendet || punkt?.Weg == true);
        });
    }

    private static Guid? PunktVon(Aufgabe a) => a.ProgrammpunktId ?? a.TurnierId ?? a.VersammlungId ?? a.LaufId;

    /// <summary>Alle nicht gestrichenen Aufgaben der Veranstaltung und ihrer Programmpunkte, in der Reihenfolge der Checkliste.</summary>
    public static Task<List<Aufgabe>> AufgabenAsync(Datenbank db, Guid veranstaltungId, CancellationToken abbruch) =>
        db.Q<Aufgabe>().Where(a => a.BeendetDurchId == null && (a.VeranstaltungId == veranstaltungId
                || db.Q<Programmpunkt>().Any(p => p.Id == a.ProgrammpunktId && p.VeranstaltungId == veranstaltungId && p.BeendetDurchId == null)
                || db.Q<Turnier>().Any(t => t.Id == a.TurnierId && t.VeranstaltungId == veranstaltungId)
                || db.Q<Versammlung>().Any(v => v.Id == a.VersammlungId && v.VeranstaltungId == veranstaltungId && v.BeendetDurchId == null)
                || db.Q<Lauf>().Any(l => l.Id == a.LaufId && l.VeranstaltungId == veranstaltungId && l.BeendetDurchId == null)))
            .OrderBy(a => a.Reihenfolge).ThenBy(a => a.Id).ToListAsync(abbruch);

    /// <summary>Hängt die Aufgabe an die Veranstaltung oder einen ihrer Programmpunkte.</summary>
    public static async Task SetzenAsync(Datenbank db, Aufgabe a, Guid veranstaltungId, Guid? punktId, CancellationToken abbruch)
    {
        (a.VeranstaltungId, a.ProgrammpunktId, a.TurnierId, a.VersammlungId, a.LaufId) = (null, null, null, null, null);
        if (punktId is not { } id)
        {
            a.VeranstaltungId = veranstaltungId;
        }
        else if (await db.Q<Programmpunkt>().AnyAsync(p => p.Id == id && p.VeranstaltungId == veranstaltungId && p.BeendetDurchId == null, abbruch))
        {
            a.ProgrammpunktId = id;
        }
        else if (await db.Q<Turnier>().AnyAsync(t => t.Id == id && t.VeranstaltungId == veranstaltungId, abbruch))
        {
            a.TurnierId = id;
        }
        else if (await db.Q<Versammlung>().AnyAsync(v => v.Id == id && v.VeranstaltungId == veranstaltungId && v.BeendetDurchId == null, abbruch))
        {
            a.VersammlungId = id;
        }
        else if (await db.Q<Lauf>().AnyAsync(l => l.Id == id && l.VeranstaltungId == veranstaltungId && l.BeendetDurchId == null, abbruch))
        {
            a.LaufId = id;
        }
        else
        {
            throw new FachlicherFehler("UNBEKANNT", "Diesen Programmpunkt gibt es nicht mehr.");
        }
    }
}

/// <param name="VeranstaltungId">Leer = allgemeine Aufgabe, dann auch ohne Programmpunkt, Ebene und Fristtage.</param>
/// <param name="PunktId">Programmpunkt, Turnier, Lauf oder Versammlung der Veranstaltung; leer = die ganze Veranstaltung.</param>
/// <param name="Ebene">Bereich der Checkliste.</param>
/// <param name="Text">Was zu tun ist.</param>
/// <param name="Fristtage">Tage nach der Veranstaltung, negativ = davor.</param>
/// <param name="FesteFrist">Fester Tag statt der Fristtage.</param>
/// <param name="Rolle">Korb, aus dem jemand die Aufgabe übernimmt.</param>
/// <param name="PersonId">Wer sich kümmert.</param>
/// <param name="Meldeart">Statt der Tage: Frist nach der Regel für diese Meldung.</param>
public sealed record Aufgabenentwurf(Guid? VeranstaltungId, Guid? PunktId, Veranstaltungsebene? Ebene, string Text, int? Fristtage, DateOnly? FesteFrist, Rolle? Rolle, Guid? PersonId, Domain.Repertoire.Meldeart? Meldeart = null);

/// <param name="InVertretung">Gehört jemandem, der abwesend ist und den die angemeldete Person vertritt (UC-709).</param>
/// <param name="Weitergegeben">Überfällig und deshalb beim Vorstand (UC-1801).</param>
/// <param name="RolleUnbesetzt">Für die Rolle ist niemand eingetragen: Der Korb bleibt liegen.</param>
public sealed record Aufgabenzeile(Guid Id, Aufgabenentwurf Angaben, string? Punkt, string? Veranstaltung, DateOnly? Frist, string? Person, bool RolleUnbesetzt, bool Erledigt,
    string? ErledigtVon, DateTimeOffset? ErledigtAm, bool Ueberfaellig, bool Meine, bool ImKorb, bool Abhaken, bool Aendern, Sprungziel? Ziel = null, bool InVertretung = false, bool Weitergegeben = false);

/// <summary>Worum es bei einer allgemeinen Aufgabe geht, höchstens eines davon.</summary>
public sealed record Aufgabenanlass(Guid? OrganisationId = null, Guid? FoerderantragId = null, Guid? BeschlussId = null);

public sealed record Fortschritt(Veranstaltungsebene Ebene, int Erledigt, int Gesamt);

public sealed record Checkliste(IReadOnlyList<Aufgabenzeile> Zeilen, IReadOnlyList<Fortschritt> Fortschritt, bool Leiten);

/// <param name="Weitergegeben">Nur für den Vorstand: was andere liegen lassen.</param>
public sealed record Aufgabenkorb(IReadOnlyList<Aufgabenzeile> Meine, IReadOnlyList<Aufgabenzeile> Koerbe, IReadOnlyList<Aufgabenzeile> Weitergegeben, IReadOnlyList<Aufgabenzeile> Vergeben, IReadOnlyList<Personenwahl> Waehlbar, bool DarfVergeben);

/// <summary>
/// Aufgaben (FA-1805): Checkliste einer Veranstaltung (FA-1409), Aufgabenkorb der eigenen Rollen und „Heute“ sind Sichten auf dieselben Zeilen.
/// Sehen und abhaken dürfen Veranstaltungsleitung und Zuständige; Minderjährige werden nicht zuständig.
/// </summary>
public sealed class AufgabenDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, VeranstaltungsDienst veranstaltungen, Postausgang postausgang)
{
    public DateOnly Heute => Vereinszeit.Heute(zeit);

    // ---- Sichten ----

    /// <summary>Checkliste einer Veranstaltung; ohne Leitung nur die eigenen Aufgaben und die im eigenen Korb.</summary>
    public async Task<Checkliste> ChecklisteAsync(Guid veranstaltungId, CancellationToken abbruch = default)
    {
        var v = await veranstaltungen.SehenAsync(veranstaltungId, abbruch);
        var leiten = (await veranstaltungen.LeitenAsync(v, abbruch)).Erlaubt;
        var zeilen = await ZeilenAsync(await Aufgabenbezug.AufgabenAsync(db, veranstaltungId, abbruch), leiten && !v.Beendet, abbruch);
        return leiten
            ? new(zeilen, zeilen.GroupBy(z => z.Angaben.Ebene!.Value).OrderBy(g => g.Key).Select(g => new Fortschritt(g.Key, g.Count(z => z.Erledigt), g.Count())).ToList(), !v.Beendet)
            : new(zeilen.Where(z => z.Meine || z.ImKorb).ToList(), [], false);
    }

    public async Task<Aufgabenkorb> KorbAsync(CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var offen = await ZeilenAsync(await OffeneAsync(ich, abbruch), false, abbruch);
        var seit = zeit.GetUtcNow().AddDays(-30);
        var vergeben = await db.Q<Aufgabe>().Where(a => a.Ebene == null && a.BeendetDurchId == null && a.AngelegtDurch.HandelndePersonId == ich && (a.PersonId == null || a.PersonId != ich)
            && (a.ErledigtDurchId == null || a.ErledigtDurch!.Zeitpunkt > seit)).ToListAsync(abbruch);
        var darf = await DarfVergebenAsync(ich, abbruch);
        return new(Sortiert(offen.Where(z => z.Meine || z.InVertretung)), Sortiert(offen.Where(z => z.ImKorb)), Sortiert(offen.Where(z => z.Weitergegeben)), Sortiert(await ZeilenAsync(vergeben, false, abbruch)), darf ? await AlleAsync(abbruch) : [], darf);
    }

    private static List<Aufgabenzeile> Sortiert(IEnumerable<Aufgabenzeile> zeilen) => zeilen.OrderBy(z => z.Erledigt).ThenBy(z => z.Frist ?? DateOnly.MaxValue).ToList();

    /// <summary>Was auf „Heute“ steht: eigene Aufgaben und die Körbe der eigenen Rollen ab zwei Wochen vor der Frist.</summary>
    internal async Task<IReadOnlyList<Aufgabenzeile>> HeuteAsync(CancellationToken abbruch) =>
        Sortiert((await ZeilenAsync(await OffeneAsync(Angemeldet(), abbruch), false, abbruch)).Where(z => (z.Meine || z.InVertretung || z.ImKorb || z.Weitergegeben) && Aufgabenregeln.AufHeute(z.Frist, Heute)));

    /// <summary>Offene Aufgaben der Person und ihrer Rollen, ohne abgesagte Veranstaltungen und gestrichene Programmpunkte.</summary>
    private async Task<List<Aufgabe>> OffeneAsync(Guid ich, CancellationToken abbruch)
    {
        var rollen = await db.Gueltig<Funktion>(Heute).Where(f => f.PersonId == ich).Select(f => (Rolle?)f.Rolle).Distinct().ToListAsync(abbruch);
        var fuer = await VertretenAsync(ich, abbruch);
        var offen = await db.Q<Aufgabe>().Where(a => a.BeendetDurchId == null && a.ErledigtDurchId == null
            && (a.PersonId == ich || (a.PersonId != null && fuer.Contains(a.PersonId.Value)) || (a.PersonId == null && a.Rolle != null && rollen.Contains(a.Rolle)))).OrderBy(a => a.Reihenfolge).ToListAsync(abbruch);
        if ((await LeitungAsync(abbruch)).Contains(ich))
        {
            offen = offen.Concat((await VerzugAsync(abbruch)).Where(x => x.Stufe == Verzugsstufe.Weitergeben).Select(x => x.A)).DistinctBy(a => a.Id).ToList();
        }

        var bezug = await Aufgabenbezug.VeranstaltungenAsync(db, offen, abbruch);
        return offen.Where(a => bezug.GetValueOrDefault(a.Id) is not { Gestrichen: true }).ToList();
    }

    /// <summary>An wen Liegengebliebenes geht.</summary>
    private async Task<HashSet<Guid>> LeitungAsync(CancellationToken abbruch) =>
        [.. await db.Gueltig<Funktion>(Heute).Where(f => f.Rolle == Rolle.Vorstand || f.Rolle == Rolle.Geschaeftsfuehrung).Select(f => f.PersonId).Distinct().ToListAsync(abbruch)];

    /// <summary>Alle überfälligen Aufgaben des Vereins mit ihrer Stufe und denen, die sie erledigen könnten.</summary>
    private async Task<List<(Aufgabe A, Verzugsstufe Stufe, IReadOnlyCollection<Guid> Zustaendige)>> VerzugAsync(CancellationToken abbruch)
    {
        var offen = await db.Q<Aufgabe>().Include(a => a.AngelegtDurch).Where(a => a.BeendetDurchId == null && a.ErledigtDurchId == null && (a.FesteFrist < Heute || a.Fristtage != null || a.Meldeart != null)).ToListAsync(abbruch);
        var bezug = await Aufgabenbezug.VeranstaltungenAsync(db, offen, abbruch);
        var fristen = await Repertoire.MeldefristDienst.PlanAsync(db, Heute, abbruch);
        offen = offen.Where(a => bezug.GetValueOrDefault(a.Id) is not { Gestrichen: true } && Aufgabenregeln.Frist(a, bezug.GetValueOrDefault(a.Id)?.Veranstaltung.ErsterTag, fristen) < Heute).ToList();
        var koerbe = await RollenpersonenAsync(offen.Where(a => a.Rolle is not null).Select(a => (a.Rolle!.Value, bezug.GetValueOrDefault(a.Id)?.Veranstaltung.EinheitId)).Distinct().ToList(), abbruch);
        return offen.Select(a =>
        {
            var v = bezug.GetValueOrDefault(a.Id)?.Veranstaltung;
            IReadOnlyCollection<Guid> wer = a.PersonId is { } p ? [p] : a.Rolle is { } r ? koerbe[(r, v?.EinheitId)] : [];
            return (a, Aufgabenregeln.Verzug(a, Aufgabenregeln.Frist(a, v?.ErsterTag, fristen), Heute, a.AngelegtDurch.HandelndePersonId, wer.Count == 0), wer);
        }).Where(x => x.Item2 != Verzugsstufe.Keiner).ToList();
    }

    /// <summary>
    /// Automatik (UC-1801): mahnt Überfälliges einmal bei den Zuständigen an und sagt nach einer Woche dem Vorstand Bescheid. Läuft stündlich,
    /// schreibt nur tagsüber. Je Person eine Mitteilung, auch bei mehreren Aufgaben.
    /// </summary>
    public async Task<int> VerzugMeldenAsync(CancellationToken abbruch = default)
    {
        if (Vereinszeit.Lokal(zeit.GetUtcNow()).Hour is < 9 or >= 20)
        {
            return 0;
        }

        var alle = await VerzugAsync(abbruch);
        var mahnen = alle.Where(x => x.A.ErinnertDurchId is null && x.Zustaendige.Count > 0).ToList();
        var weiter = alle.Where(x => x.Stufe == Verzugsstufe.Weitergeben && x.A.WeitergegebenDurchId is null).ToList();
        if (mahnen.Count > 0)
        {
            var vorgang = db.AutomatikVorgang("An überfällige Aufgaben erinnert", "Frist abgelaufen", zeit);
            vorgang.Grund = Anzahl(mahnen.Count);
            var abwesend = await AbwesendeAsync(abbruch);
            var je = mahnen.SelectMany(x => x.Zustaendige).Select(p => Abwesenheitsregeln.Vertretung(p, Heute, abwesend) ?? p).GroupBy(p => p).ToDictionary(g => g.Key, g => g.Count());
            foreach (var g in je.GroupBy(x => x.Value))
            {
                await postausgang.PushEinstellenAsync(vorgang, g.Select(x => x.Key).ToList(), "Frist abgelaufen",
                    g.Key == 1 ? "Eine Aufgabe ist überfällig." : $"{g.Key} Aufgaben sind überfällig.", "aufgaben", "Aufgabe überfällig", abbruch);
            }

            foreach (var x in mahnen)
            {
                (x.A.ErinnertDurch, x.A.ErinnertDurchId) = (vorgang, vorgang.Id);
            }
        }

        if (weiter.Count > 0)
        {
            var vorgang = db.AutomatikVorgang("Überfällige Aufgaben an den Vorstand gegeben", $"{Aufgabenregeln.WeitergebenNach} Tage überfällig oder niemand zuständig", zeit);
            vorgang.Grund = Anzahl(weiter.Count);
            await postausgang.PushEinstellenAsync(vorgang, await LeitungAsync(abbruch), "Aufgaben bleiben liegen",
                weiter.Count == 1 ? "Eine überfällige Aufgabe braucht eine Entscheidung." : $"{weiter.Count} überfällige Aufgaben brauchen eine Entscheidung.", "aufgaben", "Aufgabe weitergegeben", abbruch);
            foreach (var x in weiter)
            {
                (x.A.WeitergegebenDurch, x.A.WeitergegebenDurchId) = (vorgang, vorgang.Id);
            }
        }

        await db.SaveChangesAsync(abbruch);
        return mahnen.Count + weiter.Count;
    }

    private static string Anzahl(int n) => n == 1 ? "1 Aufgabe" : $"{n} Aufgaben";

    private async Task<List<Aufgabenzeile>> ZeilenAsync(IReadOnlyCollection<Aufgabe> aufgaben, bool leiten, CancellationToken abbruch)
    {
        var ich = Angemeldet();
        var fuer = await VertretenAsync(ich, abbruch);
        var leitung = (await LeitungAsync(abbruch)).Contains(ich);
        var bezug = await Aufgabenbezug.VeranstaltungenAsync(db, aufgaben, abbruch);
        var anlaesse = await AnlaesseAsync(aufgaben, abbruch);
        var fristen = await Repertoire.MeldefristDienst.PlanAsync(db, Heute, abbruch);
        var vorgangIds = aufgaben.Select(a => a.ErledigtDurchId).OfType<Guid>().Concat(aufgaben.Where(a => a.Ebene is null).Select(a => a.AngelegtDurchId)).ToList();
        var vorgaenge = await db.Q<Vorgang>().AsNoTracking().Where(v => vorgangIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, abbruch);
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, aufgaben.Select(a => a.PersonId).Concat(vorgaenge.Values.Select(v => v.HandelndePersonId)).OfType<Guid>().Distinct().ToList(), abbruch);
        var koerbe = await RollenpersonenAsync(aufgaben.Where(a => a.Rolle is not null).Select(a => (a.Rolle!.Value, bezug.GetValueOrDefault(a.Id)?.Veranstaltung.EinheitId)).Distinct().ToList(), abbruch);
        return aufgaben.Select(a =>
        {
            var b = bezug.GetValueOrDefault(a.Id);
            var frist = Aufgabenregeln.Frist(a, b?.Veranstaltung.ErsterTag, fristen);
            var rolle = a.Rolle is { } r ? koerbe[(r, b?.Veranstaltung.EinheitId)] : null;
            var (meine, korb) = (a.PersonId == ich, a.PersonId is null && rolle?.Contains(ich) == true);
            var vertritt = a.PersonId is { } wessen && fuer.Contains(wessen);
            var eigene = a.Ebene is null && vorgaenge[a.AngelegtDurchId].HandelndePersonId == ich;
            var angelegtVon = a.Ebene is null ? vorgaenge[a.AngelegtDurchId].HandelndePersonId : null;
            var weiter = leitung && b?.Gestrichen != true && Aufgabenregeln.Verzug(a, frist, Heute, angelegtVon, a.PersonId is null && rolle is not { Count: > 0 }) == Verzugsstufe.Weitergeben;
            var v = a.ErledigtDurchId is { } e ? vorgaenge[e] : null;
            return new Aufgabenzeile(a.Id, new(b?.Veranstaltung.Id, b?.PunktId, a.Ebene, a.Text, a.Fristtage, a.FesteFrist, a.Rolle, a.PersonId, a.Meldeart), b?.Punkt, b?.Veranstaltung.Name, frist,
                a.PersonId is { } p ? namen.GetValueOrDefault(p, "?") : null, a.PersonId is null && rolle?.Count == 0, a.Erledigt, v?.HandelndePersonId is { } w ? namen.GetValueOrDefault(w) : null, v?.Zeitpunkt,
                !a.Erledigt && frist < Heute, meine, korb, (leiten || meine || vertritt || korb || eigene || weiter) && b?.Gestrichen != true, leiten || eigene || weiter,
                (a.FoerderantragId ?? a.OrganisationId ?? a.BeschlussId) is { } ziel ? anlaesse[ziel] : null, vertritt, weiter);
        }).ToList();
    }

    private async Task<Dictionary<Guid, Sprungziel>> AnlaesseAsync(IReadOnlyCollection<Aufgabe> aufgaben, CancellationToken abbruch)
    {
        var (firmen, antraege) = (aufgaben.Select(a => a.OrganisationId).OfType<Guid>().Distinct().ToList(), aufgaben.Select(a => a.FoerderantragId).OfType<Guid>().Distinct().ToList());
        var ziele = firmen.Count == 0 ? [] : await db.Q<Organisation>().Where(o => firmen.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => new Sprungziel(o.Name, $"sponsoren/{o.Id}"), abbruch);
        foreach (var f in antraege.Count == 0 ? [] : await db.Q<Foerderantrag>().Where(f => antraege.Contains(f.Id)).Select(f => new { f.Id, f.Bezeichnung }).ToListAsync(abbruch))
        {
            ziele[f.Id] = new(f.Bezeichnung, $"foerderung/{f.Id}");
        }

        // Ohne Wortlaut: Der Beschluss kann vertraulich sein, die Seite zeigt ihn nur, wem sie darf
        foreach (var b in aufgaben.Select(a => a.BeschlussId).OfType<Guid>().Distinct())
        {
            ziele[b] = new("Beschluss", $"beschluesse#beschluss-{b}");
        }

        return ziele;
    }

    /// <summary>Offene und erledigte Aufgaben je Beschluss; wer die Beschlüsse pflegt, prüft der Aufrufer.</summary>
    internal async Task<ILookup<Guid, Aufgabenzeile>> ZuBeschluessenAsync(IReadOnlyCollection<Guid> beschluesse, CancellationToken abbruch)
    {
        var aufgaben = await db.Q<Aufgabe>().Where(a => a.BeendetDurchId == null && a.BeschlussId != null && beschluesse.Contains(a.BeschlussId.Value)).ToListAsync(abbruch);
        var zu = aufgaben.ToDictionary(a => a.Id, a => a.BeschlussId!.Value);
        return Sortiert(await ZeilenAsync(aufgaben, false, abbruch)).ToLookup(z => zu[z.Id]);
    }

    /// <summary>Offene Aufgaben zu einem Sponsor oder Förderantrag; die Rechte daran prüft der Aufrufer.</summary>
    internal async Task<IReadOnlyList<Aufgabenzeile>> ZumAnlassAsync(Aufgabenanlass anlass, CancellationToken abbruch) =>
        Sortiert(await ZeilenAsync(await db.Q<Aufgabe>().Where(a => a.BeendetDurchId == null && a.ErledigtDurchId == null
            && ((anlass.OrganisationId != null && a.OrganisationId == anlass.OrganisationId) || (anlass.FoerderantragId != null && a.FoerderantragId == anlass.FoerderantragId))).ToListAsync(abbruch), false, abbruch));

    /// <summary>
    /// Wer den Korb einer Rolle sieht: bei einer Veranstaltung die Rolleninhaber der Einheit, der übergeordneten und ihrer Gremien, bei einer
    /// allgemeinen Aufgabe alle mit dieser Rolle.
    /// </summary>
    private async Task<Dictionary<(Rolle Rolle, Guid? Einheit), HashSet<Guid>>> RollenpersonenAsync(IReadOnlyCollection<(Rolle Rolle, Guid? Einheit)> koerbe, CancellationToken abbruch)
    {
        var rollen = koerbe.Select(k => k.Rolle).Distinct().ToList();
        var funktionen = await db.Gueltig<Funktion>(Heute).Where(f => rollen.Contains(f.Rolle)).ToListAsync(abbruch);
        var um = new Dictionary<Guid, HashSet<Guid>>();
        foreach (var e in koerbe.Select(k => k.Einheit).OfType<Guid>().Distinct())
        {
            um[e] = await VeranstaltungsDienst.EinheitenUmAsync(db, Heute, e, abbruch);
        }

        return koerbe.ToDictionary(k => k, k => funktionen.Where(f => f.Rolle == k.Rolle && (k.Einheit is not { } e || um[e].Contains(f.EinheitId))).Select(f => f.PersonId).ToHashSet());
    }

    // ---- Schreiben ----

    public Task<NaechsteSchritte> AnlegenAsync(Aufgabenentwurf e, CancellationToken abbruch = default) => AnlegenAsync(e, null, abbruch);

    /// <param name="e">Angaben.</param>
    /// <param name="anlass">Sponsor, Förderantrag oder Beschluss; die Rechte daran prüft der Aufrufer.</param>
    /// <param name="abbruch">Abbruch.</param>
    internal async Task<NaechsteSchritte> AnlegenAsync(Aufgabenentwurf e, Aufgabenanlass? anlass, CancellationToken abbruch)
    {
        ArgumentNullException.ThrowIfNull(e);
        var a = new Aufgabe { OrganisationId = anlass?.OrganisationId, FoerderantragId = anlass?.FoerderantragId, BeschlussId = anlass?.BeschlussId };
        await UebernehmenAsync(a, e, abbruch);
        a.Reihenfolge = e.VeranstaltungId is { } v ? ((await Aufgabenbezug.AufgabenAsync(db, v, abbruch)).LastOrDefault()?.Reihenfolge ?? 0) + 1 : 0;
        var vorgang = db.NeuerVorgang("Aufgabe angelegt", ausfuehrung, zeit);
        a.AngelegtVon(vorgang);
        db.Add(a);
        await BescheidAsync(a, vorgang, abbruch);
        await db.SaveChangesAsync(abbruch);
        return Schritte(e.VeranstaltungId, $"„{a.Text}“ steht auf der Liste.");
    }

    public async Task<NaechsteSchritte> AendernAsync(Guid id, Aufgabenentwurf e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        var (a, z) = await ZumAendernAsync(id, abbruch);
        if (z.Angaben.VeranstaltungId != e.VeranstaltungId)
        {
            throw new FachlicherFehler("BEZUG_FEST", "Eine Aufgabe bleibt bei ihrer Veranstaltung.");
        }

        var vorher = a.PersonId;
        await UebernehmenAsync(a, e, abbruch);
        var vorgang = db.NeuerVorgang("Aufgabe geändert", ausfuehrung, zeit);
        a.GeaendertVon(vorgang);
        if (a.PersonId != vorher)
        {
            await BescheidAsync(a, vorgang, abbruch);
        }

        await db.SaveChangesAsync(abbruch);
        return Schritte(e.VeranstaltungId, "Die Aufgabe ist geändert.");
    }

    /// <summary>Nur die Zuständigkeit ändern, z. B. „wie im Vorjahr“ bestätigen.</summary>
    public async Task<NaechsteSchritte> ZuweisenAsync(Guid id, Guid personId, CancellationToken abbruch = default) =>
        await AendernAsync(id, (await ZumAendernAsync(id, abbruch)).Zeile.Angaben with { PersonId = personId }, abbruch);

    public async Task<NaechsteSchritte> EntfernenAsync(Guid id, CancellationToken abbruch = default)
    {
        var (a, z) = await ZumAendernAsync(id, abbruch);
        a.BeendetVon(db.NeuerVorgang("Aufgabe gestrichen", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return Schritte(z.Angaben.VeranstaltungId, $"„{a.Text}“ ist gestrichen.");
    }

    /// <summary>In der Checkliste innerhalb des Bereichs nach oben (−1) oder unten (+1) schieben.</summary>
    public async Task VerschiebenAsync(Guid id, int richtung, CancellationToken abbruch = default)
    {
        var (a, z) = await ZumAendernAsync(id, abbruch);
        if (z.Angaben.VeranstaltungId is not { } v)
        {
            return;
        }

        var bereich = (await Aufgabenbezug.AufgabenAsync(db, v, abbruch)).Where(x => x.Ebene == a.Ebene).ToList();
        if (bereich.ElementAtOrDefault(bereich.FindIndex(x => x.Id == id) + Math.Sign(richtung)) is { } nachbar && nachbar.Id != id)
        {
            (a.Reihenfolge, nachbar.Reihenfolge) = (nachbar.Reihenfolge, a.Reihenfolge);
            var vorgang = db.NeuerVorgang("Checkliste sortiert", ausfuehrung, zeit);
            a.GeaendertVon(vorgang);
            nachbar.GeaendertVon(vorgang);
            await db.SaveChangesAsync(abbruch);
        }
    }

    /// <summary>Abhaken oder zurücknehmen; wer und wann steht im Vorgang.</summary>
    public async Task<NaechsteSchritte> ErledigtAsync(Guid id, bool erledigt, CancellationToken abbruch = default)
    {
        var (a, z) = await ZeileAsync(id, abbruch);
        if (!z.Abhaken)
        {
            throw new FachlicherFehler("NICHT_ZUSTAENDIG", "Abhaken können die Zuständigen und die Veranstaltungsleitung.");
        }

        if (a.Erledigt != erledigt)
        {
            var vorgang = db.NeuerVorgang(erledigt ? "Aufgabe erledigt" : "Aufgabe wieder offen", ausfuehrung, zeit);
            a.GeaendertVon(vorgang);
            a.ErledigtDurch = erledigt ? vorgang : null;
            a.ErledigtDurchId = erledigt ? vorgang.Id : null;
            await db.SaveChangesAsync(abbruch);
        }

        return Schritte(z.Angaben.VeranstaltungId, erledigt ? $"„{a.Text}“ ist erledigt." : $"„{a.Text}“ ist wieder offen.");
    }

    /// <summary>Aus dem Korb der eigenen Rolle nehmen; als Veranstaltungsleitung auch Aufgaben ohne Zuständigkeit.</summary>
    public async Task<NaechsteSchritte> UebernehmenAsync(Guid id, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync($"Aufgabe {id}", abbruch);   // zwei greifen gleichzeitig in denselben Korb
        var (a, z) = await ZeileAsync(id, abbruch);
        if (a.PersonId is not null && !z.Meine)
        {
            throw new FachlicherFehler("SCHON_VERGEBEN", $"Darum kümmert sich schon {z.Person}.");
        }

        if (!z.Meine)
        {
            await VolljaehrigAsync(ich, abbruch);
            a.PersonId = ich;
            NeuMahnen(a);
            a.GeaendertVon(db.NeuerVorgang("Aufgabe übernommen", ausfuehrung, zeit));
            await db.SaveChangesAsync(abbruch);
        }

        await transaktion.CommitAsync(abbruch);
        return Schritte(z.Angaben.VeranstaltungId, $"Sie kümmern sich um „{a.Text}“.");
    }

    /// <summary>Eine eigene Aufgabe abgeben: zurück in den Korb der Rolle oder, ohne Rolle, wieder offen für die Veranstaltungsleitung.</summary>
    public async Task<NaechsteSchritte> AbgebenAsync(Guid id, CancellationToken abbruch = default)
    {
        var (a, z) = await ZeileAsync(id, abbruch);
        if (!z.Meine || a.Erledigt)
        {
            throw new FachlicherFehler("NICHT_MEINE", "Abgeben können Sie nur eigene offene Aufgaben.");
        }

        if (a.Ebene is null && a.Rolle is null)
        {
            throw new FachlicherFehler("KEIN_KORB", "Diese Aufgabe gehört zu keiner Rolle und keiner Veranstaltung. Sprechen Sie mit der Person, die sie vergeben hat.");
        }

        a.PersonId = null;
        NeuMahnen(a);
        a.GeaendertVon(db.NeuerVorgang("Aufgabe abgegeben", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return Schritte(null, $"„{a.Text}“ ist abgegeben.");
    }

    // ---- Helfer ----

    private async Task UebernehmenAsync(Aufgabe a, Aufgabenentwurf e, CancellationToken abbruch)
    {
        var ich = Angemeldet();
        var text = VersammlungsDienst.Kurz(e.Text, "Bitte sagen, was zu tun ist");
        if (new[] { e.Fristtage is not null, e.FesteFrist is not null, e.Meldeart is not null }.Count(x => x) > 1 || e.Meldeart is { } m && (!Enum.IsDefined(m) || m == Domain.Repertoire.Meldeart.Auffuehrungsrecht) || (e.Fristtage is { } t && Math.Abs(t) > Aufgabenregeln.HoechstensTage) || (e.Rolle is { } r && !Enum.IsDefined(r)))
        {
            throw new FachlicherFehler("FRIST_UNGUELTIG", $"Bitte entweder einen festen Tag oder höchstens {Aufgabenregeln.HoechstensTage} Tage vor oder nach der Veranstaltung angeben.");
        }

        if (e.VeranstaltungId is { } id)
        {
            var v = await veranstaltungen.ZumLeitenAsync(id, abbruch);
            if (e.Ebene is not { } ebene || !Enum.IsDefined(ebene))
            {
                throw new FachlicherFehler("EBENE_FEHLT", "Bitte wählen, zu welchem Bereich die Aufgabe gehört.");
            }

            if (e.PersonId is { } p && p != a.PersonId && !(await veranstaltungen.WaehlbareAsync(v, abbruch)).Any(x => x.Id == p))
            {
                throw new FachlicherFehler("PERSON_PASST_NICHT", "Zuständig sein können volljährige Mitglieder, Eltern und Funktionsträger.");
            }

            await Aufgabenbezug.SetzenAsync(db, a, id, e.PunktId, abbruch);
        }
        else
        {
            if (e.Ebene is not null || e.PunktId is not null || e.Fristtage is not null || e.Meldeart is not null || (e.PersonId is null && e.Rolle is null))
            {
                throw new FachlicherFehler("AUFGABE_UNVOLLSTAENDIG", "Bitte sagen, wer sich darum kümmert.");
            }

            if (e.PersonId != ich && !await DarfVergebenAsync(ich, abbruch))
            {
                throw new FachlicherFehler("NUR_FUER_SICH", "Aufgaben an andere vergeben alle, die eine Funktion im Verein haben.");
            }

            if (e.PersonId is { } p && p != ich && p != a.PersonId && !(await AlleAsync(abbruch)).Any(x => x.Id == p))
            {
                throw new FachlicherFehler("PERSON_PASST_NICHT", "Allgemeine Aufgaben gehen an Volljährige mit einer Funktion im Verein.");
            }

            if (e.PersonId == ich)
            {
                await VolljaehrigAsync(ich, abbruch);
            }
        }

        if ((a.Fristtage, a.FesteFrist, a.Meldeart, a.Rolle, a.PersonId) != (e.Fristtage, e.FesteFrist, e.Meldeart, e.Rolle, e.PersonId))
        {
            NeuMahnen(a);
        }

        (a.Text, a.Ebene, a.Fristtage, a.FesteFrist, a.Meldeart, a.Rolle, a.PersonId) = (text, e.Ebene, e.Fristtage, e.FesteFrist, e.Meldeart, e.Rolle, e.PersonId);
    }

    /// <summary>Neue Frist oder Zuständigkeit: Die nächste Überschreitung wird wieder gemeldet.</summary>
    private static void NeuMahnen(Aufgabe a) => (a.ErinnertDurch, a.ErinnertDurchId, a.WeitergegebenDurch, a.WeitergegebenDurchId) = (null, null, null, null);

    private Task<List<Abwesenheitszeit>> AbwesendeAsync(CancellationToken abbruch) =>
        db.Q<Domain.Termine.Abwesenheit>().Where(a => a.EinheitId == null && a.BeendetDurchId == null && a.Von <= Heute && a.Bis >= Heute).Select(a => new Abwesenheitszeit(a.PersonId, a.Von, a.Bis, a.VertretendePersonId)).ToListAsync(abbruch);

    /// <summary>Für wen die Person heute einspringt; gerechnet, nie umgeschrieben: Nach der Abwesenheit ist alles wie vorher.</summary>
    private async Task<IReadOnlySet<Guid>> VertretenAsync(Guid ich, CancellationToken abbruch) => Abwesenheitsregeln.VertrittAm(ich, Heute, await AbwesendeAsync(abbruch));

    private async Task VolljaehrigAsync(Guid person, CancellationToken abbruch)
    {
        if (!(await Familienrechte.VolljaehrigeAsync(db, Heute, [person], abbruch)).Contains(person))
        {
            throw new FachlicherFehler("NICHT_VOLLJAEHRIG", "Zuständig werden nur Volljährige.");
        }
    }

    /// <summary>Wer etwas zugewiesen bekommt, erfährt es auf dem Handy; auf „Heute“ steht es ohnehin.</summary>
    private async Task BescheidAsync(Aufgabe a, Vorgang vorgang, CancellationToken abbruch)
    {
        if (a.PersonId is { } p && p != ausfuehrung.PersonId)
        {
            // Ist die Person nicht da, erfährt es auch, wer ihre Aufgaben sieht
            Guid[] an = Abwesenheitsregeln.Vertretung(p, Heute, await AbwesendeAsync(abbruch)) is { } v ? [p, v] : [p];
            await postausgang.PushEinstellenAsync(vorgang, an, "Neue Aufgabe", "Ihnen wurde eine Aufgabe zugewiesen.", "aufgaben", "Aufgabe zugewiesen", abbruch);
        }
    }

    private async Task<(Aufgabe A, Aufgabenzeile Zeile)> ZeileAsync(Guid id, CancellationToken abbruch)
    {
        var a = await db.Q<Aufgabe>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw Unbekannt();
        var bezug = (await Aufgabenbezug.VeranstaltungenAsync(db, [a], abbruch)).GetValueOrDefault(id);
        var leiten = bezug is { Gestrichen: false } && (await veranstaltungen.LeitenAsync(bezug.Veranstaltung, abbruch)).Erlaubt;
        var z = (await ZeilenAsync([a], leiten, abbruch))[0];
        return z.Meine || z.InVertretung || z.ImKorb || z.Weitergegeben || z.Aendern ? (a, z) : throw Unbekannt();
    }

    private async Task<(Aufgabe A, Aufgabenzeile Zeile)> ZumAendernAsync(Guid id, CancellationToken abbruch)
    {
        var (a, z) = await ZeileAsync(id, abbruch);
        return z.Aendern ? (a, z) : throw new FachlicherFehler("NICHT_AENDERN", "Aufgaben ändert die Veranstaltungsleitung oder wer sie vergeben hat.");
    }

    private static FachlicherFehler Unbekannt() => new("UNBEKANNT", "Diese Aufgabe gibt es nicht mehr, oder sie ist nicht Ihre.", abhilfe: new("Aufgaben", "aufgaben"));

    private Task<bool> DarfVergebenAsync(Guid ich, CancellationToken abbruch) => db.Gueltig<Funktion>(Heute).AnyAsync(f => f.PersonId == ich, abbruch);

    /// <summary>Für allgemeine Aufgaben: alle Volljährigen mit einer Funktion im Verein.</summary>
    internal async Task<IReadOnlyList<Personenwahl>> AlleAsync(CancellationToken abbruch)
    {
        var ids = await db.Gueltig<Funktion>(Heute).Select(f => f.PersonId).Distinct().ToListAsync(abbruch);
        return (await Versammlungsrechte.NamenAsync(db, Heute, await Familienrechte.VolljaehrigeAsync(db, Heute, ids, abbruch), abbruch))
            .Select(n => new Personenwahl(n.Key, n.Value)).OrderBy(p => p.Name, StringComparer.CurrentCulture).ToList();
    }

    private Guid Angemeldet() => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    private static NaechsteSchritte Schritte(Guid? veranstaltung, string meldung) =>
        veranstaltung is { } v ? VeranstaltungsDienst.Schritte(v, meldung) : NaechsteSchritte.Mit(meldung, new Folgeschritt("Aufgaben", "/aufgaben", true));
}
