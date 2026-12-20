using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Fundbuero;

public enum Fundkategorie
{
    Kleidung,
    Trinkflasche,
    [Description("Schuhe")]
    Schuhe,
    [Description("Ausrüstung (Schienbeinschoner, Schläger …)")]
    Ausruestung,
    [Description("Brille")]
    Brille,
    [Description("Hilfsmittel (Hörgerät, Orthese, Insulinpumpe …)")]
    Hilfsmittel,
    Schmuck,
    [Description("Elektronik (Handy, Kopfhörer …)")]
    Elektronik,
    [Description("Geld oder Karten")]
    Geld,
    [Description("Schlüssel")]
    Schluessel,
    Sonstiges,
}

/// <summary>Verbleib einer Fundsache, die nicht mehr beim Verein liegt.</summary>
public enum Fundverbleib
{
    [Description("zurückgegeben")]
    Zurueckgegeben,
    [Description("gespendet")]
    Gespendet,
    [Description("entsorgt")]
    Entsorgt,
    [Description("an das städtische Fundbüro abgegeben")]
    StaedtischesFundbuero,
}

public static class Fundregeln
{
    /// <summary>Wertsachen: Details nur für das Fundbüro; herausgegeben wird nur gegen Beschreibung durch die anfragende Person (FA-2002).</summary>
    public static bool Wertsache(Fundkategorie k) =>
        k is Fundkategorie.Schmuck or Fundkategorie.Elektronik or Fundkategorie.Geld or Fundkategorie.Schluessel or Fundkategorie.Hilfsmittel;

    /// <summary>Hilfsmittel fehlen dem Kind sofort (Inklusion, Modul 6): Verlustmeldungen dazu stehen oben und sind als dringend markiert.</summary>
    public static bool Dringend(Fundkategorie k) => k is Fundkategorie.Hilfsmittel or Fundkategorie.Brille;

    /// <summary>Gastdaten einer Verlustmeldung werden nach dieser Frist gelöscht (FA-2003; Vereinsregel, Vorgabe 90 Tage ⚑).</summary>
    public static readonly TimeSpan LoeschfristGastdaten = TimeSpan.FromDays(90);

    /// <summary>So lange bewahrt der Verein Fundsachen auf, bevor er sie spendet oder entsorgt (UC-2006; Vereinsregel, Vorgabe 90 Tage ⚑).</summary>
    public static readonly TimeSpan Aufbewahrung = TimeSpan.FromDays(90);

    /// <summary>Wertsachen gehen früher weg, und nur an das städtische Fundbüro (§ 965 ff. BGB ⚑ prüfen; Vorgabe 14 Tage ⚑).</summary>
    public static readonly TimeSpan AufbewahrungWertsachen = TimeSpan.FromDays(14);

    /// <summary>Ab wann eine nicht abgeholte Sache abzugeben ist.</summary>
    public static DateTimeOffset AbgabeAb(Fundkategorie k, DateTimeOffset gefundenAm) => gefundenAm + (Wertsache(k) ? AufbewahrungWertsachen : Aufbewahrung);

    /// <summary>Was mit einer nicht abgeholten Sache geschehen darf.</summary>
    public static IReadOnlyList<Fundverbleib> Abgabewege(Fundkategorie k) =>
        Wertsache(k) ? [Fundverbleib.StaedtischesFundbuero] : [Fundverbleib.Gespendet, Fundverbleib.Entsorgt, Fundverbleib.StaedtischesFundbuero];
}

/// <summary>Fundsache (UC-2001, FA-2001). Ein Foto folgt mit der Bildablage (verkleinert im Browser).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Stammsatz)]
public class Fundsache
{
    public Guid Id { get; set; } = Ids.Neu();

    public Fundkategorie Kategorie { get; set; }

    public string Beschreibung { get; set; } = string.Empty;

    /// <summary>z. B. „Halle 2, Umkleide Gäste“ oder „Feld 3“.</summary>
    public string Fundort { get; set; } = string.Empty;

    public DateTimeOffset GefundenAm { get; set; }

    /// <summary>Bezug zum Turnier, falls dort gefunden.</summary>
    public Guid? TurnierId { get; set; }

    /// <summary>Wo die Sache jetzt liegt, z. B. „Kiste im Geräteraum“.</summary>
    public string Aufbewahrungsort { get; set; } = string.Empty;

    public Guid? ErfassendePersonId { get; set; }
}

