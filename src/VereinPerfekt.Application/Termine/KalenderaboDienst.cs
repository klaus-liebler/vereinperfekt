using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Auswaerts;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Termine;

/// <summary>
/// Persönliches Kalender-Abo (UC-404, FA-403): Kalender-Apps rufen den Link ohne Anmeldung ab. Wer den Link kennt, sieht die Termine; deshalb
/// steht darin nur das Nötige (Vornamen, keine Bemerkungen), und er endet mit Widerruf oder gesperrtem Zugang.
/// </summary>
public sealed class KalenderaboDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, HeuteDienst heute)
{
    private Guid Angemeldet() => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    /// <summary>Seit wann es einen gültigen Link gibt; der Link selbst ist nicht mehr abrufbar.</summary>
    public async Task<DateTimeOffset?> AktivSeitAsync(CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        return (await db.Q<Kalenderabo>().AsNoTracking().FirstOrDefaultAsync(a => a.PersonId == ich && a.WiderrufenAm == null, abbruch))?.AngelegtAm;
    }

    /// <summary>Neuer Link; ein früherer gilt ab sofort nicht mehr. Liefert den Code (nur jetzt sichtbar).</summary>
    public async Task<Ergebnis<string>> ErzeugenAsync(CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync($"kalenderabo:{ich}", abbruch);
        var ersetzt = await BeendenAsync(ich, abbruch);
        var (abo, code) = Kalenderabo.Erzeugen(ich, zeit.GetUtcNow());
        db.Add(abo);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return new(code, NaechsteSchritte.Mit("Ihr Kalender-Link ist fertig. Er wird nur jetzt angezeigt." + (ersetzt ? " Der frühere Link gilt nicht mehr." : "")));
    }

    public async Task<NaechsteSchritte> WiderrufenAsync(CancellationToken abbruch = default) =>
        NaechsteSchritte.Mit(await BeendenAsync(Angemeldet(), abbruch)
            ? "Der Kalender-Link gilt nicht mehr. Das Abo können Sie jetzt auch in der Kalender-App löschen."
            : "Es gab keinen gültigen Kalender-Link.");

    /// <summary>Kalenderdatei zum Code, von 30 Tagen zurück bis ein Jahr voraus; <c>null</c>, wenn der Link nicht (mehr) gilt.</summary>
    /// <param name="server">Öffentliche Adresse ohne Schrägstrich am Ende, für die Links in den Terminen.</param>
    public async Task<string?> DateiAsync(string code, string server, CancellationToken abbruch = default)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 100)
        {
            return null;
        }

        var hash = Kalenderabo.Hash(code);
        var tag = Vereinszeit.Heute(zeit);
        if (await db.Q<Kalenderabo>().AsNoTracking().FirstOrDefaultAsync(a => a.CodeHash == hash && a.WiderrufenAm == null, abbruch) is not { } abo
            || await db.Q<Zugang>().AsNoTracking().FirstOrDefaultAsync(z => z.PersonId == abo.PersonId, abbruch) is not { } zugang
            || await db.Gueltig<Zugangssperre>(tag).AnyAsync(s => s.ZugangId == zugang.Id, abbruch))
        {
            return null;
        }

        var verein = (await db.Gueltig<Einheitsangaben>(tag).FirstOrDefaultAsync(e => e.Art == Einheitsart.Verein, abbruch))?.Name ?? "Verein";
        var termine = await heute.TermineAsync(abo.PersonId, tag.AddDays(-30), tag.AddDays(365), abbruch);
        return Kalenderdatei.Erzeugen(verein, termine.Where(t => !t.Abgesagt).Select(t => new Kalendereintrag(t.Id, $"{t.Titel} ({t.Mannschaft})", t.Datum, t.Beginn, t.Ort,
            string.Join('\n', new[] { t.Treffpunkt is { } p ? $"Treffpunkt: {p}" : null }
                .Concat(t.Personen.Select(x => $"{x.Vorname}: {(x.Antwort is { } a ? Anzeige.Text(a) : "Antwort fehlt")}"))
                .Append($"{server}/{t.Link}").OfType<string>()))), zeit.GetUtcNow());
    }

    private async Task<bool> BeendenAsync(Guid person, CancellationToken abbruch)
    {
        var alte = await db.Q<Kalenderabo>().Where(a => a.PersonId == person && a.WiderrufenAm == null).ToListAsync(abbruch);
        foreach (var a in alte)
        {
            a.WiderrufenAm = zeit.GetUtcNow();
        }

        await db.SaveChangesAsync(abbruch);
        return alte.Count > 0;
    }
}
