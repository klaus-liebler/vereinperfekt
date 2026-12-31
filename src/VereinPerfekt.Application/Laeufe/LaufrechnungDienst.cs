using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Application.Laeufe;

/// <summary>Rechnung über das Startgeld für Schulen, Firmen und Vereine (UC-2303), über den persönlichen Link der Anmeldung. Sie entsteht beim Abruf aus der Forderung.</summary>
public sealed class LaufrechnungDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, LaufmeldeDienst meldungen, IPdfErzeuger pdf)
{
    private DateOnly Heute => Vereinszeit.Heute(zeit);

    /// <summary>Trägt die Anschrift für die Rechnung ein oder ändert sie.</summary>
    public async Task<NaechsteSchritte> AnschriftAsync(string code, string name, Rechnungsanschrift e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        var (link, bestellung, _, _) = await meldungen.ZugangAsync(code, abbruch) ?? throw BestellDienst.LinkUngueltig();
        bestellung.Name = VersammlungsDienst.Kurz(name, "Bitte angeben, an wen die Rechnung geht");
        (bestellung.Strasse, bestellung.Postleitzahl, bestellung.Ort) = (VersammlungsDienst.Kurz(e.Strasse, "Bitte die Straße angeben"),
            VersammlungsDienst.Kurz(e.Postleitzahl, "Bitte die Postleitzahl angeben"), VersammlungsDienst.Kurz(e.Ort, "Bitte den Ort angeben"));
        bestellung.GeaendertVon(db.NeuerVorgang("Rechnungsanschrift eingetragen", ausfuehrung, zeit, zugangslink: link));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Die Anschrift ist gespeichert. Jetzt können Sie die Rechnung herunterladen.");
    }

    /// <summary>⚑ Pflichtangaben und Umsatzsteuer prüfen.</summary>
    public async Task<(string Name, byte[] Inhalt)> RechnungAsync(string code, Guid forderungId, CancellationToken abbruch = default)
    {
        var (_, b, l, v) = await meldungen.ZugangAsync(code, abbruch) ?? throw BestellDienst.LinkUngueltig();
        var f = await db.Q<Forderung>().AsNoTracking().Include(x => x.Vorgang).FirstOrDefaultAsync(x => x.Id == forderungId && x.BestellungId == b.Id && !db.Q<Forderungsstorno>().Any(s => s.ForderungId == x.Id), abbruch)
                ?? throw new FachlicherFehler("RECHNUNG_UNBEKANNT", "Diese Rechnung gibt es nicht (mehr).");
        if (b.Name is null || b.Strasse is null)
        {
            throw new FachlicherFehler("ANSCHRIFT_FEHLT", "Für die Rechnung fehlt die Anschrift.");
        }

        var steuernummer = await db.Gueltig<Gemeinnuetzigkeit>(Heute).Select(g => g.Steuernummer).FirstOrDefaultAsync(abbruch)
                           ?? throw new FachlicherFehler("STEUERNUMMER_FEHLT", "Der Verein hat seine Steuernummer noch nicht hinterlegt. Bitte dort nachfragen.");
        var konto = await ZahlungsDienst.KontoAsync(db, Heute, abbruch) ?? throw new FachlicherFehler("KONTO_FEHLT", "Der Verein hat sein Konto noch nicht hinterlegt. Bitte dort nachfragen.");
        var posten = await db.Q<Forderungsposition>().AsNoTracking().Where(p => p.ForderungId == f.Id && p.BetragCent > 0).ToListAsync(abbruch);
        var gezahlt = await db.Q<Zahlung>().Where(z => z.ForderungId == f.Id).SumAsync(z => z.BetragCent, abbruch);
        var summe = posten.Sum(p => p.BetragCent);
        var spende = posten.Where(p => p.Art == Positionsart.Spendenaufschlag).Sum(p => p.BetragCent);
        var (absender, ort) = await Briefe.BriefkopfAsync(db, Heute, abbruch);
        var zeilen = posten.Where(p => p.Art == Positionsart.Startgeld).GroupBy(p => (p.Text, p.BetragCent)).OrderBy(g => g.Key.Text, StringComparer.CurrentCulture).ThenByDescending(g => g.Key.BetragCent)
            .Select(g => $"{g.Count()} × {g.Key.Text} zu {Geld.Text(g.Key.BetragCent)}: {Geld.Text(g.Sum(p => p.BetragCent))}");
        List<Absatz> absaetze =
        [
            new("Guten Tag,"),
            new($"für die Teilnahme am {l.Bezeichnung} am {v.Tag(l):dd.MM.yyyy} ({v.OrtVon(l)}) berechnen wir:"),
            new(string.Join('\n', zeilen) + (spende > 0 ? $"\nFreiwillige Spende: {Geld.Text(spende)}" : "")),
            new($"Rechnungsbetrag: {Geld.Text(summe)}", Fett: true),
            new("Umsatzsteuer wird nicht gesondert ausgewiesen."),
            new(gezahlt >= summe ? "Der Betrag ist bezahlt. Vielen Dank!"
                : $"Bitte überweisen Sie {(gezahlt > 0 ? $"die restlichen {Geld.Text(summe - gezahlt)}" : "den Betrag")} bis zum {f.Faellig:dd.MM.yyyy}:\n{konto.Kontoinhaber}\nIBAN {Iban.Lesbar(konto.Iban)}\nVerwendungszweck: {ZahlungsDienst.Verwendungszweck(f.Nummer, gast: true)}"),
            new($"Steuernummer {steuernummer}. Diese Rechnung ist keine Zuwendungsbestätigung.", Klein: true),
        ];
        return ($"Rechnung-RE{f.Nummer}.pdf", pdf.Erzeugen(new Schriftstueck(absender, [b.Name, b.Strasse, $"{b.Postleitzahl} {b.Ort}"],
            $"{ort}, {DateOnly.FromDateTime(Vereinszeit.Lokal(f.Vorgang.Zeitpunkt)):dd.MM.yyyy}", $"Rechnung RE{f.Nummer}", absaetze)));
    }
}
