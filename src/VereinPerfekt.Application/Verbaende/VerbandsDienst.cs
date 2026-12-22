using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Verbaende;

/// <param name="IstVerein">Der ganze Verein gehört dazu, nicht nur eine Abteilung.</param>
public sealed record Zugehoerigkeitszeile(Guid EinheitId, string Einheit, Guid VerbandId, string Verband, string? Vereinsnummer, string? Fachcode, DateOnly Ab, bool IstVerein);

/// <param name="Fachcode">Leer = Gesamtzahl (A-Zahl), sonst Zuordnung zum Fachverband (B-Zahl).</param>
/// <param name="Divers">„divers“ und „ohne Angabe“ zusammen.</param>
public sealed record Bestandszeile(string? Fachcode, int Jahrgang, int Weiblich, int Maennlich, int Divers)
{
    public int Summe => Weiblich + Maennlich + Divers;
}

/// <param name="OhneAlter">Mitglieder ohne Geburtsdatum; sie fehlen in den Zahlen.</param>
/// <param name="OhneFachverband">Mitglieder, deren Abteilungen keinem Fachverband zugeordnet sind.</param>
public sealed record Bestand(Guid VerbandId, string Verband, string Verein, string? Vereinsnummer, DateOnly Stichtag, IReadOnlyList<Bestandszeile> Zahlen, int Gesamt, int OhneAlter, int OhneFachverband, bool Fachzahlen);

/// <summary>Eine Zeile des Bestands, wie die Seite sie zeigt: nach Altersgruppe, Zahlen unter <see cref="Kleingruppen.Personen"/> leer (WK-1212).</summary>
public sealed record Bestandsanzeige(string? Fachcode, Altersgruppe Gruppe, int? Weiblich, int? Maennlich, int? Divers, int? Summe);

public sealed record Meldungszeile(Guid Id, string Verband, DateOnly Stichtag, DateTimeOffset Am, int Gesamt);

