using System.Globalization;
using System.Text;
using System.Xml.Linq;
using VereinPerfekt.Domain.Finanzen;

namespace VereinPerfekt.Application.Finanzen;

/// <summary>Eine Zeile der SEPA-Datei.</summary>
public sealed record SepaPosten(string EndToEndId, long BetragCent, string MandatReferenz, DateOnly MandatDatum, bool ErsteNutzung, string Kontoinhaber, string Iban,
    string? Bic, string Verwendungszweck);

/// <summary>Eine Überweisung des Vereins.</summary>
public sealed record SepaUeberweisung(string EndToEndId, long BetragCent, string Empfaenger, string Iban, string? Bic, string Verwendungszweck);

/// <summary>
/// SEPA-Basislastschrift pain.008.001.08 und Überweisung pain.001.001.09 (DK-Spezifikation, Anlage 3), übernommen aus VhsPerfekt. Andere Zeichen als im SEPA-Zeichensatz werden
/// umschrieben (ä → ae).
/// </summary>
public static class SepaDatei
{
    public static byte[] Lastschrift(string nachrichtId, DateTimeOffset erstellt, DateOnly ausfuehrung, Vereinskonto konto, IReadOnlyCollection<SepaPosten> posten)
    {
        ArgumentNullException.ThrowIfNull(konto);
        ArgumentNullException.ThrowIfNull(posten);
        var gruppen = posten.GroupBy(p => p.ErsteNutzung).OrderByDescending(g => g.Key)
            .Select((g, i) => E("PmtInf",
                E("PmtInfId", $"{Text(nachrichtId, 32)}-{i + 1}"), E("PmtMtd", "DD"), E("BtchBookg", "true"), E("NbOfTxs", g.Count()), E("CtrlSum", Betrag(g)),
                E("PmtTpInf", E("SvcLvl", E("Cd", "SEPA")), E("LclInstrm", E("Cd", "CORE")), E("SeqTp", g.Key ? "FRST" : "RCUR")),
                E("ReqdColltnDt", Tag(ausfuehrung)),
                E("Cdtr", E("Nm", Text(konto.Kontoinhaber, 70))), E("CdtrAcct", E("Id", E("IBAN", konto.Iban))), Bank("CdtrAgt", konto.Bic), E("ChrgBr", "SLEV"),
                E("CdtrSchmeId", E("Id", E("PrvtId", E("Othr", E("Id", konto.GlaeubigerId!), E("SchmeNm", E("Prtry", "SEPA")))))),
                g.Select(p => E("DrctDbtTxInf",
                    E("PmtId", E("EndToEndId", Text(p.EndToEndId, 35))),
                    E("InstdAmt", new XAttribute("Ccy", "EUR"), Betrag(p.BetragCent)),
                    E("DrctDbtTx", E("MndtRltdInf", E("MndtId", Text(p.MandatReferenz, 35)), E("DtOfSgntr", Tag(p.MandatDatum)))),
                    Bank("DbtrAgt", p.Bic), E("Dbtr", E("Nm", Text(p.Kontoinhaber, 70))), E("DbtrAcct", E("Id", E("IBAN", p.Iban))),
                    E("RmtInf", E("Ustrd", Text(p.Verwendungszweck, 140)))))));
        var dokument = E("Document", E("CstmrDrctDbtInitn",
            E("GrpHdr", E("MsgId", Text(nachrichtId, 35)), E("CreDtTm", Zeitpunkt(erstellt)),
                E("NbOfTxs", posten.Count), E("CtrlSum", Betrag(posten)), E("InitgPty", E("Nm", Text(konto.Kontoinhaber, 70)))),
            gruppen));
        return Bytes(dokument, "pain.008.001.08");
    }

