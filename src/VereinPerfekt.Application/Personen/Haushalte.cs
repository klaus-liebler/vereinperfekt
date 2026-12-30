using System.ComponentModel;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;

namespace VereinPerfekt.Application.Personen;

/// <summary>Wie jemand im neuen Haushalt lebt, wenn es noch einen bisherigen gibt. Die Hauptwohnung ist immer nur eine; nach ihr richtet sich der Beitrag.</summary>
public enum Wohnart
{
    [Description("nur noch hier")]
    NurHier,
    [Description("überwiegend hier, der bisherige Haushalt bleibt zweites Zuhause")]
    UeberwiegendHier,
    [Description("auch hier, als zweites Zuhause")]
    AuchHier,
}

/// <summary>
/// Die eine Stelle, die Haushalte anlegt und Personen ein- und ausziehen lässt (FA-236): Aufnahme, Antrag, Import, Umzug, Familie und Spenden. Ohne
/// Rechteprüfung und ohne Speichern; das machen die rufenden Dienste.
/// </summary>
internal static class Haushalte
{
    /// <summary>Neuer Haushalt; ohne Anschrift ist sie noch unbekannt.</summary>
    public static Guid Anlegen(Datenbank db, string nachname, Postanschrift? anschrift, DateOnly ab, Vorgang vorgang)
    {
        var (haushalt, zeilen) = Neu(nachname, anschrift, ab, vorgang);
        db.AddRange(zeilen);
        return haushalt;
    }

    /// <summary>Die Zeilen eines neuen Haushalts, für den Import, der alles auf einmal speichert.</summary>
    public static (Guid Haushalt, IReadOnlyList<object> Zeilen) Neu(string nachname, Postanschrift? anschrift, DateOnly ab, Vorgang vorgang)
    {
        var haushalt = new Haushalt { Bezeichnung = $"Haushalt {nachname.Trim()}" };
        return (haushalt.Id, anschrift is null ? [haushalt] : [haushalt, Zeitachse.Erfassen(AnschriftVon(haushalt.Id, anschrift), ab, null, vorgang)]);
    }

    /// <summary>Erster Haushalt einer neu erfassten Person.</summary>
    public static Haushaltsmitgliedschaft Erster(Guid person, Guid haushalt, Haushaltsrolle rolle, DateOnly ab, Vorgang vorgang) =>
        Zeitachse.Erfassen(new Haushaltsmitgliedschaft { HaushaltId = haushalt, PersonId = person, Rolle = rolle }, ab, null, vorgang);

    public static Postanschrift Geprueft(Postanschrift a) =>
        string.IsNullOrWhiteSpace(a.Strasse) || string.IsNullOrWhiteSpace(a.Postleitzahl) || string.IsNullOrWhiteSpace(a.Ort)
            ? throw new FachlicherFehler("ANSCHRIFT_UNVOLLSTAENDIG", "Bitte Straße, Postleitzahl und Ort angeben.")
            : new(a.Strasse.Trim(), a.Postleitzahl.Trim(), a.Ort.Trim());

    /// <summary>Haushalt der Person am Tag, bei mehreren die Hauptwohnung.</summary>
    public static async Task<Guid?> AmTagAsync(Datenbank db, Guid person, DateOnly tag, CancellationToken abbruch) =>
        await db.Gueltig<Haushaltsmitgliedschaft>(tag).Where(h => h.PersonId == person).OrderByDescending(h => h.Hauptwohnung).ThenBy(h => h.GueltigVon)
            .Select(h => (Guid?)h.HaushaltId).FirstOrDefaultAsync(abbruch);

    /// <summary>Der ganze Haushalt zieht um.</summary>
    public static async Task UmziehenAsync(Datenbank db, Guid haushalt, Postanschrift neu, DateOnly ab, Vorgang vorgang, CancellationToken abbruch)
    {
        var bisher = await db.Q<Anschrift>().Where(a => a.HaushaltId == haushalt && a.ErsetztDurchId == null).ToListAsync(abbruch);
        db.Anwenden(Zeitachse.Setzen(bisher, AnschriftVon(haushalt, neu), ab, null, vorgang, bisher.Count == 0 ? Erfassungsart.Ersterfassung : Erfassungsart.AenderungAbDatum));
    }

