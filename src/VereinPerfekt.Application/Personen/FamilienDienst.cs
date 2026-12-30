using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;

namespace VereinPerfekt.Application.Personen;

/// <summary>Eine Sorgebeziehung zur Pflege: wer, welche Art, welche Befugnisse wirken und welche vom Standard abweichen.</summary>
public sealed record Sorgezeile(Guid Id, Guid AnderePersonId, string Name, bool IstKind, Sorgeart Art, DateOnly Seit, string? Nachweis,
    IReadOnlyList<Befugnis> Wirksam, IReadOnlyDictionary<Befugnis, bool> Abweichungen);

/// <summary>Notfallkontakt, Abholberechtigte, Kontakt- oder Begleitperson.</summary>
public sealed record Bezugszeile(Guid AnderePersonId, string Name, bool IstKind, Bezugsfunktion Funktion, int Reihenfolge, DateOnly Seit);

/// <summary>Auskunfts-, Kontaktsperre oder Abholverbot.</summary>
public sealed record Sperrzeile(Guid GesperrtePersonId, string Name, Sperrart Art, DateOnly Seit, string? Aktenzeichen);

/// <summary>Alles, was die Verwaltung an Familie und Bezugspersonen einer Person pflegt.</summary>
public sealed record Familienpflege(Guid PersonId, IReadOnlyList<Sorgezeile> Sorge, IReadOnlyList<Bezugszeile> Bezug, IReadOnlyList<Sperrzeile> Sperren, Selbstantwortstand? Selbst);

/// <summary>Eine Person zur Auswahl, mit Jahrgang zum Unterscheiden gleicher Namen.</summary>
public sealed record Familienwahl(Guid Id, string Name);

/// <summary>
/// Eltern, Sorgerecht, abweichende Befugnisse, Sperren und Bezugspersonen pflegen (Fahrplan „Stammdatenpflege“ Schritt 2, FA-229). Alles bitemporal:
/// Änderungen gelten ab einem Datum, Beenden setzt das Ende, nichts wird gelöscht. Was davon wirkt, rechnet weiter allein <see cref="Familienrechte"/>.
/// </summary>
public sealed class FamilienDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, MitgliederDienst mitglieder)
{
    public DateOnly Heute => Vereinszeit.Heute(zeit);

    public Task<Freigabe> DarfVerwaltenAsync(CancellationToken abbruch = default) => mitglieder.DarfVerwaltenAsync(abbruch);

    /// <summary>Alle Personen mit Namen (auch ohne Mitgliedschaft, z. B. Eltern), für das Auswahlfeld.</summary>
    public async Task<IReadOnlyList<Familienwahl>> PersonenAsync(CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var namen = await db.Gueltig<Personenname>(Heute).AsNoTracking().Select(n => new { n.PersonId, n.Vorname, n.Rufname, n.Nachname }).ToListAsync(abbruch);
        var geboren = await db.Gueltig<Personenkern>(Heute).AsNoTracking().ToDictionaryAsync(k => k.PersonId, k => k.Geburtsdatum.Year, abbruch);
        return [.. namen.Select(n => new Familienwahl(n.PersonId, $"{n.Nachname}, {n.Rufname ?? n.Vorname}{(geboren.TryGetValue(n.PersonId, out var j) ? $" ({j})" : "")}"))
            .OrderBy(p => p.Name, StringComparer.CurrentCulture)];
    }

