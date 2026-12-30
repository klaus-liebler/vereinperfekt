using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Teilhabe;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Teilhabe;

namespace VereinPerfekt.Infrastructure.Schutz;

/// <summary>
/// Passen die Hauptschlüssel zu den Daten? Ein falscher Schlüsselordner fiele sonst erst auf, wenn jemand ein Teilhabeprofil öffnet, und bis dahin
/// entstünden neue Angaben mit einem anderen Schlüssel. Hält nichts auf: Sind die Schlüssel wirklich verloren, muss der Rest weiterlaufen.
/// </summary>
public static class Schluesselprobe
{
    public const string Hinweis = "ACHTUNG: Die Schlüssel passen nicht zu den geschützten Angaben (Teilhabe, Feld-Links). Schlüsselordner prüfen (Speicher:Schluessel)";

    public static async Task<bool> PasstAsync(Datenbank db, IFeldschutz schutz, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (schutz is not Feldschutz feldschutz)
        {
            return true;
        }

        var anfaenge = await db.Q<Teilhabeangabe>().Select(a => a.Geheimtext.Substring(0, Feldschutz.Anfang))
            .Union(db.Q<Notfallplan>().Select(p => p.Geheimtext.Substring(0, Feldschutz.Anfang)))
            .Union(db.Q<Zugangslink>().Where(l => l.CodeGeschuetzt != null).Select(l => l.CodeGeschuetzt!.Substring(0, Feldschutz.Anfang)))
            .ToListAsync(abbruch);
        return anfaenge.TrueForAll(feldschutz.Kennt);
    }
}
