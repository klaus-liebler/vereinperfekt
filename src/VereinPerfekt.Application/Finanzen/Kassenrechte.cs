using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Finanzen;

/// <summary>
/// Wer an die Finanzen des Vereins darf. Nur Funktionen im Verein oder in einem Gremium zählen: Wer die Kasse einer Abteilung führt, sieht damit
/// nicht die Beiträge aller Mitglieder.
/// </summary>
internal static class Kassenrechte
{
    private static readonly Rolle[] Lesende = [Rolle.Kassenwart, Rolle.Vorstand, Rolle.Geschaeftsfuehrung];

    private static readonly Rolle[] Sponsoringrollen = [Rolle.Sponsoring, Rolle.Kassenwart, Rolle.Vorstand, Rolle.Geschaeftsfuehrung];

    private static readonly Rolle[] Freigebende = [Rolle.Kassenwart, Rolle.Vorstand, Rolle.Geschaeftsfuehrung];

    public static async Task<Freigabe> LesenAsync(Datenbank db, IAusfuehrung a, DateOnly heute, CancellationToken abbruch) =>
        (await RollenAsync(db, a, heute, abbruch)).Any(Lesende.Contains) ? Freigabe.Ja
            : Freigabe.Nein("KEINE_KASSE", "Die Finanzen des Vereins sehen nur Kasse, Vorstand und Geschäftsführung, die Kassenprüfung nur das freigegebene Jahr.", "Kassenwart/in, Vorstand");

    public static async Task<Freigabe> VorstandAsync(Datenbank db, IAusfuehrung a, DateOnly heute, CancellationToken abbruch) =>
        (await RollenAsync(db, a, heute, abbruch)).Any(r => r is Rolle.Vorstand or Rolle.Geschaeftsfuehrung) ? Freigabe.Ja
            : Freigabe.Nein("NICHT_VORSTAND", "Das machen Vorstand oder Geschäftsführung.", "Vorstand, Geschäftsführung");

    /// <summary>Vereinsshop: Sortiment, Bestand, Ausgabe und Verkauf am Stand.</summary>
    public static async Task<Freigabe> ShopAsync(Datenbank db, IAusfuehrung a, DateOnly heute, CancellationToken abbruch) =>
        (await RollenAsync(db, a, heute, abbruch)).Any(r => r is Rolle.Shop or Rolle.Kassenwart or Rolle.Vorstand or Rolle.Geschaeftsfuehrung) ? Freigabe.Ja
            : Freigabe.Nein("NICHT_SHOP", "Den Vereinsshop führen die Shopverantwortlichen, Kasse, Vorstand und Geschäftsführung.", "Vorstand");

    /// <summary>Sponsoren, Spendenaktionen und Fördermittel.</summary>
    public static async Task<Freigabe> SponsoringAsync(Datenbank db, IAusfuehrung a, DateOnly heute, CancellationToken abbruch) =>
        (await RollenAsync(db, a, heute, abbruch)).Any(Sponsoringrollen.Contains) ? Freigabe.Ja
            : Freigabe.Nein("NICHT_SPONSORING", "Um Sponsoren und Fördermittel kümmern sich das Sponsoringteam, Kasse, Vorstand und Geschäftsführung.", "Vorstand");

    public static IQueryable<Guid> Sponsoringteam(Datenbank db, DateOnly heute)
    {
        var einheiten = Vereinsweit(db, heute);
        return db.Gueltig<Funktion>(heute).Where(f => Sponsoringrollen.Contains(f.Rolle) && einheiten.Contains(f.EinheitId)).Select(f => f.PersonId).Distinct();
    }

    /// <summary>Übersicht der Kassenprüfungen und fertige Berichte, noch ohne Zahlen.</summary>
    public static async Task<Freigabe> PruefungenSehenAsync(Datenbank db, IAusfuehrung a, DateOnly heute, CancellationToken abbruch) =>
        (await RollenAsync(db, a, heute, abbruch)).Contains(Rolle.Kassenpruefung) ? Freigabe.Ja : await LesenAsync(db, a, heute, abbruch);

