using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Teilhabe;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Teilhabe;

/// <summary>Port zur Feldverschlüsselung besonders geschützter Angaben (FA-603, webkern WK-403). Erst nach der Rechteprüfung aufrufen.</summary>
public interface IFeldschutz
{
    /// <param name="klartext">Der Text.</param>
    /// <param name="bindung">Wozu der Wert gehört; beim Entschlüsseln muss sie gleich sein.</param>
    string Verschluesseln(string klartext, string bindung);

    /// <exception cref="FachlicherFehler">Der Schlüssel fehlt oder der Wert ist verändert.</exception>
    string Entschluesseln(string geheimtext, string bindung);
}

/// <summary>Angabe im Klartext; ein leerer Text heißt: keine Angabe.</summary>
public sealed record Profilangabe(Teilhabeart Art, string Text, Teilhabesicht Sicht);

public sealed record Profilfreigabe(Guid EinheitId, string Gruppe, bool Freigegeben);

public sealed record Profilzugriff(string Wer, DateTimeOffset Wann, bool Notfall);

/// <summary>Das ganze Profil für die Person selbst und ihre Vertretenden.</summary>
public sealed record Profilansicht(Guid PersonId, string Name, IReadOnlyList<Profilangabe> Angaben, IReadOnlyList<Profilfreigabe> Freigaben,
    IReadOnlyList<Profilzugriff> Zugriffe);

/// <summary>Was Übungsleitung oder Inklusionsbeauftragte zu einer Person sehen.</summary>
public sealed record Hinweise(Guid PersonId, string Name, IReadOnlyList<Profilangabe> Angaben, bool HatNotfallhinweise);

public sealed record Wahl(Guid Id, string Name);

public sealed record Teilhabeuebersicht(IReadOnlyList<Wahl> Personen, IReadOnlyList<Wahl> Gruppen, bool Inklusionsbeauftragt);

/// <summary>
/// Teilhabeprofile (UC-601, UC-602, FA-601 bis FA-603). Anlegen und freigeben dürfen nur die Person selbst (volljährig) und wer für sie
/// einwilligen darf. Vorstand und Geschäftsführung haben bewusst keinen Zugriff: sehen dürfen nur die Übungsleitung freigegebener Gruppen und
/// die Inklusionsbeauftragten, und jeder Zugriff wird vor der Anzeige protokolliert.
/// </summary>
public sealed class TeilhabeDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, IFeldschutz feldschutz)
{
    private DateOnly Heute => Vereinszeit.Heute(zeit);

    private Guid Angemeldet() => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    /// <summary>Wessen Profil man pflegen darf und in welchen Gruppen man Hinweise sieht; nennt keine Inhalte.</summary>
    public async Task<Teilhabeuebersicht> UebersichtAsync(CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var namen = await NamenAsync(await PflegbareAsync(ich, abbruch), abbruch);
        var geleitet = await GeleiteteAsync(ich, abbruch);
        var gruppen = await db.Gueltig<Einheitsangaben>(Heute).Where(e => geleitet.Contains(e.EinheitId)).Select(e => new Wahl(e.EinheitId, e.Name)).ToListAsync(abbruch);
        return new(namen.Select(n => new Wahl(n.Key, n.Value)).OrderByDescending(w => w.Id == ich).ThenBy(w => w.Name, StringComparer.CurrentCulture).ToList(),
            gruppen.OrderBy(g => g.Name, StringComparer.CurrentCulture).ToList(), await InklusionsbeauftragtAsync(ich, abbruch));
    }

    // ---------- Familie ----------

    public async Task<Profilansicht> ProfilAsync(Guid personId, CancellationToken abbruch = default)
    {
        await PflegenSicherstellenAsync(personId, abbruch);
        var angaben = (await GeltendeAsync([personId], abbruch))[personId].ToDictionary(a => a.Art);
        var freigegeben = await db.Q<Teilhabefreigabe>().Where(f => f.PersonId == personId && f.BeendetDurchId == null).Select(f => f.EinheitId).ToListAsync(abbruch);
        var gruppen = await GruppenVonAsync(personId, abbruch);
        var zugriffe = await db.Q<Teilhabezugriff>().AsNoTracking().Where(z => z.PersonId == personId)
            .OrderByDescending(z => z.Vorgang.Zeitpunkt).Take(100).Select(z => new { z.Vorgang.HandelndePersonId, z.Vorgang.Zeitpunkt, z.Notfall }).ToListAsync(abbruch);
        var namen = await NamenAsync(zugriffe.Select(z => z.HandelndePersonId).OfType<Guid>().Append(personId), abbruch);
        return new(personId, namen.GetValueOrDefault(personId, "?"),
            Enum.GetValues<Teilhabeart>().Select(art => angaben.TryGetValue(art, out var a) ? Klartext(a) : new Profilangabe(art, "", Teilhaberegeln.Vorschlag(art))).ToList(),
            gruppen.Select(g => new Profilfreigabe(g.Id, g.Name, freigegeben.Contains(g.Id))).ToList(),
            zugriffe.Select(z => new Profilzugriff(z.HandelndePersonId is { } p ? namen.GetValueOrDefault(p, "?") : "?", z.Zeitpunkt, z.Notfall)).ToList());
    }

