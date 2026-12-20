using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Kern;

public sealed record Postanschrift(string Strasse, string Postleitzahl, string Ort);

/// <summary>Briefkopf des Vereins und Anschriften von Personen, für alle Schreiben gleich.</summary>
internal static class Briefe
{
    public static async Task<(IReadOnlyList<string> Absender, string Ort)> BriefkopfAsync(Datenbank db, DateOnly heute, CancellationToken abbruch)
    {
        var a = await db.Gueltig<Vereinsanschrift>(heute).FirstOrDefaultAsync(abbruch)
                ?? throw new FachlicherFehler("VEREINSANSCHRIFT_FEHLT", "Bitte zuerst die Anschrift des Vereins eintragen.", abhilfe: new("Angaben zu Spenden", "finanzen/spenden/angaben"));
        return ([await VereinsprofilDienst.VereinsnameAsync(db, heute, abbruch), $"{a.Strasse}, {a.Postleitzahl} {a.Ort}"], a.Ort);
    }

    /// <summary>Anschrift je Person, bei mehreren die Hauptwohnung. Wer fehlt, hat keine.</summary>
    public static async Task<Dictionary<Guid, Postanschrift>> AnschriftenAsync(Datenbank db, DateOnly heute, IReadOnlyCollection<Guid> personen, CancellationToken abbruch)
    {
        var wohnungen = await (from h in db.Gueltig<Haushaltsmitgliedschaft>(heute)
                               join a in db.Gueltig<Anschrift>(heute) on h.HaushaltId equals a.HaushaltId
                               where personen.Contains(h.PersonId)
                               select new { h.PersonId, h.Hauptwohnung, a.Strasse, a.Postleitzahl, a.Ort }).ToListAsync(abbruch);
        return wohnungen.GroupBy(w => w.PersonId).ToDictionary(g => g.Key, g => g.OrderByDescending(w => w.Hauptwohnung).Select(w => new Postanschrift(w.Strasse, w.Postleitzahl, w.Ort)).First());
    }
}
