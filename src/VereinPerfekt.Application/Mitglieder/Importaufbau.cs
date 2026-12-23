using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using CorePerfect.Tabellen;

namespace VereinPerfekt.Application.Mitglieder;

/// <summary>Was der Import vom Verein wissen muss, einmal geladen.</summary>
internal sealed class Bestand
{
    public sealed record Bekannt(Guid Id, string Vorname, string Nachname, string Anzeige, DateOnly? Geboren);

    public required Einheitsangaben Verein { get; init; }

    public required Dictionary<Guid, Einheitsangaben> Einheiten { get; init; }

    /// <summary>Seit wann es eine Einheit gibt, über alle Umbenennungen hinweg.</summary>
    public required Dictionary<Guid, DateOnly> EinheitSeit { get; init; }

    public required Dictionary<Guid, Bekannt> Personen { get; init; }

    public required Personenindex<Guid> Index { get; init; }

    public required ILookup<Guid, string> Mails { get; init; }

    public required List<(Guid HaushaltId, Guid PersonId, Postanschrift Anschrift)> Wohnungen { get; init; }

    public required HashSet<int> Nummern { get; init; }

    public required List<SepaMandat> Mandate { get; init; }

    public static async Task<Bestand> LadenAsync(Datenbank db, DateOnly heute, CancellationToken abbruch)
    {
        var einheiten = await db.Gueltig<Einheitsangaben>(heute).AsNoTracking().ToDictionaryAsync(e => e.EinheitId, abbruch);
        var geboren = await db.Gueltig<Personenkern>(heute).ToDictionaryAsync(k => k.PersonId, k => k.Geburtsdatum, abbruch);
        // Auch wer erst künftig oder nicht mehr Mitglied ist, zählt: Die Person gibt es schon.
        var personen = (await db.Q<Personenname>().AsNoTracking().Where(n => n.ErsetztDurchId == null).ToListAsync(abbruch))
            .GroupBy(n => n.PersonId).Select(g => g.MaxBy(n => n.GueltigVon)!)
            .ToDictionary(n => n.PersonId, n => new Bekannt(n.PersonId, n.Vorname, n.Nachname, n.Anzeigename, geboren.TryGetValue(n.PersonId, out var g) ? g : null));
        var index = new Personenindex<Guid>();
        foreach (var p in personen.Values)
        {
            index.Aufnehmen(new(p.Vorname, p.Nachname, p.Geboren), p.Id);
        }

        return new()
        {
            Verein = einheiten.Values.FirstOrDefault(e => e.Art == Einheitsart.Verein) ?? throw new FachlicherFehler("KEIN_VEREIN", "Es ist noch kein Verein angelegt."),
            Einheiten = einheiten,
            EinheitSeit = await db.Q<Einheitsangaben>().Where(e => e.ErsetztDurchId == null).GroupBy(e => e.EinheitId)
                .Select(g => new { g.Key, Ab = g.Min(e => e.GueltigVon) }).ToDictionaryAsync(g => g.Key, g => g.Ab, abbruch),
            Personen = personen,
            Index = index,
            Mails = (await db.Gueltig<Kontaktweg>(heute).Where(k => k.Art == Kontaktart.Mail).Select(k => new { k.PersonId, k.Wert }).ToListAsync(abbruch))
                .ToLookup(k => k.PersonId, k => k.Wert),
            Wohnungen = (await (from h in db.Gueltig<Haushaltsmitgliedschaft>(heute)
                                join a in db.Gueltig<Anschrift>(heute) on h.HaushaltId equals a.HaushaltId
                                orderby h.Hauptwohnung descending
                                select new { h.HaushaltId, h.PersonId, a.Strasse, a.Postleitzahl, a.Ort }).ToListAsync(abbruch))
                .Select(w => (w.HaushaltId, w.PersonId, new Postanschrift(w.Strasse, w.Postleitzahl, w.Ort))).ToList(),
            Nummern = (await db.Q<Mitgliedsnummer>().Select(n => n.Nummer).ToListAsync(abbruch)).ToHashSet(),
            Mandate = await db.Q<SepaMandat>().AsNoTracking().ToListAsync(abbruch),
        };
    }
}

