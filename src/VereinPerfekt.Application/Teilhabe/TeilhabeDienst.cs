using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Application.Termine;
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

    /// <inheritdoc cref="Verschluesseln(string, string)"/>
    byte[] Verschluesseln(byte[] klartext, string bindung);

    /// <inheritdoc cref="Entschluesseln(string, string)"/>
    byte[] Entschluesseln(byte[] geheim, string bindung);
}

/// <summary>Angabe im Klartext; ein leerer Text heißt: keine Angabe.</summary>
public sealed record Profilangabe(Teilhabeart Art, string Text, Teilhabesicht Sicht);

public sealed record Profilfreigabe(Guid EinheitId, string Gruppe, bool Freigegeben, bool AuchVertretung);

/// <summary>Gewünschte Freigabe für die Übungsleitung einer Gruppe, auf Wunsch auch für eine Vertretung am Tag ihres Termins.</summary>
public readonly record struct Gruppenfreigabe(Guid EinheitId, bool AuchVertretung = false)
{
    public static implicit operator Gruppenfreigabe(Guid einheitId) => new(einheitId);
}

public sealed record Profilzugriff(string Wer, DateTimeOffset Wann, Zugriffsart Art);

public sealed record Planzeile(Guid Id, string Bezeichnung, Planformat Format);

/// <summary>Das ganze Profil für die Person selbst und ihre Vertretenden.</summary>
public sealed record Profilansicht(Guid PersonId, string Name, IReadOnlyList<Profilangabe> Angaben, IReadOnlyList<Profilfreigabe> Freigaben,
    IReadOnlyList<Profilzugriff> Zugriffe, IReadOnlyList<Planzeile> Plaene);

/// <summary>Was Übungsleitung oder Inklusionsbeauftragte zu einer Person sehen.</summary>
public sealed record Hinweise(Guid PersonId, string Name, IReadOnlyList<Profilangabe> Angaben, bool HatNotfallhinweise)
{
    /// <summary>Ob man die Person im Notfall öffnen darf; eine Vertretung nur mit Freigabe.</summary>
    public bool Notfall { get; init; } = true;
}

/// <param name="Name">Name.</param>
/// <param name="Bezug">Sorgeart oder Funktion.</param>
/// <param name="Nummern">Telefonnummern, für Notfälle hinterlegte zuerst; immer leer bei <see cref="OhneNummer"/>.</param>
/// <param name="Sperren">Gerichtliche oder behördliche Sperren gegen diese Person.</param>
public sealed record Notfallkontakt(string Name, string Bezug, IReadOnlyList<string> Nummern, IReadOnlyList<Sperrart> Sperren)
{
    /// <summary>Kontakt- oder Auskunftssperre: nur Name und Warnung, keine Nummer (Klaus, 20.12.2026). Ein Abholverbot sperrt nur das Abholen.</summary>
    public bool OhneNummer => NummerGesperrt(Sperren);

    internal static bool NummerGesperrt(IEnumerable<Sperrart> sperren) => sperren.Any(s => s is Sperrart.Kontaktsperre or Sperrart.Auskunftssperre);
}

/// <summary>Was im Notfall zu einer Person zu sehen ist: immer alle Kontakte, Angaben und Pläne nur mit Freigabe.</summary>
public sealed record Notfallauskunft(Hinweise Hinweise, IReadOnlyList<Notfallkontakt> Kontakte, IReadOnlyList<Planzeile> Plaene);

public sealed record Plandatei(string Bezeichnung, Planformat Format, byte[] Inhalt);

public sealed record Offlineperson(Notfallauskunft Auskunft, IReadOnlyList<Plandatei> Plaene);

/// <summary>Hinweise einer Gruppe für das Handy der Übungsleitung, zu löschen nach <paramref name="Bis"/>.</summary>
public sealed record Offlinepaket(Guid FuerPersonId, string Gruppe, DateTimeOffset Bis, IReadOnlyList<Offlineperson> Personen);

public sealed record Wahl(Guid Id, string Name);

public sealed record Teilhabeuebersicht(IReadOnlyList<Wahl> Personen, IReadOnlyList<Wahl> Gruppen, bool Inklusionsbeauftragt);

