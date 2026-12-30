using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Kommunikation;

/// <summary>
/// Gesendetes Rundschreiben (FA-227, FA-407): Betreff und Text stehen hier einmal, mit Platzhaltern wie geschrieben, damit es als Vorlage taugt. Wer es wann
/// geschrieben hat, steht im Vorgang; wer es bekommen hat, in den Einträgen im Postausgang.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Rundschreiben : Ereignissatz
{
    public string Betreff { get; set; } = string.Empty;

    /// <summary>Markdown aus dem Texteditor; Bilder unter <see cref="Bildpfad"/>.</summary>
    public string Text { get; set; } = string.Empty;

    public Anredestil Anrede { get; set; }

    /// <summary>Nur bei <see cref="Anredestil.Gemeinsam"/>.</summary>
    public string? GemeinsameAnrede { get; set; }

    /// <summary>Adresse eines Bildes im Text, danach die Id.</summary>
    public const string Bildpfad = "rundschreiben/bild/";
}

/// <summary>Bild im Text eines Rundschreibens. Als Vorlage genommen, zeigen mehrere auf dasselbe.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Rundschreibenbild
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid RundschreibenId { get; set; }

    public Guid BildId { get; set; }
}

/// <summary>Bild, das nur noch eine <see cref="Textvorlage"/> zeigt, weil das letzte Rundschreiben damit nach der Frist gelöscht ist. Zeigt es keine Vorlage mehr, verschwindet es auch.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Vorlagenbild : Ereignissatz
{
    public Guid BildId { get; set; }
}

/// <summary>Wer aus den gewählten Einheiten ein Rundschreiben bekommt.</summary>
public enum Rundschreibenkreis
{
    [Description("Mitglieder, bei Minderjährigen die Eltern")]
    Mitglieder,
    [Description("nur Leitungen und Trainer")]
    Leitung,
    [Description("Mitglieder und Leitungen")]
    Beide,
}
