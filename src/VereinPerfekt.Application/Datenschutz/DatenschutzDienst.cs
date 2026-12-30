using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Antraege;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Application.Teilhabe;
using VereinPerfekt.Domain.Antraege;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Datenschutz;

/// <summary>Ein Abschnitt der Datenauskunft: eine Tabelle mit den Zeilen einer Stelle.</summary>
public sealed record Auskunftsabschnitt(string Ueberschrift, IReadOnlyList<string> Kopf, IReadOnlyList<IReadOnlyList<string>> Zeilen, bool NurVerwaltung);

/// <param name="NurVerwaltung">Enthält Angaben, die vor dem Versand zu prüfen sind (Rechte anderer, Art. 15 Abs. 4 DSGVO).</param>
public sealed record Datenauskunft(Guid PersonId, string Name, DateOnly Stand, IReadOnlyList<Auskunftsabschnitt> Abschnitte, bool NurVerwaltung);

/// <summary>Wen die angemeldete Person selbst abfragen darf: sich und ihre Kinder mit der Befugnis „Auskunft“.</summary>
public sealed record Auskunftsperson(Guid PersonId, string Name, bool Selbst);

public sealed record Anonymisierungsbereich(string Ueberschrift, Umgang Umgang, int Anzahl);

/// <param name="Moeglich">Warum noch nicht anonymisiert werden darf (noch Mitglied, Finanzdaten in der Aufbewahrung …).</param>
/// <param name="FruehestensAb">Ende der steuerlichen Aufbewahrung, wenn sie das Hindernis ist.</param>
/// <param name="Einschraenken">Ob sich die Person bis dahin einschränken lässt (Art. 18 DSGVO, FA-222).</param>
public sealed record Anonymisierungsvorschau(Guid PersonId, string Name, Freigabe Moeglich, DateOnly? FruehestensAb, IReadOnlyList<Anonymisierungsbereich> Bereiche, Freigabe Einschraenken);

/// <summary>Ehemalige Person für die Liste „Datenschutz“.</summary>
/// <param name="Vorhaben">Was die Automatik als Nächstes tut (FA-224): anonymisieren, einschränken oder nichts (Funktion, Kinder im Verein …).</param>
/// <param name="Geplant">Wann: angekündigter Tag oder frühester Tag nach Frist und Zurückstellung (vor dem Ankündigen).</param>
/// <summary>Eine festgehaltene Ausgabe von Personendaten (FA-225).</summary>
public sealed record Datenausgabe(Guid Id, DateTimeOffset Zeitpunkt, string Wer, string Was);

public sealed record Ehemalige(Guid PersonId, string Name, int? Nummer, DateOnly Ausgetreten, DateOnly? FruehestensAb, string? Hindernis, bool Eingeschraenkt, bool Einschraenkbar,
    Datenschutzart? Vorhaben = null, DateOnly? Geplant = null, bool Angekuendigt = false, DateOnly? ZurueckgestelltBis = null, string? Zurueckgestellt = null);

/// <summary>
/// Datenauskunft nach Art. 15 DSGVO als PDF und Anonymisieren ehemaliger Personen (FA-220, FA-221, NFA-08). Beides läuft über die eine Liste
/// <see cref="Personendaten"/>; was dort fehlt, meldet ein Architekturtest. Rechte prüft der Dienst selbst.
/// </summary>
public sealed partial class DatenschutzDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, IPdfErzeuger pdf, IFeldschutz feldschutz, Postausgang postausgang)
{
    private static readonly Rolle[] VerwaltendeRollen = [Rolle.Vorstand, Rolle.Geschaeftsfuehrung, Rolle.Systemverwaltung];

    /// <summary>Aufbewahrung von Büchern und Belegen in Jahren ab Ende des Kalenderjahres (§ 147 AO, ⚑ prüfen).</summary>
    public const int SteuerlicheJahre = 10;

    /// <summary>So viele Tage vorher kündigt die Automatik der Geschäftsführung an, wen sie anonymisiert oder einschränkt (FA-224).</summary>
    public const int Vorlauf = 30;

    private static readonly Dictionary<string, Type> Typen = Datenbank.Entitaetstypen.ToDictionary(t => t.Name);

