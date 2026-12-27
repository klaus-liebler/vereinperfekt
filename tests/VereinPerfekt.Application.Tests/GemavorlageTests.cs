using ClosedXML.Excel;
using VereinPerfekt.Application.Repertoire;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Repertoire;

namespace VereinPerfekt.Application.Tests;

/// <summary>Musikfolge in der Vorlage der GEMA (FA-2709), geprüft an einer nachgebauten Vorlage; die amtliche Datei gehört nicht ins Repository.</summary>
public class GemavorlageTests
{
    private const int Plaetze = 5;

    /// <summary>Aufbau wie Version 1.1, nur mit weniger Zeilen.</summary>
    internal static byte[] Vorlage(string blatt = Gemavorlage.Blatt, string version = "Version: 1.1", Action<IXLWorksheet>? aendern = null)
    {
        using var mappe = new XLWorkbook();
        var b = mappe.AddWorksheet(blatt);
        void Kopf(string zelle, string text) => b.Cell(zelle).Value = text;
        foreach (var (spalte, text) in new[]
        {
            ("A", "WERKNUMMER / WERKFASSUNGSNUMMER"), ("B", "TITEL* 2)"), ("C", "SATZANGABE / SONSTIGE(R) Titel 3)"), ("D", "ANZAHL MUSIKER /\nSAENGER* 4)"), ("E", "SPIELDAUER* 4) (MM:SS)"),
            ("F", "INTERPRET / KOMPONIST*"), ("H", "TEXTDICHTER"), ("J", "VERLAG"), ("K", "LIVE/TONTRÄGER* 6)"), ("L", "VERÖFFENTLICHTES WERK* 6)"), ("M", "GROßES RECHT"), ("N", "POTPOURRI (P) / \nFRAGMENT (F) 5)"),
            ("O", "ISWC"), ("P", "BEARBEITER"), ("R", "2. KOMPONIST"), ("T", "2. TEXTDICHTER"), ("V", "3. TEXTDICHTER"), ("X", "SONSTIGE PERSON"),
        })
        {
            Kopf($"{spalte}19", text);
        }

        foreach (var (nachname, vorname) in new[] { ("F", "G"), ("H", "I"), ("P", "Q"), ("R", "S"), ("T", "U"), ("V", "W"), ("X", "Y") })
        {
            Kopf($"{nachname}20", nachname == "F" ? "Nachname*" : "Nachname");
            Kopf($"{vorname}20", "Vorname");
        }

        Kopf("C1", version);
        Kopf("AQ14", "Live");
        Kopf("AQ15", "Tonträger");
        b.Range($"A21:Y{20 + Plaetze + 3}").Style.Protection.SetLocked(false);
        b.Range($"E21:E{20 + Plaetze + 3}").Style.NumberFormat.Format = "@";
        b.Rows(21 + Plaetze, 40).Hide();
        b.Range("K21:K40").CreateDataValidation().List("$AQ$14:$AQ$15");
        aendern?.Invoke(b);
        b.Protect("geheim");
        using var strom = new MemoryStream();
        mappe.SaveAs(strom);
        return strom.ToArray();
    }

    private static Musikurheber Wer(string name) => new(name, "Kim", $"Kim {name}");

    private static Musiktitel Stueck(string titel, Meldeangaben? angaben = null, int? dauer = 215, Musikurheber[]? komposition = null, Musikurheber[]? bearbeitung = null, Musikurheber[]? text = null) =>
        new(Guid.CreateVersion7(), Guid.CreateVersion7(), titel, null, komposition ?? [Wer("Muster")], bearbeitung ?? [], text ?? [], "Musikverlag Auental", null, dauer, "T-123", "0012345", null, false, angaben ?? new(24), []);

