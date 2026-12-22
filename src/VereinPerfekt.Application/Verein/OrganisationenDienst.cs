using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Verein;
using Webkern.Suche;

namespace VereinPerfekt.Application.Verein;

/// <param name="Verwendung">Wo die Organisation vorkommt, z. B. „Turniermannschaft (3)“.</param>
/// <param name="Doppelt">Mögliche Doppel (ähnlicher Name, gleicher oder unbekannter Ort).</param>
public sealed record Organisationszeile(Guid Id, string Name, string? Ort, IReadOnlyList<string> Verwendung, IReadOnlyList<Organisationswahl> Doppelt);

public sealed record Organisationswahl(Guid Id, string Name);

/// <summary>Was das Zusammenführen täte: was umgehängt wird und was beim doppelten Eintrag bleibt, weil der bleibende schon eines hat.</summary>
public sealed record Zusammenfuehrungsvorschau(string Doppelt, string Bleibt, IReadOnlyList<string> Umhaengen, IReadOnlyList<string> Bleibend);

/// <summary>
/// Fremde Vereine, Verbände und Firmen an einer Stelle (FA-232): ansehen, wo sie vorkommen, umbenennen und Doppel zusammenführen. Die Verwendung
/// ergibt sich aus dem Modell (alle Fremdschlüssel auf <see cref="Organisation"/>), neue Tabellen zählen also von selbst mit.
/// </summary>
public sealed class OrganisationenDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, MitgliederDienst mitglieder)
{
    /// <summary>Füllwörter, die zwei Namen weder gleich noch verschieden machen.</summary>
    private static readonly HashSet<string> Fuellwoerter = new(StringComparer.Ordinal) { "e", "v", "ev", "und", "der", "die", "das", "des", "von", "am", "im", "zu" };

    /// <summary>Übliche Abkürzungen, damit „SV Auental“ und „Sportverein Auental“ als gleich erkannt werden.</summary>
    private static readonly Dictionary<string, string> Abkuerzungen = new(StringComparer.Ordinal)
    {
        ["sv"] = "sportverein", ["sc"] = "sportclub", ["fc"] = "fussballclub", ["tv"] = "turnverein", ["tsv"] = "turnundsportverein", ["mv"] = "musikverein",
        ["sg"] = "sportgemeinschaft", ["ssv"] = "spielundsportverein", ["tus"] = "turnundsport", ["vfl"] = "vereinfuerleibesuebungen", ["vfb"] = "vereinfuerbewegungsspiele",
    };

    public Task<Freigabe> DarfPflegenAsync(CancellationToken abbruch = default) => mitglieder.DarfVerwaltenAsync(abbruch);

    public async Task<IReadOnlyList<Organisationszeile>> ListeAsync(CancellationToken abbruch = default)
    {
        (await DarfPflegenAsync(abbruch)).Sicherstellen();
        var alle = await db.Q<Organisation>().AsNoTracking().Where(o => o.BeendetDurchId == null).OrderBy(o => o.Name).Select(o => new { o.Id, o.Name, o.Ort }).ToListAsync(abbruch);
        var verwendung = new Dictionary<Guid, List<string>>();
        foreach (var v in Umhaengen.Verweise(db, typeof(Organisation)))
        {
            var aktuell = v.Art == Zeitlichkeitsart.Bitemporal ? " AND \"ErsetztDurchId\" IS NULL" : "";
            foreach (var t in await db.Database.SqlQuery<Treffer>(System.Runtime.CompilerServices.FormattableStringFactory.Create(
                         $"SELECT \"{v.Spalte}\" AS \"OrganisationId\", count(*)::int AS \"Anzahl\" FROM \"{v.Tabelle}\" WHERE \"{v.Spalte}\" IS NOT NULL{aktuell} GROUP BY \"{v.Spalte}\"")).ToListAsync(abbruch))
            {
                (verwendung.TryGetValue(t.OrganisationId, out var l) ? l : verwendung[t.OrganisationId] = []).Add($"{Umhaengen.Lesbar(v.Typ.Name)} ({t.Anzahl})");
            }
        }

        var woerter = alle.ToDictionary(o => o.Id, o => Kennwoerter(o.Name));
        return [.. alle.Select(o => new Organisationszeile(o.Id, o.Name, o.Ort, verwendung.GetValueOrDefault(o.Id) ?? [],
            [.. alle.Where(x => x.Id != o.Id && (x.Ort is null || o.Ort is null || Suchtext.Normalisieren(x.Ort) == Suchtext.Normalisieren(o.Ort))
                                && Aehnlich(woerter[o.Id], woerter[x.Id])).Select(x => new Organisationswahl(x.Id, x.Name))]))];
    }

