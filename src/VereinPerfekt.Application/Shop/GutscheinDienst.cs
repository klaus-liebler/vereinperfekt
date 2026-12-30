using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Shop;

namespace VereinPerfekt.Application.Shop;

/// <param name="Verkauft">Falsch = verschenkt.</param>
/// <param name="Grund">Warum verschenkt oder gesperrt.</param>
public sealed record Gutscheinansicht(Guid Id, string Code, int NennwertCent, long RestCent, DateOnly GueltigBis, DateTimeOffset Ausgegeben, bool Verkauft, bool Gesperrt, string? Grund, bool Abgelaufen)
{
    public bool Offen => RestCent > 0 && !Gesperrt && !Abgelaufen;

    public string Stand => Gesperrt ? "gesperrt" : RestCent <= 0 ? "eingelöst" : Abgelaufen ? "abgelaufen" : RestCent < NennwertCent ? "teilweise eingelöst" : "offen";
}

/// <summary>Gutscheine des Vereins sehen, verschenken, sperren, verlängern (FA-1506, FA-2512). Das darf, wer den Shop führt.</summary>
public sealed class GutscheinDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, ShopDienst shop, ShopkaufDienst kauf)
{
    public const string Seite = "/shop/gutscheine";

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    public async Task<IReadOnlyList<Gutscheinansicht>> ListeAsync(CancellationToken abbruch = default)
    {
        (await shop.DarfAsync(abbruch)).Sicherstellen();
        var alle = await db.Q<Gutschein>().AsNoTracking().Include(g => g.AngelegtDurch).Include(g => g.BeendetDurch).OrderByDescending(g => g.Id).ToListAsync(abbruch);
        var rest = await Gutscheinbestand.RestAsync(db, alle, abbruch);
        return alle.Select(g => new Gutscheinansicht(g.Id, g.Code, g.NennwertCent, rest[g.Id], g.GueltigBis, g.AngelegtDurch.Zeitpunkt, g.ArtikelpostenId is not null, g.Beendet, g.BeendetDurch?.Grund ?? (g.ArtikelpostenId is null ? g.AngelegtDurch.Grund : null),
            g.GueltigBis < Heute)).ToList();
    }

    /// <summary>Gutscheine ohne Verkauf, z. B. als Preis der Tombola. Verkaufte gehen über den Shop, damit das Geld gebucht wird.</summary>
    public async Task<NaechsteSchritte> VerschenkenAsync(int wertCent, int anzahl, string? wofuer, CancellationToken abbruch = default)
    {
        (await shop.DarfAsync(abbruch)).Sicherstellen();
        var grund = VersammlungsDienst.Kurz(wofuer, "Bitte angeben, wofür die Gutscheine sind, z. B. „Tombola Sommerfest“");
        if (wertCent is < 100 or > Shopregeln.HoechstensPreisCent || anzahl is < 1 or > 200)
        {
            throw new FachlicherFehler("WERT", $"Bitte 1 bis 200 Gutscheine zwischen 1 € und {Geld.Text(Shopregeln.HoechstensPreisCent)} angeben.");
        }

        var vorgang = db.NeuerVorgang("Gutscheine verschenkt", ausfuehrung, zeit, grund);
        for (var i = 0; i < anzahl; i++)
        {
            await Gutscheinbestand.NeuAsync(db, vorgang, wertCent, null, Heute, abbruch);
        }

        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"{(anzahl == 1 ? "Ein Gutschein" : $"{anzahl} Gutscheine")} über {Geld.Text(wertCent)} {(anzahl == 1 ? "ist" : "sind")} angelegt.",
            new Folgeschritt("Drucken", $"{Seite}/pdf/{vorgang.Id}", true), new Folgeschritt("Alle Gutscheine", Seite));
    }

    private async Task<Gutschein> LadenAsync(Guid id, CancellationToken abbruch)
    {
        (await shop.DarfAsync(abbruch)).Sicherstellen();
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        return await db.Q<Gutschein>().FirstOrDefaultAsync(g => g.Id == id && g.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("GUTSCHEIN_UNBEKANNT", "Diesen Gutschein gibt es nicht (mehr).");
    }

    /// <summary>Sperrt einen Gutschein, z. B. nach Verlust. Schon Bezahltes bleibt bezahlt.</summary>
    public async Task<NaechsteSchritte> SperrenAsync(Guid id, string? grund, CancellationToken abbruch = default)
    {
        grund = VersammlungsDienst.Kurz(grund, "Bitte den Grund angeben");
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        (await LadenAsync(id, abbruch)).BeendetVon(db.NeuerVorgang("Gutschein gesperrt", ausfuehrung, zeit, grund));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit("Der Gutschein ist gesperrt.", new Folgeschritt("Alle Gutscheine", Seite, true));
    }

    /// <summary>Verlängert, auch einen abgelaufenen (Kulanz).</summary>
    public async Task<NaechsteSchritte> VerlaengernAsync(Guid id, DateOnly bis, CancellationToken abbruch = default)
    {
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        var g = await LadenAsync(id, abbruch);
        if (bis <= g.GueltigBis || bis < Heute || bis > Heute.AddYears(10))
        {
            throw new FachlicherFehler("FRIST", $"Bitte einen späteren Tag als den {g.GueltigBis:dd.MM.yyyy} wählen, höchstens zehn Jahre voraus. Verkürzen geht nicht.");
        }

        g.GueltigBis = bis;
        g.GeaendertVon(db.NeuerVorgang("Gutschein verlängert", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"Der Gutschein gilt jetzt bis zum {bis:dd.MM.yyyy}.", new Folgeschritt("Alle Gutscheine", Seite, true));
    }

    /// <summary>Zum Ausdrucken: ein Gutschein, die einer Bestellung oder alle zusammen verschenkten.</summary>
    /// <param name="bezug">Id des Gutscheins, der Bestellung oder des Vorgangs.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<byte[]> PdfAsync(Guid bezug, CancellationToken abbruch = default)
    {
        (await shop.DarfAsync(abbruch)).Sicherstellen();
        return await kauf.GutscheinPdfAsync(await db.Q<Gutschein>().AsNoTracking().Where(g => g.BeendetDurchId == null
            && (g.Id == bezug || g.AngelegtDurchId == bezug || db.Q<Artikelposten>().Any(p => p.Id == g.ArtikelpostenId && p.BestellungId == bezug))).OrderBy(g => g.Id).ToListAsync(abbruch), abbruch);
    }
}
