using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.Content;
using PdfSharp.Pdf.Content.Objects;
using PdfSharp.Pdf.IO;
using VereinPerfekt.Application.Ablage;
using CorePerfect.Ablage;

namespace VereinPerfekt.Infrastructure.Dokumente;

/// <summary>
/// Text aus PDF-Dateien für die Suche in der Ablage. Zeichen übersetzt die ToUnicode-Tabelle der Schrift, sonst gilt WinAnsi. Das genügt zum Finden; die Reihenfolge ist die im
/// PDF, nicht unbedingt die auf der Seite. Scans enthalten keinen Text.
/// </summary>
public sealed partial class Pdftext : IPdftext
{
    private const int HoechstensSeiten = 300;

    private static readonly TimeSpan Hoechstdauer = TimeSpan.FromSeconds(10);

    public string? Lesen(byte[] inhalt)
    {
        ArgumentNullException.ThrowIfNull(inhalt);
        var uhr = Stopwatch.StartNew();
        var text = new StringBuilder();
        try
        {
            using var dok = PdfReader.Open(new MemoryStream(inhalt, false), PdfDocumentOpenMode.Import);
            foreach (var seite in dok.Pages.Cast<PdfPage>().Take(HoechstensSeiten))
            {
                if (text.Length > Dateitext.HoechstensZeichen || uhr.Elapsed > Hoechstdauer)
                {
                    break;
                }

                Folge(ContentReader.ReadContent(seite), Schriften(seite), text);
                text.Append(' ');
            }
        }
#pragma warning disable CA1031 // PDFsharp wirft bei kaputten und geschützten Dateien vieles; abgelegt wird die Datei trotzdem, nur nicht durchsuchbar
        catch (Exception)
#pragma warning restore CA1031
        {
            return text.Length == 0 ? null : text.ToString();
        }

        return text.ToString();
    }

    private sealed record Schrift(bool ZweiBytes, Dictionary<int, string> Zeichen);

    private static Dictionary<string, Schrift> Schriften(PdfPage seite)
    {
        var fertig = new Dictionary<string, Schrift>();
        if (seite.Elements.GetDictionary("/Resources")?.Elements.GetDictionary("/Font") is { } schriften)
        {
            foreach (var name in schriften.Elements.Keys)
            {
                if (schriften.Elements.GetDictionary(name) is { } s)
                {
                    fertig[name] = new(s.Elements.GetName("/Subtype") == "/Type0", s.Elements.GetDictionary("/ToUnicode")?.Stream is { } t ? Tabelle(Encoding.ASCII.GetString(t.UnfilteredValue)) : []);
                }
            }
        }

        return fertig;
    }

    private static Dictionary<int, string> Tabelle(string cmap)
    {
        var zeichen = new Dictionary<int, string>();
        foreach (Match block in Einzelne().Matches(cmap))
        {
            foreach (Match m in Paar().Matches(block.Groups[1].Value))
            {
                zeichen[Zahl(m.Groups[1].Value)] = Unicode(m.Groups[2].Value);
            }
        }

        foreach (Match block in Bereiche().Matches(cmap))
        {
            foreach (Match m in Bereich().Matches(block.Groups[1].Value))
            {
                var (von, bis) = (Zahl(m.Groups[1].Value), Zahl(m.Groups[2].Value));
                var liste = Hex().Matches(m.Groups[4].Value);
                for (var c = von; c <= bis && c - von < 65536; c++)
                {
                    if (m.Groups[3].Success)
                    {
                        var start = Unicode(m.Groups[3].Value);
                        zeichen[c] = start.Length == 0 ? "" : start[..^1] + (char)(start[^1] + c - von);
                    }
                    else if (c - von < liste.Count)
                    {
                        zeichen[c] = Unicode(liste[c - von].Groups[1].Value);
                    }
                }
            }
        }

        return zeichen;
    }

    private static int Zahl(string hex) => int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private static string Unicode(string hex) => hex.Length % 4 == 0 ? Encoding.BigEndianUnicode.GetString(Convert.FromHexString(hex)) : hex.Length % 2 == 0 ? Encoding.Latin1.GetString(Convert.FromHexString(hex)) : "";

    private static void Folge(CSequence folge, Dictionary<string, Schrift> schriften, StringBuilder text)
    {
        Schrift? schrift = null;
        foreach (var o in folge.OfType<COperator>())
        {
            switch (o.OpCode.Name)
            {
                case "Tf" when o.Operands.OfType<CName>().FirstOrDefault() is { } name:
                    schrift = schriften.GetValueOrDefault(name.Name);
                    break;
                case "Tj" or "'" or "\"":
                    text.Append(o.OpCode.Name == "Tj" ? "" : " ");
                    o.Operands.OfType<CString>().ToList().ForEach(s => Zeigen(s.Value, schrift, text));
                    break;
                case "TJ":
                    foreach (var teil in o.Operands.OfType<CArray>().SelectMany(a => a))
                    {
                        if (teil is CString s)
                        {
                            Zeigen(s.Value, schrift, text);
                        }
                        else if (teil is CInteger { Value: < -180 } or CReal { Value: < -180 })
                        {
                            text.Append(' ');   // große Lücke statt Leerzeichen
                        }
                    }

                    break;
                case "Td" or "TD" or "Tm" or "T*" or "ET":
                    text.Append(' ');
                    break;
            }
        }
    }

    private static void Zeigen(string roh, Schrift? schrift, StringBuilder text)
    {
        if (schrift is { ZweiBytes: true })
        {
            for (var i = 0; i + 1 < roh.Length; i += 2)
            {
                text.Append(schrift.Zeichen.GetValueOrDefault(((roh[i] & 0xFF) << 8) | (roh[i + 1] & 0xFF), ""));
            }

            return;
        }

        foreach (var c in roh)
        {
            text.Append(schrift?.Zeichen.GetValueOrDefault(c) ?? c.ToString());
        }
    }

    [GeneratedRegex(@"beginbfchar(.*?)endbfchar", RegexOptions.Singleline)]
    private static partial Regex Einzelne();

    [GeneratedRegex(@"beginbfrange(.*?)endbfrange", RegexOptions.Singleline)]
    private static partial Regex Bereiche();

    [GeneratedRegex(@"<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]*)>")]
    private static partial Regex Paar();

    [GeneratedRegex(@"<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>\s*(?:<([0-9A-Fa-f]+)>|\[([^\]]*)\])")]
    private static partial Regex Bereich();

    [GeneratedRegex(@"<([0-9A-Fa-f]+)>")]
    private static partial Regex Hex();
}
