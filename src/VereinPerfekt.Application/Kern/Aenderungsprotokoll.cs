using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Kern;

/// <summary>Ein Vorgang im Änderungsprotokoll (FA-216) mit dem, was er berührt hat, und ob er sich zurücknehmen lässt (FA-226).</summary>
public sealed record Protokollzeile(Guid Id, DateTimeOffset Zeitpunkt, string Art, string Wer, Kanal Kanal, string? Grund, string Betroffen, Freigabe Zuruecknehmen,
    string? Stand);

/// <summary>Eine geänderte Angabe: vorher und nachher, je Gegenstand und Gültigkeit.</summary>
public sealed record Protokolldetail(string Bereich, string Gegenstand, string Gueltig, string Angabe, string? Vorher, string? Nachher);

/// <summary>
/// Änderungsprotokoll über alle Tabellen (FA-216) und allgemeines Zurücknehmen (FA-226). Der Dienst kennt keine Fachtabelle: Er liest aus dem Modell,
/// welche Spalten auf einen <see cref="Vorgang"/> zeigen. Zurücknehmen geht nur, wenn der Vorgang ausschließlich bitemporale Versionen angelegt oder
/// ersetzt hat und keine davon später wieder geändert wurde: Dann ersetzt ein neuer Vorgang seine Versionen und stellt die vorherigen wieder her.
/// Was Ereignisse, Arbeitsdaten oder Geld berührt, nimmt die Fachseite zurück (Storno, Gegenbuchung), nie dieser Dienst.
/// </summary>
public sealed partial class Aenderungsprotokoll(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, IEnumerable<IFachlicheRuecknahme>? fachlich = null)
{
    private readonly IReadOnlyList<IFachlicheRuecknahme> fachlich = [.. fachlich ?? []];

    private static readonly Rolle[] VerwaltendeRollen = [Rolle.Vorstand, Rolle.Geschaeftsfuehrung, Rolle.Systemverwaltung];

    /// <summary>Art des Rücknahme-Vorgangs.</summary>
    public const string Ruecknahme = "Zurückgenommen";

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    public async Task<Freigabe> DarfEinsehenAsync(CancellationToken abbruch = default) =>
        Lesen(await SichtAsync(abbruch) is not null);

    private static Freigabe Lesen(bool darf) =>
        darf
            ? Freigabe.Ja
            : Freigabe.Nein("NICHT_VERWALTEND", "Das Änderungsprotokoll sehen nur Vorstand und Geschäftsführung, Abteilungsleitungen für die Personen ihrer Abteilung.",
                "Vorstand, Geschäftsführung, Abteilungsleitung");

    /// <summary>Was die Automatik heute getan hat, für die Startseite (UC-1802); leer ohne Leserecht am ganzen Protokoll.</summary>
    public async Task<IReadOnlyList<Automatiklauf>?> HeuteAutomatischAsync(CancellationToken abbruch = default)
    {
        if (!await SiehtAllesAsync(abbruch))
        {
            return null;
        }

        var ab = Vereinszeit.Zeitpunkt(Heute.ToDateTime(TimeOnly.MinValue));
        return (await db.Q<Vorgang>().AsNoTracking().Where(v => v.Kanal == Kanal.Automatik && v.Zeitpunkt >= ab).Select(v => new { v.Art, v.Zeitpunkt, v.Regel, v.Grund }).ToListAsync(abbruch))
            .Select(v => new Automatiklauf(v.Art, Vereinszeit.Lokal(v.Zeitpunkt), v.Regel, v.Grund)).ToList();
    }

    /// <summary>Eine Zeile, z. B. für die Rückfrage vor dem Zurücknehmen.</summary>
    public async Task<Protokollzeile> ZeileAsync(Guid id, CancellationToken abbruch = default)
    {
        var s = await SichtOderFehlerAsync(abbruch);
        var v = await Sichtbare(s).FirstOrDefaultAsync(x => x.Id == id, abbruch) ?? throw Unbekannt();
        return (await ZeilenAsync([v], s, abbruch))[0];
    }