    private static readonly MethodInfo Lader = typeof(DatenschutzDienst).GetMethod(nameof(LadenAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    private readonly Dictionary<(Type, Guid), string> namen = [];

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    // ---- Rechte ----

    public async Task<Freigabe> DarfVerwaltenAsync(CancellationToken abbruch = default) =>
        ausfuehrung.PersonId is { } ich && await db.Gueltig<Funktion>(Heute).AnyAsync(f => f.PersonId == ich && VerwaltendeRollen.Contains(f.Rolle), abbruch)
            ? Freigabe.Ja
            : Freigabe.Nein("NICHT_VERWALTEND", "Auskunft über andere und Anonymisieren nur durch die Verwaltung des Vereins.", "Vorstand, Geschäftsführung");

    /// <summary>Für „Meine Daten“: die Person selbst und Kinder, für die sie Auskunft bekommt.</summary>
    public async Task<IReadOnlyList<Auskunftsperson>> FuerMichAsync(CancellationToken abbruch = default)
    {
        if (ausfuehrung.PersonId is not { } ich)
        {
            return [];
        }

        var kinder = (await Familienrechte.VertretungenAsync(db, Heute, s => s.PersonId == ich, abbruch))
            .Where(v => v.Befugnisse.Contains(Befugnis.Auskunft)).Select(v => v.KindId).Distinct().ToList();
        var name = await NamenAsync([ich, .. kinder], abbruch);
        return [new(ich, name.GetValueOrDefault(ich, "Ich"), true), .. kinder.Select(k => new Auskunftsperson(k, name.GetValueOrDefault(k, "Kind"), false))
            .OrderBy(k => k.Name, StringComparer.CurrentCulture)];
    }

    public async Task<Freigabe> DarfAuskunftAsync(Guid personId, CancellationToken abbruch = default) =>
        (await DarfVerwaltenAsync(abbruch)).Erlaubt || (await FuerMichAsync(abbruch)).Any(p => p.PersonId == personId)
            ? Freigabe.Ja
            : Freigabe.Nein("KEINE_AUSKUNFT", "Eine Datenauskunft bekommen nur die Person selbst, ihre Eltern und die Verwaltung.", "Vorstand, Geschäftsführung");

    // ---- Auskunft (FA-220) ----

    /// <summary>Alles, was der Verein über die Person gespeichert hat, nach Stellen geordnet.</summary>
    public async Task<Datenauskunft> AuskunftAsync(Guid personId, CancellationToken abbruch = default)
    {
        (await DarfAuskunftAsync(personId, abbruch)).Sicherstellen();
        var ids = await Personenverbleib.MitAufgegangenenAsync(db, personId, abbruch);   // auch, was beim Zusammenführen beim alten Eintrag blieb (FA-233)
        var verwaltung = (await DarfVerwaltenAsync(abbruch)).Erlaubt;
        var abschnitte = new List<Auskunftsabschnitt>();
        foreach (var b in Personendaten.Bereiche.Where(b => b.Tabelle != nameof(Vorgang) && (verwaltung || b.Weg == Auskunftsweg.Alle)))
        {
            var zeilen = (await ZeilenAsync(Typen[b.Tabelle], b.Spalte, ids, false, abbruch)).Where(z => z is not BitemporaleVersion { ErsetztDurchId: not null }).ToList();
            if (zeilen.Count > 0)
            {
                abschnitte.Add(await AbschnittAsync(b.Ueberschrift, Typen[b.Tabelle], b.Spalte, zeilen, b.Weg == Auskunftsweg.NurVerwaltung, abbruch));
            }

            if (b.Tabelle == nameof(Antragsentscheidung) && zeilen.Count > 0)   // der Antrag selbst zeigt auf keine Person, nur seine Entscheidung
            {
                var antraege = zeilen.Cast<Antragsentscheidung>().Select(x => x.MitgliedsantragId).ToList();
                abschnitte.Add(await AbschnittAsync("Angaben im Aufnahmeantrag", typeof(Mitgliedsantrag), nameof(Mitgliedsantrag.Id), await ZeilenAsync(typeof(Mitgliedsantrag), nameof(Mitgliedsantrag.Id), antraege, false, abbruch), false, abbruch));
                var einwilligungen = await ZeilenAsync(typeof(Antragseinwilligung), nameof(Antragseinwilligung.MitgliedsantragId), antraege, false, abbruch);
                if (einwilligungen.Count > 0)
                {
                    abschnitte.Add(await AbschnittAsync("Einwilligungen im Aufnahmeantrag", typeof(Antragseinwilligung), nameof(Antragseinwilligung.MitgliedsantragId), einwilligungen, false, abbruch));
                }
            }

            if (b.Tabelle == nameof(Haushaltsmitgliedschaft) && zeilen.Count > 0)
            {
                var haushalte = zeilen.Cast<Haushaltsmitgliedschaft>().Select(h => h.HaushaltId).Distinct().ToList();
                var anschriften = (await ZeilenAsync(typeof(Anschrift), nameof(Anschrift.HaushaltId), haushalte, false, abbruch)).Where(z => z is Anschrift { ErsetztDurchId: null } a && a.Galt(zeilen.Cast<Haushaltsmitgliedschaft>())).ToList();
                if (anschriften.Count > 0)
                {
                    abschnitte.Add(await AbschnittAsync("Anschrift", typeof(Anschrift), nameof(Anschrift.HaushaltId), anschriften, false, abbruch));
                }
            }
        }

        var vorgaenge = await db.Q<Vorgang>().AsNoTracking().Where(v => v.HandelndePersonId == personId)
            .GroupBy(v => v.Art).Select(g => new { Art = g.Key, Anzahl = g.Count(), Erst = g.Min(v => v.Zeitpunkt), Zuletzt = g.Max(v => v.Zeitpunkt) }).ToListAsync(abbruch);
        if (vorgaenge.Count > 0)
        {
            abschnitte.Add(new("Selbst ausgelöste Vorgänge im Protokoll", ["Was", "Wie oft", "Zuerst", "Zuletzt"],
                vorgaenge.OrderBy(v => v.Art, StringComparer.CurrentCulture)
                    .Select(v => (IReadOnlyList<string>)[v.Art, v.Anzahl.ToString(Deutsch), Zeitpunkt(v.Erst), Zeitpunkt(v.Zuletzt)]).ToList(), false));
        }

        var name = (await NamenAsync([personId], abbruch)).GetValueOrDefault(personId, "Unbekannt");
        return new(personId, name, Heute, abschnitte, abschnitte.Any(a => a.NurVerwaltung));
    }

    /// <summary>Die Auskunft als Brief mit den Angaben nach Art. 15 Abs. 1 DSGVO und den Daten als Anlage.</summary>
    public async Task<(string Name, byte[] Inhalt)> PdfAsync(Guid personId, CancellationToken abbruch = default)
    {
        var a = await AuskunftAsync(personId, abbruch);
        var (absender, ort) = await Briefe.BriefkopfAsync(db, Heute, abbruch);
        var anschrift = (await Briefe.AnschriftenAsync(db, Heute, [personId], abbruch)).GetValueOrDefault(personId);
        var fristen = Aufbewahrungsfristen.Aus(await db.Gueltig<Aufbewahrungsfrist>(Heute).ToListAsync(abbruch));
        var verein = absender[0];
        IReadOnlyList<Absatz> text =
        [
            new($"Hallo {a.Name},"),
            new($"hier steht, welche Daten {verein} über dich gespeichert hat (Auskunft nach Art. 15 DSGVO), Stand {a.Stand:dd.MM.yyyy}. Die Daten selbst stehen in der Anlage, " +
                "nach Bereichen geordnet. Ältere Fassungen (zum Beispiel ein früherer Name) stehen mit ihrem Zeitraum dabei."),
            new("Wozu wir die Daten haben", Fett: true),
            new($"Für die Mitgliedschaft und den Vereinsbetrieb: Beiträge, {(await VereinsprofilDienst.TerminAsync(db, Heute, abbruch)).Ueberschrift}, Turniere und Veranstaltungen, Versammlungen, Nachrichten des Vereins. " +
                "Rechtsgrundlage ist die Mitgliedschaft (Art. 6 Abs. 1 b DSGVO), bei Gesundheits- und Teilhabeangaben deine Einwilligung (Art. 9 Abs. 2 a), bei Buchführung und " +
                "Spendenbestätigungen gesetzliche Pflichten (Art. 6 Abs. 1 c)."),
            new("Wer Daten bekommt", Fett: true),
            new("Sportverbände und Fachverbände bei der Bestandsmeldung (Zahlen, bei Lizenzen auch Namen), die Bank beim Lastschrifteinzug, der Zahlungsdienstleister bei Online-Zahlungen, " +
                "Veranstalter auswärtiger Turniere beim Kader. Andere Mitglieder sehen nur, was für den Betrieb nötig ist (z. B. die Übungsleitung die Gruppe)."),
            new("Wie lange", Fett: true),
            new($"Solange du Mitglied bist. Danach löschen wir, was wir nicht mehr brauchen; Buchführung und Spenden bewahren wir {SteuerlicheJahre} Jahre ab Jahresende auf. " +
                $"Eigene Fristen: Anwesenheit {fristen.Anwesenheit} Tage, Gruppennachrichten {fristen.Nachrichten} Tage, Ausleihen und Reservierungen {fristen.Ausleihen} Tage, " +
                $"Kader von Gastvereinen {fristen.Kaderdaten} Tage nach dem Turnier, Bankdaten {fristen.SepaMandate} Tage nach dem Ende des Lastschriftmandats, " +
                $"Arbeitseinsätze {fristen.Arbeitseinsaetze} Tage nach Ende des Jahres, frühere Rollen und Besetzung {fristen.Besetzungen} Tage."),
            new("Woher die Daten stammen", Fett: true),
            new("Von dir selbst, bei Kindern von den Eltern, aus dem Aufnahmeantrag und aus dem Vereinsbetrieb (Anwesenheit, Ergebnisse, Zahlungen)."),
            new("Deine Rechte", Fett: true),
            new("Du kannst falsche Daten berichtigen lassen, die Löschung oder Einschränkung verlangen, der Verarbeitung widersprechen und deine Daten in einem gängigen Format bekommen " +
                "(Art. 16 bis 21 DSGVO). Du kannst dich bei der Datenschutzaufsicht deines Bundeslandes beschweren. Automatische Entscheidungen über dich trifft VereinPerfekt nicht."),
            new("Hinweis für den Verein: Der Text ist ein Entwurf und vor dem Versand rechtlich zu prüfen.", Klein: true),   // ⚑ prüfen
        ];
        var empfaenger = anschrift is null ? new[] { a.Name } : [a.Name, anschrift.Strasse, $"{anschrift.Postleitzahl} {anschrift.Ort}"];
        var anlagen = a.Abschnitte.Select(x => new Anlage(x.Ueberschrift, x.Kopf, x.Zeilen, BetragRechts: false)).ToList();
        var inhalt = pdf.Erzeugen(new Schriftstueck(absender, empfaenger, $"{ort}, {Heute:dd.MM.yyyy}", "Auskunft über deine gespeicherten Daten", text,
            anlagen.Count == 0 ? [new("Gespeicherte Daten", ["Hinweis"], [["Es sind keine Daten gespeichert."]], false)] : anlagen));
        return ($"datenauskunft-{Dateiname(a.Name)}-{Heute:yyyy-MM-dd}.pdf", inhalt);
    }

    // ---- Anonymisieren (FA-221) ----

    public async Task<Anonymisierungsvorschau> VorschauAsync(Guid personId, CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var (moeglich, ab) = await HindernisAsync(personId, abbruch);
        var ids = await Personenverbleib.MitAufgegangenenAsync(db, personId, abbruch);
        var bereiche = new List<Anonymisierungsbereich>();
        foreach (var b in Personendaten.Bereiche.Where(b => b.Tabelle is not nameof(Vorgang) and not nameof(Datenschutzschritt)))
        {
            var anzahl = (await ZeilenAsync(Typen[b.Tabelle], b.Spalte, ids, false, abbruch)).Count;
            if (anzahl > 0)
            {
                bereiche.Add(new(b.Ueberschrift, Personendaten.Kern.Contains(b.Tabelle) ? Umgang.Schwaerzen : b.Umgang, anzahl));
            }
        }

        return new(personId, (await NamenAsync([personId], abbruch)).GetValueOrDefault(personId, "Unbekannt"), moeglich, ab, bereiche, await EinschraenkbarAsync(personId, moeglich, abbruch));
    }

    /// <summary>
    /// Schränkt die Verarbeitung ein (Art. 18 DSGVO, FA-222), solange die steuerliche Aufbewahrung das Anonymisieren sperrt: löscht sofort alles,
    /// was die Buchführung nicht braucht (wie beim Anonymisieren), behält Name, Geburtstag, Anschrift und Bankverbindung bis zum Fristende.
    /// </summary>
    public async Task<NaechsteSchritte> EinschraenkenAsync(Guid personId, CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        db.NeuBeginnen();
        var name = (await NamenAsync([personId], abbruch)).GetValueOrDefault(personId, "Die Person");
        var (moeglich, ab) = await HindernisAsync(personId, abbruch);
        (await EinschraenkbarAsync(personId, moeglich, abbruch)).Sicherstellen();
        await EingeschraenktAsync(personId, db.NeuerVorgang("Person eingeschränkt", ausfuehrung, zeit), abbruch);
        return NaechsteSchritte.Mit($"{name} ist eingeschränkt: Kontakt, Anmeldung und alles andere ohne Bezug zur Buchführung sind gelöscht. Anonymisieren geht ab {ab:dd.MM.yyyy}.");
    }

    private async Task EingeschraenktAsync(Guid personId, Vorgang vorgang, CancellationToken abbruch)
    {
        foreach (var id in await Personenverbleib.MitAufgegangenenAsync(db, personId, abbruch))
        {
            await LoeschenAsync(id, schwaerzen: false, abbruch);
        }

        var schritt = new Datenschutzschritt { PersonId = personId, Art = Datenschutzart.Eingeschraenkt };
        schritt.Durch(vorgang);
        db.Add(schritt);
        db.Datenschutzloeschung = true;
        await db.SaveChangesAsync(abbruch);
    }

    private async Task<Freigabe> EinschraenkbarAsync(Guid personId, Freigabe anonymisieren, CancellationToken abbruch) =>
        anonymisieren.Grundcode != "STEUERLICHE_AUFBEWAHRUNG" ? Freigabe.Nein("NICHT_NOETIG", "Einschränken ist nur nötig, solange die Buchführung das Anonymisieren sperrt.")
        : await db.Q<Datenschutzschritt>().AnyAsync(s => s.PersonId == personId && s.Art == Datenschutzart.Eingeschraenkt, abbruch) ? Freigabe.Nein("SCHON_EINGESCHRAENKT", "Die Person ist schon eingeschränkt.")
        : Freigabe.Ja;

    /// <summary>Löscht nach <see cref="Personendaten"/> samt Aufnahmeanträgen; schwärzt nur beim Anonymisieren. Name, Geburtstag und Haushalt regelt der Aufrufer.</summary>
    private async Task LoeschenAsync(Guid personId, bool schwaerzen, CancellationToken abbruch)
    {
        await AntragDienst.AntraegeLoeschenAsync(db, await db.Q<Antragsentscheidung>().Where(x => x.PersonId == personId).Select(x => x.MitgliedsantragId).ToListAsync(abbruch), abbruch);
        foreach (var b in Personendaten.Bereiche.Where(b => b.Umgang == Umgang.Loeschen || (schwaerzen && b.Umgang == Umgang.Schwaerzen)).Where(b => !Personendaten.Kern.Contains(b.Tabelle)))
        {
            var zeilen = await ZeilenAsync(Typen[b.Tabelle], b.Spalte, [personId], true, abbruch);
            if (b.Umgang == Umgang.Loeschen)
            {
                var ids = zeilen.Select(Id).ToList();
                foreach (var (tabelle, spalte) in (b.Mit ?? []).Select(m => (m.Split('.')[0], m.Split('.')[1])))
                {
                    db.RemoveRange(await ZeilenAsync(Typen[tabelle], spalte, ids, true, abbruch));
                }

                db.RemoveRange(zeilen);
            }
            else
            {
                foreach (var spalte in (b.Geschwaerzt ?? []).Select(s => Typen[b.Tabelle].GetProperty(s)!))
                {
                    // null, wo erlaubt (Automatiken erkennen Geschwärztes daran); die Adresse einer Mail im Postausgang bleibt laut Prüfbedingung gesetzt, also leer
                    var pflicht = new NullabilityInfoContext().Create(spalte).WriteState != NullabilityState.Nullable;
                    zeilen.ForEach(z => spalte.SetValue(z, pflicht || z is Domain.Kommunikation.Postausgangseintrag { Weg: Zustellweg.Mail } && spalte.Name == "Adresse" ? string.Empty : null));
                }
            }
        }
    }

    /// <summary>Ersetzt Name, Geburtstag und Anschrift, löscht nach <see cref="Personendaten"/> und schwärzt Bank- und Kontaktangaben. Nicht umkehrbar.</summary>
    public async Task<NaechsteSchritte> AnonymisierenAsync(Guid personId, CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        db.NeuBeginnen();
        var name = (await NamenAsync([personId], abbruch)).GetValueOrDefault(personId, "Die Person");
        (await HindernisAsync(personId, abbruch)).Moeglich.Sicherstellen();
        await AnonymisiertAsync(personId, db.NeuerVorgang("Person anonymisiert", ausfuehrung, zeit), abbruch);
        return NaechsteSchritte.Mit($"{name} ist anonymisiert. Finanzen, Protokolle und Statistik zählen weiter mit, ohne Namen.");
    }

    private async Task AnonymisiertAsync(Guid personId, Vorgang vorgang, CancellationToken abbruch)
    {
        // Auch die Historie der Einträge, die in diesem aufgegangen sind (FA-233): Dort stehen Name und Geburtstag noch einmal
        var ids = await Personenverbleib.MitAufgegangenenAsync(db, personId, abbruch);
        foreach (var id in ids)
        {
            await LoeschenAsync(id, schwaerzen: true, abbruch);
        }

        db.RemoveRange(await db.Q<Personenname>().Where(n => n.PersonId != personId && ids.Contains(n.PersonId)).ToListAsync(abbruch));
        db.RemoveRange(await db.Q<Personenkern>().Where(k => k.PersonId != personId && ids.Contains(k.PersonId)).ToListAsync(abbruch));
        var nummer = await db.Q<Mitgliedsnummer>().Where(m => m.PersonId == personId).Select(m => (int?)m.Nummer).FirstOrDefaultAsync(abbruch);
        var alteNamen = await db.Q<Personenname>().Where(n => n.PersonId == personId).ToListAsync(abbruch);
        if (alteNamen.Count > 0)
        {
            db.RemoveRange(alteNamen);
            db.Add(new Personenname
            {
                PersonId = personId, Vorname = "Anonymisiert", Nachname = nummer is { } nr ? $"Nr. {nr}" : "–", GueltigVon = alteNamen.Min(n => n.GueltigVon),
                ErfasstDurch = vorgang, Erfassungsart = Erfassungsart.Korrektur,
            });
        }

        var alterKern = await db.Q<Personenkern>().Where(k => k.PersonId == personId).ToListAsync(abbruch);
        if (alterKern.Count > 0)
        {
            var letzter = alterKern.Where(k => k.ErsetztDurchId is null).OrderByDescending(k => k.GueltigVon).FirstOrDefault() ?? alterKern[^1];
            db.RemoveRange(alterKern);
            db.Add(new Personenkern
            {
                PersonId = personId, Geburtsdatum = new(letzter.Geburtsdatum.Year, 1, 1), Geschlecht = letzter.Geschlecht,   // Jahrgang bleibt für die Statistik
                GueltigVon = alterKern.Min(k => k.GueltigVon), ErfasstDurch = vorgang, Erfassungsart = Erfassungsart.Korrektur,
            });
        }

        var wohnen = await db.Q<Haushaltsmitgliedschaft>().Where(h => ids.Contains(h.PersonId)).ToListAsync(abbruch);
        db.RemoveRange(wohnen);
        foreach (var haushalt in wohnen.Select(h => h.HaushaltId).Distinct())
        {
            if (!await db.Q<Haushaltsmitgliedschaft>().AnyAsync(h => h.HaushaltId == haushalt && !ids.Contains(h.PersonId), abbruch))
            {
                db.RemoveRange(await db.Q<Anschrift>().Where(a => a.HaushaltId == haushalt).ToListAsync(abbruch));
                db.RemoveRange(await db.Q<Haushalt>().Where(h => h.Id == haushalt).ToListAsync(abbruch));
            }
        }

        var vermerk = new Datenschutzschritt { PersonId = personId, Art = Datenschutzart.Anonymisiert };
        vermerk.Durch(vorgang);
        db.Add(vermerk);
        db.Datenschutzloeschung = true;
        await db.SaveChangesAsync(abbruch);
    }

    /// <summary>Ehemalige Mitglieder, die noch nicht anonymisiert sind, mit dem Grund, wenn es noch nicht geht, und dem Plan der Automatik.</summary>
    public async Task<IReadOnlyList<Ehemalige>> EhemaligeAsync(CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        return await PlanAsync(abbruch);
    }

    private async Task<List<Ehemalige>> PlanAsync(CancellationToken abbruch)
    {
        var heute = Heute;
        var frist = (await VereinsprofilDienst.ProfilAsync(db, heute, abbruch)).Fristen.Ehemalige;
        var schritte = await db.Q<Datenschutzschritt>().Select(a => new { a.PersonId, a.Art, a.Termin, a.Vorgang.Zeitpunkt, a.Vorgang.Grund }).ToListAsync(abbruch);
        var anonym = schritte.Where(s => s.Art == Datenschutzart.Anonymisiert).Select(s => s.PersonId).ToList();
        var ende = (await db.Q<Mitgliedschaft>().Where(m => m.ErsetztDurchId == null && !anonym.Contains(m.PersonId)).Select(m => new { m.PersonId, m.GueltigBis }).ToListAsync(abbruch))
            .GroupBy(m => m.PersonId)
            .Where(g => g.All(m => m.GueltigBis is { } bis && bis <= heute))
            .ToDictionary(g => g.Key, g => g.Max(m => m.GueltigBis!.Value));
        var ids = ende.Keys.ToList();
        var name = await NamenAsync(ids, abbruch);
        var nummern = await db.Q<Mitgliedsnummer>().Where(m => ids.Contains(m.PersonId)).ToDictionaryAsync(m => m.PersonId, m => m.Nummer, abbruch);
        var liste = new List<Ehemalige>();
        foreach (var id in ids)
        {
            var (moeglich, ab) = await HindernisAsync(id, abbruch);
            var meine = schritte.Where(s => s.PersonId == id).OrderBy(s => s.Zeitpunkt).ToList();
            var eingeschraenkt = meine.LastOrDefault(s => s.Art == Datenschutzart.Eingeschraenkt);
            var zurueck = meine.LastOrDefault(s => s.Art == Datenschutzart.Zurueckgestellt);
            // Eine Ankündigung gilt, bis sie zurückgestellt oder durch das Einschränken verbraucht ist
            var ankuendigung = meine.LastOrDefault(s => s.Art == Datenschutzart.Angekuendigt && s.Zeitpunkt > (zurueck?.Zeitpunkt ?? DateTimeOffset.MinValue)
                                                        && s.Zeitpunkt > (eingeschraenkt?.Zeitpunkt ?? DateTimeOffset.MinValue));
            var einschraenkbar = eingeschraenkt is null && moeglich.Grundcode == "STEUERLICHE_AUFBEWAHRUNG";
            Datenschutzart? vorhaben = moeglich.Erlaubt ? Datenschutzart.Anonymisiert : einschraenkbar ? Datenschutzart.Eingeschraenkt : null;
            DateOnly? bis = ankuendigung is null && zurueck?.Termin is { } t && t > heute ? t : null;
            var faellig = ende[id].AddDays(frist);
            DateOnly? geplant = vorhaben is null ? null : ankuendigung?.Termin ?? (bis is { } b && b > faellig ? b : faellig);
            liste.Add(new(id, name.GetValueOrDefault(id, "Unbekannt"), nummern.TryGetValue(id, out var nr) ? nr : null, ende[id], ab, moeglich.Erlaubt ? null : moeglich.Text,
                eingeschraenkt is not null, einschraenkbar, vorhaben, geplant, ankuendigung is not null, bis, bis is null ? null : zurueck!.Grund));
        }

        return [.. liste.OrderBy(e => e.Ausgetreten)];
    }

    /// <summary>
    /// Automatik, täglich (FA-224): kündigt der Geschäftsführung <see cref="Vorlauf"/> Tage vorher an, wen sie nach der Frist „Ehemalige“
    /// anonymisiert oder einschränkt, und führt Angekündigtes am Tag aus. Zurückgestellte ruhen bis zur Wiedervorlage und werden danach neu
    /// angekündigt. Liefert die Zahl der Ankündigungen und Ausführungen.
    /// </summary>
    public async Task<int> AutomatikAsync(CancellationToken abbruch = default)
    {
        var heute = Heute;
        var plan = await PlanAsync(abbruch);
        var neu = plan.Where(e => e.Vorhaben is not null && !e.Angekuendigt && e.ZurueckgestelltBis is null && e.Geplant!.Value.AddDays(-Vorlauf) <= heute).ToList();
        if (neu.Count > 0)
        {
            var frist = (await VereinsprofilDienst.ProfilAsync(db, heute, abbruch)).Fristen.Ehemalige;
            var vorgang = db.AutomatikVorgang("Anonymisierung angekündigt", $"{frist} Tage nach dem Austritt, {Vorlauf} Tage Vorlauf", zeit);
            var zeilen = new List<string>();
            foreach (var e in neu)
            {
                var termin = e.Geplant!.Value > heute.AddDays(Vorlauf) ? e.Geplant.Value : heute.AddDays(Vorlauf);
                var schritt = new Datenschutzschritt { PersonId = e.PersonId, Art = Datenschutzart.Angekuendigt, Termin = termin };
                schritt.Durch(vorgang);
                db.Add(schritt);
                zeilen.Add($"- {e.Name}{(e.Nummer is { } n ? $" (Nr. {n})" : "")}, ausgetreten {e.Ausgetreten:dd.MM.yyyy}: {(e.Vorhaben == Datenschutzart.Anonymisiert ? "anonymisieren" : "einschränken")} am {termin:dd.MM.yyyy}");
            }

            await LeitungBenachrichtigenAsync(vorgang, $"Datenschutz: {zeilen.Count} ehemalige Mitglieder werden anonymisiert",
                $"In {Vorlauf} Tagen anonymisiert VereinPerfekt diese ehemaligen Mitglieder bzw. schränkt sie ein:\n\n{string.Join("\n", zeilen)}\n\n"
                + "Wer bleiben soll (z. B. Ehrenmitglied, offene Sache), lässt sich unter Verwaltung → Datenschutz mit Grund zurückstellen.", abbruch);
            await db.SaveChangesAsync(abbruch);
        }

        var faellig = plan.Where(e => e.Vorhaben is not null && e.Angekuendigt && e.Geplant <= heute).ToList();
        foreach (var e in faellig)
        {
            db.NeuBeginnen();
            var regel = $"angekündigt für {e.Geplant:dd.MM.yyyy}";
            if (e.Vorhaben == Datenschutzart.Anonymisiert)
            {
                await AnonymisiertAsync(e.PersonId, db.AutomatikVorgang("Person anonymisiert", regel, zeit), abbruch);
            }
            else
            {
                await EingeschraenktAsync(e.PersonId, db.AutomatikVorgang("Person eingeschränkt", regel, zeit), abbruch);
            }
        }

        return neu.Count + faellig.Count;
    }

    /// <summary>Wer in den letzten zwölf Monaten Personendaten ausgegeben hat (Listen, Dateien, Kader), neueste zuerst.</summary>
    public async Task<IReadOnlyList<Datenausgabe>> AusgabenAsync(CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var seit = zeit.GetUtcNow().AddYears(-1);
        var liste = await db.Q<Vorgang>().AsNoTracking().Where(v => v.Art == Ausgabeprotokoll.Art && v.Zeitpunkt >= seit).OrderByDescending(v => v.Zeitpunkt)
            .Select(v => new { v.Id, v.Zeitpunkt, v.HandelndePersonId, v.Grund }).ToListAsync(abbruch);
        var namen = await NamenAsync([.. liste.Select(v => v.HandelndePersonId).OfType<Guid>().Distinct()], abbruch);
        return [.. liste.Select(v => new Datenausgabe(v.Id, v.Zeitpunkt, v.HandelndePersonId is { } p ? namen.GetValueOrDefault(p, "Unbekannt") : "Automatik", v.Grund ?? ""))];
    }

    /// <summary>Stellt die Automatik für eine Person bis zur Wiedervorlage zurück; der Grund steht im Protokoll.</summary>
    public async Task<NaechsteSchritte> ZurueckstellenAsync(Guid personId, DateOnly bis, string grund, CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        if (string.IsNullOrWhiteSpace(grund))
        {
            throw new FachlicherFehler("GRUND_FEHLT", "Bitte einen Grund angeben, z. B. „Ehrenmitgliedschaft wird vorbereitet“.");
        }

        if (bis <= Heute)
        {
            throw new FachlicherFehler("DATUM_VORBEI", "Die Wiedervorlage muss in der Zukunft liegen.");
        }

        var schritt = new Datenschutzschritt { PersonId = personId, Art = Datenschutzart.Zurueckgestellt, Termin = bis };
        schritt.Durch(db.NeuerVorgang("Anonymisierung zurückgestellt", ausfuehrung, zeit, grund.Trim()));
        db.Add(schritt);
        await db.SaveChangesAsync(abbruch);
        var name = (await NamenAsync([personId], abbruch)).GetValueOrDefault(personId, "Die Person");
        return NaechsteSchritte.Mit($"{name} ist bis {bis:dd.MM.yyyy} zurückgestellt; danach kündigt die Automatik neu an.");
    }

    /// <summary>Mail an die Geschäftsführung, ohne sie an den Vorstand.</summary>
    internal async Task LeitungBenachrichtigenAsync(Vorgang vorgang, string betreff, string text, CancellationToken abbruch)
    {
        var funktionen = await db.Gueltig<Funktion>(Heute).Where(f => f.Rolle == Rolle.Geschaeftsfuehrung || f.Rolle == Rolle.Vorstand).Select(f => new { f.PersonId, f.Rolle }).ToListAsync(abbruch);
        var an = funktionen.Any(f => f.Rolle == Rolle.Geschaeftsfuehrung) ? funktionen.Where(f => f.Rolle == Rolle.Geschaeftsfuehrung) : funktionen;
        var adressen = await postausgang.MailadressenAsync([.. an.Select(f => f.PersonId).Distinct()], abbruch);
        foreach (var (person, adresse) in adressen)
        {
            postausgang.Einstellen(vorgang, person, Zustellweg.Mail, adresse, betreff, text, "Datenschutz");
        }
    }

    private async Task<(Freigabe Moeglich, DateOnly? Ab)> HindernisAsync(Guid personId, CancellationToken abbruch)
    {
        var heute = Heute;
        if (await db.Q<Datenschutzschritt>().AnyAsync(a => a.PersonId == personId && a.Art == Datenschutzart.Anonymisiert, abbruch))
        {
            return (Freigabe.Nein("SCHON_ANONYM", "Die Person ist schon anonymisiert."), null);
        }

        if (await db.Q<Mitgliedschaft>().AnyAsync(m => m.PersonId == personId && m.ErsetztDurchId == null && (m.GueltigBis == null || m.GueltigBis > heute), abbruch))
        {
            return (Freigabe.Nein("NOCH_MITGLIED", "Sie ist noch Mitglied; zuerst den Austritt erfassen."), null);
        }

        if (await db.Gueltig<Funktion>(heute).AnyAsync(f => f.PersonId == personId, abbruch))
        {
            return (Freigabe.Nein("HAT_FUNKTION", "Sie hat noch eine Funktion im Verein."), null);
        }

        var kinder = await db.Q<Sorgebeziehung>().Where(s => s.PersonId == personId).Select(s => s.KindId).ToListAsync(abbruch);
        if (kinder.Count > 0 && await db.Q<Mitgliedschaft>().AnyAsync(m => kinder.Contains(m.PersonId) && m.ErsetztDurchId == null && (m.GueltigBis == null || m.GueltigBis > heute), abbruch))
        {
            return (Freigabe.Nein("ELTERNTEIL", "Sie ist Elternteil eines Kindes, das noch Mitglied ist."), null);
        }

        var ids = await Personenverbleib.MitAufgegangenenAsync(db, personId, abbruch);
        var faellig = await db.Q<Forderung>().Where(f => f.ZahlerPersonId != null && ids.Contains(f.ZahlerPersonId.Value)).Select(f => (DateOnly?)f.Faellig).MaxAsync(abbruch);
        var posten = await (from p in db.Q<Forderungsposition>() join f in db.Q<Forderung>() on p.ForderungId equals f.Id where p.PersonId != null && ids.Contains(p.PersonId.Value) select (DateOnly?)f.Faellig).MaxAsync(abbruch);
        var spende = await (from s in db.Q<Spende>() join b in db.Q<Buchung>() on s.BuchungId equals b.Id where s.SpenderPersonId != null && ids.Contains(s.SpenderPersonId.Value) select (DateOnly?)b.Tag).MaxAsync(abbruch);
        var sachspende = await db.Q<Sachspende>().Where(s => s.SpenderPersonId != null && ids.Contains(s.SpenderPersonId.Value)).Select(s => (DateOnly?)s.Tag).MaxAsync(abbruch);
        var abrechnung = await db.Q<Verguetungsabrechnung>().Where(v => ids.Contains(v.PersonId)).Select(v => (DateOnly?)v.Monat).MaxAsync(abbruch);
        var auslage = await db.Q<Auslage>().Where(a => ids.Contains(a.PersonId)).Select(a => (DateOnly?)a.Tag).MaxAsync(abbruch);
        if (new[] { faellig, posten, spende, sachspende, abrechnung, auslage }.Max() is { } letzte && new DateOnly(letzte.Year + SteuerlicheJahre + 1, 1, 1) is var ab && ab > heute)
        {
            return (Freigabe.Nein("STEUERLICHE_AUFBEWAHRUNG", $"Buchführung und Belege müssen bis {ab.AddDays(-1):dd.MM.yyyy} bleiben (§ 147 AO, ⚑ prüfen)."), ab);
        }

        return (Freigabe.Ja, null);
    }

    // ---- Lesen über die Liste ----

    private Task<List<object>> ZeilenAsync(Type typ, string spalte, IReadOnlyCollection<Guid> ids, bool verfolgen, CancellationToken abbruch) =>
        ids.Count == 0 ? Task.FromResult(new List<object>()) : (Task<List<object>>)Lader.MakeGenericMethod(typ).Invoke(null, [db, spalte, ids, verfolgen, abbruch])!;

    private static async Task<List<object>> LadenAsync<T>(Datenbank db, string spalte, IReadOnlyCollection<Guid> ids, bool verfolgen, CancellationToken abbruch) where T : class
    {
        var q = verfolgen ? db.Set<T>() : db.Set<T>().AsNoTracking();
        if (typeof(T).GetProperty(spalte)!.PropertyType == typeof(Guid?))
        {
            var liste = ids.Select(i => (Guid?)i).ToList();
            q = q.Where(e => liste.Contains(EF.Property<Guid?>(e, spalte)));
        }
        else
        {
            var liste = ids.ToList();
            q = q.Where(e => liste.Contains(EF.Property<Guid>(e, spalte)));
        }

        return [.. (await q.ToListAsync(abbruch)).Cast<object>()];
    }

    private static Guid Id(object zeile) => (Guid)zeile.GetType().GetProperty("Id")!.GetValue(zeile)!;

    private async Task<Auskunftsabschnitt> AbschnittAsync(string ueberschrift, Type typ, string spalte, List<object> zeilen, bool nurVerwaltung, CancellationToken abbruch)
    {
        var spalten = typ.GetProperties()
            .Where(p => p.CanWrite && p.SetMethod!.IsPublic && p.Name != "Id" && p.Name != spalte && !p.Name.EndsWith("DurchId", StringComparison.Ordinal) && !Personendaten.Verborgen.Contains(p.Name))
            .Where(p => Einfach(p.PropertyType) && (!IstId(p) || Ziel(typ, p) is { } z && Lesbar(z)))
            .ToList();
        var geheim = typ.GetProperty("Geheimtext") is not null && typ.GetProperty("Bindung") is not null;
        var kopf = spalten.Select(p => Beschriftung(IstId(p) ? p.Name[..^2] : p.Name)).Concat(geheim ? ["Angabe"] : []).ToList();
        var ergebnis = new List<IReadOnlyList<string>>();
        foreach (var zeile in zeilen)
        {
            var werte = new List<string>();
            foreach (var p in spalten)
            {
                werte.Add(IstId(p) ? p.GetValue(zeile) is Guid g ? await NameAsync(Ziel(typ, p)!, g, abbruch) : "" : Text(p.GetValue(zeile), p.Name));
            }

            if (geheim)
            {
                werte.Add(Entschluesselt(zeile));
            }

            ergebnis.Add(werte);
        }

        var voll = Enumerable.Range(0, kopf.Count).Where(i => ergebnis.Any(z => z[i].Length > 0)).ToList();   // leere Spalten (Rufname, Gültig bis …) weglassen
        if (voll.Count == 0)   // nur technische Werte: trotzdem sagen, dass es Einträge gibt
        {
            return new(ueberschrift, ["Einträge"], [[ergebnis.Count.ToString(CultureInfo.InvariantCulture)]], nurVerwaltung);
        }

        return new(ueberschrift, [.. voll.Select(i => kopf[i])], [.. ergebnis.Select(z => (IReadOnlyList<string>)[.. voll.Select(i => z[i])])], nurVerwaltung);
    }

    private string Entschluesselt(object zeile)
    {
        var t = zeile.GetType();
        try
        {
            return feldschutz.Entschluesseln((string)t.GetProperty("Geheimtext")!.GetValue(zeile)!, (string)t.GetProperty("Bindung")!.GetValue(zeile)!);
        }
        catch (FachlicherFehler)
        {
            return "(verschlüsselt, Schlüssel fehlt)";
        }
    }

    private static bool IstId(PropertyInfo p) => (p.PropertyType == typeof(Guid) || p.PropertyType == typeof(Guid?)) && p.Name.EndsWith("Id", StringComparison.Ordinal);

    private static Type? Ziel(Type typ, PropertyInfo p) => Fremdschluessel.Ziel(typ, p.Name);

    private static bool Einfach(Type t)
    {
        var u = Nullable.GetUnderlyingType(t) ?? t;
        return u.IsEnum || u == typeof(string) || u == typeof(int) || u == typeof(long) || u == typeof(decimal) || u == typeof(bool) || u == typeof(DateOnly)
               || u == typeof(DateTimeOffset) || u == typeof(TimeOnly) || u == typeof(Guid);
    }

    /// <summary>Hat das Ziel einen lesbaren Namen: eigene Spalte oder eine Version mit Name (Einheit → Einheitsangaben)?</summary>
    private static bool Lesbar(Type ziel) => ziel == typeof(Person) || ziel == typeof(Domain.Versammlungen.Stimmurne) || NamensSpalte(ziel) is not null || Namensversion(ziel) is not null;

    private static PropertyInfo? NamensSpalte(Type t) => new[] { "Name", "Bezeichnung", "Titel", "Wortlaut" }.Select(t.GetProperty).FirstOrDefault(p => p?.PropertyType == typeof(string) && p.CanWrite);

    private static (Type Typ, string Schluessel)? Namensversion(Type ziel) =>
        Datenbank.Entitaetstypen.Where(t => typeof(BitemporaleVersion).IsAssignableFrom(t) && t.GetProperty(ziel.Name + "Id") is not null && NamensSpalte(t) is not null)
            .Select(t => ((Type, string)?)(t, ziel.Name + "Id")).FirstOrDefault();

    private async Task<string> NameAsync(Type ziel, Guid id, CancellationToken abbruch)
    {
        if (namen.TryGetValue((ziel, id), out var bekannt))
        {
            return bekannt;
        }

        string text;
        if (ziel == typeof(Person))
        {
            text = (await NamenAsync([id], abbruch)).GetValueOrDefault(id, "");
        }
        else if (ziel == typeof(Domain.Versammlungen.Stimmurne))
        {
            text = await db.Q<Domain.Versammlungen.Stimmurne>().Where(u => u.Id == id).Select(u => u.AbstimmungId != null
                ? db.Q<Domain.Versammlungen.Abstimmung>().Where(a => a.Id == u.AbstimmungId).Select(a => a.Text).First()
                : db.Q<Domain.Umfragen.Umfrage>().Where(a => a.Id == u.UmfrageId).Select(a => a.Titel).First()).FirstOrDefaultAsync(abbruch) ?? "";
        }
        else if (NamensSpalte(ziel) is { } spalte)
        {
            text = (await ZeilenAsync(ziel, "Id", [id], false, abbruch)).Select(z => (string?)spalte.GetValue(z)).FirstOrDefault() ?? "";
        }
        else
        {
            var (typ, schluessel) = Namensversion(ziel)!.Value;
            var version = (await ZeilenAsync(typ, schluessel, [id], false, abbruch)).Cast<BitemporaleVersion>().Where(v => v.ErsetztDurchId is null)
                .OrderByDescending(v => v.GiltAm(Heute)).ThenByDescending(v => v.GueltigVon).FirstOrDefault();
            text = version is null ? "" : (string?)NamensSpalte(typ)!.GetValue(version) ?? "";
        }

        namen[(ziel, id)] = text;
        return text;
    }

    private async Task<Dictionary<Guid, string>> NamenAsync(IReadOnlyCollection<Guid> personen, CancellationToken abbruch) =>
        (await db.Gueltig<Personenname>(Heute).Where(n => personen.Contains(n.PersonId)).ToListAsync(abbruch))
        .Concat(await db.Q<Personenname>().Where(n => personen.Contains(n.PersonId) && n.ErsetztDurchId == null).OrderByDescending(n => n.GueltigVon).ToListAsync(abbruch))
        .GroupBy(n => n.PersonId).ToDictionary(g => g.Key, g => g.First().Anzeigename);

    // ---- Darstellung ----

    private static readonly CultureInfo Deutsch = CultureInfo.GetCultureInfo("de-DE");

    private static string Zeitpunkt(DateTimeOffset z) => Vereinszeit.Lokal(z).ToString("dd.MM.yyyy HH:mm", Deutsch);

    private static string Text(object? wert, string spalte) => wert switch
    {
        null => "",
        string s => s,
        bool b => b ? "ja" : "nein",
        DateOnly d => d.ToString("dd.MM.yyyy", Deutsch),
        DateTimeOffset z => Zeitpunkt(z),
        TimeOnly t => t.ToString("HH:mm", Deutsch),
        Enum e => Anzeige.Text(e),
        int or long when spalte.EndsWith("Cent", StringComparison.Ordinal) => Geld.Text(Convert.ToInt64(wert, Deutsch)),
        IFormattable f => f.ToString(null, Deutsch),
        _ => wert.ToString() ?? "",
    };

    private static readonly (string Von, string Nach)[] Umlaute =
    [
        ("Gueltig", "Gültig"), ("Rueck", "Rück"), ("Faellig", "Fällig"), ("Aender", "Änder"), ("Bestaetig", "Bestätig"), ("Ueber", "Über"), ("Verguetung", "Vergütung"),
        ("Taetigkeit", "Tätigkeit"), ("Ermaessigung", "Ermäßigung"), ("Plaetze", "Plätze"), ("Geraet", "Gerät"), ("Strasse", "Straße"), ("Fuer", "Für"), ("Erklaer", "Erklär"),
        ("Pruef", "Prüf"), ("Schluessel", "Schlüssel"), ("Unterschrieben", "Unterschrieben"), ("Abgeschlossen", "Abgeschlossen"), ("Groesse", "Größe"), ("Waehr", "Währ"),
        ("Befugnis", "Befugnis"), ("Begruendung", "Begründung"), ("Gefuehrt", "Geführt"), ("Uebung", "Übung"), ("Hoehe", "Höhe"), ("Gebuehr", "Gebühr"), ("Kuendig", "Kündig"),
    ];

    /// <summary>Spaltenname lesbar: „RueckgabeBis“ → „Rückgabe bis“, „KautionCent“ → „Kaution“.</summary>
    internal static string Beschriftung(string name)
    {
        if (name.EndsWith("Cent", StringComparison.Ordinal) && name.Length > 4)
        {
            name = name[..^4];
        }

        var woerter = Woerter().Split(name).Where(w => w.Length > 0).ToList();
        var text = string.Join(' ', woerter.Select((w, i) => i == 0 ? w : w.ToLower(Deutsch)));
        foreach (var (von, nach) in Umlaute)
        {
            text = text.Replace(von, nach, StringComparison.Ordinal).Replace(von.ToLower(Deutsch), nach.ToLower(Deutsch), StringComparison.Ordinal);
        }

        return text;
    }

    private static string Dateiname(string name) => string.Concat(Suchtext.Normalisieren(name).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w + "-")).TrimEnd('-');

    [GeneratedRegex("(?<=[a-zäöüß])(?=[A-ZÄÖÜ])")]
    private static partial Regex Woerter();
}
