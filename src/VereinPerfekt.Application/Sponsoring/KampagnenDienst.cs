using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Sponsoring;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Sponsoring;

public sealed record Kampagnenentwurf(string Bezeichnung, string Text, long ZielCent, DateOnly Ab, DateOnly? Bis, string Kennwort);

/// <param name="StandCent">Gebuchte Spenden, ohne Stornos.</param>
public sealed record Kampagnenzeile(Guid Id, Kampagnenentwurf Angaben, long StandCent, int Spenden)
{
    /// <summary>Angezeigt werden höchstens 100 Prozent, der Betrag steht daneben.</summary>
    public int Prozent => (int)Math.Min(100, StandCent * 100 / Angaben.ZielCent);
}

/// <param name="Namen">Nur wer eingewilligt hat (FA-2107), ohne Beträge.</param>
/// <param name="Ueberweisung">Leer, solange kein Vereinskonto hinterlegt oder die Aktion beendet ist.</param>
public sealed record Spendenseite(Kampagnenzeile Kampagne, string Verein, IReadOnlyList<string> Namen, Ueberweisungsangaben? Ueberweisung);

/// <summary>
/// Spendenaktionen mit Ziel (UC-2405). Der Fortschritt ist nie gespeichert: Es zählt jede gebuchte Spende seit dem Beginn, die der Aktion zugeordnet ist
/// oder deren Kennwort im Verwendungszweck trägt.
/// </summary>
public sealed class KampagnenDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit)
{
    public DateOnly Heute => Vereinszeit.Heute(zeit);

