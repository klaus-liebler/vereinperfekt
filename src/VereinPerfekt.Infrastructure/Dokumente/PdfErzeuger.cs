using System.Reflection;
using MigraDoc.DocumentObjectModel;
using MigraDoc.Rendering;
using PdfSharp.Drawing;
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
        var dok = Dokument(briefe[0].Titel);
        foreach (var b in briefe)
        {
            Brief(dok, b);
        }

        return Speichern(dok);
    }

    public byte[] Urkunde(Urkunde urkunde)
    {
        ArgumentNullException.ThrowIfNull(urkunde);
        var dok = Dokument($"{urkunde.Titel} {urkunde.Name}");
        var s = dok.AddSection();
        s.PageSetup = dok.DefaultPageSetup.Clone();
        (s.PageSetup.PageWidth, s.PageSetup.PageHeight) = (Unit.FromCentimeter(29.7), Unit.FromCentimeter(21));
        (s.PageSetup.TopMargin, s.PageSetup.BottomMargin) = (Unit.FromCentimeter(2), Unit.FromCentimeter(4.3));
        s.PageSetup.FooterDistance = Unit.FromCentimeter(1);
        void Mitte(string text, double groesse, bool fett, double davor)
        {
            var p = s.AddParagraph();
            Zeilen(p, text);
            (p.Format.Alignment, p.Format.Font.Size, p.Format.Font.Bold, p.Format.SpaceBefore) = (ParagraphAlignment.Center, groesse, fett, Unit.FromCentimeter(davor));
        }

        if (urkunde.Logo is { } logo)
        {
            // Oben links neben der Überschrift, damit die Seite auch mit Sponsoren reicht
            var zeichen = s.AddImage("base64:" + Convert.ToBase64String(logo));
            (zeichen.LockAspectRatio, zeichen.Height, zeichen.WrapFormat.Style) = (true, Unit.FromCentimeter(2.6), MigraDoc.DocumentObjectModel.Shapes.WrapStyle.Through);
            (zeichen.RelativeVertical, zeichen.RelativeHorizontal) = (MigraDoc.DocumentObjectModel.Shapes.RelativeVertical.Page, MigraDoc.DocumentObjectModel.Shapes.RelativeHorizontal.Page);
            (zeichen.Top, zeichen.Left) = (Unit.FromCentimeter(1.6), Unit.FromCentimeter(2));
        }

        Mitte(urkunde.Verein, 14, false, 0);
        Mitte(urkunde.Titel, 44, true, 0.5);
        Mitte(urkunde.Name, 30, true, 0.9);
        if (urkunde.Zusatz is { } zusatz)
        {
            Mitte(zusatz, 14, false, 0.1);
        }

        Mitte(urkunde.Text, 14, false, 0.6);
        Mitte(urkunde.Ergebnis, 32, true, 0.6);
        if (urkunde.Platz is { } platz)
        {
            Mitte(platz, 16, false, 0.3);
        }

        Mitte(urkunde.OrtDatum, 11, false, 0.8);
        if (urkunde.Unterschrift is { } unterschrift)
        {
            Mitte($"____________________________\n{unterschrift}", 11, false, 0.9);
        }

        // Im Fuß, damit lange Namen oder viele Sponsoren nie eine zweite Seite erzeugen
        var fuss = s.Footers.Primary.AddTable();
        fuss.AddColumn(Unit.FromCentimeter(16.5));
        fuss.AddColumn(Unit.FromCentimeter(8.2));
        var unten = fuss.AddRow();
        unten.VerticalAlignment = MigraDoc.DocumentObjectModel.Tables.VerticalAlignment.Bottom;
        Sponsorenreihe(unten.Cells[0].AddParagraph, urkunde.Sponsoren, "Mit freundlicher Unterstützung", 0);
        QrCode(unten.Cells[1].AddParagraph, urkunde.Pruefadresse, 2, 0);
        var pruefen = unten.Cells[1].AddParagraph($"Echtheit prüfen: {urkunde.Pruefadresse.Replace("/urkunde/", "/urkunde/\u200b", StringComparison.Ordinal)}");
        (pruefen.Format.Alignment, pruefen.Format.Font.Size) = (ParagraphAlignment.Center, 7);
        return Speichern(dok);
    }

    public byte[] Karten(IReadOnlyList<Eintrittskarte> karten)
    {
        ArgumentNullException.ThrowIfNull(karten);
        var dok = Dokument(karten[0].Titel);
        foreach (var k in karten)
        {
            var s = dok.AddSection();
            s.PageSetup = dok.DefaultPageSetup.Clone();
            (s.PageSetup.PageWidth, s.PageSetup.PageHeight) = (Unit.FromCentimeter(10.5), Unit.FromCentimeter(14.8));
            s.PageSetup.TopMargin = s.PageSetup.BottomMargin = s.PageSetup.LeftMargin = s.PageSetup.RightMargin = Unit.FromCentimeter(0.8);
            void Zeile(string text, double groesse, bool fett, double davor)
            {
                var p = s.AddParagraph(text);
                (p.Format.Font.Size, p.Format.Font.Bold, p.Format.SpaceBefore) = (groesse, fett, Unit.FromCentimeter(davor));
            }

            Zeile(k.Verein, 9, false, 0);
            Zeile(k.Titel, 16, true, 0.1);
            Zeile(k.Wann, 9.5, false, 0.2);
            Zeile(k.Ort, 9.5, false, 0.05);
            Zeile(k.Platz, 13, true, 0.35);
            Zeile(k.Art, 9.5, false, 0.05);
            QrCode(s.AddParagraph, k.Code, 5, 0.4);
            var code = s.AddParagraph(k.Code);
            (code.Format.Alignment, code.Format.Font.Size, code.Format.Font.Bold) = (ParagraphAlignment.Center, 12, true);
            Zeile(k.Hinweis, 7.5, false, 0.2);
        }

        return Speichern(dok);
    }

    public byte[] Programmheft(Programmheft heft)
    {
        ArgumentNullException.ThrowIfNull(heft);
        var dok = Dokument(heft.Titel);
        var s = dok.AddSection();
        s.PageSetup = dok.DefaultPageSetup.Clone();
        (s.PageSetup.PageWidth, s.PageSetup.PageHeight) = (Unit.FromCentimeter(14.8), Unit.FromCentimeter(21));
        s.PageSetup.TopMargin = s.PageSetup.BottomMargin = s.PageSetup.LeftMargin = s.PageSetup.RightMargin = Unit.FromCentimeter(1.6);
        Paragraph Zeile(string text, double groesse, bool fett, double davor, bool mitte = false)
        {
            var p = s.AddParagraph();
            Zeilen(p, text);
            (p.Format.Font.Size, p.Format.Font.Bold, p.Format.SpaceBefore, p.Format.Alignment) = (groesse, fett, Unit.FromCentimeter(davor), mitte ? ParagraphAlignment.Center : ParagraphAlignment.Left);
            return p;
        }

        Zeile(heft.Verein, 11, false, 0, true);
        if (heft.Reihe is { } reihe)
        {
            Zeile(reihe, 12, false, 0.6, true);
        }

        Zeile(heft.Titel, 22, true, 0.3, true);
        Zeile($"{heft.Wann}\n{heft.Ort}", 11, false, 0.3, true);
        Zeile("Programm", 14, true, 0.9).Format.KeepWithNext = true;
        foreach (var z in heft.Folge)
        {
            var zusatz = string.Join(" · ", new[] { z.Wer, z.Ensemble }.Where(x => !string.IsNullOrEmpty(x)));
            Zeile(z.Titel, 11, z.Wer is not null, 0.25).Format.KeepWithNext = zusatz.Length > 0;
            if (zusatz.Length > 0)
            {
                Zeile(zusatz, 9.5, false, 0.03);
            }
        }

        if (heft.Dauer is { } dauer)
        {
            Zeile(dauer, 9.5, false, 0.4);
        }

        if (heft.Gruppen.Count > 0)
        {
            Zeile("Mitwirkende", 14, true, 0.9).Format.KeepWithNext = true;
        }

        foreach (var g in heft.Gruppen)
        {
            Zeile(g.Titel, 11, true, 0.3).Format.KeepWithNext = true;
            foreach (var (aufgabe, namen) in g.Mitwirkende)
            {
                Zeile($"{aufgabe}: {namen}", 10, false, 0.08);
            }
        }

        if (heft.Barrierefreiheit is { } wege)
        {
            Zeile("Barrierefreiheit", 11, true, 0.8).Format.KeepWithNext = true;
            Zeile(wege, 9.5, false, 0.08);
        }

        Sponsorenreihe(s.AddParagraph, heft.Sponsoren, "Wir danken unseren Sponsoren", 1);
        return Speichern(dok);
    }

    public byte[] ZumFalten(byte[] seiten)
    {
        ArgumentNullException.ThrowIfNull(seiten);
        using var form = XPdfForm.FromStream(new MemoryStream(seiten, false));
        using var dok = new PdfSharp.Pdf.PdfDocument();
        foreach (var (links, rechts) in Faltfolge(form.PageCount))
        {
            var blatt = dok.AddPage();
            (blatt.Width, blatt.Height) = (XUnit.FromCentimeter(29.7), XUnit.FromCentimeter(21));
            using var g = XGraphics.FromPdfPage(blatt);
            foreach (var (nummer, x) in new[] { (links, 0.0), (rechts, blatt.Width.Point / 2) })
            {
                if (nummer <= form.PageCount)
                {
                    form.PageNumber = nummer;
                    g.DrawImage(form, x, 0, blatt.Width.Point / 2, blatt.Height.Point);
                }
            }
        }

        using var ziel = new MemoryStream();
        dok.Save(ziel, false);
        return ziel.ToArray();
    }

    /// <summary>Seitenpaare je Blattseite: Vorderseite, Rückseite, nächstes Blatt; auf ein Vielfaches von vier aufgefüllt.</summary>
    internal static IEnumerable<(int Links, int Rechts)> Faltfolge(int seiten)
    {
        var n = (seiten + 3) / 4 * 4;
        for (var i = 0; i < n / 2; i++)
        {
            yield return i % 2 == 0 ? (n - i, i + 1) : (i + 1, n - i);
        }
    }

    public byte[] MitUnterschriften(byte[] pdf, string titel, IReadOnlyList<Unterschriftszeile> unterschriften)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        ArgumentNullException.ThrowIfNull(unterschriften);
        var dok = Dokument(titel);
        var s = dok.AddSection();
        s.PageSetup = dok.DefaultPageSetup.Clone();
        s.PageSetup.PageFormat = PageFormat.A4;
        Titel(s, titel);
        foreach (var u in unterschriften)
        {
            var bild = s.AddParagraph();
            (bild.Format.SpaceBefore, bild.Format.KeepWithNext) = (Unit.FromCentimeter(0.6), true);
            bild.AddImage("base64:" + Convert.ToBase64String(u.Bild)).Width = Unit.FromCentimeter(7);
            var name = s.AddParagraph();
            Zeilen(name, $"{u.Name}, {u.Aufgabe}\nauf dem Bildschirm unterschrieben {u.Wann}");
            (name.Format.Borders.Top.Width, name.Format.RightIndent) = (0.5, Unit.FromCentimeter(6));
        }

        var fuss = s.AddParagraph($"Die Unterschriften gehören zu den vorangehenden Seiten. Prüfsumme (SHA-256) dieser Datei ohne das Unterschriftenblatt: {Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(pdf))}");
        (fuss.Format.Font.Size, fuss.Format.SpaceBefore) = (8, Unit.FromCentimeter(1));

        return Zusammenfuegen(titel, [pdf, Speichern(dok)]);
    }

    public byte[] Zusammenfuegen(string titel, IReadOnlyList<byte[]> dateien)
    {
        ArgumentNullException.ThrowIfNull(dateien);
        using var ziel = new PdfSharp.Pdf.PdfDocument();
        ziel.Info.Title = titel;
        foreach (var teil in dateien)
        {
            using var quelle = PdfSharp.Pdf.IO.PdfReader.Open(new MemoryStream(teil), PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import);
            for (var i = 0; i < quelle.PageCount; i++)
            {
                ziel.AddPage(quelle.Pages[i]);
            }
        }

        using var aus = new MemoryStream();
        ziel.Save(aus, false);
        return aus.ToArray();
    }

    /// <summary>Logos nebeneinander, bei Bedarf in mehreren Reihen; ohne Sponsoren nichts.</summary>
    private static void Sponsorenreihe(Func<Paragraph> absatz, IReadOnlyList<Sponsorbild>? sponsoren, string titel, double davor)
    {
        if (sponsoren is not { Count: > 0 })
        {
            return;
        }

        var kopf = absatz();
        kopf.AddText(titel);
        (kopf.Format.Alignment, kopf.Format.Font.Size, kopf.Format.SpaceBefore, kopf.Format.KeepWithNext) = (ParagraphAlignment.Center, 9, Unit.FromCentimeter(davor), true);
        var reihe = absatz();
        (reihe.Format.Alignment, reihe.Format.Font.Size, reihe.Format.SpaceBefore) = (ParagraphAlignment.Center, 11, Unit.FromCentimeter(0.15));
        foreach (var x in sponsoren)
        {
            if (x.Logo is { } bild)
            {
                var b = reihe.AddImage("base64:" + Convert.ToBase64String(bild));
                (b.LockAspectRatio, b.Height) = (true, Unit.FromCentimeter(sponsoren.Count > 8 ? 0.7 : 1.2));
            }
            else
            {
                reihe.AddFormattedText(x.Name, TextFormat.Bold);
            }

            reihe.AddText("     ");
        }
    }

    private static void QrCode(Func<Paragraph> absatz, string inhalt, double breite, double davor)
    {
        using var daten = QRCoder.QRCodeGenerator.GenerateQrCode(inhalt, QRCoder.QRCodeGenerator.ECCLevel.M);
        var qr = absatz();
        (qr.Format.Alignment, qr.Format.SpaceBefore) = (ParagraphAlignment.Center, Unit.FromCentimeter(davor));
        qr.AddImage("base64:" + Convert.ToBase64String(new QRCoder.BitmapByteQRCode(daten).GetGraphic(8))).Width = Unit.FromCentimeter(breite);
    }

    private static Document Dokument(string titel)
    {
        var dok = new Document();
        dok.Info.Title = titel;
        var normal = dok.Styles[StyleNames.Normal]!;
        (normal.Font.Name, normal.Font.Size) = ("Liberation Sans", 10.5);
        return dok;
    }

    private static byte[] Speichern(Document dok)
    {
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
            if (a.Bild is { } bild)
            {
                var b = s.AddParagraph();
                b.AddImage("base64:" + Convert.ToBase64String(bild)).Width = Unit.FromCentimeter(5);
                b.Format.KeepWithNext = true;
            }

            var p = s.AddParagraph();
            Zeilen(p, a.Text);
            p.Format.Font.Bold = a.Fett;
            p.Format.Font.Size = a.Klein ? 8 : 10.5;
            p.Format.SpaceAfter = Unit.FromPoint(7);
        }

        foreach (var (anlage, nr) in (schriftstueck.Anlagen ?? []).Select((a, i) => (a, i)))
        {
            if (nr == 0)
            {
                s.AddPageBreak();
            }
            else
            {
                s.AddParagraph().Format.SpaceBefore = Unit.FromCentimeter(0.4);
            }

            Titel(s, anlage.Titel);
            var t = s.AddTable();
            t.Borders.Bottom.Width = 0.25;
            t.Format.Font.Size = anlage.Kopf.Count > 4 ? 8 : 10.5;   // breite Tabellen (Datenauskunft) passen sonst nicht
            // Breite nach dem längsten Inhalt (höchstens 40 Zeichen), damit lange Wörter wie Mail-Adressen nicht in die Nachbarspalte laufen
            var laenge = Enumerable.Range(0, anlage.Kopf.Count).Select(i => (double)Math.Clamp(anlage.Zeilen.Prepend(anlage.Kopf).Max(z => i < z.Count ? z[i].Length : 0), 6, 40)).ToList();
            for (var i = 0; i < anlage.Kopf.Count; i++)
            {
                t.AddColumn(Unit.FromCentimeter(16.5 * laenge[i] / laenge.Sum())).Format.Alignment = anlage.BetragRechts && i == anlage.Kopf.Count - 1 ? ParagraphAlignment.Right : ParagraphAlignment.Left;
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
        (p.Format.Font.Size, p.Format.Font.Bold, p.Format.SpaceAfter, p.Format.KeepWithNext) = (13, true, Unit.FromCentimeter(0.4), true);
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
