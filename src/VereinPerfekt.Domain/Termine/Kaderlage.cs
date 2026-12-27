using CorePerfect.Ressourcen;

namespace VereinPerfekt.Domain.Termine;

/// <summary>Reicht es für ein Spiel (FA-728)? Gerechnet aus Zusagen, Kader und Bedarf, nie gespeichert.</summary>
/// <param name="Zugesagt">Zusagen ohne Betreuende und ohne Personen, die nicht im Kader sind; jede Person einmal.</param>
/// <param name="Offen">Zusätzlich ohne Antwort.</param>
/// <param name="Mindestzahl">Für die ganze Mannschaft; leer = nur Positionen werden geprüft.</param>
/// <param name="Wunschzahl">Mit so vielen ist der Kader gut besetzt.</param>
/// <param name="Positionen">Alle Positionen, für die der Verein einen Bedarf hinterlegt hat.</param>
/// <param name="Fehlende">Positionen unter ihrer Mindestzahl.</param>
public sealed record Kaderlage(int Zugesagt, int Offen, int? Mindestzahl, int? Wunschzahl, int Positionen, IReadOnlyList<string> Fehlende)
{
    /// <summary>Ohne Zahlen gibt es nichts zu prüfen.</summary>
    public bool Geprueft => Mindestzahl is not null || Positionen > 0;

    public bool Vollstaendig => Zugesagt >= (Mindestzahl ?? 0) && Fehlende.Count == 0;

    public Bedarfsstufe Stufe => !Vollstaendig ? Bedarfsstufe.Fehlt : Zugesagt < Wunschzahl ? Bedarfsstufe.Knapp : Bedarfsstufe.Gut;

    /// <summary>Ein Satz ohne Namen, z. B. „9 von 7 zugesagt, es fehlt noch: Torwart“.</summary>
    /// <param name="vorab">Vorabanfrage: Dann haben sie nicht zugesagt, sie könnten.</param>
    public string Text(bool vorab)
    {
        var zahl = $"{Zugesagt}{(Mindestzahl is { } m ? $" von {m}" : "")} {(vorab ? Zugesagt == 1 && Mindestzahl is null ? "könnte" : "könnten" : "zugesagt")}";
        var luecken = new List<string>();
        if (Mindestzahl is { } mindestens && Zugesagt < mindestens)
        {
            luecken.Add($"{mindestens - Zugesagt} für die Mannschaft");
        }

        luecken.AddRange(Fehlende);
        return luecken.Count > 0 ? $"{zahl}, es fehlt noch: {string.Join(", ", luecken)}"
            : !Geprueft ? zahl : Stufe == Bedarfsstufe.Knapp ? $"{zahl}, vollständig, aber knapp (gewünscht {Wunschzahl})" : $"{zahl}, vollständig";
    }
}