    private async Task RechtAsync(CancellationToken abbruch) => (await Kassenrechte.SponsoringAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();

    public async Task<IReadOnlyList<Kampagnenzeile>> ListeAsync(CancellationToken abbruch = default)
    {
        await RechtAsync(abbruch);
        return (await StandAsync(await db.Q<Spendenkampagne>().AsNoTracking().Where(k => k.BeendetDurchId == null).OrderByDescending(k => k.Ab).ToListAsync(abbruch), abbruch)).Select(s => s.Zeile).ToList();
    }

    public async Task<Ergebnis<Guid>> SpeichernAsync(Guid? id, Kampagnenentwurf e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        await RechtAsync(abbruch);
        var name = VersammlungsDienst.Kurz(e.Bezeichnung, "Bitte sagen, wofür gesammelt wird");
        var kennwort = (e.Kennwort ?? "").Trim().ToLowerInvariant();
        if (!Sponsoringregeln.KennwortGueltig(kennwort))
        {
            throw new FachlicherFehler("KENNWORT_UNGUELTIG", "Das Kennwort braucht 4 bis 30 Kleinbuchstaben, Ziffern oder Bindestriche, ohne Umlaute, z. B. „flutlicht“.");
        }

        if (string.IsNullOrWhiteSpace(e.Text) || e.Text.Length > 4000 || e.ZielCent is < 100 or > 10_000_000_000 || e.Bis < e.Ab)
        {
            throw new FachlicherFehler("AKTION_UNVOLLSTAENDIG", "Bitte den Zweck beschreiben, ein Ziel ab 1 Euro und einen Zeitraum angeben.");
        }

        // Steckt ein Kennwort im anderen, wäre eine Spende beiden zuzurechnen.
        if ((await db.Q<Spendenkampagne>().Where(k => k.Id != id).Select(k => k.Kennwort).ToListAsync(abbruch)).Any(k => Dicht(k).Contains(Dicht(kennwort), StringComparison.Ordinal) || Dicht(kennwort).Contains(Dicht(k), StringComparison.Ordinal)))
        {
            throw new FachlicherFehler("KENNWORT_VERGEBEN", "Dieses Kennwort gab es schon, oder es steckt in einem anderen. Bitte ein eigenes wählen.");
        }

        var k = id is null ? new Spendenkampagne { Kennwort = kennwort } : await KampagneAsync(id.Value, abbruch);
        if (k.Kennwort != kennwort)
        {
            throw new FachlicherFehler("KENNWORT_FEST", "Das Kennwort bleibt, denn es steht schon auf Überweisungen und in der Adresse der Seite.");
        }

        (k.Bezeichnung, k.Text, k.ZielCent, k.Ab, k.Bis) = (name, e.Text.Trim(), e.ZielCent, e.Ab, e.Bis);
        var vorgang = db.NeuerVorgang(id is null ? "Spendenaktion begonnen" : "Spendenaktion geändert", ausfuehrung, zeit);
        if (id is null)
        {
            k.AngelegtVon(vorgang);
            db.Add(k);
        }
        else
        {
            k.GeaendertVon(vorgang);
        }

        await db.SaveChangesAsync(abbruch);
        return new(k.Id, NaechsteSchritte.Mit($"„{name}“ ist gespeichert. Die Seite lässt sich jetzt weitergeben.", new Folgeschritt("Öffentliche Seite ansehen", $"/spenden/{kennwort}", true)));
    }

    public async Task<NaechsteSchritte> BeendenAsync(Guid id, CancellationToken abbruch = default)
    {
        await RechtAsync(abbruch);
        var k = await KampagneAsync(id, abbruch);
        k.BeendetVon(db.NeuerVorgang("Spendenaktion beendet", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"„{k.Bezeichnung}“ ist beendet, die Seite ist nicht mehr erreichbar.", new Folgeschritt("Spenden danken", "/finanzen/spenden", true));
    }

    private async Task<Spendenkampagne> KampagneAsync(Guid id, CancellationToken abbruch) =>
        await db.Q<Spendenkampagne>().FirstOrDefaultAsync(k => k.Id == id && k.BeendetDurchId == null, abbruch)
        ?? throw new FachlicherFehler("UNBEKANNT", "Diese Spendenaktion gibt es nicht (mehr).", abhilfe: new("Spendenaktionen", "spendenaktionen"));

    /// <summary>Rechnet eine Spende ohne Kennwort einer Aktion zu; leer nimmt die Zuordnung zurück.</summary>
    public async Task<NaechsteSchritte> ZuordnenAsync(Guid spendeId, Guid? kampagneId, CancellationToken abbruch = default)
    {
        (await Kassenrechte.FuehrenAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        var s = await db.Q<Spende>().FirstOrDefaultAsync(x => x.Id == spendeId && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diese Spende gibt es nicht (mehr).");
        s.SpendenkampagneId = kampagneId is { } k ? (await KampagneAsync(k, abbruch)).Id : null;
        s.GeaendertVon(db.NeuerVorgang("Spende einer Aktion zugeordnet", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Gespeichert.", new Folgeschritt("Spendenaktionen", "/spendenaktionen", true));
    }

    /// <summary>Öffentliche Seite; leer, wenn es die Aktion nicht (mehr) gibt oder sie noch nicht begonnen hat.</summary>
    public async Task<Spendenseite?> SeiteAsync(string kennwort, long betragCent, CancellationToken abbruch = default)
    {
        if (await db.Q<Spendenkampagne>().AsNoTracking().FirstOrDefaultAsync(x => x.Kennwort == kennwort && x.BeendetDurchId == null && x.Ab <= Heute, abbruch) is not { } k)
        {
            return null;
        }

        var (zeile, spenden) = (await StandAsync([k], abbruch))[0];
        var genannt = spenden.OfType<Spende>().Where(s => s.NennungErlaubt).ToList();
        var personen = genannt.Select(s => s.SpenderPersonId).OfType<Guid>().Distinct().ToList();
        var firmen = genannt.Select(s => s.OrganisationId).OfType<Guid>().Distinct().ToList();
        var namen = (await Versammlungsrechte.NamenAsync(db, Heute, personen, abbruch)).Values
            .Concat(await db.Q<Organisation>().Where(o => firmen.Contains(o.Id)).Select(o => o.Name).ToListAsync(abbruch)).Order(StringComparer.CurrentCulture).ToList();
        var konto = k.Bis < Heute ? null : await ZahlungsDienst.KontoAsync(db, Heute, abbruch);
        var zweck = $"Spende {k.Kennwort}";
        return new(zeile, await VereinsprofilDienst.VereinsnameAsync(db, Heute, abbruch), namen,
            konto is null ? null : new(konto.Kontoinhaber, Iban.Lesbar(konto.Iban), zweck, GiroCode.Text(konto.Kontoinhaber, konto.Iban, konto.Bic, Math.Clamp(betragCent, 100, 1_000_000), zweck)));
    }

    /// <summary>Banken setzen im Verwendungszweck Leerzeichen um; verglichen wird ohne sie.</summary>
    private static string Dicht(string? text) => string.Concat((text ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit));

    private async Task<List<(Kampagnenzeile Zeile, List<Spende?> Spenden)>> StandAsync(List<Spendenkampagne> kampagnen, CancellationToken abbruch)
    {
        if (kampagnen.Count == 0)
        {
            return [];
        }

        var ab = kampagnen.Min(k => k.Ab);
        var spenden = await (from b in db.Q<Buchung>()
                             join k in db.Q<Buchungskategorie>() on b.BuchungskategorieId equals k.Id
                             where k.FuerSpenden && b.BetragCent > 0 && b.Tag >= ab && b.StornierteBuchungId == null && !db.Q<Buchung>().Any(x => x.StornierteBuchungId == b.Id)
                             join u in db.Q<Kontoumsatz>() on b.KontoumsatzId equals u.Id into us
                             from u in us.DefaultIfEmpty()
                             join s in db.Q<Spende>().Where(s => s.BeendetDurchId == null) on b.Id equals s.BuchungId into ss
                             from s in ss.DefaultIfEmpty()
                             select new { b.Tag, b.BetragCent, b.Text, u.Verwendungszweck, Spende = s }).AsNoTracking().ToListAsync(abbruch);
        return kampagnen.Select(k =>
        {
            var wort = Dicht(k.Kennwort);
            var passend = spenden.Where(s => s.Tag >= k.Ab && (s.Spende?.SpendenkampagneId is { } z ? z == k.Id
                : Dicht(s.Verwendungszweck).Contains(wort, StringComparison.Ordinal) || Dicht(s.Text).Contains(wort, StringComparison.Ordinal))).ToList();
            return (new Kampagnenzeile(k.Id, new(k.Bezeichnung, k.Text, k.ZielCent, k.Ab, k.Bis, k.Kennwort), passend.Sum(s => s.BetragCent), passend.Count), passend.Select(s => (Spende?)s.Spende).ToList());
        }).ToList();
    }
}
