using System.ComponentModel;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Karten;

namespace VereinPerfekt.Application.Karten;

public enum Einlassergebnis
{
    [Description("Gültig, bitte eintreten")]
    Eingelassen,
    [Description("Schon eingelassen")]
    SchonDrin,
    [Description("Karte ungültig")]
    Ungueltig,
    [Description("Karte für eine andere Veranstaltung")]
    AndereVeranstaltung,
}

/// <param name="Um">Bei „schon eingelassen“: wann.</param>
public sealed record Einlassantwort(Einlassergebnis Ergebnis, string? Platz, string? Art, DateTimeOffset? Um);

/// <param name="Hash">Prüfsumme des Codes; das Gerät vergleicht damit ohne Netz.</param>
public sealed record Einlasszeile(string Hash, string Platz, string Art, bool Drin);

public sealed record Einlassliste(string Name, DateOnly Datum, TimeOnly Beginn, IReadOnlyList<Einlasszeile> Karten);

/// <summary>
/// Einlass mit dem Handy (UC-1505) über einen Link je Verkauf, ohne Konto. Das Gerät hält die Liste als Prüfsummen vor und sendet Einlässe nach,
/// wenn es wieder Netz hat. Namen kommen hier nicht vor.
/// </summary>
public sealed class EinlassDienst(Datenbank db, TimeProvider zeit)
{
    private async Task<(Guid Link, Guid Verkauf)?> ZugangAsync(string? code, CancellationToken abbruch)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 64)
        {
            return null;
        }

        var hash = Zugangslink.Hash(code);
        var link = await db.Q<Zugangslink>().AsNoTracking().FirstOrDefaultAsync(z => z.CodeHash == hash && z.Art == Zugangslinkart.Einlass && z.BeendetDurchId == null, abbruch);
        return link is null ? null : (link.Id, link.KartenverkaufId!.Value);
    }

    public async Task<Einlassliste?> ListeAsync(string code, CancellationToken abbruch = default)
    {
        if (await ZugangAsync(code, abbruch) is not { } z)
        {
            return null;
        }

        var (k, v) = await Kartenbestand.LadenAsync(db, z.Verkauf, abbruch);
        return new(k.Bezeichnung, v.Tag(k), k.Beginn, (await Kartenbestand.ZeilenAsync(db, db.Q<Karte>().Where(x => x.KartenverkaufId == k.Id && x.BeendetDurchId == null && x.AusgestelltDurchId != null), abbruch))
            .Select(x => new Einlasszeile(Kartenregeln.Hash(x.Code!), x.Platz, x.Art, x.Entwertet)).ToList());
    }

    /// <summary>Entwertet eine Karte. Mit der Kennung vom Gerät darf derselbe Einlass beliebig oft gesendet werden.</summary>
    /// <param name="code">Einlass-Link.</param>
    /// <param name="karte">Gescannter oder getippter Code.</param>
    /// <param name="sendung">Kennung und Alter vom Gerät.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<Einlassantwort> EinlassenAsync(string code, string? karte, Geraetesendung? sendung = null, CancellationToken abbruch = default)
    {
        var z = await ZugangAsync(code, abbruch) ?? throw new FachlicherFehler("LINK_UNGUELTIG", "Dieser Einlass-Link gilt nicht mehr. Bitte die Veranstaltungsleitung nach dem neuen fragen.");
        var roh = Kartenregeln.Normalisieren(karte);
        if (roh.Length != 12)
        {
            return new(Einlassergebnis.Ungueltig, null, null, null);
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Kartenbestand.Sperre(z.Verkauf), abbruch);
        var gesucht = $"{roh[..4]}-{roh[4..8]}-{roh[8..]}";
        var k = await db.Q<Karte>().Include(x => x.EntwertetDurch).FirstOrDefaultAsync(x => x.Code == gesucht, abbruch);
        if (k is null || k.Beendet || k.KartenverkaufId != z.Verkauf)
        {
            return new(k is null || k.Beendet ? Einlassergebnis.Ungueltig : Einlassergebnis.AndereVeranstaltung, null, null, null);
        }

        var zeile = (await Kartenbestand.ZeilenAsync(db, db.Q<Karte>().Where(x => x.Id == k.Id), abbruch)).Single();
        if (k.EntwertetDurch is { } frueher)
        {
            return new(frueher.Id == sendung?.Kennung ? Einlassergebnis.Eingelassen : Einlassergebnis.SchonDrin, zeile.Platz, zeile.Art, frueher.Zeitpunkt);
        }

        var vorgang = Vorgang.Neu("Einlass", zeit.GetUtcNow(), Kanal.Zugangslink, grund: sendung?.Hinweis, zugangslink: z.Link);
        if (sendung is not null && !await db.Q<Vorgang>().AnyAsync(x => x.Id == sendung.Kennung, abbruch))
        {
            vorgang.Id = sendung.Kennung;
        }

        db.Add(vorgang);
        (k.EntwertetDurch, k.EntwertetDurchId) = (vorgang, vorgang.Id);
        k.GeaendertVon(vorgang);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return new(Einlassergebnis.Eingelassen, zeile.Platz, zeile.Art, null);
    }

    /// <summary>
    /// Nimmt einen irrtümlichen Einlass zurück; die Karte gilt wieder. Das Gerät kennt nur die Kennungen seiner eigenen Einlässe. Ist die Kennung unbekannt
    /// (nie angekommen oder schon zurückgenommen), ist nichts zu tun, damit das Nachsenden beliebig oft geht.
    /// </summary>
    public async Task ZuruecknehmenAsync(string code, Geraetesendung einlass, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(einlass);
        var z = await ZugangAsync(code, abbruch) ?? throw new FachlicherFehler("LINK_UNGUELTIG", "Dieser Einlass-Link gilt nicht mehr. Bitte die Veranstaltungsleitung nach dem neuen fragen.");
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Kartenbestand.Sperre(z.Verkauf), abbruch);
        if (await db.Q<Karte>().FirstOrDefaultAsync(x => x.KartenverkaufId == z.Verkauf && x.EntwertetDurchId == einlass.Kennung, abbruch) is not { } k)
        {
            return;
        }

        var vorgang = Vorgang.Neu(Zuruecknahme, zeit.GetUtcNow(), Kanal.Zugangslink, grund: einlass.Hinweis, zugangslink: z.Link);
        db.Add(vorgang);
        Loesen(k, vorgang);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
    }

    internal const string Zuruecknahme = "Einlass zurückgenommen";

    internal static void Loesen(Karte k, Vorgang vorgang)
    {
        (k.EntwertetDurch, k.EntwertetDurchId) = (null, null);
        k.GeaendertVon(vorgang);
    }
}
