using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Domain.Antraege;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Antraege;

/// <summary>Wählbare Abteilung bzw. Mannschaft im Antrag; <see cref="Schluessel"/> für die Vorauswahl per Attribut (<c>abteilung="fussball"</c>).</summary>
public sealed record AbteilungWahl(Guid Id, string Name, string Schluessel, string? Bereich);

/// <summary>Was das öffentliche Formular braucht (auch für die Web-Komponente als JSON).</summary>
public sealed record Antragsformular(string Verein, IReadOnlyList<AbteilungWahl> Abteilungen, string Fassung, int Volljaehrig, Terminbegriff Termin);

public sealed record AntragEntwurf(
    string Vorname,
    string Nachname,
    DateOnly Geburtsdatum,
    Geschlecht Geschlecht,
    string Mail,
    string? Telefon,
    string Strasse,
    string Postleitzahl,
    string Ort,
    IReadOnlyList<string> Abteilungen,
    bool Datenschutz,
    bool Satzung,
    bool Fotos = false,
    bool Veroeffentlichung = false,
    string? ErziehungsberechtigtName = null,
    string? ErziehungsberechtigtMail = null,
    bool ErziehungsberechtigteZustimmung = false,
    string? Unterstuetzung = null,
    bool Probetraining = false);

public enum Antragsstand
{
    Offen,
    Angenommen,
    Abgelehnt,
}

public sealed record AntragZeile(Guid Id, DateTimeOffset EingegangenAm, string Name, DateOnly Geburtsdatum, int Alter, string Mail, string? Telefon,
    string Anschrift, IReadOnlyList<string> Abteilungen, IReadOnlyList<(Einwilligungsart Art, bool Erteilt)> Einwilligungen, string? Erziehungsberechtigt,
    string? Unterstuetzung, bool Probetraining, string Quelle, string? Herkunft, Antragsstand Stand, string? Grund, Guid? PersonId,
    IReadOnlyList<(Guid PersonId, string Name)> MoeglicheDubletten, IReadOnlyList<string> UnterdrueckteBestaetigungen, Terminbegriff Termin, IReadOnlyList<Haushaltsvorschlag> Haushalte);

/// <summary>Vorhandener Haushalt, zu dem ein Antrag wohl gehört: der des genannten Elternteils oder einer mit derselben Anschrift.</summary>
public sealed record Haushaltsvorschlag(Guid HaushaltId, string Text, bool UeberEltern);

/// <summary>
/// Online-Mitgliedsantrag (UC-201, UC-202, FA-204, FA-211): öffentliches Einreichen ohne Konto – von der eigenen Seite, aus der Web-Komponente,
/// dem iframe oder einem Plugin – und Bearbeitung durch die Geschäftsführung. Annehmen legt über <see cref="MitgliederDienst"/> das Mitglied an.
/// </summary>
public sealed class AntragDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, MitgliederDienst mitglieder, Postausgang postausgang)
{
    public const int Volljaehrig = 18;

    public const string AnlassEingang = "Eingangsbestätigung Mitgliedsantrag";

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    // ---------- öffentlich ----------

    public async Task<Antragsformular> FormularAsync(CancellationToken abbruch = default)
    {
        var einheiten = await db.Gueltig<Einheitsangaben>(Heute).AsNoTracking().ToListAsync(abbruch);
        var namen = einheiten.ToDictionary(e => e.EinheitId, e => e.Name);
        var verein = einheiten.FirstOrDefault(e => e.Art == Einheitsart.Verein)?.Name ?? "Verein";
        string? Ueber(Einheitsangaben e) => e.UebergeordneteEinheitId is { } u && (e.Art == Einheitsart.Gruppe || einheiten.Any(x => x.EinheitId == u && x.Art != Einheitsart.Verein)) ? namen.GetValueOrDefault(u) : null;
        var wahl = einheiten.Where(e => e.Art is Einheitsart.Abteilung or Einheitsart.Gruppe or Einheitsart.Ensemble)
            .OrderBy(e => Ueber(e) ?? e.Name, StringComparer.CurrentCulture)
            .ThenBy(e => e.Art).ThenBy(e => e.Name, StringComparer.CurrentCulture)
            .Select(e => new AbteilungWahl(e.EinheitId, e.Name, Schluessel(e.Name),
                Ueber(e)))
            .ToList();
        return new Antragsformular(verein, wahl, Antragsregeln.Fassung, Volljaehrig, await VereinsprofilDienst.TerminAsync(db, Heute, abbruch));
    }

    /// <summary>„Fußball E-Jugend“ → „fussball-e-jugend“ (für Attribute und Links).</summary>
    public static string Schluessel(string name) => Suchtext.Normalisieren(name).Replace(' ', '-');

