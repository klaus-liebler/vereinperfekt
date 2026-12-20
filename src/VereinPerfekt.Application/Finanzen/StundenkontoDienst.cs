using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Auswaerts;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Finanzen;

public sealed record Stundenzeile(string Name, Stundenkonto Konto);

/// <param name="Soll">Gibt es in dem Jahr überhaupt Pflichtstunden.</param>
public sealed record MeineStunden(bool Soll, long ErsatzCentJeStunde, bool FamilieGemeinsam, IReadOnlyList<Stundenzeile> Zeilen);

/// <param name="Konten">Nur für die Kasse, nach Namen sortiert und ohne Rangfolge; für andere leer.</param>
public sealed record Stundenuebersicht(Pflichtstundenregel? Regel, IReadOnlyList<Pflichtstundensatz> Saetze, IReadOnlyList<Stundenzeile> Konten, Freigabe DarfFuehren);

public sealed record PersonStunden(IReadOnlyList<Pflichtstundenbefreiung> Befreiungen, IReadOnlyList<Stundengutschrift> Gutschriften);

/// <summary>
/// Pflichtstunden (UC-1403, FA-1403): Regel und Stufen je Jahr, Befreiungen, Gutschriften und das eigene Konto. Gerechnet wird in
/// <see cref="Stundenrechnung"/>, der Ersatzbetrag läuft über den <see cref="BeitragsDienst"/>.
/// </summary>
public sealed class StundenkontoDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, AuswaertsDienst familie)
{
    private const string Seite = "/finanzen/pflichtstunden";

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    private Task<Freigabe> DarfFuehrenAsync(CancellationToken abbruch) => Kassenrechte.FuehrenAsync(db, ausfuehrung, Heute, abbruch);

    /// <summary>Eigenes Konto und das der Kinder. Ob jemand befreit ist, zeigt es nur als fehlendes Soll.</summary>
    public async Task<MeineStunden> MeineAsync(int jahr, CancellationToken abbruch = default)
    {
        var ich = ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
        var meine = await familie.VertreteneAsync(ich, abbruch);
        meine.Add(ich);
        var stand = await Stundenrechnung.RechnenAsync(db, jahr, Heute, abbruch);
        return new(stand.Regel is not null, stand.Regel?.ErsatzCentJeStunde ?? 0, stand.Regel?.FamilieGemeinsam == true,
            await ZeilenAsync(stand.Konten.Values.Where(k => meine.Contains(k.PersonId)), abbruch));
    }

