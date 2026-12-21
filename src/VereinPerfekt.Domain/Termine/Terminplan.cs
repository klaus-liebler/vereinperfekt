using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace VereinPerfekt.Domain.Termine;

/// <summary>Benennt einen Termin: Regeltermin und Tag, an dem er eigentlich stattfände, oder Zusatztermin. Steht so im Link.</summary>
public readonly record struct Terminschluessel(Guid Id, DateOnly? Plantag)
{
    private const string Tagformat = "yyyyMMdd";

    public override string ToString() =>
        Plantag is { } t ? $"{Id:N}-{t.ToString(Tagformat, CultureInfo.InvariantCulture)}" : Id.ToString("N");

    public static Terminschluessel? Lesen(string? text)
    {
        var teile = (text ?? string.Empty).Split('-');
        if (teile.Length > 2 || !Guid.TryParseExact(teile[0], "N", out var id))
        {
            return null;
        }

        return teile.Length == 1 ? new(id, null)
            : DateOnly.TryParseExact(teile[1], Tagformat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var tag) ? new(id, tag) : null;
    }

    /// <summary>Gleichbleibende Kennung für Kalender-Apps, auch wenn zu dem Termin nichts gespeichert ist.</summary>
    public Guid Kennung => Plantag is null ? Id : new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(ToString())).AsSpan(0, 16));
}

/// <summary>Ein Termin im Plan, wie er stattfindet oder ausfällt.</summary>
/// <param name="Schluessel">Benennt den Termin.</param>
/// <param name="EinheitId">Gruppe.</param>
/// <param name="Datum">Tag, an dem er stattfindet (bei Verlegung der neue).</param>
/// <param name="Beginn">Beginn.</param>
/// <param name="Ende">Ende.</param>
/// <param name="RaumId">Raum, falls festgelegt.</param>
/// <param name="Abweichung">Was zu diesem Tag gespeichert ist.</param>
/// <param name="Verlegt">Weicht in Tag, Zeit oder Raum vom Regeltermin ab.</param>
/// <param name="Ausfall">Warum er ausfällt; leer = findet statt.</param>
public sealed record Terminvorkommen(Terminschluessel Schluessel, Guid EinheitId, DateOnly Datum, TimeOnly Beginn, TimeOnly Ende, Guid? RaumId,
    Gruppentermin? Abweichung, bool Verlegt, string? Ausfall)
{
    public DateTime BeginntAm => Datum.ToDateTime(Beginn);

    /// <summary>Liegt das Ende vor dem Beginn, endet der Termin am nächsten Tag.</summary>
    public DateTime EndetAm => Datum.AddDays(Ende < Beginn ? 1 : 0).ToDateTime(Ende);
}

