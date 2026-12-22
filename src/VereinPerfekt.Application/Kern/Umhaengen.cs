using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Application.Kern;

/// <summary>Eine Spalte, die auf eine Tabelle zeigt, z. B. Turniermannschaft.OrganisationId → Organisation.</summary>
public sealed record Verweis(Type Typ, string Tabelle, string Spalte, Zeitlichkeitsart Art);

/// <summary>
/// Hängt beim Zusammenführen doppelter Einträge alle Verweise vom doppelten auf den bleibenden um und nimmt das genau zurück (FA-232). Kennt keine
/// Fachtabelle: Die Verweise ergeben sich aus dem Modell. Bitemporale Sätze bekommen eine neue Version, Arbeitsdaten werden mit Vorgang geändert,
/// Ereignisse und Stammsätze ausnahmsweise in der Zeile umgehängt (architektur.md). Jede Zeile steht als <see cref="Umhaengung"/> am Vorgang.
/// </summary>
public static class Umhaengen
{
    /// <summary>Alle Spalten, die auf <paramref name="ziel"/> zeigen, außer denen in <paramref name="ziel"/> selbst.</summary>
    public static IReadOnlyList<Verweis> Verweise(Datenbank db, Type ziel)
    {
        ArgumentNullException.ThrowIfNull(db);
        return [.. db.Model.GetEntityTypes().Where(e => Datenbank.Entitaetstypen.Contains(e.ClrType) && e.ClrType != ziel)
            .SelectMany(e => e.GetForeignKeys().Where(f => f.PrincipalEntityType.ClrType == ziel && f.Properties.Count == 1)
                .Select(f => new Verweis(e.ClrType, e.GetTableName()!, f.Properties[0].GetColumnName(), e.ClrType.GetCustomAttribute<ZeitlichkeitAttribute>()!.Art)))
            .OrderBy(v => v.Typ.Name, StringComparer.Ordinal)];
    }

    /// <summary>Zeilen mit Verweis auf <paramref name="id"/>, je Tabelle gezählt (bitemporal nur aktuelle Versionen).</summary>
    public static async Task<IReadOnlyList<(Verweis Verweis, int Anzahl)>> ZaehlenAsync(Datenbank db, Type ziel, Guid id, CancellationToken abbruch)
    {
        var ergebnis = new List<(Verweis, int)>();
        foreach (var v in Verweise(db, ziel))
        {
            if ((await IdsAsync(db, v, id, abbruch)).Count is > 0 and var n)
            {
                ergebnis.Add((v, n));
            }
        }

        return ergebnis;
    }

