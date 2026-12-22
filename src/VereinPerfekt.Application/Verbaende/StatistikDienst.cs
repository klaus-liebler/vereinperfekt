using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Verbaende;

/// <param name="Bestand">Mitglieder am Stichtag dieses Jahres.</param>
public sealed record Jahreswert(int Jahr, int Bestand, int Eintritte, int Austritte);

public sealed record Alterszeile(Altersgruppe Gruppe, int Weiblich, int Maennlich, int Divers)
{
    public int Summe => Weiblich + Maennlich + Divers;
}

/// <param name="Termine">Termine mit erfasster Anwesenheit.</param>
/// <param name="ImSchnitt">Anwesende je Termin; leer bei weniger als <see cref="Kleingruppen.Personen"/> erfassten Personen (WK-1212).</param>
/// <param name="Quote">Anteil der Anwesenden an allen Erfassten in Prozent; leer wie <paramref name="ImSchnitt"/>.</param>
public sealed record Anwesenheitszeile(string Gruppe, int Termine, decimal? ImSchnitt, int? Quote);

public sealed record Alterszeilenanzeige(Altersgruppe Gruppe, int? Summe, int? Weiblich, int? Maennlich, int? Divers);

public sealed record Jahreswertanzeige(int Jahr, int Bestand, int? Eintritte, int? Austritte);

/// <summary>
/// Was die Auswertungsseite zeigt: Gruppen unter <see cref="Kleingruppen.Personen"/> ohne Zahl (<c>null</c>), auch dort, wo sich eine aus Summen
/// zurückrechnen ließe (WK-1212). Ausgenommen sind Gesamtzahl und Bestand je Jahr: Sie beschreiben den ganzen Verein.
/// </summary>
public sealed record Auswertung(DateOnly Stichtag, int Gesamt, IReadOnlyList<(Mitgliedsstatus Status, int? Anzahl)> Status, IReadOnlyList<(string Name, int? Anzahl)> Abteilungen,
    IReadOnlyList<Alterszeilenanzeige> Alter, int? OhneAlter, IReadOnlyList<Jahreswertanzeige> Entwicklung, IReadOnlyList<Anwesenheitszeile> Anwesenheit, int? Arbeitsminuten, int Helfende);

public sealed record Statistik(DateOnly Stichtag, int Gesamt, IReadOnlyList<(Mitgliedsstatus Status, int Anzahl)> Status, IReadOnlyList<(string Name, int Anzahl)> Abteilungen, IReadOnlyList<Alterszeile> Alter,
    int OhneAlter, IReadOnlyList<Jahreswert> Entwicklung, IReadOnlyList<Anwesenheitszeile> Anwesenheit, int Arbeitsminuten, int Helfende);

/// <summary>Auswertungen für den Vorstand (UC-1703, FA-1701): zur Laufzeit gerechnet, Stichtag frei wählbar, keine Namen. Rechte wie im <see cref="MitgliederDienst"/>.</summary>
public sealed class StatistikDienst(Datenbank db, TimeProvider zeit, MitgliederDienst mitglieder)
{
    public const int Jahre = 10;

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    public async Task<Auswertung> AuswertenAsync(DateOnly stichtag, CancellationToken abbruch = default)
    {
        (await mitglieder.DarfVerwaltenAsync(abbruch)).Sicherstellen();
        return Verdecken(await RechnenAsync(db, stichtag, Heute, abbruch));
    }

