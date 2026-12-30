namespace VereinPerfekt.Domain.Verein;

/// <summary>Bestimmter Artikel eines Worts, das der Verein selbst wählt; daraus ergeben sich „zum Training“ und „zur Probe“.</summary>
public enum Wortartikel
{
    Der,
    Die,
    Das,
}

/// <summary>
/// Wie der Verein seine regelmäßigen Termine nennt (FA-235): „das Training“, „die Probe“, „die Sitzung“. Die Vorgabe kommt aus der Grundart
/// (<see cref="Profilvorlage"/>), der Verein kann sie im Vereinsprofil ändern. Sätze entstehen nur über die Formen hier; wo keine passt, heißt es „Termin“.
/// Der Dativ der Mehrzahl fehlt mit Absicht, er lässt sich aus einem fremden Wort nicht sicher bilden.
/// </summary>
/// <param name="Einzahl">Training, Probe.</param>
/// <param name="Mehrzahl">Trainings, Proben.</param>
public sealed record Terminbegriff(string Einzahl, string Mehrzahl, Wortartikel Artikel)
{
    public const int Hoechstlaenge = 40;

    private bool Weiblich => Artikel == Wortartikel.Die;

    /// <summary>Für Menü und Überschriften: die Mehrzahl, nur „Training“ steht schon für alle.</summary>
    public string Ueberschrift => Einzahl == "Training" ? Einzahl : Mehrzahl;

    /// <summary>„das Training“, „die Probe“, „der Übungsabend“.</summary>
    public string Werfall => $"{(Artikel == Wortartikel.Der ? "der" : Weiblich ? "die" : "das")} {Einzahl}";

    /// <summary>„zum Training“, „zur Probe“; mit Eigenschaftswort „zum nächsten Training“.</summary>
    public string Zu(string? eigenschaft = null) => $"{(Weiblich ? "zur" : "zum")} {Vor(eigenschaft)}{Einzahl}";

    /// <summary>„beim Training“, „bei der Probe“.</summary>
    public string Bei => $"{(Weiblich ? "bei der" : "beim")} {Einzahl}";

    /// <summary>„vom Training“, „von der Probe“.</summary>
    public string Von => $"{(Weiblich ? "von der" : "vom")} {Einzahl}";

    /// <summary>Wemfall mit Artikel: „dem ersten Training“, „der ersten Probe“.</summary>
    public string Wemfall(string? eigenschaft = null) => $"{(Weiblich ? "der" : "dem")} {Vor(eigenschaft)}{Einzahl}";

    /// <summary>Wemfall: „jedem Training“, „jeder Probe“.</summary>
    public string Jedem => $"{(Weiblich ? "jeder" : "jedem")} {Einzahl}";

    /// <summary>Der erste Besuch ohne Mitgliedschaft: „Probetraining“, „Schnupperprobe“.</summary>
    public string Schnuppern => Einzahl == "Training" ? "Probetraining" : Einzahl.Contains(' ', StringComparison.Ordinal) || Einzahl.Contains('-', StringComparison.Ordinal) ? "Schnuppertermin" : $"Schnupper{Einzahl.ToLower(System.Globalization.CultureInfo.GetCultureInfo("de-DE"))}";

    private bool SchnuppernWeiblich => Weiblich && Schnuppern != "Schnuppertermin";

    /// <summary>„zum Probetraining“, „zur Schnupperprobe“.</summary>
    public string ZumSchnuppern => $"{(SchnuppernWeiblich ? "zur" : "zum")} {Schnuppern}";

    /// <summary>„ein Probetraining“, „eine Schnupperprobe“.</summary>
    public string EinSchnuppern => $"{(SchnuppernWeiblich ? "eine" : "ein")} {Schnuppern}";

    /// <summary>Was an welchem Termin dran ist, immer „der …plan“; Zusammensetzungen mit fremden Wörtern gelingen nicht sicher.</summary>
    public string Plan => Einzahl switch { "Training" => "Trainingsplan", "Probe" => "Probenplan", _ => "Ablaufplan" };

    private static string Vor(string? eigenschaft) => eigenschaft is null ? "" : eigenschaft + " ";
}