    /// <summary>
    /// Hängt um. Zeilen, die am bleibenden Eintrag eine Eindeutigkeit verletzen würden (z. B. beide haben ein Wappen), bleiben beim doppelten;
    /// die Rückgabe nennt sie. Speichert nicht; Ereignisse und Stammsätze ändert es sofort per SQL, also nur in einer Transaktion aufrufen.
    /// </summary>
    public static async Task<IReadOnlyList<string>> AusfuehrenAsync(Datenbank db, Type ziel, Guid von, Guid nach, Vorgang vorgang, CancellationToken abbruch)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(vorgang);
        var geblieben = new List<string>();
        foreach (var v in Verweise(db, ziel))
        {
            var ids = await IdsAsync(db, v, von, abbruch);
            if (ids.Count == 0)
            {
                continue;
            }

            var eigenschaft = v.Typ.GetProperty(PropertyName(db, v))!;
            var zeilen = await LadenAsync(db, v.Typ, ids, v.Art is Zeitlichkeitsart.Bitemporal or Zeitlichkeitsart.Arbeitsdaten, abbruch);
            var eindeutig = db.Model.FindEntityType(v.Typ)!.GetIndexes().Where(i => i.IsUnique && i.Properties.Any(p => p.Name == eigenschaft.Name)).ToList();
            var dort = eindeutig.Count == 0 ? [] : await LadenAsync(db, v.Typ, await IdsAsync(db, v, nach, abbruch), false, abbruch);
            var sql = new List<Guid>();
            foreach (var z in zeilen)
            {
                if (eindeutig.Any(i => dort.Any(d => Gleich(i, eigenschaft.Name, z, d))))
                {
                    geblieben.Add(Lesbar(v.Typ.Name));
                    continue;
                }

                var u = new Umhaengung { Tabelle = v.Typ.Name, Spalte = v.Spalte, ZeileId = Id(z) };
                u.Durch(vorgang);
                switch (z)
                {
                    case BitemporaleVersion alt:
                        var neu = alt.KopieOhneWissen();
                        eigenschaft.SetValue(neu, nach);
                        (neu.ErfasstDurch, neu.ErfasstDurchId, neu.Erfassungsart) = (vorgang, vorgang.Id, Erfassungsart.Korrektur);
                        (alt.ErsetztDurch, alt.ErsetztDurchId) = (vorgang, vorgang.Id);
                        db.Add(neu);
                        u.NeueZeileId = neu.Id;
                        break;
                    case Arbeitsdatensatz a:
                        eigenschaft.SetValue(a, nach);
                        a.GeaendertVon(vorgang);
                        break;
                    default:
                        sql.Add(Id(z));
                        break;
                }

                db.Add(u);
            }

            await SqlUmhaengenAsync(db, v, sql, von, nach, abbruch);
        }

