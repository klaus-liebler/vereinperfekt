using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Application.Kern;

/// <summary>Fotos speichern und lesen. Ohne Rechteprüfung: Wer ein Bild sehen darf, weiß der Dienst, zu dessen Zeile es gehört.</summary>
internal static class Bilder
{
    /// <summary>Legt das Foto ohne Standort und Gerätedaten an (noch nicht gespeichert); ohne Inhalt gibt es keines mehr.</summary>
    public static Guid? Neu(Datenbank db, Vorgang vorgang, byte[]? inhalt, string? alternativtext)
    {
        if (inhalt is null)
        {
            return null;
        }

        if (inhalt.Length > Bild.HoechstensBytes || CorePerfect.Ressourcen.Fotos.Bereinigen(inhalt) is not { } sauber)
        {
            throw new FachlicherFehler("BILD", $"Bitte ein Foto als JPG oder PNG mit höchstens {Bild.HoechstensBytes / 1024 / 1024} MB.");
        }

        var bild = new Bild { Alternativtext = VersammlungsDienst.Kurz(alternativtext, "Bitte beschreiben, was auf dem Bild zu sehen ist"), Format = Dateiformate.Erkennen(inhalt)!.Value, Inhalt = sauber };
        bild.AngelegtVon(vorgang);
        db.Add(bild);
        return bild.Id;
    }

    /// <summary>Löscht das abgelöste Foto, nachdem niemand mehr darauf verweist.</summary>
    public static Task LoeschenAsync(Datenbank db, Guid? bild, CancellationToken abbruch) =>
        bild is { } id ? db.Q<Bild>().Where(b => b.Id == id).ExecuteDeleteAsync(abbruch) : Task.CompletedTask;

    public static async Task<(Dateiformat Format, byte[] Inhalt)?> LadenAsync(Datenbank db, Guid id, CancellationToken abbruch) =>
        await db.Q<Bild>().AsNoTracking().FirstOrDefaultAsync(b => b.Id == id, abbruch) is { } bild ? (bild.Format, bild.Inhalt) : null;

    /// <summary>Alternativtexte, ohne die Bilder selbst zu laden.</summary>
    public static Task<Dictionary<Guid, string>> TexteAsync(Datenbank db, IEnumerable<Guid?> bilder, CancellationToken abbruch)
    {
        var ids = bilder.OfType<Guid>().ToList();
        return db.Q<Bild>().Where(b => ids.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => b.Alternativtext, abbruch);
    }
}
