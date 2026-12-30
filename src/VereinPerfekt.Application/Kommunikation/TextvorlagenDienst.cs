using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Kommunikation;

/// <summary>Eine Vorlage für Rundschreiben.</summary>
public sealed record Rundschreibenvorlage(Guid Id, string Name, string Betreff, string Text, DateTimeOffset Geaendert, bool Mitgeliefert);

/// <summary>
/// Vorlagen für Rundschreiben (FA-227): der Verein formuliert wiederkehrende Mails einmal (Terminausfall, Hallenschließung, Einladung zum Helferfest)
/// und wählt sie beim Schreiben aus. Bitemporal je Verein und Name (<see cref="Textvorlage"/>); mitgeliefert sind wenige Beispiele, bis der Verein eigene
/// anlegt. Platzhalter gelten für alle Empfänger gleich, weil bei Kindern die Eltern dieselbe Mail bekommen.
/// </summary>
public sealed partial class TextvorlagenDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, MitgliederDienst mitglieder)
{
    /// <summary>Platzhalter in Betreff und Text; ersetzt beim Senden.</summary>
    public static readonly IReadOnlyList<string> Platzhalter = ["Verein", "Absender", "Datum"];

    /// <summary>Beispiele, solange der Verein keine eigenen hat.</summary>
    public static IReadOnlyList<(string Name, string Betreff, string Text)> Vorgaben(Terminbegriff termin) =>
    [
        ($"{termin.Einzahl} fällt aus", $"{termin.Einzahl} fällt aus", $"{termin.Werfall} am … fällt leider aus, weil …\n\nDer nächste Termin steht wie gewohnt in der App.\n\nViele Grüße\n{{Absender}}"),
        ("Halle geschlossen", "Halle vom … bis … geschlossen", "die Halle ist vom … bis … geschlossen. In dieser Zeit fallen alle Termine dort aus; Ausweichtermine stehen in der App.\n\nViele Grüße\n{Absender}"),
        ("Helfer gesucht", "Helferinnen und Helfer gesucht", "für … suchen wir noch Helferinnen und Helfer. Eintragen geht in der App unter Veranstaltungen.\n\nDanke und viele Grüße\n{Absender}, {Verein}"),
    ];

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    /// <summary>Für das Auswahlfeld im Rundschreiben: eigene Vorlagen, sonst die mitgelieferten.</summary>
    public async Task<IReadOnlyList<Rundschreibenvorlage>> ListeAsync(CancellationToken abbruch = default)
    {
        _ = ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
        var eigene = await db.Gueltig<Textvorlage>(Heute).AsNoTracking().Where(v => v.Art == Textvorlagenart.Rundschreiben)
            .Select(v => new { v.Id, v.Name, v.Betreff, v.Text, v.ErfasstDurch.Zeitpunkt }).ToListAsync(abbruch);
        return eigene.Count > 0
            ? [.. eigene.OrderBy(v => v.Name, StringComparer.CurrentCulture).Select(v => new Rundschreibenvorlage(v.Id, v.Name, v.Betreff, v.Text, v.Zeitpunkt, false))]
            : [.. Vorgaben(await VereinsprofilDienst.TerminAsync(db, Heute, abbruch)).Select(v => new Rundschreibenvorlage(new Guid(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(v.Name))), v.Name, v.Betreff, v.Text, default, true))];
    }

    /// <summary>Legt eine Vorlage an oder ändert sie; mit <paramref name="bisher"/> auch umbenennen.</summary>
    public async Task<NaechsteSchritte> SpeichernAsync(string? bisher, string name, string betreff, string text, CancellationToken abbruch = default)
    {
        (await mitglieder.DarfVerwaltenAsync(abbruch)).Sicherstellen();
        (name, betreff, text) = (name?.Trim() ?? "", betreff?.Trim() ?? "", text?.ReplaceLineEndings("\n").Trim() ?? "");
        if (name.Length is 0 or > 80 || betreff.Length is 0 or > Nachrichtenregeln.HoechstlaengeBetreff || text.Length is 0 or > Nachrichtenregeln.HoechstlaengeText)
        {
            throw new FachlicherFehler("VORLAGE_UNVOLLSTAENDIG", $"Bitte Name (höchstens 80 Zeichen), Betreff und Text angeben.");
        }

        Pruefen(betreff + text);
        var verein = await VereinAsync(abbruch);
        var vorgang = db.NeuerVorgang(bisher is null ? "Textvorlage angelegt" : "Textvorlage geändert", ausfuehrung, zeit, name);
        if (!string.IsNullOrEmpty(bisher) && bisher != name)
        {
            db.Anwenden(Zeitachse.Setzen(await AktuellAsync(verein, bisher, abbruch), null, Heute, null, vorgang, Erfassungsart.AenderungAbDatum));
        }

        var vorhanden = await AktuellAsync(verein, name, abbruch);
        if (bisher != name && vorhanden.Any(v => v.GiltAm(Heute)))
        {
            db.ChangeTracker.Clear();
            throw new FachlicherFehler("NAME_VERGEBEN", $"Eine Vorlage „{name}“ gibt es schon.");
        }

        var neu = new Textvorlage { EinheitId = verein, Art = Textvorlagenart.Rundschreiben, Name = name, Betreff = betreff, Text = text };
        db.Anwenden(Zeitachse.Setzen(vorhanden, neu, Heute, null, vorgang, Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Vorlage „{name}“ gespeichert; sie steht beim Rundschreiben zur Auswahl.");
    }

    public async Task<NaechsteSchritte> BeendenAsync(string name, CancellationToken abbruch = default)
    {
        (await mitglieder.DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var vorhanden = await AktuellAsync(await VereinAsync(abbruch), name, abbruch);
        if (!vorhanden.Any(v => v.GiltAm(Heute)))
        {
            throw new FachlicherFehler("VORLAGE_UNBEKANNT", "Diese Vorlage gibt es nicht.");
        }

        db.Anwenden(Zeitachse.Setzen(vorhanden, null, Heute, null, db.NeuerVorgang("Textvorlage beendet", ausfuehrung, zeit, name), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Vorlage „{name}“ beendet. Zurückholen geht im Änderungsprotokoll.");
    }

    /// <summary>Ersetzt die Platzhalter; unbekannte lehnt sie ab, damit keine Mail mit „{Vornme}“ hinausgeht.</summary>
    public static string Einsetzen(string text, IReadOnlyDictionary<string, string> werte)
    {
        ArgumentNullException.ThrowIfNull(text);
        Pruefen(text);
        return PlatzhalterMuster().Replace(text, m => werte.GetValueOrDefault(m.Groups[1].Value, m.Value));
    }

    /// <summary>Werte für <see cref="Platzhalter"/>.</summary>
    internal static async Task<Dictionary<string, string>> WerteAsync(Datenbank db, DateOnly heute, string absender, CancellationToken abbruch) => new()
    {
        ["Verein"] = await VereinsprofilDienst.VereinsnameAsync(db, heute, abbruch),
        ["Absender"] = absender,
        ["Datum"] = Datum(heute),
    };

    internal static string Datum(DateOnly tag) => tag.ToString("d. MMMM yyyy", CultureInfo.GetCultureInfo("de-DE"));

    private static void Pruefen(string text)
    {
        if (PlatzhalterMuster().Matches(text).Select(m => m.Groups[1].Value).FirstOrDefault(p => !Platzhalter.Contains(p)) is { } fremd)
        {
            throw new FachlicherFehler("PLATZHALTER_UNBEKANNT", $"Den Platzhalter {{{fremd}}} gibt es nicht. Möglich sind: {string.Join(", ", Platzhalter.Select(p => $"{{{p}}}"))}.");
        }
    }

    private async Task<List<Textvorlage>> AktuellAsync(Guid verein, string name, CancellationToken abbruch) =>
        await db.Q<Textvorlage>().Where(v => v.EinheitId == verein && v.Art == Textvorlagenart.Rundschreiben && v.Name == name && v.ErsetztDurchId == null).ToListAsync(abbruch);

    private async Task<Guid> VereinAsync(CancellationToken abbruch) =>
        await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art == Einheitsart.Verein).Select(e => (Guid?)e.EinheitId).FirstOrDefaultAsync(abbruch)
        ?? throw new FachlicherFehler("KEIN_VEREIN", "Es ist noch kein Verein angelegt.");

    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex PlatzhalterMuster();
}