        return [.. geblieben.Distinct()];
    }

    /// <summary>Nimmt das Umhängen des Vorgangs zurück. Wurde eine neue Version später ersetzt, bricht es mit SPAETER_GEAENDERT ab.</summary>
    public static async Task ZuruecknehmenAsync(Datenbank db, Type ziel, Guid von, Guid nach, Guid vorgangId, Vorgang ruecknahme, CancellationToken abbruch)
    {
        ArgumentNullException.ThrowIfNull(db);
        var umgehaengt = await db.Q<Umhaengung>().AsNoTracking().Where(u => u.VorgangId == vorgangId).ToListAsync(abbruch);
        var verweise = Verweise(db, ziel).ToDictionary(v => (v.Typ.Name, v.Spalte));
        var sql = new List<(Verweis, List<Guid>)>();
        foreach (var g in umgehaengt.GroupBy(u => (u.Tabelle, u.Spalte)))
        {
            var v = verweise.GetValueOrDefault(g.Key) ?? throw new FachlicherFehler("MODELL_GEAENDERT", $"Die Tabelle {g.Key.Tabelle} gibt es so nicht mehr.");
            var eigenschaft = v.Typ.GetProperty(PropertyName(db, v))!;
            switch (v.Art)
            {
                case Zeitlichkeitsart.Bitemporal:
                    var neue = await LadenAsync(db, v.Typ, [.. g.Select(u => u.NeueZeileId!.Value)], true, abbruch);
                    var alte = (await LadenAsync(db, v.Typ, [.. g.Select(u => u.ZeileId)], false, abbruch)).ToDictionary(Id);
                    foreach (var u in g)
                    {
                        var neu = (BitemporaleVersion)neue.Single(n => Id(n) == u.NeueZeileId);
                        if (neu.ErsetztDurchId is not null)
                        {
                            throw new FachlicherFehler("SPAETER_GEAENDERT", $"{Lesbar(v.Typ.Name)} wurde nach dem Zusammenführen wieder geändert. Bitte dort ändern statt zurücknehmen.");
                        }

                        (neu.ErsetztDurch, neu.ErsetztDurchId) = (ruecknahme, ruecknahme.Id);
                        var wieder = ((BitemporaleVersion)alte[u.ZeileId]).KopieOhneWissen();
                        (wieder.ErfasstDurch, wieder.ErfasstDurchId, wieder.Erfassungsart) = (ruecknahme, ruecknahme.Id, Erfassungsart.Korrektur);
                        db.Add(wieder);
                    }

                    break;
                case Zeitlichkeitsart.Arbeitsdaten:
                    foreach (var a in (await LadenAsync(db, v.Typ, [.. g.Select(u => u.ZeileId)], true, abbruch)).Cast<Arbeitsdatensatz>()
                                 .Where(a => Equals(eigenschaft.GetValue(a), eigenschaft.PropertyType == typeof(Guid) ? nach : (Guid?)nach)))
                    {
                        eigenschaft.SetValue(a, von);
                        a.GeaendertVon(ruecknahme);
                    }

                    break;
                default:
                    sql.Add((v, [.. g.Select(u => u.ZeileId)]));
                    break;
            }
        }

        foreach (var (v, ids) in sql)
        {
            await SqlUmhaengenAsync(db, v, ids, nach, von, abbruch);
        }
    }

    /// <summary>Klassenname mit Umlauten, z. B. „Verbandszugehoerigkeit“ → „Verbandszugehörigkeit“ (nicht nach q, e, a: „Quelle“, „Steuer“).</summary>
    public static string Lesbar(string typ) =>
        System.Text.RegularExpressions.Regex.Replace(typ, "(?<![qQeEaA])(ae|oe|ue)", m => m.Value switch { "ae" => "ä", "oe" => "ö", _ => "ü" });

    private static string PropertyName(Datenbank db, Verweis v) =>
        db.Model.FindEntityType(v.Typ)!.GetProperties().Single(p => p.GetColumnName() == v.Spalte).Name;

    private static Guid Id(object zeile) => (Guid)zeile.GetType().GetProperty("Id")!.GetValue(zeile)!;

    private static bool Gleich(IIndex index, string spalte, object a, object b) =>
        (a is not BeendbarerArbeitsdatensatz x || (!x.Beendet && !((BeendbarerArbeitsdatensatz)b).Beendet))
        && index.Properties.Where(p => p.Name != spalte).All(p => Equals(p.PropertyInfo!.GetValue(a), p.PropertyInfo.GetValue(b)));

    private static async Task<List<Guid>> IdsAsync(Datenbank db, Verweis v, Guid id, CancellationToken abbruch)
    {
        var aktuell = v.Art == Zeitlichkeitsart.Bitemporal ? " AND \"ErsetztDurchId\" IS NULL" : "";
        return await db.Database.SqlQuery<Guid>(FormattableStringFactory.Create($"SELECT \"Id\" AS \"Value\" FROM \"{v.Tabelle}\" WHERE \"{v.Spalte}\" = {{0}}{aktuell}", id))
            .ToListAsync(abbruch);
    }

    private static Task SqlUmhaengenAsync(Datenbank db, Verweis v, List<Guid> ids, Guid von, Guid nach, CancellationToken abbruch) =>
        ids.Count == 0
            ? Task.CompletedTask
            : db.Database.ExecuteSqlAsync(FormattableStringFactory.Create($"UPDATE \"{v.Tabelle}\" SET \"{v.Spalte}\" = {{0}} WHERE \"Id\" = ANY({{1}}) AND \"{v.Spalte}\" = {{2}}", nach, ids.ToArray(), von), abbruch);

    private static async Task<List<object>> LadenAsync(Datenbank db, Type typ, List<Guid> ids, bool verfolgen, CancellationToken abbruch) =>
        ids.Count == 0 ? [] : await (Task<List<object>>)typeof(Umhaengen).GetMethod(nameof(LadenVonAsync), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(typ).Invoke(null, [db, ids, verfolgen, abbruch])!;

    private static async Task<List<object>> LadenVonAsync<T>(Datenbank db, List<Guid> ids, bool verfolgen, CancellationToken abbruch) where T : class
    {
        var q = db.Set<T>().Where(x => ids.Contains(EF.Property<Guid>(x, "Id")));
        return [.. await (verfolgen ? q : q.AsNoTracking()).ToListAsync(abbruch)];
    }
}
