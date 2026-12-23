using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Teilhabe;
using VereinPerfekt.Domain.Gemeinsam;
using CorePerfect.Personen;

namespace VereinPerfekt.Application.Kern;

/// <summary>Eine Spalte, die auf eine Tabelle zeigt, z. B. Turniermannschaft.OrganisationId → Organisation.</summary>
public sealed record Verweis(Type Typ, string Tabelle, string Spalte, Zeitlichkeitsart Art);

/// <summary>Was mit den Zeilen einer Tabelle geschieht: übernommen, entfällt (der bleibende Eintrag hat schon eine Angabe) oder bleibt beim alten.</summary>
public sealed record Umhaengeposten(string Tabelle, string Spalte, int Uebernommen, int Entfaellt, int Verbleibt);

/// <summary>Abweichung einer Tabelle von den allgemeinen Regeln.</summary>
/// <param name="Dasselbe">Nur bitemporal: Meinen zwei Angaben dasselbe? Vorgabe: gleicher Schlüssel aus <see cref="ZeitlichkeitAttribute"/>.</param>
/// <param name="Anpassen">Nur bitemporal: ändert die neue Version, bekommt dazu die Versionen des bleibenden Eintrags (z. B. nächste Reihenfolge).</param>
/// <param name="ZeilenZusammenfuehren">Stammsatz, den es am bleibenden Eintrag schon gibt: auch dessen Versionen dort zusammenführen, statt sie beim alten zu lassen.</param>
public sealed record Umhaengeregel(Func<BitemporaleVersion, BitemporaleVersion, bool>? Dasselbe = null,
    Action<BitemporaleVersion, IReadOnlyList<BitemporaleVersion>>? Anpassen = null, bool ZeilenZusammenfuehren = false);

/// <summary>
/// Führt beim Zusammenführen doppelter Einträge alle Verweise auf den bleibenden über und nimmt das genau zurück (FA-232, FA-233). Kennt keine
/// Fachtabelle: Die Verweise ergeben sich aus dem Modell. Der bleibende Eintrag hat immer recht (<see cref="Zusammenfuehrung"/>):
/// <list type="bullet">
/// <item><b>Bitemporal:</b> Die Versionen des doppelten werden ersetzt; nur für Zeiträume ohne Angabe am bleibenden entsteht dort eine neue.</item>
/// <item><b>Arbeitsdaten:</b> mit Vorgang umgehängt. Gibt es am bleibenden schon eine gültige und ist nur eine erlaubt, endet die doppelte.</item>
/// <item><b>Ereignisse und Stammsätze:</b> ausnahmsweise in der Zeile umgehängt (architektur.md); was eindeutig sein muss, bleibt beim doppelten.</item>
/// </list>
/// Verschlüsselte Texte, die an ihren Eintrag gebunden sind (<c>Bindung</c>), werden dabei neu verschlüsselt. Was die Zeile selbst ändert, steht als <see cref="Umhaengung"/> am Vorgang; ersetzte und beendete Zeilen nennen den Vorgang ohnehin.
/// </summary>
public static partial class Umhaengen
{
    /// <summary>Alle Spalten, die auf <paramref name="ziel"/> zeigen, außer denen in <paramref name="ziel"/> selbst.</summary>
    public static IReadOnlyList<Verweis> Verweise(Datenbank db, Type ziel)
    {
        ArgumentNullException.ThrowIfNull(db);
        return [.. db.Model.GetEntityTypes().Where(e => Datenbank.Entitaetstypen.Contains(e.ClrType) && e.ClrType != ziel)
            .SelectMany(e => e.GetForeignKeys().Where(f => f.PrincipalEntityType.ClrType == ziel && f.Properties.Count == 1)
                .Select(f => new Verweis(e.ClrType, e.GetTableName()!, f.Properties[0].GetColumnName(), Art(e.ClrType))))
            .OrderBy(v => v.Typ.Name, StringComparer.Ordinal)];
    }