    public async Task<Familienpflege> PflegeAsync(Guid personId, CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var beziehungen = await db.Q<Sorgebeziehung>().AsNoTracking().Where(s => s.KindId == personId || s.PersonId == personId).ToListAsync(abbruch);
        var ids = beziehungen.Select(b => b.Id).ToList();
        var versionen = await db.Gueltig<Sorgebeziehungsversion>(Heute).AsNoTracking().Where(v => ids.Contains(v.SorgebeziehungId)).ToDictionaryAsync(v => v.SorgebeziehungId, abbruch);
        var abweichungen = (await db.Gueltig<Befugnisabweichung>(Heute).AsNoTracking().Where(a => ids.Contains(a.SorgebeziehungId)).ToListAsync(abbruch)).ToLookup(a => a.SorgebeziehungId);
        var wirksam = (await Familienrechte.VertretungenAsync(db, Heute, s => s.KindId == personId || s.PersonId == personId, abbruch)).ToDictionary(v => (v.KindId, v.PersonId), v => v.Befugnisse);
        var bezug = await db.Gueltig<Bezugsperson>(Heute).AsNoTracking().Where(x => x.KindId == personId || x.PersonId == personId).ToListAsync(abbruch);
        var sperren = await db.Gueltig<Sperre>(Heute).AsNoTracking().Where(x => x.KindId == personId).ToListAsync(abbruch);
        var andere = beziehungen.SelectMany(b => new[] { b.KindId, b.PersonId }).Concat(bezug.SelectMany(b => new[] { b.KindId, b.PersonId })).Concat(sperren.Select(s => s.GesperrtePersonId))
            .Where(p => p != personId).Distinct().ToList();
        var namen = await NamenAsync(andere, abbruch);
        return new(personId,
            [.. beziehungen.Where(b => versionen.ContainsKey(b.Id)).Select(b =>
            {
                var v = versionen[b.Id];
                var anderer = b.KindId == personId ? b.PersonId : b.KindId;
                return new Sorgezeile(b.Id, anderer, namen.GetValueOrDefault(anderer, "?"), b.KindId != personId, v.Art, v.GueltigVon, v.Nachweis,
                    wirksam.GetValueOrDefault((b.KindId, b.PersonId)) ?? [], abweichungen[b.Id].ToDictionary(a => a.Befugnis, a => a.Erteilt));
            }).OrderBy(z => z.IstKind).ThenBy(z => z.Name, StringComparer.CurrentCulture)],
            [.. bezug.Select(b =>
            {
                var anderer = b.KindId == personId ? b.PersonId : b.KindId;
                return new Bezugszeile(anderer, namen.GetValueOrDefault(anderer, "?"), b.KindId != personId, b.Funktion, b.Reihenfolge, b.GueltigVon);
            }).OrderBy(z => z.Funktion).ThenBy(z => z.Reihenfolge)],
            [.. sperren.Select(s => new Sperrzeile(s.GesperrtePersonId, namen.GetValueOrDefault(s.GesperrtePersonId, "?"), s.Art, s.GueltigVon, s.Aktenzeichen))], (await Selbstantworten.StaendeAsync(db, Heute, [personId], abbruch)).SingleOrDefault());
    }