/// <summary>Baut aus gedeuteten Zeilen die Datensätze eines Imports, ohne zu speichern. Hinweise landen an der Zeile.</summary>
internal sealed class Importaufbau
{
    private sealed record Erwachsen(Guid Id, string Name, string? Mail, string? Adresse, bool AusBestand);

    private readonly Bestand bestand;
    private readonly Vorgang vorgang;
    private readonly DateOnly heute;
    private readonly HashSet<int> nummern;
    private readonly List<Guid> ohneNummer = [];
    private readonly Dictionary<string, List<Erwachsen>> erwachsene = [];
    private readonly Dictionary<(string Adresse, string Nachname), Guid> haushalte = [];
    private readonly Dictionary<Guid, Guid> haushaltVon = [];
    private readonly Dictionary<Guid, List<Erwachsen>> eltern = [];
    private readonly Dictionary<Guid, SepaMandat> mandatVon;
    private readonly HashSet<string> referenzen;
    private int mandatsnummer;

    public Importaufbau(Bestand bestand, Vorgang vorgang, DateOnly heute)
    {
        (this.bestand, this.vorgang, this.heute) = (bestand, vorgang, heute);
        nummern = [.. bestand.Nummern];
        mandatVon = bestand.Mandate.Where(m => !m.Beendet).ToDictionary(m => m.PersonId);
        referenzen = bestand.Mandate.Select(m => m.Referenz).ToHashSet(StringComparer.OrdinalIgnoreCase);
        mandatsnummer = bestand.Mandate.Count;
        var adressen = new Dictionary<Guid, string>();
        foreach (var (haushalt, person, anschrift) in bestand.Wohnungen)
        {
            haushaltVon.TryAdd(person, haushalt);
            adressen.TryAdd(person, Adresse(anschrift));
            haushalte.TryAdd((Adresse(anschrift), Zuordnung.Schluessel(bestand.Personen.GetValueOrDefault(person)?.Nachname)), haushalt);
        }

        foreach (var p in bestand.Personen.Values.Where(p => p.Geboren is not { } g || Lebensalter.Volljaehrig(g, heute)))
        {
            ErwachsenMerken(p.Vorname, p.Nachname, new(p.Id, p.Anzeige, bestand.Mails[p.Id].FirstOrDefault(), adressen.GetValueOrDefault(p.Id), true));
        }
    }

    public List<object> Neu { get; } = [];

    public int Eltern { get; private set; }

    public int Haushalte { get; private set; }

    public int Mandate { get; private set; }