    /// <summary>Antrag einreichen (ohne Anmeldung). Prüft alles im Dienst; die Oberfläche bzw. API zeigt nur das Ergebnis.</summary>
    public async Task<Ergebnis<Guid>> EinreichenAsync(AntragEntwurf e, string quelle, string? herkunft, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        var jetzt = zeit.GetUtcNow();
        Pflicht(e.Vorname, "VORNAME", "Bitte den Vornamen angeben.");
        Pflicht(e.Nachname, "NACHNAME", "Bitte den Nachnamen angeben.");
        Pflicht(e.Strasse, "ANSCHRIFT", "Bitte Straße und Hausnummer angeben.");
        Pflicht(e.Ort, "ANSCHRIFT", "Bitte den Ort angeben.");
        if (string.IsNullOrWhiteSpace(e.Postleitzahl) || e.Postleitzahl.Trim().Length is < 4 or > 10)
        {
            throw new FachlicherFehler("PLZ", "Bitte eine gültige Postleitzahl angeben.");
        }

        if (e.Geburtsdatum > Heute || e.Geburtsdatum < Heute.AddYears(-120))
        {
            throw new FachlicherFehler("GEBURTSDATUM", "Bitte das Geburtsdatum prüfen.");
        }

        if (!GueltigeMail(e.Mail))
        {
            throw new FachlicherFehler("MAIL", "Bitte eine gültige E-Mail-Adresse angeben; dorthin schicken wir die Bestätigung.");
        }

        if (!e.Datenschutz || !e.Satzung)
        {
            throw new FachlicherFehler("EINWILLIGUNG", "Bitte den Datenschutzhinweis lesen und die Satzung anerkennen – ohne geht es leider nicht.");
        }

        var minderjaehrig = Lebensalter.Alter(e.Geburtsdatum, Heute) < Volljaehrig;
        if (minderjaehrig && (string.IsNullOrWhiteSpace(e.ErziehungsberechtigtName) || !GueltigeMail(e.ErziehungsberechtigtMail) || !e.ErziehungsberechtigteZustimmung))
        {
            throw new FachlicherFehler("ERZIEHUNGSBERECHTIGTE",
                "Unter 18 Jahren stimmt eine erziehungsberechtigte Person zu: bitte Name, E-Mail-Adresse und Zustimmung angeben.");
        }

        var formular = await FormularAsync(abbruch);
        var gewaehlt = new List<AbteilungWahl>();
        foreach (var a in e.Abteilungen.Where(a => !string.IsNullOrWhiteSpace(a)).Distinct())
        {
            var treffer = formular.Abteilungen.FirstOrDefault(x => x.Id.ToString() == a.Trim() || x.Schluessel == a.Trim().ToLowerInvariant())
                          ?? throw new FachlicherFehler("ABTEILUNG", $"Die Abteilung „{a}“ gibt es nicht (mehr).");
            gewaehlt.Add(treffer);
        }

        if (gewaehlt.Count > 10)
        {
            throw new FachlicherFehler("ABTEILUNG", "Bitte höchstens zehn Abteilungen wählen.");
        }

        var antrag = new Mitgliedsantrag
        {
            Vorname = e.Vorname.Trim(), Nachname = e.Nachname.Trim(), Geburtsdatum = e.Geburtsdatum, Geschlecht = e.Geschlecht,
            Mail = e.Mail.Trim().ToLowerInvariant(), Telefon = Leer(e.Telefon), Strasse = e.Strasse.Trim(), Postleitzahl = e.Postleitzahl.Trim(), Ort = e.Ort.Trim(),
            ErziehungsberechtigtName = minderjaehrig ? e.ErziehungsberechtigtName!.Trim() : null,
            ErziehungsberechtigtMail = minderjaehrig ? e.ErziehungsberechtigtMail!.Trim().ToLowerInvariant() : null,
            Unterstuetzung = Leer(e.Unterstuetzung), Probetraining = e.Probetraining,
            Quelle = string.IsNullOrWhiteSpace(quelle) ? "direkt" : quelle.Trim().ToLowerInvariant()[..Math.Min(30, quelle.Trim().Length)],
            Herkunft = Antragsregeln.Origin(herkunft),
        };
        var vorgang = Vorgang.Neu("Mitgliedsantrag eingegangen", jetzt, Kanal.OnlineAntrag);
        db.Add(vorgang);
        antrag.Durch(vorgang);
        db.Add(antrag);
        db.AddRange(gewaehlt.Select(g => new Antragsabteilung { MitgliedsantragId = antrag.Id, EinheitId = g.Id }));
        foreach (var (art, erteilt) in new[]
                 {
                     (Einwilligungsart.Datenschutz, e.Datenschutz), (Einwilligungsart.Satzung, e.Satzung), (Einwilligungsart.Fotos, e.Fotos),
                     (Einwilligungsart.Veroeffentlichung, e.Veroeffentlichung),
                 }.Concat(minderjaehrig ? [(Einwilligungsart.Erziehungsberechtigte, e.ErziehungsberechtigteZustimmung)] : []))
        {
            db.Add(new Antragseinwilligung { MitgliedsantragId = antrag.Id, Art = art, Erteilt = erteilt, Fassung = Antragsregeln.Fassung });
        }

        // Gewünschte Gruppen mit derselben Bezeichnung: deren, sonst die des Vereins
        var termin = (await VereinsprofilDienst.BegriffeAsync(db, abbruch)).Gemeinsam(gewaehlt.Select(g => g.Id), Heute);
        var bestaetigt = await BestaetigungenEinstellenAsync(antrag, vorgang, formular.Verein, termin, gewaehlt, abbruch);
        await db.SaveChangesAsync(abbruch);
        return new(antrag.Id, NaechsteSchritte.Mit(
            $"Danke, {antrag.Vorname}! Ihr Antrag ist angekommen." +
            (bestaetigt.Count > 0 ? $" Eine Bestätigung geht an {string.Join(" und ", bestaetigt)}." : "") +
            $" Die Geschäftsführung des {formular.Verein} meldet sich per E-Mail." +
            (e.Probetraining ? $" Zuerst geht es {termin.ZumSchnuppern}." : "")));
    }

