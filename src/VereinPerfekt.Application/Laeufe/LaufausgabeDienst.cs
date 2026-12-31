using System.Globalization;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Laeufe;
using VereinPerfekt.Domain.Veranstaltungen;

namespace VereinPerfekt.Application.Laeufe;

/// <param name="Hindernis">Warum die Unterlagen noch nicht herausgehen, z. B. Startgeld offen; sonst leer.</param>
/// <param name="Um">Schon abgeholt: wann.</param>
public sealed record Ausgabezeile(Guid Id, string Nummer, string Name, string Wettbewerb, string? Hindernis, DateTimeOffset? Um);

/// <param name="Text">Bei leerer Liste: warum.</param>
public sealed record Ausgabetreffer(IReadOnlyList<Ausgabezeile> Starts, string? Text);

/// <summary>
/// Startunterlagen am Meldetisch über einen Link ohne Konto (UC-2306): QR-Code der persönlichen Seite scannen, Startnummer oder Nachnamen eintippen. Der Link gilt bis
/// zum Lauftag und zeigt nur, was für die Ausgabe nötig ist: keinen Kontakt, keinen Betrag, keinen Wunsch nach Unterstützung.
/// </summary>
public sealed class LaufausgabeDienst(Datenbank db, TimeProvider zeit)
{
    private const string Vorsatz = "VPLAUF";

    /// <summary>Inhalt des QR-Codes einer Anmeldung. Er weist niemanden aus und ist ohne den Link der Ausgabe nutzlos.</summary>
    public static string Abholcode(Guid bestellung) => Vorsatz + bestellung.ToString("N").ToUpperInvariant();

