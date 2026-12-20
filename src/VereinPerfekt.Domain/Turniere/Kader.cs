using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Turniere;

public enum Kaderrolle
{
    [Description("Spieler/in")]
    Spieler,
    [Description("Betreuer/in")]
    Betreuer,

    /// <summary>Begleitperson für ein Kind mit besonderen Bedürfnissen (Modul 6); zählt nicht zur Höchstzahl.</summary>
    Begleitperson,
}

/// <summary>Welche Kaderangaben ein Turnier verlangt (beim Anlegen festgelegt).</summary>
public enum Kaderangabe
{
    /// <summary>Kein Kader, z. B. bei Kinderturnieren: gemeldet wird nur die Mannschaft.</summary>
    [Description("kein Kader nötig")]
    Keine,
    [Description("Kader mit Namen")]
    Namen,
}

/// <summary>
/// Eintrag im Kader einer Mannschaft bei einem Turnier (UC-810, UC-1004): entweder einer gemeldeten Mannschaft im eigenen Turnier oder der
/// eigenen Mannschaft bei einer <see cref="Auswaerts.Auswaertsteilnahme"/> – genau eines. Wer im Verein ist, steht als Person drin; Gäste
/// datensparsam mit Name und Geburtsjahr statt Geburtsdatum, Pass-Nr. nur wenn verlangt – genau eines von Person und Name (Prüfbedingungen).
/// Sichtbar nur für die Turnierleitung und den meldenden Verein; Gastdaten werden nach der Frist im Vereinsprofil gelöscht (<see cref="Kaderloeschung"/>).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
[Schutzstufe(Schutzstufe.Sensibel)]
public class Kadereintrag : Arbeitsdatensatz
{
    public Guid? TurniermannschaftId { get; set; }

    public Guid? AuswaertsteilnahmeId { get; set; }

    /// <summary>Person aus dem eigenen Verein; sonst leer.</summary>
    public Guid? PersonId { get; set; }

    /// <summary>Name eines Gastes (ohne Person); sonst leer.</summary>
    public string? Name { get; set; }

    /// <summary>Geburtsjahr eines Gastes; bei Personen folgt es aus dem Geburtsdatum und bleibt leer.</summary>
    public int? Geburtsjahr { get; set; }

    public string? Passnummer { get; set; }

    /// <summary>
    /// false: bewusst nicht im Kader, obwohl zugesagt (Auswärts: Zusage heißt sonst „im Kader“). Bei gemeldeten Gästen immer true.
    /// </summary>
    public bool Aufgestellt { get; set; } = true;

    public Kaderrolle Rolle { get; set; }

    /// <summary>Rückennummer, falls die Ausschreibung sie verlangt oder der Verein sie angibt.</summary>
    public int? Rueckennummer { get; set; }

    /// <summary>Position (z. B. Tor, Abwehr), falls verlangt.</summary>
    public string? Position { get; set; }

    /// <summary>Hinweis, z. B. auf Unterstützungsbedarf; nur für die Turnierleitung.</summary>
    public string? Bemerkung { get; set; }

    /// <summary>Zeitpunkt der Anlage bzw. letzten Änderung (Vorgänge müssen geladen sein).</summary>
    public DateTimeOffset Stand => (GeaendertDurch ?? AngelegtDurch).Zeitpunkt;
}

/// <summary>Der meldende Verein bestätigt Kader und Ausschreibung (UC-810 Folgeschritt). Spätere Änderungen verlangen eine neue Bestätigung.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Kaderbestaetigung : Ereignissatz
{
    public Guid TurniermannschaftId { get; set; }

    /// <summary>Anzahl der Kadereinträge bei der Bestätigung (Nachweis); weicht der Kader ab, gilt die Bestätigung nicht mehr.</summary>
    public int Eintraege { get; set; }

    /// <summary>Name, mit dem die meldende Person bestätigt hat (Gäste haben kein Konto).</summary>
    public string BestaetigtVon { get; set; } = string.Empty;
}

/// <summary>Kaderdaten (meist von Kindern anderer Vereine) bleiben nur so lange, wie Rückfragen zum Turnier zu erwarten sind (FA-809).</summary>
public static class Kaderloeschung
{
    /// <param name="frist">Tage nach dem Turnier, <see cref="Verein.Aufbewahrungsfristen.Kaderdaten"/>.</param>
    public static bool Faellig(DateOnly turniertag, DateOnly heute, int frist) => turniertag.AddDays(frist) < heute;
}

/// <summary>Gilt die jüngste Bestätigung noch? Nein, wenn danach jemand eingetragen oder entfernt wurde.</summary>
public static class Kaderstand
{
    public static bool Bestaetigt(Kaderbestaetigung? letzte, IReadOnlyCollection<Kadereintrag> kader)
    {
        ArgumentNullException.ThrowIfNull(kader);
        return letzte is not null && letzte.Eintraege == kader.Count && kader.All(k => k.Stand <= letzte.Vorgang.Zeitpunkt);
    }
}