/// <summary>
/// Übergabe an die Besitzerin bzw. den Besitzer (UC-2004) oder Abgabe nach der Frist (UC-2006). Danach gilt die Fundsache als erledigt.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Fundsachenausgabe
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid FundsacheId { get; set; }

    public DateTimeOffset Zeitpunkt { get; set; }

    public Fundverbleib Verbleib { get; set; }

    /// <summary>An wen (Name; bei Kindern auch „Mutter von …“); leer bei Abgabe nach der Frist.</summary>
    public string AnWen { get; set; } = string.Empty;

    /// <summary>Bei Wertsachen: Wie hat die Person die Sache beschrieben? (Nachweis)</summary>
    public string? Nachweis { get; set; }

    public Guid? HandelndePersonId { get; set; }

    /// <summary>Verlustmeldung, die damit erledigt ist (falls vorhanden).</summary>
    public Guid? VerlustmeldungId { get; set; }
}

/// <summary>
/// Verlustmeldung (UC-2003, FA-2003) von Mitgliedern oder Gästen ohne Konto. Name und Kontakt von Gästen werden nach
/// <see cref="Fundregeln.LoeschfristGastdaten"/> gelöscht.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Stammsatz)]
public class Verlustmeldung
{
    public Guid Id { get; set; } = Ids.Neu();

    public Fundkategorie Kategorie { get; set; }

    public string Beschreibung { get; set; } = string.Empty;

    public string? VermutlicherOrt { get; set; }

    public DateTimeOffset VerlorenAm { get; set; }

    public DateTimeOffset GemeldetAm { get; set; }

    public Guid? TurnierId { get; set; }

    /// <summary>Angemeldetes Mitglied; leer bei Gästen.</summary>
    public Guid? MeldendePersonId { get; set; }

    [Schutzstufe(Schutzstufe.Sensibel)]
    public string? Name { get; set; }

    [Schutzstufe(Schutzstufe.Sensibel)]
    public string? Kontakt { get; set; }

    /// <summary>Gefunden, zurückgezogen oder Gastdaten gelöscht.</summary>
    public DateTimeOffset? ErledigtAm { get; set; }
}

/// <summary>Ein möglicher Treffer zwischen Verlustmeldung und Fundsache mit Punktzahl (höher = wahrscheinlicher).</summary>
public sealed record Fundtreffer(Guid FundsacheId, int Punkte, string Grund);

/// <summary>Abgleich Verlust ↔ Fund (UC-2003): gleiche Kategorie, zeitliche Nähe, gemeinsame Wörter, gleiches Turnier. Nur Vorschlag.</summary>
public static class Fundabgleich
{
    private static readonly HashSet<string> Fuellwoerter = new(StringComparer.OrdinalIgnoreCase)
    {
        "der", "die", "das", "ein", "eine", "einer", "mit", "und", "oder", "von", "in", "im", "am", "an", "auf", "aus", "für", "ist", "mein", "meine", "meiner",
    };

    public static IReadOnlyList<Fundtreffer> Treffer(Verlustmeldung verlust, IEnumerable<Fundsache> offene)
    {
        ArgumentNullException.ThrowIfNull(verlust);
        ArgumentNullException.ThrowIfNull(offene);
        var woerter = Woerter(verlust.Beschreibung + " " + verlust.VermutlicherOrt);
        var treffer = new List<Fundtreffer>();
        foreach (var f in offene)
        {
            if (f.Kategorie != verlust.Kategorie)
            {
                continue;
            }

            var abstand = (f.GefundenAm - verlust.VerlorenAm).Duration();
            if (f.GefundenAm < verlust.VerlorenAm.AddDays(-1) || abstand > TimeSpan.FromDays(30))
            {
                continue;
            }

            var gemeinsam = woerter.Intersect(Woerter(f.Beschreibung + " " + f.Fundort), StringComparer.OrdinalIgnoreCase).ToList();
            var punkte = 10 + gemeinsam.Count * 5 + (abstand <= TimeSpan.FromDays(2) ? 5 : 0) + (verlust.TurnierId is not null && verlust.TurnierId == f.TurnierId ? 10 : 0);
            var grund = string.Join(", ", new[]
            {
                "gleiche Kategorie",
                gemeinsam.Count > 0 ? $"gemeinsam: {string.Join(", ", gemeinsam)}" : null,
                verlust.TurnierId is not null && verlust.TurnierId == f.TurnierId ? "gleiches Turnier" : null,
            }.Where(x => x is not null));
            treffer.Add(new Fundtreffer(f.Id, punkte, grund));
        }

        return treffer.OrderByDescending(t => t.Punkte).ToList();
    }

    private static HashSet<string> Woerter(string text) =>
        text.Split([' ', ',', '.', ';', ':', '-', '/', '(', ')', '„', '“', '"'], StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.Trim().ToLowerInvariant()).Where(w => w.Length >= 3 && !Fuellwoerter.Contains(w)).ToHashSet();
}