    /// <summary>
    /// WK-1212 für die Anzeige. Altersstruktur: erst die Zeilensummen gegen die Gesamtzahl, dann je Zeile die Geschlechter gegen die Zeilensumme;
    /// ist die Zeilensumme verdeckt, sind es alle Zellen der Zeile. Spaltensummen je Geschlecht zeigt die Seite nicht. Abteilungen haben keine
    /// gemeinsame Summe (Mehrfachmitgliedschaft), Ein- und Austritte je Jahr ebenso wenig.
    /// </summary>
    internal static Auswertung Verdecken(Statistik s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var status = Kleingruppen.Zeigen([.. s.Status.Select(x => x.Anzahl)], summeBekannt: true);
        var abteilungen = Kleingruppen.Zeigen([.. s.Abteilungen.Select(x => x.Anzahl)], summeBekannt: false);
        var zeilen = s.Alter.Select(z => z.Summe).Append(s.OhneAlter).ToList();
        var summen = Kleingruppen.Zeigen(zeilen, summeBekannt: true);
        var alter = s.Alter.Select((z, i) =>
        {
            if (summen[i] is null)
            {
                return new Alterszeilenanzeige(z.Gruppe, null, null, null, null);
            }

            var g = Kleingruppen.Zeigen([z.Weiblich, z.Maennlich, z.Divers], summeBekannt: true);
            return new Alterszeilenanzeige(z.Gruppe, summen[i], g[0], g[1], g[2]);
        }).ToList();
        var helfend = s.Helfende is > 0 and < Kleingruppen.Personen;
        return new(s.Stichtag, s.Gesamt, [.. s.Status.Select((x, i) => (x.Status, status[i]))], [.. s.Abteilungen.Select((x, i) => (x.Name, abteilungen[i]))], alter, summen[^1],
            [.. s.Entwicklung.Select(Jahr)],
            s.Anwesenheit, helfend ? null : s.Arbeitsminuten, s.Helfende);
    }

    /// <summary>Ohne Rechteprüfung; auch für die Zahlen in Förderanträgen (UC-2407).</summary>
    internal static async Task<Statistik> RechnenAsync(Datenbank db, DateOnly stichtag, DateOnly rechentag, CancellationToken abbruch)
    {
        var einheiten = await db.Gueltig<Einheitsangaben>(stichtag).AsNoTracking().ToListAsync(abbruch);
        var verein = einheiten.FirstOrDefault(e => e.Art == Einheitsart.Verein) ?? throw new FachlicherFehler("VOR_DEM_VEREIN", "An diesem Tag ist noch kein Verein erfasst.");
        var zeiten = await db.Q<Mitgliedschaft>().AsNoTracking().Where(m => m.ErsetztDurchId == null).ToListAsync(abbruch);
        var imVerein = zeiten.Where(m => m.EinheitId == verein.EinheitId).ToList();
        var heute = imVerein.Where(m => m.GiltAm(stichtag)).ToList();
        var kerne = await db.Gueltig<Personenkern>(stichtag).AsNoTracking().ToDictionaryAsync(k => k.PersonId, abbruch);
        var alter = heute.Where(m => kerne.ContainsKey(m.PersonId)).Select(m => kerne[m.PersonId]).ToLookup(k => Altersgruppen.Von(Lebensalter.Alter(k.Geburtsdatum, stichtag)), k => k.Geschlecht);
        var abteilungen = einheiten.Where(e => e.Art is Einheitsart.Abteilung or Einheitsart.Ensemble)
            .Select(e => (e.Name, Anzahl: zeiten.Where(m => m.EinheitId == e.EinheitId && m.GiltAm(stichtag)).Select(m => m.PersonId).Distinct().Count())).OrderByDescending(e => e.Anzahl).ThenBy(e => e.Name, StringComparer.CurrentCulture).ToList();
        var stunden = await Stundenrechnung.RechnenAsync(db, stichtag.Year, rechentag, abbruch);
        return new(stichtag, heute.Count, heute.GroupBy(m => m.Status).OrderBy(g => g.Key).Select(g => (g.Key, g.Count())).ToList(), abteilungen,
            Enum.GetValues<Altersgruppe>().Select(g => new Alterszeile(g, alter[g].Count(x => x == Geschlecht.Weiblich), alter[g].Count(x => x == Geschlecht.Maennlich), alter[g].Count(x => x is Geschlecht.Divers or Geschlecht.OhneAngabe))).ToList(),
            heute.Count(m => !kerne.ContainsKey(m.PersonId)), Entwicklung(imVerein, stichtag), await AnwesenheitAsync(db, stichtag, einheiten, abbruch),
            stunden.Konten.Values.Sum(k => k.Geleistet), stunden.Konten.Values.Count(k => k.Geleistet > 0));
    }