    private async Task<(Guid Link, Lauf Lauf, Veranstaltung Veranstaltung)?> ZugangAsync(string? code, CancellationToken abbruch)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 64)
        {
            return null;
        }

        var hash = Zugangslink.Hash(code);
        var z = await (from x in db.Q<Zugangslink>()
                       join l in db.Q<Lauf>() on x.LaufId equals l.Id
                       join v in db.Q<Veranstaltung>() on l.VeranstaltungId equals v.Id
                       where x.CodeHash == hash && x.Art == Zugangslinkart.Startunterlagen && x.BeendetDurchId == null && l.BeendetDurchId == null
                       select new { x.Id, Lauf = l, Veranstaltung = v }).AsNoTracking().FirstOrDefaultAsync(abbruch);
        return z is null || z.Veranstaltung.Tag(z.Lauf) < Vereinszeit.Heute(zeit) ? null : (z.Id, z.Lauf, z.Veranstaltung);
    }

    private static FachlicherFehler Ungueltig() => new("LINK_UNGUELTIG", "Dieser Link gilt nicht (mehr). Bitte die Veranstaltungsleitung nach dem neuen fragen.");

    public async Task<string?> NameAsync(string code, CancellationToken abbruch = default) => (await ZugangAsync(code, abbruch))?.Lauf.Bezeichnung;

    /// <summary>Alle Starts zur gescannten Anmeldung, zur Startnummer oder zum Nachnamen.</summary>
    public async Task<Ausgabetreffer> SuchenAsync(string code, string? eingabe, CancellationToken abbruch = default)
    {
        var (_, l, _) = await ZugangAsync(code, abbruch) ?? throw Ungueltig();
        var text = (eingabe ?? "").Trim();
        var starts = Startplaetze.DesLaufs(db, l.Id).Where(s => s.BeendetDurchId == null);
        IQueryable<Laufstart> treffer;
        if (text.StartsWith(Vorsatz, StringComparison.OrdinalIgnoreCase))
        {
            if (!Guid.TryParseExact(text[Vorsatz.Length..], "N", out var bestellung) || !await starts.AnyAsync(s => s.BestellungId == bestellung, abbruch))
            {
                return new([], "Dieser Code gehört zu keiner Anmeldung für diesen Lauf.");
            }

            treffer = starts.Where(s => s.BestellungId == bestellung);
        }
        else if (int.TryParse(text.TrimEnd('B', 'b', ' '), NumberStyles.None, CultureInfo.InvariantCulture, out var nummer))
        {
            treffer = starts.Where(s => s.Startnummer == nummer || starts.Any(h => h.Id == s.BegleiteterStartId && h.Startnummer == nummer));
        }
        else if (text.Length >= 2)
        {
            // Nur der ganze Nachname: Der Link soll kein Verzeichnis aller Teilnehmenden sein.
            var klein = text.ToLowerInvariant();
#pragma warning disable CA1304, CA1311, CA1862 // wird zu SQL
            treffer = starts.Where(s => s.Nachname != null && s.Nachname.ToLower() == klein);
#pragma warning restore CA1304, CA1311, CA1862
        }
        else
        {
            return new([], "Bitte Startnummer oder Nachnamen eingeben.");
        }

        var zeilen = await ZeilenAsync(treffer, abbruch);
        return new(zeilen, zeilen.Count == 0 ? "Niemand gefunden. Bitte am Meldetisch der Leitung nachfragen." : null);
    }

    private async Task<List<Ausgabezeile>> ZeilenAsync(IQueryable<Laufstart> auswahl, CancellationToken abbruch)
    {
        var zeilen = await (from s in auswahl
                            join w in db.Q<Laufwettbewerb>() on s.LaufwettbewerbId equals w.Id
                            orderby s.Nachname, s.Vorname, s.Id
                            select new { Start = s, w.Name, Um = s.AusgegebenDurch == null ? (DateTimeOffset?)null : s.AusgegebenDurch.Zeitpunkt, Haupt = db.Q<Laufstart>().FirstOrDefault(h => h.Id == s.BegleiteterStartId) })
            .AsNoTracking().Take(LaufmeldeDienst.GruppeHoechstens).ToListAsync(abbruch);
        var staende = await Startplaetze.StaendeAsync(db, zeilen.Select(z => (z.Haupt ?? z.Start).Id).Distinct().ToList(), abbruch);
        return zeilen.Select(z =>
        {
            var haupt = z.Haupt ?? z.Start;
            var hindernis = haupt.Warteliste ? "auf der Warteliste" : haupt.Startnummer is null ? staende[haupt.Id] == Startgeldstand.Offen ? "Startgeld offen, bitte zur Leitung" : "noch ohne Startnummer, bitte zur Leitung" : null;
            return new Ausgabezeile(z.Start.Id, haupt.Startnummer is { } n ? z.Haupt is null ? $"{n}" : $"{n} B" : "", $"{z.Start.Vorname} {z.Start.Nachname}", z.Name, hindernis, z.Um);
        }).ToList();
    }

    /// <summary>Gibt die Unterlagen aus oder nimmt eine irrtümliche Ausgabe zurück. Zwei Geräte zugleich: Die zweite Ausgabe wird abgelehnt.</summary>
    public async Task AusgebenAsync(string code, IReadOnlyCollection<Guid> starts, bool ausgegeben, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(starts);
        var (link, l, _) = await ZugangAsync(code, abbruch) ?? throw Ungueltig();
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Startplaetze.Sperre(l.Id), abbruch);
        var gewaehlt = await Startplaetze.DesLaufs(db, l.Id).Where(s => starts.Contains(s.Id) && s.BeendetDurchId == null).ToListAsync(abbruch);
        if (gewaehlt.Count == 0 || gewaehlt.Count != starts.Distinct().Count())
        {
            throw new FachlicherFehler("START_UNBEKANNT", "Diesen Startplatz gibt es nicht (mehr).");
        }

        if (ausgegeben && gewaehlt.Any(s => s.AusgegebenDurchId is not null))
        {
            throw new FachlicherFehler("SCHON_ABGEHOLT", "Diese Unterlagen sind schon abgeholt.");
        }

        if (ausgegeben && (await ZeilenAsync(Startplaetze.DesLaufs(db, l.Id).Where(s => starts.Contains(s.Id)), abbruch)).Find(z => z.Hindernis is not null) is { } offen)
        {
            throw new FachlicherFehler("NICHT_BEREIT", $"{offen.Name}: {offen.Hindernis}.");
        }

        var vorgang = Vorgang.Neu(ausgegeben ? "Startunterlagen ausgegeben" : "Ausgabe zurückgenommen", zeit.GetUtcNow(), Kanal.Zugangslink, zugangslink: link);
        db.Add(vorgang);
        gewaehlt.ForEach(s => Startplaetze.Ausgeben(s, ausgegeben, vorgang));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
    }
}