    public void Mitglied(Importangaben a, IReadOnlyCollection<Guid> einheiten, List<string> hinweise)
    {
        // Name und Geburtsdatum gelten seit dem Eintritt, damit Listen zu früheren Stichtagen stimmen; Anschrift und Kontakt kennen wir nur von heute.
        var seit = Seit(a);
        Neu.Add(new Person { Id = a.PersonId });
        Neu.Add(Zeitachse.Erfassen(new Personenname { PersonId = a.PersonId, Vorname = a.Vorname, Nachname = a.Nachname, Rufname = a.Rufname, Geburtsname = a.Geburtsname }, seit, null, vorgang));
        Neu.Add(Zeitachse.Erfassen(new Personenkern { PersonId = a.PersonId, Geburtsdatum = a.Geburtsdatum, Geschlecht = a.Geschlecht }, seit, null, vorgang));
        if (a.Nummer is { } nummer && nummern.Add(nummer))
        {
            Neu.Add(new Mitgliedsnummer { PersonId = a.PersonId, Nummer = nummer });
        }
        else
        {
            ohneNummer.Add(a.PersonId);
            if (a.Nummer is { } vergeben)
            {
                hinweise.Add($"Die Mitgliedsnummer {vergeben} ist schon vergeben, es gibt eine neue.");
            }
        }

        Neu.Add(Zeitachse.Erfassen(new Mitgliedschaft { PersonId = a.PersonId, EinheitId = bestand.Verein.EinheitId, Status = a.Status }, a.Eintritt, a.Austritt, vorgang));
        foreach (var e in einheiten)
        {
            var ab = a.Eintritt > bestand.EinheitSeit[e] ? a.Eintritt : bestand.EinheitSeit[e];
            var bis = new[] { a.Austritt, bestand.Einheiten[e].GueltigBis }.Min();
            if (bis is null || bis > ab)
            {
                Neu.Add(Zeitachse.Erfassen(new Mitgliedschaft { PersonId = a.PersonId, EinheitId = e, Status = a.Status }, ab, bis, vorgang));
            }
        }

        // Bei Kindern steht oft die Mailadresse der Eltern: Sie gehört zu den Eltern, sonst kommt jede Mail doppelt.
        var elternmail = Minderjaehrig(a) && a.Eltern.Any(x => string.Equals(x.Mail, a.Mail, StringComparison.OrdinalIgnoreCase));
        var (mobil, fest) = a.Mobil is null && Mobilnummer(a.Festnetz) ? (a.Festnetz, null) : (a.Mobil, a.Festnetz);
        Kontakt(a.PersonId, Kontaktart.Mail, elternmail ? null : a.Mail);
        Kontakt(a.PersonId, Kontaktart.TelefonMobil, mobil);
        Kontakt(a.PersonId, Kontaktart.TelefonFest, fest);
        if (!Minderjaehrig(a))
        {
            ErwachsenMerken(a.Vorname, a.Nachname, new(a.PersonId, $"{a.Vorname} {a.Nachname}", a.Mail, a.Anschrift is { } x ? Adresse(x) : null, false));
        }
    }

    /// <summary>Neue Mitgliedsnummern, wenn alle aus der Datei bekannt sind.</summary>
    public void NummernVergeben()
    {
        var naechste = nummern.Append(1000).Max();
        foreach (var person in ohneNummer)
        {
            Neu.Add(new Mitgliedsnummer { PersonId = person, Nummer = ++naechste });
        }
    }

    /// <summary>Haushalt und Eltern. Eltern gibt es nur bei Minderjährigen.</summary>
    public void Familie(Importangaben a, List<string> hinweise)
    {
        var adresse = a.Anschrift is { } x ? Adresse(x) : null;
        var sorgende = new List<Erwachsen>();
        if (Minderjaehrig(a))
        {
            foreach (var e in a.Eltern)
            {
                var elternteil = Finden(e, adresse) ?? ElternteilAnlegen(e, adresse);
                if (sorgende.Any(s => s.Id == elternteil.Id))
                {
                    continue;
                }

                if (elternteil.AusBestand)
                {
                    hinweise.Add($"Elternteil {elternteil.Name} gibt es schon und wird verknüpft.");
                }

                sorgende.Add(elternteil);
                var beziehung = new Sorgebeziehung { KindId = a.PersonId, PersonId = elternteil.Id };
                Neu.Add(beziehung);
                Neu.Add(Zeitachse.Erfassen(new Sorgebeziehungsversion { SorgebeziehungId = beziehung.Id, Art = Sorgeart.GemeinsamesSorgerecht }, heute, null, vorgang));
            }

            eltern[a.PersonId] = sorgende;
            if (sorgende.Count == 0)
            {
                hinweise.Add("Minderjährig, aber ohne Eltern in der Liste.");
            }
        }

        if (a.Anschrift is not { } anschrift || adresse is null)
        {
            return;
        }

        var schluessel = (adresse, Zuordnung.Schluessel(a.Nachname));
        var haushalt = haushalte.TryGetValue(schluessel, out var h) ? h
            : sorgende.Where(s => s.Adresse == adresse && haushaltVon.ContainsKey(s.Id)).Select(s => (Guid?)haushaltVon[s.Id]).FirstOrDefault() ?? HaushaltAnlegen(a.Nachname, anschrift);
        haushalte[schluessel] = haushalt;
        Einziehen(a.PersonId, haushalt, Minderjaehrig(a) ? Haushaltsrolle.Kind : Haushaltsrolle.Erwachsen);
        foreach (var s in sorgende.Where(s => !s.AusBestand && s.Adresse == adresse))
        {
            Einziehen(s.Id, haushalt, Haushaltsrolle.Erwachsen);
        }
    }