    /// <summary>Was der Vorgang an bitemporalen Angaben geändert hat: je Gegenstand und Gültigkeit vorher und nachher.</summary>
    public async Task<IReadOnlyList<Protokolldetail>> DetailAsync(Guid id, CancellationToken abbruch = default)
    {
        var s = await SichtOderFehlerAsync(abbruch);
        var treffer = await TrefferAsync([id], abbruch);
        var details = new List<Protokolldetail>();
        foreach (var typ in treffer.Where(t => t.Bitemporal && (s.Alles || BereicheDerAbteilung.Contains(t.Typ))).Select(t => t.Typ).Distinct())
        {
            var versionen = await VersionenAsync(typ, id, abbruch);
            if (!s.Alles)
            {
                var person = typ.GetProperty(nameof(Personenname.PersonId))!;
                versionen = [.. versionen.Where(v => s.Personen.Contains((Guid)person.GetValue(v)!))];
            }

            var schluessel = typ.GetCustomAttribute<ZeitlichkeitAttribute>()!.Schluessel;
            var felder = typ.GetProperties().Where(p => p.CanWrite && p.DeclaringType != typeof(BitemporaleVersion) && !schluessel.Contains(p.Name) && Einfach(p.PropertyType)).ToList();
            foreach (var gegenstand in versionen.GroupBy(v => string.Join("/", schluessel.Select(s => typ.GetProperty(s)!.GetValue(v)))))
            {
                var name = await GegenstandAsync(typ, schluessel, gegenstand.First(), abbruch);
                var vorher = gegenstand.Where(v => v.ErsetztDurchId == id).OrderBy(v => v.GueltigVon).ToList();
                var nachher = gegenstand.Where(v => v.ErfasstDurchId == id).OrderBy(v => v.GueltigVon).ToList();
                foreach (var neu in nachher)
                {
                    var alt = vorher.FirstOrDefault(a => a.Ueberschneidet(neu.GueltigVon, neu.GueltigBis));
                    if (alt is not null && (alt.GueltigVon, alt.GueltigBis) != (neu.GueltigVon, neu.GueltigBis))
                    {
                        details.Add(new(typ.Name, name, Zeitraum(neu), "Gültigkeit", Zeitraum(alt), Zeitraum(neu)));
                    }

                    details.AddRange(felder.Select(f => (f, a: alt is null ? null : Geschuetzt(typ, f, Text(f.GetValue(alt))), n: Geschuetzt(typ, f, Text(f.GetValue(neu)))))
                        .Where(x => alt is null ? x.n is not null : x.a != x.n)
                        .Select(x => new Protokolldetail(typ.Name, name, Zeitraum(neu), x.f.Name, x.a, x.n)));
                }

                details.AddRange(vorher.Where(a => !nachher.Any(n => n.Ueberschneidet(a.GueltigVon, a.GueltigBis)))
                    .Select(a => new Protokolldetail(typ.Name, name, Zeitraum(a), "Gültigkeit", Zeitraum(a), "beendet")));
            }
        }

        return details;
    }

    /// <summary>Lässt sich der Vorgang allgemein zurücknehmen?</summary>
    public async Task<Freigabe> ZuruecknehmbarAsync(Guid id, CancellationToken abbruch = default)
    {
        var d = await DarfEinsehenAsync(abbruch);
        return d.Erlaubt ? (await ZeileAsync(id, abbruch)).Zuruecknehmen : d;
    }

