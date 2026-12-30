using VereinPerfekt.Domain.Finanzen;
using CorePerfect.Planung;

namespace VereinPerfekt.Application.Finanzen;

/// <summary>Womit ein neuer Entwurf beginnt.</summary>
public enum Planvorlage
{
    Leer,

    /// <summary>Einnahmen und Ausgaben des Vorjahres, auf ganze Euro gerundet.</summary>
    ZahlenDesVorjahres,

    PlanDesVorjahres,
}

/// <summary>Wohin geplantes Geld gehört.</summary>
/// <param name="KategorieId">Genau eins von Kategorie und Quelle ist gesetzt.</param>
/// <param name="EinheitId">Abteilung; leer = ganzer Verein.</param>
/// <param name="VeranstaltungId">Leer = keine bestimmte.</param>
public sealed record Postenschluessel(Geldseite Seite, Guid? KategorieId, Zahlungsquelle? Quelle, Guid? EinheitId, Guid? VeranstaltungId = null);

/// <param name="Id">Fassung.</param>
/// <param name="Name">„Plan“, „1. Nachtrag“ …</param>
/// <param name="FestgelegtAm">Leer = Entwurf.</param>
/// <param name="Beschluss">Datum und Wortlaut, soweit die Person den Beschluss sehen darf.</param>
/// <param name="Gilt">Jüngste festgelegte Fassung.</param>
public sealed record Fassungszeile(Guid Id, string Name, DateOnly? FestgelegtAm, string? Beschluss, bool Gilt)
{
    public bool Entwurf => FestgelegtAm is null;
}

/// <param name="Id">Posten.</param>
/// <param name="Posten">Wohin er gehört.</param>
/// <param name="Kategorie">Name der Kategorie oder Quelle.</param>
/// <param name="Sphaere">Steuerlicher Bereich.</param>
/// <param name="Abteilung">Name der Abteilung oder „ganzer Verein“.</param>
/// <param name="BetragCent">Immer positiv.</param>
/// <param name="Text">Erläuterung.</param>
/// <param name="VorjahrCent">Im Vorjahr geflossen; bei einer Veranstaltung für die, aus der sie dupliziert wurde.</param>
/// <param name="BisherCent">Betrag in der Fassung davor; leer = dort nicht enthalten.</param>
/// <param name="Aenderbar">Entwurf, und die Person ist für diese Abteilung zuständig.</param>
/// <param name="Veranstaltung">Name und Tag; leer = keine bestimmte.</param>
public sealed record Jahresposten(Guid Id, Postenschluessel Posten, string Kategorie, Sphaere Sphaere, string Abteilung, long BetragCent, string? Text, long VorjahrCent, long? BisherCent, bool Aenderbar, string? Veranstaltung = null);

/// <param name="Jahr">Jahr.</param>
/// <param name="Fassungen">Die neueste zuerst, ohne verworfene.</param>
/// <param name="Gezeigt">Fassung, deren Posten hier stehen; leer = noch keine.</param>
/// <param name="Davor">Name der Fassung, mit der verglichen wird.</param>
/// <param name="Zeilen">Posten, die die Person sehen darf.</param>
/// <param name="Weggefallen">Posten der Fassung davor, die es nicht mehr gibt.</param>
/// <param name="Anlegen">Neuer Entwurf oder Nachtrag.</param>
/// <param name="Festlegen">Entwurf festlegen oder verwerfen.</param>
/// <param name="Planen">Posten im Entwurf ergänzen.</param>
/// <param name="NurAbteilungen">Sieht nur diese Abteilungen; leer = alles.</param>
public sealed record Planansicht(int Jahr, IReadOnlyList<Fassungszeile> Fassungen, Fassungszeile? Gezeigt, string? Davor, IReadOnlyList<Jahresposten> Zeilen, IReadOnlyList<Jahresposten> Weggefallen,
    Freigabe Anlegen, Freigabe Festlegen, Freigabe Planen, string? NurAbteilungen);

/// <summary>Auswahl für Posten und Vormerkungen.</summary>
/// <param name="GanzerVerein">Darf ohne Abteilung planen.</param>
/// <param name="Veranstaltungen">Des Jahres, dazu die der Monate davor und danach, weil Geld oft früher oder später fließt.</param>
public sealed record Planauswahl(IReadOnlyList<Kategoriezeile> Kategorien, IReadOnlyList<Kostenstelle> Abteilungen, bool GanzerVerein, IReadOnlyList<Veranstaltungswahl> Veranstaltungen);

/// <param name="Jahr">Jahr.</param>
/// <param name="Vorbei">Das Jahr ist zu Ende.</param>
/// <param name="Merkmale">Abteilung, Kategorie, Bereich und, wenn etwas zu einer gehört, Veranstaltung; die Reihenfolge ist die der Aufschlüsselung.</param>
/// <param name="Fakten">Plan, Ist und Vorgemerktes, soweit die Person es sehen darf.</param>
/// <param name="Plan">Verwendete Fassung; ein Entwurf nur, solange keine festgelegt ist.</param>
/// <param name="NurAbteilungen">Sieht nur diese Abteilungen; leer = alles.</param>
public sealed record Cockpitansicht(int Jahr, bool Vorbei, IReadOnlyList<Planmerkmal> Merkmale, IReadOnlyList<Geldfakt> Fakten, Fassungszeile? Plan, string? NurAbteilungen);

/// <summary>Betrag hinter einer Zahl des Cockpits.</summary>
/// <param name="Id">Vormerkung oder Buchung; leer bei zusammengefassten Zahlungen und Beträgen aus anderen Teilen.</param>
/// <param name="BetragCent">Positiv = Einnahme.</param>
/// <param name="Text">Ohne Namen von Zahlenden.</param>
/// <param name="Herkunft">Buchung B12, Zahlungen, Vormerkung, Auslage …</param>
/// <param name="Adresse">Wo mehr dazu steht, wenn die Person es öffnen darf.</param>
/// <param name="Veranstaltung">Name und Tag; leer = keine bestimmte.</param>
/// <param name="Vormerkung">Von Hand angelegte Vormerkung, die diese Person ändern darf.</param>
public sealed record Bewegungszeile(Guid? Id, DateOnly Tag, long BetragCent, string Kategorie, string Abteilung, string Text, string Herkunft, string? Adresse, string? Veranstaltung, Vormerkungsangabe? Vormerkung);

/// <summary>Geld einer Veranstaltung, dieselben Zahlen wie im Finanzcockpit der <paramref name="Jahre"/> zusammen.</summary>
/// <param name="Jahre">Kalenderjahre, in denen etwas geplant, geflossen oder vorgemerkt ist; mindestens eins.</param>
public sealed record Veranstaltungsgeld(IReadOnlyList<int> Jahre, Budgetzeile Einnahmen, Budgetzeile Ausgaben);

public sealed record Vormerkungsangabe(string Bezeichnung, Geldseite Seite, long BetragCent, DateOnly Faellig, Guid KategorieId, Guid? EinheitId, Guid? VeranstaltungId = null);