/// <summary>
/// Teilhabeprofile (UC-601, UC-602, FA-601 bis FA-603). Anlegen und freigeben dürfen nur die Person selbst (volljährig) und wer für sie
/// einwilligen darf. Vorstand und Geschäftsführung haben bewusst keinen Zugriff: sehen dürfen nur die Übungsleitung freigegebener Gruppen,
/// auf Wunsch der Familie deren Vertretung am Tag des Termins, und die Inklusionsbeauftragten, und jeder Zugriff wird vor der Anzeige protokolliert.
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
        var geleitet = (await GeleiteteAsync(ich, abbruch)).Concat((await Vertretungen.HeuteAsync(db, ich, zeit, abbruch)).Keys).ToHashSet();
        var gruppen = await db.Gueltig<Einheitsangaben>(Heute).Where(e => geleitet.Contains(e.EinheitId)).Select(e => new Wahl(e.EinheitId, e.Name)).ToListAsync(abbruch);
        return new(namen.Select(n => new Wahl(n.Key, n.Value)).OrderByDescending(w => w.Id == ich).ThenBy(w => w.Name, StringComparer.CurrentCulture).ToList(),
            gruppen.OrderBy(g => g.Name, StringComparer.CurrentCulture).ToList(), await InklusionsbeauftragtAsync(ich, abbruch));
    }

    // ---------- Familie ----------

    public async Task<Profilansicht> ProfilAsync(Guid personId, CancellationToken abbruch = default)
    {
        await PflegenSicherstellenAsync(personId, abbruch);
        var angaben = (await GeltendeAsync([personId], abbruch))[personId].ToDictionary(a => a.Art);
        var freigegeben = await db.Q<Teilhabefreigabe>().Where(f => f.PersonId == personId && f.BeendetDurchId == null).ToDictionaryAsync(f => f.EinheitId, f => f.AuchVertretung, abbruch);
        var gruppen = await GruppenVonAsync(personId, abbruch);
        var zugriffe = await db.Q<Teilhabezugriff>().AsNoTracking().Where(z => z.PersonId == personId)
            .OrderByDescending(z => z.Vorgang.Zeitpunkt).Take(100).Select(z => new { z.Vorgang.HandelndePersonId, z.Vorgang.Zeitpunkt, z.Art }).ToListAsync(abbruch);
        var namen = await NamenAsync(zugriffe.Select(z => z.HandelndePersonId).OfType<Guid>().Append(personId), abbruch);
        return new(personId, namen.GetValueOrDefault(personId, "?"),
            Enum.GetValues<Teilhabeart>().Select(art => angaben.TryGetValue(art, out var a) ? Klartext(a) : new Profilangabe(art, "", Teilhaberegeln.Vorschlag(art))).ToList(),
            gruppen.Select(g => new Profilfreigabe(g.Id, g.Name, freigegeben.ContainsKey(g.Id), freigegeben.GetValueOrDefault(g.Id))).ToList(),
            zugriffe.Select(z => new Profilzugriff(z.HandelndePersonId is { } p ? namen.GetValueOrDefault(p, "?") : "?", z.Zeitpunkt, z.Art)).ToList(),
            (await PlaeneAsync([personId], abbruch))[personId].ToList());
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
    public async Task<NaechsteSchritte> SpeichernAsync(Guid personId, IReadOnlyCollection<Profilangabe> angaben, IReadOnlyCollection<Gruppenfreigabe> gruppen, bool einwilligung,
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
        var gewuenscht = gruppen.DistinctBy(g => g.EinheitId).ToDictionary(g => g.EinheitId, g => g.AuchVertretung);
        if (gewuenscht.Keys.Any(g => !eigene.Contains(g)))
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
        foreach (var f in offen)
        {
            if (!gewuenscht.TryGetValue(f.EinheitId, out var auchVertretung))
            {
                f.BeendetVon(vorgang);
            }
            else if (f.AuchVertretung != auchVertretung)
            {
                f.AuchVertretung = auchVertretung;
                f.GeaendertVon(vorgang);
            }
        }

        foreach (var (g, auchVertretung) in gewuenscht.Where(g => offen.All(f => f.EinheitId != g.Key)))
        {
            var f = new Teilhabefreigabe { PersonId = personId, EinheitId = g, AuchVertretung = auchVertretung };
            f.AngelegtVon(vorgang);
            db.Add(f);
        }

        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit(gruppen.Count > 0 ? "Gespeichert. Die Übungsleitung der freigegebenen Gruppen sieht die Hinweise ab sofort."
            : "Gespeichert. Das Profil ist für keine Gruppe freigegeben; die Übungsleitung sieht es nicht.");
    }

    /// <summary>Löscht alle Angaben in allen Fassungen, Notfallpläne und Freigaben endgültig. Das Zugriffsprotokoll bleibt der Familie bis zum Fristende.</summary>
    public async Task<NaechsteSchritte> LoeschenAsync(Guid personId, CancellationToken abbruch = default)
    {
        await PflegenSicherstellenAsync(personId, abbruch);
        db.RemoveRange(await db.Q<Teilhabeangabe>().Where(a => a.PersonId == personId).ToListAsync(abbruch));
        db.RemoveRange(await db.Q<Notfallplan>().Where(p => p.PersonId == personId).ToListAsync(abbruch));
        db.RemoveRange(await db.Q<Teilhabefreigabe>().Where(f => f.PersonId == personId).ToListAsync(abbruch));
        db.NeuerVorgang("Teilhabeprofil gelöscht", ausfuehrung, zeit);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Das Teilhabeprofil ist gelöscht.");
    }

    /// <summary>Notfallplan hochladen (FA-602): PDF, JPEG oder PNG, erkannt am Inhalt.</summary>
    public async Task<NaechsteSchritte> PlanHinzufuegenAsync(Guid personId, string? bezeichnung, byte[] inhalt, bool einwilligung, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(inhalt);
        await PflegenSicherstellenAsync(personId, abbruch);
        if (!einwilligung)
        {
            throw new FachlicherFehler("EINWILLIGUNG_FEHLT", "Bitte der Speicherung zustimmen. Ohne Einwilligung speichert der Verein den Plan nicht.");
        }

        if (inhalt.Length > Teilhaberegeln.PlanBytesHoechstens || Teilhaberegeln.Format(inhalt) is not { } format)
        {
            throw new FachlicherFehler("PLAN_UNGUELTIG", $"Bitte eine PDF-Datei oder ein Foto (JPEG, PNG) mit höchstens {Teilhaberegeln.PlanBytesHoechstens / 1024 / 1024} MB wählen.");
        }

        if (await db.Q<Notfallplan>().CountAsync(p => p.PersonId == personId, abbruch) >= Teilhaberegeln.PlaeneHoechstens)
        {
            throw new FachlicherFehler("ZU_VIELE_PLAENE", $"Mehr als {Teilhaberegeln.PlaeneHoechstens} Notfallpläne sind nicht möglich. Bitte zuerst einen alten löschen.");
        }

        var name = string.IsNullOrWhiteSpace(bezeichnung) ? "Notfallplan" : bezeichnung.Trim();
        var plan = new Notfallplan { PersonId = personId, Format = format };
        plan.Geheimtext = feldschutz.Verschluesseln(name.Length > 100 ? name[..100] : name, plan.Bindung);
        plan.Geheiminhalt = feldschutz.Verschluesseln(inhalt, plan.Bindung);
        plan.Durch(db.NeuerVorgang("Notfallplan gespeichert (mit Einwilligung)", ausfuehrung, zeit));
        db.Add(plan);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Der Notfallplan ist gespeichert. Die Übungsleitung freigegebener Gruppen sieht ihn nur im Notfall.");
    }

    public async Task<NaechsteSchritte> PlanLoeschenAsync(Guid personId, Guid planId, CancellationToken abbruch = default)
    {
        await PflegenSicherstellenAsync(personId, abbruch);
        db.Remove(await db.Q<Notfallplan>().SingleOrDefaultAsync(p => p.Id == planId && p.PersonId == personId, abbruch) ?? throw KeinZugriff());
        db.NeuerVorgang("Notfallplan gelöscht", ausfuehrung, zeit);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Der Notfallplan ist gelöscht.");
    }

    /// <summary>Datei eines Notfallplans. Für die Familie ohne Protokoll, sonst nur mit Freigabe und als Notfall protokolliert.</summary>
    public async Task<Plandatei> PlanOeffnenAsync(Guid planId, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var plan = await db.Q<Notfallplan>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == planId, abbruch) ?? throw KeinZugriff();
        if (!(await PflegbareAsync(ich, abbruch)).Contains(plan.PersonId))
        {
            if (!await AngabenSichtbarAsync(ich, plan.PersonId, abbruch))
            {
                throw KeinZugriff();
            }

            await ProtokollierenAsync([plan.PersonId], Zugriffsart.Notfall, abbruch);
        }

        return Datei(plan);
    }

    /// <summary>
    /// Löscht das Zugriffsprotokoll nach der Frist im Vereinsprofil (FA-603; Vorgabe 1 Jahr, Klaus, 20.12.2026 ⚑ prüfen) samt den Vorgängen, die
    /// nur diesen Zugriff festhalten. Liefert die Zahl der gelöschten Zugriffe.
    /// </summary>
    public async Task<int> AlteZugriffeLoeschenAsync(CancellationToken abbruch = default)
    {
        var frist = (await Verein.VereinsprofilDienst.ProfilAsync(db, Heute, abbruch)).Fristen.Teilhabezugriffe;
        var grenze = zeit.GetUtcNow().AddDays(-frist);
        var alte = await db.Q<Teilhabezugriff>().Include(z => z.Vorgang).Where(z => z.Vorgang.Zeitpunkt < grenze).ToListAsync(abbruch);
        if (alte.Count == 0)
        {
            return 0;
        }

        db.RemoveRange(alte);
        db.RemoveRange(alte.Select(z => z.Vorgang).Distinct());
        db.Add(Vorgang.Neu("Zugriffsprotokoll gelöscht", zeit.GetUtcNow(), Kanal.Automatik, regel: $"Löschfrist {frist} Tage nach dem Zugriff", grund: $"{alte.Count} Zugriffe"));
        await db.SaveChangesAsync(abbruch);
        return alte.Count;
    }

    // ---------- Übungsleitung und Inklusionsbeauftragte ----------

    /// <summary>
    /// Selbst geleitete oder heute vertretene Gruppe (UC-602): alle aktiven Mitglieder, damit niemand durch die Liste markiert wird (Grundsatz 3), mit den praktischen
    /// Hinweisen derer, die das Profil freigegeben haben.
    /// </summary>
    public async Task<(string Gruppe, IReadOnlyList<Hinweise> Hinweise)> GruppeAsync(Guid einheitId, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var leitet = (await GeleiteteAsync(ich, abbruch)).Contains(einheitId);
        var vertreten = leitet ? null : (await Vertretungen.HeuteAsync(db, ich, zeit, abbruch)).GetValueOrDefault(einheitId);
        if (!leitet && vertreten is null)
        {
            throw KeinZugriff();
        }

        var freigegeben = leitet ? await FreigegebeneAsync([einheitId], false, abbruch) : (await FreigegebeneAsync([einheitId], true, abbruch)).Where(vertreten!.Personen.Contains).ToList();
        var name = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.EinheitId == einheitId).Select(e => e.Name).FirstOrDefaultAsync(abbruch);
        var hinweise = await HinweiseAsync(freigegeben, false, abbruch);
        var uebrige = (vertreten?.Personen.ToList() ?? await AktiveAsync([einheitId], abbruch)).Except(hinweise.Select(h => h.PersonId)).ToList();
        return (name ?? "?", hinweise.Concat((await NamenAsync(uebrige, abbruch)).Select(n => new Hinweise(n.Key, n.Value, [], false) { Notfall = leitet || freigegeben.Contains(n.Key) }))
            .OrderBy(h => h.Name, StringComparer.CurrentCulture).ToList());
    }

    /// <summary>Alle Profile für die Inklusionsbeauftragten, ohne die Notfallangaben.</summary>
    public async Task<IReadOnlyList<Hinweise>> AlleAsync(CancellationToken abbruch = default)
    {
        if (!await InklusionsbeauftragtAsync(Angemeldet(), abbruch))
        {
            throw KeinZugriff();
        }

        return await HinweiseAsync(await db.Q<Teilhabeangabe>().Select(a => a.PersonId).Union(db.Q<Notfallplan>().Select(p => p.PersonId)).ToListAsync(abbruch), true, abbruch);
    }

    /// <summary>
    /// Im Notfall öffnen: für jedes aktive Mitglied der geleiteten Gruppen alle Kontakte, auch ohne Profil (Grundsatz 4, NFA-21); Angaben und
    /// Pläne nur mit Freigabe. Eine Vertretung öffnet nur, wer für sie freigegeben ist. Steht immer als Notfall im Protokoll der Familie.
    /// </summary>
    public async Task<Notfallauskunft> NotfallAsync(Guid personId, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        if (!await InklusionsbeauftragtAsync(ich, abbruch) && !(await AktiveAsync(await GeleiteteAsync(ich, abbruch), abbruch)).Contains(personId)
            && !(await FuerVertretungAsync(ich, abbruch)).Contains(personId))
        {
            throw KeinZugriff();
        }

        await ProtokollierenAsync([personId], Zugriffsart.Notfall, abbruch);
        return (await AuskunftAsync([personId], await AngabenSichtbarAsync(ich, personId, abbruch) ? [personId] : [], await InklusionsbeauftragtAsync(ich, abbruch), abbruch)).Single();
    }

    /// <summary>
    /// Notfallkontakte, Hinweise und Pläne einer geleiteten Gruppe für das Handy, falls am Platz kein Netz ist (FA-504, FA-602). Enthält die
    /// Notfallangaben und wird deshalb für jede Person protokolliert. Das Gerät löscht das Paket nach der gewählten Zeit, bei einer Vertretung
    /// spätestens am Ende des Tages oder des Termins; sie bekommt nur, wer für sie freigegeben ist.
    /// </summary>
    public async Task<Offlinepaket> OfflineAsync(Guid einheitId, int stunden, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var leitet = (await GeleiteteAsync(ich, abbruch)).Contains(einheitId);
        var vertreten = leitet ? null : (await Vertretungen.HeuteAsync(db, ich, zeit, abbruch)).GetValueOrDefault(einheitId);
        if (!leitet && vertreten is null)
        {
            throw KeinZugriff();
        }

        if (stunden is < 1 or > Teilhaberegeln.OfflineStundenHoechstens)
        {
            throw new FachlicherFehler("DAUER_UNGUELTIG", $"Bitte 1 bis {Teilhaberegeln.OfflineStundenHoechstens} Stunden wählen.");
        }

        var freigegeben = leitet ? await FreigegebeneAsync([einheitId], false, abbruch) : (await FreigegebeneAsync([einheitId], true, abbruch)).Where(vertreten!.Personen.Contains).ToList();
        var personen = leitet ? await AktiveAsync([einheitId], abbruch) : freigegeben;
        var bis = zeit.GetUtcNow().AddHours(stunden);
        if (vertreten is not null && new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(vertreten.Bis, Vereinszeit.Zone), TimeSpan.Zero) is var schluss && schluss < bis)
        {
            bis = schluss;
        }

        await ProtokollierenAsync(personen, Zugriffsart.Offline, abbruch);
        var dateien = (await db.Q<Notfallplan>().AsNoTracking().Where(p => freigegeben.Contains(p.PersonId)).ToListAsync(abbruch)).ToLookup(p => p.PersonId, Datei);
        var name = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.EinheitId == einheitId).Select(e => e.Name).FirstOrDefaultAsync(abbruch);
        return new(ich, name ?? "?", bis, (await AuskunftAsync(personen, freigegeben, false, abbruch))
            .Select(a => new Offlineperson(a, dateien[a.Hinweise.PersonId].ToList())).ToList());
    }

    private async Task<IReadOnlyList<Notfallauskunft>> AuskunftAsync(IReadOnlyCollection<Guid> personen, IReadOnlyCollection<Guid> mitAngaben, bool beauftragt,
        CancellationToken abbruch)
    {
        var angaben = await GeltendeAsync(mitAngaben, abbruch);
        var plaene = await PlaeneAsync(mitAngaben, abbruch);
        var kontakte = await KontakteAsync(personen, abbruch);
        var namen = await NamenAsync(personen, abbruch);
        return personen.Select(p => new Notfallauskunft(
                new(p, namen.GetValueOrDefault(p, "?"), angaben[p].Where(a => Teilhaberegeln.Sichtbar(a.Sicht, beauftragt, true)).OrderBy(a => a.Art).Select(Klartext).ToList(), false),
                kontakte[p].ToList(), plaene[p].ToList()))
            .OrderBy(a => a.Hinweise.Name, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>
    /// Alle hinterlegten Kontakte je Person: Sorgeberechtigte, Notfallkontakte, dann weitere Bezugspersonen. Auch gesperrte Personen erscheinen
    /// (FA-210: im Notfall immer alle), aber zuletzt und mit der Sperre; bei Kontakt- oder Auskunftssperre verlässt die Nummer den Dienst nicht.
    /// </summary>
    private async Task<ILookup<Guid, Notfallkontakt>> KontakteAsync(IReadOnlyCollection<Guid> personen, CancellationToken abbruch)
    {
        var bezuege = (await Familienrechte.VertretungenAsync(db, Heute, s => personen.Contains(s.KindId), abbruch))
            .Select(v => (Kind: v.KindId, v.PersonId, Rang: 0, Reihenfolge: (int)v.Art, Bezug: Anzeige.Text(v.Art)))
            .Concat((await db.Gueltig<Bezugsperson>(Heute).Where(b => personen.Contains(b.KindId)).ToListAsync(abbruch))
                .Select(b => (Kind: b.KindId, b.PersonId, Rang: b.Funktion == Bezugsfunktion.Notfallkontakt ? 1 : 2, b.Reihenfolge, Bezug: Anzeige.Text(b.Funktion))))
            .ToList();
        var ids = bezuege.Select(b => b.PersonId).Distinct().ToList();
        var namen = await NamenAsync(ids, abbruch);
        var nummern = (await db.Gueltig<Kontaktweg>(Heute).Where(k => ids.Contains(k.PersonId) && k.Art != Kontaktart.Mail).ToListAsync(abbruch))
            .OrderByDescending(k => k.Verwendung == Kontaktverwendung.Notfall).ThenBy(k => k.Art).ThenBy(k => k.Reihenfolge).ToLookup(k => k.PersonId, k => k.Wert);
        var sperren = (await db.Gueltig<Sperre>(Heute).Where(s => personen.Contains(s.KindId)).ToListAsync(abbruch)).ToLookup(s => (s.KindId, s.GesperrtePersonId), s => s.Art);
        return bezuege.GroupBy(b => (b.Kind, b.PersonId))
            .Select(g => (g.Key, Bester: g.Min(b => (b.Rang, b.Reihenfolge)), Bezug: string.Join(", ", g.OrderBy(b => b.Rang).Select(b => b.Bezug).Distinct())))
            .OrderBy(x => sperren[x.Key].Any()).ThenBy(x => x.Bester)
            .ToLookup(x => x.Key.Kind, x => new Notfallkontakt(namen.GetValueOrDefault(x.Key.PersonId, "?"), x.Bezug,
                Notfallkontakt.NummerGesperrt(sperren[x.Key]) ? [] : nummern[x.Key.PersonId].ToList(), sperren[x.Key].ToList()));
    }

    private async Task<IReadOnlyList<Hinweise>> HinweiseAsync(IReadOnlyCollection<Guid> personen, bool beauftragt, CancellationToken abbruch)
    {
        var geltend = await GeltendeAsync(personen, abbruch);
        var mitPlan = await db.Q<Notfallplan>().Where(p => personen.Contains(p.PersonId)).Select(p => p.PersonId).Distinct().ToListAsync(abbruch);
        var treffer = personen.Select(p => (Person: p, Sichtbar: geltend[p].Where(a => Teilhaberegeln.Sichtbar(a.Sicht, beauftragt, false)).ToList(),
                Notfall: mitPlan.Contains(p) || geltend[p].Any(a => a.Sicht == Teilhabesicht.NurNotfall)))
            .Where(x => x.Sichtbar.Count > 0 || x.Notfall).ToList();

        // Auch „hat Notfallhinweise“ ist eine Angabe und steht im Protokoll.
        await ProtokollierenAsync(treffer.Select(x => x.Person).ToList(), Zugriffsart.Hinweise, abbruch);
        var namen = await NamenAsync(treffer.Select(x => x.Person), abbruch);
        return treffer.Select(x => new Hinweise(x.Person, namen.GetValueOrDefault(x.Person, "?"), x.Sichtbar.OrderBy(a => a.Art).Select(Klartext).ToList(), x.Notfall))
            .OrderBy(h => h.Name, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>Immer vor dem Entschlüsseln aufrufen: Ohne Protokoll gibt es keine Angaben.</summary>
    private async Task ProtokollierenAsync(IReadOnlyCollection<Guid> personen, Zugriffsart art, CancellationToken abbruch)
    {
        if (personen.Count == 0)
        {
            return;
        }

        var vorgang = db.NeuerVorgang("Teilhabeprofil geöffnet", ausfuehrung, zeit);
        foreach (var p in personen)
        {
            var z = new Teilhabezugriff { PersonId = p, Art = art };
            z.Durch(vorgang);
            db.Add(z);
        }

        await db.SaveChangesAsync(abbruch);
    }

    // ---------- intern ----------

    private Profilangabe Klartext(Teilhabeangabe a) => new(a.Art, feldschutz.Entschluesseln(a.Geheimtext, a.Bindung), a.Sicht);

    private Plandatei Datei(Notfallplan p) => new(feldschutz.Entschluesseln(p.Geheimtext, p.Bindung), p.Format, feldschutz.Entschluesseln(p.Geheiminhalt, p.Bindung));

    /// <summary>Notfallpläne ohne Inhalt.</summary>
    private async Task<ILookup<Guid, Planzeile>> PlaeneAsync(IReadOnlyCollection<Guid> personen, CancellationToken abbruch) =>
        (await db.Q<Notfallplan>().Where(p => personen.Contains(p.PersonId)).OrderBy(p => p.Vorgang.Zeitpunkt).ThenBy(p => p.Id)
            .Select(p => new Notfallplan { Id = p.Id, PersonId = p.PersonId, Format = p.Format, Geheimtext = p.Geheimtext }).ToListAsync(abbruch))
        .ToLookup(p => p.PersonId, p => new Planzeile(p.Id, feldschutz.Entschluesseln(p.Geheimtext, p.Bindung), p.Format));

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

    /// <summary>Wessen Profil ich heute als Vertretung sehen darf: eingeladen und ausdrücklich auch für Vertretungen freigegeben.</summary>
    private async Task<HashSet<Guid>> FuerVertretungAsync(Guid ich, CancellationToken abbruch)
    {
        var ergebnis = new HashSet<Guid>();
        foreach (var (einheit, recht) in await Vertretungen.HeuteAsync(db, ich, zeit, abbruch))
        {
            ergebnis.UnionWith((await FreigegebeneAsync([einheit], true, abbruch)).Where(recht.Personen.Contains));
        }

        return ergebnis;
    }

    /// <summary>Darf ich die Angaben dieser Person im Notfall sehen: als Inklusionsbeauftragte oder mit Freigabe für eine meiner Gruppen.</summary>
    private async Task<bool> AngabenSichtbarAsync(Guid ich, Guid personId, CancellationToken abbruch) =>
        await InklusionsbeauftragtAsync(ich, abbruch) || (await FreigegebeneAsync(await GeleiteteAsync(ich, abbruch), false, abbruch)).Contains(personId)
        || (await FuerVertretungAsync(ich, abbruch)).Contains(personId);

    private async Task<List<Guid>> AktiveAsync(IReadOnlyCollection<Guid> einheiten, CancellationToken abbruch) =>
        await db.Gueltig<Mitgliedschaft>(Heute).Where(m => m.Status == Mitgliedsstatus.Aktiv && einheiten.Contains(m.EinheitId)).Select(m => m.PersonId).Distinct().ToListAsync(abbruch);

    private async Task<List<Guid>> FreigegebeneAsync(IReadOnlyCollection<Guid> einheiten, bool nurVertretung, CancellationToken abbruch)
    {
        var aktiv = db.Gueltig<Mitgliedschaft>(Heute).Where(m => m.Status == Mitgliedsstatus.Aktiv);
        return await db.Q<Teilhabefreigabe>()
            .Where(f => f.BeendetDurchId == null && (!nurVertretung || f.AuchVertretung) && einheiten.Contains(f.EinheitId) && aktiv.Any(m => m.PersonId == f.PersonId && m.EinheitId == f.EinheitId))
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
