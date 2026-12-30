using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Application.Live;

// Öffentlicher Ausschnitt eines Turniers (FA-906, FA-912). Nur diese Felder verlassen den Server ohne Anmeldung; eigene Typen, damit nichts
// aus Versehen mitkommt (z. B. Bemerkungen zu Mannschaften). Ein Test hält die Feldliste fest.

/// <summary>Einstieg: Kopf der Seite, welche Teile es gibt und je Feld das laufende bzw. nächste Spiel.</summary>
/// <param name="Einzel">Einzelturnier: gemeldet sind Personen, sonst leer.</param>
/// <param name="Entfallen">Spiele, die nach einem Rückzug nicht stattfinden (FA-820); leer = keine.</param>
public sealed record Livestart(string Name, string Ort, DateOnly Datum, string Beginn, string Phase, bool Rangliste, int Felder, IReadOnlyList<string> Gruppen,
    bool Endrunde, IReadOnlyList<string> Mannschaften, IReadOnlyList<Livespiel> Jetzt,
    IReadOnlyDictionary<string, Livezeichen> Zeichen, int Dauer, IReadOnlyList<string>? Entfallen = null, bool? Einzel = null);

/// <summary>Zeichen einer Mannschaft (FA-815): Bild-Id des Wappens oder Kürzel und Farben für den Kreis.</summary>
public sealed record Livezeichen(Guid? Bild, string Kuerzel, string Farbe, string Schrift, string? Ruf);

/// <param name="UhrAb">Laufende Spieluhr: Unix-Millisekunden, bei denen sie auf 0:00 stand (Unterbrechungen abgezogen). So bleibt das Paket gleich, solange nichts geschieht.</param>
/// <param name="UhrStand">Unterbrochenes Spiel: Spielzeit in Sekunden.</param>
/// <param name="Spaeter">Voraussichtlicher Beginn bei Verzug.</param>
public sealed record Livespiel(int Nr, string Runde, int Feld, string Zeit, string Heim, string Gast, int? ToreHeim, int? ToreGast, bool Laeuft, bool Korrigiert,
    bool Unterbrochen, long? UhrAb, int? UhrStand, string? Spaeter);

public sealed record Livezeile(int Platz, string Name, int Spiele, int Tore, int Gegentore, decimal Punkte, bool Gleichstand);

public sealed record Livepaarung(string Runde, string Heim, string Gast);

/// <summary>Spiele einer Gruppe, eines Felds, der Endrunde oder des ganzen Plans; Tabelle und Vorschau nur bei öffentlicher Rangliste.</summary>
public sealed record Livespiele(IReadOnlyList<Livespiel> Spiele, IReadOnlyList<Livezeile>? Tabelle = null, IReadOnlyList<Livepaarung>? Vorschau = null);

public sealed record Liveservice(IReadOnlyList<Servicepunkt> Punkte);

/// <summary>
/// Schneidet den Stand eines Turniers in Datenpakete (FA-910): <c>start</c>, <c>gruppe-A</c>, <c>feld-1</c>, <c>endrunde</c>, <c>spielplan</c>.
/// Lange Spiellisten werden geteilt (<c>spielplan</c>, <c>spielplan~2</c>, …). Ohne Uhrzeit der Erzeugung, damit gleicher Stand gleiche Bytes ergibt.
/// </summary>
public static class Livezuschnitt
{
    /// <summary>Höchstens so groß ist ein Paket vor der Komprimierung (FA-910).</summary>
    public const int BytesHoechstens = 64 * 1024;

    private const int EintraegeJePaket = 100;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static Livedaten Daten(Turnieransicht a)
    {
        ArgumentNullException.ThrowIfNull(a);
        return new(a.LiveTaktSekunden, a.Mannschaften.Select(m => m.Name).Concat(a.RanglisteOeffentlich ? ["Rangliste"] : []).ToHashSet(), Pakete(a));
    }

    /// <summary>Ergänzt das Paket <c>service</c> (FA-914): Fundbüro, Menü, Antrag und Ruheraum, gleich für Turniere und Läufe.</summary>
    public static Livedaten MitService(Livedaten daten, IReadOnlyList<Servicepunkt> punkte)
    {
        ArgumentNullException.ThrowIfNull(daten);
        return daten with { Pakete = new Dictionary<string, byte[]>(daten.Pakete) { ["service"] = Bytes(new Liveservice(punkte)) } };
    }

