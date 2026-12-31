using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Turniere;

/// <summary>Meldung eines Mitglieds zu einem Einzelturnier, wie sie die Person oder ihre Eltern sehen.</summary>
/// <param name="Einwilligen">Ob ich einwilligen darf, sonst wer es darf.</param>
/// <param name="Ich">Als wer ich einwillige.</param>
public sealed record Einzelmeldung(Guid MannschaftId, string Person, bool Selbst, string Turnier, DateOnly Datum, string Ort, int Startnummer, Einwilligende? Freigabe, Freigabe Einwilligen, Einwilligende Ich);

/// <summary>
/// Mitglieder im Einzelturnier (FA-912): Die Turnierleitung meldet sie aus der Mitgliederliste, dann entscheiden die Person oder ihre Eltern in der App selbst, ob der Name
/// öffentlich erscheint. Der Widerruf wirkt sofort auf Live-Seite, Monitor und Ergebnisse.
/// </summary>
public sealed class EinzelmeldeDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, TurnierDienst turniere, Postausgang post, Turnierereignisse ereignisse)
{
    public const string Seite = "turniere/namen";

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    private Guid Angemeldet() => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    /// <summary>Mitglieder der ausrichtenden Einheit, die noch nicht gemeldet sind; leer beim Mannschaftsturnier.</summary>
    public async Task<IReadOnlyList<Personenwahl>> KandidatenAsync(Guid turnierId, CancellationToken abbruch = default)
    {
        (await turniere.DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        var (t, v) = await turniere.LadenAsync(turnierId, abbruch: abbruch);
        if (!t.Einzelturnier)
        {
            return [];
        }

        var schon = await db.Q<Turniermannschaft>().Where(m => m.TurnierId == turnierId && m.BeendetDurchId == null && m.PersonId != null).Select(m => m.PersonId!.Value).ToListAsync(abbruch);
        var mitglieder = db.Gueltig<Mitgliedschaft>(Heute).Where(m => m.EinheitId == v.EinheitId).Select(m => m.PersonId);
        var namen = await db.Gueltig<Personenname>(Heute).AsNoTracking().Where(n => mitglieder.Contains(n.PersonId) && !schon.Contains(n.PersonId)).ToListAsync(abbruch);
        var ids = namen.Select(n => n.PersonId).ToList();
        var geboren = await db.Gueltig<Personenkern>(Heute).Where(k => ids.Contains(k.PersonId)).ToDictionaryAsync(k => k.PersonId, k => k.Geburtsdatum.Year, abbruch);
        return [.. namen.Select(n => new Personenwahl(n.PersonId, $"{n.Nachname}, {n.Rufname ?? n.Vorname}{(geboren.TryGetValue(n.PersonId, out var j) ? $" ({j})" : "")}"))
            .OrderBy(p => p.Name, StringComparer.CurrentCulture)];
    }

    /// <summary>Meldet ein Mitglied; der Name bleibt verborgen, bis die Person oder ihre Eltern einwilligen.</summary>
    public async Task<NaechsteSchritte> MeldenAsync(Guid turnierId, Guid personId, string? bemerkung, CancellationToken abbruch = default)
    {
        (await turniere.DarfMeldenAsync(turnierId, abbruch)).Sicherstellen();
        await PruefenAsync(turnierId, personId, abbruch);
        db.NeuBeginnen();
        var (t, v) = await turniere.LadenAsync(turnierId, abbruch: abbruch);
        var vorgang = db.NeuerVorgang("Mitglied gemeldet", ausfuehrung, zeit);
        var m = new Turniermannschaft
        {
            TurnierId = turnierId, PersonId = personId, Name = await NameAsync(personId, abbruch), EinheitId = v.EinheitId, Bemerkung = string.IsNullOrWhiteSpace(bemerkung) ? null : bemerkung.Trim(),
            Setzplatz = TurnierDienst.NaechsterSetzplatz(await db.Q<Turniermannschaft>().AsNoTracking().Where(x => x.TurnierId == turnierId).ToListAsync(abbruch)),
        };
        m.AngelegtVon(vorgang);
        db.Add(m);
        var erreicht = await FragenAsync(vorgang, t, v, m, abbruch);
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(turnierId);
        return NaechsteSchritte.Mit($"„{m.Name}“ ist gemeldet ({Namensregeln.Startnummer(m.Setzplatz)}). {Hinweis(erreicht)}");
    }

    /// <summary>Verknüpft eine schon von Hand eingetragene Meldung mit einem Mitglied, auch nach der Auslosung.</summary>
    public async Task<NaechsteSchritte> ZuordnenAsync(Guid mannschaftId, Guid personId, CancellationToken abbruch = default)
    {
        var turnierId = await db.Q<Turniermannschaft>().Where(x => x.Id == mannschaftId && x.BeendetDurchId == null).Select(x => (Guid?)x.TurnierId).FirstOrDefaultAsync(abbruch) ?? throw Unbekannt();
        (await turniere.DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        await PruefenAsync(turnierId, personId, abbruch);
        db.NeuBeginnen();
        var m = await db.Q<Turniermannschaft>().SingleAsync(x => x.Id == mannschaftId, abbruch);
        if (m.OrganisationId is not null)
        {
            throw new FachlicherFehler("FREMDER_VEREIN", "Diese Person hat ein anderer Verein gemeldet; über ihren Namen entscheidet sie dort.");
        }

        var (t, v) = await turniere.LadenAsync(turnierId, abbruch: abbruch);
        var vorgang = db.NeuerVorgang("Meldung einem Mitglied zugeordnet", ausfuehrung, zeit);
        (m.PersonId, m.EinheitId, m.Name) = (personId, v.EinheitId, await NameAsync(personId, abbruch));
        m.GeaendertVon(vorgang);
        var frei = (await TurnierDienst.NamensfreigabenAsync(db, [m.Id], abbruch)).GetValueOrDefault(m.Id) is not null;
        var erreicht = frei || await FragenAsync(vorgang, t, v, m, abbruch);
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(turnierId);
        return NaechsteSchritte.Mit($"{Namensregeln.Startnummer(m.Setzplatz)} gehört jetzt zu {m.Name}. " + (frei ? "Die Einwilligung bleibt bestehen und lässt sich in der App widerrufen." : Hinweis(erreicht)));
    }

    /// <summary>Meldungen für mich und alle, für die ich einwilligen darf; das neueste Turnier zuerst.</summary>
    public async Task<IReadOnlyList<Einzelmeldung>> MeineAsync(CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var vertreten = await VertreteneAsync(ich, abbruch);
        var personen = vertreten.Append(ich).ToList();
        var zeilen = await (from m in db.Q<Turniermannschaft>().AsNoTracking()
                            join t in db.Q<Turnier>().AsNoTracking() on m.TurnierId equals t.Id
                            join v in db.Q<Veranstaltung>().AsNoTracking() on t.VeranstaltungId equals v.Id
                            where m.PersonId != null && personen.Contains(m.PersonId.Value) && m.BeendetDurchId == null && t.Einzelturnier && v.BeendetDurchId == null
                            select new { m, t, v }).ToListAsync(abbruch);
        var freigaben = await TurnierDienst.NamensfreigabenAsync(db, zeilen.Select(z => z.m.Id).ToList(), abbruch);
        var volljaehrig = await Familienrechte.VolljaehrigeAsync(db, Heute, personen, abbruch);
        return zeilen.OrderByDescending(z => z.v.Tag(z.t)).ThenBy(z => z.m.Name, StringComparer.CurrentCulture).Select(z =>
        {
            var person = z.m.PersonId!.Value;
            var selbst = person == ich;
            return new Einzelmeldung(z.m.Id, z.m.Name, selbst, TurnierDienst.Turniername(z.v, z.t), z.v.Tag(z.t), z.v.OrtVon(z.t), z.m.Setzplatz, freigaben.GetValueOrDefault(z.m.Id), Darf(selbst, volljaehrig.Contains(person)),
                selbst ? Einwilligende.Selbst : Einwilligende.Vertretung);
        }).ToList();
    }

    /// <summary>Einwilligen oder widerrufen. Widerrufen darf auch ein minderjähriges Kind selbst.</summary>
    public async Task<NaechsteSchritte> EntscheidenAsync(Guid mannschaftId, bool oeffentlich, CancellationToken abbruch = default)
    {
        var meine = (await MeineAsync(abbruch)).FirstOrDefault(m => m.MannschaftId == mannschaftId) ?? throw Unbekannt();
        if (oeffentlich == meine.Freigabe is not null)
        {
            return NaechsteSchritte.Mit("Das ist schon so eingestellt.");
        }

        if (oeffentlich)
        {
            meine.Einwilligen.Sicherstellen();
        }

        db.NeuBeginnen();
        var m = await db.Q<Turniermannschaft>().AsNoTracking().SingleAsync(x => x.Id == mannschaftId, abbruch);
        var (t, v) = await turniere.LadenAsync(m.TurnierId, abbruch: abbruch);
        TurnierDienst.Namensfreigeben(db, t, v.Tag(t).Year, m.Id, oeffentlich ? meine.Ich : null, db.NeuerVorgang(oeffentlich ? "Namensfreigabe erteilt" : "Namensfreigabe widerrufen", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(t.Id);
        return NaechsteSchritte.Mit(TurnierDienst.Freigabetext(m, oeffentlich ? meine.Ich : null));
    }

    private static Freigabe Darf(bool selbst, bool volljaehrig) => !selbst || volljaehrig ? Freigabe.Ja
        : Freigabe.Nein("NUR_ELTERN", "Einwilligen können nur deine Eltern. Zurücknehmen kannst du es immer selbst.");

    private async Task<List<Guid>> VertreteneAsync(Guid ich, CancellationToken abbruch) =>
        (await Familienrechte.VertretungenAsync(db, Heute, s => s.PersonId == ich, abbruch)).Where(v => v.Befugnisse.Contains(Befugnis.Einwilligung)).Select(v => v.KindId).Distinct().ToList();

    private async Task PruefenAsync(Guid turnierId, Guid personId, CancellationToken abbruch)
    {
        if (!await db.Q<Turnier>().AnyAsync(t => t.Id == turnierId && t.Einzelturnier, abbruch))
        {
            throw new FachlicherFehler("KEIN_EINZELTURNIER", "Mitglieder lassen sich nur bei Einzelturnieren einzeln melden.");
        }

        if (await db.Q<Turniermannschaft>().AnyAsync(m => m.TurnierId == turnierId && m.PersonId == personId && m.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("DOPPELT", "Diese Person ist schon gemeldet.");
        }

        if ((await KandidatenAsync(turnierId, abbruch)).All(k => k.Id != personId))
        {
            throw new FachlicherFehler("KEIN_MITGLIED", "Zur Auswahl stehen die Mitglieder der ausrichtenden Abteilung oder Gruppe. Andere melden Sie bitte mit Namen.");
        }
    }

    private async Task<string> NameAsync(Guid person, CancellationToken abbruch) =>
        await db.Gueltig<Personenname>(Heute).Where(n => n.PersonId == person).Select(n => (n.Rufname ?? n.Vorname) + " " + n.Nachname).FirstAsync(abbruch);

    private async Task<bool> FragenAsync(Vorgang vorgang, Turnier t, Veranstaltung v, Turniermannschaft m, CancellationToken abbruch)
    {
        var turnier = TurnierDienst.Turniername(v, t);
        return await Familienpost.AnAsync(db, post, vorgang, Heute, [m.PersonId!.Value], Seite, $"Gemeldet: {turnier}",
            $"{m.Name} ist zum Turnier „{turnier}“ am {v.Tag(t):dd.MM.yyyy} ({v.OrtVon(t)}) gemeldet, mit der Startnummer {m.Setzplatz}.\n\nÖffentlich steht bisher nur die Startnummer. Ob auch der Name zu sehen sein darf, entscheiden Sie in VereinPerfekt "
            + "unter „Turniere“, „Name öffentlich?“. Das ist freiwillig und lässt sich jederzeit zurücknehmen. Bei Minderjährigen entscheiden die Eltern.", "Turnier", abbruch) > 0;
    }

    private static string Hinweis(bool erreicht) => "Öffentlich steht nur die Startnummer, bis die Person oder ihre Eltern in der App einwilligen. "
        + (erreicht ? "Sie sind darüber benachrichtigt." : "Erreichbar ist dafür niemand; bitte sprechen Sie sie an.");

    private static FachlicherFehler Unbekannt() => new("UNBEKANNT", "Diese Meldung gibt es nicht.");
}
