using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Application.Finanzen;

/// <summary>Festgeschriebene Jahre (FA-2204). Unter der Sperre des Zahlungsverkehrs rufen, sonst könnte das Jahr währenddessen abgeschlossen werden.</summary>
internal static class Jahresschluss
{
    /// <summary>Letztes abgeschlossenes Jahr; alle früheren sind damit auch zu.</summary>
    public static Task<int?> LetztesAsync(Datenbank db, CancellationToken abbruch) => db.Q<Jahresabschluss>().MaxAsync(j => (int?)j.Jahr, abbruch);

    /// <summary>Für Tage, die jemand eingibt.</summary>
    public static async Task SicherstellenAsync(Datenbank db, DateOnly tag, CancellationToken abbruch)
    {
        if (await LetztesAsync(db, abbruch) is { } zu && tag.Year <= zu)
        {
            throw new FachlicherFehler("JAHR_ABGESCHLOSSEN", $"Das Jahr {tag.Year} ist abgeschlossen. Bitte mit einem Tag ab dem 01.01.{zu + 1} buchen und den eigentlichen Tag im Text nennen.");
        }
    }

    /// <summary>Für Stornos und späte Kontoumsätze: im offenen Jahr der eigentliche Tag, sonst als Nachtrag heute.</summary>
    public static async Task<DateOnly> NachtragAsync(Datenbank db, DateOnly tag, DateOnly heute, CancellationToken abbruch) =>
        await LetztesAsync(db, abbruch) is { } zu && tag.Year <= zu ? heute : tag;
}
