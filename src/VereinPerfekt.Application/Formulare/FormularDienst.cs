using System.Security.Cryptography;
using CorePerfect.Abstimmungen;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Application.Umfragen;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Formulare;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Versammlungen;

namespace VereinPerfekt.Application.Formulare;

/// <param name="Kreis">Einheit, deren Leitung auswertet.</param>
public sealed record Formularentwurf(Guid Kreis, string Titel, string? Bemerkung, DateOnly Frist, Formularkreis Wer, IReadOnlyList<Formularfrage> Fragen);

/// <param name="Fehlt">Die eigene Antwort oder die für ein Kind steht noch aus.</param>
public sealed record Formularzeile(Guid Id, string Titel, string Kreis, DateOnly Frist, bool Beendet, bool Oeffentlich, bool Fehlt, int Antworten);

/// <param name="Werte">Gespeicherte Angaben je Frage.</param>
public sealed record Formularperson(Guid Id, string Name, bool Ich, bool Beantwortet, IReadOnlyDictionary<Guid, string> Werte);

/// <param name="Name">Leer, wenn die Antwort über die öffentliche Seite kam.</param>
public sealed record Formulareingang(Guid Id, string? Name, DateTimeOffset Wann, IReadOnlyDictionary<Guid, string> Werte);

/// <param name="Personen">Für wen ich antworten darf.</param>
/// <param name="OhneZugang">Für wen die Leitung einträgt, weil weder die Person noch ihre Eltern die App nutzen.</param>
/// <param name="Eingang">Nur für die Leitung.</param>
/// <param name="Offen">Wer aus der Gruppe noch nicht geantwortet hat; nur für die Leitung.</param>
public sealed record Formularansicht(Formularzeile Kopf, Guid EinheitId, Formularkreis Wer, string? Bemerkung, string? Code, IReadOnlyList<Formularfrage> Fragen, IReadOnlyList<Formularperson> Personen,
    IReadOnlyList<Formularperson> OhneZugang, IReadOnlyList<Formulareingang> Eingang, IReadOnlyList<string> Offen, bool Leiten);

public sealed record Formularseite(string Verein, string Titel, string? Bemerkung, DateOnly Frist, bool Offen, IReadOnlyList<Formularfrage> Fragen, int LoeschfristTage);

/// <summary>
/// Freie Formulare (FA-408). Rechte wie bei Umfragen: Fragen darf, wer in der Einheit für die anderen handelt; antworten jedes Mitglied der Einheit, für Kinder auch die Eltern.
/// Antworten mit Namen sieht nur die Leitung. Öffentlich gestellte Formulare nehmen auch Antworten ohne Anmeldung an; den Bot-Schutz prüft die Schnittstelle davor.
/// </summary>
public sealed class FormularDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, Postausgang postausgang)
{
    private const string Anlass = "Formular";

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    private Guid Ich => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    private static FachlicherFehler Unbekannt() => new("UNBEKANNT", "Dieses Formular gibt es nicht (mehr), oder es richtet sich nicht an Sie.", abhilfe: new("Formulare", "formulare"));

    private static HashSet<Guid> Gefragt(UmfrageDienst.Gefragte gefragte, Formular f) => f.Kreis == Formularkreis.NurLink ? [] : gefragte.In(f.EinheitId);

    // ---- Ansehen ----

    public async Task<(IReadOnlyList<Formularzeile> Zeilen, IReadOnlyList<Umfragekreis> Kreise)> ListeAsync(CancellationToken abbruch = default)
    {
        var gefragte = await UmfrageDienst.GefragteAsync(db, Heute, abbruch);
        var leitet = await Versammlungsrechte.HandelndAsync(db, Ich, Heute, abbruch);
        var fuer = await UmfrageDienst.FuerAsync(db, Ich, Heute, abbruch);
        var sichtbar = (await db.Q<Formular>().AsNoTracking().Where(f => f.BeendetDurchId == null).ToListAsync(abbruch)).Where(f => UmfrageDienst.Leitet(leitet, f.EinheitId) || Gefragt(gefragte, f).Overlaps(fuer)).ToList();
        var ids = sichtbar.Select(f => f.Id).ToList();
        var antworten = (await db.Q<Formularantwort>().Where(a => ids.Contains(a.FormularId)).Select(a => new { a.FormularId, a.PersonId }).ToListAsync(abbruch)).ToLookup(a => a.FormularId, a => a.PersonId);
        return (sichtbar.Select(f => Zeile(f, gefragte, fuer, [.. antworten[f.Id]])).OrderBy(z => z.Beendet).ThenByDescending(z => z.Fehlt).ThenBy(z => z.Beendet ? -z.Frist.DayNumber : z.Frist.DayNumber).ToList(),
            gefragte.Einheiten.Values.Where(e => UmfrageDienst.Leitet(leitet, e.EinheitId)).Select(e => new Umfragekreis(e.EinheitId, e.Name, gefragte.In(e.EinheitId).Count)).OrderBy(k => k.Name, StringComparer.CurrentCulture).ToList());
    }

