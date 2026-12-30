using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Domain.Finanzen;

/// <summary>Zusätzliche Mitgliedschaft in einer Abteilung oder Gruppe am Stichtag.</summary>
public sealed record Abteilungsteilnahme(Guid EinheitId, string Name, Mitgliedsstatus Status);

/// <summary>Was der Rechner von einem Mitglied wissen muss, alles zum Stichtag der Person (Beginn des Zeitraums oder späterer Eintritt).</summary>
/// <param name="PersonId">Das Mitglied.</param>
/// <param name="Alter">Alter am Stichtag; <c>null</c> = Geburtsdatum unbekannt.</param>
/// <param name="Status">Status im Verein.</param>
/// <param name="Mitgliedsmonate">Angefangene Monate der Mitgliedschaft im Zeitraum; 0 = die Mitgliedschaft ist nachträglich entfallen.</param>
/// <param name="Neu">Im Zeitraum erstmals eingetreten (Aufnahmegebühr).</param>
/// <param name="Abteilungen">Abteilungen und Gruppen.</param>
/// <param name="ErmaessigungProzent">0 bis 100.</param>
/// <param name="HaushaltId">Hauptwohnung, für den Familienhöchstbetrag.</param>
/// <param name="ErmaessigungTeile">Beitragsteile, für die die Ermäßigung gilt; <c>null</c> = alle.</param>
public sealed record Beitragsmitglied(Guid PersonId, int? Alter, Mitgliedsstatus Status, int Mitgliedsmonate, bool Neu,
    IReadOnlyList<Abteilungsteilnahme> Abteilungen, int ErmaessigungProzent = 0, Guid? HaushaltId = null,
    IReadOnlyCollection<Beitragsteil>? ErmaessigungTeile = null)
{
    internal int Ermaessigung(Beitragsteil teil) => ErmaessigungTeile?.Contains(teil) == false ? 0 : Math.Clamp(ErmaessigungProzent, 0, 100);
}

/// <param name="LeistungAb">Nur bei einer Nachberechnung: Beginn des schon abgerechneten Zeitraums, den der Posten berichtigt.</param>
public sealed record Beitragsposten(Guid PersonId, Guid? EinheitId, Positionsart Art, long BetragCent, string Text, DateOnly? LeistungAb = null);

/// <summary>Was für den Zeitraum schon gefordert ist, samt früheren Nachberechnungen.</summary>
public sealed record Berechnet(Guid PersonId, Guid? HaushaltId, Guid? EinheitId, Positionsart Art, long BetragCent, string Text);

public enum Beitragsabweichung
{
    [System.ComponentModel.Description("Geburtsdatum fehlt")]
    AlterUnbekannt,
    [System.ComponentModel.Description("kein Grundbeitrag für Alter und Status festgelegt")]
    KeinSatz,
    [System.ComponentModel.Description("niemand bekannt, der zahlt")]
    KeinZahler,
}

public sealed record Beitragsergebnis(IReadOnlyList<Beitragsposten> Posten, IReadOnlyList<(Guid PersonId, Beitragsabweichung Grund)> Abweichungen);

/// <summary>Zeitraum eines Beitragslaufs, <see cref="Bis"/> ist der letzte Tag.</summary>
public sealed record Abrechnungszeitraum(DateOnly Von, DateOnly Bis, string Text)
{
    public int Monate => (Bis.Year - Von.Year) * 12 + Bis.Month - Von.Month + 1;

    /// <summary>Der Zeitraum, in dem der Tag liegt.</summary>
    public static Abrechnungszeitraum Um(DateOnly tag, Beitragszeitraum art)
    {
        var monate = art switch { Beitragszeitraum.Jahr => 12, Beitragszeitraum.Halbjahr => 6, _ => 3 };
        var nummer = (tag.Month - 1) / monate;
        var von = new DateOnly(tag.Year, nummer * monate + 1, 1);
        return new(von, von.AddMonths(monate).AddDays(-1), art switch
        {
            Beitragszeitraum.Jahr => $"{tag.Year}",
            Beitragszeitraum.Halbjahr => $"{nummer + 1}. Halbjahr {tag.Year}",
            _ => $"{nummer + 1}. Quartal {tag.Year}",
        });
    }

