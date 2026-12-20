using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Termine;

/// <summary>Ein Raum mit seiner Einordnung; Anschrift und Barrierefreiheit gelten, wo die Teilfläche nichts Eigenes sagt, vom Ganzen.</summary>
/// <param name="Id">Raum.</param>
/// <param name="Name">Eigener Name.</param>
/// <param name="Pfad">Name mit dem übergeordneten Raum, z. B. „Sporthalle Lindenweg, Drittel A“.</param>
/// <param name="Ebene">0 = selbstständig, 1 = Teil davon usw.</param>
/// <param name="Eigene">Die gespeicherten Angaben dieses Raums.</param>
/// <param name="Adresse">Wirksame Anschrift.</param>
/// <param name="Stufenlos">Wirksam; leer = nicht bekannt.</param>
/// <param name="RollstuhlWc">Wirksam; leer = nicht bekannt.</param>
/// <param name="Hinweise">Hinweise des Raums und der übergeordneten.</param>
public sealed record RaumAnsicht(Guid Id, string Name, string Pfad, int Ebene, Raumangaben Eigene, string? Adresse, bool? Stufenlos, bool? RollstuhlWc,
    IReadOnlyList<string> Hinweise)
{
    /// <summary>Kurztext zur Barrierefreiheit; auch „nicht bekannt“ ist eine Auskunft (Modul 6).</summary>
    public string Barrierefreiheit =>
        (Stufenlos switch { true => "stufenlos", false => "nicht stufenlos", _ => "stufenlos: nicht bekannt" }) + ", "
        + (RollstuhlWc switch { true => "Rollstuhl-WC", false => "kein Rollstuhl-WC", _ => "Rollstuhl-WC: nicht bekannt" });
}

public sealed record RaumEntwurf(string? Name, Raumart Art, Guid? UebergeordneterRaumId, string? Adresse, bool? Stufenlos, bool? RollstuhlWc, string? Hinweis);

public sealed record SperrzeitAnsicht(Guid Id, string Bezeichnung, DateOnly Von, DateOnly Bis, string Wofuer, bool DarfAufheben);

/// <summary>Zeile des Belegungsplans. Nur Gruppe, Zeit und Raum, keine Personen und keine Gründe.</summary>
public sealed record Belegung(Terminvorkommen Termin, string Gruppe, string? Raum, bool Doppelt);

/// <summary>Räume und Plätze, Ferien und Raumsperren, Belegungsplan (UC-706, FA-701, FA-702).</summary>
public sealed class RaumDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, TurnierDienst turniere)
{
    private static readonly Rolle[] Pflegend = [Rolle.Vorstand, Rolle.Geschaeftsfuehrung, Rolle.Systemverwaltung, Rolle.Abteilungsleitung];

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    private Guid Angemeldet() => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    public async Task<Freigabe> DarfPflegenAsync(CancellationToken abbruch = default) =>
        ausfuehrung.PersonId is not { } ich ? Freigabe.Nein("NICHT_ANGEMELDET", "Bitte zuerst anmelden.")
        : await db.Gueltig<Funktion>(Heute).AnyAsync(f => f.PersonId == ich && Pflegend.Contains(f.Rolle), abbruch) ? Freigabe.Ja
        : Freigabe.Nein("KEINE_RAUMPFLEGE", "Räume und Plätze pflegen Abteilungsleitung, Vorstand und Geschäftsführung.", "Abteilungsleitung, Vorstand, Geschäftsführung");

    public async Task<IReadOnlyList<RaumAnsicht>> ListeAsync(CancellationToken abbruch = default)
    {
        Angemeldet();
        return await RaeumeAsync(db, Heute, abbruch);
    }

    /// <summary>Alle Räume in Baumreihenfolge: das Ganze vor seinen Teilen.</summary>
    internal static async Task<IReadOnlyList<RaumAnsicht>> RaeumeAsync(Datenbank db, DateOnly tag, CancellationToken abbruch)
    {
        var angaben = await db.Gueltig<Raumangaben>(tag).AsNoTracking().ToListAsync(abbruch);
        var vorhanden = angaben.Select(a => a.RaumId).ToHashSet();
        var teile = angaben.ToLookup(a => a.UebergeordneterRaumId is { } u && vorhanden.Contains(u) ? u : Guid.Empty);
        var ergebnis = new List<RaumAnsicht>();
        void Anfuegen(Guid oben, RaumAnsicht? ganzes)
        {
            foreach (var a in teile[oben].OrderBy(a => a.Name, StringComparer.CurrentCulture))
            {
                var r = new RaumAnsicht(a.RaumId, a.Name, ganzes is null ? a.Name : $"{ganzes.Pfad}, {a.Name}", ganzes is null ? 0 : ganzes.Ebene + 1, a,
                    a.Adresse ?? ganzes?.Adresse, a.Stufenlos ?? ganzes?.Stufenlos, a.RollstuhlWc ?? ganzes?.RollstuhlWc,
                    [.. ganzes?.Hinweise ?? [], .. a.Hinweis is { } h ? new[] { h } : []]);
                ergebnis.Add(r);
                Anfuegen(a.RaumId, r);
            }
        }

        Anfuegen(Guid.Empty, null);
        return ergebnis;
    }