    /// <summary>Neuer Name oder Ort, z. B. nach einer Fusion oder wenn der Name falsch erfasst war. Gilt überall, auch rückwirkend: eine Organisation hat nur einen Namen.</summary>
    public async Task<NaechsteSchritte> UmbenennenAsync(Guid id, string name, string? ort, CancellationToken abbruch = default)
    {
        (await DarfPflegenAsync(abbruch)).Sicherstellen();
        var o = await db.Q<Organisation>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw Unbekannt();
        name = name?.Trim() ?? string.Empty;
        ort = string.IsNullOrWhiteSpace(ort) ? null : ort.Trim();
        if (name.Length is < 2 or > 200 || ort?.Length > 100)
        {
            throw new FachlicherFehler("NAME_UNGUELTIG", "Bitte einen Namen mit 2 bis 200 Zeichen angeben, den Ort mit höchstens 100.");
        }

        if (o.Name == name && o.Ort == ort)
        {
            return NaechsteSchritte.Mit("Es hat sich nichts geändert.");
        }

        var gleich = Suchtext.Normalisieren(name);
        if ((await db.Q<Organisation>().Where(x => x.Id != id && x.BeendetDurchId == null).Select(x => x.Name).ToListAsync(abbruch)).Any(n => Suchtext.Normalisieren(n) == gleich))
        {
            throw new FachlicherFehler("SCHON_VORHANDEN", $"„{name}“ gibt es schon. Ist es derselbe Verein, bitte zusammenführen.");
        }

        var bisher = o.Ort is null ? o.Name : $"{o.Name} ({o.Ort})";
        (o.Name, o.Ort) = (name, ort);
        o.GeaendertVon(db.NeuerVorgang("Organisation umbenannt", ausfuehrung, zeit, $"vorher: {bisher}"));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Heißt jetzt „{name}“{(ort is null ? "" : $" ({ort})")}, überall, wo sie vorkommt.");
    }

    /// <summary>Probelauf des Zusammenführens, ohne etwas zu speichern.</summary>
    public async Task<Zusammenfuehrungsvorschau> VorschauAsync(Guid doppeltId, Guid bleibtId, CancellationToken abbruch = default)
    {
        var (doppelt, bleibt) = await PaarAsync(doppeltId, bleibtId, abbruch);
        var umhaengen = (await Umhaengen.ZaehlenAsync(db, typeof(Organisation), doppeltId, abbruch)).Select(x => $"{Umhaengen.Lesbar(x.Verweis.Typ.Name)} ({x.Anzahl})").ToList();
        // In einer laufenden Transaktion (Tests) über einen Sicherungspunkt, sonst in einer eigenen, die verworfen wird
        var aussen = db.Database.CurrentTransaction;
        await using var eigene = aussen is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        if (aussen is not null)
        {
            await aussen.CreateSavepointAsync("probe", abbruch);
        }

        var geblieben = await Umhaengen.AusfuehrenAsync(db, typeof(Organisation), doppeltId, bleibtId, db.NeuerVorgang("Probe", ausfuehrung, zeit), abbruch);
        await (aussen is null ? eigene!.RollbackAsync(abbruch) : aussen.RollbackToSavepointAsync("probe", abbruch));
        db.ChangeTracker.Clear();
        return new(doppelt.Name, bleibt.Name, umhaengen, geblieben);
    }

    /// <summary>
    /// Führt <paramref name="doppeltId"/> in <paramref name="bleibtId"/> zusammen: Alles, was auf den doppelten Eintrag zeigt, zeigt danach auf den
    /// bleibenden, auch Turniermeldungen und Spenden. Der doppelte endet; unter seinem Namen findet eine neue Meldung den bleibenden. Ein Vorgang,
    /// über das Änderungsprotokoll zurücknehmbar (<see cref="Organisationsruecknahme"/>).
    /// </summary>
    public async Task<NaechsteSchritte> ZusammenfuehrenAsync(Guid doppeltId, Guid bleibtId, CancellationToken abbruch = default)
    {
        var (doppelt, bleibt) = await PaarAsync(doppeltId, bleibtId, abbruch);
        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        var vorgang = db.NeuerVorgang(Organisationsruecknahme.Art_, ausfuehrung, zeit, $"„{doppelt.Name}“ in „{bleibt.Name}“");
        var geblieben = await Umhaengen.AusfuehrenAsync(db, typeof(Organisation), doppeltId, bleibtId, vorgang, abbruch);
        var d = await db.Q<Organisation>().SingleAsync(o => o.Id == doppeltId, abbruch);
        d.ZusammengefuehrtInId = bleibtId;
        d.BeendetVon(vorgang);
        try
        {
            await db.SaveChangesAsync(abbruch);
        }
        catch (DbUpdateException f) when (f.InnerException?.GetType().GetProperty("SqlState")?.GetValue(f.InnerException) is "23P01" or "23505")
        {
            db.ChangeTracker.Clear();
            throw new FachlicherFehler("KONFLIKT", $"„{doppelt.Name}“ und „{bleibt.Name}“ haben für denselben Zeitraum dieselbe Angabe (z. B. Verbandszugehörigkeit). Bitte eine davon zuerst beenden.");
        }

        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        return NaechsteSchritte.Mit($"„{doppelt.Name}“ ist in „{bleibt.Name}“ aufgegangen."
            + (geblieben.Count > 0 ? $" Beim alten Eintrag bleibt, weil „{bleibt.Name}“ schon eines hat: {string.Join(", ", geblieben)}." : "")
            + " Zurücknehmen geht im Änderungsprotokoll.", new Folgeschritt("Änderungsprotokoll", "verwaltung/protokoll"));
    }