    /// <summary>
    /// Eingangsbestätigung in derselben Transaktion wie der Antrag (FA-204), bei Minderjährigen auch an die erziehungsberechtigte Person (bei
    /// gleicher Adresse nur eine Mail). Die Adressen sind ungeprüft und können Fremden gehören: Der Text enthält deshalb nichts frei
    /// Eingegebenes (kein Name, keine Angaben zur Unterstützung), und je Adresse gibt es höchstens
    /// <see cref="Antragsregeln.BestaetigungenJeTag"/> in 24 Stunden. Darüber hinaus steht sie nur als „unterdrückt“ im Postausgang, damit die
    /// Geschäftsführung nachfassen kann; nachgeholt wird nichts. Liefert die Adressen, an die eine Bestätigung geht.
    /// </summary>
    private async Task<IReadOnlyList<string>> BestaetigungenEinstellenAsync(Mitgliedsantrag antrag, Vorgang vorgang, string verein, Terminbegriff termin, IReadOnlyList<AbteilungWahl> abteilungen,
        CancellationToken abbruch)
    {
        var empfaenger = new List<string>();
        var eingang = $"{Vereinszeit.Lokal(vorgang.Zeitpunkt):dd.MM.yyyy 'um' HH:mm} Uhr";
        var wunsch = abteilungen.Count == 0 ? "" : $"Gewünscht: {string.Join(", ", abteilungen.Select(a => a.Bereich is { } b ? $"{b}: {a.Name}" : a.Name))}\n";
        foreach (var adresse in new[] { antrag.Mail, antrag.ErziehungsberechtigtMail }.OfType<string>().Distinct())
        {
            var unterdrueckt = await BestaetigungenSeitGesternAsync(adresse, vorgang.Zeitpunkt, abbruch) >= Antragsregeln.BestaetigungenJeTag;
            if (!unterdrueckt)
            {
                empfaenger.Add(adresse);
            }

            // Teilen sich Kind und Eltern eine Adresse, lesen meist die Eltern: dann die Fassung für Erziehungsberechtigte.
            var eltern = adresse == antrag.ErziehungsberechtigtMail;
            postausgang.Einstellen(vorgang, antrag, adresse,
                eltern ? $"Mitgliedsantrag beim {verein}: Ihre Zustimmung als erziehungsberechtigte Person" : $"Ihr Mitgliedsantrag beim {verein} ist angekommen",
                "Guten Tag,\n\n" +
                (eltern
                    ? $"am {eingang} ist bei uns ein Mitgliedsantrag für eine minderjährige Person eingegangen. Darin sind Sie als erziehungsberechtigt " +
                      "angegeben, und der Mitgliedschaft wurde in Ihrem Namen zugestimmt.\n"
                    : $"vielen Dank! Ihr Mitgliedsantrag ist am {eingang} bei uns eingegangen.\n") +
                wunsch + (antrag.Probetraining ? $"Zuerst geht es {termin.ZumSchnuppern}.\n" : "") +
                "\nSo geht es weiter: Die Geschäftsführung prüft den Antrag und meldet sich per E-Mail. Diese Nachricht bestätigt nur den Eingang, " +
                "noch nicht die Mitgliedschaft.\n\n" +
                (eltern ? "Sie wissen nichts davon oder sind nicht einverstanden? Dann" : "Sie haben keinen Antrag gestellt? Dann hat jemand Ihre Adresse angegeben;") +
                $" geben Sie uns bitte kurz Bescheid.\n\nViele Grüße\n{verein}",
                AnlassEingang, unterdrueckt ? Unterdrueckungsgrund.Mailgrenze : null);
        }

        return empfaenger;
    }

