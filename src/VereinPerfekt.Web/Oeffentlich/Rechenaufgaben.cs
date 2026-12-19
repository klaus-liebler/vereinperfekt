using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Memory;
using VereinPerfekt.Domain.Antraege;

namespace VereinPerfekt.Web.Oeffentlich;

/// <summary>
/// Schutz der öffentlichen Formulare ohne Captcha und ohne Drittanbieter (Q-22, barrierearm): Der Browser löst eine kleine Rechenaufgabe
/// (<see cref="Rechenaufgabe"/>), die Aufgabe ist signiert und 30 Minuten gültig, jede gilt nur einmal, und zwischen Abruf und Absenden
/// liegen mindestens drei Sekunden. Menschen merken davon nichts; Massenversand wird teuer.
/// </summary>
public sealed class Rechenaufgaben(IDataProtectionProvider schutz, IMemoryCache verbraucht, TimeProvider zeit)
{
    public static readonly TimeSpan Gueltigkeit = TimeSpan.FromMinutes(30);

    public static readonly TimeSpan Mindestzeit = TimeSpan.FromSeconds(3);

    private readonly IDataProtector schuetzer = schutz.CreateProtector("VereinPerfekt.Rechenaufgabe");

    public string Stellen()
    {
        var inhalt = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)) + "|" +
                     zeit.GetUtcNow().ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
        return schuetzer.Protect(inhalt);
    }

    /// <summary>
    /// Prüft Signatur, Ablauf, Mindestzeit, Lösung und Einmaligkeit und reserviert die Aufgabe; <c>null</c> heißt in Ordnung, sonst Code und Grund.
    /// Scheitert der Antrag danach fachlich (z. B. fehlende Angabe), gibt <see cref="Freigeben"/> die Aufgabe für den nächsten Versuch frei.
    /// </summary>
    public (string Code, string Text)? Pruefen(string? aufgabe, string? loesung)
    {
        if (string.IsNullOrEmpty(aufgabe) || aufgabe.Length > 1000 || string.IsNullOrEmpty(loesung))
        {
            return ("PRUEFUNG", "Das Formular ist unvollständig geladen. Bitte die Seite neu laden.");
        }

        string inhalt;
        try
        {
            inhalt = schuetzer.Unprotect(aufgabe);
        }
        catch (CryptographicException)
        {
            return ("PRUEFUNG", "Die Sicherheitsprüfung ist fehlgeschlagen; bitte noch einmal absenden.");
        }

        var gestellt = DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(inhalt[(inhalt.IndexOf('|', StringComparison.Ordinal) + 1)..], CultureInfo.InvariantCulture));
        if (zeit.GetUtcNow() - gestellt > Gueltigkeit)
        {
            return ("PRUEFUNG", "Das Formular war lange offen; bitte noch einmal auf „Antrag absenden“ klicken.");
        }

        if (zeit.GetUtcNow() - gestellt < Mindestzeit)
        {
            return ("ZU_SCHNELL", "Das ging sehr schnell. Bitte einen Moment warten und erneut absenden.");
        }

        if (!Rechenaufgabe.Geloest(aufgabe, loesung))
        {
            return ("PRUEFUNG", "Die Sicherheitsprüfung ist fehlgeschlagen; bitte noch einmal absenden.");
        }

        lock (verbraucht)
        {
            if (verbraucht.TryGetValue(aufgabe, out _))
            {
                return ("DOPPELT", "Dieser Antrag wurde schon abgeschickt.");
            }

            verbraucht.Set(aufgabe, true, Gueltigkeit);
        }

        return null;
    }

    public void Freigeben(string aufgabe) => verbraucht.Remove(aufgabe);
}
