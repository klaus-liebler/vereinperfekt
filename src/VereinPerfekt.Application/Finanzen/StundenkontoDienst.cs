using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Auswaerts;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Finanzen;

/// <param name="Abteilung">Deren eigene Regel gilt; leer = die des Vereins.</param>
public sealed record Stundenzeile(string Name, Stundenkonto Konto, string? Abteilung);

/// <param name="Soll">Gibt es in dem Jahr überhaupt Pflichtstunden.</param>
/// <param name="ErsatzCentJeStunde">Regel des Vereins; Abteilungen können eigene haben, sie stehen in <paramref name="Eigene"/>.</param>
public sealed record MeineStunden(bool Soll, long ErsatzCentJeStunde, bool FamilieGemeinsam, IReadOnlyList<Stundenzeile> Zeilen, IReadOnlyList<Stundenregel> Eigene);

/// <summary>Regel eines Bereichs mit ihren Stufen.</summary>
/// <param name="Bereich">Leer = der ganze Verein.</param>
public sealed record Stundenregel(string? Bereich, Pflichtstundenregel Regel, IReadOnlyList<Pflichtstundensatz> Saetze);

/// <param name="Konten">Nur für die Kasse, nach Namen sortiert und ohne Rangfolge; für andere leer.</param>
/// <param name="Regeln">Zuerst die des Vereins, dann die der Abteilungen und Gruppen.</param>
/// <param name="Geloescht">Die Stunden des Jahres sind nach der Frist gelöscht.</param>
/// <param name="Bereiche">Wofür sich eine eigene Regel festlegen lässt.</param>
public sealed record Stundenuebersicht(IReadOnlyList<Stundenregel> Regeln, IReadOnlyList<Stundenzeile> Konten, Freigabe DarfFuehren, IReadOnlyList<Einheitsangaben> Bereiche, bool Geloescht = false)
{
    /// <summary>Fehlende Stunden kosten irgendwo etwas.</summary>
    public bool MitErsatz => Regeln.Any(r => r.Regel.ErsatzCentJeStunde > 0);
}