    /// <summary>
    /// Speichert Angaben und Freigaben. Geänderte Angaben werden neue Fassungen; eine geleerte Angabe verschwindet mit allen Fassungen. Nicht
    /// genannte Arten bleiben unverändert.
    /// </summary>
    /// <param name="personId">Wessen Profil.</param>
    /// <param name="angaben">Angaben im Klartext.</param>
    /// <param name="gruppen">Gruppen, deren Übungsleitung das Profil sehen darf; alle anderen Freigaben enden.</param>
    /// <param name="einwilligung">Ausdrückliche Einwilligung in die Speicherung (Art. 9 Abs. 2 DSGVO ⚑ prüfen); Pflicht, sobald Text dabei ist.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<NaechsteSchritte> SpeichernAsync(Guid personId, IReadOnlyCollection<Profilangabe> angaben, IReadOnlyCollection<Guid> gruppen, bool einwilligung,
        CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(angaben);
        ArgumentNullException.ThrowIfNull(gruppen);
        await PflegenSicherstellenAsync(personId, abbruch);
        var neu = angaben.Select(a => a with { Text = a.Text?.ReplaceLineEndings("\n").Trim() ?? "" }).ToList();
        if (neu.Any(a => a.Text.Length > Teilhaberegeln.Hoechstlaenge || !Enum.IsDefined(a.Art) || !Enum.IsDefined(a.Sicht)) || neu.DistinctBy(a => a.Art).Count() != neu.Count)
        {
            throw new FachlicherFehler("ANGABE_UNGUELTIG", $"Jede Angabe darf höchstens {Teilhaberegeln.Hoechstlaenge} Zeichen lang sein.");
        }

        if (!einwilligung && neu.Any(a => a.Text.Length > 0))
        {
            throw new FachlicherFehler("EINWILLIGUNG_FEHLT", "Bitte der Speicherung zustimmen. Ohne Einwilligung speichert der Verein keine dieser Angaben.");
        }

        var eigene = (await GruppenVonAsync(personId, abbruch)).Select(g => g.Id).ToHashSet();
        if (gruppen.Any(g => !eigene.Contains(g)))
        {
            throw new FachlicherFehler("GRUPPE_UNBEKANNT", "Freigeben lässt sich das Profil nur für Gruppen, in denen die Person aktiv ist.");
        }

        var geltend = (await GeltendeAsync([personId], abbruch))[personId].ToDictionary(a => a.Art, Klartext);
        var vorgang = db.NeuerVorgang(einwilligung ? "Teilhabeprofil gespeichert (mit Einwilligung)" : "Teilhabeprofil gespeichert", ausfuehrung, zeit);
        foreach (var a in neu)
        {
            if (a.Text.Length == 0)
            {
                db.RemoveRange(await db.Q<Teilhabeangabe>().Where(x => x.PersonId == personId && x.Art == a.Art).ToListAsync(abbruch));
            }
            else if (geltend.GetValueOrDefault(a.Art) != a)
            {
                var fassung = new Teilhabeangabe { PersonId = personId, Art = a.Art, Sicht = a.Sicht };
                fassung.Geheimtext = feldschutz.Verschluesseln(a.Text, fassung.Bindung);
                fassung.Durch(vorgang);
                db.Add(fassung);
            }
        }

        var offen = await db.Q<Teilhabefreigabe>().Where(f => f.PersonId == personId && f.BeendetDurchId == null).ToListAsync(abbruch);
        foreach (var f in offen.Where(f => !gruppen.Contains(f.EinheitId)))
        {
            f.BeendetVon(vorgang);
        }