    /// <summary>Das Mandat gehört der Person, die zahlt: bei Minderjährigen einem Elternteil. Geschwister teilen sich eines.</summary>
    public void Mandat(Importangaben a, List<string> hinweise)
    {
        if (a.Bank is not { } b)
        {
            return;
        }

        if (!Iban.Gueltig(b.Iban))
        {
            hinweise.Add("Bankverbindung weggelassen: Die IBAN stimmt nicht (Länge oder Prüfziffer).");
            return;
        }

        var (zahler, name) = (a.PersonId, $"{a.Vorname} {a.Nachname}");
        if (Minderjaehrig(a))
        {
            var sorgende = eltern.GetValueOrDefault(a.PersonId) ?? [];
            if (sorgende.Count == 0)
            {
                hinweise.Add("Bankverbindung weggelassen: Für Minderjährige braucht ein Mandat einen Elternteil.");
                return;
            }

            var inhaber = Zuordnung.Schluessel(b.Kontoinhaber);
            var e = sorgende.FirstOrDefault(s => inhaber.Length > 0 && s.Name.Split(' ').All(w => inhaber.Contains(Zuordnung.Schluessel(w), StringComparison.Ordinal))) ?? sorgende[0];
            (zahler, name) = (e.Id, e.Name);
        }

        if (!mandatVon.TryGetValue(zahler, out var mandat))
        {
            mandat = MandatAnlegen(zahler, name, b, hinweise);
            if (mandat is null)
            {
                return;
            }

            mandatVon[zahler] = mandat;
        }
        else if (mandat.Iban != b.Iban)
        {
            hinweise.Add($"Bankverbindung weggelassen: Für {name} gibt es schon ein Mandat mit einem anderen Konto.");
            return;
        }

        if (zahler != a.PersonId)
        {
            Neu.Add(Zeitachse.Erfassen(new Beitragszahler { PersonId = a.PersonId, ZahlerPersonId = zahler }, Seit(a), null, vorgang));
        }
    }

    private SepaMandat? MandatAnlegen(Guid zahler, string name, Importbank b, List<string> hinweise)
    {
        if (b.UnterschriebenAm is not { } unterschrieben || unterschrieben > heute)
        {
            hinweise.Add("Bankverbindung weggelassen: Es fehlt, wann das Mandat unterschrieben wurde.");
            return null;
        }

        var referenz = SepaDatei.Text(b.Referenz, 35).ToUpperInvariant();
        if (referenz.Length > 0 && !referenzen.Add(referenz))
        {
            hinweise.Add($"Bankverbindung weggelassen: Die Mandatsreferenz {referenz} gibt es schon.");
            return null;
        }

        while (referenz.Length == 0)
        {
            var vorschlag = $"VP-{++mandatsnummer:00000}";
            referenz = referenzen.Add(vorschlag) ? vorschlag : "";
        }

        var bic = ZahlungsDienst.Leer(b.Bic);
        if (bic is not null && (bic.Length is not (8 or 11) || !bic.All(char.IsAsciiLetterOrDigit)))
        {
            hinweise.Add($"Der BIC „{bic}“ stimmt nicht und wird weggelassen.");
            bic = null;
        }

        var mandat = new SepaMandat
        {
            PersonId = zahler, Referenz = referenz, Kontoinhaber = b.Kontoinhaber ?? name, Iban = b.Iban, Bic = bic, UnterschriebenAm = unterschrieben,
            LetzterEinzugVorher = b.LetzterEinzug <= heute ? b.LetzterEinzug : null,
        };
        if (mandat.GenutztVorher.AddMonths(SepaMandat.VerfallMonate) < heute)
        {
            hinweise.Add(mandat.LetzterEinzugVorher is null
                ? "Das Mandat ist älter als 36 Monate. Ohne die Spalte „letzter Einzug“ gilt es als verfallen."
                : "Das Mandat ist verfallen (36 Monate nicht genutzt).");
        }

        mandat.AngelegtVon(vorgang);
        Neu.Add(mandat);
        Mandate++;
        return mandat;
    }

