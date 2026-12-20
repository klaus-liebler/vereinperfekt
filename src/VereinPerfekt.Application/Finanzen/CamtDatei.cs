using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Application.Finanzen;

public sealed record CamtAuszug(string Iban, string Kennung, DateOnly Bis, long AnfangssaldoCent, long EndsaldoCent, IReadOnlyList<Kontoumsatz> Umsaetze);

/// <summary>
/// Liest Kontoauszüge camt.053 (001.02 bis 001.08, Namensraum egal), einzeln oder als ZIP der Bank. Angenommen wird nur, was rechnerisch aufgeht:
/// Anfangssaldo plus gebuchte Umsätze = Endsaldo.
/// </summary>
public static class CamtDatei
{
    public const int HoechstensBytes = 10 * 1024 * 1024;

    private const int HoechstensDateien = 400;

    public static IReadOnlyList<CamtAuszug> Lesen(byte[] inhalt)
    {
        ArgumentNullException.ThrowIfNull(inhalt);
        var auszuege = new List<CamtAuszug>();
        if (inhalt.AsSpan().StartsWith("PK"u8))
        {
            foreach (var xml in Auspacken(inhalt))
            {
                auszuege.AddRange(Auszuege(xml));
            }
        }
        else
        {
            auszuege.AddRange(Auszuege(inhalt));
        }

        return auszuege.OrderBy(a => a.Bis).ToList();
    }

    private static List<byte[]> Auspacken(byte[] zip)
    {
        try
        {
            using var archiv = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
            var dateien = archiv.Entries.Where(e => e.Name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).ToList();
            if (dateien.Count is 0 or > HoechstensDateien)
            {
                throw Falsch(dateien.Count == 0 ? "Im ZIP liegt keine XML-Datei." : "Im ZIP liegen zu viele Dateien.");
            }

            // Die Größe wird beim Auspacken gezählt; der Angabe im Archiv ist nicht zu trauen.
            var ergebnis = new List<byte[]>();
            var frei = (long)HoechstensBytes * 5;
            var puffer = new byte[81920];
            foreach (var d in dateien)
            {
                using var quelle = d.Open();
                using var ziel = new MemoryStream();
                int n;
                while ((n = quelle.Read(puffer)) > 0)
                {
                    frei -= n;
                    if (frei < 0)
                    {
                        throw Falsch("Das ZIP ist entpackt zu groß. Bitte einen kürzeren Zeitraum wählen.");
                    }

                    ziel.Write(puffer, 0, n);
                }

                ergebnis.Add(ziel.ToArray());
            }

            return ergebnis;
        }
        catch (InvalidDataException)
        {
            throw Falsch("Das ZIP ist beschädigt.");
        }
    }