    private Task<int> BestaetigungenSeitGesternAsync(string adresse, DateTimeOffset jetzt, CancellationToken abbruch)
    {
        var seit = jetzt.AddHours(-24);
        return db.Q<Postausgangseintrag>().Where(e => e.Anlass == AnlassEingang && e.Adresse == adresse && e.Unterdrueckt == null)
            .Join(db.Q<Vorgang>().Where(v => v.Zeitpunkt > seit), e => e.VorgangId, v => v.Id, (e, _) => e.Id).CountAsync(abbruch);
    }

    // ---------- Geschäftsführung ----------

    public Task<Freigabe> DarfBearbeitenAsync(CancellationToken abbruch = default) => mitglieder.DarfVerwaltenAsync(abbruch);

    public async Task<IReadOnlyList<AntragZeile>> ListeAsync(bool nurOffene = true, CancellationToken abbruch = default)
    {
        (await DarfBearbeitenAsync(abbruch)).Sicherstellen();
        var antraege = await db.Q<Mitgliedsantrag>().AsNoTracking().Include(a => a.Vorgang).OrderByDescending(a => a.Vorgang.Zeitpunkt).ToListAsync(abbruch);
        var ids = antraege.Select(a => a.Id).ToList();
        var entscheidungen = await db.Q<Antragsentscheidung>().AsNoTracking().Include(x => x.Vorgang).Where(x => ids.Contains(x.MitgliedsantragId)).ToDictionaryAsync(x => x.MitgliedsantragId, abbruch);
        if (nurOffene)
        {
            antraege = antraege.Where(a => !entscheidungen.ContainsKey(a.Id)).ToList();
        }

        var abteilungen = await db.Q<Antragsabteilung>().AsNoTracking().Where(x => ids.Contains(x.MitgliedsantragId)).ToListAsync(abbruch);
        var einwilligungen = await db.Q<Antragseinwilligung>().AsNoTracking().Where(x => ids.Contains(x.MitgliedsantragId)).ToListAsync(abbruch);
        var namen = await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(x => x.EinheitId, x => x.Name, abbruch);

        var begriffe = await VereinsprofilDienst.BegriffeAsync(db, abbruch);
        var unterdrueckt = await db.Q<Postausgangseintrag>().AsNoTracking()
            .Where(p => p.MitgliedsantragId != null && ids.Contains(p.MitgliedsantragId.Value) && p.Anlass == AnlassEingang && p.Unterdrueckt != null)
            .Select(p => new { p.MitgliedsantragId, p.Adresse }).ToListAsync(abbruch);

        // Mögliche Dubletten: gleicher Nachname und gleiches Geburtsdatum (UC-207 hilft beim Zusammenführen)
        var geburtstage = antraege.Select(a => a.Geburtsdatum).Distinct().ToList();
        var kerne = await db.Gueltig<Personenkern>(Heute).Where(k => geburtstage.Contains(k.Geburtsdatum)).ToListAsync(abbruch);
        var kernIds = kerne.Select(k => k.PersonId).ToList();
        var personennamen = await db.Gueltig<Personenname>(Heute).Where(n => kernIds.Contains(n.PersonId)).ToDictionaryAsync(n => n.PersonId, abbruch);

        var haushalte = await HaushaltsvorschlaegeAsync(antraege.Where(a => !entscheidungen.ContainsKey(a.Id)).ToList(), abbruch);
        return antraege.Select(a =>
        {
            entscheidungen.TryGetValue(a.Id, out var ent);
            var dubletten = kerne.Where(k => k.Geburtsdatum == a.Geburtsdatum && personennamen.TryGetValue(k.PersonId, out var n)
                                             && Suchtext.Normalisieren(n.Nachname) == Suchtext.Normalisieren(a.Nachname) && k.PersonId != ent?.PersonId)
                .Select(k => (k.PersonId, personennamen[k.PersonId].Anzeigename)).ToList();
            return new AntragZeile(a.Id, a.Vorgang.Zeitpunkt, $"{a.Vorname} {a.Nachname}", a.Geburtsdatum, Lebensalter.Alter(a.Geburtsdatum, Heute), a.Mail, a.Telefon,
                a.Strasse.Length == 0 ? "(nach der Frist gelöscht)" : $"{a.Strasse}, {a.Postleitzahl} {a.Ort}",
                abteilungen.Where(x => x.MitgliedsantragId == a.Id).Select(x => namen.GetValueOrDefault(x.EinheitId, "?")).ToList(),
                einwilligungen.Where(x => x.MitgliedsantragId == a.Id).OrderBy(x => x.Art).Select(x => (x.Art, x.Erteilt)).ToList(),
                a.ErziehungsberechtigtName is null ? null : $"{a.ErziehungsberechtigtName} ({a.ErziehungsberechtigtMail})",
                a.Unterstuetzung, a.Probetraining, a.Quelle, a.Herkunft,
                ent is null ? Antragsstand.Offen : ent.Angenommen ? Antragsstand.Angenommen : Antragsstand.Abgelehnt, ent?.Vorgang.Grund, ent?.PersonId, dubletten,
                unterdrueckt.Where(p => p.MitgliedsantragId == a.Id).Select(p => p.Adresse).OfType<string>().ToList(),
                begriffe.Gemeinsam(abteilungen.Where(x => x.MitgliedsantragId == a.Id).Select(x => x.EinheitId), Heute), haushalte[a.Id].ToList());
        }).ToList();
    }