        foreach (var g in gruppen.Distinct().Where(g => offen.All(f => f.EinheitId != g)))
        {
            var f = new Teilhabefreigabe { PersonId = personId, EinheitId = g };
            f.AngelegtVon(vorgang);
            db.Add(f);
        }

        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit(gruppen.Count > 0 ? "Gespeichert. Die Übungsleitung der freigegebenen Gruppen sieht die Hinweise ab sofort."
            : "Gespeichert. Das Profil ist für keine Gruppe freigegeben; die Übungsleitung sieht es nicht.");
    }

    /// <summary>Löscht alle Angaben in allen Fassungen und alle Freigaben endgültig. Das Zugriffsprotokoll bleibt der Familie erhalten.</summary>
    public async Task<NaechsteSchritte> LoeschenAsync(Guid personId, CancellationToken abbruch = default)
    {
        await PflegenSicherstellenAsync(personId, abbruch);
        db.RemoveRange(await db.Q<Teilhabeangabe>().Where(a => a.PersonId == personId).ToListAsync(abbruch));
        db.RemoveRange(await db.Q<Teilhabefreigabe>().Where(f => f.PersonId == personId).ToListAsync(abbruch));
        db.NeuerVorgang("Teilhabeprofil gelöscht", ausfuehrung, zeit);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Das Teilhabeprofil ist gelöscht.");
    }

    // ---------- Übungsleitung und Inklusionsbeauftragte ----------

    /// <summary>Praktische Hinweise einer selbst geleiteten Gruppe (UC-602).</summary>
    public async Task<(string Gruppe, IReadOnlyList<Hinweise> Hinweise)> GruppeAsync(Guid einheitId, CancellationToken abbruch = default)
    {
        if (!(await GeleiteteAsync(Angemeldet(), abbruch)).Contains(einheitId))
        {
            throw KeinZugriff();
        }

        var name = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.EinheitId == einheitId).Select(e => e.Name).FirstOrDefaultAsync(abbruch);
        return (name ?? "?", await HinweiseAsync(await FreigegebeneAsync([einheitId], abbruch), false, false, abbruch));
    }

    /// <summary>Alle Profile für die Inklusionsbeauftragten, ohne die Notfallangaben.</summary>
    public async Task<IReadOnlyList<Hinweise>> AlleAsync(CancellationToken abbruch = default)
    {
        if (!await InklusionsbeauftragtAsync(Angemeldet(), abbruch))
        {
            throw KeinZugriff();
        }

        return await HinweiseAsync(await db.Q<Teilhabeangabe>().Select(a => a.PersonId).Distinct().ToListAsync(abbruch), true, false, abbruch);
    }

    /// <summary>Im Notfall öffnen: zeigt auch die Notfallhinweise und steht als Notfall im Protokoll der Familie.</summary>
    public async Task<Hinweise> NotfallAsync(Guid personId, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var beauftragt = await InklusionsbeauftragtAsync(ich, abbruch);
        if (!beauftragt && !(await FreigegebeneAsync(await GeleiteteAsync(ich, abbruch), abbruch)).Contains(personId))
        {
            throw KeinZugriff();
        }

        return (await HinweiseAsync([personId], beauftragt, true, abbruch)).SingleOrDefault() ?? throw KeinZugriff();
    }

    private async Task<IReadOnlyList<Hinweise>> HinweiseAsync(IReadOnlyCollection<Guid> personen, bool beauftragt, bool notfall, CancellationToken abbruch)
    {
        var geltend = await GeltendeAsync(personen, abbruch);
        var treffer = geltend.Select(g => (Person: g.Key, Alle: g.ToList(), Sichtbar: g.Where(a => Teilhaberegeln.Sichtbar(a.Sicht, beauftragt, notfall)).ToList()))
            .Where(x => x.Sichtbar.Count > 0 || x.Alle.Any(a => a.Sicht == Teilhabesicht.NurNotfall)).ToList();
        if (treffer.Count > 0)
        {
            // Erst protokollieren, dann entschlüsseln: Ohne Protokoll gibt es keine Angaben. Auch „hat Notfallhinweise“ ist eine Angabe.
            var vorgang = db.NeuerVorgang(notfall ? "Teilhabeprofil im Notfall geöffnet" : "Teilhabehinweise angesehen", ausfuehrung, zeit);
            foreach (var p in treffer.Select(x => x.Person))
            {
                var z = new Teilhabezugriff { PersonId = p, Notfall = notfall };
                z.Durch(vorgang);
                db.Add(z);
            }

            await db.SaveChangesAsync(abbruch);
        }

        var namen = await NamenAsync(treffer.Select(x => x.Person), abbruch);
        return treffer.Select(x => new Hinweise(x.Person, namen.GetValueOrDefault(x.Person, "?"), x.Sichtbar.OrderBy(a => a.Art).Select(Klartext).ToList(),
            x.Alle.Any(a => a.Sicht == Teilhabesicht.NurNotfall))).OrderBy(h => h.Name, StringComparer.CurrentCulture).ToList();
    }

    // ---------- intern ----------

    private Profilangabe Klartext(Teilhabeangabe a) => new(a.Art, feldschutz.Entschluesseln(a.Geheimtext, a.Bindung), a.Sicht);

    /// <summary>Jüngste Fassung je Person und Art.</summary>
    private async Task<ILookup<Guid, Teilhabeangabe>> GeltendeAsync(IReadOnlyCollection<Guid> personen, CancellationToken abbruch) =>
        (await db.Q<Teilhabeangabe>().AsNoTracking().Include(a => a.Vorgang).Where(a => personen.Contains(a.PersonId)).ToListAsync(abbruch))
        .GroupBy(a => (a.PersonId, a.Art)).Select(g => g.OrderBy(a => a.Vorgang.Zeitpunkt).ThenBy(a => a.Id).Last()).ToLookup(a => a.PersonId);

    /// <summary>Man selbst ab Volljährigkeit und alle, für die man einwilligen darf.</summary>
    private async Task<HashSet<Guid>> PflegbareAsync(Guid ich, CancellationToken abbruch)
    {
        var ergebnis = await Familienrechte.VolljaehrigeAsync(db, Heute, [ich], abbruch);
        ergebnis.UnionWith((await Familienrechte.VertretungenAsync(db, Heute, s => s.PersonId == ich, abbruch))
            .Where(v => v.Befugnisse.Contains(Befugnis.Einwilligung)).Select(v => v.KindId));
        return ergebnis;
    }

    private async Task PflegenSicherstellenAsync(Guid personId, CancellationToken abbruch)
    {
        if (!(await PflegbareAsync(Angemeldet(), abbruch)).Contains(personId))
        {
            throw KeinZugriff();
        }
    }

    /// <summary>Nur wer die Gruppe selbst trainiert; eine Abteilungsleitung oder der Vorstand gehört nicht dazu (Need-to-know).</summary>
    private async Task<List<Guid>> GeleiteteAsync(Guid ich, CancellationToken abbruch) =>
        await db.Gueltig<Funktion>(Heute).Where(f => f.PersonId == ich && f.Rolle == Rolle.Uebungsleitung).Select(f => f.EinheitId).Distinct().ToListAsync(abbruch);

    private async Task<bool> InklusionsbeauftragtAsync(Guid ich, CancellationToken abbruch) =>
        await db.Gueltig<Funktion>(Heute).AnyAsync(f => f.PersonId == ich && f.Rolle == Rolle.Inklusionsbeauftragte, abbruch);

    private async Task<List<Guid>> FreigegebeneAsync(IReadOnlyCollection<Guid> einheiten, CancellationToken abbruch)
    {
        var aktiv = db.Gueltig<Mitgliedschaft>(Heute).Where(m => m.Status == Mitgliedsstatus.Aktiv);
        return await db.Q<Teilhabefreigabe>()
            .Where(f => f.BeendetDurchId == null && einheiten.Contains(f.EinheitId) && aktiv.Any(m => m.PersonId == f.PersonId && m.EinheitId == f.EinheitId))
            .Select(f => f.PersonId).Distinct().ToListAsync(abbruch);
    }

    /// <summary>Einheiten, in denen die Person aktiv ist und die eine Übungsleitung haben können (nicht der ganze Verein).</summary>
    private async Task<List<Wahl>> GruppenVonAsync(Guid personId, CancellationToken abbruch)
    {
        var ids = db.Gueltig<Mitgliedschaft>(Heute).Where(m => m.PersonId == personId && m.Status == Mitgliedsstatus.Aktiv).Select(m => m.EinheitId);
        return await db.Gueltig<Einheitsangaben>(Heute).Where(e => ids.Contains(e.EinheitId) && e.Art != Einheitsart.Verein).OrderBy(e => e.Name)
            .Select(e => new Wahl(e.EinheitId, e.Name)).ToListAsync(abbruch);
    }

    private static FachlicherFehler KeinZugriff() => new("KEIN_ZUGRIFF", "Diese Angaben sehen nur die Familie und wer von ihr eine Freigabe hat.");

    private async Task<Dictionary<Guid, string>> NamenAsync(IEnumerable<Guid> personen, CancellationToken abbruch)
    {
        var ids = personen.Distinct().ToList();
        return (await db.Gueltig<Personenname>(Heute).Where(n => ids.Contains(n.PersonId)).ToListAsync(abbruch)).ToDictionary(n => n.PersonId, n => n.Anzeigename);
    }
}
