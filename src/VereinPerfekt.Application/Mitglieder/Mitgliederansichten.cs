using System.ComponentModel;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Mitglieder;

/// <summary>Zeile der Mitgliederliste zum Stichtag.</summary>
/// <param name="Seit">Beginn der laufenden Mitgliedschaft, auch wenn sich der Status seither geändert hat.</param>
public sealed record MitgliedZeile(Guid PersonId, int? Nummer, string Sortiername, string Anzeigename, DateOnly? Geburtsdatum, int? Alter,
    IReadOnlyList<string> Einheiten, IReadOnlyList<string> Rollen, string Status, DateOnly Seit);

/// <summary>Aufnahme eines Mitglieds (UC-202). Abteilungen zusätzlich zur Vereinsmitgliedschaft.</summary>
/// <param name="PersonId">Schon erfasst, z. B. Kind eines Mitglieds oder ausgetreten; Name bleibt dann, wie er ist.</param>
public sealed record Aufnahme(string Vorname, string Nachname, DateOnly Geburtsdatum, Geschlecht Geschlecht, DateOnly Eintritt,
    Mitgliedsstatus Status, IReadOnlyList<Guid> Abteilungen, Wohnen Wohnen, string? Mail = null, Guid? PersonId = null);

public enum Wohnangabe
{
    [Description("im Haushalt von")]
    Haushalt,
    [Description("eigener Haushalt")]
    Eigener,
    [Description("wie bisher eingetragen")]
    WieBisher,
    [Description("Anschrift unbekannt")]
    Unbekannt,
}

/// <summary>Wo ein neues Mitglied wohnt. Bewusst Pflicht: „unbekannt“ ist eine Angabe, kein Versehen.</summary>
public sealed record Wohnen
{
    private Wohnen(Wohnangabe art) => Art = art;

    public Wohnangabe Art { get; }

    public Guid HaushaltId { get; private init; }

    public Postanschrift? Anschrift { get; private init; }

    public static Wohnen Unbekannt { get; } = new(Wohnangabe.Unbekannt);

    public static Wohnen WieBisher { get; } = new(Wohnangabe.WieBisher);

    public static Wohnen Im(Guid haushalt) => new(Wohnangabe.Haushalt) { HaushaltId = haushalt };

    public static Wohnen Eigener(Postanschrift anschrift) => new(Wohnangabe.Eigener) { Anschrift = anschrift };
}

/// <summary>Akte einer Person: alle Rollen nebeneinander (FA-209), Familie (FA-210) und Datenhistorie (FA-201).</summary>
public sealed record Personenakte(
    Guid PersonId,
    DateOnly Stichtag,
    int? Nummer,
    Personenname? Name,
    Personenkern? Kern,
    int? Alter,
    IReadOnlyList<Kontaktweg> Kontakte,
    IReadOnlyList<AkteMitgliedschaft> Mitgliedschaften,
    IReadOnlyList<AkteFunktion> Funktionen,
    IReadOnlyList<AkteBeziehung> Familie,
    IReadOnlyList<Historienzeile> Historie, Kern.Postanschrift? Anschrift = null);

public sealed record AkteMitgliedschaft(Guid EinheitId, string Einheit, Einheitsart Art, Mitgliedsstatus Status, DateOnly Von, DateOnly? Bis);

public sealed record AkteFunktion(string Einheit, Rolle Rolle, DateOnly Von, DateOnly? Bis);

/// <summary>Beziehung aus Sicht der Akte: „Elternteil von …“ bzw. „Kind von …“, mit wirksamen Befugnissen zum Stichtag.</summary>
public sealed record AkteBeziehung(Guid AnderePersonId, string AndererName, string Beschreibung, IReadOnlyList<Befugnis> Befugnisse);

/// <summary>Eine Version in der Datenhistorie: Gültigkeit, Wissenszeit, Vorgang, ob ersetzt.</summary>
public sealed record Historienzeile(string Angabe, string Wert, DateOnly Von, DateOnly? Bis, DateTimeOffset Erfasst, string Vorgang,
    Erfassungsart Erfassungsart, string? Grund, bool Ersetzt, Guid VorgangId = default);