    /// <summary>
    /// Nimmt den Vorgang zurück: Seine noch aktuellen Versionen werden ersetzt, die von ihm ersetzten wiederhergestellt, alles mit einem neuen Vorgang samt Grund.
    /// Überschneidet sich eine wiederhergestellte Version mit einer späteren Änderung, bricht die Datenbank ab und nichts geschieht.
    /// </summary>
    public async Task<NaechsteSchritte> ZuruecknehmenAsync(Guid id, string grund, CancellationToken abbruch = default)
    {
        if (string.IsNullOrWhiteSpace(grund))
        {
            throw new FachlicherFehler("GRUND_FEHLT", "Bitte einen Grund angeben; er steht im Protokoll.");
        }

        var zeile = await ZeileAsync(id, abbruch);
        zeile.Zuruecknehmen.Sicherstellen();
        var u = db.NeuerVorgang(Ruecknahme, ausfuehrung, zeit, $"{zeile.Art} vom {Vereinszeit.Lokal(zeile.Zeitpunkt).ToString("dd.MM.yyyy HH:mm", CultureInfo.GetCultureInfo("de-DE"))}: {grund.Trim()}");
        u.NimmtZurueckId = id;
        if (fachlich.FirstOrDefault(f => f.Art == zeile.Art) is { } eigen)
        {
            await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
            await eigen.ZuruecknehmenAsync(await db.Q<Vorgang>().AsNoTracking().SingleAsync(v => v.Id == id, abbruch), u, abbruch);
            await SpeichernAsync(abbruch);
            if (transaktion is not null)
            {
                await transaktion.CommitAsync(abbruch);
            }

            return NaechsteSchritte.Mit($"„{zeile.Art}“ ist zurückgenommen; der vorherige Stand gilt wieder.");
        }

        foreach (var typ in (await TrefferAsync([id], abbruch)).Where(t => t.Bitemporal).Select(t => t.Typ).Distinct())
        {
            foreach (var v in await VersionenAsync(typ, id, abbruch, verfolgt: true))
            {
                if (v.ErfasstDurchId == id)
                {
                    (v.ErsetztDurch, v.ErsetztDurchId) = (u, u.Id);
                }
                else
                {
                    var kopie = v.KopieOhneWissen();
                    (kopie.ErfasstDurch, kopie.ErfasstDurchId) = (u, u.Id);
                    db.Add(kopie);
                }
            }
        }

        await SpeichernAsync(abbruch);
        return NaechsteSchritte.Mit($"„{zeile.Art}“ ist zurückgenommen; der vorherige Stand gilt wieder. Die Rücknahme steht selbst im Protokoll und lässt sich ebenso zurücknehmen.");
    }

    private async Task SpeichernAsync(CancellationToken abbruch)
    {
        try
        {
            await db.SaveChangesAsync(abbruch);
        }
        catch (DbUpdateException f) when (f.InnerException?.GetType().GetProperty("SqlState")?.GetValue(f.InnerException) is "23P01" or "23505")
        {
            db.NeuBeginnen();
            throw new FachlicherFehler("SPAETER_GEAENDERT", "Für denselben Zeitraum gibt es inzwischen eine spätere Angabe. Bitte dort ändern statt zurücknehmen.");
        }
    }

    // ---- Auswertung über das Modell ----

    /// <summary>Eine Spalte, die auf einen Vorgang zeigt, mit der Zahl der Zeilen je Vorgang.</summary>
    private sealed record Treffer(Type Typ, string Spalte, Guid VorgangId, int Anzahl, int Ersetzt)
    {
        public bool Bitemporal => typeof(BitemporaleVersion).IsAssignableFrom(Typ) && Spalte is nameof(BitemporaleVersion.ErfasstDurchId) or nameof(BitemporaleVersion.ErsetztDurchId);
    }

    private sealed record Rohtreffer(string Tabelle, string Spalte, Guid VorgangId, int Anzahl, int Ersetzt);

    private List<(Type Typ, string Tabelle, string Spalte)> Verweise() =>
        [.. db.Model.GetEntityTypes().Where(e => Datenbank.Entitaetstypen.Contains(e.ClrType))
            .SelectMany(e => e.GetForeignKeys().Where(f => f.PrincipalEntityType.ClrType == typeof(Vorgang) && f.Properties.Count == 1)
                .Select(f => (e.ClrType, e.GetTableName()!, f.Properties[0].GetColumnName())))
            .Where(x => !(x.ClrType == typeof(Vorgang) && x.Item3 == nameof(Vorgang.NimmtZurueckId)))];

    private async Task<List<Treffer>> TrefferAsync(IReadOnlyCollection<Guid> ids, CancellationToken abbruch)
    {
        var verweise = Verweise();
        var teile = verweise.Select(x =>
        {
            var ersetzt = typeof(BitemporaleVersion).IsAssignableFrom(x.Typ) && x.Spalte == nameof(BitemporaleVersion.ErfasstDurchId) ? "count(\"ErsetztDurchId\")::int" : "0";
            return $"SELECT '{x.Tabelle}' AS \"Tabelle\", '{x.Spalte}' AS \"Spalte\", \"{x.Spalte}\" AS \"VorgangId\", count(*)::int AS \"Anzahl\", {ersetzt} AS \"Ersetzt\" " +
                   $"FROM \"{x.Tabelle}\" WHERE \"{x.Spalte}\" = ANY({{0}}) GROUP BY \"{x.Spalte}\"";
        });
        var sql = FormattableStringFactory.Create(string.Join("\nUNION ALL\n", teile), ids.ToArray());
        var roh = await db.Database.SqlQuery<Rohtreffer>(sql).ToListAsync(abbruch);
        var typen = verweise.ToDictionary(x => (x.Tabelle, x.Spalte), x => x.Typ);
        return [.. roh.Select(r => new Treffer(typen[(r.Tabelle, r.Spalte)], r.Spalte, r.VorgangId, r.Anzahl, r.Ersetzt))];
    }