    /// <summary>
    /// Führt über. Speichert nicht; Ereignisse und Stammsätze ändert es sofort per SQL, also nur in einer Transaktion aufrufen. Lehnt ab, wenn eine
    /// Zeile beide Einträge miteinander verbindet (Elternteil und Kind): Dann sind es zwei.
    /// </summary>
    public static async Task<IReadOnlyList<Umhaengeposten>> AusfuehrenAsync(Datenbank db, Type ziel, Guid von, Guid nach, Vorgang vorgang,
        IReadOnlyDictionary<Type, Umhaengeregel>? regeln = null, IReadOnlySet<Type>? ohne = null, IFeldschutz? feldschutz = null, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(vorgang);
        var posten = new List<Umhaengeposten>();
        foreach (var tabelle in Verweise(db, ziel).Where(v => ohne?.Contains(v.Typ) != true).GroupBy(v => v.Typ))
        {
            var spalten = tabelle.ToList();
            var zeilen = await ZeilenAsync(db, spalten, von, verfolgen: spalten[0].Art is Zeitlichkeitsart.Bitemporal or Zeitlichkeitsart.Arbeitsdaten, abbruch);
            if (zeilen.Count == 0)
            {
                continue;
            }

            if (zeilen.Any(z => spalten.Any(s => Equals(Wert(z, s.Spalte), nach))))
            {
                throw new FachlicherFehler("VERBUNDEN", $"Die beiden Einträge sind miteinander verbunden ({Lesbar(tabelle.Key.Name)}), es sind also zwei. Stimmt die Verbindung nicht, bitte zuerst dort ändern.");
            }

            var t = new Tabelle(db, spalten, von, nach, vorgang, regeln?.GetValueOrDefault(tabelle.Key), feldschutz);
            posten.Add(spalten[0].Art == Zeitlichkeitsart.Bitemporal
                ? await t.VersionenAsync(zeilen, abbruch)
                : await t.ZeilenAsync(zeilen, abbruch));
        }

        return posten;
    }

    /// <summary>
    /// Nimmt alles zurück, was <see cref="AusfuehrenAsync"/> mit diesem Vorgang getan hat, und was sonst mit ihm bitemporal erfasst wurde. Wurde eine
    /// übernommene Version später geändert, bricht es mit SPAETER_GEAENDERT ab. Speichert nicht.
    /// </summary>
    public static async Task ZuruecknehmenAsync(Datenbank db, Guid von, Guid nach, Guid vorgangId, Vorgang ruecknahme, CancellationToken abbruch, IFeldschutz? feldschutz = null)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(ruecknahme);
        foreach (var typ in Datenbank.Entitaetstypen.Where(t => typeof(BitemporaleVersion).IsAssignableFrom(t)))
        {
            foreach (var v in (await MitVorgangAsync(db, typ, [nameof(BitemporaleVersion.ErfasstDurchId), nameof(BitemporaleVersion.ErsetztDurchId)], vorgangId, abbruch)).Cast<BitemporaleVersion>())
            {
                if (v.ErsetztDurchId == vorgangId)
                {
                    var wieder = v.KopieOhneWissen();
                    (wieder.ErfasstDurch, wieder.ErfasstDurchId, wieder.Erfassungsart) = (ruecknahme, ruecknahme.Id, Erfassungsart.Korrektur);
                    db.Add(wieder);
                }
                else if (v.ErsetztDurchId is null)
                {
                    (v.ErsetztDurch, v.ErsetztDurchId) = (ruecknahme, ruecknahme.Id);
                }
                else
                {
                    throw new FachlicherFehler("SPAETER_GEAENDERT", $"{Lesbar(typ.Name)} wurde nach dem Zusammenführen wieder geändert. Bitte dort ändern statt zurücknehmen.");
                }
            }
        }

        foreach (var typ in Datenbank.Entitaetstypen.Where(t => typeof(BeendbarerArbeitsdatensatz).IsAssignableFrom(t)))
        {
            foreach (var b in (await MitVorgangAsync(db, typ, [nameof(BeendbarerArbeitsdatensatz.BeendetDurchId)], vorgangId, abbruch)).Cast<BeendbarerArbeitsdatensatz>())
            {
                (b.BeendetDurch, b.BeendetDurchId) = (null, null);
                b.GeaendertVon(ruecknahme);
            }
        }