    /// <summary>Angefangene Monate, in denen [von, bis) den Zeitraum berührt; <paramref name="bis"/> ist der erste Tag danach.</summary>
    public int AngefangeneMonate(DateOnly von, DateOnly? bis)
    {
        var erster = von > Von ? von : Von;
        var letzter = bis is { } b && b.AddDays(-1) < Bis ? b.AddDays(-1) : Bis;
        return letzter < erster ? 0 : (letzter.Year - erster.Year) * 12 + letzter.Month - erster.Month + 1;
    }
}

/// <summary>
/// Beitrag nach Alter, Status und Abteilungen (FA-301, FA-310), deterministisch und ohne Datenbank. Reihenfolge: Grundbeitrag, Abteilungen,
/// deren Höchstbetrag, Aufnahmegebühr, Ermäßigung auf die gewählten Teile davon, zuletzt der Familienhöchstbetrag. Wer für den Zeitraum schon
/// abgerechnet ist, bekommt nur den Unterschied zum Gerechneten, nach oben oder unten (FA-324).
/// </summary>
public static class Beitragsrechner
{
    /// <param name="ordnung">Regeln des Vereins.</param>
    /// <param name="saetze">Alle am Stichtag gültigen Sätze.</param>
    /// <param name="mitglieder">Alle Mitglieder; wer schon abgerechnet ist und hier fehlt, bleibt unverändert.</param>
    /// <param name="zeitraum">Abrechnungszeitraum.</param>
    /// <param name="berechnet">Für den Zeitraum schon gefordert.</param>
    public static Beitragsergebnis Rechnen(Beitragsordnung ordnung, IReadOnlyCollection<Beitragssatz> saetze, IReadOnlyCollection<Beitragsmitglied> mitglieder,
        Abrechnungszeitraum zeitraum, IReadOnlyCollection<Berechnet>? berechnet = null)
    {
        ArgumentNullException.ThrowIfNull(ordnung);
        ArgumentNullException.ThrowIfNull(saetze);
        ArgumentNullException.ThrowIfNull(mitglieder);
        ArgumentNullException.ThrowIfNull(zeitraum);
        var schon = (berechnet ?? []).ToLookup(b => b.PersonId);
        var posten = new List<Beitragsposten>();
        // Beitrag jeder Person vor dem Familienhöchstbetrag; wer nicht neu gerechnet wird, behält das Geforderte
        var soll = schon.ToDictionary(g => g.Key, g => (Haushalt: g.First().HaushaltId, Cent: g.Where(b => b.Art != Positionsart.FamilieHoechstens && ZaehltZurFamilie(b.Art)).Sum(b => b.BetragCent)));
        var abweichungen = new List<(Guid, Beitragsabweichung)>();
        foreach (var m in mitglieder)
        {
            if (m.Alter is not { } alter)
            {
                abweichungen.Add((m.PersonId, Beitragsabweichung.AlterUnbekannt));
                continue;
            }

            List<Beitragsposten> einzeln = [];
            if (m.Mitgliedsmonate > 0)
            {
                if (Satz(saetze, ordnung.EinheitId, m.Status, alter) is not { } grund)
                {
                    abweichungen.Add((m.PersonId, Beitragsabweichung.KeinSatz));
                    continue;
                }

                einzeln = Einzeln(ordnung, saetze, m, alter, grund, ordnung.Anteilig ? m.Mitgliedsmonate : zeitraum.Monate);
            }

            soll[m.PersonId] = (m.HaushaltId, einzeln.Where(p => ZaehltZurFamilie(p.Art)).Sum(p => p.BetragCent));
            posten.AddRange(schon.Contains(m.PersonId) ? Unterschied(m.PersonId, einzeln, schon[m.PersonId], zeitraum) : einzeln);
        }

        posten.AddRange(Familienabzug(ordnung.FamilieHoechstensCent is { } familie ? Anteil(familie, zeitraum.Monate) : null, posten, soll, schon, zeitraum));
        return new(posten, abweichungen);
    }

