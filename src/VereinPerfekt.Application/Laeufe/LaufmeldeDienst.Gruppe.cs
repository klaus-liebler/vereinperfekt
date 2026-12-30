using System.Globalization;
using CorePerfect.Tabellen;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Laeufe;

namespace VereinPerfekt.Application.Laeufe;

/// <param name="Nummer">Zeile in der Datei.</param>
/// <param name="Start">Leer, wenn die Zeile fehlerhaft ist.</param>
public sealed record Gruppenzeile(int Nummer, string Name, int? Geburtsjahr, string? Wettbewerb, bool Warteliste, long? Cent, Startwunsch? Start, string? Fehler);

/// <summary>Geprüfte Tabelle einer Gruppe (UC-2303); gespeichert ist noch nichts.</summary>
public sealed record Gruppenpruefung(IReadOnlyList<Gruppenzeile> Zeilen)
{
    public bool Fehlerfrei => Zeilen.Count > 0 && Zeilen.All(z => z.Fehler is null);

    /// <summary>Ohne Wartende: Sie zahlen erst, wenn sie nachrücken.</summary>
    public long SummeCent => Zeilen.Where(z => !z.Warteliste).Sum(z => z.Cent ?? 0);
}

/// <summary>Sammelanmeldung einer Schulklasse, Firma oder Laufgruppe per Tabelle (UC-2303): eine Anmeldung, eine Forderung, eine persönliche Seite.</summary>
public sealed partial class LaufmeldeDienst
{
    public const int GruppeHoechstens = 300;

    /// <summary>Steht in der Vorlage als Nachname; solche Zeilen zählen nicht, auch wenn sie jemand stehen lässt.</summary>
    private const string Beispielzeile = "bitte löschen";

    private static readonly Tabellengrenzen Gruppengrenzen = new(1024 * 1024, GruppeHoechstens, 30, 10L * 1024 * 1024);

    private enum Gruppenspalte
    {
        Ignorieren,
        Vorname,
        Nachname,
        Geburtsjahr,
        Wertung,
        Wettbewerb,
        Startart,
        Verein,
        NameOeffentlich,
        Unterstuetzung,
    }

    private static readonly Dictionary<Gruppenspalte, string[]> Gruppenbezeichnungen = new()
    {
        [Gruppenspalte.Vorname] = ["Vorname"], [Gruppenspalte.Nachname] = ["Nachname", "Name", "Familienname"], [Gruppenspalte.Geburtsjahr] = ["Geburtsjahr", "Jahrgang", "Geburtsdatum"],
        [Gruppenspalte.Wertung] = ["Wertung", "Geschlecht"], [Gruppenspalte.Wettbewerb] = ["Wettbewerb", "Strecke", "Lauf"], [Gruppenspalte.Startart] = ["Startart", "Start"],
        [Gruppenspalte.Verein] = ["Verein", "Team", "Verein oder Team", "Klasse", "Firma"], [Gruppenspalte.NameOeffentlich] = ["Name öffentlich"], [Gruppenspalte.Unterstuetzung] = ["Unterstützung", "Bitte melden"],
    };

    /// <summary>Leere Vorlage zum Ausfüllen, mit einer Beispielzeile je Wettbewerb.</summary>
    public async Task<byte[]?> GruppenvorlageAsync(string code, CancellationToken abbruch = default) =>
        await InfoAsync(code, abbruch) is not { } l ? null : Tabellenschreiber.Excel("Anmeldung",
            ["Vorname", "Nachname", "Geburtsjahr", "Wertung (w, m, d)", "Wettbewerb", "Startart", "Verein oder Team", "Name öffentlich", "Unterstützung"],
            [.. l.Wettbewerbe.Select(w => (IReadOnlyList<object?>)["Beispiel", Beispielzeile, w.Angaben.JahrgangAb ?? w.Angaben.JahrgangBis ?? l.Datum.Year - 30, "w", w.Angaben.Name, "zu Fuß", "", "nein", "nein"])]);