    private async Task<IReadOnlyList<Protokollzeile>> ZeilenAsync(IReadOnlyList<Vorgang> vorgaenge, Sicht s, CancellationToken abbruch)
    {
        var ids = vorgaenge.Select(v => v.Id).ToList();
        var betroffene = s.Alles ? null : await BetroffeneAsync(ids, s, abbruch);
        var treffer = (await TrefferAsync(ids, abbruch)).ToLookup(t => t.VorgangId);
        var ruecknahmen = (await db.Q<Vorgang>().AsNoTracking().Where(v => v.NimmtZurueckId != null && ids.Contains(v.NimmtZurueckId.Value))
            .Select(v => new { Ziel = v.NimmtZurueckId!.Value, v.Zeitpunkt }).ToListAsync(abbruch)).ToLookup(r => r.Ziel);
        // Wer hat die Versionen ersetzt? Für „später geändert“ gegenüber „zurückgenommen“.
        var personen = vorgaenge.Select(v => v.HandelndePersonId).OfType<Guid>().Distinct().ToList();
        var namen = await Personenverbleib.LetzteNamenAsync(db, personen, abbruch);
        return [.. vorgaenge.Select(v =>
        {
            var t = treffer[v.Id].ToList();
            var wer = v.HandelndePersonId is { } p ? namen.GetValueOrDefault(p, "Unbekannt") : v.Kanal == Kanal.Automatik ? $"Automatik{(v.Regel is null ? "" : $" ({v.Regel})")}" : Anzeige(v.Kanal);
            var zurueck = ruecknahmen[v.Id].FirstOrDefault();
            var freigabe = fachlich.Any(f => f.Art == v.Art)
                ? zurueck is null ? Freigabe.Ja : Pruefen(t, true)
                : Pruefen(t, zurueck is not null);
            return new Protokollzeile(v.Id, v.Zeitpunkt, v.Art, wer, v.Kanal, v.Grund, betroffene is null ? Betroffen(t) : betroffene.GetValueOrDefault(v.Id, ""),
                betroffene is null ? freigabe : Freigabe.Nein("NUR_LESEN", "Zurücknehmen können Vorstand und Geschäftsführung.", "Vorstand, Geschäftsführung"),
                zurueck is not null ? $"zurückgenommen am {Vereinszeit.Lokal(zurueck.Zeitpunkt):dd.MM.yyyy}" : null);
        })];
    }

    private static Freigabe Pruefen(List<Treffer> treffer, bool schonZurueck)
    {
        if (schonZurueck)
        {
            return Freigabe.Nein("SCHON_ZURUECK", "Dieser Vorgang ist schon zurückgenommen. Bei Bedarf die Rücknahme zurücknehmen.");
        }

        if (treffer.Count == 0)
        {
            return Freigabe.Nein("NICHTS_GEAENDERT", "Dieser Vorgang hat keine Daten geändert (z. B. eine Ausgabe oder eine Benachrichtigung).");
        }

        if (treffer.Any(t => !t.Bitemporal))
        {
            var bereiche = string.Join(", ", treffer.Where(t => !t.Bitemporal).Select(t => t.Typ.Name).Distinct());
            return Freigabe.Nein("FACHLICH_ZURUECKNEHMEN", $"Dieser Vorgang hat auch Ereignisse oder Arbeitsstände festgehalten ({bereiche}). Zurücknehmen geht dort, wo er entstanden ist, z. B. mit Storno oder Widerruf.");
        }

        return treffer.Any(t => t.Ersetzt > 0)
            ? Freigabe.Nein("SPAETER_GEAENDERT", "Angaben aus diesem Vorgang wurden später wieder geändert. Bitte den späteren Vorgang zurücknehmen oder die Angabe direkt ändern.")
            : Freigabe.Ja;
    }

