using System.Text.RegularExpressions;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Finanzen;

namespace VereinPerfekt.Application.Finanzen;

/// <summary>Was eine Bestätigung bucht. Mit <paramref name="ZahlungId"/> ist die Zahlung schon eingetragen und wird nur verknüpft.</summary>
public sealed record Zuordnungsziel(Guid ForderungId, Zahlungsart Art, long BetragCent, Guid? LastschriftId = null, Guid? ZahlungId = null);

/// <param name="Text">Für Menschen; beim Bestätigen zugleich der Beleg, dass sich nichts geändert hat.</param>
/// <param name="Sicher">Eindeutige Referenz und genauer Betrag; darf gesammelt bestätigt werden.</param>
/// <param name="Ziele">Was gebucht wird.</param>
public sealed record Zuordnungsvorschlag(string Text, bool Sicher, IReadOnlyList<Zuordnungsziel> Ziele);

/// <summary>Eine eingereichte Lastschrift mit ihrem Stand. <paramref name="Erst"/>: Die Bank bucht Erst- und Folgelastschriften getrennt.</summary>
public sealed record Abgleichslastschrift(Guid Id, Guid ForderungId, int Nummer, Guid LaufId, DateOnly Ausfuehrung, bool Erst, long BetragCent, Guid? FreieZahlungId, bool Gebucht, bool Zurueck);

/// <summary>Von Hand eingetragene Überweisung, zu der noch kein Umsatz gehört.</summary>
public sealed record FreieZahlung(Guid Id, Guid ForderungId, long BetragCent);

/// <summary>
/// Schlägt vor, wozu ein Kontoumsatz gehört (UC-302): deterministisch, ohne Datenbank, der Reihe nach vom sicheren zum unsicheren Merkmal. Was ein
/// früherer Umsatz beansprucht, bekommt kein späterer noch einmal; eine doppelte Überweisung bleibt deshalb offen stehen.
/// </summary>
public static partial class Zuordnungsvorschlaege
{
    /// <param name="umsaetze">Nicht zugeordnete Umsätze in fester Reihenfolge.</param>
    /// <param name="forderungen">Alle nicht stornierten Forderungen.</param>
    /// <param name="lastschriften">Lastschriften aus nicht verworfenen Einzügen.</param>
    /// <param name="frei">Eingetragene Überweisungen ohne Umsatz.</param>
    /// <param name="ibans">Wer von diesem Konto schon gezahlt oder dafür ein Mandat erteilt hat.</param>
    public static IReadOnlyDictionary<Guid, Zuordnungsvorschlag> Bilden(IEnumerable<Kontoumsatz> umsaetze, IReadOnlyCollection<OffeneForderung> forderungen,
        IReadOnlyCollection<Abgleichslastschrift> lastschriften, IReadOnlyCollection<FreieZahlung> frei, ILookup<string, Guid> ibans)
    {
        ArgumentNullException.ThrowIfNull(umsaetze);
        var lage = new Lage(forderungen, lastschriften, frei, ibans);
        var ergebnis = new Dictionary<Guid, Zuordnungsvorschlag>();
        foreach (var u in umsaetze)
        {
            if (lage.Vorschlag(u) is { } v)
            {
                ergebnis[u.Id] = v;
                lage.Merken(v);
            }
        }

        return ergebnis;
    }