    private Formularzeile Zeile(Formular f, UmfrageDienst.Gefragte gefragte, List<Guid> fuer, IReadOnlyCollection<Guid?> da)
    {
        var laeuft = f.Laeuft(Heute);
        return new(f.Id, f.Titel, gefragte.Einheiten.GetValueOrDefault(f.EinheitId)?.Name ?? "aufgelöste Gruppe", f.Frist, !laeuft, f.Code is not null,
            laeuft && fuer.Any(p => Gefragt(gefragte, f).Contains(p) && !da.Contains(p)), da.Count);
    }

    public async Task<Formularansicht> AnsichtAsync(Guid id, CancellationToken abbruch = default)
    {
        var (f, gefragte, fuer, leiten) = await LadenAsync(id, abbruch);
        var fragen = await FragenAsync(id, abbruch);
        var antworten = await db.Q<Formularantwort>().AsNoTracking().Include(a => a.AngelegtDurch).Include(a => a.GeaendertDurch).Where(a => a.FormularId == id && (leiten || (a.PersonId != null && fuer.Contains(a.PersonId.Value)))).ToListAsync(abbruch);
        var ids = antworten.Select(a => a.Id).ToList();
        var werte = (await db.Q<Formularwert>().AsNoTracking().Where(w => ids.Contains(w.FormularantwortId)).ToListAsync(abbruch)).ToLookup(w => w.FormularantwortId);
        var kreis = Gefragt(gefragte, f);
        var jePerson = antworten.Where(a => a.PersonId is not null).ToDictionary(a => a.PersonId!.Value);
        var offen = leiten && f.Laeuft(Heute) ? kreis.Where(p => !jePerson.ContainsKey(p)).ToList() : [];
        var ohne = leiten && f.Laeuft(Heute) ? await UmfrageDienst.OhneZugangAsync(db, Heute, kreis, abbruch) : [];
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, fuer.Concat(jePerson.Keys).Concat(offen).Concat(ohne).Distinct().ToList(), abbruch);
        Dictionary<Guid, string> Werte(Formularantwort a) => werte[a.Id].ToDictionary(w => w.FormularfeldId, w => w.Wert);
        Formularperson Person(Guid p) => new(p, namen.GetValueOrDefault(p, "?"), p == Ich, jePerson.ContainsKey(p), jePerson.TryGetValue(p, out var a) ? Werte(a) : []);
        var zahl = await db.Q<Formularantwort>().Where(a => a.FormularId == id).Select(a => a.PersonId).ToListAsync(abbruch);
        return new(Zeile(f, gefragte, fuer, zahl), f.EinheitId, f.Kreis, f.Bemerkung, f.Code, fragen, fuer.Where(kreis.Contains).Select(Person).ToList(),
            ohne.Where(p => !fuer.Contains(p)).Select(Person).OrderBy(p => p.Name, StringComparer.CurrentCulture).ToList(),
            !leiten ? [] : antworten.Select(a => new Formulareingang(a.Id, a.PersonId is { } p ? namen.GetValueOrDefault(p, "?") : null, (a.GeaendertDurch ?? a.AngelegtDurch).Zeitpunkt, Werte(a))).OrderBy(e => e.Name is null).ThenBy(e => e.Name, StringComparer.CurrentCulture).ThenBy(e => e.Wann).ToList(),
            offen.Select(p => namen.GetValueOrDefault(p, "?")).Order(StringComparer.CurrentCulture).ToList(), leiten);
    }

    private async Task<IReadOnlyList<Formularfrage>> FragenAsync(Guid id, CancellationToken abbruch) =>
        (await db.Q<Formularfeld>().AsNoTracking().Where(f => f.FormularId == id).OrderBy(f => f.Reihenfolge).ToListAsync(abbruch)).ConvertAll(f => new Formularfrage(f.Id, f.Bezeichnung, f.Art, f.Pflicht, f.Auswahl?.Split('\n') ?? []));

    private async Task<(Formular F, UmfrageDienst.Gefragte Gefragte, List<Guid> Fuer, bool Leiten)> LadenAsync(Guid id, CancellationToken abbruch)
    {
        var f = await db.Q<Formular>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw Unbekannt();
        var gefragte = await UmfrageDienst.GefragteAsync(db, Heute, abbruch);
        var fuer = await UmfrageDienst.FuerAsync(db, Ich, Heute, abbruch);
        var leiten = UmfrageDienst.Leitet(await Versammlungsrechte.HandelndAsync(db, Ich, Heute, abbruch), f.EinheitId);
        return leiten || Gefragt(gefragte, f).Overlaps(fuer) ? (f, gefragte, fuer, leiten) : throw Unbekannt();
    }

    private async Task<Formular> ZumLeitenAsync(Guid id, CancellationToken abbruch)
    {
        var (f, _, _, leiten) = await LadenAsync(id, abbruch);
        return leiten ? f : throw KeineBefugnis();
    }

    private static FachlicherFehler KeineBefugnis() => new("KEINE_BEFUGNIS", "Formulare anlegen und auswerten darf die Leitung, in einem Gremium jedes Mitglied; Vorstand und Geschäftsführung überall.", "Leitung, Vorstand, Geschäftsführung");

    // ---- Anlegen und ändern ----

    private Formularentwurf Pruefen(Formularentwurf e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var (titel, bemerkung) = (e.Titel?.Trim() ?? "", string.IsNullOrWhiteSpace(e.Bemerkung) ? null : e.Bemerkung.ReplaceLineEndings("\n").Trim());
        if (titel.Length is 0 or > Umfrageregeln.HoechstlaengeTitel || bemerkung?.Length > Formularregeln.HoechstlaengeBemerkung)
        {
            throw new FachlicherFehler("TITEL_FEHLT", "Bitte einen Titel angeben.");
        }

        return e.Frist < Heute || e.Frist > Heute.AddDays(Umfrageregeln.HoechstensTage) ? throw new FachlicherFehler("FRIST_UNGUELTIG", "Die Frist liegt zwischen heute und in einem Jahr.")
            : e with { Titel = titel, Bemerkung = bemerkung, Fragen = Formularregeln.Pruefen(e.Fragen) };
    }

    /// <summary>Legt an und fragt die Gruppe per Mail und Mitteilung.</summary>
    public async Task<Ergebnis<Guid>> AnlegenAsync(Formularentwurf entwurf, CancellationToken abbruch = default)
    {
        var e = Pruefen(entwurf);
        if (!UmfrageDienst.Leitet(await Versammlungsrechte.HandelndAsync(db, Ich, Heute, abbruch), e.Kreis))
        {
            throw KeineBefugnis();
        }

        var gefragte = await UmfrageDienst.GefragteAsync(db, Heute, abbruch);
        var kreis = e.Wer == Formularkreis.NurLink ? [] : gefragte.In(e.Kreis);
        if (kreis.Count == 0 && e.Wer == Formularkreis.Mitglieder)
        {
            throw new FachlicherFehler("NIEMAND_GEFRAGT", "In dieser Gruppe ist niemand, der antworten könnte.");
        }

        var vorgang = db.NeuerVorgang("Formular angelegt", ausfuehrung, zeit);
        var f = new Formular { EinheitId = e.Kreis, Titel = e.Titel, Bemerkung = e.Bemerkung, Frist = e.Frist, Kreis = e.Wer, Code = e.Wer == Formularkreis.Mitglieder ? null : NeuerCode() };
        f.AngelegtVon(vorgang);
        db.Add(f);
        FelderAnlegen(f.Id, e.Fragen, vorgang);
        var name = gefragte.Einheiten[e.Kreis].Name;
        var an = (await PostAnAsync(kreis, abbruch)).Where(p => p != Ich).ToList();
        foreach (var (person, mail) in await postausgang.MailadressenAsync(an, abbruch))
        {
            postausgang.Einstellen(vorgang, person, Zustellweg.Mail, mail, $"{name}: {e.Titel}",
                $"Hallo,\n\n{name} bittet um Ihre Angaben: {e.Titel}{(e.Bemerkung is { } b ? $"\n\n{b}" : "")}\n\nBitte bis {e.Frist:dd.MM.yyyy} ausfüllen (formulare/{f.Id}).", Anlass);
        }

        await postausgang.PushEinstellenAsync(vorgang, an, "Neues Formular", $"{name}: bitte bis {e.Frist:dd.MM.} ausfüllen.", $"formulare/{f.Id}", Anlass, abbruch);
        await db.SaveChangesAsync(abbruch);
        return new(f.Id, NaechsteSchritte.Mit(kreis.Count switch { 0 => "Das Formular ist offen.", 1 => "Das Formular ist offen. Eine Person ist gefragt.", var n => $"Das Formular ist offen. {n} Personen sind gefragt." }));
    }

    /// <summary>Volljährige selbst, bei Kindern die Eltern.</summary>
    private async Task<List<Guid>> PostAnAsync(IReadOnlyCollection<Guid> kreis, CancellationToken abbruch) =>
        (await Versammlungsrechte.EmpfaengerAsync(db, kreis.Select(p => new Teilnahmeberechtigt(p, Anlass)).ToList(), Heute, abbruch)).Select(x => x.Person).Distinct().ToList();

    private void FelderAnlegen(Guid id, IReadOnlyList<Formularfrage> fragen, Vorgang vorgang)
    {
        foreach (var (reihe, x) in fragen.Index())
        {
            var feld = new Formularfeld { FormularId = id, Reihenfolge = reihe + 1, Bezeichnung = x.Bezeichnung, Art = x.Art, Pflicht = x.Pflicht, Auswahl = x.Auswahl.Count > 0 ? string.Join('\n', x.Auswahl) : null };
            feld.AngelegtVon(vorgang);
            db.Add(feld);
        }
    }

    private static string NeuerCode() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));

    /// <summary>Titel, Text, Frist und Öffentlichkeit jederzeit; Fragen nur, solange niemand geantwortet hat.</summary>
    public async Task<NaechsteSchritte> AendernAsync(Guid id, Formularentwurf entwurf, CancellationToken abbruch = default)
    {
        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.SperrenAsync(Sperre(id), abbruch);
        var f = await ZumLeitenAsync(id, abbruch);
        var e = Pruefen(entwurf);
        var vorgang = db.NeuerVorgang("Formular geändert", ausfuehrung, zeit);
        var bisher = await FragenAsync(id, abbruch);
        if (!bisher.Select(Kern).SequenceEqual(e.Fragen.Select(Kern)))
        {
            if (await db.Q<Formularantwort>().AnyAsync(a => a.FormularId == id, abbruch))
            {
                throw new FachlicherFehler("SCHON_BEANTWORTET", "Es gibt schon Antworten. Die Fragen bleiben deshalb, wie sie sind; Titel, Text und Frist lassen sich ändern.");
            }

            await db.Q<Formularfeld>().Where(x => x.FormularId == id).ExecuteDeleteAsync(abbruch);
            FelderAnlegen(id, e.Fragen, vorgang);
        }

        (f.Titel, f.Bemerkung, f.Frist, f.Kreis, f.Code) = (e.Titel, e.Bemerkung, e.Frist, e.Wer, e.Wer == Formularkreis.Mitglieder ? null : f.Code ?? NeuerCode());
        (f.GeschlossenDurch, f.GeschlossenDurchId, f.ErinnertDurch, f.ErinnertDurchId) = (null, null, null, null);   // eine neue Frist öffnet es wieder
        f.GeaendertVon(vorgang);
        await db.SaveChangesAsync(abbruch);
        await AbschliessenAsync(transaktion, abbruch);
        return NaechsteSchritte.Mit("Das Formular ist geändert.");

        static (string, Feldart, bool, string) Kern(Formularfrage x) => (x.Bezeichnung, x.Art, x.Pflicht, string.Join('\n', x.Auswahl));
    }

    public async Task<NaechsteSchritte> BeendenAsync(Guid id, CancellationToken abbruch = default)
    {
        var f = await ZumLeitenAsync(id, abbruch);
        if (!f.Laeuft(Heute))
        {
            throw Beendet();
        }

        var vorgang = db.NeuerVorgang("Formular geschlossen", ausfuehrung, zeit);
        (f.GeschlossenDurch, f.GeschlossenDurchId) = (vorgang, vorgang.Id);
        f.GeaendertVon(vorgang);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Das Formular ist geschlossen. Mit einer neuen Frist öffnen Sie es wieder.");
    }

    public async Task<NaechsteSchritte> EntfernenAsync(Guid id, CancellationToken abbruch = default)
    {
        var f = await ZumLeitenAsync(id, abbruch);
        f.BeendetVon(db.NeuerVorgang("Formular entfernt", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"„{f.Titel}“ ist entfernt.", new Folgeschritt("Alle Formulare", "formulare"));
    }

    /// <summary>Löscht eine einzelne Antwort, z. B. Unfug von der öffentlichen Seite.</summary>
    public async Task<NaechsteSchritte> AntwortLoeschenAsync(Guid antwortId, CancellationToken abbruch = default)
    {
        var a = await db.Q<Formularantwort>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == antwortId, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diese Antwort gibt es nicht (mehr).");
        await ZumLeitenAsync(a.FormularId, abbruch);
        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        db.NeuerVorgang("Formularantwort gelöscht", ausfuehrung, zeit);
        await db.SaveChangesAsync(abbruch);
        await db.Q<Formularwert>().Where(w => w.FormularantwortId == antwortId).ExecuteDeleteAsync(abbruch);
        await db.Q<Formularantwort>().Where(x => x.Id == antwortId).ExecuteDeleteAsync(abbruch);
        await AbschliessenAsync(transaktion, abbruch);
        return NaechsteSchritte.Mit("Die Antwort ist gelöscht.");
    }

    // ---- Antworten ----

    /// <summary>Für sich, für ein Kind oder als Leitung für jemanden ohne Zugang; noch einmal ersetzt die Angaben.</summary>
    public async Task<NaechsteSchritte> AntwortenAsync(Guid id, Guid person, IReadOnlyDictionary<Guid, string> angaben, CancellationToken abbruch = default)
    {
        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.SperrenAsync(Sperre(id), abbruch);
        var (f, gefragte, fuer, leiten) = await LadenAsync(id, abbruch);
        if (!f.Laeuft(Heute))
        {
            throw Beendet();
        }

        if (!Gefragt(gefragte, f).Contains(person) || !(fuer.Contains(person) || (leiten && (await UmfrageDienst.OhneZugangAsync(db, Heute, [person], abbruch)).Contains(person))))
        {
            throw new FachlicherFehler("NICHT_GEFRAGT", "Antworten können Sie für sich und für Ihre Kinder, wenn sie zur Gruppe gehören. Die Leitung trägt für Mitglieder ohne Zugang ein.");
        }

        var werte = Werte(await FragenAsync(id, abbruch), angaben);
        var a = await db.Q<Formularantwort>().FirstOrDefaultAsync(x => x.FormularId == id && x.PersonId == person, abbruch);
        var vorgang = db.NeuerVorgang(a is null ? "Formular ausgefüllt" : "Formularantwort geändert", ausfuehrung, zeit);
        if (a is null)
        {
            a = new Formularantwort { FormularId = id, PersonId = person };
            a.AngelegtVon(vorgang);
            db.Add(a);
        }
        else
        {
            a.GeaendertVon(vorgang);
            var alt = a.Id;
            await db.Q<Formularwert>().Where(w => w.FormularantwortId == alt).ExecuteDeleteAsync(abbruch);
        }

        WerteAnlegen(a.Id, werte, vorgang);
        await db.SaveChangesAsync(abbruch);
        await AbschliessenAsync(transaktion, abbruch);
        return NaechsteSchritte.Mit($"Danke, die Angaben sind gespeichert. Ändern geht bis {f.Frist:dd.MM.yyyy}.", new Folgeschritt("Alle Formulare", "formulare"));
    }

    private static Dictionary<Guid, string> Werte(IReadOnlyList<Formularfrage> fragen, IReadOnlyDictionary<Guid, string> angaben)
    {
        ArgumentNullException.ThrowIfNull(angaben);
        var werte = fragen.Select(x => (x.Id, Wert: Formularregeln.Wert(x, angaben.GetValueOrDefault(x.Id)))).Where(x => x.Wert is not null).ToDictionary(x => x.Id, x => x.Wert!);
        return werte.Count > 0 ? werte : throw new FachlicherFehler("LEER", "Bitte mindestens eine Frage beantworten.");
    }

    private void WerteAnlegen(Guid antwort, Dictionary<Guid, string> werte, Vorgang vorgang)
    {
        foreach (var (feld, wert) in werte)
        {
            var w = new Formularwert { FormularantwortId = antwort, FormularfeldId = feld, Wert = wert };
            w.AngelegtVon(vorgang);
            db.Add(w);
        }
    }

    /// <summary>Öffentliche Seite; <c>null</c>, wenn es das Formular nicht (mehr) gibt.</summary>
    public async Task<Formularseite?> SeiteAsync(string? code, CancellationToken abbruch = default)
    {
        if (string.IsNullOrEmpty(code) || await db.Q<Formular>().AsNoTracking().FirstOrDefaultAsync(x => x.Code == code && x.BeendetDurchId == null, abbruch) is not { } f)
        {
            return null;
        }

        var profil = await VereinsprofilDienst.ProfilAsync(db, Heute, abbruch);
        return new(await VereinsprofilDienst.VereinsnameAsync(db, Heute, abbruch), f.Titel, f.Bemerkung, f.Frist, f.Laeuft(Heute), await FragenAsync(f.Id, abbruch), profil.Fristen.Nachrichten);
    }

    /// <summary>Antwort ohne Anmeldung. Gespeichert wird nur, was im Formular steht, keine Internetadresse.</summary>
    public async Task<string> OeffentlichAntwortenAsync(string code, IReadOnlyDictionary<Guid, string> angaben, CancellationToken abbruch = default)
    {
        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        var f = await db.Q<Formular>().AsNoTracking().FirstOrDefaultAsync(x => x.Code == code && x.BeendetDurchId == null, abbruch) ?? throw Unbekannt();
        await db.SperrenAsync(Sperre(f.Id), abbruch);
        if (!f.Laeuft(Heute))
        {
            throw Beendet();
        }

        if (await db.Q<Formularantwort>().CountAsync(a => a.FormularId == f.Id && a.PersonId == null, abbruch) >= Formularregeln.HoechstensOeffentlich)
        {
            throw new FachlicherFehler("VOLL", "Dieses Formular nimmt keine weiteren Antworten an. Bitte beim Verein melden.");
        }

        var werte = Werte(await FragenAsync(f.Id, abbruch), angaben);
        var vorgang = Vorgang.Neu("Formular ausgefüllt", zeit.GetUtcNow(), Kanal.Oeffentlich, grund: "über die öffentliche Seite");
        db.Add(vorgang);
        var a = new Formularantwort { FormularId = f.Id };
        a.AngelegtVon(vorgang);
        db.Add(a);
        WerteAnlegen(a.Id, werte, vorgang);
        await db.SaveChangesAsync(abbruch);
        await AbschliessenAsync(transaktion, abbruch);
        return "Danke, Ihre Angaben sind angekommen.";
    }

    private static FachlicherFehler Beendet() => new("FORMULAR_BEENDET", "Dieses Formular ist geschlossen.");

    private static string Sperre(Guid id) => $"Formular {id}";

    private static Task AbschliessenAsync(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? transaktion, CancellationToken abbruch) => transaktion?.CommitAsync(abbruch) ?? Task.CompletedTask;

    // ---- Automatik und „Heute“ ----

    /// <summary>Stündlich, tagsüber am Vortag der Frist: einmal alle erinnern, deren Antwort fehlt. Wer erst heute gefragt wurde, braucht das noch nicht.</summary>
    public async Task<int> ErinnernAsync(CancellationToken abbruch = default)
    {
        if (Vereinszeit.Lokal(zeit.GetUtcNow()).Hour is < 9 or >= 20)
        {
            return 0;
        }

        var morgen = Heute.AddDays(1);
        var bald = (await db.Q<Formular>().Include(f => f.AngelegtDurch).Where(f => f.BeendetDurchId == null && f.GeschlossenDurchId == null && f.ErinnertDurchId == null && f.Frist == morgen).ToListAsync(abbruch))
            .Where(f => DateOnly.FromDateTime(Vereinszeit.Lokal(f.AngelegtDurch.Zeitpunkt)) < Heute).ToList();
        if (bald.Count == 0)
        {
            return 0;
        }

        var gefragte = await UmfrageDienst.GefragteAsync(db, Heute, abbruch);
        var vorgang = db.AutomatikVorgang("An Formular erinnert", "Vortag der Frist, Antwort fehlt", zeit);
        foreach (var f in bald)
        {
            var da = await db.Q<Formularantwort>().Where(a => a.FormularId == f.Id && a.PersonId != null).Select(a => a.PersonId!.Value).ToListAsync(abbruch);
            await postausgang.PushEinstellenAsync(vorgang, await PostAnAsync(Gefragt(gefragte, f).Except(da).ToList(), abbruch), "Formular endet morgen", "Ihre Angaben fehlen noch.", $"formulare/{f.Id}", Anlass, abbruch);
            (f.ErinnertDurch, f.ErinnertDurchId) = (vorgang, vorgang.Id);
            f.GeaendertVon(vorgang);
        }

        await db.SaveChangesAsync(abbruch);
        return bald.Count;
    }

    /// <summary>Löscht Formulare samt Antworten nach der Frist für Nachrichten im Vereinsprofil, gerechnet ab der Antwortfrist.</summary>
    public async Task<int> AlteLoeschenAsync(CancellationToken abbruch = default)
    {
        var frist = (await VereinsprofilDienst.ProfilAsync(db, Heute, abbruch)).Fristen.Nachrichten;
        var grenze = Heute.AddDays(-frist);
        var ids = await db.Q<Formular>().Where(f => f.Frist < grenze).Select(f => f.Id).ToListAsync(abbruch);
        if (ids.Count == 0)
        {
            return 0;
        }

        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        db.Add(Vorgang.Neu("Formulare gelöscht", zeit.GetUtcNow(), Kanal.Automatik, regel: $"Löschfrist {frist} Tage nach dem Ende", grund: $"{ids.Count} Formulare"));
        await db.SaveChangesAsync(abbruch);
        await db.Q<Formularwert>().Where(w => db.Q<Formularfeld>().Any(x => x.Id == w.FormularfeldId && ids.Contains(x.FormularId))).ExecuteDeleteAsync(abbruch);
        await db.Q<Formularantwort>().Where(a => ids.Contains(a.FormularId)).ExecuteDeleteAsync(abbruch);
        await db.Q<Formularfeld>().Where(x => ids.Contains(x.FormularId)).ExecuteDeleteAsync(abbruch);
        await db.Q<Formular>().Where(f => ids.Contains(f.Id)).ExecuteDeleteAsync(abbruch);
        await AbschliessenAsync(transaktion, abbruch);
        return ids.Count;
    }

    /// <summary>Für „Heute“: offene Formulare, bei denen die eigene Antwort oder die für ein Kind fehlt.</summary>
    internal static async Task<IReadOnlyList<ZuTun>> ZuTunAsync(Datenbank db, Guid ich, DateOnly heute, CancellationToken abbruch)
    {
        var offen = await db.Q<Formular>().AsNoTracking().Where(f => f.BeendetDurchId == null && f.GeschlossenDurchId == null && f.Frist >= heute).OrderBy(f => f.Frist).ToListAsync(abbruch);
        if (offen.Count == 0)
        {
            return [];
        }

        var gefragte = await UmfrageDienst.GefragteAsync(db, heute, abbruch);
        var fuer = await UmfrageDienst.FuerAsync(db, ich, heute, abbruch);
        var ids = offen.Select(f => f.Id).ToList();
        var da = (await db.Q<Formularantwort>().Where(a => ids.Contains(a.FormularId) && a.PersonId != null && fuer.Contains(a.PersonId.Value)).Select(a => new { a.FormularId, a.PersonId }).ToListAsync(abbruch)).Select(a => (a.FormularId, a.PersonId!.Value)).ToHashSet();
        return offen.Where(f => fuer.Any(p => Gefragt(gefragte, f).Contains(p) && !da.Contains((f.Id, p)))).Select(f => new ZuTun($"Formular: {f.Titel}, bitte bis {f.Frist:dd.MM.} ausfüllen", $"formulare/{f.Id}")).ToList();
    }
}
