using System.Globalization;
using System.Net.Mail;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using CorePerfect.Tabellen;

namespace VereinPerfekt.Application.Mitglieder;

public sealed record Importelternteil(string Vorname, string Nachname, string? Mail, string? Telefon);

public sealed record Importbank(string? Kontoinhaber, string Iban, string? Bic, string? Referenz, DateOnly? UnterschriebenAm, DateOnly? LetzterEinzug);

/// <summary>Eine Zeile der Liste, gedeutet. <see cref="PersonId"/> bekommt die Person, falls sie angelegt wird.</summary>
public sealed record Importangaben(Guid PersonId, int? Nummer, string Vorname, string Nachname, string? Rufname, string? Geburtsname, DateOnly Geburtsdatum, Geschlecht Geschlecht,
    DateOnly Eintritt, DateOnly? Austritt, Mitgliedsstatus Status, IReadOnlyList<string> Einheiten, string? Mail, string? Mobil, string? Festnetz, Postanschrift? Anschrift,
    IReadOnlyList<Importelternteil> Eltern, Importbank? Bank);

/// <summary>Deutet die Zellen einer Zeile. Was fehlt oder falsch ist und die Aufnahme verhindert, ist ein Fehler; alles andere ein Hinweis.</summary>
internal static class Importdeutung
{
    /// <summary>Übliche Überschriften, je Feld die eindeutigste zuerst. ⚑ mit echten Dateien von Webling, SPG-Verein und ComMusic ergänzen.</summary>
    public static readonly IReadOnlyDictionary<Importfeld, string[]> Bezeichnungen = new Dictionary<Importfeld, string[]>
    {
        [Importfeld.Mitgliedsnummer] = ["Mitgliedsnummer", "Mitgliedsnr", "Mitglied-Nr", "MitgliedNr", "Mitglieds-ID", "MGL-Nr", "Nr", "Nummer"],
        [Importfeld.Vorname] = ["Vorname", "Vornamen", "First Name"],
        [Importfeld.Nachname] = ["Nachname", "Familienname", "Zuname", "Last Name"],
        [Importfeld.GanzerName] = ["Name", "Vor- und Nachname", "Name, Vorname", "Nachname, Vorname", "Mitglied"],
        [Importfeld.Rufname] = ["Rufname", "Spitzname"],
        [Importfeld.Geburtsname] = ["Geburtsname", "geborene"],
        [Importfeld.Geburtsdatum] = ["Geburtsdatum", "Geburtstag", "geboren am", "geboren", "Geb.-Datum", "Geb.", "GebDat"],
        [Importfeld.Geschlecht] = ["Geschlecht", "Anrede", "m/w/d", "m/w"],
        [Importfeld.Eintritt] = ["Eintritt", "Eintrittsdatum", "Mitglied seit", "Eintritt am", "Beitritt", "Beitrittsdatum"],
        [Importfeld.Austritt] = ["Austritt", "Austrittsdatum", "Austritt am", "Mitglied bis"],
        [Importfeld.Status] = ["Status", "Mitgliedsstatus", "Mitgliedschaft", "Mitgliedsart"],
        [Importfeld.Einheit] = ["Abteilung", "Abteilungen", "Sparte", "Sparten", "Gruppe", "Gruppen", "Mannschaft", "Register", "Ensemble", "Abteilung 1", "Abteilung 2", "Abteilung 3", "Abteilung 4"],
        [Importfeld.Mail] = ["E-Mail", "E-Mail-Adresse", "Mail", "Mailadresse", "E-Mail privat", "E-Mail 1"],
        [Importfeld.Mobil] = ["Mobil", "Mobiltelefon", "Handy", "Handynummer", "Mobilnummer", "Telefon mobil"],
        [Importfeld.Festnetz] = ["Festnetz", "Telefon", "Telefonnummer", "Tel.", "Telefon privat", "Telefon 1"],
        [Importfeld.Strasse] = ["Straße", "Str.", "Straße und Hausnummer", "Straße, Hausnummer", "Straße/Nr.", "Adresse", "Anschrift"],
        [Importfeld.Hausnummer] = ["Hausnummer", "Hausnr", "Haus-Nr."],
        [Importfeld.Postleitzahl] = ["PLZ", "Postleitzahl"],
        [Importfeld.Ort] = ["Ort", "Wohnort", "Stadt"],
        [Importfeld.Elternteil1] = ["Elternteil 1", "Elternteil", "Erziehungsberechtigte", "Erziehungsberechtigter", "Erziehungsberechtigte/r", "Mutter", "Gesetzlicher Vertreter"],
        [Importfeld.Elternteil1Mail] = ["Elternteil 1 E-Mail", "E-Mail Elternteil 1", "E-Mail Eltern", "Eltern E-Mail", "E-Mail Mutter"],
        [Importfeld.Elternteil1Telefon] = ["Elternteil 1 Telefon", "Telefon Elternteil 1", "Telefon Eltern", "Eltern Telefon", "Telefon Mutter", "Handy Mutter"],
        [Importfeld.Elternteil2] = ["Elternteil 2", "Vater"],
        [Importfeld.Elternteil2Mail] = ["Elternteil 2 E-Mail", "E-Mail Elternteil 2", "E-Mail Vater"],
        [Importfeld.Elternteil2Telefon] = ["Elternteil 2 Telefon", "Telefon Elternteil 2", "Telefon Vater", "Handy Vater"],
        [Importfeld.Kontoinhaber] = ["Kontoinhaber", "Kontoinhaber/in", "Kontoinhaberin"],
        [Importfeld.Iban] = ["IBAN"],
        [Importfeld.Bic] = ["BIC", "SWIFT"],
        [Importfeld.Mandatsreferenz] = ["Mandatsreferenz", "Mandatsreferenznummer", "Mandatsnummer", "Mandatsref", "SEPA-Mandatsreferenz"],
        [Importfeld.Mandatsdatum] = ["Mandatsdatum", "Mandat vom", "Mandat unterschrieben am", "Datum Mandat", "SEPA-Mandat vom", "Unterschriftsdatum"],
        [Importfeld.LetzterEinzug] = ["letzter Einzug", "letzte Lastschrift", "zuletzt eingezogen"],
    };