    private async Task<(Organisation Doppelt, Organisation Bleibt)> PaarAsync(Guid doppeltId, Guid bleibtId, CancellationToken abbruch)
    {
        (await DarfPflegenAsync(abbruch)).Sicherstellen();
        if (doppeltId == bleibtId)
        {
            throw new FachlicherFehler("DIESELBE", "Bitte zwei verschiedene Einträge wählen.");
        }

        var paar = await db.Q<Organisation>().AsNoTracking().Where(o => (o.Id == doppeltId || o.Id == bleibtId) && o.BeendetDurchId == null).ToListAsync(abbruch);
        return (paar.SingleOrDefault(o => o.Id == doppeltId) ?? throw Unbekannt(), paar.SingleOrDefault(o => o.Id == bleibtId) ?? throw Unbekannt());
    }

    private static FachlicherFehler Unbekannt() => new("UNBEKANNT", "Diese Organisation gibt es nicht (mehr).");

    internal static List<string> Kennwoerter(string name) =>
        [.. Unscharf.Woerter(name).Where(w => !Fuellwoerter.Contains(w) && !w.All(char.IsDigit)).Select(w => Abkuerzungen.GetValueOrDefault(w, w)).Distinct()];

    /// <summary>Alle Wörter des kürzeren Namens stehen (auch mit Tippfehler) im längeren: „SV Auental“ ≈ „Sportverein Auental 1909 e. V.“, aber nicht „SC Auental“.</summary>
    internal static bool Aehnlich(List<string> a, List<string> b)
    {
        var (kurz, lang) = a.Count <= b.Count ? (a, b) : (b, a);
        return kurz.Count > 0 && kurz.All(x => lang.Any(y => x == y || Unscharf.Wortbewertung(x, y, Schaerfe.Streng) > 0 || Unscharf.Wortbewertung(y, x, Schaerfe.Streng) > 0));
    }

    private sealed record Treffer(Guid OrganisationId, int Anzahl);
}

/// <summary>Nimmt „Organisationen zusammengeführt“ zurück (FA-232): Verweise zurück auf den doppelten Eintrag, der wieder gilt.</summary>
public sealed class Organisationsruecknahme(Datenbank db) : IFachlicheRuecknahme
{
    public const string Art_ = "Organisationen zusammengeführt";

    public string Art => Art_;

    public async Task ZuruecknehmenAsync(Vorgang vorgang, Vorgang ruecknahme, CancellationToken abbruch)
    {
        ArgumentNullException.ThrowIfNull(vorgang);
        ArgumentNullException.ThrowIfNull(ruecknahme);
        var doppelt = await db.Q<Organisation>().SingleAsync(o => o.BeendetDurchId == vorgang.Id, abbruch);
        var bleibtId = doppelt.ZusammengefuehrtInId!.Value;
        if (await db.Q<Organisation>().AnyAsync(o => o.Id == bleibtId && o.BeendetDurchId != null, abbruch))
        {
            throw new FachlicherFehler("SPAETER_GEAENDERT", "Der bleibende Eintrag wurde inzwischen selbst zusammengeführt. Bitte zuerst das spätere Zusammenführen zurücknehmen.");
        }

        await Umhaengen.ZuruecknehmenAsync(db, typeof(Organisation), doppelt.Id, bleibtId, vorgang.Id, ruecknahme, abbruch);
        (doppelt.BeendetDurch, doppelt.BeendetDurchId, doppelt.ZusammengefuehrtInId) = (null, null, null);
        doppelt.GeaendertVon(ruecknahme);
    }
}