    /// <summary>Gewählt, die Prüfung des Jahres läuft, und niemand prüft die eigene Kassenführung.</summary>
    public static async Task<Freigabe> PruefenAsync(Datenbank db, IAusfuehrung a, DateOnly heute, int jahr, CancellationToken abbruch)
    {
        var rollen = await RollenAsync(db, a, heute, abbruch);
        return !rollen.Contains(Rolle.Kassenpruefung) ? Freigabe.Nein("NICHT_KASSENPRUEFUNG", "Das macht die gewählte Kassenprüfung.", "Kassenprüfung")
            : rollen.Any(Lesende.Contains) ? Freigabe.Nein("EIGENE_KASSE", "Wer Kasse, Vorstand oder Geschäftsführung ist, kann die Kasse nicht selbst prüfen.", "andere Person der Kassenprüfung")
            : await db.Q<Kassenpruefung>().AnyAsync(p => p.Jahr == jahr && p.BeendetDurchId == null, abbruch) ? Freigabe.Ja
            : Freigabe.Nein("PRUEFUNG_NICHT_OFFEN", $"Für das Jahr {jahr} läuft keine Kassenprüfung. Das Leserecht gilt von der Eröffnung bis zum Prüfbericht.", "Vorstand eröffnet die Prüfung",
                new("Kassenprüfung", "finanzen/pruefung"));
    }

    /// <summary>Leserecht auf ein Jahr. Zugriffe der Kassenprüfung stehen danach im Protokoll (FA-2201).</summary>
    public static async Task JahrLesenAsync(Datenbank db, IAusfuehrung a, TimeProvider zeit, int jahr, Guid? beleg, CancellationToken abbruch)
    {
        var heute = Vereinszeit.Heute(zeit);
        var rollen = await RollenAsync(db, a, heute, abbruch);
        if (rollen.Any(Lesende.Contains) || !rollen.Contains(Rolle.Kassenpruefung))
        {
            (await LesenAsync(db, a, heute, abbruch)).Sicherstellen();
            return;
        }

        (await PruefenAsync(db, a, heute, jahr, abbruch)).Sicherstellen();
        var zugriff = new Pruefzugriff { KassenpruefungId = await db.Q<Kassenpruefung>().Where(p => p.Jahr == jahr).Select(p => p.Id).SingleAsync(abbruch), BuchungsbelegId = beleg };
        zugriff.Durch(db.NeuerVorgang("Kassenprüfung: Zahlen oder Beleg geöffnet", a, zeit));
        db.Add(zugriff);
        await db.SaveChangesAsync(abbruch);
    }

    public static async Task<Freigabe> FuehrenAsync(Datenbank db, IAusfuehrung a, DateOnly heute, CancellationToken abbruch) =>
        (await RollenAsync(db, a, heute, abbruch)).Contains(Rolle.Kassenwart) ? Freigabe.Ja
            : Freigabe.Nein("NICHT_KASSENWART", "Das macht die Kasse des Vereins.", "Kassenwart/in");

    /// <summary>Zweites Augenpaar: wer freigeben darf und den Vorgang nicht selbst vorgelegt hat.</summary>
    public static async Task<Freigabe> FreigebenAsync(Datenbank db, IAusfuehrung a, DateOnly heute, Guid? vorgelegtVon, CancellationToken abbruch) =>
        !(await RollenAsync(db, a, heute, abbruch)).Any(Freigebende.Contains)
            ? Freigabe.Nein("NICHT_FREIGEBEND", "Freigeben dürfen nur Kasse, Vorstand und Geschäftsführung.", "Vorstand, Geschäftsführung")
            : a.PersonId == vorgelegtVon
                ? Freigabe.Nein("VIER_AUGEN", "Sie haben den Lauf selbst vorgelegt. Die Freigabe macht eine zweite Person.", "Vorstand, Geschäftsführung")
                : Freigabe.Ja;

