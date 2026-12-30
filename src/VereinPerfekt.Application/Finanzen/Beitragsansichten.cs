using System.ComponentModel;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Finanzen;

public sealed record Satzzeile(Guid EinheitId, string Einheit, bool Grundbeitrag, Mitgliedsstatus Status, int AbAlter, long JahresbetragCent);

/// <summary>Höhe und Reichweite einer Ermäßigung; beim Härtefall ist <paramref name="Prozent"/> 0, weil er an der Person steht.</summary>
public sealed record Ermaessigungsregel(Ermaessigungsart Art, int Prozent, IReadOnlyList<Beitragsteil> Teile);

public sealed record Ordnungsansicht(Beitragsordnung? Ordnung, IReadOnlyList<Satzzeile> Saetze, IReadOnlyList<Ermaessigungsregel> Ermaessigungen,
    IReadOnlyList<Einheitsangaben> Einheiten);

public sealed record Ordnungsentwurf(Beitragszeitraum Zeitraum, bool Anteilig, long AufnahmegebuehrCent, long? AbteilungenHoechstensCent, long? FamilieHoechstensCent);

public sealed record Auskunftszeile(string Text, long BetragCent);

public sealed record Ermaessigungsauskunft(string Grund, long JahresbetragCent, long AufnahmegebuehrCent);

public sealed record Terminauskunft(string Einheit, long BetragCent);

/// <summary>Voraussichtlicher Beitrag im Online-Antrag, auf ein ganzes Jahr gerechnet.</summary>
/// <param name="Zeilen">Zusammensetzung des Jahresbeitrags.</param>
/// <param name="JahresbetragCent">Summe ohne Aufnahmegebühr.</param>
/// <param name="AufnahmegebuehrCent">Einmalig.</param>
/// <param name="Zahlweise">Zum Beispiel „halbjährlich“.</param>
/// <param name="FamilieHoechstensCent">Höchstbetrag im Jahr für alle Mitglieder eines Haushalts.</param>
/// <param name="Ermaessigt">Beitrag mit Nachweis, je Grund.</param>
/// <param name="JeTermin">Zusätzlich für jeden besuchten Termin.</param>
public sealed record Beitragsauskunft(IReadOnlyList<Auskunftszeile> Zeilen, long JahresbetragCent, long AufnahmegebuehrCent, string Zahlweise, long? FamilieHoechstensCent,
    IReadOnlyList<Ermaessigungsauskunft> Ermaessigt, IReadOnlyList<Terminauskunft> JeTermin);

public sealed record Vorschauposten(string Mitglied, Beitragsposten Posten);

/// <summary>Was eine Person für sich und ihre Familie zahlt.</summary>
public sealed record Zahlervorschau(Guid PersonId, string Name, IReadOnlyList<Vorschauposten> Posten)
{
    public long SummeCent => Posten.Sum(p => p.Posten.BetragCent);
}

public sealed record Beitragshinweis(Guid PersonId, string Name, string Text);

/// <summary>Trockenlauf (UC-301): gerechnet, nicht gespeichert.</summary>
/// <param name="Zeitraum">Abrechnungszeitraum.</param>
/// <param name="Zahler">Je zahlende Person eine Forderung; Summen von 0 € erzeugen keine.</param>
/// <param name="Abweichungen">Mitglieder, für die keine Forderung entsteht.</param>
/// <param name="Hinweise">Zur Kenntnis, z. B. abgelaufene Nachweise.</param>
/// <param name="SchonBerechnet">Mitglieder, die in diesem Zeitraum schon abgerechnet sind.</param>
/// <param name="Pruefwert">Ändert sich, sobald sich eine Person, ein Betrag oder ein Text ändert.</param>
public sealed record Beitragsvorschau(Abrechnungszeitraum Zeitraum, IReadOnlyList<Zahlervorschau> Zahler, IReadOnlyList<Beitragshinweis> Abweichungen,
    IReadOnlyList<Beitragshinweis> Hinweise, int SchonBerechnet, string Pruefwert)
{
    public long SummeCent => Zahler.Sum(z => z.SummeCent);
}

public enum Laufstand
{
    [Description("wartet auf Freigabe")]
    Vorgelegt,
    [Description("freigegeben")]
    Freigegeben,
    [Description("verworfen")]
    Verworfen,
}

/// <summary>Zeile der Übersicht; Anzahl und Summe ohne stornierte Forderungen.</summary>
public sealed record Laufzeile(Guid Id, string Zeitraum, DateOnly Faellig, Laufstand Stand, string? VorgelegtVon, string? FreigegebenVon, int Forderungen, long SummeCent);

public sealed record Positionszeile(string Mitglied, string Text, long BetragCent);

public sealed record Forderungszeile(Guid Id, int Nummer, string Zahler, DateOnly Faellig, bool Storniert, IReadOnlyList<Positionszeile> Positionen)
{
    public long SummeCent => Positionen.Sum(p => p.BetragCent);
}

/// <summary>Ein Lauf mit allem, was die Seite braucht: vor der Freigabe die Vorschau, danach die Forderungen.</summary>
public sealed record Laufansicht(Laufzeile Lauf, Beitragsvorschau? Vorschau, IReadOnlyList<Forderungszeile> Forderungen, Freigabe DarfFreigeben, Freigabe DarfFuehren);

public sealed record Zahlerwahl(Guid PersonId, string Name);

/// <summary>Beitragsangaben einer Person. <paramref name="Zahler"/> ist der heute wirksame, <paramref name="FesterZahlerId"/> nur ein eingetragener.</summary>
public sealed record PersonBeitrag(Guid PersonId, string Name, IReadOnlyList<Ermaessigung> Ermaessigungen, Guid? FesterZahlerId, string? Zahler,
    IReadOnlyList<Zahlerwahl> MoeglicheZahler);