    private async Task<ILookup<Guid, Haushaltsvorschlag>> HaushaltsvorschlaegeAsync(IReadOnlyCollection<Mitgliedsantrag> offene, CancellationToken abbruch)
    {
        if (offene.Count == 0)
        {
            return Array.Empty<(Guid Antrag, Haushaltsvorschlag Vorschlag)>().ToLookup(x => x.Antrag, x => x.Vorschlag);
        }

        var wohnungen = await (from h in db.Gueltig<Haushaltsmitgliedschaft>(Heute)
                               join n in db.Gueltig<Personenname>(Heute) on h.PersonId equals n.PersonId
                               join x in db.Gueltig<Anschrift>(Heute) on h.HaushaltId equals x.HaushaltId into orte
                               from a in orte.DefaultIfEmpty()
                               select new { h.HaushaltId, h.PersonId, h.Rolle, Name = (n.Rufname ?? n.Vorname) + " " + n.Nachname, Strasse = a == null ? null : a.Strasse, Plz = a == null ? null : a.Postleitzahl, Ort = a == null ? null : a.Ort })
            .ToListAsync(abbruch);
        var mails = offene.Select(a => a.ErziehungsberechtigtMail?.Trim().ToLowerInvariant()).OfType<string>().ToList();
        var eltern = (await db.Gueltig<Kontaktweg>(Heute).Where(k => k.Art == Kontaktart.Mail && mails.Contains(k.Wert.ToLower())).Select(k => new { k.PersonId, Mail = k.Wert.ToLower() }).ToListAsync(abbruch)).ToLookup(k => k.Mail, k => k.PersonId);
        static string Ort(string strasse, string plz) => $"{Suchtext.Normalisieren(strasse)}|{plz.Trim()}";
        var jeHaushalt = wohnungen.GroupBy(w => w.HaushaltId).Select(g => (g.Key, Personen: g.Select(w => w.PersonId).ToHashSet(), Ort: g.First().Strasse is { } s ? Ort(s, g.First().Plz!) : null,
            Text: $"{string.Join(", ", g.OrderByDescending(w => w.Rolle).ThenBy(w => w.Name, StringComparer.CurrentCulture).Select(w => w.Name))}: {(g.First().Strasse is { } str ? $"{str}, {g.First().Plz} {g.First().Ort}" : "Anschrift unbekannt")}")).ToList();
        return offene.SelectMany(a =>
        {
            var ihre = a.ErziehungsberechtigtMail is { } m ? eltern[m.Trim().ToLowerInvariant()].ToHashSet() : [];
            return jeHaushalt.Select(h => (h, Ueber: h.Personen.Overlaps(ihre))).Where(x => x.Ueber || (a.Strasse.Length > 0 && x.h.Ort == Ort(a.Strasse, a.Postleitzahl)))
                .OrderByDescending(x => x.Ueber).Select(x => (a.Id, new Haushaltsvorschlag(x.h.Key, x.h.Text, x.Ueber)));
        }).ToLookup(x => x.Id, x => x.Item2);
    }