    /// <summary>
    /// Welche Barkassen jemand sieht und führt: Die Kasse des Vereins führt alle, Vorstand und Geschäftsführung lesen alle, die Kassenführung einer Abteilung führt nur deren
    /// Barkassen samt denen ihrer Gruppen.
    /// </summary>
    public static async Task<Kassenbereich> BereichAsync(Datenbank db, IAusfuehrung a, DateOnly heute, CancellationToken abbruch)
    {
        var rollen = await RollenAsync(db, a, heute, abbruch);
        var eigene = a.PersonId is not { } person ? []
            : (await db.Gueltig<Funktion>(heute).Where(f => f.PersonId == person && f.Rolle == Rolle.Kassenfuehrung).Select(f => f.EinheitId).ToListAsync(abbruch)).ToHashSet();
        if (eigene.Count > 0)
        {
            var alle = await db.Gueltig<Einheitsangaben>(heute).Select(e => new { e.EinheitId, e.UebergeordneteEinheitId }).ToListAsync(abbruch);
            while (alle.Where(e => e.UebergeordneteEinheitId is { } o && eigene.Contains(o)).Select(e => e.EinheitId).ToList().Any(eigene.Add))
            {
            }
        }

        return new(rollen.Any(Lesende.Contains), rollen.Contains(Rolle.Kassenwart), eigene);
    }

    /// <summary>Wer diese Barkasse führen darf: die Kasse des Vereins und die Kassenführung ihrer Abteilung oder einer darüber.</summary>
    public static async Task<List<Guid>> FuehrendeAsync(Datenbank db, Guid? einheit, DateOnly heute, CancellationToken abbruch)
    {
        var eltern = await db.Gueltig<Einheitsangaben>(heute).ToDictionaryAsync(e => e.EinheitId, e => e.UebergeordneteEinheitId, abbruch);
        var oben = new HashSet<Guid>();
        for (var e = einheit; e is { } id && oben.Add(id); e = eltern.GetValueOrDefault(id))
        {
        }

        var verein = Vereinsweit(db, heute);
        return await db.Gueltig<Funktion>(heute).Where(f => (f.Rolle == Rolle.Kassenwart && verein.Contains(f.EinheitId)) || (f.Rolle == Rolle.Kassenfuehrung && oben.Contains(f.EinheitId)))
            .Select(f => f.PersonId).Distinct().ToListAsync(abbruch);
    }

    private static async Task<List<Rolle>> RollenAsync(Datenbank db, IAusfuehrung a, DateOnly heute, CancellationToken abbruch)
    {
        if (a.PersonId is not { } person)
        {
            return [];
        }

        var einheiten = Vereinsweit(db, heute);
        return await db.Gueltig<Funktion>(heute).Where(f => f.PersonId == person && einheiten.Contains(f.EinheitId)).Select(f => f.Rolle).ToListAsync(abbruch);
    }

    private static IQueryable<Guid> Vereinsweit(Datenbank db, DateOnly heute) =>
        db.Gueltig<Einheitsangaben>(heute).Where(e => e.Art == Einheitsart.Verein || e.Art == Einheitsart.Gremium).Select(e => e.EinheitId);
}

/// <param name="Lesen">Liest alle Barkassen.</param>
/// <param name="Fuehren">Führt alle Barkassen.</param>
/// <param name="Einheiten">Abteilungen und Gruppen, deren Barkassen die Person führt.</param>
internal sealed record Kassenbereich(bool Lesen, bool Fuehren, IReadOnlySet<Guid> Einheiten)
{
    public bool Fuehrt(Guid? einheit) => Fuehren || (einheit is { } e && Einheiten.Contains(e));

    public bool Sieht(Guid? einheit) => Lesen || Fuehrt(einheit);
}
