namespace VereinPerfekt.Application.Kern;

/// <param name="Text">Darf Zeilenumbrüche enthalten.</param>
/// <param name="Fett">Hervorgehoben.</param>
/// <param name="Klein">Kleingedrucktes.</param>
/// <param name="Bild">PNG über dem Text, z. B. eine Unterschrift.</param>
public sealed record Absatz(string Text, bool Fett = false, bool Klein = false, byte[]? Bild = null);

/// <param name="Kopf">Überschriften.</param>
/// <param name="Zeilen">Je Zeile so viele Werte wie Überschriften.</param>
/// <param name="BetragRechts">Die letzte Spalte steht rechts (Beträge).</param>
public sealed record Anlage(string Titel, IReadOnlyList<string> Kopf, IReadOnlyList<IReadOnlyList<string>> Zeilen, bool BetragRechts = true);

/// <summary>Brief oder Bescheinigung auf dem Briefpapier des Vereins.</summary>
/// <param name="Absender">Name, darunter die Anschrift.</param>
/// <param name="Empfaenger">Zeilen des Anschriftfelds.</param>
/// <param name="OrtDatum">Rechts über dem Titel.</param>
/// <param name="Titel">Überschrift, auch Titel der Datei.</param>
/// <param name="Absaetze">Text.</param>
/// <param name="Anlagen">Tabellen am Ende; die erste beginnt auf einer neuen Seite.</param>
public sealed record Schriftstueck(IReadOnlyList<string> Absender, IReadOnlyList<string> Empfaenger, string OrtDatum, string Titel, IReadOnlyList<Absatz> Absaetze, IReadOnlyList<Anlage>? Anlagen = null);

/// <summary>Urkunde im Querformat mit QR-Code zur Echtheitsprüfung (FA-2308).</summary>
/// <param name="Platz">Leer ohne Platzierung.</param>
/// <param name="Pruefadresse">Adresse, die den heutigen Stand zeigt; steht als QR-Code und als Text darauf.</param>
/// <param name="Logo">Zeichen des Vereins als PNG oder JPG.</param>
/// <param name="Unterschrift">Name und Funktion unter der Linie; leer = ohne.</param>
public sealed record Urkunde(string Verein, string Titel, string Name, string? Zusatz, string Text, string Ergebnis, string? Platz, string OrtDatum, string Pruefadresse,
    byte[]? Logo = null, string? Unterschrift = null, IReadOnlyList<Sponsorbild>? Sponsoren = null);

/// <summary>Sponsor auf einem gedruckten Stück; ohne Logo steht der Name da.</summary>
public sealed record Sponsorbild(string Name, byte[]? Logo);

/// <summary>Eintrittskarte mit QR-Code (UC-1503). Ohne Namen: Wer die Karte hat, darf hinein.</summary>
/// <param name="Wann">Tag, Beginn und Einlass.</param>
/// <param name="Art">Kartenart und Preis.</param>
/// <param name="Code">Inhalt des QR-Codes, auch zum Abtippen.</param>
public sealed record Eintrittskarte(string Verein, string Titel, string Wann, string Ort, string Platz, string Art, string Code, string Hinweis = "Der Code gilt einmal. Bitte nicht weitergeben oder veröffentlichen.");

/// <param name="Wer">Urheber; leer bei freien Punkten.</param>
public sealed record Heftzeile(string Titel, string? Wer, string? Ensemble);

public sealed record Heftgruppe(string Titel, IReadOnlyList<(string Aufgabe, string Namen)> Mitwirkende);

/// <summary>Programmheft in A5 (UC-2707).</summary>
/// <param name="Reihe">Name der Veranstaltung, wenn der Titel anders lautet.</param>
public sealed record Programmheft(string Verein, string? Reihe, string Titel, string Wann, string Ort, string? Dauer, string? Barrierefreiheit, IReadOnlyList<Heftzeile> Folge, IReadOnlyList<Heftgruppe> Gruppen,
    IReadOnlyList<Sponsorbild>? Sponsoren = null);

/// <summary>Unterschrift auf dem Bildschirm (FA-1205).</summary>
/// <param name="Bild">PNG.</param>
public sealed record Unterschriftszeile(string Name, string Aufgabe, string Wann, byte[] Bild);

/// <summary>Port für PDF-Dateien.</summary>
public interface IPdfErzeuger
{
    byte[] Erzeugen(Schriftstueck schriftstueck) => Erzeugen([schriftstueck]);

    /// <summary>Mehrere Briefe in einer Datei, jeder beginnt auf einer neuen Seite.</summary>
    byte[] Erzeugen(IReadOnlyList<Schriftstueck> briefe);

    byte[] Urkunde(Urkunde urkunde);

    /// <summary>Eintrittskarten, jede auf einer eigenen Seite in A6.</summary>
    byte[] Karten(IReadOnlyList<Eintrittskarte> karten);

    byte[] Programmheft(Programmheft heft);

    /// <summary>Ordnet A5-Seiten paarweise auf A4 quer an: beidseitig gedruckt (an der kurzen Kante gedreht), in der Mitte gefaltet, stimmt die Reihenfolge.</summary>
    byte[] ZumFalten(byte[] seiten);

    /// <summary>Hängt ein Blatt mit Unterschriften an eine unveränderte PDF-Datei; ihre Prüfsumme (SHA-256) steht mit auf dem Blatt.</summary>
    byte[] MitUnterschriften(byte[] pdf, string titel, IReadOnlyList<Unterschriftszeile> unterschriften);

    /// <summary>Hängt fertige PDF-Dateien unverändert hintereinander, z. B. zum Drucken in einem Zug.</summary>
    byte[] Zusammenfuegen(string titel, IReadOnlyList<byte[]> dateien);
}