public sealed record PersonStunden(IReadOnlyList<Befreiung> Befreiungen, IReadOnlyList<Stundengutschrift> Gutschriften);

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
        var zeilen = await ZeilenAsync(stand.Konten.Values.Where(k => meine.Contains(k.PersonId)), abbruch);
        var bereiche = zeilen.Select(z => z.Konto.AbteilungId).OfType<Guid>().ToHashSet();
        return new(stand.HatRegel, stand.Regel?.ErsatzCentJeStunde ?? 0, stand.Regel?.FamilieGemeinsam == true, zeilen,
            await RegelnAsync(stand.Eigene.Where(r => bereiche.Contains(r.EinheitId)), new(jahr, 1, 1), abbruch));
    }

    public async Task<Stundenuebersicht> UebersichtAsync(int jahr, CancellationToken abbruch = default)
    {
        (await Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        JahrPruefen(jahr);
        DateOnly von = new(jahr, 1, 1);
        var fuehren = await DarfFuehrenAsync(abbruch);
        var stand = await Stundenrechnung.RechnenAsync(db, jahr, Heute, abbruch);
        var bereiche = await db.Gueltig<Einheitsangaben>(Heute).AsNoTracking().Where(e => e.Art != Einheitsart.Verein && e.Art != Einheitsart.Gremium).ToListAsync(abbruch);
        return new(await RegelnAsync(stand.Eigene.Prepend(stand.Regel).OfType<Pflichtstundenregel>(), von, abbruch), fuehren.Erlaubt ? await ZeilenAsync(stand.Konten.Values, abbruch) : [], fuehren,
            [.. bereiche.OrderBy(e => e.Name, StringComparer.CurrentCulture)], stand.Geloescht);
    }

    private async Task<IReadOnlyList<Stundenregel>> RegelnAsync(IEnumerable<Pflichtstundenregel> regeln, DateOnly tag, CancellationToken abbruch)
    {
        var saetze = (await db.Gueltig<Pflichtstundensatz>(tag).AsNoTracking().ToListAsync(abbruch)).ToLookup(s => s.EinheitId);
        var namen = await db.Gueltig<Einheitsangaben>(tag).Where(e => e.Art != Einheitsart.Verein).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);
        return [.. regeln.Select(r => new Stundenregel(namen.GetValueOrDefault(r.EinheitId), r, [.. saetze[r.EinheitId].OrderBy(s => s.Status).ThenBy(s => s.AbAlter)])).OrderBy(r => r.Bereich, StringComparer.CurrentCulture)];
    }

    /// <summary>Gilt ab dem 1. Januar des Jahres, damit niemand mitten im Jahr neue Pflichten bekommt.</summary>
    public async Task<NaechsteSchritte> RegelSetzenAsync(int abJahr, long ersatzCentJeStunde, bool familieGemeinsam, CancellationToken abbruch = default, Guid? einheitId = null)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        AbJahrPruefen(abJahr);
        if (ersatzCentJeStunde is < 0 or > 20_000)
        {
            throw new FachlicherFehler("BETRAG_UNGUELTIG", "Bitte einen Betrag zwischen 0 und 200 € je Stunde angeben.");
        }

        DateOnly ab = new(abJahr, 1, 1);
        var bereich = await BereichAsync(einheitId, ab, abbruch);
        var bisher = await db.Q<Pflichtstundenregel>().Where(r => r.EinheitId == bereich && r.ErsetztDurchId == null).ToListAsync(abbruch);
        db.Anwenden(Zeitachse.Setzen(bisher, new Pflichtstundenregel { EinheitId = bereich, ErsatzCentJeStunde = ersatzCentJeStunde, FamilieGemeinsam = familieGemeinsam },
            ab, null, db.NeuerVorgang("Regel zu Pflichtstunden geändert", ausfuehrung, zeit), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Die Regel gilt ab {abJahr}.", new Folgeschritt("Stunden ansehen", Seite, true));
    }

    /// <summary>Die Abteilung hat keine eigene Regel mehr; für ihre Mitglieder gilt wieder die des Vereins.</summary>
    public async Task<NaechsteSchritte> EigeneRegelBeendenAsync(int abJahr, Guid einheitId, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        AbJahrPruefen(abJahr);
        DateOnly ab = new(abJahr, 1, 1);
        var regeln = await db.Q<Pflichtstundenregel>().Where(r => r.EinheitId == einheitId && r.ErsetztDurchId == null && (r.GueltigBis == null || r.GueltigBis > ab)).ToListAsync(abbruch);
        if (regeln.Count == 0 || await db.Q<Einheitsangaben>().AnyAsync(e => e.EinheitId == einheitId && e.Art == Einheitsart.Verein, abbruch))
        {
            throw new FachlicherFehler("KEINE_REGEL", $"Ab {abJahr} gibt es hier keine eigene Regel.");
        }

        var vorgang = db.NeuerVorgang("Regel zu Pflichtstunden beendet", ausfuehrung, zeit);
        db.Anwenden(Zeitachse.Setzen(regeln, null, ab, null, vorgang, Erfassungsart.AenderungAbDatum));
        foreach (var stufe in (await db.Q<Pflichtstundensatz>().Where(s => s.EinheitId == einheitId && s.ErsetztDurchId == null && (s.GueltigBis == null || s.GueltigBis > ab)).ToListAsync(abbruch)).GroupBy(s => (s.Status, s.AbAlter)))
        {
            db.Anwenden(Zeitachse.Setzen(stufe, null, ab, null, vorgang, Erfassungsart.AenderungAbDatum));
        }

        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Ab {abJahr} gilt für diesen Bereich wieder die Regel des Vereins.", new Folgeschritt("Stunden ansehen", Seite, true));
    }

    /// <param name="abJahr">Gilt ab dem 1. Januar.</param>
    /// <param name="status">Mitgliedsstatus im Verein.</param>
    /// <param name="abAlter">Beginn der Altersstufe.</param>
    /// <param name="minuten">Im Jahr; 0 = ab diesem Alter keine mehr, <c>null</c> = die Stufe entfällt.</param>
    /// <param name="abbruch">Abbruch.</param>
    /// <param name="einheitId">Abteilung oder Gruppe mit eigener Regel; leer = Verein.</param>
    public async Task<NaechsteSchritte> SatzSetzenAsync(int abJahr, Mitgliedsstatus status, int abAlter, int? minuten, CancellationToken abbruch = default, Guid? einheitId = null)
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
        var bereich = await BereichAsync(einheitId, ab, abbruch);
        if (einheitId is not null && !await db.Gueltig<Pflichtstundenregel>(ab).AnyAsync(r => r.EinheitId == bereich, abbruch))
        {
            throw new FachlicherFehler("KEINE_REGEL", "Bitte zuerst die Regel mit dem Ersatzbetrag für diesen Bereich speichern.");
        }

        var bisher = await db.Q<Pflichtstundensatz>().Where(s => s.EinheitId == bereich && s.Status == status && s.AbAlter == abAlter && s.ErsetztDurchId == null).ToListAsync(abbruch);
        db.Anwenden(Zeitachse.Setzen(bisher, minuten is { } m ? new Pflichtstundensatz { EinheitId = bereich, Status = status, AbAlter = abAlter, Minuten = m } : null,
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
        return new(await Befreiungen.LadenAsync(db, personId, Befreiungsart.Pflichtstunden, abbruch),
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
        await Befreiungen.SetzenAsync(db, personId, Befreiungsart.Pflichtstunden, grund, ab, bis, db.NeuerVorgang("Befreiung von Pflichtstunden geändert", ausfuehrung, zeit), abbruch);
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
        var ids = liste.Select(k => k.AbteilungId).OfType<Guid>().ToHashSet();
        var bereiche = await db.Gueltig<Einheitsangaben>(Heute).Where(e => ids.Contains(e.EinheitId)).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);
        return liste.Select(k => new Stundenzeile(namen[k.PersonId], k, k.AbteilungId is { } a ? bereiche.GetValueOrDefault(a) : null)).OrderBy(z => z.Name, StringComparer.CurrentCulture).ThenBy(z => z.Konto.PersonId).ToList();
    }

    private async Task<Guid> BereichAsync(Guid? einheitId, DateOnly tag, CancellationToken abbruch) => einheitId is not { } id ? await VereinAsync(tag, abbruch)
        : await db.Gueltig<Einheitsangaben>(tag).AnyAsync(e => e.EinheitId == id && e.Art != Einheitsart.Verein && e.Art != Einheitsart.Gremium, abbruch) ? id
        : throw new FachlicherFehler("EINHEIT_UNGUELTIG", "Eine eigene Regel gibt es nur für Abteilungen, Gruppen und Ensembles, die es an diesem Tag gibt.");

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
