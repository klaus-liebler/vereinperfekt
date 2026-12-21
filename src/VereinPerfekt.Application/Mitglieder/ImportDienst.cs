using System.ComponentModel;
using System.Data.Common;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using Webkern.Tabellen;

namespace VereinPerfekt.Application.Mitglieder;

public enum Importstand
{
    [Description("neu")]
    Neu,

    /// <summary>Könnte schon da sein; ohne Entscheidung wird nicht importiert.</summary>
    [Description("bitte klären")]
    Klaeren,

    [Description("schon vorhanden")]
    Vorhanden,

    /// <summary>Dieselbe Person steht weiter oben schon, z. B. eine Zeile je Abteilung.</summary>
    [Description("zusammengefasst")]
    Zusammengefasst,

    [Description("ausgelassen")]
    Ausgelassen,

    Fehler,
}

/// <param name="Ausgetretene">Auch übernehmen, wer schon ausgetreten ist.</param>
/// <param name="Einheiten">Bezeichnung in der Datei → Einheit; leer = weglassen. Namen, die es im Verein gibt, brauchen keinen Eintrag.</param>
/// <param name="Uebernehmen">Entscheidung je Zeile: <c>true</c> = als neue Person anlegen, <c>false</c> = auslassen.</param>
public sealed record Importeinstellungen(IReadOnlyList<Importfeld> Felder, DateOnly? ErsatzEintritt, bool Ausgetretene, IReadOnlyDictionary<string, Guid?> Einheiten,
    IReadOnlyDictionary<int, bool> Uebernehmen);

/// <param name="TrefferId">Vorhandene Person, die gemeint sein kann.</param>
public sealed record Importzeile(int Nummer, string Anzeige, DateOnly? Geburtsdatum, Importstand Stand, IReadOnlyList<string> Einheiten, IReadOnlyList<string> Fehler,
    IReadOnlyList<string> Hinweise, Guid? TrefferId, string? Treffer);

/// <param name="Ab">Frühester Eintritt in dieser Einheit laut Datei, aber nicht vor dem Verein.</param>
public sealed record UnbekannteEinheit(string Name, int Personen, DateOnly Ab);

public sealed record Importpruefung(IReadOnlyList<Importzeile> Zeilen, IReadOnlyList<UnbekannteEinheit> Unbekannt, int Mitglieder, int Eltern, int Haushalte, int Mandate,
    DateTimeOffset? SchonImportiert)
{
    public int Offen => Zeilen.Count(z => z.Stand == Importstand.Klaeren);

    public Freigabe Freigabe =>
        Unbekannt.Count > 0 ? Freigabe.Nein("EINHEIT_UNBEKANNT", "Bitte zuerst alle Abteilungen und Gruppen zuordnen.")
        : Offen > 0 ? Freigabe.Nein("KLAEREN", $"Bitte noch bei {Offen} {(Offen == 1 ? "Zeile" : "Zeilen")} entscheiden, ob es dieselbe Person ist.")
        : Mitglieder == 0 ? Freigabe.Nein("NICHTS_NEU", "In dieser Datei ist niemand, der neu anzulegen wäre.")
        : Freigabe.Ja;
}

public sealed record Importuebersicht(Guid Id, string Dateiname, DateTimeOffset Zeitpunkt, string? Wer, int Personen, bool Zurueckgenommen);

/// <summary>
/// Übernimmt eine Mitgliederliste aus einem anderen Programm (UC-210, FA-219): zuordnen, prüfen, in einem Vorgang übernehmen, zurücknehmen. Prüfen und
/// Übernehmen rechnen mit demselben <see cref="PlanAsync"/>; die Vorschau zeigt also genau, was geschieht. Mails verschickt der Import nie.
/// </summary>
public sealed class ImportDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, MitgliederDienst mitglieder)
{
    private const string Vorgangsart = "Mitgliederliste importiert";

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    public Task<Freigabe> DarfAsync(CancellationToken abbruch = default) => mitglieder.DarfVerwaltenAsync(abbruch);

    /// <summary>Liest CSV oder Excel, ohne etwas zu speichern.</summary>
    public async Task<Tabelle> LesenAsync(string dateiname, byte[] inhalt, CancellationToken abbruch = default)
    {
        (await DarfAsync(abbruch)).Sicherstellen();
        try
        {
            var tabelle = Tabellenleser.Lesen(dateiname, inhalt);
            return tabelle.Zeilen.Count > 0 ? tabelle : throw new FachlicherFehler("DATEI_LEER", "In der Datei stehen nur Überschriften.");
        }
        catch (Tabellenfehler f)
        {
            throw new FachlicherFehler("DATEI_UNLESBAR", f.Message);
        }
    }