    /// <summary>Raum anlegen oder ab heute ändern.</summary>
    public async Task<Ergebnis<Guid>> SpeichernAsync(Guid? raumId, RaumEntwurf entwurf, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(entwurf);
        (await DarfPflegenAsync(abbruch)).Sicherstellen();
        var (name, adresse, hinweis) = (Text(entwurf.Name), Text(entwurf.Adresse), Text(entwurf.Hinweis));
        if (name is null || name.Length > 100 || adresse?.Length > 400 || hinweis?.Length > 400 || !Enum.IsDefined(entwurf.Art))
        {
            throw new FachlicherFehler("RAUM_UNVOLLSTAENDIG", "Bitte einen Namen (höchstens 100 Zeichen) angeben; Anschrift und Hinweis höchstens 400 Zeichen.");
        }

        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.SperrenAsync(Terminplanlader.Sperre, abbruch);
        var eltern = await db.Gueltig<Raumangaben>(Heute).AsNoTracking().ToDictionaryAsync(r => r.RaumId, r => r.UebergeordneterRaumId, abbruch);
        if (raumId is { } bekannt && !eltern.ContainsKey(bekannt) || entwurf.UebergeordneterRaumId is { } oben && !eltern.ContainsKey(oben))
        {
            throw new FachlicherFehler("RAUM_UNBEKANNT", "Diesen Raum gibt es nicht.");
        }

        if (raumId is { } selbst && entwurf.UebergeordneterRaumId is { } ziel && Terminplan.Gehoert(ziel, selbst, eltern))
        {
            throw new FachlicherFehler("RAUM_KREIS", "Ein Raum kann nicht Teil von sich selbst oder von einem seiner Teile sein.");
        }

        var vorgang = db.NeuerVorgang(raumId is null ? "Raum angelegt" : "Raum geändert", ausfuehrung, zeit);
        var neu = new Raumangaben
        {
            Name = name, Art = entwurf.Art, UebergeordneterRaumId = entwurf.UebergeordneterRaumId, Adresse = adresse, Stufenlos = entwurf.Stufenlos,
            RollstuhlWc = entwurf.RollstuhlWc, Hinweis = hinweis,
        };
        if (raumId is { } id)
        {
            neu.RaumId = id;
            var versionen = await db.Q<Raumangaben>().Where(r => r.RaumId == id && r.ErsetztDurchId == null).ToListAsync(abbruch);
            db.Anwenden(Zeitachse.Setzen(versionen, neu, Heute, null, vorgang, Erfassungsart.AenderungAbDatum));
        }
        else
        {
            var raum = new Raum();
            neu.RaumId = raum.Id;
            db.Add(raum);
            db.Add(Zeitachse.Erfassen(neu, Heute, null, vorgang));
        }

        await db.SaveChangesAsync(abbruch);
        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        return new(neu.RaumId, NaechsteSchritte.Mit($"{name} ist gespeichert.", new Folgeschritt("Belegungsplan ansehen", "training/belegung", true)));
    }

    /// <summary>Laufende und kommende Ferien und Raumsperren.</summary>
    public async Task<IReadOnlyList<SperrzeitAnsicht>> SperrzeitenAsync(CancellationToken abbruch = default)
    {
        Angemeldet();
        var einheiten = await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);
        var raeume = (await RaeumeAsync(db, Heute, abbruch)).ToDictionary(r => r.Id, r => r.Pfad);
        var ergebnis = new List<SperrzeitAnsicht>();
        foreach (var s in await db.Q<Sperrzeit>().AsNoTracking().Where(s => s.BeendetDurchId == null && s.Bis >= Heute).OrderBy(s => s.Von).ToListAsync(abbruch))
        {
            ergebnis.Add(new(s.Id, s.Bezeichnung, s.Von, s.Bis,
                s.RaumId is { } r ? raeume.GetValueOrDefault(r, "?") : einheiten.GetValueOrDefault(s.EinheitId.GetValueOrDefault(), "?"),
                (await DarfSperrenAsync(s.EinheitId, s.RaumId, abbruch)).Erlaubt));
        }