/// <summary>
/// Berechnet die einzelnen Termine aus Regelterminen, Abweichungen, Zusatzterminen, Ferien und Raumsperren (FA-702) und findet Doppelbelegungen
/// (UC-706). Rein deterministisch, ohne Datenbank.
/// </summary>
/// <param name="Regeltermine">Alle Regeltermine.</param>
/// <param name="Angaben">Ihre aktuellen Versionen.</param>
/// <param name="Gruppentermine">Zusatztermine und Abweichungen, beendete mit ihrem Vorgang.</param>
/// <param name="Ferien">Laufende Ferien der Einheiten.</param>
/// <param name="Raumsperren">Laufende Raumsperren.</param>
/// <param name="Einheiten">Einheit → übergeordnete Einheit.</param>
/// <param name="Raeume">Raum → übergeordneter Raum.</param>
public sealed record Terminplan(IReadOnlyList<Regeltermin> Regeltermine, IReadOnlyList<Regelterminangaben> Angaben, IReadOnlyList<Gruppentermin> Gruppentermine,
    IReadOnlyList<Ferienzeit> Ferien, IReadOnlyList<Raumsperre> Raumsperren, IReadOnlyDictionary<Guid, Guid?> Einheiten, IReadOnlyDictionary<Guid, Guid?> Raeume)
{
    public const string OhneGrund = "Ohne Angabe eines Grundes";

    /// <summary>So lange darf ein Termin über Mitternacht höchstens dauern; länger ist es eher ein Tippfehler (18:00 bis 17:30).</summary>
    public static readonly TimeSpan NachtsHoechstens = TimeSpan.FromHours(12);

    public static bool ZeitenGueltig(TimeOnly beginn, TimeOnly ende) => ende > beginn || (ende < beginn && ende - beginn <= NachtsHoechstens);

    public static Wochentag Tag(DateOnly d) => (Wochentag)(((int)d.DayOfWeek + 6) % 7);

    /// <summary>Termine im Zeitraum (Tage einschließlich), auch ausgefallene, nach Zeit geordnet.</summary>
    public IReadOnlyList<Terminvorkommen> Vorkommen(DateOnly von, DateOnly bis, IReadOnlySet<Guid>? einheiten = null)
    {
        var ergebnis = new List<Terminvorkommen>();
        var angaben = Angaben.ToLookup(a => a.RegelterminId);
        var abweichungen = Gruppentermine.Where(g => g.RegelterminId is not null).ToLookup(g => g.RegelterminId!.Value);
        foreach (var r in Regeltermine.Where(r => einheiten?.Contains(r.EinheitId) != false))
        {
            var jeTag = abweichungen[r.Id].ToDictionary(g => g.Datum);
            // Auch Tage außerhalb des Zeitraums, die in ihn hinein verlegt sind
            var tage = jeTag.Values.Where(g => g.NeuesDatum >= von && g.NeuesDatum <= bis).Select(g => g.Datum).ToHashSet();
            foreach (var a in angaben[r.Id])
            {
                for (var d = Erster(a.GueltigVon > von ? a.GueltigVon : von, a.Wochentag); d <= bis && a.GiltAm(d); d = d.AddDays(7))
                {
                    tage.Add(d);
                }
            }

            foreach (var plantag in tage)
            {
                if (angaben[r.Id].FirstOrDefault(a => a.GiltAm(plantag) && a.Wochentag == Tag(plantag)) is { } regel
                    && Aus(r, regel, plantag, jeTag.GetValueOrDefault(plantag)) is var v && v.Datum >= von && v.Datum <= bis)
                {
                    ergebnis.Add(v);
                }
            }
        }

        foreach (var g in Gruppentermine.Where(g => g.EinheitId is { } e && g.Datum >= von && g.Datum <= bis && einheiten?.Contains(e) != false))
        {
            ergebnis.Add(new(new(g.Id, null), g.EinheitId!.Value, g.Datum, g.Beginn!.Value, g.Ende!.Value, g.RaumId, g, false,
                Abgesagt(g) ?? Gesperrt(g.RaumId, g.Datum)?.Bezeichnung));
        }

        return ergebnis.OrderBy(v => v.Datum).ThenBy(v => v.Beginn).ThenBy(v => v.Ende).ThenBy(v => v.Schluessel.Id).ToList();
    }

    /// <summary>Der eine Termin; <c>null</c>, wenn es ihn nicht (mehr) gibt.</summary>
    public Terminvorkommen? Finden(Terminschluessel schluessel)
    {
        if (schluessel.Plantag is not { } plantag)
        {
            return Gruppentermine.FirstOrDefault(g => g.Id == schluessel.Id && g.EinheitId is not null) is { } g
                ? Vorkommen(g.Datum, g.Datum).Single(v => v.Schluessel == schluessel) : null;
        }

        var r = Regeltermine.FirstOrDefault(x => x.Id == schluessel.Id);
        var regel = Angaben.FirstOrDefault(a => a.RegelterminId == schluessel.Id && a.GiltAm(plantag) && a.Wochentag == Tag(plantag));
        return r is null || regel is null ? null : Aus(r, regel, plantag, Gruppentermine.FirstOrDefault(g => g.RegelterminId == r.Id && g.Datum == plantag));
    }

    private Terminvorkommen Aus(Regeltermin r, Regelterminangaben regel, DateOnly plantag, Gruppentermin? g)
    {
        var datum = g?.NeuesDatum ?? plantag;
        var (beginn, ende, raum) = (g?.Beginn ?? regel.Beginn, g?.Ende ?? regel.Ende, g?.RaumId ?? regel.RaumId);
        // Wer einen Termin eigens auf einen Ferientag legt, meint das so
        var ferien = regel.AuchInFerien || datum != plantag ? null
            : Ferien.FirstOrDefault(f => f.Umfasst(datum) && Gehoert(r.EinheitId, f.EinheitId, Einheiten));
        return new(new(r.Id, plantag), r.EinheitId, datum, beginn, ende, raum, g,
            datum != plantag || beginn != regel.Beginn || ende != regel.Ende || raum != regel.RaumId,
            (g is null ? null : Abgesagt(g)) ?? ferien?.Bezeichnung ?? Gesperrt(raum, datum)?.Bezeichnung);
    }

    private static string? Abgesagt(Gruppentermin g) => g.Beendet ? g.BeendetDurch?.Grund ?? OhneGrund : null;

    private Raumsperre? Gesperrt(Guid? raum, DateOnly tag) =>
        raum is not { } r ? null : Raumsperren.FirstOrDefault(s => s.Umfasst(tag) && Ueberschneidet(r, s.RaumId));

    /// <summary>Belegen sich zwei Räume gegenseitig? Derselbe Raum oder einer ist Teil des anderen (Drittel und ganze Halle, nicht zwei Drittel).</summary>
    public bool Ueberschneidet(Guid a, Guid b) => Gehoert(a, b, Raeume) || Gehoert(b, a, Raeume);

    /// <summary>Gehört <paramref name="kind"/> zu <paramref name="oben"/> oder ist es selbst?</summary>
    public static bool Gehoert(Guid kind, Guid oben, IReadOnlyDictionary<Guid, Guid?> eltern)
    {
        ArgumentNullException.ThrowIfNull(eltern);
        var gesehen = new HashSet<Guid>();
        for (Guid? e = kind; e is { } id && gesehen.Add(id); e = eltern.GetValueOrDefault(id))
        {
            if (id == oben)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Doppelbelegungen: zwei stattfindende Termine zur selben Zeit im selben Raum oder in einem Raum und seinem Teil, auch über Mitternacht.</summary>
    public IReadOnlyList<(Terminvorkommen A, Terminvorkommen B)> Konflikte(IEnumerable<Terminvorkommen> vorkommen)
    {
        ArgumentNullException.ThrowIfNull(vorkommen);
        var liste = vorkommen.Where(v => v.Ausfall is null && v.RaumId is not null).OrderBy(v => v.BeginntAm).ToList();
        return liste.SelectMany((a, i) => liste.Skip(i + 1).TakeWhile(b => b.BeginntAm < a.EndetAm)
            .Where(b => Ueberschneidet(a.RaumId!.Value, b.RaumId!.Value)).Select(b => (a, b))).ToList();
    }

    private static DateOnly Erster(DateOnly ab, Wochentag tag) => ab.AddDays(((int)tag - (int)Tag(ab) + 7) % 7);
}