/// <summary>
/// Verbände und jährliche Bestandsmeldung (UC-1701, FA-1702). Die Datei folgt der Schnittstelle „SV-LSB“ des DOSB, Fassung 1.2. Die Zahlen werden aus dem Bestand zum Stichtag gerechnet, auch für
/// frühere Meldungen mit dem Wissen von damals. Rechte wie im <see cref="MitgliederDienst"/>.
/// </summary>
public sealed class VerbandsDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, MitgliederDienst mitglieder)
{
    private const string Seite = "/mitglieder/verbaende";

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    public async Task<IReadOnlyList<Zugehoerigkeitszeile>> VerbaendeAsync(CancellationToken abbruch = default)
    {
        (await mitglieder.DarfVerwaltenAsync(abbruch)).Sicherstellen();
        return (await (from z in db.Gueltig<Verbandszugehoerigkeit>(Heute)
                       join e in db.Gueltig<Einheitsangaben>(Heute) on z.EinheitId equals e.EinheitId
                       join o in db.Q<Organisation>() on z.OrganisationId equals o.Id
                       select new Zugehoerigkeitszeile(z.EinheitId, e.Name, o.Id, o.Name, z.Vereinsnummer, z.Fachcode, z.GueltigVon, e.Art == Einheitsart.Verein)).ToListAsync(abbruch))
            .OrderByDescending(z => z.IstVerein).ThenBy(z => z.Einheit, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>Verein und Abteilungen zum Zuordnen.</summary>
    public async Task<IReadOnlyList<(Guid Id, string Name)>> EinheitenAsync(CancellationToken abbruch = default) =>
        (await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art == Einheitsart.Verein || e.Art == Einheitsart.Abteilung || e.Art == Einheitsart.Ensemble).ToListAsync(abbruch))
        .OrderBy(e => e.Art).ThenBy(e => e.Name, StringComparer.CurrentCulture).Select(e => (e.EinheitId, e.Name)).ToList();

    public async Task<NaechsteSchritte> ZuordnenAsync(Guid einheitId, string? verband, string? vereinsnummer, string? fachcode, DateOnly ab, CancellationToken abbruch = default)
    {
        (await mitglieder.DarfVerwaltenAsync(abbruch)).Sicherstellen();
        if (string.IsNullOrWhiteSpace(verband) || (await EinheitenAsync(abbruch)).All(e => e.Id != einheitId))
        {
            throw new FachlicherFehler("VERBAND_FEHLT", "Bitte den Verband nennen und wählen, wer dazugehört.");
        }

        var vorgang = db.NeuerVorgang("Verband zugeordnet", ausfuehrung, zeit);
        var o = await Verein.OrganisationsDienst.FindenOderAnlegenAsync(db, verband, vorgang, abbruch);
        var bisher = await db.Q<Verbandszugehoerigkeit>().Where(z => z.EinheitId == einheitId && z.OrganisationId == o.Id && z.ErsetztDurchId == null).ToListAsync(abbruch);
        db.Anwenden(Zeitachse.Setzen(bisher, new Verbandszugehoerigkeit { EinheitId = einheitId, OrganisationId = o.Id, Vereinsnummer = Leer(vereinsnummer), Fachcode = Leer(fachcode) }, ab, null, vorgang,
            bisher.Count == 0 ? Erfassungsart.Ersterfassung : Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"„{o.Name}“ ist ab {ab:dd.MM.yyyy} zugeordnet.", new Folgeschritt("Bestandsmeldung ansehen", Seite, true));
    }

    public async Task<NaechsteSchritte> AustretenAsync(Guid einheitId, Guid verbandId, DateOnly letzterTag, CancellationToken abbruch = default)
    {
        (await mitglieder.DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var bisher = await db.Q<Verbandszugehoerigkeit>().Where(z => z.EinheitId == einheitId && z.OrganisationId == verbandId && z.ErsetztDurchId == null).ToListAsync(abbruch);
        if (!bisher.Any(z => z.GiltAm(letzterTag)))
        {
            throw new FachlicherFehler("NICHT_ZUGEORDNET", "An diesem Tag besteht keine Zugehörigkeit.");
        }

        db.Anwenden(Zeitachse.Setzen(bisher, null, letzterTag.AddDays(1), null, db.NeuerVorgang("Verbandszugehörigkeit beendet", ausfuehrung, zeit), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Die Zugehörigkeit endet am {letzterTag:dd.MM.yyyy}.");
    }

    public async Task<Bestand> BestandAsync(Guid verbandId, DateOnly stichtag, CancellationToken abbruch = default)
    {
        (await mitglieder.DarfVerwaltenAsync(abbruch)).Sicherstellen();
        return await RechnenAsync(verbandId, stichtag, zeit.GetUtcNow(), abbruch);
    }

    private async Task<Bestand> RechnenAsync(Guid verbandId, DateOnly stichtag, DateTimeOffset bekanntAm, CancellationToken abbruch)
    {
        var verband = await db.Q<Organisation>().Where(o => o.Id == verbandId).Select(o => o.Name).FirstOrDefaultAsync(abbruch) ?? throw new FachlicherFehler("VERBAND_UNBEKANNT", "Diesen Verband gibt es nicht.");
        var einheiten = await db.AlsStichtag<Einheitsangaben>(stichtag, bekanntAm).AsNoTracking().ToListAsync(abbruch);
        var verein = einheiten.First(e => e.Art == Einheitsart.Verein);
        var zugehoerig = await db.AlsStichtag<Verbandszugehoerigkeit>(stichtag, bekanntAm).AsNoTracking().ToListAsync(abbruch);
        var eigene = zugehoerig.Where(z => z.OrganisationId == verbandId).ToList();
        var ganz = eigene.FirstOrDefault(z => z.EinheitId == verein.EinheitId);
        if (eigene.Count == 0)
        {
            throw new FachlicherFehler("NICHT_ZUGEORDNET", $"Am {stichtag:dd.MM.yyyy} gehört niemand zu „{verband}“.", abhilfe: new("Stichtag oder Zuordnung prüfen", Seite));
        }

        var mitgliedschaften = await db.AlsStichtag<Mitgliedschaft>(stichtag, bekanntAm).Select(m => new { m.PersonId, m.EinheitId }).ToListAsync(abbruch);
        var kerne = await db.AlsStichtag<Personenkern>(stichtag, bekanntAm).AsNoTracking().ToDictionaryAsync(k => k.PersonId, abbruch);
        // Landessportbund: ganzer Verein und je Fachcode. Fachverband: nur die zugeordneten Abteilungen.
        var gemeldet = eigene.Select(z => z.EinheitId).ToHashSet();
        var alle = mitgliedschaften.Where(m => gemeldet.Contains(m.EinheitId)).Select(m => m.PersonId).ToHashSet();
        var codes = zugehoerig.Where(z => ganz is not null && z.Fachcode is not null && z.EinheitId != verein.EinheitId).ToLookup(z => z.EinheitId, z => z.Fachcode!);
        var jeCode = mitgliedschaften.Where(m => alle.Contains(m.PersonId)).SelectMany(m => codes[m.EinheitId].Select(c => (Code: c, m.PersonId))).Distinct().ToList();

        IEnumerable<Bestandszeile> Zeilen(string? code, IEnumerable<Guid> personen) =>
            personen.Where(kerne.ContainsKey).Select(p => kerne[p]).GroupBy(k => k.Geburtsdatum.Year).OrderByDescending(g => g.Key)
                .Select(g => new Bestandszeile(code, g.Key, g.Count(k => k.Geschlecht == Geschlecht.Weiblich), g.Count(k => k.Geschlecht == Geschlecht.Maennlich), g.Count(k => k.Geschlecht is Geschlecht.Divers or Geschlecht.OhneAngabe)));

        var zahlen = Zeilen(null, alle).Concat(jeCode.GroupBy(x => x.Code).OrderBy(g => g.Key, StringComparer.Ordinal).SelectMany(g => Zeilen(g.Key, g.Select(x => x.PersonId)))).ToList();
        return new(verbandId, verband, verein.Name, ganz?.Vereinsnummer ?? eigene.Select(z => z.Vereinsnummer).FirstOrDefault(n => n is not null), stichtag, zahlen, alle.Count, alle.Count(p => !kerne.ContainsKey(p)),
            ganz is null ? 0 : alle.Except(jeCode.Select(x => x.PersonId)).Count(), jeCode.Count > 0);
    }

    /// <summary>
    /// Der Bestand für die Anzeige: Jahrgänge zu den Altersgruppen der Bestandserhebung zusammengefasst (Alter im Meldejahr, wie der DOSB zählt),
    /// dann nach WK-1212 verdeckt: je Fachverband die Altersgruppen gegen die Gesamtzahl (samt „ohne Geburtsdatum“), danach die Geschlechter gegen
    /// die Gruppe. Genau je Jahrgang bleiben nur <see cref="XmlAsync"/> und die gespeicherte Gesamtzahl.
    /// </summary>
    /// <returns>Die Zeilen und die Zahl ohne Geburtsdatum.</returns>
    public static (IReadOnlyList<Bestandsanzeige> Zeilen, int? OhneAlter) Anzeige(Bestand b)
    {
        ArgumentNullException.ThrowIfNull(b);
        var zeilen = new List<Bestandsanzeige>();
        int? ohneAlter = b.OhneAlter;
        foreach (var gruppe in b.Zahlen.GroupBy(z => z.Fachcode))
        {
            var liste = gruppe.GroupBy(z => Altersgruppen.Von(b.Stichtag.Year - z.Jahrgang)).OrderBy(g => g.Key)
                .Select(g => new { Gruppe = g.Key, Weiblich = g.Sum(z => z.Weiblich), Maennlich = g.Sum(z => z.Maennlich), Divers = g.Sum(z => z.Divers), Summe = g.Sum(z => z.Summe) }).ToList();
            var summen = Kleingruppen.Zeigen([.. liste.Select(z => z.Summe), .. gruppe.Key is null ? [b.OhneAlter] : Array.Empty<int>()], summeBekannt: true);
            if (gruppe.Key is null)
            {
                ohneAlter = summen[^1];
            }

            zeilen.AddRange(liste.Select((z, i) =>
            {
                if (summen[i] is null)
                {
                    return new Bestandsanzeige(gruppe.Key, z.Gruppe, null, null, null, null);
                }

                var g = Kleingruppen.Zeigen([z.Weiblich, z.Maennlich, z.Divers], summeBekannt: true);
                return new Bestandsanzeige(gruppe.Key, z.Gruppe, g[0], g[1], g[2], summen[i]);
            }));
        }

        return (zeilen, ohneAlter);
    }

    /// <summary>
    /// Datei für den Landessportbund (XML des DOSB). **Ausnahme von WK-1212** (Klaus, 22.12.2026): Die Meldedatei braucht genaue Zahlen je Jahrgang und
    /// Geschlecht, auch kleine; nur die Anzeige (<see cref="Anzeige"/>) verdeckt sie.
    /// </summary>
    public async Task<(string Name, byte[] Inhalt)> XmlAsync(Guid verbandId, DateOnly stichtag, CancellationToken abbruch = default)
    {
        var b = await BestandAsync(verbandId, stichtag, abbruch);
        if (b.Vereinsnummer is null)
        {
            throw new FachlicherFehler("VEREINSNUMMER_FEHLT", $"Für „{b.Verband}“ fehlt die Vereinsnummer. Sie steht im Bescheid oder im Zugang des Verbands.", abhilfe: new("Vereinsnummer eintragen", Seite));
        }

        var ansprechpartner = ausfuehrung.PersonId is { } ich ? await db.Gueltig<Personenname>(Heute).Where(n => n.PersonId == ich).FirstOrDefaultAsync(abbruch) : null;
        var xml = new XElement("Mitglieder",
            new XElement("Software", new XElement("Schluessel", "VereinPerfekt")),
            new XElement("Verein", new XElement("Nummer", b.Vereinsnummer), new XElement("Bezeichnung", b.Verein), new XElement("Ansprechpartner", ansprechpartner?.Anzeigename ?? string.Empty)),
            b.Zahlen.Select(z => new XElement("Zahlen", new XElement("Typ", z.Fachcode is null ? "A" : "B"), new XElement("Fachverband", z.Fachcode ?? string.Empty), new XElement("Jahrgang", z.Jahrgang),
                new XElement("AnzahlM", z.Maennlich), new XElement("AnzahlW", z.Weiblich), new XElement("AnzahlD", z.Divers))));
        return ($"bestandsmeldung-{stichtag:yyyy-MM-dd}.xml", Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" + xml));
    }


    public async Task<NaechsteSchritte> GemeldetAsync(Guid verbandId, DateOnly stichtag, CancellationToken abbruch = default)
    {
        var b = await BestandAsync(verbandId, stichtag, abbruch);
        var m = new Bestandsmeldung { OrganisationId = verbandId, Stichtag = stichtag };
        m.Durch(db.NeuerVorgang("Bestand gemeldet", ausfuehrung, zeit));
        db.Add(m);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Vermerkt: {b.Gesamt} Mitglieder an „{b.Verband}“ gemeldet.");
    }

    public async Task<IReadOnlyList<Meldungszeile>> MeldungenAsync(CancellationToken abbruch = default)
    {
        (await mitglieder.DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var meldungen = await db.Q<Bestandsmeldung>().AsNoTracking().Include(m => m.Vorgang).OrderByDescending(m => m.Vorgang.Zeitpunkt).Take(12).ToListAsync(abbruch);
        var liste = new List<Meldungszeile>();
        foreach (var m in meldungen)
        {
            var b = await RechnenAsync(m.OrganisationId, m.Stichtag, m.Vorgang.Zeitpunkt, abbruch);
            liste.Add(new(m.Id, b.Verband, m.Stichtag, m.Vorgang.Zeitpunkt, b.Gesamt));
        }

        return liste;
    }

    private static string? Leer(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