    /// <summary>Zuordnung wie beim letzten Import, wenn die Überschriften dieselben sind, sonst nach üblichen Bezeichnungen und den Namen der Abteilungen.</summary>
    public async Task<IReadOnlyList<Importfeld>> VorschlagenAsync(Tabelle tabelle, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(tabelle);
        (await DarfAsync(abbruch)).Sicherstellen();
        var letzter = await db.Q<Importlauf>().OrderByDescending(l => l.AngelegtDurch.Zeitpunkt).Select(l => (Guid?)l.Id).FirstOrDefaultAsync(abbruch);
        var gemerkt = await db.Q<Importspalte>().AsNoTracking().Where(s => s.ImportlaufId == letzter).OrderBy(s => s.Position).ToListAsync(abbruch);
        if (gemerkt.Select(s => s.Ueberschrift).SequenceEqual(tabelle.Spalten.Select(Kurz)))
        {
            return gemerkt.Select(s => s.Feld).ToList();
        }

        var felder = Zuordnung.Vorschlagen(tabelle.Spalten, Importdeutung.Bezeichnungen, Importfeld.Einheit).ToArray();
        var namen = (await db.Gueltig<Einheitsangaben>(Heute).Select(e => e.Name).ToListAsync(abbruch)).Select(Zuordnung.Schluessel).ToHashSet();
        for (var i = 0; i < felder.Length; i++)
        {
            // Eine Spalte je Abteilung, darin ein Kreuz
            if (felder[i] == Importfeld.Ignorieren && namen.Contains(Zuordnung.Schluessel(tabelle.Spalten[i])) && tabelle.Zeilen.All(z => z.Werte[i].Length <= 4))
            {
                felder[i] = Importfeld.EinheitAngekreuzt;
            }
        }

        return felder;
    }

    /// <summary>Vorschau: was mit jeder Zeile geschieht. Speichert nichts.</summary>
    public async Task<Importpruefung> PruefenAsync(Tabelle tabelle, Importeinstellungen e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(tabelle);
        ArgumentNullException.ThrowIfNull(e);
        (await DarfAsync(abbruch)).Sicherstellen();
        return (await PlanAsync(tabelle, e, Vorgang.Neu(Vorgangsart, zeit.GetUtcNow(), Kanal.Import), abbruch)).Pruefung;
    }

    public async Task<NaechsteSchritte> ImportierenAsync(Tabelle tabelle, Importeinstellungen e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(tabelle);
        ArgumentNullException.ThrowIfNull(e);
        (await DarfAsync(abbruch)).Sicherstellen();
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync("Mitgliedsnummer", abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var vorgang = Vorgang.Neu(Vorgangsart, zeit.GetUtcNow(), Kanal.Import, ausfuehrung.PersonId);
        var (pruefung, neu) = await PlanAsync(tabelle, e, vorgang, abbruch);
        pruefung.Freigabe.Sicherstellen();

        var lauf = new Importlauf { Dateiname = Kurz(tabelle.Dateiname), Pruefsumme = tabelle.Pruefsumme };
        lauf.AngelegtVon(vorgang);
        db.AddRange(vorgang, lauf);
        db.AddRange(tabelle.Spalten.Select((s, i) => new Importspalte { ImportlaufId = lauf.Id, Position = i + 1, Ueberschrift = Kurz(s), Feld = e.Felder[i] }));
        db.AddRange(neu);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        db.NeuBeginnen();

        var teile = new[] { (pruefung.Mitglieder, "Mitglied", "Mitglieder"), (pruefung.Eltern, "Elternteil", "Elternteile"), (pruefung.Mandate, "SEPA-Mandat", "SEPA-Mandate") }
            .Where(t => t.Item1 > 0).Select(t => $"{t.Item1} {(t.Item1 == 1 ? t.Item2 : t.Item3)}");
        return NaechsteSchritte.Mit($"Übernommen: {string.Join(", ", teile)}. Mails wurden keine verschickt.",
            new Folgeschritt("Mitgliederliste ansehen", "mitglieder", true), new Folgeschritt("Organigramm ansehen", "mitglieder/gruppen"));
    }

    public async Task<IReadOnlyList<Importuebersicht>> LetzteAsync(CancellationToken abbruch = default)
    {
        (await DarfAsync(abbruch)).Sicherstellen();
        var laeufe = await db.Q<Importlauf>().AsNoTracking().Include(l => l.AngelegtDurch).OrderByDescending(l => l.AngelegtDurch.Zeitpunkt).Take(20).ToListAsync(abbruch);
        var vorgaenge = laeufe.Select(l => l.AngelegtDurchId).ToList();
        var je = await db.Q<Personenname>().Where(n => vorgaenge.Contains(n.ErfasstDurchId)).GroupBy(n => n.ErfasstDurchId)
            .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.N, abbruch);
        var wer = laeufe.Select(l => l.AngelegtDurch.HandelndePersonId).OfType<Guid>().ToList();
        var namen = await db.Gueltig<Personenname>(Heute).Where(n => wer.Contains(n.PersonId)).ToDictionaryAsync(n => n.PersonId, abbruch);
        return laeufe.Select(l => new Importuebersicht(l.Id, l.Dateiname, l.AngelegtDurch.Zeitpunkt,
            l.AngelegtDurch.HandelndePersonId is { } p ? namen.GetValueOrDefault(p)?.Anzeigename : null, je.GetValueOrDefault(l.AngelegtDurchId), l.Beendet)).ToList();
    }