    /// <summary>Annehmen (UC-202): legt das Mitglied mit Abteilungen, Haushalt mit Anschrift und Telefon an; Begrüßung über den Postausgang.</summary>
    /// <param name="haushalt">Vorhandener Haushalt aus den Vorschlägen; <c>null</c> = neuer mit der Anschrift aus dem Antrag.</param>
    /// <param name="person">Schon erfasst, z. B. als Kind eines Mitglieds; <c>null</c> = neu anlegen.</param>
    public async Task<Ergebnis<Guid>> AnnehmenAsync(Guid antragId, DateOnly? eintritt = null, Guid? haushalt = null, Guid? person = null, CancellationToken abbruch = default)
    {
        (await DarfBearbeitenAsync(abbruch)).Sicherstellen();
        var a = await OffenerAntragAsync(antragId, abbruch);
        var abteilungen = await db.Q<Antragsabteilung>().Where(x => x.MitgliedsantragId == antragId).Select(x => x.EinheitId).ToListAsync(abbruch);
        var tag = eintritt ?? Heute;
        // Mitglied, Haushalt und Entscheidung gehören zusammen: entweder alles oder nichts.
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        var (personId, schritte) = await mitglieder.AufnehmenAsync(
            new Aufnahme(a.Vorname, a.Nachname, a.Geburtsdatum, a.Geschlecht, tag, Mitgliedsstatus.Aktiv, abteilungen,
                haushalt is { } h ? Wohnen.Im(h) : Wohnen.Eigener(new(a.Strasse, a.Postleitzahl, a.Ort)), a.Mail, person), abbruch);

        var vorgang = db.NeuerVorgang("Antrag angenommen", ausfuehrung, zeit);
        var wohnt = (await Haushalte.AmTagAsync(db, personId, tag, abbruch))!.Value;
        if (a.Telefon is { } tel && !await db.Q<Kontaktweg>().AnyAsync(k => k.PersonId == personId && k.Art == Kontaktart.TelefonMobil && k.ErsetztDurchId == null, abbruch))
        {
            db.Add(Zeitachse.Erfassen(new Kontaktweg { PersonId = personId, Art = Kontaktart.TelefonMobil, Wert = tel, Reihenfolge = 1 }, tag, null, vorgang));
        }

        var eltern = await ElternVerknuepfenAsync(a, personId, wohnt, tag, vorgang, abbruch);
        var entscheidung = new Antragsentscheidung { MitgliedsantragId = antragId, Angenommen = true, PersonId = personId };
        entscheidung.Durch(vorgang);
        db.Add(entscheidung);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        var folge = schritte.Schritte.ToList();
        if (eltern is not null)
        {
            folge.Insert(1, new Folgeschritt($"{eltern} ist als sorgeberechtigt eingetragen (gemeinsames Sorgerecht): in der Akte prüfen, zweiten Elternteil ergänzen", $"personen/{personId}#familie"));
        }

        return new(personId, new NaechsteSchritte(schritte.Meldung, folge));
    }

    /// <summary>
    /// Verknüpft die im Antrag genannte erziehungsberechtigte Person (FA-229): vorhandene Person mit derselben Mailadresse, sonst neu ohne Mitgliedschaft,
    /// im selben Haushalt. Die Sorgeart ist eine Annahme (gemeinsames Sorgerecht, Befugnisse wie alleiniges); die Verwaltung prüft sie in der Akte.
    /// </summary>
    private async Task<string?> ElternVerknuepfenAsync(Mitgliedsantrag a, Guid kind, Guid haushalt, DateOnly tag, Vorgang vorgang, CancellationToken abbruch)
    {
        if (string.IsNullOrWhiteSpace(a.ErziehungsberechtigtName))
        {
            return null;
        }

        var name = a.ErziehungsberechtigtName.Trim();
        var mail = a.ErziehungsberechtigtMail?.Trim().ToLowerInvariant();
        Guid? person = mail is null ? null : await db.Gueltig<Kontaktweg>(Heute)
            .Where(k => k.Art == Kontaktart.Mail && k.Wert.ToLower() == mail && k.PersonId != kind).Select(k => (Guid?)k.PersonId).FirstOrDefaultAsync(abbruch);
        if (person is null)
        {
            var teil = name.LastIndexOf(' ');
            var neu = new Person();
            db.Add(neu);
            db.Add(Zeitachse.Erfassen(new Personenname { PersonId = neu.Id, Vorname = teil > 0 ? name[..teil] : name, Nachname = teil > 0 ? name[(teil + 1)..] : a.Nachname }, tag, null, vorgang));
            if (mail is not null)
            {
                db.Add(Zeitachse.Erfassen(new Kontaktweg { PersonId = neu.Id, Art = Kontaktart.Mail, Wert = a.ErziehungsberechtigtMail!.Trim() }, tag, null, vorgang));
            }

            db.Add(Haushalte.Erster(neu.Id, haushalt, Haushaltsrolle.Erwachsen, tag, vorgang));
            person = neu.Id;
        }

        // Ein schon eingetragenes Sorgerecht bleibt, wie es ist.
        if (!await db.Q<Sorgebeziehung>().AnyAsync(s => s.KindId == kind && s.PersonId == person.Value, abbruch))
        {
            await FamilienDienst.SorgeAsync(db, kind, person.Value, Sorgeart.GemeinsamesSorgerecht, tag, "Angabe im Mitgliedsantrag", vorgang, abbruch);
        }

        return name;
    }

