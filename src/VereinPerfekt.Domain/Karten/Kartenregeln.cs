using System.Security.Cryptography;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Karten;

/// <summary>Regeln für Plätze, Fristen und Codes. Alles gerechnet, nichts gespeichert.</summary>
public static class Kartenregeln
{
    /// <summary>Höchstens so viele Karten in einer Bestellung aus dem Netz.</summary>
    public const int HoechstensJeBestellung = 10;

    /// <summary>An der Abendkasse und durch die Leitung.</summary>
    public const int HoechstensJeVerkauf = 50;

    public const int AbholungVorgabe = 30;

    /// <summary>So lange bleibt ein Platz gehalten, bis online bezahlt ist …</summary>
    public const int HaltezeitMinuten = 15;

    /// <summary>… und höchstens so lange, wenn die Zahlung beim Anbieter schon läuft.</summary>
    public const int HaltezeitZahlungMinuten = 60;

    /// <summary>So viele Tage hat eine Überweisung; angeboten wird sie nur, wenn danach noch Zeit bleibt.</summary>
    public const int UeberweisungTage = 7;

    public const int UeberweisungVorherTage = 10;

    private const string Zeichen = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";   // ohne I, O, 0 und 1: lässt sich abtippen

    public static DateTimeOffset Beginn(DateOnly tag, TimeOnly uhrzeit)
    {
        var lokal = tag.ToDateTime(uhrzeit);
        return new DateTimeOffset(lokal, Vereinszeit.Zone.GetUtcOffset(lokal));
    }

    /// <summary>Ab wann ein Platz ohne Zahlung wieder frei ist; leer = nie (vor Ort verkauft, Reservierung ohne Frist gibt es nicht).</summary>
    public static DateTimeOffset FreiAb(Zahlweg zahlweg, DateTimeOffset bestellt, DateTimeOffset beginn, int abholungMinuten, bool zahlungLaeuft) => zahlweg switch
    {
        Zahlweg.Online => bestellt.AddMinutes(zahlungLaeuft ? HaltezeitZahlungMinuten : HaltezeitMinuten),
        // Bis zum Ende des letzten Tages: Banken buchen nicht am Wochenende, und die Kasse muss den Auszug erst einlesen.
        Zahlweg.Ueberweisung => Beginn(DateOnly.FromDateTime(Vereinszeit.Lokal(bestellt)).AddDays(UeberweisungTage + 1), TimeOnly.MinValue),
        _ => beginn.AddMinutes(-abholungMinuten),
    };

    /// <summary>60 Bit Zufall in drei Vierergruppen.</summary>
    public static string NeuerCode() => string.Join('-', Enumerable.Range(0, 3).Select(_ => RandomNumberGenerator.GetString(Zeichen, 4)));

    /// <summary>Code, wie ihn jemand eintippt: ohne Striche und Leerzeichen, gleich ob groß oder klein.</summary>
    public static string Normalisieren(string? code) => new((code ?? "").Where(char.IsAsciiLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    /// <summary>Für die Liste auf dem Gerät am Einlass: Wer das Gerät findet, kann daraus keine Karten machen.</summary>
    public static string Hash(string code) => Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(Normalisieren(code))));

    /// <summary>Grund, warum Plätze online so nicht zusammen gehen, sonst leer.</summary>
    public static string? Hindernis(IReadOnlyCollection<Platzart> plaetze, IReadOnlyCollection<Kartenart> karten)
    {
        ArgumentNullException.ThrowIfNull(plaetze);
        ArgumentNullException.ThrowIfNull(karten);
        return plaetze.Count(p => p == Platzart.Begleitung) > plaetze.Count(p => p == Platzart.Rollstuhl)
            ? "Begleitplätze gehören zu Rollstuhlplätzen. Bitte den Rollstuhlplatz daneben mitbuchen."
            : karten.Count(k => k == Kartenart.Begleitung) > karten.Count(k => k is Kartenart.Normal or Kartenart.Ermaessigt)
                ? "Zu jeder Karte für eine Begleitperson gehört eine andere Karte." : null;
    }

    /// <summary>
    /// Beste freie Sitzplätze nebeneinander, für alle, die keinen Saalplan anklicken wollen oder können: möglichst mittig, bei gleichem Abstand weiter
    /// vorn. Leer, wenn so viele nebeneinander nicht frei sind.
    /// </summary>
    /// <param name="frei">Freie Plätze, nur <see cref="Platzart.Sitzplatz"/> zählt.</param>
    /// <param name="alle">Alle Plätze des Saals, für die Mitte.</param>
    /// <param name="anzahl">So viele nebeneinander.</param>
    public static IReadOnlyList<Platz> Zusammen(IReadOnlyCollection<Platz> frei, IReadOnlyCollection<Platz> alle, int anzahl)
    {
        ArgumentNullException.ThrowIfNull(frei);
        ArgumentNullException.ThrowIfNull(alle);
        if (anzahl < 1 || alle.Count == 0)
        {
            return [];
        }

        var (mitteX, reihen) = ((alle.Min(p => p.X) + alle.Max(p => p.X)) / 2.0, alle.Max(p => p.Y) - alle.Min(p => p.Y) + 1);
        var mitteY = alle.Min(p => p.Y) + (reihen - 1) / 3.0;   // die besten Plätze liegen im vorderen Drittel
        return frei.Where(p => p.Art == Platzart.Sitzplatz).GroupBy(p => (p.PlatzgruppeId, p.Y)).SelectMany(g =>
            {
                var r = g.OrderBy(p => p.X).ToList();
                return Enumerable.Range(0, Math.Max(0, r.Count - anzahl + 1)).Select(i => r.GetRange(i, anzahl)).Where(b => b[^1].X - b[0].X == anzahl - 1);
            })
            .OrderBy(b => Math.Round(Math.Abs(b.Average(p => p.X) - mitteX) + 1.5 * Math.Abs(b[0].Y - mitteY), 6)).ThenBy(b => b[0].Y).ThenBy(b => b[0].X).FirstOrDefault() ?? [];
    }
}
