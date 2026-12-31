using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Veranstaltungen;

/// <summary>
/// Veranstaltung als Rahmen (Modul 14, Entscheidung Klaus 20.12.2026): Name, Ort, Tage und verantwortliche Einheit stehen nur hier. Was dort
/// stattfindet, sind typisierte Programmpunkte mit eigener Tabelle und <c>VeranstaltungId</c>: heute <see cref="Turniere.Turnier"/> (eigenes
/// Turnier), <see cref="Laeufe.Lauf"/>, <see cref="Versammlungen.Versammlung"/>, <see cref="Auswaerts.Auswaertsteilnahme"/> (Teilnahme an einem fremden Turnier) und
/// <see cref="Programmpunkt"/> für alles ohne eigene Regeln (Konzert, Ehrungen, Geselliges).
/// Sie dauert einen oder mehrere Tage (FA-1420); der Tag jedes Teils ist ein Versatz zum ersten Tag (<see cref="ITagespunkt"/>), beim Verlegen ändert sich nur <see cref="ErsterTag"/>.
/// Helfer, Catering, Fundsachen und Mitfahrbörse hängen an der Veranstaltung, nicht am Programmpunkt. Beendet = abgesagt.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Veranstaltung : BeendbarerArbeitsdatensatz
{
    /// <summary>Verantwortliche eigene Einheit (Abteilung, Mannschaft); ihre Leitung und Übungsleitung dürfen die Veranstaltung leiten.</summary>
    public Guid EinheitId { get; set; }

    /// <summary>Ausrichtender fremder Verein; leer = der eigene Verein richtet aus.</summary>
    public Guid? OrganisationId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Ort { get; set; } = string.Empty;

    /// <summary>Wege, Parken, Toiletten, Höranlage, Ruheraum, Ansprechperson (Q-23); gilt für alle Programmpunkte.</summary>
    public string? Barrierefreiheit { get; set; }

    public DateOnly ErsterTag { get; set; }

    /// <summary>Dauer in Kalendertagen; Aufbau und Abbau zählen nicht mit.</summary>
    public int Tage { get; set; } = 1;

    /// <summary>In der Datenbank eine gerechnete Spalte, damit Abfragen nach kommend und vergangen einfach bleiben; hier aus denselben zwei Angaben.</summary>
    public DateOnly LetzterTag
    {
        get => ErsterTag.AddDays(Tage - 1);
        private set => _ = value;
    }

    public bool Mehrtaegig => Tage > 1;

    /// <summary>Einzige Stelle, an der aus dem Versatz ein Datum wird; in Abfragen <c>v.ErsterTag.AddDays(p.Tagversatz)</c>.</summary>
    public DateOnly Tag(ITagespunkt punkt)
    {
        ArgumentNullException.ThrowIfNull(punkt);
        return ErsterTag.AddDays(punkt.Tagversatz);
    }

    public string OrtVon(ITagespunkt punkt)
    {
        ArgumentNullException.ThrowIfNull(punkt);
        return punkt.Ort ?? Ort;
    }

    /// <summary>Beginn des Rahmens (Einlass, Treffen); Programmpunkte können später beginnen. Leer = noch offen.</summary>
    public TimeOnly? Beginn { get; set; }

    /// <summary>Veranstaltung, aus der diese dupliziert wurde (FA-1406); Grundlage für „wie im Vorjahr“.</summary>
    public Guid? VorbildveranstaltungId { get; set; }
}
