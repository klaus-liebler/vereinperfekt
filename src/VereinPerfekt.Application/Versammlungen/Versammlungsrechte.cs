using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;

namespace VereinPerfekt.Application.Versammlungen;

/// <summary>Mitglied der tagenden Einheit; <paramref name="Hindernis"/> nennt, warum jemand kein Stimmrecht hat.</summary>
internal sealed record Teilnahmeberechtigt(Guid PersonId, string? Hindernis)
{
    public bool Stimmrecht => Hindernis is null;
}

/// <summary>Wer zu einer Versammlung gehört, wer stimmen und wer sie vorbereiten darf. Eine Stelle für Einladung, Check-in und Abstimmung.</summary>
internal static class Versammlungsrechte
{
    private static readonly Rolle[] Gruppenleitend = [Rolle.Abteilungsleitung, Rolle.Jugendleitung, Rolle.Uebungsleitung];

    private static readonly Rolle[] Verwaltend = [Rolle.Vorstand, Rolle.Geschaeftsfuehrung];

    /// <summary>Im Verein und in Gremien Vorstand und Geschäftsführung, in einer Abteilung auch deren Leitung.</summary>
    public static async Task<Freigabe> VorbereitenAsync(Datenbank db, IAusfuehrung a, DateOnly heute, Guid einheitId, CancellationToken abbruch)
    {
        if (a.PersonId is not { } ich)
        {
            return Freigabe.Nein("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
        }

        var leitend = await EinheitenAsync(db, ich, heute, abbruch);
        return leitend is null || leitend.Contains(einheitId) ? Freigabe.Ja
            : Freigabe.Nein("NICHT_EINBERUFEN", "Versammlungen bereiten Vorstand und Geschäftsführung vor, in einer Abteilung auch die Abteilungsleitung.", "Vorstand, Geschäftsführung");
    }

    /// <summary>Einheiten, für die jemand einberufen darf, bei einer Abteilungsleitung samt allem darunter; <c>null</c> = alle.</summary>
    public static async Task<HashSet<Guid>?> EinheitenAsync(Datenbank db, Guid person, DateOnly heute, CancellationToken abbruch)
    {
        var funktionen = await db.Gueltig<Funktion>(heute).Where(f => f.PersonId == person).ToListAsync(abbruch);
        if (funktionen.Any(f => Verwaltend.Contains(f.Rolle)))
        {
            return null;
        }

        var geleitet = funktionen.Where(f => f.Rolle == Rolle.Abteilungsleitung).Select(f => f.EinheitId).ToList();
        if (geleitet.Count == 0)
        {
            return [];
        }

        var eltern = await db.Gueltig<Einheitsangaben>(heute).ToDictionaryAsync(e => e.EinheitId, e => e.UebergeordneteEinheitId, abbruch);
        return eltern.Keys.Where(e => geleitet.Any(g => Domain.Termine.Terminplan.Gehoert(e, g, eltern))).Concat(geleitet).ToHashSet();
    }

    /// <summary>
    /// Einheiten, in denen jemand für die anderen handelt (Dateien ablegen, Umfragen starten): die Leitung, im Gremium jedes Mitglied; <c>null</c> = alle (Vorstand, Geschäftsführung).
    /// </summary>
    public static async Task<HashSet<Guid>?> HandelndAsync(Datenbank db, Guid person, DateOnly heute, CancellationToken abbruch)
    {
        if (await EinheitenAsync(db, person, heute, abbruch) is not { } leitet)
        {
            return null;
        }

        leitet.UnionWith(await (from f in db.Gueltig<Funktion>(heute)
                                join e in db.Gueltig<Einheitsangaben>(heute) on f.EinheitId equals e.EinheitId
                                where f.PersonId == person && (Gruppenleitend.Contains(f.Rolle) || (e.Art == Einheitsart.Gremium && f.Rolle != Rolle.Kassenpruefung))
                                select f.EinheitId).ToListAsync(abbruch));
        return leitet;
    }

    /// <summary>Regeln für Versammlungen der Einheit: Ein Gremium hat eigene, Abteilungen richten sich nach dem Verein.</summary>
    public static async Task<Satzungsregeln> RegelnAsync(Datenbank db, Guid einheitId, DateOnly tag, CancellationToken abbruch)
    {
        var gremium = await db.Gueltig<Einheitsangaben>(tag).AnyAsync(e => e.EinheitId == einheitId && e.Art == Einheitsart.Gremium, abbruch);
        return new(await (from r in db.Gueltig<Satzungsregel>(tag)
                          join e in db.Gueltig<Einheitsangaben>(tag) on r.EinheitId equals e.EinheitId
                          where gremium ? r.EinheitId == einheitId : e.Art == Einheitsart.Verein
                          select r).ToDictionaryAsync(r => r.Art, r => new Regelwert(r.Wert, r.Fundstelle, true), abbruch), gremium);
    }

    /// <summary>
    /// Mitglieder der Einheit am Tag. In einem Gremium sind es die Personen mit einer Funktion darin (ohne Kassenprüfung), alle mit Stimme; sonst
    /// entscheiden Alter (Vereinsprofil) und Art der Mitgliedschaft (Satzung).
    /// </summary>
    public static async Task<List<Teilnahmeberechtigt>> MitgliederAsync(Datenbank db, Guid einheitId, DateOnly tag, CancellationToken abbruch)
    {
        if (await db.Gueltig<Einheitsangaben>(tag).AnyAsync(e => e.EinheitId == einheitId && e.Art == Einheitsart.Gremium, abbruch))
        {
            return (await db.Gueltig<Funktion>(tag).Where(f => f.EinheitId == einheitId && f.Rolle != Rolle.Kassenpruefung).Select(f => f.PersonId).Distinct().ToListAsync(abbruch))
                .Select(p => new Teilnahmeberechtigt(p, null)).ToList();
        }

        var regeln = await RegelnAsync(db, einheitId, tag, abbruch);
        var ab = (await Verein.VereinsprofilDienst.ProfilAsync(db, tag, abbruch)).StimmrechtAb;
        var mitglieder = await db.Gueltig<Mitgliedschaft>(tag).Where(m => m.EinheitId == einheitId).Select(m => new { m.PersonId, m.Status }).ToListAsync(abbruch);
        var ids = mitglieder.Select(m => m.PersonId).ToList();
        var geburt = await db.Gueltig<Personenkern>(tag).Where(k => ids.Contains(k.PersonId)).ToDictionaryAsync(k => k.PersonId, k => (DateOnly?)k.Geburtsdatum, abbruch);
        return mitglieder.Select(m => new Teilnahmeberechtigt(m.PersonId,
            geburt.GetValueOrDefault(m.PersonId) is not { } g || g.AddYears(ab) > tag ? $"noch keine {ab} Jahre alt oder Geburtsdatum unbekannt"
            : regeln.Stimmrecht(m.Status) ? null : $"Mitgliedschaft „{Anzeige.Text(m.Status)}“ ohne Stimmrecht")).ToList();
    }

    /// <summary>Einheiten, zu deren Versammlungen jemand gehört, selbst oder als Vertretung eines Mitglieds.</summary>
    public static async Task<HashSet<Guid>> MeineEinheitenAsync(Datenbank db, Guid person, DateOnly heute, CancellationToken abbruch)
    {
        var fuer = (await Familienrechte.VertretungenAsync(db, heute, s => s.PersonId == person, abbruch)).Where(v => v.Befugnisse.Contains(Befugnis.Zustellung)).Select(v => v.KindId).Append(person).ToList();
        var einheiten = (await db.Gueltig<Mitgliedschaft>(heute).Where(m => fuer.Contains(m.PersonId)).Select(m => m.EinheitId).ToListAsync(abbruch)).ToHashSet();
        einheiten.UnionWith(await (from f in db.Gueltig<Funktion>(heute)
                                   join e in db.Gueltig<Einheitsangaben>(heute) on f.EinheitId equals e.EinheitId
                                   where f.PersonId == person && e.Art == Einheitsart.Gremium && f.Rolle != Rolle.Kassenpruefung
                                   select f.EinheitId).ToListAsync(abbruch));
        return einheiten;
    }

    /// <summary>Wirft, wenn jemand die Versammlung nicht sehen darf; sonst die Freigabe zum Vorbereiten. Mitglieder sehen sie ab der Einladung.</summary>
    public static async Task<Freigabe> SehenAsync(Datenbank db, IAusfuehrung a, DateOnly heute, Guid versammlungId, Guid einheitId, CancellationToken abbruch)
    {
        var vorbereiten = await VorbereitenAsync(db, a, heute, einheitId, abbruch);
        if (!vorbereiten.Erlaubt && !(a.PersonId is { } ich && await db.Q<Versammlungseinladung>().AnyAsync(e => e.VersammlungId == versammlungId, abbruch)
                && (await MeineEinheitenAsync(db, ich, heute, abbruch)).Contains(einheitId)))
        {
            throw new FachlicherFehler("KEINE_VERSAMMLUNG", "Diese Versammlung sehen nur die eingeladenen Mitglieder.");
        }

        return vorbereiten;
    }

    public static Task<Dictionary<Guid, string>> NamenAsync(Datenbank db, DateOnly heute, IReadOnlyCollection<Guid> personen, CancellationToken abbruch) =>
        Personenverbleib.NamenAsync(db, heute, personen, abbruch);

    /// <summary>
    /// Wer Post für die Mitglieder bekommt: Volljährige und Stimmberechtigte selbst, bei Minderjährigen und rechtlicher Betreuung auch die
    /// Zustellberechtigten.
    /// </summary>
    public static async Task<List<(Guid Person, Guid Fuer)>> EmpfaengerAsync(Datenbank db, IReadOnlyCollection<Teilnahmeberechtigt> berechtigte, DateOnly heute, CancellationToken abbruch)
    {
        var mitglieder = berechtigte.Select(b => b.PersonId).ToList();
        var stimme = berechtigte.Where(b => b.Stimmrecht).Select(b => b.PersonId).ToHashSet();
        var volljaehrig = await Familienrechte.VolljaehrigeAsync(db, heute, mitglieder, abbruch);
        var vertretende = await Familienrechte.ZustellberechtigteAsync(db, heute, mitglieder, abbruch);
        return mitglieder.SelectMany(m => vertretende[m].Concat(volljaehrig.Contains(m) || stimme.Contains(m) || !vertretende[m].Any() ? [m] : []).Select(p => (p, m))).Distinct().ToList();
    }
}