        var umgehaengt = await db.Q<Umhaengung>().AsNoTracking().Where(u => u.VorgangId == vorgangId).ToListAsync(abbruch);
        foreach (var g in umgehaengt.GroupBy(u => (u.Tabelle, u.Spalte)))
        {
            var typ = Datenbank.Entitaetstypen.SingleOrDefault(t => t.Name == g.Key.Tabelle)
                ?? throw new FachlicherFehler("MODELL_GEAENDERT", $"Die Tabelle {g.Key.Tabelle} gibt es so nicht mehr.");
            var v = new Verweis(typ, db.Model.FindEntityType(typ)!.GetTableName()!, g.Key.Spalte, Art(typ));
            var ids = g.Select(u => u.ZeileId).ToList();
            if (v.Art != Zeitlichkeitsart.Arbeitsdaten)
            {
                await SqlAsync(db, v, ids, nach, von, feldschutz, abbruch);
                continue;
            }

            foreach (var a in (await LadenAsync(db, typ, ids, true, abbruch)).Cast<Arbeitsdatensatz>().Where(a => Equals(Wert(a, v.Spalte), nach)))
            {
                Setzen(a, v.Spalte, von);
                a.GeaendertVon(ruecknahme);
            }
        }
    }

    /// <summary>Führt etwas in einer Transaktion aus, die immer verworfen wird: der Probelauf für die Vorschau.</summary>
    public static async Task<T> ProbeAsync<T>(Datenbank db, Func<Task<T>> tun, CancellationToken abbruch)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(tun);
        // In einer laufenden Transaktion (Tests) über einen Sicherungspunkt, sonst in einer eigenen
        var aussen = db.Database.CurrentTransaction;
        await using var eigene = aussen is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        if (aussen is not null)
        {
            await aussen.CreateSavepointAsync("probe", abbruch);
        }

        try
        {
            return await tun();
        }
        finally
        {
            await (aussen is null ? eigene!.RollbackAsync(abbruch) : aussen.RollbackToSavepointAsync("probe", abbruch));
            db.NeuBeginnen();
        }
    }

    /// <summary>Klassenname mit Umlauten, z. B. „Verbandszugehoerigkeit“ → „Verbandszugehörigkeit“ (nicht nach q, e, a: „Quelle“, „Steuer“).</summary>
    public static string Lesbar(string typ) =>
        Regex.Replace(typ, "(?<![qQeEaA])(ae|oe|ue)", m => m.Value switch { "ae" => "ä", "oe" => "ö", _ => "ü" });

    /// <summary>Die Zeilen einer Tabelle mit allem, was zum Überführen nötig ist.</summary>
    private sealed class Tabelle(Datenbank db, IReadOnlyList<Verweis> spalten, Guid von, Guid nach, Vorgang vorgang, Umhaengeregel? regel, IFeldschutz? feldschutz)
    {
        private readonly Type typ = spalten[0].Typ;

        public async Task<Umhaengeposten> VersionenAsync(List<object> zeilen, CancellationToken abbruch)
        {
            var dort = (await Umhaengen.ZeilenAsync(db, spalten, nach, false, abbruch)).Cast<BitemporaleVersion>().ToList();
            var schluessel = typ.GetCustomAttribute<ZeitlichkeitAttribute>()!.Schluessel;
            var uebernahmen = Zusammenfuehrung.Luecken(zeilen.Cast<BitemporaleVersion>(), dort,
                regel?.Dasselbe ?? ((d, b) => schluessel.All(s => Equals(Kuenftig(d, s), Wert(b, s)))), v => new(v.GueltigVon, v.GueltigBis));
            foreach (var u in uebernahmen)
            {
                (u.Quelle.ErsetztDurch, u.Quelle.ErsetztDurchId) = (vorgang, vorgang.Id);
                foreach (var zeitraum in u.Zeitraeume)
                {
                    var neu = u.Quelle.KopieOhneWissen();
                    (neu.GueltigVon, neu.GueltigBis) = (zeitraum.Von, zeitraum.Bis);
                    (neu.ErfasstDurch, neu.ErfasstDurchId, neu.Erfassungsart) = (vorgang, vorgang.Id, u.Vollstaendig ? Erfassungsart.Korrektur : Erfassungsart.Abgrenzung);
                    Umsetzen(neu);
                    regel?.Anpassen?.Invoke(neu, dort);
                    db.Add(neu);
                    dort.Add(neu);
                }
            }

            var entfaellt = uebernahmen.Count(u => u.Entfaellt);
            return Posten(uebernahmen.Count - entfaellt, entfaellt, 0);
        }

        public async Task<Umhaengeposten> ZeilenAsync(List<object> zeilen, CancellationToken abbruch)
        {
            var eindeutig = db.Model.FindEntityType(typ)!.GetIndexes().Where(i => i.IsUnique && i.Properties.Any(p => spalten.Any(s => s.Spalte == p.Name))).ToList();
            var dort = eindeutig.Count == 0 ? [] : await Umhaengen.ZeilenAsync(db, spalten, nach, false, abbruch);
            var (uebernommen, entfaellt, verbleibt) = (0, 0, 0);
            var sql = spalten.ToDictionary(s => s, _ => new List<Guid>());
            foreach (var z in zeilen)
            {
                if (dort.FirstOrDefault(d => eindeutig.Any(i => Stoesst(i, z, d))) is { } schonDa)
                {
                    if (regel?.ZeilenZusammenfuehren == true)
                    {
                        // Nur Versionen: Ein eigenes „von“ und „nach“ je Umhaengung gibt es nicht
                        if (Verweise(db, typ).Any(v => v.Art != Zeitlichkeitsart.Bitemporal))
                        {
                            throw new InvalidOperationException($"{typ.Name} hat Verweise, die nicht bitemporal sind.");
                        }

                        await AusfuehrenAsync(db, typ, Id(z), Id(schonDa), vorgang, abbruch: abbruch);
                        entfaellt++;
                    }
                    else if (z is BeendbarerArbeitsdatensatz { Beendet: false } b)
                    {
                        b.BeendetVon(vorgang);
                        entfaellt++;
                    }
                    else
                    {
                        verbleibt++;
                    }

                    continue;
                }

                uebernommen++;
                foreach (var s in spalten.Where(s => Equals(Wert(z, s.Spalte), von)))
                {
                    var u = new Umhaengung { Tabelle = typ.Name, Spalte = s.Spalte, ZeileId = Id(z) };
                    u.Durch(vorgang);
                    db.Add(u);
                    if (z is not Arbeitsdatensatz)
                    {
                        sql[s].Add(Id(z));
                    }
                }

                if (z is Arbeitsdatensatz a)
                {
                    Umsetzen(a);
                    a.GeaendertVon(vorgang);
                }
            }

            foreach (var (s, ids) in sql)
            {
                await SqlAsync(db, s, ids, von, nach, feldschutz, abbruch);
            }

            return Posten(uebernommen, entfaellt, verbleibt);
        }

        private Umhaengeposten Posten(int uebernommen, int entfaellt, int verbleibt) => new(typ.Name, spalten[0].Spalte, uebernommen, entfaellt, verbleibt);

        /// <summary>Wert der Spalte, wenn die Zeile auf den bleibenden Eintrag zeigt.</summary>
        private object? Kuenftig(object zeile, string spalte) => Wert(zeile, spalte) is var w && Equals(w, von) && spalten.Any(s => s.Spalte == spalte) ? nach : w;

        private void Umsetzen(object zeile)
        {
            foreach (var s in spalten.Where(s => Equals(Wert(zeile, s.Spalte), von)))
            {
                Setzen(zeile, s.Spalte, nach);
            }
        }

        /// <summary>Verletzte die Zeile umgehängt diesen Index? Ein leerer Verweis auf dieselbe Tabelle heißt „für sich selbst“ und zählt als Wert, anderes Leeres nie.</summary>
        private bool Stoesst(IIndex index, object z, object d) =>
            ImFilter(index, z) && ImFilter(index, d) && index.Properties.All(p =>
                Equals(Kuenftig(z, p.Name), Wert(d, p.Name)) && (Wert(d, p.Name) is not null || spalten.Any(s => s.Spalte == p.Name)));
    }

    /// <summary>Gehört die Zeile zum Teilindex? Versteht die Bedingungen, die im Modell vorkommen; was es nicht versteht, gilt als erfüllt.</summary>
    private static bool ImFilter(IIndex index, object zeile) => (index.GetFilter() ?? "").Split(" AND ").All(bedingung =>
        Filterbedingung().Match(bedingung) is not { Success: true } m
        || (m.Groups["art"].Value switch
        {
            "IS NULL" => Wert(zeile, m.Groups["spalte"].Value) is null,
            "IS NOT NULL" => Wert(zeile, m.Groups["spalte"].Value) is not null,
            _ => Wert(zeile, m.Groups["spalte"].Value)?.ToString() == m.Groups["wert"].Value,
        }));

    [GeneratedRegex("""^"(?<spalte>\w+)" (?:(?<art>IS NOT NULL|IS NULL)|= '(?<wert>\w+)')$""")]
    private static partial Regex Filterbedingung();

    private static Zeitlichkeitsart Art(Type typ) => typ.GetCustomAttribute<ZeitlichkeitAttribute>()!.Art;

    private static Guid Id(object zeile) => (Guid)Wert(zeile, "Id")!;

    private static object? Wert(object zeile, string spalte) => zeile.GetType().GetProperty(spalte)!.GetValue(zeile);

    private static void Setzen(object zeile, string spalte, Guid wert) => zeile.GetType().GetProperty(spalte)!.SetValue(zeile, wert);

    /// <summary>Zeilen, die in einer der Spalten auf <paramref name="id"/> zeigen; bitemporal nur aktuelle Versionen.</summary>
    private static async Task<List<object>> ZeilenAsync(Datenbank db, IReadOnlyList<Verweis> spalten, Guid id, bool verfolgen, CancellationToken abbruch)
    {
        var wo = string.Join(" OR ", spalten.Select(s => $"\"{s.Spalte}\" = {{0}}"));
        var aktuell = spalten[0].Art == Zeitlichkeitsart.Bitemporal ? " AND \"ErsetztDurchId\" IS NULL" : "";
        return await LadenAsync(db, spalten[0].Typ, await IdsAsync(db, spalten[0].Tabelle, $"({wo}){aktuell}", id, abbruch), verfolgen, abbruch);
    }

    private static async Task<List<object>> MitVorgangAsync(Datenbank db, Type typ, IEnumerable<string> spalten, Guid vorgangId, CancellationToken abbruch) =>
        await LadenAsync(db, typ, await IdsAsync(db, db.Model.FindEntityType(typ)!.GetTableName()!, string.Join(" OR ", spalten.Select(s => $"\"{s}\" = {{0}}")), vorgangId, abbruch), true, abbruch);

    private static Task<List<Guid>> IdsAsync(Datenbank db, string tabelle, string wo, Guid id, CancellationToken abbruch) =>
        db.Database.SqlQuery<Guid>(FormattableStringFactory.Create($"SELECT \"Id\" AS \"Value\" FROM \"{tabelle}\" WHERE {wo}", id)).ToListAsync(abbruch);

    private static async Task SqlAsync(Datenbank db, Verweis v, List<Guid> ids, Guid von, Guid nach, IFeldschutz? feldschutz, CancellationToken abbruch)
    {
        if (ids.Count == 0)
        {
            return;
        }

        if (v.Typ.GetProperty("Bindung") is not null)
        {
            await UmschluesselnAsync(db, v, ids, nach, feldschutz ?? throw new InvalidOperationException($"{v.Typ.Name} ist verschlüsselt; zum Umhängen fehlt der Feldschutz."), abbruch);
        }

        await db.Database.ExecuteSqlAsync(FormattableStringFactory.Create($"UPDATE \"{v.Tabelle}\" SET \"{v.Spalte}\" = {{0}} WHERE \"Id\" = ANY({{1}}) AND \"{v.Spalte}\" = {{2}}", nach, ids.ToArray(), von), abbruch);
    }

    /// <summary>Der Geheimtext ist an die Person gebunden: mit der alten Bindung entschlüsseln, mit der neuen verschlüsseln.</summary>
    private static async Task UmschluesselnAsync(Datenbank db, Verweis v, List<Guid> ids, Guid nach, IFeldschutz feldschutz, CancellationToken abbruch)
    {
        foreach (var z in await LadenAsync(db, v.Typ, ids, false, abbruch))
        {
            var alt = (string)Wert(z, "Bindung")!;
            Setzen(z, v.Spalte, nach);
            var neu = (string)Wert(z, "Bindung")!;
            foreach (var spalte in new[] { "Geheimtext", "Geheiminhalt" }.Where(s => v.Typ.GetProperty(s) is not null))
            {
                object wert = Wert(z, spalte) is byte[] datei
                    ? feldschutz.Verschluesseln(feldschutz.Entschluesseln(datei, alt), neu)
                    : feldschutz.Verschluesseln(feldschutz.Entschluesseln((string)Wert(z, spalte)!, alt), neu);
                await db.Database.ExecuteSqlAsync(FormattableStringFactory.Create($"UPDATE \"{v.Tabelle}\" SET \"{spalte}\" = {{0}} WHERE \"Id\" = {{1}}", wert, Id(z)), abbruch);
            }
        }
    }

    private static async Task<List<object>> LadenAsync(Datenbank db, Type typ, List<Guid> ids, bool verfolgen, CancellationToken abbruch) =>
        ids.Count == 0 ? [] : await (Task<List<object>>)typeof(Umhaengen).GetMethod(nameof(LadenVonAsync), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(typ).Invoke(null, [db, ids, verfolgen, abbruch])!;

    private static async Task<List<object>> LadenVonAsync<T>(Datenbank db, List<Guid> ids, bool verfolgen, CancellationToken abbruch) where T : class
    {
        var q = db.Set<T>().Where(x => ids.Contains(EF.Property<Guid>(x, "Id")));
        return [.. await (verfolgen ? q : q.AsNoTracking()).ToListAsync(abbruch)];
    }
}
