using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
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

public sealed record RaumsperreAnsicht(Guid Id, string Bezeichnung, DateOnly Von, DateOnly Bis, Guid RaumId, string Raum);

/// <summary>Zeile des Belegungsplans. Nur Gruppe, Zeit und Raum, keine Personen und keine Gründe.</summary>
public sealed record Belegung(Terminvorkommen Termin, string Gruppe, string? Raum, bool Doppelt);

/// <summary>Räume und Plätze, Raumsperren und Belegungsplan (UC-706, FA-701, FA-702).</summary>
public sealed class RaumDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit)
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

    /// <summary>Laufende und kommende Raumsperren.</summary>
    public async Task<IReadOnlyList<RaumsperreAnsicht>> SperrenAsync(CancellationToken abbruch = default)
    {
        Angemeldet();
        var raeume = (await RaeumeAsync(db, Heute, abbruch)).ToDictionary(r => r.Id, r => r.Pfad);
        return (await db.Q<Raumsperre>().AsNoTracking().Where(s => s.BeendetDurchId == null && s.Bis >= Heute).OrderBy(s => s.Von).ToListAsync(abbruch))
            .Select(s => new RaumsperreAnsicht(s.Id, s.Bezeichnung, s.Von, s.Bis, s.RaumId, raeume.GetValueOrDefault(s.RaumId, "?"))).ToList();
    }

    /// <summary>Sperrt einen Raum samt seinen Teilen; das Ganze, zu dem er gehört, ist dann auch nicht frei.</summary>
    public async Task<NaechsteSchritte> SperrenAsync(Guid raumId, string? anlass, DateOnly von, DateOnly bis, CancellationToken abbruch = default)
    {
        Angemeldet();
        (await DarfPflegenAsync(abbruch)).Sicherstellen();
        var text = Terminplanlader.AnlassPruefen(anlass, von, bis, Heute);
        if (!await db.Gueltig<Raumangaben>(Heute).AnyAsync(x => x.RaumId == raumId, abbruch))
        {
            throw new FachlicherFehler("UNBEKANNT", "Diesen Raum gibt es nicht.");
        }

        var s = new Raumsperre { RaumId = raumId, Bezeichnung = text, Von = von, Bis = bis };
        s.AngelegtVon(db.NeuerVorgang("Raum gesperrt", ausfuehrung, zeit));
        return await Terminplanlader.EintragenAsync(db, s, Heute, abbruch);
    }

    public async Task<NaechsteSchritte> AufhebenAsync(Guid sperreId, CancellationToken abbruch = default)
    {
        Angemeldet();
        (await DarfPflegenAsync(abbruch)).Sicherstellen();
        var s = await db.Q<Raumsperre>().FirstOrDefaultAsync(x => x.Id == sperreId && x.BeendetDurchId == null, abbruch)
                ?? throw new FachlicherFehler("UNBEKANNT", "Diese Sperre gibt es nicht mehr.");
        return await Terminplanlader.AufhebenAsync(db, s, db.NeuerVorgang("Raumsperre aufgehoben", ausfuehrung, zeit), abbruch);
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
