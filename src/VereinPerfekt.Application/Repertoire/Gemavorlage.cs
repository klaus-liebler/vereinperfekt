using CorePerfect.Tabellen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Repertoire;

namespace VereinPerfekt.Application.Repertoire;

/// <summary>
/// Die amtliche Excel-Vorlage „Setlist“ aus dem GEMA-Portal (Aufbau der Version 1.1): einzige Stelle für Blatt, Köpfe und Spalten (FA-2709). Die Datei selbst lädt der Verein hoch, sie gehört nicht ins Repository.
/// </summary>
public static class Gemavorlage
{
    public const string Blatt = "Setlist Template";
    private const int Kopf = 19, Erste = 21;

    /// <summary>Spalten, die beschrieben werden, und was in ihrem Kopf stehen muss.</summary>
    private static readonly (string Spalte, string Kopf)[] Koepfe =
    [
        ("A", "Werknummer"), ("B", "Titel"), ("C", "Satzangabe"), ("D", "Anzahl"), ("E", "Spieldauer"), ("F", "Komponist"), ("H", "Textdichter"), ("J", "Verlag"), ("K", "Live"), ("L", "Veröffentlicht"),
        ("N", "Potpourri"), ("O", "ISWC"), ("P", "Bearbeiter"), ("R", "2. Komponist"), ("T", "2. Textdichter"), ("V", "3. Textdichter"), ("X", "Sonstige Person"),
    ];

    /// <summary>Spalte des Nachnamens; der Vorname steht rechts daneben.</summary>
    private static readonly (string Nachname, string Vorname)[] Namen = [("F", "G"), ("H", "I"), ("P", "Q"), ("R", "S"), ("T", "U"), ("V", "W"), ("X", "Y")];

    /// <summary>Öffnet und prüft die Datei; passt der Aufbau nicht, sagt die Meldung, woran es liegt.</summary>
    public static Excelvorlage Oeffnen(byte[] inhalt)
    {
        Excelvorlage v;
        try
        {
            v = Excelvorlage.Oeffnen(inhalt, Blatt);
        }
        catch (Tabellenfehler f)
        {
            throw Unpassend(f.Message);
        }

        var falsch = Koepfe.Where(k => !Steht(v.Text(k.Spalte, Kopf), k.Kopf)).Select(k => $"{k.Spalte}{Kopf} („{k.Kopf}“)")
            .Concat(Namen.SelectMany(n => new[] { (Spalte: n.Nachname, Kopf: "Nachname"), (Spalte: n.Vorname, Kopf: "Vorname") }).Where(k => !Steht(v.Text(k.Spalte, Kopf + 1), k.Kopf)).Select(k => $"{k.Spalte}{Kopf + 1} („{k.Kopf}“)")).ToList();
        return falsch.Count > 0 ? throw Unpassend($"Erwartete Überschriften fehlen: {string.Join(", ", falsch.Take(5))}{(falsch.Count > 5 ? " und weitere" : "")}.")
            : Plaetze(v) == 0 ? throw Unpassend($"Ab Zeile {Erste} lässt sich nichts eintragen.") : v;
    }

    /// <summary>„1.1“ aus „Version: 1.1“; ohne Angabe „unbekannt“.</summary>
    public static string Version(Excelvorlage v)
    {
        ArgumentNullException.ThrowIfNull(v);
        var text = v.Text("C", 1).Split(':').Last().Trim();
        return text.Length is > 0 and <= 40 ? text : "unbekannt";
    }

    /// <summary>So viele Stücke passen hinein: sichtbare, nicht gesperrte Zeilen ab Zeile 21.</summary>
    public static int Plaetze(Excelvorlage v)
    {
        ArgumentNullException.ThrowIfNull(v);
        var spalten = Koepfe.Select(k => k.Spalte).Concat(Namen.Select(n => n.Vorname)).ToList();
        return Enumerable.Range(Erste, 5000).TakeWhile(z => spalten.All(s => v.Ausfuellbar(s, z))).Count();
    }