    public async Task<NaechsteSchritte> AblehnenAsync(Guid antragId, string grund, CancellationToken abbruch = default)
    {
        (await DarfBearbeitenAsync(abbruch)).Sicherstellen();
        Pflicht(grund, "GRUND_FEHLT", "Bitte einen Grund angeben (z. B. „doppelt eingereicht“, „Testantrag“).");
        await OffenerAntragAsync(antragId, abbruch);
        var entscheidung = new Antragsentscheidung { MitgliedsantragId = antragId, Angenommen = false };
        entscheidung.Durch(db.NeuerVorgang("Antrag abgelehnt", ausfuehrung, zeit, grund));
        db.Add(entscheidung);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Antrag abgelehnt. Bitte der Person kurz Bescheid geben.");
    }

    // ---------- Einbettung (Websites) ----------

    public async Task<IReadOnlyList<Einbettungsseite>> SeitenAsync(CancellationToken abbruch = default) =>
        await db.Q<Einbettungsseite>().AsNoTracking().Where(s => s.BeendetDurchId == null).OrderBy(s => s.Adresse).ToListAsync(abbruch);

    /// <summary>Ist dieser Origin als Vereinswebsite eingetragen (CORS)?</summary>
    public async Task<bool> ErlaubteHerkunftAsync(string? origin, CancellationToken abbruch = default)
    {
        var o = Antragsregeln.Origin(origin);
        return o is not null && await db.Q<Einbettungsseite>().AnyAsync(s => s.Adresse == o && s.BeendetDurchId == null, abbruch);
    }

    public async Task<NaechsteSchritte> SeiteEintragenAsync(string adresse, string? bezeichnung, CancellationToken abbruch = default)
    {
        (await DarfBearbeitenAsync(abbruch)).Sicherstellen();
        var origin = Antragsregeln.Origin(adresse) ?? throw new FachlicherFehler("ADRESSE", "Bitte die Adresse der Website angeben, z. B. https://www.verein.example.org.");
        if (await db.Q<Einbettungsseite>().AnyAsync(s => s.Adresse == origin && s.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("DOPPELT", $"{origin} ist schon eingetragen.");
        }

        var seite = new Einbettungsseite { Adresse = origin, Bezeichnung = Leer(bezeichnung) };
        seite.AngelegtVon(db.NeuerVorgang("Website für Einbettung eingetragen", ausfuehrung, zeit));
        db.Add(seite);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"{origin} darf jetzt Formulare von VereinPerfekt einbetten.");
    }

    public async Task<NaechsteSchritte> SeiteEntfernenAsync(Guid id, CancellationToken abbruch = default)
    {
        (await DarfBearbeitenAsync(abbruch)).Sicherstellen();
        var seiten = await db.Q<Einbettungsseite>().Where(s => s.Id == id && s.BeendetDurchId == null).ToListAsync(abbruch);
        if (seiten.Count > 0)
        {
            var vorgang = db.NeuerVorgang("Website für Einbettung entfernt", ausfuehrung, zeit);
            seiten.ForEach(s => s.BeendetVon(vorgang));
        }

        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Website entfernt; eingebettete Formulare dort senden nicht mehr.");
    }

    // ---------- intern ----------