    /// <summary>Legt eine Person ohne Mitgliedschaft an, z. B. einen Elternteil oder eine Notfallkontaktperson.</summary>
    public async Task<Guid> PersonAnlegenAsync(string vorname, string nachname, DateOnly? geburtsdatum, string? mail, string? telefon, CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        db.NeuBeginnen();
        var name = Anlegen(db, new(vorname, nachname, geburtsdatum, mail, telefon), Heute, Heute, db.NeuerVorgang("Person angelegt", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return name.PersonId;
    }

    /// <summary>Neue Person im laufenden Vorgang, ohne Rechteprüfung und ohne Speichern.</summary>
    /// <param name="ab">Ab wann der Name gebraucht wird, wenn das Geburtsdatum fehlt; Künftiges zählt ab heute.</param>
    internal static Personenname Anlegen(Datenbank db, NeuePerson neu, DateOnly heute, DateOnly ab, Vorgang vorgang)
    {
        var (vorname, nachname) = (neu.Vorname?.Trim() ?? "", neu.Nachname?.Trim() ?? "");
        if (vorname.Length == 0 || nachname.Length == 0)
        {
            throw new FachlicherFehler("NAME_FEHLT", "Bitte Vor- und Nachnamen angeben.");
        }

        if (neu.Geburtsdatum is { } g && g > heute)
        {
            throw new FachlicherFehler("GEBURT_UNGUELTIG", "Das Geburtsdatum liegt in der Zukunft.");
        }

        if (!string.IsNullOrWhiteSpace(neu.Mail) && !System.Net.Mail.MailAddress.TryCreate(neu.Mail.Trim(), out _))
        {
            throw new FachlicherFehler("MAIL_UNGUELTIG", "Diese Mailadresse ist nicht vollständig.");
        }

        var p = new Person();
        var seit = ab < heute ? ab : heute;
        var name = Zeitachse.Erfassen(new Personenname { PersonId = p.Id, Vorname = vorname, Nachname = nachname }, neu.Geburtsdatum ?? seit, null, vorgang);
        db.AddRange(p, name);
        if (neu.Geburtsdatum is { } geb)
        {
            db.Add(Zeitachse.Erfassen(new Personenkern { PersonId = p.Id, Geburtsdatum = geb, Geschlecht = Geschlecht.OhneAngabe }, geb, null, vorgang));
        }

        foreach (var (art, wert) in new[] { (Kontaktart.Mail, neu.Mail), (Kontaktart.TelefonMobil, neu.Telefon) }.Where(x => !string.IsNullOrWhiteSpace(x.Item2)))
        {
            db.Add(Zeitachse.Erfassen(new Kontaktweg { PersonId = p.Id, Art = art, Wert = wert!.Trim() }, heute, null, vorgang));
        }

        return name;
    }

    /// <summary>Trägt eine Sorgebeziehung ein oder ändert ihre Art ab einem Datum (z. B. Sorgerechtsentscheidung).</summary>
    public async Task<NaechsteSchritte> SorgeSetzenAsync(Guid kindId, Guid personId, Sorgeart art, DateOnly ab, string? nachweis, CancellationToken abbruch = default)
    {
        await PruefenAsync(kindId, personId, abbruch);
        await SorgeAsync(db, kindId, personId, art, ab, nachweis, db.NeuerVorgang("Sorgebeziehung eingetragen", ausfuehrung, zeit, Anzeige.Text(art)), abbruch);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"{Anzeige.Text(art)} gilt ab {ab:dd.MM.yyyy}. Post, Abmeldungen und Einwilligungen richten sich danach.");
    }

    /// <summary>Sorgebeziehung im laufenden Vorgang, ohne Rechteprüfung und ohne Speichern.</summary>
    internal static async Task SorgeAsync(Datenbank db, Guid kindId, Guid personId, Sorgeart art, DateOnly ab, string? nachweis, Vorgang vorgang, CancellationToken abbruch)
    {
        var geboren = await db.Q<Personenkern>().Where(k => k.PersonId == kindId && k.ErsetztDurchId == null).OrderBy(k => k.GueltigVon).Select(k => (DateOnly?)k.Geburtsdatum).FirstOrDefaultAsync(abbruch);
        if (geboren is { } g && ab < g)
        {
            throw new FachlicherFehler("SORGE_VOR_GEBURT", $"Eine Sorgebeziehung beginnt frühestens mit der Geburt am {g:dd.MM.yyyy}.");
        }

        var b = await db.Q<Sorgebeziehung>().FirstOrDefaultAsync(s => s.KindId == kindId && s.PersonId == personId, abbruch);
        if (b is null)
        {
            b = new Sorgebeziehung { KindId = kindId, PersonId = personId };
            db.Add(b);
        }

        var bisher = await db.Q<Sorgebeziehungsversion>().Where(v => v.SorgebeziehungId == b.Id && v.ErsetztDurchId == null).ToListAsync(abbruch);
        db.Anwenden(Zeitachse.Setzen(bisher, new Sorgebeziehungsversion { SorgebeziehungId = b.Id, Art = art, Nachweis = string.IsNullOrWhiteSpace(nachweis) ? null : nachweis.Trim() },
            ab, null, vorgang, bisher.Count == 0 ? Erfassungsart.Ersterfassung : Erfassungsart.AenderungAbDatum));
    }

    public async Task<NaechsteSchritte> SorgeBeendenAsync(Guid sorgebeziehungId, DateOnly letzterTag, string? grund, CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        db.NeuBeginnen();
        var bisher = await db.Q<Sorgebeziehungsversion>().Where(v => v.SorgebeziehungId == sorgebeziehungId && v.ErsetztDurchId == null).ToListAsync(abbruch);
        if (!bisher.Any(v => v.GiltAm(letzterTag)))
        {
            throw new FachlicherFehler("NICHT_GUELTIG", "Am angegebenen Tag besteht diese Sorgebeziehung nicht.");
        }

        var vorgang = db.NeuerVorgang("Sorgebeziehung beendet", ausfuehrung, zeit, grund);
        db.Anwenden(Zeitachse.Setzen(bisher, null, letzterTag.AddDays(1), null, vorgang, Erfassungsart.AenderungAbDatum));
        var abw = await db.Q<Befugnisabweichung>().Where(a => a.SorgebeziehungId == sorgebeziehungId && a.ErsetztDurchId == null).ToListAsync(abbruch);
        foreach (var gruppe in abw.GroupBy(a => a.Befugnis).Where(g => g.Any(a => a.GueltigBis is null || a.GueltigBis > letzterTag.AddDays(1))))
        {
            db.Anwenden(Zeitachse.Setzen(gruppe, null, letzterTag.AddDays(1), null, vorgang, Erfassungsart.AenderungAbDatum));
        }

        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Sorgebeziehung endet mit dem {letzterTag:dd.MM.yyyy}.");
    }

    /// <summary>Weicht bei einer Befugnis vom Standard der Sorgeart ab; <c>null</c> = wieder Standard.</summary>
    public async Task<NaechsteSchritte> BefugnisSetzenAsync(Guid sorgebeziehungId, Befugnis befugnis, bool? erteilt, DateOnly ab, CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        db.NeuBeginnen();
        var version = await db.Gueltig<Sorgebeziehungsversion>(ab).FirstOrDefaultAsync(v => v.SorgebeziehungId == sorgebeziehungId, abbruch)
            ?? throw new FachlicherFehler("NICHT_GUELTIG", "Ab diesem Tag besteht die Sorgebeziehung nicht.");
        if (erteilt == Befugnisregel.Standard(version.Art, befugnis))
        {
            erteilt = null;   // gleich dem Standard: keine Abweichung speichern
        }

        var bisher = await db.Q<Befugnisabweichung>().Where(a => a.SorgebeziehungId == sorgebeziehungId && a.Befugnis == befugnis && a.ErsetztDurchId == null).ToListAsync(abbruch);
        if (erteilt is null && !bisher.Any(a => a.GueltigBis is null || a.GueltigBis > ab))
        {
            return NaechsteSchritte.Mit($"{Anzeige.Text(befugnis)} folgt schon dem Standard.");
        }

        var vorgang = db.NeuerVorgang("Befugnis geändert", ausfuehrung, zeit, $"{Anzeige.Text(befugnis)}: {(erteilt is null ? "Standard" : erteilt.Value ? "erteilt" : "entzogen")}");
        db.Anwenden(Zeitachse.Setzen(bisher, erteilt is { } e ? new Befugnisabweichung { SorgebeziehungId = sorgebeziehungId, Befugnis = befugnis, Erteilt = e } : null,
            ab, null, vorgang, Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"{Anzeige.Text(befugnis)} ab {ab:dd.MM.yyyy}: {(erteilt is null ? "wie üblich für diese Sorgeart" : erteilt.Value ? "erteilt" : "entzogen")}.");
    }

    /// <summary>Notfallkontakt, Abholberechtigte, Kontakt- oder Begleitperson eintragen oder ihre Reihenfolge ändern.</summary>
    public async Task<NaechsteSchritte> BezugSetzenAsync(Guid kindId, Guid personId, Bezugsfunktion funktion, int reihenfolge, DateOnly ab, CancellationToken abbruch = default)
    {
        await PruefenAsync(kindId, personId, abbruch);
        var bisher = await BezugAsync(kindId, personId, funktion, abbruch);
        db.Anwenden(Zeitachse.Setzen(bisher, new Bezugsperson { KindId = kindId, PersonId = personId, Funktion = funktion, Reihenfolge = Math.Clamp(reihenfolge, 1, 9) },
            ab, null, db.NeuerVorgang("Bezugsperson eingetragen", ausfuehrung, zeit, Anzeige.Text(funktion)), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"{Anzeige.Text(funktion)} ab {ab:dd.MM.yyyy} eingetragen.");
    }

    public async Task<NaechsteSchritte> BezugBeendenAsync(Guid kindId, Guid personId, Bezugsfunktion funktion, DateOnly letzterTag, CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        db.NeuBeginnen();
        var bisher = await BezugAsync(kindId, personId, funktion, abbruch);
        if (!bisher.Any(v => v.GiltAm(letzterTag)))
        {
            throw new FachlicherFehler("NICHT_GUELTIG", "Am angegebenen Tag ist diese Person nicht eingetragen.");
        }

        db.Anwenden(Zeitachse.Setzen(bisher, null, letzterTag.AddDays(1), null, db.NeuerVorgang("Bezugsperson beendet", ausfuehrung, zeit, Anzeige.Text(funktion)), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"{Anzeige.Text(funktion)} endet mit dem {letzterTag:dd.MM.yyyy}.");
    }

    /// <summary>Sperre gegen eine Person in Bezug auf ein Kind (gerichtlich oder behördlich); geht allen Befugnissen vor.</summary>
    public async Task<NaechsteSchritte> SperreSetzenAsync(Guid kindId, Guid gesperrt, Sperrart art, DateOnly ab, string? aktenzeichen, CancellationToken abbruch = default)
    {
        await PruefenAsync(kindId, gesperrt, abbruch);
        var bisher = await SperreAsync(kindId, gesperrt, art, abbruch);
        db.Anwenden(Zeitachse.Setzen(bisher, new Sperre { KindId = kindId, GesperrtePersonId = gesperrt, Art = art, Aktenzeichen = string.IsNullOrWhiteSpace(aktenzeichen) ? null : aktenzeichen.Trim() },
            ab, null, db.NeuerVorgang("Sperre eingetragen", ausfuehrung, zeit, Anzeige.Text(art)), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit(art == Sperrart.Abholverbot
            ? $"Abholverbot ab {ab:dd.MM.yyyy}: Diese Person darf das Kind nicht abholen; übrige Befugnisse bleiben."
            : $"{Anzeige.Text(art)} ab {ab:dd.MM.yyyy}: Diese Person bekommt keine Post und keine Auskunft mehr über das Kind.");
    }

    public async Task<NaechsteSchritte> SperreBeendenAsync(Guid kindId, Guid gesperrt, Sperrart art, DateOnly letzterTag, CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        db.NeuBeginnen();
        var bisher = await SperreAsync(kindId, gesperrt, art, abbruch);
        if (!bisher.Any(v => v.GiltAm(letzterTag)))
        {
            throw new FachlicherFehler("NICHT_GUELTIG", "Am angegebenen Tag besteht diese Sperre nicht.");
        }

        db.Anwenden(Zeitachse.Setzen(bisher, null, letzterTag.AddDays(1), null, db.NeuerVorgang("Sperre beendet", ausfuehrung, zeit, Anzeige.Text(art)), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"{Anzeige.Text(art)} endet mit dem {letzterTag:dd.MM.yyyy}.");
    }

    private async Task PruefenAsync(Guid kindId, Guid personId, CancellationToken abbruch)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        db.NeuBeginnen();
        if (kindId == personId)
        {
            throw new FachlicherFehler("DIESELBE_PERSON", "Eine Person kann nicht für sich selbst eingetragen werden.");
        }

        var bekannt = await db.Q<Person>().CountAsync(p => p.Id == kindId || p.Id == personId, abbruch);
        if (bekannt != 2)
        {
            throw new FachlicherFehler("PERSON_UNBEKANNT", "Diese Person gibt es nicht.");
        }
    }

    private Task<List<Bezugsperson>> BezugAsync(Guid kindId, Guid personId, Bezugsfunktion funktion, CancellationToken abbruch) =>
        db.Q<Bezugsperson>().Where(b => b.KindId == kindId && b.PersonId == personId && b.Funktion == funktion && b.ErsetztDurchId == null).ToListAsync(abbruch);

    private Task<List<Sperre>> SperreAsync(Guid kindId, Guid gesperrt, Sperrart art, CancellationToken abbruch) =>
        db.Q<Sperre>().Where(s => s.KindId == kindId && s.GesperrtePersonId == gesperrt && s.Art == art && s.ErsetztDurchId == null).ToListAsync(abbruch);

    private async Task<Dictionary<Guid, string>> NamenAsync(IReadOnlyCollection<Guid> personen, CancellationToken abbruch) =>
        (await db.Q<Personenname>().AsNoTracking().Where(n => personen.Contains(n.PersonId) && n.ErsetztDurchId == null).OrderByDescending(n => n.GueltigVon).ToListAsync(abbruch))
        .GroupBy(n => n.PersonId).ToDictionary(g => g.Key, g => g.First().Anzeigename);
}