    [Fact]
    public void Fuellt_die_Spalten_und_laesst_Schutz_Listen_und_Format_stehen()
    {
        var v = Gemavorlage.Oeffnen(Vorlage());
        (Gemavorlage.Version(v), Gemavorlage.Plaetze(v)).ShouldBe(("1.1", Plaetze));
        var datei = Gemavorlage.Fuellen(v,
        [
            Stueck("=Summe(1;2)") with { Untertitel = "+Marsch" },
            Stueck("Suite", new(31, "1. und 3. Satz", Ausschnitt.Beides, null, true, true), null, [Wer("A"), Wer("B"), Wer("C")], [Wer("D")], [Wer("E"), Wer("F"), Wer("G")]),
        ], aufrunden: false);

        using var mappe = new XLWorkbook(new MemoryStream(datei));
        var b = mappe.Worksheet(Gemavorlage.Blatt);
        string[] Zeile(int z) => [.. Enumerable.Range(1, 25).Select(s => b.Cell(z, s).GetString())];
        Zeile(21).ShouldBe(["0012345", "=Summe(1;2)", "+Marsch", "24", "03:35", "Muster", "Kim", "", "", "Musikverlag Auental", "Live", "", "", "", "T-123", "", "", "", "", "", "", "", "", "", ""]);
        Zeile(22).ShouldBe(["0012345", "Suite", "1. und 3. Satz", "31", "", "A", "Kim", "E", "Kim", "Musikverlag Auental", "Tonträger", "Ja", "", "F/P", "T-123", "D", "Kim", "B", "Kim", "F", "Kim", "G", "Kim", "C", "Kim"]);
        Zeile(23).ShouldAllBe(x => x.Length == 0);
        (b.Cell("B21").HasFormula, b.Cell("A21").Value.IsText, b.Cell("D21").Value.IsNumber, b.Cell("E21").Value.IsText, b.Cell("E21").Style.NumberFormat.Format).ShouldBe((false, true, true, true, "@"));
        (b.Protection.IsProtected, b.Protection.IsPasswordProtected, b.Cell("B19").Style.Protection.Locked).ShouldBe((true, true, true));
        b.DataValidations.Single().Value.ShouldBe("$AQ$14:$AQ$15");
        (b.Cell("B19").GetString(), b.Cell("AQ15").GetString()).ShouldBe(("TITEL* 2)", "Tonträger"));
    }

    [Fact]
    public void Wer_keine_Spalte_mehr_hat_wird_genannt()
    {
        var t = Stueck("Chorwerk", komposition: [Wer("A"), Wer("B"), Wer("C")], bearbeitung: [Wer("D"), Wer("E")], text: [Wer("F")]);
        Gemavorlage.Ueberzaehlig(t).Select(u => u.Nachname).ShouldBe(["E"]);
        Gemavorlage.Ueberzaehlig(Stueck("Lied")).ShouldBeEmpty();
    }

    [Fact]
    public void Theater_rundet_auf_ganze_Minuten_auf()
    {
        new[] { 215, 180, 1 }.Select(s => Gemavorlage.Spieldauer(s, true)).ShouldBe(["04:00", "03:00", "01:00"]);
        Gemavorlage.Spieldauer(4500, false).ShouldBe("75:00");
    }

    [Fact]
    public void Zu_viele_Titel_werden_verstaendlich_abgelehnt()
    {
        var v = Gemavorlage.Oeffnen(Vorlage());
        Gemavorlage.Fuellen(v, [.. Enumerable.Range(1, Plaetze).Select(i => Stueck($"Stück {i}"))], false).ShouldNotBeEmpty();
        Should.Throw<FachlicherFehler>(() => Gemavorlage.Fuellen(v, [.. Enumerable.Range(0, Plaetze + 1).Select(i => Stueck($"Stück {i}"))], false)).Message.ShouldContain("passen 5 Musikstücke, gespielt wurden 6");
    }

    [Fact]
    public void Falsche_Dateien_werden_mit_Grund_abgelehnt()
    {
        string Grund(byte[] datei) => Should.Throw<FachlicherFehler>(() => Gemavorlage.Oeffnen(datei)).Message;
        Grund("Titel;Dauer"u8.ToArray()).ShouldContain("keine Excel-Arbeitsmappe");
        Grund(Vorlage(blatt: "Tabelle1")).ShouldContain("fehlt das Blatt „Setlist Template“");
        Grund(Vorlage(aendern: b => b.Cell("F19").Value = "TEXTDICHTER")).ShouldContain("F19 („Komponist“)");
        Grund(Vorlage(aendern: b => b.Cell("G20").Value = "")).ShouldContain("G20 („Vorname“)");
        Grund(Vorlage(aendern: b => b.Range("A21:Y28").Style.Protection.SetLocked(true))).ShouldContain("nichts eintragen");
        Gemavorlage.Version(Gemavorlage.Oeffnen(Vorlage(version: ""))).ShouldBe("unbekannt");
    }
}