        return ergebnis;
    }

    /// <summary>Ferien trägt ein, wer die Einheit leitet (für den ganzen Verein die Verwaltung); Räume sperrt, wer sie pflegt.</summary>
    private Task<Freigabe> DarfSperrenAsync(Guid? einheit, Guid? raum, CancellationToken abbruch) =>
        raum is null && einheit is { } e ? Terminplanlader.DarfLeitenAsync(turniere, e, abbruch) : DarfPflegenAsync(abbruch);

    /// <summary>Ferien einer Einheit oder Sperre eines Raums; genau eins von beiden angeben.</summary>
    public async Task<NaechsteSchritte> SperrenAsync(Guid? einheitId, Guid? raumId, string? bezeichnung, DateOnly von, DateOnly bis, CancellationToken abbruch = default)
    {
        Angemeldet();
        var text = Text(bezeichnung);
        if (einheitId is null == raumId is null || text is null || text.Length > 100 || bis < von || bis < Heute || bis > von.AddDays(730))
        {
            throw new FachlicherFehler("SPERRZEIT_UNGUELTIG", "Bitte Anlass, Zeitraum (nicht vorbei, höchstens zwei Jahre) und entweder eine Gruppe oder einen Raum angeben.");
        }

        if (einheitId is { } e && !await db.Gueltig<Einheitsangaben>(Heute).AnyAsync(x => x.EinheitId == e, abbruch)
            || raumId is { } r && !await db.Gueltig<Raumangaben>(Heute).AnyAsync(x => x.RaumId == r, abbruch))
        {
            throw new FachlicherFehler("UNBEKANNT", "Diese Gruppe oder diesen Raum gibt es nicht.");
        }

        (await DarfSperrenAsync(einheitId, raumId, abbruch)).Sicherstellen();
        var s = new Sperrzeit { EinheitId = einheitId, RaumId = raumId, Bezeichnung = text, Von = von, Bis = bis };
        s.AngelegtVon(db.NeuerVorgang(raumId is null ? "Ferien eingetragen" : "Raum gesperrt", ausfuehrung, zeit));
        db.Add(s);
        await db.SaveChangesAsync(abbruch);
        var plan = await Terminplanlader.LadenAsync(db, Heute, von, abbruch);
        var betroffen = plan.Vorkommen(von > Heute ? von : Heute, bis).Where(v => v.Ausfall == text).ToList();
        var gruppen = await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(x => x.EinheitId, x => x.Name, abbruch);
        return NaechsteSchritte.Mit(betroffen.Count == 0 ? $"{text} ist eingetragen; kein Termin ist betroffen."
                : $"{text} ist eingetragen. Es fallen aus: {string.Join(", ", betroffen.GroupBy(v => v.EinheitId).Select(g => $"{gruppen.GetValueOrDefault(g.Key, "?")} ({g.Count()}×)"))}.",
            new Folgeschritt("Gruppen informieren", "nachrichten", true), new Folgeschritt("Belegungsplan ansehen", "training/belegung"));
    }

    public async Task<NaechsteSchritte> AufhebenAsync(Guid sperrzeitId, CancellationToken abbruch = default)
    {
        Angemeldet();
        var s = await db.Q<Sperrzeit>().FirstOrDefaultAsync(x => x.Id == sperrzeitId && x.BeendetDurchId == null, abbruch)
                ?? throw new FachlicherFehler("UNBEKANNT", "Diese Sperrzeit gibt es nicht mehr.");
        (await DarfSperrenAsync(s.EinheitId, s.RaumId, abbruch)).Sicherstellen();
        s.BeendetVon(db.NeuerVorgang("Sperrzeit aufgehoben", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"{s.Bezeichnung} ist aufgehoben; die Termine finden wieder statt.", new Folgeschritt("Gruppen informieren", "nachrichten", true));
    }

    /// <summary>Belegungsplan einer Woche ab dem Tag, wahlweise nur ein Raum samt seiner Teile und des Ganzen. Ausgefallene Termine belegen nichts.</summary>
    public async Task<IReadOnlyList<Belegung>> BelegungAsync(DateOnly ab, Guid? raumId = null, CancellationToken abbruch = default)
    {
        Angemeldet();
        var plan = await Terminplanlader.LadenAsync(db, Heute, ab.AddDays(-1), abbruch);
        var alle = plan.Vorkommen(ab, ab.AddDays(6)).Where(v => v.Ausfall is null).ToList();
        var doppelt = plan.Konflikte(plan.Vorkommen(ab.AddDays(-1), ab.AddDays(7))).SelectMany(k => new[] { k.A.Schluessel, k.B.Schluessel }).ToHashSet();
        var gruppen = await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);
        var raeume = (await RaeumeAsync(db, Heute, abbruch)).ToDictionary(r => r.Id, r => r.Pfad);
        return alle.Where(v => raumId is not { } r || v.RaumId is { } x && plan.Ueberschneidet(x, r))
            .Select(v => new Belegung(v, gruppen.GetValueOrDefault(v.EinheitId, "?"), v.RaumId is { } x ? raeume.GetValueOrDefault(x, "?") : null, doppelt.Contains(v.Schluessel)))
            .ToList();
    }

    private static string? Text(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