    private static IEnumerable<Beitragsposten> Unterschied(Guid person, List<Beitragsposten> soll, IEnumerable<Berechnet> berechnet, Abrechnungszeitraum zeitraum)
    {
        var ist = berechnet.Where(b => b.Art != Positionsart.FamilieHoechstens).ToLookup(b => (b.Art, b.EinheitId));
        var neu = soll.ToLookup(p => (p.Art, p.EinheitId));
        return ist.Select(g => g.Key).Union(neu.Select(g => g.Key)).OrderBy(k => k.Art).ThenBy(k => k.EinheitId)
            .Select(k => new Beitragsposten(person, k.EinheitId, k.Art, neu[k].Sum(p => p.BetragCent) - ist[k].Sum(b => b.BetragCent),
                Nachberechnung(neu[k].Select(p => p.Text).Concat(ist[k].Select(b => b.Text)).First(), zeitraum), zeitraum.Von))
            .Where(p => p.BetragCent != 0);
    }

    /// <summary>Aus „Schach, 4 Monate“ wird „Schach, Nachberechnung 1. Halbjahr 2026“.</summary>
    private static string Nachberechnung(string text, Abrechnungszeitraum zeitraum) =>
        $"{(text.LastIndexOf(", ", StringComparison.Ordinal) is > 0 and var i ? text[..i] : text)}, Nachberechnung {zeitraum.Text}";

    /// <summary>Der Satz mit der höchsten erreichten Altersstufe; <c>null</c> = keiner festgelegt.</summary>
    public static Beitragssatz? Satz(IEnumerable<Beitragssatz> saetze, Guid einheit, Mitgliedsstatus status, int alter) =>
        saetze.Where(s => s.EinheitId == einheit && s.Status == status && s.AbAlter <= alter).MaxBy(s => s.AbAlter);

    private static long Anteil(long jahresbetrag, int monate) => (long)Math.Round(jahresbetrag * monate / 12m, MidpointRounding.AwayFromZero);

    private static List<Beitragsposten> Einzeln(Beitragsordnung ordnung, IReadOnlyCollection<Beitragssatz> saetze, Beitragsmitglied m, int alter,
        Beitragssatz grund, int monate)
    {
        var posten = new List<Beitragsposten>();
        void Dazu(Positionsart art, long cent, string text, Guid? einheit = null)
        {
            if (cent != 0)
            {
                posten.Add(new(m.PersonId, einheit, art, cent, text));
            }
        }

        var dauer = monate == 1 ? "1 Monat" : $"{monate} Monate";
        Dazu(Positionsart.Grundbeitrag, Anteil(grund.JahresbetragCent, monate), $"Grundbeitrag, {dauer}");
        foreach (var a in m.Abteilungen)
        {
            Dazu(Positionsart.Abteilungsbeitrag, Anteil(Satz(saetze, a.EinheitId, a.Status, alter)?.JahresbetragCent ?? 0, monate), $"{a.Name}, {dauer}", a.EinheitId);
        }

        var abteilungen = posten.Where(p => p.Art == Positionsart.Abteilungsbeitrag).Sum(p => p.BetragCent);
        if (ordnung.AbteilungenHoechstensCent is { } h && abteilungen > Anteil(h, monate))
        {
            Dazu(Positionsart.AbteilungenHoechstens, Anteil(h, monate) - abteilungen, "Höchstbetrag für Abteilungen");
        }

        if (m.Neu)
        {
            Dazu(Positionsart.Aufnahmegebuehr, ordnung.AufnahmegebuehrCent, "Aufnahmegebühr");
        }

        // Erst summieren, dann runden. Die Aufnahmegebühr bleibt getrennt, weil sie nicht zum Familienhöchstbetrag zählt.
        long Abzug(Func<Beitragsposten, int> prozent) => -(long)Math.Round(posten.Sum(p => p.BetragCent * prozent(p)) / 100m, MidpointRounding.AwayFromZero);
        var laufend = Abzug(p => p.Art switch
        {
            Positionsart.Grundbeitrag => m.Ermaessigung(Beitragsteil.Grundbeitrag),
            Positionsart.Abteilungsbeitrag or Positionsart.AbteilungenHoechstens => m.Ermaessigung(Beitragsteil.Abteilungen),
            _ => 0,
        });
        var aufnahme = Abzug(p => p.Art == Positionsart.Aufnahmegebuehr ? m.Ermaessigung(Beitragsteil.Aufnahmegebuehr) : 0);
        Dazu(Positionsart.Ermaessigung, laufend, "Ermäßigung");
        Dazu(Positionsart.ErmaessigungAufnahme, aufnahme, "Ermäßigung auf die Aufnahmegebühr");
        return posten;
    }