    private async Task<Mitgliedsantrag> OffenerAntragAsync(Guid id, CancellationToken abbruch)
    {
        var a = await db.Q<Mitgliedsantrag>().FirstOrDefaultAsync(x => x.Id == id, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diesen Antrag gibt es nicht.");
        if (await db.Q<Antragsentscheidung>().AnyAsync(x => x.MitgliedsantragId == id, abbruch))
        {
            throw new FachlicherFehler("ENTSCHIEDEN", "Über diesen Antrag ist schon entschieden.");
        }

        return a;
    }

    private static bool GueltigeMail(string? mail) =>
        !string.IsNullOrWhiteSpace(mail) && mail.Length <= 200 && MailAddress.TryCreate(mail.Trim(), out var m)
        && m.Address == mail.Trim() && m.Host.Contains('.', StringComparison.Ordinal);   // nur die Adresse, kein „Name <adresse>“

    private static void Pflicht(string? wert, string code, string text)
    {
        if (string.IsNullOrWhiteSpace(wert))
        {
            throw new FachlicherFehler(code, text);
        }
    }

    private static string? Leer(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    // ---------- Löschfrist ----------

    /// <summary>
    /// Automatik, täglich (Frist „Antraege“ im Vereinsprofil): löscht abgelehnte Anträge samt Einwilligungen, Gästen und Antragspost; schwärzt bei
    /// angenommenen Anschrift, Kontakt und Angaben zur Unterstützung, die jetzt an der Person stehen. Name, Abteilungen und Einwilligungen bleiben
    /// als Nachweis, bis die Person anonymisiert wird. Liefert die Zahl der bearbeiteten Anträge.
    /// </summary>
    public async Task<int> AlteLoeschenAsync(CancellationToken abbruch = default)
    {
        var frist = (await VereinsprofilDienst.ProfilAsync(db, Heute, abbruch)).Fristen.Antraege;
        var grenze = zeit.GetUtcNow().AddDays(-frist);
        var alte = await db.Q<Antragsentscheidung>().Where(x => x.Vorgang.Zeitpunkt < grenze)
            .Join(db.Q<Mitgliedsantrag>(), x => x.MitgliedsantragId, a => a.Id, (x, a) => new { x.Angenommen, Antrag = a })
            .Where(x => !x.Angenommen || x.Antrag.Strasse != "" || x.Antrag.Mail != "")
            .ToListAsync(abbruch);
        if (alte.Count == 0)
        {
            return 0;
        }

        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        db.AutomatikVorgang("Mitgliedsanträge gekürzt", $"Löschfrist {frist} Tage nach der Entscheidung", zeit);
        await AntraegeLoeschenAsync(db, [.. alte.Where(x => !x.Angenommen).Select(x => x.Antrag.Id)], abbruch);
        var angenommen = alte.Where(x => x.Angenommen).Select(x => x.Antrag).ToList();
        foreach (var a in angenommen)
        {
            (a.Mail, a.Telefon, a.Strasse, a.Postleitzahl, a.Ort) = (string.Empty, null, string.Empty, string.Empty, string.Empty);
            (a.ErziehungsberechtigtName, a.ErziehungsberechtigtMail, a.Unterstuetzung, a.Herkunft) = (null, null, null, null);
        }

        var ids = angenommen.Select(a => a.Id).ToList();
        foreach (var post in await db.Q<Postausgangseintrag>().Where(p => p.MitgliedsantragId != null && ids.Contains(p.MitgliedsantragId.Value)).ToListAsync(abbruch))
        {
            (post.Adresse, post.Text, post.Link) = (string.Empty, string.Empty, null);   // leere Adresse statt null: eine Mail bleibt eine Mail (Prüfbedingung)
        }

        db.Datenschutzloeschung = true;   // Anträge und Post sind Ereignisse; schwärzen ist die Ausnahme für Löschfristen
        await db.SaveChangesAsync(abbruch);
        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        return alte.Count;
    }

    /// <summary>Entfernt Anträge vollständig: Abteilungen, Einwilligungen, Entscheidung, Antragspost samt Versuchen und Gäste aus dem Antrag (ohne Speichern).</summary>
    internal static async Task AntraegeLoeschenAsync(Datenbank db, IReadOnlyCollection<Guid> ids, CancellationToken abbruch)
    {
        if (ids.Count == 0)
        {
            return;
        }

        var post = await db.Q<Postausgangseintrag>().Where(p => p.MitgliedsantragId != null && ids.Contains(p.MitgliedsantragId.Value)).ToListAsync(abbruch);
        var postIds = post.Select(p => p.Id).ToList();
        var gaeste = await db.Q<Gast>().Where(g => g.MitgliedsantragId != null && ids.Contains(g.MitgliedsantragId.Value)).ToListAsync(abbruch);
        var gastIds = gaeste.Select(g => g.Id).ToList();
        db.RemoveRange(await db.Q<Zustellversuch>().Where(z => postIds.Contains(z.PostausgangseintragId)).ToListAsync(abbruch));
        db.RemoveRange(post);
        db.RemoveRange(await db.Q<Gastbesuch>().Where(b => gastIds.Contains(b.GastId)).ToListAsync(abbruch));
        db.RemoveRange(gaeste);
        db.RemoveRange(await db.Q<Antragsabteilung>().Where(x => ids.Contains(x.MitgliedsantragId)).ToListAsync(abbruch));
        db.RemoveRange(await db.Q<Antragseinwilligung>().Where(x => ids.Contains(x.MitgliedsantragId)).ToListAsync(abbruch));
        db.RemoveRange(await db.Q<Antragsentscheidung>().Where(x => ids.Contains(x.MitgliedsantragId)).ToListAsync(abbruch));
        db.RemoveRange(await db.Q<Mitgliedsantrag>().Where(a => ids.Contains(a.Id)).ToListAsync(abbruch));
    }
}