    /// <summary>
    /// Lässt eine Person ab einem Tag einziehen. Eine bisherige Hauptwohnung endet dann oder wird zum zweiten Zuhause, die übrigen Bewohner bleiben dort. Ein
    /// schon eingetragener späterer Wechsel bleibt bestehen.
    /// </summary>
    /// <param name="verlaesst">Nur dieser Haushalt wird verlassen, weitere (das zweite Zuhause eines Kindes) bleiben; <c>null</c> = alle.</param>
    /// <returns>Ob sich etwas ändert, und bis wann es gilt, wenn später schon ein Wechsel eingetragen ist.</returns>
    public static async Task<(bool Geaendert, DateOnly? Bis)> EinziehenAsync(Datenbank db, Guid person, Guid haushalt, Haushaltsrolle rolle, Wohnart art, DateOnly ab, Guid? verlaesst,
        Vorgang vorgang, CancellationToken abbruch)
    {
        var alle = await db.Q<Haushaltsmitgliedschaft>().Where(h => h.PersonId == person && h.ErsetztDurchId == null).ToListAsync(abbruch);
        var andere = alle.Where(h => h.HaushaltId != haushalt).ToList();
        // Ohne andere Hauptwohnung ist das zweite Zuhause das einzige und damit die Hauptwohnung.
        var haupt = art != Wohnart.AuchHier || !andere.Any(h => h.Hauptwohnung && h.GiltAm(ab));
        var bis = haupt ? andere.Where(h => h.Hauptwohnung && h.GueltigVon > ab).Select(h => (DateOnly?)h.GueltigVon).Min() : null;
        var geaendert = false;
        foreach (var alt in haupt ? andere.Where(h => h.GiltAm(ab) && (h.Hauptwohnung || verlaesst is null || h.HaushaltId == verlaesst)).ToList() : [])
        {
            var ende = new[] { bis, alt.GueltigBis }.Min();
            var zweites = art == Wohnart.UeberwiegendHier && alt.Hauptwohnung
                ? new Haushaltsmitgliedschaft { HaushaltId = alt.HaushaltId, PersonId = person, Rolle = alt.Rolle, Hauptwohnung = false } : null;
            if (zweites is null && art == Wohnart.UeberwiegendHier)
            {
                continue;   // ein zweites Zuhause bleibt eins
            }

            db.Anwenden(Zeitachse.Setzen(alle.Where(h => h.HaushaltId == alt.HaushaltId), zweites, ab, ende, vorgang, Erfassungsart.AenderungAbDatum));
            geaendert = true;
        }

        var hier = alle.Where(h => h.HaushaltId == haushalt).ToList();
        if (geaendert || !hier.Any(h => h.GiltAm(ab) && h.Hauptwohnung == haupt && h.GueltigBis == bis))
        {
            db.Anwenden(Zeitachse.Setzen(hier, new Haushaltsmitgliedschaft { HaushaltId = haushalt, PersonId = person, Rolle = rolle, Hauptwohnung = haupt }, ab, bis, vorgang,
                hier.Count == 0 ? Erfassungsart.Ersterfassung : Erfassungsart.AenderungAbDatum));
            geaendert = true;
        }

        return (geaendert, bis);
    }

    /// <summary>Kontakt- oder Auskunftssperren zwischen Einziehenden und Bewohnern, in beide Richtungen, die am Tag oder danach gelten. Ein Abholverbot zählt nicht.</summary>
    public static async Task<List<Sperre>> SperrenAsync(Datenbank db, IReadOnlyCollection<Guid> einziehende, IReadOnlyCollection<Guid> bewohner, DateOnly ab, CancellationToken abbruch) =>
        await db.Q<Sperre>().AsNoTracking().Where(s => s.ErsetztDurchId == null && s.Art != Sperrart.Abholverbot && (s.GueltigBis == null || s.GueltigBis > ab)
            && ((einziehende.Contains(s.KindId) && bewohner.Contains(s.GesperrtePersonId)) || (bewohner.Contains(s.KindId) && einziehende.Contains(s.GesperrtePersonId)))).ToListAsync(abbruch);

    /// <summary>
    /// Anschriften, die für die Person galten: nur aus der Zeit, in der sie im Haushalt lebte. Sonst stünde nach einer Trennung die neue Anschrift der anderen in ihrer Akte und
    /// Datenauskunft.
    /// </summary>
    public static bool Galt(this Anschrift a, IEnumerable<Haushaltsmitgliedschaft> wohnzeiten) =>
        wohnzeiten.Any(h => h.HaushaltId == a.HaushaltId && a.Ueberschneidet(h.GueltigVon, h.GueltigBis));

    private static Anschrift AnschriftVon(Guid haushalt, Postanschrift a) => new() { HaushaltId = haushalt, Strasse = a.Strasse.Trim(), Postleitzahl = a.Postleitzahl.Trim(), Ort = a.Ort.Trim() };
}
