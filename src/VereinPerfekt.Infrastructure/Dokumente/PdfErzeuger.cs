using System.Reflection;
using MigraDoc.DocumentObjectModel;
using MigraDoc.Rendering;
using PdfSharp.Fonts;
using VereinPerfekt.Application.Kern;

namespace VereinPerfekt.Infrastructure.Dokumente;

/// <summary>PDF mit MigraDoc, Schriften eingebettet (Liberation Sans, SIL OFL 1.1), damit es auf jedem System gleich aussieht.</summary>
public sealed class PdfErzeuger : IPdfErzeuger
{
    static PdfErzeuger() => GlobalFontSettings.FontResolver = new Schriften();

    public byte[] Erzeugen(IReadOnlyList<Schriftstueck> briefe)
    {
        ArgumentNullException.ThrowIfNull(briefe);
        var dok = new Document();
        dok.Info.Title = briefe[0].Titel;
        var normal = dok.Styles[StyleNames.Normal]!;
        (normal.Font.Name, normal.Font.Size) = ("Liberation Sans", 10.5);
        foreach (var b in briefe)
        {
            Brief(dok, b);
        }

        var renderer = new PdfDocumentRenderer { Document = dok };
        renderer.RenderDocument();
        using var ziel = new MemoryStream();
        renderer.PdfDocument.Save(ziel, false);
        return ziel.ToArray();
    }

    private static void Brief(Document dok, Schriftstueck schriftstueck)
    {
        var s = dok.AddSection();
        s.PageSetup = dok.DefaultPageSetup.Clone();
        s.PageSetup.PageFormat = PageFormat.A4;
        (s.PageSetup.TopMargin, s.PageSetup.BottomMargin, s.PageSetup.LeftMargin, s.PageSetup.RightMargin) =
            (Unit.FromCentimeter(1.8), Unit.FromCentimeter(1.8), Unit.FromCentimeter(2.5), Unit.FromCentimeter(2));

        var kopf = s.AddParagraph();
        kopf.AddFormattedText(schriftstueck.Absender[0], new Font { Size = 13, Bold = true });
        foreach (var z in schriftstueck.Absender.Skip(1))
        {
            kopf.AddLineBreak();
            kopf.AddFormattedText(z, new Font { Size = 9 });
        }

        kopf.Format.SpaceAfter = Unit.FromCentimeter(1.2);
        Zeilen(s.AddParagraph(), string.Join('\n', schriftstueck.Empfaenger));
        var datum = s.AddParagraph(schriftstueck.OrtDatum);
        datum.Format.Alignment = ParagraphAlignment.Right;
        datum.Format.SpaceBefore = datum.Format.SpaceAfter = Unit.FromCentimeter(0.6);
        Titel(s, schriftstueck.Titel);
        foreach (var a in schriftstueck.Absaetze)
        {
            var p = s.AddParagraph();
            Zeilen(p, a.Text);
            p.Format.Font.Bold = a.Fett;
            p.Format.Font.Size = a.Klein ? 8 : 10.5;
            p.Format.SpaceAfter = Unit.FromPoint(7);
        }

        if (schriftstueck.Anlage is { } anlage)
        {
            s.AddPageBreak();
            Titel(s, anlage.Titel);
            var t = s.AddTable();
            t.Borders.Bottom.Width = 0.25;
            for (var i = 0; i < anlage.Kopf.Count; i++)
            {
                t.AddColumn(Unit.FromCentimeter(16.5 / anlage.Kopf.Count)).Format.Alignment = i == anlage.Kopf.Count - 1 ? ParagraphAlignment.Right : ParagraphAlignment.Left;
            }

            var oben = t.AddRow();
            (oben.HeadingFormat, oben.Format.Font.Bold) = (true, true);
            foreach (var zeile in anlage.Zeilen.Prepend(anlage.Kopf))
            {
                var r = ReferenceEquals(zeile, anlage.Kopf) ? oben : t.AddRow();
                for (var i = 0; i < zeile.Count; i++)
                {
                    r.Cells[i].AddParagraph(zeile[i]);
                }
            }
        }
    }

    private static void Titel(Section s, string text)
    {
        var p = s.AddParagraph(text);
        (p.Format.Font.Size, p.Format.Font.Bold, p.Format.SpaceAfter) = (13, true, Unit.FromCentimeter(0.4));
    }

    private static void Zeilen(Paragraph p, string text)
    {
        foreach (var (zeile, i) in text.ReplaceLineEndings("\n").Split('\n').Select((z, i) => (z, i)))
        {
            if (i > 0)
            {
                p.AddLineBreak();
            }

            p.AddText(zeile);
        }
    }

    private sealed class Schriften : IFontResolver
    {
        public FontResolverInfo ResolveTypeface(string familyName, bool isBold, bool isItalic) => new(isBold ? "LiberationSans-Bold" : "LiberationSans-Regular", false, isItalic);

        public byte[] GetFont(string faceName)
        {
            using var strom = Assembly.GetExecutingAssembly().GetManifestResourceStream($"VereinPerfekt.Schriften.{faceName}.ttf")
                              ?? throw new InvalidOperationException($"Eingebettete Schrift {faceName} fehlt.");
            using var puffer = new MemoryStream();
            strom.CopyTo(puffer);
            return puffer.ToArray();
        }
    }
}
