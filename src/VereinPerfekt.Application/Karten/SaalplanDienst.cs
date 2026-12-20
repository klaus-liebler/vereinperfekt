using System.Globalization;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Karten;

namespace VereinPerfekt.Application.Karten;

public sealed record Saalplanzeile(Guid Id, string Name, int Plaetze);

public sealed record Saalplanansicht(Guid Id, string Name, IReadOnlyList<Platzgruppe> Gruppen, IReadOnlyList<Platz> Plaetze);

/// <summary>Rechteckiger Block gleicher Reihen; aus solchen Blöcken entsteht ein Saalplan in wenigen Schritten.</summary>
/// <param name="Gruppe">Bereich; gibt es ihn noch nicht, wird er angelegt.</param>
/// <param name="ErsteReihe">„1“ oder „A“; die weiteren zählen hoch.</param>
/// <param name="GangNach">Nach so vielen Plätzen bleibt eine Spalte frei; leer = kein Gang.</param>
/// <param name="Einrueckung">Leere Spalten links, z. B. für kürzere Reihen.</param>
/// <param name="ErsteNummer">Nummer des linken Platzes.</param>
public sealed record Blockangaben(string Gruppe, string ErsteReihe, int Reihen, int PlaetzeJeReihe, int? GangNach = null, int Einrueckung = 0, int ErsteNummer = 1);

/// <summary>Saalpläne zeichnen und pflegen (UC-1501, FA-1501). Das darf, wer Veranstaltungen anlegen darf.</summary>
public sealed class SaalplanDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, TurnierDienst turniere)
{
    public const int PlaetzeHoechstens = 3000;

    private const int SpaltenHoechstens = 100;

    public Task<Freigabe> DarfAsync(CancellationToken abbruch = default) => turniere.DarfAnlegenAsync(abbruch);

    public async Task<IReadOnlyList<Saalplanzeile>> ListeAsync(CancellationToken abbruch = default)
    {
        (await DarfAsync(abbruch)).Sicherstellen();
        return await db.Q<Saalplan>().Where(s => s.BeendetDurchId == null).OrderBy(s => s.Name)
            .Select(s => new Saalplanzeile(s.Id, s.Name, db.Q<Platz>().Count(p => p.SaalplanId == s.Id && p.BeendetDurchId == null))).ToListAsync(abbruch);
    }

    public async Task<Saalplanansicht> AnsichtAsync(Guid id, CancellationToken abbruch = default)
    {
        (await DarfAsync(abbruch)).Sicherstellen();
        return await LadenAsync(db, (await PlanAsync(id, abbruch)).Id, abbruch);
    }

    internal static async Task<Saalplanansicht> LadenAsync(Datenbank db, Guid id, CancellationToken abbruch) =>
        new(id, await db.Q<Saalplan>().Where(s => s.Id == id).Select(s => s.Name).SingleAsync(abbruch),
            await db.Q<Platzgruppe>().AsNoTracking().Where(g => g.SaalplanId == id).OrderBy(g => g.Reihenfolge).ToListAsync(abbruch),
            await db.Q<Platz>().AsNoTracking().Where(p => p.SaalplanId == id && p.BeendetDurchId == null).OrderBy(p => p.Y).ThenBy(p => p.X).ToListAsync(abbruch));