    public async Task<Stundenuebersicht> UebersichtAsync(int jahr, CancellationToken abbruch = default)
    {
        (await Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        JahrPruefen(jahr);
        DateOnly von = new(jahr, 1, 1);
        var fuehren = await DarfFuehrenAsync(abbruch);
        var stand = await Stundenrechnung.RechnenAsync(db, jahr, Heute, abbruch);
        var saetze = await db.Gueltig<Pflichtstundensatz>(von).AsNoTracking().ToListAsync(abbruch);
        return new(stand.Regel, saetze.OrderBy(s => s.Status).ThenBy(s => s.AbAlter).ToList(), fuehren.Erlaubt ? await ZeilenAsync(stand.Konten.Values, abbruch) : [], fuehren);
    }

    /// <summary>Gilt ab dem 1. Januar des Jahres, damit niemand mitten im Jahr neue Pflichten bekommt.</summary>
    public async Task<NaechsteSchritte> RegelSetzenAsync(int abJahr, long ersatzCentJeStunde, bool familieGemeinsam, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        AbJahrPruefen(abJahr);
        if (ersatzCentJeStunde is < 0 or > 20_000)
        {
            throw new FachlicherFehler("BETRAG_UNGUELTIG", "Bitte einen Betrag zwischen 0 und 200 € je Stunde angeben.");
        }

        DateOnly ab = new(abJahr, 1, 1);
        var verein = await VereinAsync(ab, abbruch);
        var bisher = await db.Q<Pflichtstundenregel>().Where(r => r.EinheitId == verein && r.ErsetztDurchId == null).ToListAsync(abbruch);
        db.Anwenden(Zeitachse.Setzen(bisher, new Pflichtstundenregel { EinheitId = verein, ErsatzCentJeStunde = ersatzCentJeStunde, FamilieGemeinsam = familieGemeinsam },
            ab, null, db.NeuerVorgang("Regel zu Pflichtstunden geändert", ausfuehrung, zeit), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Die Regel gilt ab {abJahr}.", new Folgeschritt("Stunden ansehen", Seite, true));
    }

    /// <param name="abJahr">Gilt ab dem 1. Januar.</param>
    /// <param name="status">Mitgliedsstatus im Verein.</param>
    /// <param name="abAlter">Beginn der Altersstufe.</param>
    /// <param name="minuten">Im Jahr; 0 = ab diesem Alter keine mehr, <c>null</c> = die Stufe entfällt.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<NaechsteSchritte> SatzSetzenAsync(int abJahr, Mitgliedsstatus status, int abAlter, int? minuten, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        AbJahrPruefen(abJahr);
        if (abAlter is < 0 or > 120)
        {
            throw new FachlicherFehler("ALTER_UNGUELTIG", "Bitte ein Alter zwischen 0 und 120 angeben.");
        }

        if (minuten is < 0 or > 200 * 60)
        {
            throw new FachlicherFehler("ZEIT_UNGUELTIG", "Bitte 0 bis 200 Stunden angeben.");
        }

        DateOnly ab = new(abJahr, 1, 1);
        var verein = await VereinAsync(ab, abbruch);
        var bisher = await db.Q<Pflichtstundensatz>().Where(s => s.EinheitId == verein && s.Status == status && s.AbAlter == abAlter && s.ErsetztDurchId == null).ToListAsync(abbruch);
        db.Anwenden(Zeitachse.Setzen(bisher, minuten is { } m ? new Pflichtstundensatz { EinheitId = verein, Status = status, AbAlter = abAlter, Minuten = m } : null,
            ab, null, db.NeuerVorgang("Pflichtstunden geändert", ausfuehrung, zeit), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit(minuten is { } n
            ? $"Ab {abAlter} Jahren ({Anzeige.Text(status)}): {Stundenrechnung.Stunden(n)} im Jahr, gültig ab {abJahr}."
            : $"Die Stufe ab {abAlter} Jahren entfällt ab {abJahr}.", new Folgeschritt("Stunden ansehen", Seite, true));
    }

    // ---- Angaben zur Person ----

    public async Task<PersonStunden> PersonAsync(Guid personId, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        return new(await db.Q<Pflichtstundenbefreiung>().AsNoTracking().Where(b => b.PersonId == personId && b.ErsetztDurchId == null).OrderByDescending(b => b.GueltigVon).ToListAsync(abbruch),
            await db.Q<Stundengutschrift>().AsNoTracking().Where(g => g.PersonId == personId && g.BeendetDurchId == null).OrderByDescending(g => g.Datum).ThenBy(g => g.Id).ToListAsync(abbruch));
    }

    /// <param name="personId">Das Mitglied.</param>
    /// <param name="grund"><c>null</c> = ab dem Datum nicht mehr befreit.</param>
    /// <param name="ab">Gilt ab.</param>
    /// <param name="bis">Letzter Tag; leer = bis auf Weiteres.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<NaechsteSchritte> BefreienAsync(Guid personId, Befreiungsgrund? grund, DateOnly ab, DateOnly? bis, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        await PersonPruefenAsync(personId, abbruch);
        if (bis < ab)
        {
            throw new FachlicherFehler("ZEITRAUM_UNGUELTIG", "Das Ende liegt vor dem Beginn.");
        }

        var bisher = await db.Q<Pflichtstundenbefreiung>().Where(b => b.PersonId == personId && b.ErsetztDurchId == null).ToListAsync(abbruch);
        var vorgang = db.NeuerVorgang("Befreiung von Pflichtstunden geändert", ausfuehrung, zeit);
        // Wie bei der Ermäßigung: erst beenden, dann neu setzen, damit nach dem Ablauf keine alte wieder auflebt.
        db.Anwenden(Zeitachse.Setzen(bisher, null, ab, null, vorgang, Erfassungsart.AenderungAbDatum));
        if (grund is { } g)
        {
            db.Add(Zeitachse.Erfassen(new Pflichtstundenbefreiung { PersonId = personId, Grundart = g }, ab, bis?.AddDays(1), vorgang));
        }

        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit(grund is null ? $"Ab {ab:dd.MM.yyyy} gelten wieder die üblichen Stunden." : "Die Befreiung ist eingetragen.", new Folgeschritt("Stunden ansehen", Seite));
    }

    public async Task<NaechsteSchritte> GutschreibenAsync(Guid personId, DateOnly datum, int minuten, string? taetigkeit, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        await PersonPruefenAsync(personId, abbruch);
        if (datum > Heute || datum.Year < Heute.Year - 2)
        {
            throw new FachlicherFehler("DATUM_UNGUELTIG", "Bitte einen Tag angeben, der höchstens zwei Jahre zurückliegt.");
        }

        if (minuten is <= 0 or > 24 * 60)
        {
            throw new FachlicherFehler("ZEIT_UNGUELTIG", "Bitte mehr als 0 und höchstens 24 Stunden für einen Tag angeben.");
        }

        if (string.IsNullOrWhiteSpace(taetigkeit) || taetigkeit.Trim().Length > 400)
        {
            throw new FachlicherFehler("ANGABE_FEHLT", "Bitte kurz angeben, was gemacht wurde (höchstens 400 Zeichen).");
        }

        var g = new Stundengutschrift { PersonId = personId, Datum = datum, Minuten = minuten, Taetigkeit = taetigkeit.Trim() };
        g.AngelegtVon(db.NeuerVorgang("Stunden gutgeschrieben", ausfuehrung, zeit));
        db.Add(g);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"{Stundenrechnung.Stunden(minuten)} für {datum.Year} gutgeschrieben.{await AbgerechnetAsync(personId, datum.Year, abbruch)}", new Folgeschritt("Stunden ansehen", Seite));
    }

    public async Task<NaechsteSchritte> GutschriftStreichenAsync(Guid gutschriftId, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        var g = await db.Q<Stundengutschrift>().FirstOrDefaultAsync(x => x.Id == gutschriftId && x.BeendetDurchId == null, abbruch)
                ?? throw new FachlicherFehler("UNBEKANNT", "Diese Gutschrift gibt es nicht (mehr).");
        g.BeendetVon(db.NeuerVorgang("Gutschrift gestrichen", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Die Gutschrift vom {g.Datum:dd.MM.yyyy} ist gestrichen.{await AbgerechnetAsync(g.PersonId, g.Datum.Year, abbruch)}");
    }

    /// <summary>Eine fertige Forderung ändert sich nicht mit; die Kasse soll es merken.</summary>
    private async Task<string> AbgerechnetAsync(Guid personId, int jahr, CancellationToken abbruch)
    {
        DateOnly von = new(jahr, 1, 1);
        var nummer = await (from p in db.Q<Forderungsposition>()
                            join f in db.Q<Forderung>() on p.ForderungId equals f.Id
                            join l in db.Q<Beitragslauf>() on f.BeitragslaufId equals l.Id
                            where p.PersonId == personId && l.Art == Laufart.Pflichtstunden && l.Von == von && !db.Q<Forderungsstorno>().Any(s => s.ForderungId == f.Id)
                            select (int?)f.Nummer).FirstOrDefaultAsync(abbruch);
        return nummer is { } n ? $" Achtung: {jahr} ist schon abgerechnet. Wenn sich der Betrag ändern soll, bitte Forderung {n} stornieren und neu abrechnen." : string.Empty;
    }

    private async Task PersonPruefenAsync(Guid personId, CancellationToken abbruch)
    {
        if (!await db.Q<Person>().AnyAsync(p => p.Id == personId, abbruch))
        {
            throw new FachlicherFehler("PERSON_UNBEKANNT", "Diese Person gibt es nicht.");
        }
    }

    private async Task<List<Stundenzeile>> ZeilenAsync(IEnumerable<Stundenkonto> konten, CancellationToken abbruch)
    {
        var liste = konten.ToList();
        var namen = await Zahlerregel.NamenAsync(db, Heute, liste.Select(k => k.PersonId).ToList(), abbruch);
        return liste.Select(k => new Stundenzeile(namen[k.PersonId], k)).OrderBy(z => z.Name, StringComparer.CurrentCulture).ThenBy(z => z.Konto.PersonId).ToList();
    }

    private async Task<Guid> VereinAsync(DateOnly tag, CancellationToken abbruch) =>
        await db.Gueltig<Einheitsangaben>(tag).Where(e => e.Art == Einheitsart.Verein).Select(e => (Guid?)e.EinheitId).FirstOrDefaultAsync(abbruch)
        ?? throw new FachlicherFehler("KEIN_VEREIN", "Am gewählten Tag gab es den Verein hier noch nicht.");

    private static void JahrPruefen(int jahr)
    {
        if (jahr is < 2000 or > 2200)
        {
            throw new FachlicherFehler("JAHR_UNGUELTIG", "Dieses Jahr gibt es hier nicht.");
        }
    }

    private void AbJahrPruefen(int jahr)
    {
        if (jahr < Heute.Year - 1 || jahr > Heute.Year + 5)
        {
            throw new FachlicherFehler("JAHR_UNGUELTIG", $"Bitte ein Jahr ab {Heute.Year - 1} wählen. Ältere Jahre bleiben, wie sie waren.");
        }
    }
}