    public static byte[] Ueberweisung(string nachrichtId, DateTimeOffset erstellt, DateOnly ausfuehrung, Vereinskonto konto, IReadOnlyCollection<SepaUeberweisung> posten)
    {
        ArgumentNullException.ThrowIfNull(konto);
        ArgumentNullException.ThrowIfNull(posten);
        var summe = Betrag(posten.Sum(p => p.BetragCent));
        return Bytes(E("Document", E("CstmrCdtTrfInitn",
            E("GrpHdr", E("MsgId", Text(nachrichtId, 35)), E("CreDtTm", Zeitpunkt(erstellt)), E("NbOfTxs", posten.Count), E("CtrlSum", summe), E("InitgPty", E("Nm", Text(konto.Kontoinhaber, 70)))),
            E("PmtInf",
                E("PmtInfId", $"{Text(nachrichtId, 32)}-1"), E("PmtMtd", "TRF"), E("BtchBookg", "true"), E("NbOfTxs", posten.Count), E("CtrlSum", summe),
                E("PmtTpInf", E("SvcLvl", E("Cd", "SEPA"))), E("ReqdExctnDt", E("Dt", Tag(ausfuehrung))),
                E("Dbtr", E("Nm", Text(konto.Kontoinhaber, 70))), E("DbtrAcct", E("Id", E("IBAN", konto.Iban))), Bank("DbtrAgt", konto.Bic), E("ChrgBr", "SLEV"),
                posten.Select(p => E("CdtTrfTxInf",
                    E("PmtId", E("EndToEndId", Text(p.EndToEndId, 35))), E("Amt", E("InstdAmt", new XAttribute("Ccy", "EUR"), Betrag(p.BetragCent))),
                    p.Bic is null ? null : Bank("CdtrAgt", p.Bic), E("Cdtr", E("Nm", Text(p.Empfaenger, 70))), E("CdtrAcct", E("Id", E("IBAN", p.Iban))),
                    E("RmtInf", E("Ustrd", Text(p.Verwendungszweck, 140)))))))), "pain.001.001.09");
    }

    private static byte[] Bytes(XElement dokument, string schema)
    {
        XNamespace ns = "urn:iso:std:iso:20022:tech:xsd:" + schema;
        foreach (var e in dokument.DescendantsAndSelf())
        {
            e.Name = ns + e.Name.LocalName;
        }

        return Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" + dokument);
    }

    private static string Zeitpunkt(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static XElement E(string name, params object?[] inhalt) => new(name, inhalt);

    private static XElement Bank(string name, string? bic) =>
        E(name, E("FinInstnId", bic is { Length: > 0 } ? E("BICFI", bic) : E("Othr", E("Id", "NOTPROVIDED"))));

    private static string Betrag(IEnumerable<SepaPosten> posten) => Betrag(posten.Sum(p => p.BetragCent));

    private static string Betrag(long cent) => (cent / 100m).ToString("0.00", CultureInfo.InvariantCulture);

    private static string Tag(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>SEPA-Zeichensatz: a–z A–Z 0–9 / - ? : ( ) . , ' + und Leerzeichen.</summary>
    public static string Text(string? text, int hoechstens)
    {
        var sb = new StringBuilder();
        foreach (var c in text ?? string.Empty)
        {
            sb.Append(c switch
            {
                'ä' => "ae", 'ö' => "oe", 'ü' => "ue", 'Ä' => "Ae", 'Ö' => "Oe", 'Ü' => "Ue", 'ß' => "ss", '–' or '—' => "-", '&' => "+",
                _ when char.IsAsciiLetterOrDigit(c) || "/-?:().,'+ ".Contains(c) => c.ToString(),
                _ when char.IsLetter(c) => OhneAkzent(c),
                _ => " ",
            });
        }

        var s = string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return s.Length > hoechstens ? s[..hoechstens].TrimEnd() : s;
    }

    private static string OhneAkzent(char c)
    {
        var basis = c.ToString().Normalize(NormalizationForm.FormD)[0];
        return char.IsAsciiLetter(basis) ? basis.ToString() : c switch { 'ı' => "i", 'ł' => "l", 'Ł' => "L", 'ø' => "o", 'Ø' => "O", 'đ' => "d", 'Đ' => "D", 'æ' => "ae", _ => " " };
    }
}
