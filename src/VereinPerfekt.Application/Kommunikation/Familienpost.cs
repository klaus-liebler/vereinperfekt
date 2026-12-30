using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Versammlungen;

namespace VereinPerfekt.Application.Kommunikation;

/// <summary>Mail und Mitteilung an Personen, bei Minderjährigen und rechtlicher Betreuung an die Zustellberechtigten. Speichert nicht selbst.</summary>
internal static class Familienpost
{
    /// <returns>Erreichte Personen.</returns>
    public static async Task<int> AnAsync(Datenbank db, Postausgang postausgang, Vorgang vorgang, DateOnly heute, IReadOnlyCollection<Guid> personen, string link, string betreff, string text, string anlass, CancellationToken abbruch) =>
        (await ZustellenAsync(db, postausgang, vorgang, heute, personen, link, betreff, text, anlass, abbruch)).Erreicht;

    /// <param name="zusatz">Persönlicher Schluss der Mail, z. B. mit einem Link nur für diese Person.</param>
    /// <returns>Erreichte Personen und die Angeschriebenen, für die niemand erreichbar ist.</returns>
    public static async Task<(int Erreicht, IReadOnlyList<Guid> Nicht)> ZustellenAsync(Datenbank db, Postausgang postausgang, Vorgang vorgang, DateOnly heute, IReadOnlyCollection<Guid> personen, string link, string betreff, string text, string anlass, CancellationToken abbruch, Func<Guid, string>? zusatz = null)
    {
        if (personen.Count == 0)
        {
            return (0, []);
        }

        var paare = await Versammlungsrechte.EmpfaengerAsync(db, personen.Select(p => new Teilnahmeberechtigt(p, "ohne Stimme")).ToList(), heute, abbruch);
        var an = paare.Select(e => e.Person).Distinct().ToList();
        var erreicht = (await postausgang.PushEinstellenAsync(vorgang, an, betreff, "Einzelheiten stehen in VereinPerfekt.", link, anlass, abbruch)).ToHashSet();
        foreach (var (person, mail) in await postausgang.MailadressenAsync(an, abbruch))
        {
            postausgang.Einstellen(vorgang, person, Zustellweg.Mail, mail, betreff, $"Guten Tag,\n\n{text}{zusatz?.Invoke(person)}", anlass);
            erreicht.Add(person);
        }

        return (erreicht.Count, personen.Except(paare.Where(p => erreicht.Contains(p.Person)).Select(p => p.Fuer)).ToList());
    }
}