    /// <summary>Liest und prüft die Tabelle, ohne etwas zu speichern.</summary>
    public async Task<Gruppenpruefung> GruppePruefenAsync(string code, string dateiname, byte[] inhalt, string? rabattcode, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(inhalt);
        var l = await InfoAsync(code, abbruch) ?? throw LaufDienst.Unbekannt();
        l.Offen.Sicherstellen();
        Tabelle tabelle;
        try
        {
            tabelle = Tabellenleser.Lesen(dateiname, inhalt, Gruppengrenzen);
        }
        catch (Tabellenfehler f)
        {
            throw new FachlicherFehler("DATEI_UNLESBAR", f.Message);
        }

        var felder = Zuordnung.Vorschlagen(tabelle.Spalten.Select(s => s.Split('(')[0].Trim()).ToList(), Gruppenbezeichnungen);
        if (new[] { Gruppenspalte.Vorname, Gruppenspalte.Nachname, Gruppenspalte.Geburtsjahr, Gruppenspalte.Wertung }.Where(s => !felder.Contains(s)).ToList() is { Count: > 0 } fehlen)
        {
            throw new FachlicherFehler("SPALTEN", $"In der Tabelle fehlt: {string.Join(", ", fehlen)}. Bitte die Vorlage benutzen.");
        }

        var zeilen = tabelle.Zeilen.Where(z => z.Werte.Any(w => w.Length > 0) && !z.Werte.Contains(Beispielzeile)).ToList();
        if (zeilen.Count == 0)
        {
            throw new FachlicherFehler("DATEI_LEER", "In der Datei stehen nur Überschriften.");
        }

        var rabatt = await RabattAsync(l.Id, rabattcode, zeilen.Count, abbruch);
        var belegt = l.Wettbewerbe.ToDictionary(w => w.Id, w => w.Belegt);
        var warteschlange = (await Startplaetze.DesLaufs(db, l.Id).Where(s => s.Warteliste && s.BeendetDurchId == null).Select(s => s.LaufwettbewerbId).Distinct().ToListAsync(abbruch)).ToHashSet();
        var gesehen = new HashSet<string>();
        return new([.. zeilen.Select(z => Lesen(z, l, felder, belegt, warteschlange, gesehen, rabatt))]);
    }

