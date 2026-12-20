using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Regie;

namespace VereinPerfekt.Application.Regie;

/// <summary>Ordner auf dem Server mit Musikdateien, die zu groß für die Datenbank sind (FA-2611).</summary>
public interface IMedienordner
{
    /// <summary>Was an der Demo-Musik noch fehlt; null = alles da oder abgeschaltet.</summary>
    string? Hinweis { get; }

    /// <summary>Vollständiger Pfad einer vorhandenen Datei im Ordner, sonst null.</summary>
    string? Pfad(string datei);

    /// <summary>Fehlende Dateien bald noch einmal suchen.</summary>
    void Nachsehen();
}

/// <param name="Datei">Im Medienordner; sonst ist <paramref name="Inhalt"/> gesetzt.</param>
public sealed record Klangfund(Klangangaben Angaben, Klangformat Format, string? Datei, byte[]? Inhalt);

/// <summary>Nimmt Stücke aus Musikliste und Serverordner ins Angebot des Medienpults auf (FA-2611, FA-2612).</summary>
public sealed class MusikDienst(Datenbank db, TimeProvider zeit)
{
    /// <summary>
    /// Was schon einmal da war, kommt nicht wieder, auch wenn der Verein es entfernt hat. Eine später ergänzte Begleitdatei gilt, solange niemand die Angaben im Programm geändert hat.
    /// </summary>
    public async Task<int> UebernehmenAsync(IReadOnlyList<Klangfund> funde, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(funde);
        var bekannt = await db.Q<Klang>().Select(k => new { k.Id, k.Datei, k.Bezeichnung, k.Urheber, Offen = k.Lizenz == Musiklizenz.Ungeklaert && k.GeaendertDurchId == null && k.BeendetDurchId == null })
            .ToListAsync(abbruch);
        Vorgang? vorgang = null;
        Vorgang Einmal() => vorgang ??= db.AutomatikVorgang("Musik übernommen", "Musikliste und Medienordner des Servers", zeit);
        var zahl = 0;
        foreach (var f in funde)
        {
            var a = f.Angaben;
            var alt = bekannt.FirstOrDefault(k => f.Datei is not null ? k.Datei == f.Datei : k.Bezeichnung == a.Bezeichnung && k.Urheber == a.Urheber);
            if (alt is null)
            {
                var neu = new Klang { Format = f.Format, Datei = f.Datei, Inhalt = f.Inhalt };
                RegieDienst.Uebertragen(neu, a);
                neu.AngelegtVon(Einmal());
                db.Add(neu);
                zahl++;
            }
            else if (alt.Offen && a.Lizenz != Musiklizenz.Ungeklaert)
            {
                var k = await db.Q<Klang>().SingleAsync(x => x.Id == alt.Id, abbruch);
                RegieDienst.Uebertragen(k, a);
                k.GeaendertVon(Einmal());
                zahl++;
            }
        }

        if (zahl > 0)
        {
            await db.SaveChangesAsync(abbruch);
        }

        return zahl;
    }
}
