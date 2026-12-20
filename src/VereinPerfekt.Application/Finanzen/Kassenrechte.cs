using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Finanzen;

/// <summary>
/// Wer an die Finanzen des Vereins darf. Nur Funktionen im Verein oder in einem Gremium zählen: Wer die Kasse einer Abteilung führt, sieht damit
/// nicht die Beiträge aller Mitglieder.
/// </summary>
internal static class Kassenrechte
{
    private static readonly Rolle[] Lesende = [Rolle.Kassenwart, Rolle.Vorstand, Rolle.Geschaeftsfuehrung, Rolle.Kassenpruefung];

    private static readonly Rolle[] Freigebende = [Rolle.Kassenwart, Rolle.Vorstand, Rolle.Geschaeftsfuehrung];

    public static async Task<Freigabe> LesenAsync(Datenbank db, IAusfuehrung a, DateOnly heute, CancellationToken abbruch) =>
        (await RollenAsync(db, a, heute, abbruch)).Any(Lesende.Contains) ? Freigabe.Ja
            : Freigabe.Nein("KEINE_KASSE", "Die Finanzen des Vereins sehen nur Kasse, Vorstand, Geschäftsführung und Kassenprüfung.", "Kassenwart/in, Vorstand");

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

    private static async Task<List<Rolle>> RollenAsync(Datenbank db, IAusfuehrung a, DateOnly heute, CancellationToken abbruch)
    {
        if (a.PersonId is not { } person)
        {
            return [];
        }

        var einheiten = db.Gueltig<Einheitsangaben>(heute).Where(e => e.Art == Einheitsart.Verein || e.Art == Einheitsart.Gremium).Select(e => e.EinheitId);
        return await db.Gueltig<Funktion>(heute).Where(f => f.PersonId == person && einheiten.Contains(f.EinheitId)).Select(f => f.Rolle).ToListAsync(abbruch);
    }
}