    /// <param name="aufrunden">Bei Bühnen- und Theateraufführungen stehen laut Vorlage ganze Minuten.</param>
    public static byte[] Fuellen(Excelvorlage v, IReadOnlyList<Musiktitel> titel, bool aufrunden)
    {
        ArgumentNullException.ThrowIfNull(v);
        ArgumentNullException.ThrowIfNull(titel);
        var plaetze = Plaetze(v);
        return titel.Count > plaetze
            ? throw new FachlicherFehler("ZU_VIELE_TITEL", $"In die GEMA-Vorlage passen {plaetze} Musikstücke, gespielt wurden {titel.Count}. Bitte die Liste als Excel oder CSV ausgeben und auf mehrere Vorlagen verteilen.")
            : v.Fuellen([.. titel.SelectMany((t, i) => Zeile(t, Erste + i, aufrunden))]);
    }

    /// <summary>Urheber, für die es in der Vorlage keine Spalte mehr gibt.</summary>
    public static IReadOnlyList<Musikurheber> Ueberzaehlig(Musiktitel t) => Verteilen(t).Uebrig;

    /// <summary>Minuten und Sekunden, auch über eine Stunde („75:00“).</summary>
    public static string Spieldauer(int sekunden, bool aufrunden)
    {
        var s = aufrunden ? (sekunden + 59) / 60 * 60 : sekunden;
        return $"{s / 60:00}:{s % 60:00}";
    }

    private static IEnumerable<Vorlagenzelle> Zeile(Musiktitel t, int z, bool aufrunden)
    {
        var texte = new (string Spalte, string? Text)[]
        {
            ("A", t.GemaWerknummer),
            ("B", t.Titel),
            ("C", string.Join("; ", new[] { t.Untertitel, t.Angaben.Saetze }.OfType<string>())),
            ("E", t.DauerSekunden is { } d ? Spieldauer(d, aufrunden) : null),
            ("J", t.Verlag),
            ("K", t.Angaben.Tontraeger ? "Tonträger" : "Live"),
            ("L", t.Angaben.ImHandel is { } h ? h ? "Ja" : "Nein" : null),
            // M (großes Recht) bleibt leer: Das weiß das Programm nicht
            ("N", t.Angaben.Ausschnitt switch { Ausschnitt.Fragment => "F", Ausschnitt.Potpourri => "P", Ausschnitt.Beides => "F/P", _ => null }),
            ("O", t.Iswc),
        }.Concat(Verteilen(t).Belegt.SelectMany(b => new (string Spalte, string? Text)[] { (b.Spalten.Nachname, b.Wer.Nachname), (b.Spalten.Vorname, b.Wer.Vorname) }));
        foreach (var (spalte, text) in texte.Where(x => !string.IsNullOrEmpty(x.Text)))
        {
            yield return new(spalte, z, text);
        }

        if (t.Angaben.Mitwirkende is { } n)
        {
            yield return new("D", z, null, n);
        }
    }

    private static (List<((string Nachname, string Vorname) Spalten, Musikurheber Wer)> Belegt, List<Musikurheber> Uebrig) Verteilen(Musiktitel t)
    {
        var belegt = new List<((string, string), Musikurheber)>();
        var rest = new List<Musikurheber>();
        void Setzen(IReadOnlyList<Musikurheber> wer, params string[] spalten)
        {
            belegt.AddRange(wer.Zip(spalten, (u, s) => (Namen.Single(n => n.Nachname == s), u)));
            rest.AddRange(wer.Skip(spalten.Length));
        }

        Setzen(t.Komposition, "F", "R");
        Setzen(t.Bearbeitung, "P");
        Setzen(t.Text, "H", "T", "V");
        var uebrig = rest.Distinct().ToList();
        rest = [];
        Setzen(uebrig, "X");
        return (belegt, rest);
    }

    private static bool Steht(string text, string gesucht) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Contains(gesucht, StringComparison.OrdinalIgnoreCase);

    private static FachlicherFehler Unpassend(string grund) => new("VORLAGE_UNPASSEND", $"Das ist nicht die Setlist-Vorlage der GEMA in der bekannten Form. {grund}");
}