    /// <summary>
    /// Nimmt einen Import ganz zurück, solange nichts daran hängt. Die Personen werden wirklich gelöscht: Sie sind nur durch das Versehen hier, und ein
    /// zweiter Versuch soll keine Dubletten finden. Dass es den Import gab, bleibt im Protokoll.
    /// </summary>
    public async Task<NaechsteSchritte> ZuruecknehmenAsync(Guid laufId, CancellationToken abbruch = default)
    {
        (await DarfAsync(abbruch)).Sicherstellen();
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync("Mitgliedsnummer", abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var lauf = await db.Q<Importlauf>().FirstOrDefaultAsync(l => l.Id == laufId, abbruch) ?? throw new FachlicherFehler("IMPORT_UNBEKANNT", "Diesen Import gibt es nicht.");
        if (lauf.Beendet)
        {
            throw new FachlicherFehler("SCHON_ZURUECK", "Dieser Import ist schon zurückgenommen.");
        }

        var v = lauf.AngelegtDurchId;
        var personen = await db.Q<Personenname>().Where(n => n.ErfasstDurchId == v).Select(n => n.PersonId).Distinct().ToListAsync(abbruch);
        var betroffen = await SpaeterBenutztAsync(personen, v, abbruch);
        if (betroffen.Count > 0)
        {
            var namen = await db.Q<Personenname>().Where(n => n.ErsetztDurchId == null && betroffen.Contains(n.PersonId)).OrderBy(n => n.Nachname).ThenBy(n => n.Vorname).ToListAsync(abbruch);
            var einzeln = namen.Select(n => n.Anzeigename).Distinct().ToList();
            throw Gesperrt($" bei {string.Join(", ", einzeln.Take(5))}{(einzeln.Count > 5 ? $" und {einzeln.Count - 5} weiteren" : "")}");
        }

        try
        {
            await db.Q<SepaMandat>().Where(x => x.AngelegtDurchId == v).ExecuteDeleteAsync(abbruch);
            await VersionenLoeschenAsync<Beitragszahler>(v, abbruch);
            await VersionenLoeschenAsync<Mitgliedschaft>(v, abbruch);
            await VersionenLoeschenAsync<Kontaktweg>(v, abbruch);
            await VersionenLoeschenAsync<Haushaltsmitgliedschaft>(v, abbruch);
            var haushalte = await db.Q<Anschrift>().Where(x => x.ErfasstDurchId == v).Select(x => x.HaushaltId).ToListAsync(abbruch);
            await VersionenLoeschenAsync<Anschrift>(v, abbruch);
            await db.Q<Haushalt>().Where(h => haushalte.Contains(h.Id)).ExecuteDeleteAsync(abbruch);
            var sorge = await db.Q<Sorgebeziehungsversion>().Where(x => x.ErfasstDurchId == v).Select(x => x.SorgebeziehungId).ToListAsync(abbruch);
            await VersionenLoeschenAsync<Sorgebeziehungsversion>(v, abbruch);
            await db.Q<Sorgebeziehung>().Where(s => sorge.Contains(s.Id)).ExecuteDeleteAsync(abbruch);
            await db.Q<Mitgliedsnummer>().Where(n => personen.Contains(n.PersonId)).ExecuteDeleteAsync(abbruch);
            await VersionenLoeschenAsync<Personenkern>(v, abbruch);
            await VersionenLoeschenAsync<Personenname>(v, abbruch);
            await db.Q<Person>().Where(p => personen.Contains(p.Id)).ExecuteDeleteAsync(abbruch);
        }
        catch (DbException f) when (f.SqlState?.StartsWith("23", StringComparison.Ordinal) == true)
        {
            throw Gesperrt("");   // ein Verweis, der nicht direkt an einer Person hängt, z. B. am Haushalt
        }

        lauf.BeendetVon(db.NeuerVorgang("Import zurückgenommen", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"Der Import von „{lauf.Dateiname}“ ist zurückgenommen, {personen.Count} {(personen.Count == 1 ? "Person ist" : "Personen sind")} wieder gelöscht.",
            new Folgeschritt("Mitgliederliste ansehen", "mitglieder", true));

        static FachlicherFehler Gesperrt(string wo) =>
            new("IMPORT_BENUTZT", $"Der Import lässt sich nicht mehr zurücknehmen: Seitdem ist etwas dazugekommen{wo}. Bitte einzelne Personen in ihrer Akte ändern.");
    }

    private Task<int> VersionenLoeschenAsync<T>(Guid vorgang, CancellationToken abbruch) where T : BitemporaleVersion =>
        db.Q<T>().Where(x => x.ErfasstDurchId == vorgang).ExecuteDeleteAsync(abbruch);

    // ---- Hängt schon etwas daran? ----

    /// <summary>Alle Tabellen, die auf Personen verweisen, ohne das, was der Import selbst angelegt hat. Neue Tabellen sind von selbst dabei.</summary>
    private async Task<HashSet<Guid>> SpaeterBenutztAsync(List<Guid> personen, Guid vorgang, CancellationToken abbruch)
    {
        var treffer = new HashSet<Guid>();
        var suche = typeof(ImportDienst).GetMethod(nameof(VerweiseAsync), BindingFlags.NonPublic | BindingFlags.Instance)!;
        foreach (var typ in Datenbank.Entitaetstypen.Where(t => t != typeof(Mitgliedsnummer) && t != typeof(Sorgebeziehung)))
        {
            foreach (var spalte in typ.GetProperties().Where(p => p.CanWrite && p.Name != "Id" && (p.PropertyType == typeof(Guid) || p.PropertyType == typeof(Guid?))
                                                                  && Fremdschluessel.Ziel(typ, p.Name) == typeof(Person)))
            {
                treffer.UnionWith(await (Task<List<Guid>>)suche.MakeGenericMethod(typ).Invoke(this, [spalte, personen, vorgang, abbruch])!);
            }
        }

        return treffer;
    }

    private Task<List<Guid>> VerweiseAsync<T>(PropertyInfo spalte, List<Guid> personen, Guid vorgang, CancellationToken abbruch) where T : class
    {
        var x = Expression.Parameter(typeof(T));
        var wert = Expression.Lambda<Func<T, Guid?>>(Expression.Convert(Expression.Property(x, spalte), typeof(Guid?)), x);
        var durch = typeof(T).GetProperty(nameof(BitemporaleVersion.ErfasstDurchId)) ?? typeof(T).GetProperty(nameof(Arbeitsdatensatz.AngelegtDurchId));
        var zeilen = durch is null ? db.Q<T>() : db.Q<T>().Where(Expression.Lambda<Func<T, bool>>(Expression.NotEqual(Expression.Property(x, durch), Expression.Constant(vorgang)), x));
        return zeilen.Select(wert).Where(p => p != null && personen.Contains(p.Value)).Select(p => p!.Value).Distinct().ToListAsync(abbruch);
    }

    // ---- Plan ----

    private async Task<(Importpruefung Pruefung, List<object> Neu)> PlanAsync(Tabelle tabelle, Importeinstellungen e, Vorgang vorgang, CancellationToken abbruch)
    {
        if (e.Felder.Count != tabelle.Spalten.Count)
        {
            throw new FachlicherFehler("ZUORDNUNG_UNGUELTIG", "Die Zuordnung passt nicht zu dieser Datei.");
        }

        if (e.Felder.Where(f => f is not (Importfeld.Ignorieren or Importfeld.Einheit or Importfeld.EinheitAngekreuzt)).GroupBy(f => f).FirstOrDefault(g => g.Count() > 1) is { } doppelt)
        {
            throw new FachlicherFehler("FELD_DOPPELT", $"„{Anzeige.Text(doppelt.Key)}“ ist mehreren Spalten zugeordnet. Bitte nur eine wählen.");
        }

        var bestand = await Bestand.LadenAsync(db, Heute, abbruch);
        var zeilen = tabelle.Zeilen.Select(z =>
        {
            var (a, anzeige, fehler, hinweise) = Importdeutung.Zeile(z, e.Felder, tabelle.Spalten, e.ErsatzEintritt, Heute);
            return new Arbeitszeile(z.Nummer, anzeige, fehler, hinweise) { Angaben = a };
        }).ToList();
        Abgleichen(zeilen, bestand, e);
        var unbekannt = EinheitenDeuten(zeilen, bestand, e);

        var bau = new Importaufbau(bestand, vorgang, Heute);
        var neue = zeilen.Where(z => z.Stand == Importstand.Neu).ToList();
        neue.ForEach(z => bau.Mitglied(z.Angaben!, z.Einheiten, z.Hinweise));
        bau.NummernVergeben();
        // Eltern erst, wenn alle Mitglieder bekannt sind: Mutter und Kind können beide in der Liste stehen
        neue.ForEach(z => bau.Familie(z.Angaben!, z.Hinweise));
        neue.ForEach(z => bau.Mandat(z.Angaben!, z.Hinweise));

        var schon = await db.Q<Importlauf>().Where(l => l.Pruefsumme == tabelle.Pruefsumme && l.BeendetDurchId == null).OrderByDescending(l => l.AngelegtDurch.Zeitpunkt)
            .Select(l => (DateTimeOffset?)l.AngelegtDurch.Zeitpunkt).FirstOrDefaultAsync(abbruch);
        var ergebnis = zeilen.Select(z => new Importzeile(z.Nummer, z.Anzeige, z.Angaben?.Geburtsdatum, z.Stand,
            z.Einheiten.Select(x => bestand.Einheiten[x].Name).Order(StringComparer.CurrentCulture).ToList(), z.Fehler, z.Hinweise,
            z.Treffer, z.Treffer is { } t ? bestand.Personen[t].Anzeige : null)).ToList();
        return (new(ergebnis, unbekannt, neue.Count, bau.Eltern, bau.Haushalte, bau.Mandate, schon), bau.Neu);
    }

    /// <summary>Wer ist neu, wer schon da, wer steht mehrfach in der Datei?</summary>
    private void Abgleichen(List<Arbeitszeile> zeilen, Bestand bestand, Importeinstellungen e)
    {
        var inDatei = new Personenindex<Arbeitszeile>();
        foreach (var z in zeilen)
        {
            if (z.Angaben is not { } a)
            {
                z.Stand = Importstand.Fehler;
                continue;
            }

            if (a.Austritt <= Heute && !e.Ausgetretene)
            {
                z.Stand = Importstand.Ausgelassen;
                z.Hinweise.Add($"Ausgetreten zum {a.Austritt:dd.MM.yyyy}.");
                continue;
            }

            var ich = new Personenvergleich.Angaben(a.Vorname, a.Nachname, a.Geburtsdatum);
            if (inDatei.Bester(ich) is { } oben)
            {
                if (oben.Stand == Uebereinstimmung.Sicher)
                {
                    z.Stand = Importstand.Zusammengefasst;
                    z.Hinweise.Add($"Steht schon in Zeile {oben.Wert.Nummer}, die Abteilungen kommen dort dazu.");
                    oben.Wert.Angaben = oben.Wert.Angaben! with { Einheiten = [.. oben.Wert.Angaben.Einheiten, .. a.Einheiten] };
                    continue;
                }

                z.Hinweise.Add($"Ähnelt Zeile {oben.Wert.Nummer} ({oben.Wert.Anzeige}).");
            }

            var treffer = bestand.Index.Bester(ich);
            z.Treffer = treffer?.Wert;
            z.Stand = e.Uebernehmen.TryGetValue(z.Nummer, out var ja) ? ja ? Importstand.Neu : Importstand.Ausgelassen
                : treffer?.Stand switch { Uebereinstimmung.Sicher => Importstand.Vorhanden, Uebereinstimmung.Moeglich => Importstand.Klaeren, _ => Importstand.Neu };
            inDatei.Aufnehmen(ich, z);
        }
    }

    /// <summary>Löst Bezeichnungen in Einheiten auf und meldet, was es im Verein nicht gibt.</summary>
    private static List<UnbekannteEinheit> EinheitenDeuten(List<Arbeitszeile> zeilen, Bestand bestand, Importeinstellungen e)
    {
        // Der Vereinsname in der Spalte heißt: in keiner Abteilung
        var ziele = new Dictionary<string, Guid?> { [Zuordnung.Schluessel(bestand.Verein.Name)] = null };
        foreach (var x in bestand.Einheiten.Values.Where(BestandspflegeDienst.Waehlbar))
        {
            ziele.TryAdd(Zuordnung.Schluessel(x.Name), x.EinheitId);
        }

        foreach (var (name, einheit) in e.Einheiten)
        {
            ziele[Zuordnung.Schluessel(name)] = einheit is { } id && BestandspflegeDienst.Waehlbar(bestand.Einheiten.GetValueOrDefault(id)) ? id : null;
        }

        var fehlt = new Dictionary<string, UnbekannteEinheit>();
        foreach (var z in zeilen.Where(z => z.Stand is Importstand.Neu or Importstand.Klaeren))
        {
            var eintritt = z.Angaben!.Eintritt;
            var ab = eintritt < bestand.Verein.GueltigVon ? bestand.Verein.GueltigVon : eintritt;
            var gefunden = new HashSet<Guid>();
            foreach (var name in z.Angaben.Einheiten.SelectMany(Teile).DistinctBy(Zuordnung.Schluessel))
            {
                var s = Zuordnung.Schluessel(name);
                if (!ziele.TryGetValue(s, out var einheit))
                {
                    fehlt[s] = fehlt.TryGetValue(s, out var f) ? f with { Personen = f.Personen + 1, Ab = ab < f.Ab ? ab : f.Ab } : new(name, 1, ab);
                }
                else if (einheit is { } id)
                {
                    gefunden.Add(id);
                }
            }

            z.Einheiten = BestandspflegeDienst.MitAbteilungen(bestand.Einheiten, gefunden);
        }

        return fehlt.Values.OrderByDescending(f => f.Personen).ThenBy(f => f.Name, StringComparer.CurrentCulture).ToList();

        // „Fußball, Schach“ sind zwei, „Turnen/Gymnastik“ aber eine, wenn sie so heißt
        IEnumerable<string> Teile(string text) => ziele.ContainsKey(Zuordnung.Schluessel(text)) ? [text]
            : text.Split([',', ';', '/', '|', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static string Kurz(string text) => text.Length > 200 ? text[..200] : text;

    private sealed class Arbeitszeile(int nummer, string anzeige, List<string> fehler, List<string> hinweise)
    {
        public int Nummer => nummer;

        public string Anzeige => anzeige;

        public List<string> Fehler => fehler;

        public List<string> Hinweise => hinweise;

        public Importangaben? Angaben { get; set; }

        public Importstand Stand { get; set; }

        public Guid? Treffer { get; set; }

        public HashSet<Guid> Einheiten { get; set; } = [];
    }
}

/// <summary>Findet mögliche Dubletten, ohne jede Person mit jeder zu vergleichen: nur bei gleichem Geburtstag oder gleichem Nachnamen.</summary>
internal sealed class Personenindex<T>
{
    private readonly Dictionary<string, List<(Personenvergleich.Angaben Angaben, T Wert)>> faecher = [];

    public void Aufnehmen(Personenvergleich.Angaben a, T wert)
    {
        foreach (var s in Schluessel(a))
        {
            if (!faecher.TryGetValue(s, out var fach))
            {
                faecher[s] = fach = [];
            }

            fach.Add((a, wert));
        }
    }

    public (T Wert, Uebereinstimmung Stand)? Bester(Personenvergleich.Angaben a)
    {
        (T, Uebereinstimmung)? moeglich = null;
        foreach (var (andere, wert) in Schluessel(a).SelectMany(s => faecher.GetValueOrDefault(s) ?? []))
        {
            switch (Personenvergleich.Vergleichen(a, andere))
            {
                case Uebereinstimmung.Sicher:
                    return (wert, Uebereinstimmung.Sicher);
                case Uebereinstimmung.Moeglich:
                    moeglich ??= (wert, Uebereinstimmung.Moeglich);
                    break;
            }
        }

        return moeglich;
    }

    private static IEnumerable<string> Schluessel(Personenvergleich.Angaben a) =>
        a.Geburtsdatum is { } g ? [g.ToString("O", CultureInfo.InvariantCulture), Zuordnung.Schluessel(a.Nachname)] : [Zuordnung.Schluessel(a.Nachname)];
}