    private static List<CamtAuszug> Auszuege(byte[] xml)
    {
        XDocument doc;
        try
        {
            using var leser = XmlReader.Create(new MemoryStream(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            doc = XDocument.Load(leser);
        }
        catch (XmlException)
        {
            throw Falsch("Die Datei ist kein lesbares XML.");
        }

        var auszuege = doc.Descendants().Where(e => e.Name.LocalName == "Stmt").ToList();
        if (auszuege.Count == 0)
        {
            throw Falsch("Die Datei enthält keinen Kontoauszug. Bitte im Onlinebanking das Format CAMT.053 wählen.");
        }

        try
        {
            return auszuege.Select(Auszug).ToList();
        }
        catch (Exception e) when (e is FormatException or OverflowException)
        {
            throw Falsch("Ein Betrag oder ein Datum in der Datei ist nicht lesbar.");
        }
    }

    private static CamtAuszug Auszug(XElement s)
    {
        var iban = Iban.Normalisieren(Wert(s, "Acct", "Id", "IBAN"));
        var salden = Alle(s, "Bal").ToLookup(b => Wert(b, "Tp", "CdOrPrtry", "Cd"));
        var anfang = salden["OPBD"].Concat(salden["PRCD"]).FirstOrDefault();
        var ende = salden["CLBD"].LastOrDefault();
        if (iban.Length == 0 || anfang is null || ende is null)
        {
            throw Falsch("Im Kontoauszug fehlen IBAN oder Salden.");
        }

        var umsaetze = Alle(s, "Ntry").Where(n => (Wert(n, "Sts", "Cd") ?? Wert(n, "Sts")) == "BOOK").SelectMany(Umsaetze).Where(u => u.BetragCent != 0).ToList();
        var (von, bis) = (Cent(anfang), Cent(ende));
        if (von + umsaetze.Sum(u => u.BetragCent) != bis)
        {
            throw Falsch($"Der Kontoauszug geht nicht auf: Anfangssaldo {Geld.Text(von)} und Umsätze ergeben nicht den Endsaldo {Geld.Text(bis)}.");
        }

        return new(iban, Kurz(Wert(s, "Id"), 70) ?? "ohne", Tag(Kind(ende, "Dt")) ?? throw Falsch("Dem Endsaldo fehlt der Tag."), von, bis, umsaetze);
    }

    private static List<Kontoumsatz> Umsaetze(XElement n)
    {
        var tag = Tag(Kind(n, "BookgDt")) ?? Tag(Kind(n, "ValDt")) ?? throw Falsch("Einem Umsatz fehlt der Buchungstag.");
        var betrag = Cent(n);
        var details = n.Elements().Where(e => e.Name.LocalName == "NtryDtls").SelectMany(d => Alle(d, "TxDtls")).ToList();
        if (details.Count > 1)
        {
            // Sammelbuchung mit Einzelangaben: nur aufteilen, wenn die Teile genau den gebuchten Betrag ergeben.
            var teile = details.Select(d => (Detail: d, Cent: Einzelbetrag(d, betrag < 0))).ToList();
            if (teile.All(t => t.Cent is not null) && teile.Sum(t => t.Cent!.Value) == betrag)
            {
                return teile.Select(t => Umsatz(n, t.Detail, tag, t.Cent!.Value)).ToList();
            }

            return [Umsatz(n, null, tag, betrag)];
        }

        return [Umsatz(n, details.FirstOrDefault(), tag, betrag)];
    }

    private static Kontoumsatz Umsatz(XElement n, XElement? d, DateOnly tag, long betrag)
    {
        var rueckgabe = Wert(d, "RtrInf", "Rsn", "Cd");
        // Bei einer zurückgegebenen Lastschrift nennt die Bank die Parteien der ursprünglichen: Das Mitglied bleibt Schuldner.
        var partei = betrag > 0 || rueckgabe is not null ? "Dbtr" : "Cdtr";
        var parteien = Kind(d, "RltdPties");
        var e2e = Wert(d, "Refs", "EndToEndId");
        var zweck = Zweck(d);
        return new()
        {
            Buchungstag = tag, BetragCent = betrag, Rueckgabecode = Kurz(rueckgabe, 10),
            Gegenname = Kurz(Wert(parteien, partei, "Pty", "Nm") ?? Wert(parteien, partei, "Nm"), 140),
            GegenIban = Kurz(Iban.Normalisieren(Wert(parteien, partei + "Acct", "Id", "IBAN")), 34),
            Verwendungszweck = Kurz(zweck.Length > 0 ? zweck : Wert(n, "AddtlNtryInf"), 500) ?? string.Empty,
            EndToEndReferenz = e2e is "NOTPROVIDED" ? null : Kurz(e2e, 35),
            Bankreferenz = Kurz(Wert(d, "Refs", "AcctSvcrRef") ?? Wert(n, "AcctSvcrRef"), 35),
        };
    }

    /// <summary>Manche Banken teilen den Text in Stücke zu 35 Zeichen mitten im Wort; dann ohne Leerzeichen zusammensetzen.</summary>
    private static string Zweck(XElement? d)
    {
        var teile = Alle(Kind(d, "RmtInf"), "Ustrd").Select(e => e.Value).ToList();
        if (teile.Count == 0)
        {
            return Wert(d, "RmtInf", "Strd", "CdtrRefInf", "Ref") ?? string.Empty;
        }

        return string.Join(teile.Count > 1 && teile.SkipLast(1).All(t => t.Length == 35) ? "" : " ", teile).Trim();
    }

    private static long? Einzelbetrag(XElement d, bool soll)
    {
        var a = Kind(d, "Amt") ?? Kind(Kind(Kind(d, "AmtDtls"), "TxAmt"), "Amt");
        return a is null ? null : Betrag(a) * ((Wert(d, "CdtDbtInd") is { } i ? i == "DBIT" : soll) ? -1 : 1);
    }

    private static long Cent(XElement e) => Betrag(Kind(e, "Amt") ?? throw Falsch("Ein Betrag fehlt.")) * (Wert(e, "CdtDbtInd") == "DBIT" ? -1 : 1);

    private static long Betrag(XElement a)
    {
        if (a.Attribute("Ccy")?.Value is { } w && w != "EUR")
        {
            throw Falsch("Nur Konten in Euro lassen sich einlesen.");
        }

        return (long)(decimal.Parse(a.Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture) * 100);
    }

    private static DateOnly? Tag(XElement? e) => (Wert(e, "Dt") ?? Wert(e, "DtTm")) is { } d
        ? DateOnly.ParseExact(d.Length > 10 ? d[..10] : d, "yyyy-MM-dd", CultureInfo.InvariantCulture) : null;

    private static IEnumerable<XElement> Alle(XElement? e, string name) => e?.Elements().Where(x => x.Name.LocalName == name) ?? [];

    private static XElement? Kind(XElement? e, string name) => Alle(e, name).FirstOrDefault();

    private static string? Wert(XElement? e, params string[] pfad)
    {
        foreach (var p in pfad)
        {
            e = Kind(e, p);
        }

        // Nur Blätter: „Sts“ enthält je nach Version den Wert selbst oder ein Element „Cd“.
        return e is null || e.HasElements ? null : e.Value.Trim();
    }

    private static string? Kurz(string? s, int laenge) => string.IsNullOrWhiteSpace(s) ? null : s.Length > laenge ? s[..laenge] : s;

    private static FachlicherFehler Falsch(string text) => new("AUSZUG_UNLESBAR", text);
}
