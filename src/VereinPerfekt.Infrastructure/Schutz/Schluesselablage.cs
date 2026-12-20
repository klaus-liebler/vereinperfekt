using System.Text.Json;

namespace VereinPerfekt.Infrastructure.Schutz;

/// <summary>Schlüsseldateien im Schlüsselordner (<c>Speicher:Schluessel</c>): einmal erzeugen, nur für den Dienst lesbar, nie überschreiben.</summary>
internal static class Schluesselablage
{
    public static T LadenOderErzeugen<T>(string datei, Func<T> erzeugen) where T : class
    {
        if (File.Exists(datei))
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(datei)) ?? throw new InvalidOperationException($"{datei} ist leer.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(datei)!);
        var neu = erzeugen();
        var optionen = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            optionen.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using var strom = new FileStream(datei, optionen);
        JsonSerializer.Serialize(strom, neu);
        return neu;
    }
}