/// <summary>
/// Regeln der Ausschreibung für die Kaderprüfung: was anzugeben ist und mit welcher Vorlaufzeit (Klaus 19.12.2026). Die Zusage (Meldung der
/// Mannschaft) braucht noch keinen Kader; er muss erst <see cref="VorlaufMinuten"/> vor dem ersten Spiel feststehen.
/// </summary>
public sealed record Kaderregeln(int? JahrgangAb, int? JahrgangBis, int? Hoechstzahl, bool PassnummerPflicht, Kaderangabe Angabe = Kaderangabe.Namen,
    bool RueckennummerPflicht = false, bool PositionPflicht = false, int? VorlaufMinuten = null)
{
    public bool KaderNoetig => Angabe != Kaderangabe.Keine;

    /// <summary>Bis wann der Kader feststehen muss: erstes Spiel der Mannschaft minus Vorlauf.</summary>
    public DateTimeOffset Kaderfrist(DateTimeOffset erstesSpiel) => erstesSpiel.AddMinutes(-(VorlaufMinuten ?? 0));
}

/// <summary>Ergebnis einer Prüfung: <see cref="Sperrt"/> heißt, so kann der Kader nicht bestätigt werden.</summary>
public sealed record Befund(string Text, bool Sperrt);

/// <summary>Prüfregeln aus der Turnierordnung (FA-809). Deterministisch; die Spielberechtigung selbst prüft der Verband ⚑.</summary>
public static class Kaderpruefung
{
    public static IReadOnlyList<Befund> Pruefen(Kaderregeln regeln, IReadOnlyCollection<Kadereintrag> kader)
    {
        ArgumentNullException.ThrowIfNull(regeln);
        ArgumentNullException.ThrowIfNull(kader);
        var befunde = new List<Befund>();
        if (!regeln.KaderNoetig)
        {
            return befunde;
        }

        var spieler = kader.Where(k => k.Rolle == Kaderrolle.Spieler).ToList();
        if (spieler.Count == 0)
        {
            befunde.Add(new("Noch keine Spieler/innen gemeldet.", true));
        }

        if (regeln.Hoechstzahl is { } max && spieler.Count > max)
        {
            befunde.Add(new($"{spieler.Count} Spieler/innen gemeldet, erlaubt sind höchstens {max}.", true));
        }

        foreach (var s in spieler)
        {
            if (s.Geburtsjahr is null && (regeln.JahrgangAb is not null || regeln.JahrgangBis is not null))
            {
                befunde.Add(new($"{s.Name}: Geburtsjahr fehlt.", true));
            }
            else if (s.Geburtsjahr is { } j && (j < regeln.JahrgangAb || j > regeln.JahrgangBis))
            {
                befunde.Add(new($"{s.Name}: Jahrgang {j} ist nicht zugelassen ({Spanne(regeln)}).", true));
            }

            if (regeln.PassnummerPflicht && string.IsNullOrWhiteSpace(s.Passnummer))
            {
                befunde.Add(new($"{s.Name}: Pass- bzw. Lizenznummer fehlt.", true));
            }

            if (regeln.RueckennummerPflicht && s.Rueckennummer is null)
            {
                befunde.Add(new($"{s.Name}: Rückennummer fehlt.", true));
            }

            if (regeln.PositionPflicht && string.IsNullOrWhiteSpace(s.Position))
            {
                befunde.Add(new($"{s.Name}: Position fehlt.", true));
            }
        }

        foreach (var nummer in spieler.Where(s => s.Rueckennummer is not null).GroupBy(s => s.Rueckennummer).Where(g => g.Count() > 1))
        {
            befunde.Add(new($"Rückennummer {nummer.Key} ist doppelt vergeben ({string.Join(", ", nummer.Select(s => s.Name))}).", true));
        }

        foreach (var doppelt in kader.GroupBy(k => (k.Name ?? string.Empty).Trim(), StringComparer.CurrentCultureIgnoreCase).Where(g => g.Count() > 1))
        {
            befunde.Add(new($"{doppelt.Key} steht mehrfach im Kader.", false));
        }

        if (spieler.Count > 0 && !kader.Any(k => k.Rolle == Kaderrolle.Betreuer))
        {
            befunde.Add(new("Keine Betreuerin und kein Betreuer angegeben (Ansprechperson vor Ort, Kinderschutz).", false));
        }

        return befunde;
    }

    private static string Spanne(Kaderregeln r) =>
        (r.JahrgangAb, r.JahrgangBis) switch
        {
            ({ } a, { } b) when a == b => $"nur {a}",
            ({ } a, { } b) => $"{a} bis {b}",
            ({ } a, null) => $"ab {a}",
            (null, { } b) => $"bis {b}",
            _ => "ohne Grenze",
        };
}