    private static string Betroffen(List<Treffer> treffer) =>
        string.Join(", ", treffer.GroupBy(t => t.Typ.Name).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g =>
        {
            var neu = g.Where(t => t.Spalte is nameof(BitemporaleVersion.ErfasstDurchId) or "AngelegtDurchId" or "VorgangId").Sum(t => t.Anzahl);
            var ersetzt = g.Where(t => t.Spalte is nameof(BitemporaleVersion.ErsetztDurchId) or "GeaendertDurchId").Sum(t => t.Anzahl);
            var sonst = g.Sum(t => t.Anzahl) - neu - ersetzt;
            var teile = new[] { neu > 0 ? $"{neu} neu" : null, ersetzt > 0 ? $"{ersetzt} ersetzt" : null, sonst > 0 ? $"{sonst} beendet" : null }.OfType<string>();
            return $"{g.Key} ({string.Join(", ", teile)})";
        }));

    private async Task<List<BitemporaleVersion>> VersionenAsync(Type typ, Guid id, CancellationToken abbruch, bool verfolgt = false) =>
        await (Task<List<BitemporaleVersion>>)typeof(Aenderungsprotokoll).GetMethod(nameof(VersionenVonAsync), BindingFlags.NonPublic | BindingFlags.Instance)!
            .MakeGenericMethod(typ).Invoke(this, [id, verfolgt, abbruch])!;

    private async Task<List<BitemporaleVersion>> VersionenVonAsync<T>(Guid id, bool verfolgt, CancellationToken abbruch) where T : BitemporaleVersion
    {
        var q = db.Set<T>().Where(v => v.ErfasstDurchId == id || v.ErsetztDurchId == id);
        return [.. await (verfolgt ? q : q.AsNoTracking()).ToListAsync(abbruch)];
    }

    private async Task<string> GegenstandAsync(Type typ, IReadOnlyList<string> schluessel, BitemporaleVersion v, CancellationToken abbruch)
    {
        var teile = new List<string>();
        foreach (var s in schluessel)
        {
            var wert = typ.GetProperty(s)!.GetValue(v);
            if (s.EndsWith("PersonId", StringComparison.Ordinal) && wert is Guid p)
            {
                teile.Add((await Personenverbleib.LetzteNamenAsync(db, [p], abbruch)).GetValueOrDefault(p, "Person"));
            }
            else if (wert is not Guid)
            {
                teile.Add(Text(wert) ?? "");
            }
        }

        return teile.Count == 0 ? typ.Name : string.Join(" · ", teile);
    }

    /// <summary>Sensible Angaben (Konto, Anschrift …) nur angedeutet, besondere Kategorien (Art. 9, Teilhabe) gar nicht: Das Protokoll ist keine Hintertür.</summary>
    private static string? Geschuetzt(Type typ, PropertyInfo feld, string? wert)
    {
        var stufe = feld.GetCustomAttribute<SchutzstufeAttribute>()?.Stufe ?? typ.GetCustomAttribute<SchutzstufeAttribute>()?.Stufe ?? Schutzstufe.ImVerein;
        return wert is null ? null : stufe switch
        {
            Schutzstufe.Besonders => "(geschützt)",
            Schutzstufe.Sensibel when wert.Length > 8 => $"{wert[..4]} … {wert[^2..]}",
            Schutzstufe.Sensibel => "…",
            _ => wert,
        };
    }

    private static bool Einfach(Type t)
    {
        t = Nullable.GetUnderlyingType(t) ?? t;
        return t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal) || t == typeof(DateOnly) || t == typeof(TimeOnly) || t == typeof(DateTimeOffset) || t == typeof(Guid);
    }

    private static string? Text(object? wert) => wert switch
    {
        null => null,
        string s => s.Length == 0 ? null : s,
        bool b => b ? "ja" : "nein",
        DateOnly d => d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture),
        DateTimeOffset z => Vereinszeit.Lokal(z).ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture),
        Guid => "(Verweis)",
        Enum e => Anzeige(e),
        IFormattable f => f.ToString(null, CultureInfo.GetCultureInfo("de-DE")),
        _ => wert.ToString(),
    };

    private static string Zeitraum(BitemporaleVersion v) =>
        $"ab {v.GueltigVon:dd.MM.yyyy}{(v.GueltigBis is { } b ? $" bis {b.AddDays(-1):dd.MM.yyyy}" : "")}";

    private static string Anzeige(Enum e) =>
        e.GetType().GetField(e.ToString())?.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>()?.Description ?? e.ToString();

    private static FachlicherFehler Unbekannt() => new("VORGANG_UNBEKANNT", "Diesen Vorgang gibt es nicht.");
}