    private Gruppenzeile Lesen(Tabellenzeile z, Laufinfo l, IReadOnlyList<Gruppenspalte> felder, Dictionary<Guid, int> belegt, HashSet<Guid> warteschlange, HashSet<string> gesehen, Laufrabatt? rabatt)
    {
        string? Wert(Gruppenspalte s) => felder.Select((f, i) => (f, i)).Where(x => x.f == s && x.i < z.Werte.Count).Select(x => z.Werte[x.i].Trim()).FirstOrDefault(w => w.Length > 0);
        var (vorname, nachname) = (Wert(Gruppenspalte.Vorname), Wert(Gruppenspalte.Nachname));
        var fehler = new List<string>();
        if (vorname is null || nachname is null || vorname.Length > 200 || nachname.Length > 200)
        {
            fehler.Add("Vor- und Nachname fehlen oder sind zu lang");
        }

        // Aus einem Geburtsdatum zählt nur das Jahr; mehr wird nicht gebraucht und nicht gespeichert.
        var roh = Wert(Gruppenspalte.Geburtsjahr);
        var jahrgang = int.TryParse(roh, NumberStyles.None, CultureInfo.InvariantCulture, out var j) && j is > 1000 and < 3000 ? j : Zuordnung.Datum(roh, Heute)?.Year;
        if (jahrgang is null || jahrgang > Heute.Year || jahrgang < Heute.Year - 120)
        {
            fehler.Add("Geburtsjahr prüfen");
            jahrgang = null;
        }

        Laufwertung? wertung = Zuordnung.Schluessel(Wert(Gruppenspalte.Wertung)) switch
        {
            "w" or "weiblich" or "frau" or "frauen" => Laufwertung.Frauen,
            "m" or "maennlich" or "mann" or "maenner" => Laufwertung.Maenner,
            "d" or "divers" or "x" or "offen" or "ohneangabe" => Laufwertung.Offen,
            _ => null,
        };
        if (wertung is null)
        {
            fehler.Add("Wertung fehlt (w, m oder d)");
        }

        var name = Wert(Gruppenspalte.Wettbewerb);
        var w = name is null && l.Wettbewerbe.Count == 1 ? l.Wettbewerbe[0] : l.Wettbewerbe.FirstOrDefault(x => Zuordnung.Schluessel(x.Angaben.Name) == Zuordnung.Schluessel(name));
        if (w is null)
        {
            fehler.Add($"Wettbewerb {(name is null ? "fehlt" : $"„{name}“ gibt es nicht")}; möglich: {string.Join(", ", l.Wettbewerbe.Select(x => x.Angaben.Name))}");
        }
        else if (jahrgang < w.Angaben.JahrgangAb || jahrgang > w.Angaben.JahrgangBis)
        {
            fehler.Add($"„{w.Angaben.Name}“ ist für die Jahrgänge {Jahrgaenge(w.Angaben.JahrgangAb, w.Angaben.JahrgangBis)}");
        }

        Startart? art = Wert(Gruppenspalte.Startart) is not { } a ? Startart.ZuFuss
            : a.Contains("rollstuhl", StringComparison.OrdinalIgnoreCase) ? Startart.Rollstuhl : a.Contains("handbike", StringComparison.OrdinalIgnoreCase) ? Startart.Handbike
            : a.Contains("fuß", StringComparison.OrdinalIgnoreCase) || a.Contains("fuss", StringComparison.OrdinalIgnoreCase) ? Startart.ZuFuss : null;
        if (art is null)
        {
            fehler.Add("Startart: zu Fuß, im Rollstuhl oder mit dem Handbike");
        }

        var verein = Wert(Gruppenspalte.Verein);
        if (verein?.Length > 200)
        {
            fehler.Add("Verein oder Team ist zu lang");
        }

        if (!gesehen.Add($"{w?.Id}|{Suchtext.Normalisieren($"{vorname} {nachname}")}|{jahrgang}"))
        {
            fehler.Add("steht schon weiter oben");
        }

        var anzeige = $"{vorname} {nachname}".Trim();
        if (fehler.Count > 0)
        {
            return new(z.Nummer, anzeige, jahrgang, w?.Angaben.Name, false, null, null, string.Join("; ", fehler));
        }

        var voll = w!.Angaben.Hoechstzahl is { } h && (warteschlange.Contains(w.Id) || belegt[w.Id] >= h);
        var cent = Startplaetze.Preis(w.Angaben.Preise.Select(p => new Startpreis { Bis = p.Bis, BisAlter = p.BisAlter, Kontingent = p.Kontingent, BetragCent = p.BetragCent }), Heute, jahrgang!.Value, l.Datum.Year,
            belegt[w.Id], rabatt);
        belegt[w.Id] += voll ? 0 : 1;
        return new(z.Nummer, anzeige, jahrgang, w.Angaben.Name, voll, cent,
            new(w.Id, vorname!, nachname!, jahrgang.Value, wertung!.Value, art!.Value, verein, Zuordnung.Ja(Wert(Gruppenspalte.NameOeffentlich)), Zuordnung.Ja(Wert(Gruppenspalte.Unterstuetzung))), null);
    }

    /// <summary>Meldet die geprüfte Gruppe an. Preise und freie Plätze rechnet der Dienst dabei neu.</summary>
    public async Task<Ergebnis<string>> GruppeAnmeldenAsync(string code, Meldeentwurf e, CancellationToken abbruch = default)
    {
        var id = await IdAsync(db, code, abbruch) ?? throw LaufDienst.Unbekannt();
        var (l, v) = await LadenAsync(id, abbruch);
        Offen(l, v).Sicherstellen();
        return await MeldenAsync(l, v, e, Vorgang.Neu("Gruppe zum Lauf angemeldet", zeit.GetUtcNow(), Kanal.Oeffentlich, ausfuehrung.PersonId), false, abbruch, GruppeHoechstens);
    }
}