    private static readonly string[] Namensteile = ["von", "van", "zu", "zum", "zur", "de", "den", "der", "del", "della", "di", "da", "dos", "el", "al", "ter", "ten"];

    public static (Importangaben? Angaben, string Anzeige, List<string> Fehler, List<string> Hinweise) Zeile(
        Tabellenzeile zeile, IReadOnlyList<Importfeld> felder, IReadOnlyList<string> spalten, DateOnly? ersatzEintritt, DateOnly heute)
    {
        var (fehler, hinweise) = (new List<string>(), new List<string>());
        string Wert(Importfeld feld) => felder.Select((f, i) => f == feld ? zeile.Werte[i] : string.Empty).FirstOrDefault(w => w.Length > 0) ?? string.Empty;
        string? Oder(Importfeld feld) => Wert(feld) is { Length: > 0 } w ? w : null;

        var (vorname, nachname) = (Wert(Importfeld.Vorname), Wert(Importfeld.Nachname));
        if (Oder(Importfeld.GanzerName) is { } ganz)
        {
            // Steht der Vorname in einer eigenen Spalte, ist „Name“ der Nachname
            (vorname, nachname) = vorname.Length > 0 && nachname.Length == 0 && !ganz.Contains(',', StringComparison.Ordinal) ? (vorname, ganz)
                : vorname.Length == 0 || nachname.Length == 0 ? Trennen(ganz) : (vorname, nachname);
        }

        if (vorname.Length == 0 || nachname.Length == 0)
        {
            fehler.Add("Vor- oder Nachname fehlt.");
        }

        DateOnly? Datum(Importfeld feld, string name, ICollection<string> ziel)
        {
            var text = Wert(feld);
            var d = Zuordnung.Datum(text, heute);
            if (text.Length > 0 && d is null)
            {
                ziel.Add($"{name} „{text}“ ist kein Datum.");
            }

            return d;
        }

        var geboren = Datum(Importfeld.Geburtsdatum, "Geburtsdatum", fehler);
        if (geboren is null && Wert(Importfeld.Geburtsdatum).Length == 0)
        {
            fehler.Add("Geburtsdatum fehlt.");
        }

        var eintritt = Datum(Importfeld.Eintritt, "Eintritt", fehler);
        if (eintritt is null && Wert(Importfeld.Eintritt).Length == 0)
        {
            eintritt = ersatzEintritt;
            (ersatzEintritt is null ? fehler : hinweise).Add(ersatzEintritt is { } e ? $"Eintritt fehlt, es gilt der {e:dd.MM.yyyy}." : "Eintritt fehlt.");
        }

        var austritt = Datum(Importfeld.Austritt, "Austritt", fehler);
        if (geboren > heute || geboren?.Year < 1900)
        {
            fehler.Add($"Geburtsdatum {geboren:dd.MM.yyyy} kann nicht stimmen.");
        }
        else if (geboren > eintritt)
        {
            fehler.Add("Das Geburtsdatum liegt nach dem Eintritt.");
        }

        if (austritt <= eintritt)
        {
            fehler.Add("Der Austritt liegt nicht nach dem Eintritt.");
        }

        var anzeige = $"{nachname}, {vorname}".Trim(' ', ',');
        if (fehler.Count > 0 || geboren is not { } geburtsdatum || eintritt is not { } ab)
        {
            return (null, anzeige, fehler, hinweise);
        }

        int? nummer = null;
        if (Oder(Importfeld.Mitgliedsnummer) is { } nr)
        {
            nummer = int.TryParse(nr, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;
            if (nummer is null)
            {
                hinweise.Add($"Die Mitgliedsnummer „{nr}“ ist keine Zahl, es gibt eine neue.");
            }
        }

        string? Mail(Importfeld feld)
        {
            var text = Oder(feld);
            if (text is null || (MailAddress.TryCreate(text, out var m) && m.Address == text))
            {
                return text;
            }

            hinweise.Add($"„{text}“ ist keine Mailadresse und wird weggelassen.");
            return null;
        }

        var status = Status(Wert(Importfeld.Status), hinweise);
        var geschlecht = Geschlechtsangabe(Wert(Importfeld.Geschlecht), hinweise);
        var einheiten = felder.Select((f, i) => (Feld: f, Wert: zeile.Werte[i], Spalte: spalten[i]))
            .Where(x => (x.Feld == Importfeld.Einheit && x.Wert.Length > 0) || (x.Feld == Importfeld.EinheitAngekreuzt && Zuordnung.Ja(x.Wert)))
            .Select(x => x.Feld == Importfeld.Einheit ? x.Wert : x.Spalte).ToList();
        Importelternteil? Eltern(Importfeld name, Importfeld mail, Importfeld telefon)
        {
            if (Oder(name) is not { } text)
            {
                return null;
            }

            var (v, nach) = Trennen(text);
            if (v.Length == 0)
            {
                v = nach;   // nur ein Vorname in der Spalte: Der Nachname ist meist der des Kindes
                nach = nachname;
                hinweise.Add($"Elternteil „{text}“ ohne Nachnamen, es gilt „{nach}“.");
            }

            return new(v, nach, Mail(mail), Oder(telefon));
        }

        return (new Importangaben(Domain.Gemeinsam.Ids.Neu(), nummer, vorname, nachname, Oder(Importfeld.Rufname), Oder(Importfeld.Geburtsname), geburtsdatum, geschlecht, ab, austritt, status, einheiten,
            Mail(Importfeld.Mail), Oder(Importfeld.Mobil), Oder(Importfeld.Festnetz),
            Adresse($"{Wert(Importfeld.Strasse)} {Wert(Importfeld.Hausnummer)}".Trim(), Wert(Importfeld.Postleitzahl), Wert(Importfeld.Ort), hinweise),
            new[] { Eltern(Importfeld.Elternteil1, Importfeld.Elternteil1Mail, Importfeld.Elternteil1Telefon), Eltern(Importfeld.Elternteil2, Importfeld.Elternteil2Mail, Importfeld.Elternteil2Telefon) }
                .OfType<Importelternteil>().ToList(),
            Oder(Importfeld.Iban) is { } iban
                ? new(Oder(Importfeld.Kontoinhaber), Iban.Normalisieren(iban), Oder(Importfeld.Bic), Oder(Importfeld.Mandatsreferenz), Datum(Importfeld.Mandatsdatum, "Mandatsdatum", hinweise),
                    Datum(Importfeld.LetzterEinzug, "Letzter Einzug", hinweise))
                : null), anzeige, fehler, hinweise);
    }

    /// <summary>„Ott, Anna“ oder „Anna von der Heide“.</summary>
    public static (string Vorname, string Nachname) Trennen(string name)
    {
        var teile = name.Split(',', 2, StringSplitOptions.TrimEntries);
        if (teile.Length == 2)
        {
            return (teile[1], teile[0]);
        }

        var woerter = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var ab = Array.FindIndex(woerter, w => Namensteile.Contains(w));
        ab = ab > 0 ? ab : woerter.Length - 1;
        return (string.Join(' ', woerter.Take(ab)), string.Join(' ', woerter.Skip(ab)));
    }

    private static Postanschrift? Adresse(string strasse, string plz, string ort, List<string> hinweise)
    {
        if (strasse.Length == 0 && plz.Length == 0 && ort.Length == 0)
        {
            return null;
        }

        if (strasse.Length == 0 || plz.Length == 0 || ort.Length == 0)
        {
            hinweise.Add("Die Anschrift ist unvollständig und wird weggelassen.");
            return null;
        }

        if (plz.Length == 4 && plz.All(char.IsAsciiDigit))
        {
            hinweise.Add($"Die Postleitzahl {plz} hat nur vier Stellen. Fehlt die Null am Anfang?");
        }

        return new(strasse, plz, ort);
    }

    private static Mitgliedsstatus Status(string text, List<string> hinweise)
    {
        var s = Zuordnung.Schluessel(text);
        Mitgliedsstatus? status = s switch
        {
            "" => Mitgliedsstatus.Aktiv,
            _ when s.StartsWith("aktiv", StringComparison.Ordinal) => Mitgliedsstatus.Aktiv,
            _ when s.StartsWith("passiv", StringComparison.Ordinal) || s == "inaktiv" => Mitgliedsstatus.Passiv,
            _ when s.StartsWith("foerder", StringComparison.Ordinal) => Mitgliedsstatus.Foerdernd,
            _ when s.StartsWith("ehren", StringComparison.Ordinal) => Mitgliedsstatus.Ehrenmitglied,
            _ when s.StartsWith("ruh", StringComparison.Ordinal) => Mitgliedsstatus.Ruhend,
            _ => null,
        };
        if (status is null)
        {
            hinweise.Add($"Der Status „{text}“ ist unbekannt, es gilt „aktiv“.");
        }

        return status ?? Mitgliedsstatus.Aktiv;
    }

    private static Geschlecht Geschlechtsangabe(string text, List<string> hinweise)
    {
        switch (Zuordnung.Schluessel(text))
        {
            case "w" or "f" or "weiblich" or "frau" or "female": return Geschlecht.Weiblich;
            case "m" or "maennlich" or "herr" or "herrn" or "male": return Geschlecht.Maennlich;
            case "d" or "divers": return Geschlecht.Divers;
            case "" or "x" or "ka" or "keineangabe" or "ohneangabe" or "unbekannt": return Geschlecht.OhneAngabe;
            default:
                hinweise.Add($"Geschlecht oder Anrede „{text}“ ist unbekannt und bleibt offen.");
                return Geschlecht.OhneAngabe;
        }
    }
}