    private sealed class Lage(IReadOnlyCollection<OffeneForderung> forderungen, IReadOnlyCollection<Abgleichslastschrift> lastschriften, IReadOnlyCollection<FreieZahlung> frei,
        ILookup<string, Guid> ibans)
    {
        private readonly Dictionary<int, OffeneForderung> nummern = forderungen.ToDictionary(f => f.Nummer);
        private readonly Dictionary<string, Abgleichslastschrift> referenzen = lastschriften.ToDictionary(l => l.Id.ToString("N"), StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<Guid, long> offen = forderungen.ToDictionary(f => f.Id, f => f.OffenCent);
        private readonly HashSet<Guid> gebucht = lastschriften.Where(l => l.Gebucht && l.FreieZahlungId is null).Select(l => l.Id).ToHashSet();
        private readonly HashSet<Guid> zurueck = lastschriften.Where(l => l.Zurueck).Select(l => l.Id).ToHashSet();
        private readonly HashSet<Guid> verknuepft = [];

        public Zuordnungsvorschlag? Vorschlag(Kontoumsatz u) =>
            u.EndToEndReferenz is { } e && referenzen.TryGetValue(e, out var l) ? (u.BetragCent > 0 ? Gutschrift(u, [l]) : Rueckgabe(u, l))
                : u.Rueckgabecode is not null ? null   // andere Rückgaben nicht raten
                : Eingetragen(u) ?? (u.BetragCent > 0 ? Sammelgutschrift(u) ?? NachNummer(u) ?? NachZahler(u) : Erstattung(u));

        public void Merken(Zuordnungsvorschlag v)
        {
            foreach (var z in v.Ziele)
            {
                if (z.ZahlungId is { } zahlung)
                {
                    verknuepft.Add(zahlung);
                }
                else
                {
                    offen[z.ForderungId] -= z.BetragCent;
                }

                if (z.LastschriftId is { } l)
                {
                    (z.BetragCent > 0 ? gebucht : zurueck).Add(l);
                }
            }
        }

        private Zuordnungsvorschlag? Gutschrift(Kontoumsatz u, IReadOnlyList<Abgleichslastschrift> ls)
        {
            if (ls.Sum(l => l.BetragCent) != u.BetragCent || ls.Any(l => gebucht.Contains(l.Id)))
            {
                return null;
            }

            return new(ls.Count == 1 ? $"Lastschrift zu RE{ls[0].Nummer}" : $"Einzug vom {ls[0].Ausfuehrung:dd.MM.yyyy}, {ls.Count} Lastschriften", true,
                ls.Select(l => new Zuordnungsziel(l.ForderungId, Zahlungsart.Lastschrift, l.BetragCent, l.Id, l.FreieZahlungId)).ToList());
        }

        /// <summary>Die Bank schreibt je Einzug eine Summe gut, oft getrennt nach Erst- und Folgelastschrift.</summary>
        private Zuordnungsvorschlag? Sammelgutschrift(Kontoumsatz u)
        {
            var passend = lastschriften.Where(l => !gebucht.Contains(l.Id) && l.Ausfuehrung <= u.Buchungstag && l.Ausfuehrung.AddDays(7) >= u.Buchungstag)
                .GroupBy(l => l.LaufId).SelectMany(g => new[] { g.ToList(), g.Where(l => l.Erst).ToList(), g.Where(l => !l.Erst).ToList() })
                .Where(g => g.Count > 1 && g.Sum(l => l.BetragCent) == u.BetragCent).DistinctBy(g => string.Join(',', g.Select(l => l.Id).Order())).ToList();
            return passend.Count == 1 ? Gutschrift(u, passend[0]) : null;
        }

        /// <summary>Der Umsatz kann Gebühren der Bank enthalten; die bleiben als Rest stehen.</summary>
        private Zuordnungsvorschlag? Rueckgabe(Kontoumsatz u, Abgleichslastschrift l)
        {
            if (!(l.Gebucht || gebucht.Contains(l.Id)) || zurueck.Contains(l.Id) || -u.BetragCent < l.BetragCent)
            {
                return null;
            }

            var gebuehr = -u.BetragCent - l.BetragCent;
            return new($"Rücklastschrift zu RE{l.Nummer}" + (gebuehr > 0 ? $", dazu {Geld.Text(gebuehr)} Gebühr" : ""), true,
                [new(l.ForderungId, Zahlungsart.Lastschrift, -l.BetragCent, l.Id)]);
        }

        private Zuordnungsvorschlag? Eingetragen(Kontoumsatz u)
        {
            var genannt = Genannt(u).Select(f => f.Id).ToHashSet();
            var passend = frei.Where(z => z.BetragCent == u.BetragCent && !verknuepft.Contains(z.Id) && genannt.Contains(z.ForderungId)).ToList();
            return passend.Count == 0 ? null
                : new($"schon eingetragene {(u.BetragCent > 0 ? "Zahlung" : "Erstattung")} zu RE{forderungen.Single(f => f.Id == passend[0].ForderungId).Nummer}", true,
                    [new(passend[0].ForderungId, Zahlungsart.Ueberweisung, u.BetragCent, null, passend[0].Id)]);
        }

        private Zuordnungsvorschlag? NachNummer(Kontoumsatz u)
        {
            var genannt = Genannt(u).Where(Zahlbar).ToList();
            if (genannt.Count == 0)
            {
                return null;
            }

            var nummern = string.Join(", ", genannt.Select(f => $"RE{f.Nummer}"));
            if (genannt.Sum(f => offen[f.Id]) == u.BetragCent)
            {
                return new($"{nummern}, {genannt[0].Zahler}", true, genannt.Select(f => Ueberweisung(f, offen[f.Id])).ToList());
            }

            // Bei mehreren Nummern und falschem Betrag entscheidet die Kasse von Hand.
            return genannt.Count > 1 ? null : u.BetragCent < offen[genannt[0].Id]
                ? new($"Teilzahlung zu {nummern}, {genannt[0].Zahler}", false, [Ueberweisung(genannt[0], u.BetragCent)])
                : new($"{nummern}, {genannt[0].Zahler}, {Geld.Text(u.BetragCent - offen[genannt[0].Id])} zu viel", false, [Ueberweisung(genannt[0], offen[genannt[0].Id])]);
        }

        /// <summary>Ohne Nummer: bekanntes Konto oder Name, und nur bei genau einer offenen Forderung über diesen Betrag.</summary>
        private Zuordnungsvorschlag? NachZahler(Kontoumsatz u)
        {
            var gleich = forderungen.Where(f => Zahlbar(f) && offen[f.Id] == u.BetragCent).ToList();
            var konto = u.GegenIban is { } i ? gleich.Where(f => f.ZahlerPersonId is { } p && ibans[i].Contains(p)).ToList() : [];
            var woerter = Woerter(u.Gegenname);
            var name = gleich.Where(f => Woerter(f.Zahler) is { Count: > 1 } w && w.IsSubsetOf(woerter)).ToList();
            return konto.Count == 1 ? new($"RE{konto[0].Nummer}, {konto[0].Zahler} (Konto und Betrag passen)", false, [Ueberweisung(konto[0], u.BetragCent)])
                : konto.Count == 0 && name.Count == 1 ? new($"RE{name[0].Nummer}, {name[0].Zahler} (Name und Betrag passen)", false, [Ueberweisung(name[0], u.BetragCent)])
                : null;
        }

        private Zuordnungsvorschlag? Erstattung(Kontoumsatz u)
        {
            var genannt = Genannt(u).Where(f => f.Stand != Forderungsstand.ImEinzug && f.BetragCent - offen[f.Id] >= -u.BetragCent).ToList();
            return genannt.Count != 1 ? null : new($"Erstattung zu RE{genannt[0].Nummer}, {genannt[0].Zahler}", false, [Ueberweisung(genannt[0], u.BetragCent)]);
        }

        private bool Zahlbar(OffeneForderung f) => f.Stand != Forderungsstand.ImEinzug && offen[f.Id] > 0;

        private List<OffeneForderung> Genannt(Kontoumsatz u) => Nummer().Matches(u.Verwendungszweck).Select(m => int.Parse(m.Groups[1].Value)).Distinct()
            .Select(n => nummern.GetValueOrDefault(n)).OfType<OffeneForderung>().ToList();

        private static Zuordnungsziel Ueberweisung(OffeneForderung f, long cent) => new(f.Id, Zahlungsart.Ueberweisung, cent);

        private static HashSet<string> Woerter(string? name) =>
            SepaDatei.Text(name, 200).ToUpperInvariant().Split([' ', ',', '-', '.'], StringSplitOptions.RemoveEmptyEntries).ToHashSet();
    }

    /// <summary>„RE12“, „RE 0012“, auch wenn die Bank „BeitragRE12“ zusammenzieht.</summary>
    [GeneratedRegex(@"(?:(?<!\p{L})|(?<=Beitrag|Bestellung))RE[\s.:-]{0,2}0*(\d{1,9})(?!\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Nummer();
}