    /// <summary>Ein Statuswechsel ist weder Ein- noch Austritt: Er schließt lückenlos an.</summary>
    /// <summary>Neu minus Gegangen ergibt sich aus dem Bestand des Vorjahres: Ist eine der beiden Zahlen verdeckt, dann beide.</summary>
    private static Jahreswertanzeige Jahr(Jahreswert j)
    {
        var verdeckt = Kleingruppen.Zeigen(j.Eintritte) is null || Kleingruppen.Zeigen(j.Austritte) is null;
        return new(j.Jahr, j.Bestand, verdeckt ? null : j.Eintritte, verdeckt ? null : j.Austritte);
    }

    private static List<Jahreswert> Entwicklung(List<Mitgliedschaft> imVerein, DateOnly stichtag)
    {
        var bekannt = imVerein.Select(m => (m.PersonId, m.GueltigVon)).ToHashSet();
        var enden = imVerein.Where(m => m.GueltigBis is not null).Select(m => (m.PersonId, m.GueltigBis!.Value)).ToHashSet();
        var eintritte = imVerein.Where(m => !enden.Contains((m.PersonId, m.GueltigVon)) && m.GueltigVon <= stichtag).ToLookup(m => m.GueltigVon.Year);
        // „Gültig bis“ ist der erste Tag danach: Wer zum 31.12. geht, zählt im alten Jahr
        var austritte = enden.Where(e => !bekannt.Contains(e) && e.Item2 <= stichtag).ToLookup(e => e.Item2.AddDays(-1).Year);
        return Enumerable.Range(stichtag.Year - Jahre + 1, Jahre).Select(j =>
        {
            var tag = stichtag.AddYears(j - stichtag.Year);
            return new Jahreswert(j, imVerein.Count(m => m.GiltAm(tag)), eintritte[j].Count(), austritte[j].Count());
        }).ToList();
    }

    private static async Task<List<Anwesenheitszeile>> AnwesenheitAsync(Datenbank db, DateOnly stichtag, List<Einheitsangaben> einheiten, CancellationToken abbruch)
    {
        var ab = stichtag.AddYears(-1);
        var zeilen = await (from a in db.Q<Anwesenheit>()
                            join g in db.Q<Gruppentermin>() on a.GruppenterminId equals g.Id
                            join r in db.Q<Regeltermin>() on g.RegelterminId equals r.Id into rs
                            from r in rs.DefaultIfEmpty()
                            where a.Rolle == Anwesenheitsrolle.Teilnehmend && g.Datum > ab && g.Datum <= stichtag
                            select new { Einheit = g.EinheitId ?? r!.EinheitId, g.Id, a.PersonId, Da = a.Stand == Anwesenheitsstand.Anwesend }).ToListAsync(abbruch);
        var namen = einheiten.ToDictionary(e => e.EinheitId, e => e.Name);
        return zeilen.GroupBy(z => z.Einheit).Select(g =>
        {
            var (termine, da) = (g.Select(z => z.Id).Distinct().Count(), g.Count(z => z.Da));
            var klein = g.Select(z => z.PersonId).Distinct().Count() < Kleingruppen.Personen;   // WK-1212: sonst ließe sich auf Einzelne schließen
            return new Anwesenheitszeile(namen.GetValueOrDefault(g.Key, "frühere Gruppe"), termine, klein ? null : Math.Round((decimal)da / termine, 1), klein ? null : (int)Math.Round(100m * da / g.Count()));
        }).OrderBy(z => z.Gruppe, StringComparer.CurrentCulture).ToList();
    }
}
