namespace VereinPerfekt.Domain.Gemeinsam;

/// <summary>
/// Prüfergebnis (wie VhsPerfekt „Freigabe“ und SchulPerfekt FK-00 R12): erlaubt ja/nein, Grundcode, Text, wer darf, Abhilfe als Sprungziel.
/// Jede fachliche Prüfung liefert es; die Oberfläche zeigt nur das Ergebnis (gesperrte Schaltfläche mit Grund).
/// </summary>
public sealed record Freigabe(bool Erlaubt, string Grundcode, string Text, string? WerDarf = null, Sprungziel? Abhilfe = null)
{
    public static readonly Freigabe Ja = new(true, "OK", string.Empty);

    public static Freigabe Nein(string grundcode, string text, string? werDarf = null, Sprungziel? abhilfe = null) =>
        new(false, grundcode, text, werDarf, abhilfe);

    /// <summary>Erste Sperre aus mehreren Prüfungen, sonst erlaubt.</summary>
    public static Freigabe Alle(params Freigabe[] pruefungen) => pruefungen.FirstOrDefault(p => !p.Erlaubt) ?? Ja;

    /// <summary>Wirft einen <see cref="FachlicherFehler"/>, wenn nicht erlaubt (Dienste prüfen selbst).</summary>
    public void Sicherstellen()
    {
        if (!Erlaubt)
        {
            throw new FachlicherFehler(Grundcode, Text, WerDarf, Abhilfe);
        }
    }

    /// <summary>Vollständiger Text für Tooltip und Bildschirmleser .</summary>
    public string Erklaerung => Erlaubt ? string.Empty
        : string.Join(" ", new[] { Text, WerDarf is null ? null : $"Wer darf: {WerDarf}.", Abhilfe is null ? null : $"Abhilfe: {Abhilfe.Text}." }
            .Where(t => t is not null));
}

/// <summary>Ziel in der Oberfläche, in dem etwas erledigt wird.</summary>
public sealed record Sprungziel(string Text, string Adresse);

/// <summary>Fachliche Ablehnung mit Grund (wird in der Oberfläche als erklärte Meldung gezeigt, nie als technischer Fehler).</summary>
public sealed class FachlicherFehler(string grundcode, string text, string? werDarf = null, Sprungziel? abhilfe = null) : Exception(text)
{
    public string Grundcode { get; } = grundcode;

    public string? WerDarf { get; } = werDarf;

    public Sprungziel? Abhilfe { get; } = abhilfe;

    public Freigabe AlsFreigabe => Freigabe.Nein(Grundcode, Message, WerDarf, Abhilfe);
}

/// <summary>Ein angebotener nächster Schritt nach einer Aktion (Q-01).</summary>
public sealed record Folgeschritt(string Text, string Adresse, bool Hauptschritt = false);

/// <summary>Ergebnis einer erfolgreichen Aktion: Meldung plus Folgeschritte, einer davon Hauptschritt (wie VhsPerfekt „NaechsteSchritte“).</summary>
public sealed record NaechsteSchritte(string Meldung, IReadOnlyList<Folgeschritt> Schritte)
{
    public static NaechsteSchritte Mit(string meldung, params Folgeschritt[] schritte) => new(meldung, schritte);

    public Folgeschritt? Hauptschritt => Schritte.FirstOrDefault(s => s.Hauptschritt) ?? Schritte.FirstOrDefault();
}

/// <summary>Zeitzone des Vereins: Speicherung in UTC, Anzeige in Europe/Berlin (Q-12).</summary>
public static class Vereinszeit
{
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    public static DateTime Lokal(DateTimeOffset utc) => TimeZoneInfo.ConvertTime(utc, Zone).DateTime;

    public static DateOnly Heute(TimeProvider zeit) => DateOnly.FromDateTime(Lokal(zeit.GetUtcNow()));
}

/// <summary>Ergebnis einer Aktion mit Wert und Folgeschritten.</summary>
public sealed record Ergebnis<T>(T Wert, NaechsteSchritte Folgeschritte);