    private Erwachsen? Finden(Importelternteil e, string? adresse) =>
        erwachsene.GetValueOrDefault(Namensschluessel(e.Vorname, e.Nachname))?.FirstOrDefault(p =>
            (e.Mail is not null && string.Equals(e.Mail, p.Mail, StringComparison.OrdinalIgnoreCase)) || (adresse is not null && adresse == p.Adresse));

    private Erwachsen ElternteilAnlegen(Importelternteil e, string? adresse)
    {
        var person = new Person();
        Neu.Add(person);
        Neu.Add(Zeitachse.Erfassen(new Personenname { PersonId = person.Id, Vorname = e.Vorname, Nachname = e.Nachname }, heute, null, vorgang));
        Kontakt(person.Id, Kontaktart.Mail, e.Mail);
        Kontakt(person.Id, Mobilnummer(e.Telefon) ? Kontaktart.TelefonMobil : Kontaktart.TelefonFest, e.Telefon);
        Eltern++;
        var neu = new Erwachsen(person.Id, $"{e.Vorname} {e.Nachname}", e.Mail, adresse, false);
        ErwachsenMerken(e.Vorname, e.Nachname, neu);
        return neu;
    }

    private Guid HaushaltAnlegen(string nachname, Postanschrift a)
    {
        var haushalt = new Haushalt { Bezeichnung = $"Haushalt {nachname}" };
        Neu.Add(haushalt);
        Neu.Add(Zeitachse.Erfassen(new Anschrift { HaushaltId = haushalt.Id, Strasse = a.Strasse, Postleitzahl = a.Postleitzahl, Ort = a.Ort }, heute, null, vorgang));
        Haushalte++;
        return haushalt.Id;
    }

    private void Einziehen(Guid person, Guid haushalt, Haushaltsrolle rolle)
    {
        if (haushaltVon.TryAdd(person, haushalt))
        {
            Neu.Add(Zeitachse.Erfassen(new Haushaltsmitgliedschaft { HaushaltId = haushalt, PersonId = person, Rolle = rolle }, heute, null, vorgang));
        }
    }

    private void Kontakt(Guid person, Kontaktart art, string? wert)
    {
        if (wert is not null)
        {
            Neu.Add(Zeitachse.Erfassen(new Kontaktweg { PersonId = person, Art = art, Wert = wert }, heute, null, vorgang));
        }
    }

    private void ErwachsenMerken(string vorname, string nachname, Erwachsen e)
    {
        var s = Namensschluessel(vorname, nachname);
        if (!erwachsene.TryGetValue(s, out var liste))
        {
            erwachsene[s] = liste = [];
        }

        liste.Add(e);
    }

    private DateOnly Seit(Importangaben a) => a.Eintritt < heute ? a.Eintritt : heute;

    private bool Minderjaehrig(Importangaben a) => !Lebensalter.Volljaehrig(a.Geburtsdatum, heute);

    /// <summary>Nur der erste Vorname zählt: „Anna Maria“ steht beim Kind oft als „Anna“.</summary>
    private static string Namensschluessel(string vorname, string nachname) => $"{Zuordnung.Schluessel(vorname.Split(' ', '-')[0])}|{Zuordnung.Schluessel(nachname)}";

    private static string Adresse(Postanschrift a) =>
        $"{Zuordnung.Schluessel(a.Strasse).Replace("strasse", "str", StringComparison.Ordinal)}|{Zuordnung.Schluessel(a.Postleitzahl)}|{Zuordnung.Schluessel(a.Ort)}";

    private static bool Mobilnummer(string? nummer)
    {
        var z = new string((nummer ?? "").Where(char.IsAsciiDigit).ToArray()).TrimStart('0');
        z = z.StartsWith("49", StringComparison.Ordinal) ? z[2..].TrimStart('0') : z;
        return z.Length >= 9 && z[0] == '1' && z[1] is '5' or '6' or '7';
    }
}