    public static IReadOnlyDictionary<string, byte[]> Pakete(Turnieransicht a)
    {
        ArgumentNullException.ThrowIfNull(a);
        var spiele = a.Spiele.Select(s => (Quelle: s, Live: Spiel(s))).ToList();
        var endrunde = spiele.Where(s => s.Quelle.Stufe == Spielstufe.Endrunde).Select(s => s.Live).ToList();
        var vorschau = a.RanglisteOeffentlich ? a.EndrundeNachStand.Select(e => new Livepaarung(e.Bezeichnung, e.Heim, e.Gast)).ToList() : [];
        var ergebnis = new Dictionary<string, byte[]>();

        void Legen(string name, List<Livespiel> liste, IReadOnlyList<Livezeile>? tabelle = null, IReadOnlyList<Livepaarung>? paarungen = null) =>
            Teilen(ergebnis, name, liste, (teil, erster) => erster ? new Livespiele(teil, tabelle, paarungen) : new Livespiele(teil));

        ergebnis["start"] = Bytes(new Livestart(a.Name, a.Ort, a.Datum, a.Beginn.ToString("HH:mm", CultureInfo.InvariantCulture), Anzeige.Text(a.Phase),
            a.RanglisteOeffentlich, a.Felder, a.Tabellen.Keys.ToList(), endrunde.Count > 0 || vorschau.Count > 0,
            a.Mannschaften.Select(m => m.Name).Distinct().Order(StringComparer.CurrentCulture).ToList(),
            spiele.Where(s => !s.Quelle.Gespielt).GroupBy(s => s.Quelle.Feld).OrderBy(g => g.Key)
                .Select(g => (g.FirstOrDefault(s => s.Quelle.Laeuft) is { Live: not null } l ? l : g.First()).Live).ToList(),
            a.Mannschaften.Where(m => m.Zeichen is not null).DistinctBy(m => m.Name).ToDictionary(m => m.Name, m => new Livezeichen(m.Zeichen!.BildId, m.Zeichen.Kuerzel, m.Zeichen.Farbe, m.Zeichen.Schrift, m.Zeichen.Schlachtruf)), a.SpieldauerMinuten,
            a.Entfallen.Count == 0 ? null : a.Entfallen.Select(s => s.Kurztext).ToList(), a.Einzelturnier ? true : null));
        foreach (var (gruppe, zeilen) in a.Tabellen)
        {
            Legen($"gruppe-{gruppe}", spiele.Where(s => s.Quelle.Stufe == Spielstufe.Gruppenphase && s.Quelle.Gruppe == gruppe).Select(s => s.Live).ToList(),
                a.RanglisteOeffentlich
                    ? zeilen.Select(z => new Livezeile(z.Platz, a.Mannschaftsname(z.Teilnehmer), z.Spiele, z.Tore, z.Gegentore, z.Punkte, z.Gleichstand)).ToList()
                    : null);
        }

        for (var feld = 1; feld <= a.Felder; feld++)
        {
            Legen($"feld-{feld}", spiele.Where(s => s.Quelle.Feld == feld).Select(s => s.Live).ToList());
        }

        Legen("endrunde", endrunde, paarungen: vorschau.Count > 0 ? vorschau : null);
        Legen("spielplan", spiele.Select(s => s.Live).ToList());
        return ergebnis;
    }

    private static Livespiel Spiel(SpielAnsicht s) => new(s.Nummer, s.Runde, s.Feld, Vereinszeit.Lokal(s.Beginn).ToString("HH:mm", CultureInfo.InvariantCulture),
        s.HeimText, s.GastText, s.ToreHeim ?? s.LaufendHeim, s.ToreGast ?? s.LaufendGast, s.Laeuft, s.Korrigiert, s.Unterbrochen,
        s.Laeuft && s.Verlauf.LaeuftSeit is { } seit ? (seit - s.Verlauf.Bisher).ToUnixTimeMilliseconds() : null, s.Unterbrochen ? (int)s.Verlauf.Bisher.TotalSeconds : null,
        s.Voraussichtlich is { } v ? Vereinszeit.Lokal(v).ToString("HH:mm", CultureInfo.InvariantCulture) : null);

    /// <summary>Legt eine Liste ab, lange in mehreren Teilen: <c>name</c>, <c>name~2</c>, …</summary>
    internal static void Teilen<T, TPaket>(Dictionary<string, byte[]> pakete, string name, IReadOnlyList<T> liste, Func<IReadOnlyList<T>, bool, TPaket> paket)
    {
        foreach (var (teil, i) in liste.Chunk(EintraegeJePaket).DefaultIfEmpty([]).Select((t, i) => (t, i)))
        {
            pakete[i == 0 ? name : $"{name}~{i + 1}"] = Bytes(paket(teil, i == 0));
        }
    }

    internal static byte[] Bytes<T>(T wert) => JsonSerializer.SerializeToUtf8Bytes(wert, Json);
}