    private async Task<Saalplan> PlanAsync(Guid id, CancellationToken abbruch) =>
        await db.Q<Saalplan>().FirstOrDefaultAsync(s => s.Id == id && s.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("SAALPLAN_UNBEKANNT", "Diesen Saalplan gibt es nicht (mehr).");

    public async Task<(Guid Id, NaechsteSchritte Schritte)> AnlegenAsync(string name, CancellationToken abbruch = default)
    {
        db.NeuBeginnen();
        (await DarfAsync(abbruch)).Sicherstellen();
        var s = new Saalplan { Name = await NameAsync(name, null, abbruch) };
        s.AngelegtVon(db.NeuerVorgang("Saalplan angelegt", ausfuehrung, zeit));
        db.Add(s);
        await db.SaveChangesAsync(abbruch);
        return (s.Id, NaechsteSchritte.Mit($"„{s.Name}“ ist angelegt. Jetzt kommen die Plätze, Block für Block.", new Folgeschritt("Plätze einzeichnen", $"/veranstaltungen/saalplaene/{s.Id}", true)));
    }

    public async Task<NaechsteSchritte> UmbenennenAsync(Guid id, string name, CancellationToken abbruch = default)
    {
        db.NeuBeginnen();
        (await DarfAsync(abbruch)).Sicherstellen();
        var s = await PlanAsync(id, abbruch);
        s.Name = await NameAsync(name, id, abbruch);
        s.GeaendertVon(db.NeuerVorgang("Saalplan umbenannt", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return Schritte(id, "Gespeichert.");
    }

    private async Task<string> NameAsync(string name, Guid? selbst, CancellationToken abbruch)
    {
        name = VersammlungsDienst.Kurz(name, "Bitte einen Namen angeben, z. B. „Freilichtbühne“");
        return await db.Q<Saalplan>().AnyAsync(s => s.Name == name && s.Id != selbst && s.BeendetDurchId == null, abbruch)
            ? throw new FachlicherFehler("NAME_VERGEBEN", $"Einen Saalplan „{name}“ gibt es schon.") : name;
    }

    /// <summary>Nimmt den Plan aus der Auswahl. Laufende Verkäufe behalten ihn.</summary>
    public async Task<NaechsteSchritte> AusblendenAsync(Guid id, CancellationToken abbruch = default)
    {
        db.NeuBeginnen();
        (await DarfAsync(abbruch)).Sicherstellen();
        var s = await PlanAsync(id, abbruch);
        s.BeendetVon(db.NeuerVorgang("Saalplan ausgeblendet", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"„{s.Name}“ steht nicht mehr zur Auswahl.", new Folgeschritt("Saalpläne", "/veranstaltungen/saalplaene", true));
    }

    /// <summary>Zeichnet einen Block hinter die letzte Reihe; zwischen zwei Bereichen bleibt eine Zeile frei.</summary>
    public async Task<NaechsteSchritte> BlockAsync(Guid id, Blockangaben e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        (await DarfAsync(abbruch)).Sicherstellen();
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync($"Saalplan:{id}", abbruch);
        await PlanAsync(id, abbruch);
        var name = VersammlungsDienst.Kurz(e.Gruppe, "Bitte den Bereich angeben, z. B. „Parkett“");
        if (e.Reihen is < 1 or > 100 || e.PlaetzeJeReihe is < 1 or > SpaltenHoechstens || e.Einrueckung < 0 || e.ErsteNummer is < 1 or > 999 || e.GangNach < 1 || e.GangNach >= e.PlaetzeJeReihe
            || e.Einrueckung + e.PlaetzeJeReihe + (e.GangNach is null ? 0 : 1) > SpaltenHoechstens)
        {
            throw new FachlicherFehler("BLOCK_UNGUELTIG", $"Ein Block hat 1 bis 100 Reihen und höchstens {SpaltenHoechstens} Plätze nebeneinander; der Gang liegt zwischen zwei Plätzen.");
        }

        var reihen = Enumerable.Range(0, e.Reihen).Select(i => Reihenname(e.ErsteReihe, i)).ToList();
        var da = await db.Q<Platz>().Where(p => p.SaalplanId == id && p.BeendetDurchId == null).Select(p => new { p.Reihe, p.Y }).ToListAsync(abbruch);
        if (da.Count + e.Reihen * e.PlaetzeJeReihe > PlaetzeHoechstens)
        {
            throw new FachlicherFehler("ZU_VIELE_PLAETZE", $"Ein Saalplan hat höchstens {PlaetzeHoechstens} Plätze.");
        }

        if (reihen.FirstOrDefault(r => da.Any(p => p.Reihe == r)) is { } doppelt)
        {
            throw new FachlicherFehler("REIHE_DOPPELT", $"Die Reihe {doppelt} gibt es schon. Jede Reihe kommt im Saal nur einmal vor, damit niemand falsch sitzt.");
        }

        var vorgang = db.NeuerVorgang("Plätze eingezeichnet", ausfuehrung, zeit);
        var gruppen = await db.Q<Platzgruppe>().Where(g => g.SaalplanId == id).ToListAsync(abbruch);
        var gruppe = gruppen.FirstOrDefault(g => g.Name == name);
        var y = da.Count == 0 ? 0 : da.Max(p => p.Y) + (gruppe is null ? 2 : 1);
        if (gruppe is null)
        {
            gruppe = new Platzgruppe { SaalplanId = id, Name = name, Reihenfolge = gruppen.Count == 0 ? 0 : gruppen.Max(g => g.Reihenfolge) + 1 };
            gruppe.AngelegtVon(vorgang);
            db.Add(gruppe);
        }

        for (var r = 0; r < e.Reihen; r++)
        {
            for (var s = 0; s < e.PlaetzeJeReihe; s++)
            {
                var p = new Platz { SaalplanId = id, PlatzgruppeId = gruppe.Id, Reihe = reihen[r], Nummer = e.ErsteNummer + s, X = e.Einrueckung + s + (s >= e.GangNach ? 1 : 0), Y = y + r };
                p.AngelegtVon(vorgang);
                db.Add(p);
            }
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return Schritte(id, $"{e.Reihen * e.PlaetzeJeReihe} Plätze in „{name}“ sind eingezeichnet.");
    }

    /// <summary>„1“, „2“, … oder „A“, „B“, … „Z“, „AA“.</summary>
    internal static string Reihenname(string? erste, int weiter)
    {
        erste = erste?.Trim().ToUpperInvariant() ?? "";
        if (int.TryParse(erste, NumberStyles.None, CultureInfo.InvariantCulture, out var zahl) && zahl is > 0 and < 1000)
        {
            return (zahl + weiter).ToString(CultureInfo.InvariantCulture);
        }

        if (erste.Length is 0 or > 2 || !erste.All(char.IsAsciiLetterUpper))
        {
            throw new FachlicherFehler("REIHE_UNGUELTIG", "Die erste Reihe heißt z. B. „1“ oder „A“.");
        }

        var name = "";
        for (var n = erste.Aggregate(0, (summe, c) => summe * 26 + c - 'A' + 1) + weiter; n > 0; n = (n - 1) / 26)
        {
            name = (char)('A' + (n - 1) % 26) + name;
        }

        return name;
    }

    /// <summary>Art der Plätze ändern: Rollstuhlplatz, Begleitplatz, nahe am Ausgang (FA-609).</summary>
    public async Task<NaechsteSchritte> PlaetzeAendernAsync(Guid id, IReadOnlyCollection<Guid> plaetze, Platzart art, bool amAusgang, CancellationToken abbruch = default)
    {
        var (liste, vorgang) = await AuswahlAsync(id, plaetze, "Plätze geändert", abbruch);
        foreach (var p in liste)
        {
            (p.Art, p.AmAusgang) = (art, amAusgang);
            p.GeaendertVon(vorgang);
        }

        await db.SaveChangesAsync(abbruch);
        return Schritte(id, $"{Anzahl(liste.Count)} geändert.");
    }

    /// <summary>Nimmt Plätze aus dem Plan. Wofür es eine gültige Karte gibt, bleibt.</summary>
    public async Task<NaechsteSchritte> PlaetzeEntfernenAsync(Guid id, IReadOnlyCollection<Guid> plaetze, CancellationToken abbruch = default)
    {
        var (liste, vorgang) = await AuswahlAsync(id, plaetze, "Plätze entfernt", abbruch);
        var ids = liste.Select(p => p.Id).ToList();
        if (await db.Q<Karte>().AnyAsync(k => k.PlatzId != null && ids.Contains(k.PlatzId.Value) && k.BeendetDurchId == null && k.EntwertetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("PLATZ_VERKAUFT", "Für einen dieser Plätze gibt es eine gültige Karte oder Reservierung. Bitte erst stornieren.");
        }

        liste.ForEach(p => p.BeendetVon(vorgang));
        await db.SaveChangesAsync(abbruch);
        return Schritte(id, $"{Anzahl(liste.Count)} entfernt.");
    }

    private static string Anzahl(int n) => n == 1 ? "1 Platz ist" : $"{n} Plätze sind";

    private async Task<(List<Platz> Plaetze, Vorgang Vorgang)> AuswahlAsync(Guid id, IReadOnlyCollection<Guid> plaetze, string vorgang, CancellationToken abbruch)
    {
        db.NeuBeginnen();
        (await DarfAsync(abbruch)).Sicherstellen();
        await PlanAsync(id, abbruch);
        var liste = await db.Q<Platz>().Where(p => p.SaalplanId == id && p.BeendetDurchId == null && plaetze.Contains(p.Id)).ToListAsync(abbruch);
        return liste.Count == 0 ? throw new FachlicherFehler("KEIN_PLATZ", "Bitte zuerst Plätze im Plan auswählen.") : (liste, db.NeuerVorgang(vorgang, ausfuehrung, zeit));
    }

    private static NaechsteSchritte Schritte(Guid id, string meldung) => NaechsteSchritte.Mit(meldung, new Folgeschritt("Weiter im Saalplan", $"/veranstaltungen/saalplaene/{id}", true));
}