    /// <summary>
    /// Bringt jeden Haushalt auf den Höchstbetrag und berücksichtigt, was davon schon abgezogen ist. Der Betrag verteilt sich auf die Personen mit neuen Posten, im Verhältnis ihrer
    /// Beträge; die letzten Cent gehen an die größten Reste (gleich viel: Reihenfolge der Ids).
    /// </summary>
    private static List<Beitragsposten> Familienabzug(long? hoechstens, List<Beitragsposten> posten, Dictionary<Guid, (Guid? Haushalt, long Cent)> soll,
        ILookup<Guid, Berechnet> schon, Abrechnungszeitraum zeitraum)
    {
        var abzuege = new List<Beitragsposten>();
        foreach (var haushalt in soll.Where(s => s.Value.Haushalt is not null).GroupBy(s => s.Value.Haushalt!.Value))
        {
            var summe = haushalt.Sum(s => s.Value.Cent);
            var zuViel = hoechstens is { } h && haushalt.Count(s => s.Value.Cent > 0) > 1 ? Math.Max(0, summe - h) : 0;
            var offen = -zuViel - haushalt.SelectMany(s => schon[s.Key]).Where(b => b.Art == Positionsart.FamilieHoechstens).Sum(b => b.BetragCent);
            if (offen == 0)
            {
                continue;
            }

            var gewichte = haushalt.Select(s => (PersonId: s.Key, Cent: Math.Abs(posten.Where(p => p.PersonId == s.Key && ZaehltZurFamilie(p.Art)).Sum(p => p.BetragCent)))).Where(g => g.Cent > 0).ToList();
            if (gewichte.Count == 0)
            {
                gewichte = haushalt.Select(s => (s.Key, Math.Max(1, s.Value.Cent))).ToList();   // nur die Regel selbst hat sich geändert
            }

            var (betrag, gesamt) = (Math.Abs(offen), gewichte.Sum(g => g.Cent));
            var anteile = gewichte.OrderBy(g => g.PersonId).Select(g => (g.PersonId, Cent: betrag * g.Cent / gesamt, Uebrig: betrag * g.Cent % gesamt)).ToList();
            var mitRest = anteile.OrderByDescending(a => a.Uebrig).ThenBy(a => a.PersonId).Take((int)(betrag - anteile.Sum(a => a.Cent))).Select(a => a.PersonId).ToHashSet();
            abzuege.AddRange(anteile.Select(a => schon.Contains(a.PersonId)
                ? new Beitragsposten(a.PersonId, null, Positionsart.FamilieHoechstens, Betrag(a), Nachberechnung("Familienhöchstbetrag", zeitraum), zeitraum.Von)
                : new Beitragsposten(a.PersonId, null, Positionsart.FamilieHoechstens, Betrag(a), "Familienhöchstbetrag")).Where(p => p.BetragCent != 0));
            long Betrag((Guid PersonId, long Cent, long) a) => Math.Sign(offen) * (a.Cent + (mitRest.Contains(a.PersonId) ? 1 : 0));
        }

        return abzuege;
    }

    /// <summary>Die Aufnahmegebühr und ihre Ermäßigung zählen nicht zum Familienhöchstbetrag.</summary>
    public static bool ZaehltZurFamilie(Positionsart art) => art is not (Positionsart.Aufnahmegebuehr or Positionsart.ErmaessigungAufnahme);
}
