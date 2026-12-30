using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Verein;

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

    /// <summary>Gehörte dem Verein selbst, z. B. ein Ball (FA-2005).</summary>
    [Description("zurück ins Inventar")]
    Inventar,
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

    /// <summary>Ab wann eine nicht abgeholte Sache abzugeben ist (UC-2006); Wertsachen früher, weil sie nur ans städtische Fundbüro gehen.</summary>
    public static DateTimeOffset AbgabeAb(Fundsache s, Vereinsprofil profil)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(profil);
        return s.GefundenAm.AddDays(NurStadt(s, profil.FundwertgrenzeCent) ? profil.Fristen.Wertsachen : profil.Fristen.Fundsachen);
    }

    /// <summary>Wertsachen, Hilfsmittel und alles über der Wertgrenze des Vereins gehen nur an das städtische Fundbüro (FA-2004 ⚑ § 965 BGB).</summary>
    public static bool NurStadt(Fundsache s, int wertgrenzeCent)
    {
        ArgumentNullException.ThrowIfNull(s);
        return Wertsache(s.Kategorie) || s.WertCent > wertgrenzeCent;
    }

    /// <summary>Wohin der Verein nicht Abgeholtes geben kann; die Vorgabe des Vereins steht zuerst.</summary>
    public static IReadOnlyList<Fundverbleib> Wege { get; } = [Fundverbleib.Gespendet, Fundverbleib.Entsorgt, Fundverbleib.StaedtischesFundbuero];

    /// <summary>Was mit einer nicht abgeholten Sache geschehen darf.</summary>
    public static IReadOnlyList<Fundverbleib> Abgabewege(Fundsache s, Vereinsprofil profil)
    {
        ArgumentNullException.ThrowIfNull(profil);
        return NurStadt(s, profil.FundwertgrenzeCent) ? [Fundverbleib.StaedtischesFundbuero] : [.. Wege.OrderBy(w => w != profil.Fundverbleib)];
    }
}

/// <summary>Fundsache (UC-2001, FA-2001). Das Foto verschwindet, sobald die Sache nicht mehr beim Verein liegt.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Fundsache : Arbeitsdatensatz
{
    public Fundkategorie Kategorie { get; set; }

    public string Beschreibung { get; set; } = string.Empty;

    /// <summary>z. B. „Halle 2, Umkleide Gäste“ oder „Feld 3“.</summary>
    public string Fundort { get; set; } = string.Empty;

    public DateTimeOffset GefundenAm { get; set; }

    /// <summary>Bezug zur Veranstaltung (Turnier, Fest, Konzert), falls dort gefunden.</summary>
    public Guid? VeranstaltungId { get; set; }

    /// <summary>Wo die Sache jetzt liegt, z. B. „Kiste im Geräteraum“.</summary>
    public string Aufbewahrungsort { get; set; } = string.Empty;

    public Guid? BildId { get; set; }

    /// <summary>Geschätzter Wert; leer = gering oder unbekannt.</summary>
    public int? WertCent { get; set; }

    /// <summary>Gruppe, bei deren Termin die Sache liegen blieb (UC-2002).</summary>
    public Guid? EinheitId { get; set; }

    /// <summary>Wann die Gruppe gefragt wurde, wem die Sache gehört; höchstens einmal.</summary>
    public Guid? GefragtDurchId { get; set; }

    public Vorgang? GefragtDurch { get; set; }
}

/// <summary>
/// Übergabe an die Besitzerin bzw. den Besitzer (UC-2004) oder Abgabe nach der Frist (UC-2006). Danach gilt die Fundsache als erledigt.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Fundsachenausgabe : Ereignissatz
{
    public Guid FundsacheId { get; set; }

    public Fundverbleib Verbleib { get; set; }

    /// <summary>An wen (Name; bei Kindern auch „Mutter von …“); leer bei Abgabe nach der Frist.</summary>
    public string AnWen { get; set; } = string.Empty;

    /// <summary>Bei Wertsachen: Wie hat die Person die Sache beschrieben? (Nachweis)</summary>
    public string? Nachweis { get; set; }

    /// <summary>Verlustmeldung, die damit erledigt ist (falls vorhanden).</summary>
    public Guid? VerlustmeldungId { get; set; }

    /// <summary>Beim Verbleib „zurück ins Inventar“: der Vereinsgegenstand.</summary>
    public Guid? InventarstueckId { get; set; }
}

/// <summary>
/// Verlustmeldung (UC-2003, FA-2003) von Mitgliedern oder Gästen ohne Konto; wer gemeldet hat, steht im Vorgang der Anlage (bei Gästen ohne
/// Person). Name und Kontakt von Gästen werden nach <see cref="Fundregeln.LoeschfristGastdaten"/> gelöscht. Erledigt (gefunden, zurückgezogen,
/// Gastdaten gelöscht) = beendet.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Verlustmeldung : BeendbarerArbeitsdatensatz
{
    public Fundkategorie Kategorie { get; set; }

    public string Beschreibung { get; set; } = string.Empty;

    public string? VermutlicherOrt { get; set; }

    public DateTimeOffset VerlorenAm { get; set; }

    public Guid? VeranstaltungId { get; set; }

    /// <summary>„Gehört mir“: die Fundsache, die die Person als ihre erkannt hat (UC-2002).</summary>
    public Guid? FundsacheId { get; set; }

    [Schutzstufe(Schutzstufe.Sensibel)]
    public string? Name { get; set; }

    [Schutzstufe(Schutzstufe.Sensibel)]
    public string? Kontakt { get; set; }
}

/// <summary>Ein möglicher Treffer zwischen Verlustmeldung und Fundsache mit Punktzahl (höher = wahrscheinlicher).</summary>
public sealed record Fundtreffer(Guid FundsacheId, int Punkte, string Grund);

/// <summary>Abgleich Verlust ↔ Fund (UC-2003): gleiche Kategorie, zeitliche Nähe, gemeinsame Wörter, gleiche Veranstaltung. Nur Vorschlag.</summary>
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
            if (f.Id == verlust.FundsacheId)
            {
                treffer.Add(new Fundtreffer(f.Id, 100, "als eigene erkannt"));
                continue;
            }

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
            var punkte = 10 + gemeinsam.Count * 5 + (abstand <= TimeSpan.FromDays(2) ? 5 : 0) + (verlust.VeranstaltungId is not null && verlust.VeranstaltungId == f.VeranstaltungId ? 10 : 0);
            var grund = string.Join(", ", new[]
            {
                "gleiche Kategorie",
                gemeinsam.Count > 0 ? $"gemeinsam: {string.Join(", ", gemeinsam)}" : null,
                verlust.VeranstaltungId is not null && verlust.VeranstaltungId == f.VeranstaltungId ? "gleiche Veranstaltung" : null,
            }.Where(x => x is not null));
            treffer.Add(new Fundtreffer(f.Id, punkte, grund));
        }

        return treffer.OrderByDescending(t => t.Punkte).ToList();
    }

    private static HashSet<string> Woerter(string text) =>
        text.Split([' ', ',', '.', ';', ':', '-', '/', '(', ')', '„', '“', '"'], StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.Trim().ToLowerInvariant()).Where(w => w.Length >= 3 && !Fuellwoerter.Contains(w)).ToHashSet();
}
