using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Domain.Fundbuero;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Fundbuero;

/// <summary>Eine Fundsache, wie die angemeldete Person sie sehen darf. Bei Wertsachen sehen Nicht-Verantwortliche nur die Kategorie (FA-2002).</summary>
public sealed record FundsacheAnsicht(Guid Id, Fundkategorie Kategorie, bool Wertsache, string? Beschreibung, string Fundort, DateTimeOffset GefundenAm,
    string? Veranstaltung, string? Aufbewahrungsort, DateTimeOffset? AusgegebenAm, string? AnWen, int PassendeVerluste, Fundverbleib? Verbleib,
    DateTimeOffset AbgabeAb, bool AbgabeFaellig)
{
    public bool Ausgegeben => AusgegebenAm is not null;

    public Guid? BildId { get; init; }

    public int? WertCent { get; init; }

    /// <summary>Gruppe, bei deren Termin die Sache liegen blieb.</summary>
    public string? Gruppe { get; init; }

    public DateTimeOffset? GefragtAm { get; init; }

    /// <summary>Ich habe sie schon als meine erkannt.</summary>
    public bool Meine { get; init; }

    public IReadOnlyList<Fundverbleib> Abgabewege { get; init; } = [];
}

/// <summary>Eine Verlustmeldung mit möglichen Treffern. Gäste-Kontaktdaten nur für das Fundbüro.</summary>
public sealed record VerlustAnsicht(Guid Id, Fundkategorie Kategorie, string Beschreibung, string? VermutlicherOrt, DateTimeOffset VerlorenAm,
    DateTimeOffset GemeldetAm, string? Veranstaltung, string Meldende, string? Kontakt, bool Gast, DateTimeOffset? ErledigtAm, IReadOnlyList<Fundtreffer> Treffer)
{
    public bool Dringend => Fundregeln.Dringend(Kategorie) && ErledigtAm is null;
}

public sealed record Fundbueroansicht(Freigabe Verwalten, IReadOnlyList<FundsacheAnsicht> Offen, IReadOnlyList<FundsacheAnsicht> Ausgegeben,
    IReadOnlyList<VerlustAnsicht> Verluste, Vereinsprofil Profil)
{
    public Aufbewahrungsfristen Fristen => Profil.Fristen;
}

public sealed record FundEntwurf(Fundkategorie Kategorie, string Beschreibung, string Fundort, DateTimeOffset GefundenAm, Guid? VeranstaltungId,
    string Aufbewahrungsort)
{
    public byte[]? Foto { get; init; }

    public int? WertCent { get; init; }

    public Guid? EinheitId { get; init; }
}

public sealed record VerlustEntwurf(Fundkategorie Kategorie, string Beschreibung, string? VermutlicherOrt, DateTimeOffset VerlorenAm, Guid? VeranstaltungId,
    string? Name, string? Kontakt);

/// <summary>Kurzangabe einer Veranstaltung für Auswahllisten und den Link „Etwas verloren?“ der Verlustmeldung.</summary>
public sealed record VeranstaltungWahl(Guid Id, string Name, DateOnly Datum, DateOnly Bis);

/// <summary>
/// Fundbüro (Modul 20): Fundsachen erfassen (UC-2001), Verlust melden auch ohne Konto (UC-2003, FA-2003), Abgleich als Vorschlag
/// (<see cref="Fundabgleich"/>), Übergabe dokumentieren (UC-2004). Verantwortlich ist, wer im Verein eine Funktion hat
/// (Übungsleitung, Gerätewart, Vorstand …). Gastdaten löscht die Automatik nach <see cref="Fundregeln.LoeschfristGastdaten"/>.
/// </summary>
public sealed class FundbueroDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, Turnierereignisse ereignisse)
{
    private DateOnly Heute => Vereinszeit.Heute(zeit);

    // ---------- Rechte ----------

    /// <summary>Fundsachen erfassen, ausgeben und Verlustmeldungen bearbeiten: alle mit einer Funktion im Verein.</summary>
    public async Task<Freigabe> DarfVerwaltenAsync(CancellationToken abbruch = default)
    {
        if (ausfuehrung.PersonId is not { } person)
        {
            return Freigabe.Nein("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
        }

        return await db.Gueltig<Funktion>(Heute).AnyAsync(f => f.PersonId == person, abbruch)
            ? Freigabe.Ja
            : Freigabe.Nein("KEINE_FUNKTION", "Fundsachen erfassen und ausgeben Übungsleitung, Gerätewart, Vorstand und andere mit einer Funktion im Verein.",
                "alle mit einer Funktion im Verein");
    }

    // ---------- Lesen ----------

    /// <summary>Übersicht: offene Fundsachen, zuletzt ausgegebene (30 Tage) und Verlustmeldungen (Fundbüro: alle offenen; sonst die eigenen).</summary>
    public async Task<Fundbueroansicht> AnsichtAsync(CancellationToken abbruch = default)
    {
        if (ausfuehrung.PersonId is not { } person)
        {
            throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
        }

        var verwalten = await DarfVerwaltenAsync(abbruch);
        var darf = verwalten.Erlaubt;
        var jetzt = zeit.GetUtcNow();
        var profil = await Verein.VereinsprofilDienst.ProfilAsync(db, Heute, abbruch);
        var gruppen = await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);
        var sachen = await db.Q<Fundsache>().AsNoTracking().Include(s => s.GefragtDurch).ToListAsync(abbruch);
        var meine = await db.Q<Verlustmeldung>().Where(v => v.AngelegtDurch.HandelndePersonId == person && v.BeendetDurchId == null && v.FundsacheId != null).Select(v => v.FundsacheId!.Value).ToListAsync(abbruch);
        var ausgaben = await db.Q<Fundsachenausgabe>().AsNoTracking().Include(a => a.Vorgang).ToDictionaryAsync(a => a.FundsacheId, abbruch);
        var veranstaltungen = await db.Q<Veranstaltung>().AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Name, abbruch);
        var verlusteQuelle = db.Q<Verlustmeldung>().AsNoTracking().Include(v => v.AngelegtDurch).Include(v => v.BeendetDurch);
        var alleOffenenVerluste = await verlusteQuelle.Where(v => v.BeendetDurchId == null).ToListAsync(abbruch);
        var sichtbareVerluste = darf
            ? alleOffenenVerluste
            : await verlusteQuelle.Where(v => v.AngelegtDurch.HandelndePersonId == person && (v.BeendetDurchId == null || v.BeendetDurch!.Zeitpunkt > jetzt.AddDays(-30)))
                .ToListAsync(abbruch);
        var offeneSachen = sachen.Where(s => !ausgaben.ContainsKey(s.Id)).ToList();

        FundsacheAnsicht Ansicht(Fundsache s)
        {
            var wert = Fundregeln.Wertsache(s.Kategorie);
            var verdeckt = wert && !darf;
            ausgaben.TryGetValue(s.Id, out var a);
            var passend = darf && a is null ? alleOffenenVerluste.Count(v => Fundabgleich.Treffer(v, [s]).Count > 0) : 0;
            var abgabeAb = Fundregeln.AbgabeAb(s, profil);
            return new FundsacheAnsicht(s.Id, s.Kategorie, wert, verdeckt ? null : s.Beschreibung, s.Fundort, s.GefundenAm,
                s.VeranstaltungId is { } t ? veranstaltungen.GetValueOrDefault(t) : null, verdeckt ? null : s.Aufbewahrungsort, a?.Vorgang.Zeitpunkt, darf ? a?.AnWen : null, passend,
                a?.Verbleib, abgabeAb, a is null && abgabeAb <= jetzt)
            {
                BildId = verdeckt ? null : s.BildId, WertCent = darf ? s.WertCent : null, Gruppe = s.EinheitId is { } g ? gruppen.GetValueOrDefault(g) : null, GefragtAm = s.GefragtDurch?.Zeitpunkt,
                Meine = meine.Contains(s.Id), Abgabewege = Fundregeln.Abgabewege(s, profil),
            };
        }

        var namen = await NamenAsync(sichtbareVerluste.Select(v => v.AngelegtDurch.HandelndePersonId), abbruch);
        var verluste = sichtbareVerluste
            .Select(v => new VerlustAnsicht(v.Id, v.Kategorie, v.Beschreibung, v.VermutlicherOrt, v.VerlorenAm, v.AngelegtDurch.Zeitpunkt,
                v.VeranstaltungId is { } t ? veranstaltungen.GetValueOrDefault(t) : null,
                v.AngelegtDurch.HandelndePersonId is { } p ? namen.GetValueOrDefault(p, "?") : v.Name ?? "(Gast, Daten gelöscht)",
                darf ? v.Kontakt : null, v.AngelegtDurch.HandelndePersonId is null, v.BeendetDurch?.Zeitpunkt,
                v.BeendetDurchId is null ? Fundabgleich.Treffer(v, offeneSachen) : []))
            .OrderByDescending(v => v.Dringend).ThenBy(v => v.ErledigtAm is not null).ThenByDescending(v => v.GemeldetAm)
            .ToList();

        return new Fundbueroansicht(verwalten,
            offeneSachen.OrderByDescending(s => s.GefundenAm).Select(Ansicht).ToList(),
            sachen.Where(s => ausgaben.TryGetValue(s.Id, out var a) && a.Vorgang.Zeitpunkt > jetzt.AddDays(-30))
                .OrderByDescending(s => ausgaben[s.Id].Vorgang.Zeitpunkt).Select(Ansicht).ToList(),
            verluste, profil);
    }

    /// <summary>Foto einer Fundsache: Mitglieder sehen es nur bei unkritischen Sachen, die noch beim Verein liegen (FA-2002).</summary>
    public async Task<(Dateiformat Format, byte[] Inhalt)?> BildAsync(Guid bildId, CancellationToken abbruch = default)
    {
        if (ausfuehrung.PersonId is null || await db.Q<Fundsache>().AsNoTracking().FirstOrDefaultAsync(s => s.BildId == bildId, abbruch) is not { } sache
            || (Fundregeln.Wertsache(sache.Kategorie) && !(await DarfVerwaltenAsync(abbruch)).Erlaubt))
        {
            return null;
        }

        return await Bilder.LadenAsync(db, bildId, abbruch);
    }

    /// <summary>Gruppen, bei denen etwas liegen geblieben sein kann.</summary>
    public async Task<IReadOnlyList<Personenwahl>> GruppenAsync(CancellationToken abbruch = default) =>
        await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art != Einheitsart.Verein && e.Art != Einheitsart.Gremium).OrderBy(e => e.Name).Select(e => new Personenwahl(e.EinheitId, e.Name)).ToListAsync(abbruch);

    /// <summary>Eigene Veranstaltungen der letzten 30 und nächsten 7 Tage für die Auswahl beim Erfassen und Melden.</summary>
    public async Task<IReadOnlyList<VeranstaltungWahl>> VeranstaltungenAsync(CancellationToken abbruch = default)
    {
        var von = Heute.AddDays(-30);
        var bis = Heute.AddDays(7);
        return await db.Q<Veranstaltung>().AsNoTracking().Where(v => v.OrganisationId == null && v.LetzterTag >= von && v.ErsterTag <= bis).OrderByDescending(v => v.ErsterTag)
            .Select(v => new VeranstaltungWahl(v.Id, v.Name, v.ErsterTag, v.LetzterTag)).ToListAsync(abbruch);
    }

    /// <summary>Veranstaltung zum Link „Etwas verloren?“ (öffentlich, nur Name und Datum).</summary>
    public async Task<VeranstaltungWahl?> VeranstaltungAsync(Guid id, CancellationToken abbruch = default) =>
        await db.Q<Veranstaltung>().AsNoTracking().Where(v => v.Id == id && v.OrganisationId == null).Select(v => new VeranstaltungWahl(v.Id, v.Name, v.ErsterTag, v.LetzterTag))
            .FirstOrDefaultAsync(abbruch);

    // ---------- Fundbüro ----------

    /// <summary>Fundsache erfassen (UC-2001). Passende offene Verlustmeldungen nennt der Folgeschritt.</summary>
    public async Task<Ergebnis<Guid>> ErfassenAsync(FundEntwurf e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        if (string.IsNullOrWhiteSpace(e.Beschreibung) || string.IsNullOrWhiteSpace(e.Fundort))
        {
            throw new FachlicherFehler("ANGABEN_FEHLEN", "Bitte beschreiben, was gefunden wurde und wo (z. B. „blaue Trinkflasche“, „Halle 2, Umkleide Gäste“).");
        }

        if (string.IsNullOrWhiteSpace(e.Aufbewahrungsort))
        {
            throw new FachlicherFehler("AUFBEWAHRUNG_FEHLT", "Bitte angeben, wo die Sache jetzt liegt, damit sie jemand herausgeben kann.");
        }

        if (e.WertCent is < 0 or > 10_000_000)
        {
            throw new FachlicherFehler("WERT", "Bitte den geschätzten Wert in Euro angeben oder das Feld leer lassen.");
        }

        if (e.EinheitId is { } gruppe && (await GruppenAsync(abbruch)).All(g => g.Id != gruppe))
        {
            throw new FachlicherFehler("UNBEKANNT", "Diese Gruppe gibt es nicht.");
        }

        if (e.GefundenAm > zeit.GetUtcNow().AddMinutes(5))
        {
            throw new FachlicherFehler("ZUKUNFT", "Der Fundzeitpunkt liegt in der Zukunft.");
        }

        var vorgang = db.NeuerVorgang("Fundsache erfasst", ausfuehrung, zeit);
        var sache = new Fundsache
        {
            BildId = Bilder.Neu(db, vorgang, e.Foto, Kuerzen(e.Beschreibung)), WertCent = e.WertCent, EinheitId = e.EinheitId,
            Kategorie = e.Kategorie, Beschreibung = e.Beschreibung.Trim(), Fundort = e.Fundort.Trim(), GefundenAm = e.GefundenAm, VeranstaltungId = e.VeranstaltungId,
            Aufbewahrungsort = e.Aufbewahrungsort.Trim(),
        };
        sache.AngelegtVon(vorgang);
        db.Add(sache);
        await db.SaveChangesAsync(abbruch);
        await MonitorMeldenAsync(sache, abbruch);

        var passend = (await db.Q<Verlustmeldung>().AsNoTracking().Where(v => v.BeendetDurchId == null).ToListAsync(abbruch))
            .Count(v => Fundabgleich.Treffer(v, [sache]).Count > 0);
        var wert = Fundregeln.Wertsache(e.Kategorie) ? " Wertsache: Herausgabe nur, wenn die Person sie selbst beschreibt." : string.Empty;
        return new(sache.Id, passend > 0
            ? NaechsteSchritte.Mit($"Fundsache erfasst.{wert} {passend} offene Verlustmeldung(en) könnten passen.", new Folgeschritt("Verlustmeldungen ansehen", "fundbuero#verluste", true))
            : NaechsteSchritte.Mit($"Fundsache erfasst.{wert}"));
    }

    private static string Kuerzen(string beschreibung) => beschreibung.Trim() is { Length: > 200 } lang ? lang[..200] : beschreibung.Trim();

    /// <summary>Übergabe dokumentieren (UC-2004). Bei Wertsachen ist der Nachweis (wie die Person die Sache beschrieben hat) Pflicht.</summary>
    public async Task<NaechsteSchritte> AusgebenAsync(Guid fundsacheId, string anWen, string? nachweis, Guid? verlustmeldungId = null,
        CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var sache = await db.Q<Fundsache>().FirstOrDefaultAsync(s => s.Id == fundsacheId, abbruch)
                    ?? throw new FachlicherFehler("UNBEKANNT", "Diese Fundsache gibt es nicht.");
        if (await db.Q<Fundsachenausgabe>().AnyAsync(a => a.FundsacheId == fundsacheId, abbruch))
        {
            throw new FachlicherFehler("SCHON_AUSGEGEBEN", "Diese Fundsache ist schon ausgegeben.");
        }

        if (string.IsNullOrWhiteSpace(anWen))
        {
            throw new FachlicherFehler("AN_WEN_FEHLT", "Bitte angeben, an wen die Sache ausgegeben wird (bei Kindern z. B. „Mutter von Mia“).");
        }

        if (Fundregeln.Wertsache(sache.Kategorie) && string.IsNullOrWhiteSpace(nachweis))
        {
            throw new FachlicherFehler("NACHWEIS_FEHLT", "Wertsache: Bitte notieren, wie die Person die Sache beschrieben hat (Farbe, Hülle, Gravur …).");
        }

        var vorgang = db.NeuerVorgang("Fundsache ausgegeben", ausfuehrung, zeit);
        if (verlustmeldungId is { } vid)
        {
            var verlust = await db.Q<Verlustmeldung>().FirstOrDefaultAsync(v => v.Id == vid, abbruch)
                          ?? throw new FachlicherFehler("UNBEKANNT", "Diese Verlustmeldung gibt es nicht.");
            if (verlust.BeendetDurchId is null)
            {
                verlust.BeendetVon(vorgang);
            }
        }

        var ausgabe = new Fundsachenausgabe
        {
            FundsacheId = fundsacheId, AnWen = anWen.Trim(), Nachweis = string.IsNullOrWhiteSpace(nachweis) ? null : nachweis.Trim(), VerlustmeldungId = verlustmeldungId,
        };
        ausgabe.Durch(vorgang);
        db.Add(ausgabe);
        await AbschliessenAsync(sache, vorgang, abbruch);
        await MonitorMeldenAsync(sache, abbruch);
        return NaechsteSchritte.Mit($"Ausgabe an {anWen.Trim()} dokumentiert." + (verlustmeldungId is null ? string.Empty : " Die Verlustmeldung ist erledigt."));
    }

    /// <summary>
    /// Nicht abgeholte Fundsache nach der Frist abgeben (UC-2006): spenden, entsorgen oder an das städtische Fundbüro. Wertsachen und
    /// Hilfsmittel nur an das städtische Fundbüro; passt noch eine offene Verlustmeldung, ist sie zuerst zu klären.
    /// </summary>
    public async Task<NaechsteSchritte> AbgebenAsync(Guid fundsacheId, Fundverbleib verbleib, CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var sache = await db.Q<Fundsache>().FirstOrDefaultAsync(s => s.Id == fundsacheId, abbruch)
                    ?? throw new FachlicherFehler("UNBEKANNT", "Diese Fundsache gibt es nicht.");
        if (await db.Q<Fundsachenausgabe>().AnyAsync(a => a.FundsacheId == fundsacheId, abbruch))
        {
            throw new FachlicherFehler("SCHON_AUSGEGEBEN", "Diese Fundsache ist schon ausgegeben.");
        }

        var profil = await Verein.VereinsprofilDienst.ProfilAsync(db, Heute, abbruch);
        if (!Fundregeln.Abgabewege(sache, profil).Contains(verbleib))
        {
            throw new FachlicherFehler("ABGABEWEG", $"Wertsachen, Hilfsmittel und alles über {Domain.Finanzen.Geld.Text(profil.FundwertgrenzeCent)} gehen nur an das städtische Fundbüro.");
        }

        var jetzt = zeit.GetUtcNow();
        var ab = Fundregeln.AbgabeAb(sache, profil);
        if (jetzt < ab)
        {
            throw new FachlicherFehler("FRIST", $"Der Verein bewahrt diese Sache noch bis {Vereinszeit.Lokal(ab):dd.MM.yyyy} auf.");
        }

        if ((await db.Q<Verlustmeldung>().AsNoTracking().Where(v => v.BeendetDurchId == null).ToListAsync(abbruch)).Any(v => Fundabgleich.Treffer(v, [sache]).Count > 0))
        {
            throw new FachlicherFehler("PASSENDE_MELDUNG", "Dazu gibt es noch eine passende offene Verlustmeldung. Bitte zuerst dort nachfragen oder sie erledigen.");
        }

        var abgabe = new Fundsachenausgabe { FundsacheId = fundsacheId, Verbleib = verbleib };
        var vorgang = db.NeuerVorgang("Fundsache abgegeben", ausfuehrung, zeit);
        abgabe.Durch(vorgang);
        db.Add(abgabe);
        await AbschliessenAsync(sache, vorgang, abbruch);
        await MonitorMeldenAsync(sache, abbruch);
        return NaechsteSchritte.Mit($"Dokumentiert: {Anzeige.Text(verbleib)}.");
    }

    /// <summary>Speichert; das Foto wird nicht mehr gebraucht, sobald die Sache weg ist.</summary>
    internal async Task AbschliessenAsync(Fundsache sache, Vorgang vorgang, CancellationToken abbruch)
    {
        var bild = sache.BildId;
        if (bild is not null)
        {
            sache.BildId = null;
            sache.GeaendertVon(vorgang);
        }

        await db.SaveChangesAsync(abbruch);
        await Bilder.LoeschenAsync(db, bild, abbruch);
    }

    /// <summary>Die Fundsachen-Folie offener Monitore zieht sofort nach (UC-2005).</summary>
    internal async Task MonitorMeldenAsync(Fundsache sache, CancellationToken abbruch)
    {
        if (sache.VeranstaltungId is { } v)
        {
            foreach (var t in await db.Q<Turnier>().Where(t => t.VeranstaltungId == v).Select(t => t.Id).ToListAsync(abbruch))
            {
                ereignisse.Melden(t);
            }
        }
    }

    /// <summary>Verlustmeldung als erledigt markieren (Fundbüro oder die meldende Person selbst).</summary>
    public async Task<NaechsteSchritte> VerlustErledigenAsync(Guid verlustmeldungId, CancellationToken abbruch = default)
    {
        var verlust = await db.Q<Verlustmeldung>().Include(v => v.AngelegtDurch).FirstOrDefaultAsync(v => v.Id == verlustmeldungId, abbruch)
                      ?? throw new FachlicherFehler("UNBEKANNT", "Diese Verlustmeldung gibt es nicht.");
        if (ausfuehrung.PersonId is null || (verlust.AngelegtDurch.HandelndePersonId != ausfuehrung.PersonId && !(await DarfVerwaltenAsync(abbruch)).Erlaubt))
        {
            throw new FachlicherFehler("FREMD", "Erledigen können die meldende Person und das Fundbüro.");
        }

        if (verlust.BeendetDurchId is null)
        {
            verlust.BeendetVon(db.NeuerVorgang("Verlustmeldung erledigt", ausfuehrung, zeit));
            await db.SaveChangesAsync(abbruch);
        }

        return NaechsteSchritte.Mit("Verlustmeldung erledigt.");
    }

    // ---------- Verlust melden (auch ohne Konto) ----------

    /// <summary>
    /// Verlust melden (UC-2003). Angemeldete Mitglieder brauchen keine Kontaktdaten; Gäste geben Name und Kontakt an (FA-2003, gelöscht nach Frist).
    /// Gäste sehen keine Fundsachen, nur ob es mögliche Treffer gibt; das Fundbüro meldet sich.
    /// </summary>
    public async Task<NaechsteSchritte> VerlustMeldenAsync(VerlustEntwurf e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        var jetzt = zeit.GetUtcNow();
        var gast = ausfuehrung.PersonId is null;
        if (string.IsNullOrWhiteSpace(e.Beschreibung))
        {
            throw new FachlicherFehler("BESCHREIBUNG_FEHLT", "Bitte kurz beschreiben, was verloren ging (Farbe, Marke, Größe, Aufdruck …).");
        }

        if (gast && (string.IsNullOrWhiteSpace(e.Name) || string.IsNullOrWhiteSpace(e.Kontakt)))
        {
            throw new FachlicherFehler("KONTAKT_FEHLT", "Bitte Name und eine Telefonnummer oder Mailadresse angeben, damit wir uns melden können.");
        }

        if (e.VerlorenAm > jetzt.AddMinutes(5) || e.VerlorenAm < jetzt.AddDays(-365))
        {
            throw new FachlicherFehler("DATUM", "Bitte ein Datum aus den letzten zwölf Monaten angeben.");
        }

        if (e.VeranstaltungId is { } vid && !await db.Q<Veranstaltung>().AnyAsync(v => v.Id == vid, abbruch))
        {
            throw new FachlicherFehler("UNBEKANNT", "Diese Veranstaltung gibt es nicht.");
        }

        var verlust = new Verlustmeldung
        {
            Kategorie = e.Kategorie, Beschreibung = e.Beschreibung.Trim(), VermutlicherOrt = string.IsNullOrWhiteSpace(e.VermutlicherOrt) ? null : e.VermutlicherOrt.Trim(),
            VerlorenAm = e.VerlorenAm, VeranstaltungId = e.VeranstaltungId, Name = gast ? e.Name!.Trim() : null, Kontakt = gast ? e.Kontakt!.Trim() : null,
        };
        var vorgang = db.NeuerVorgang("Verlust gemeldet", ausfuehrung, zeit);
        if (gast)
        {
            vorgang.Kanal = Kanal.Oeffentlich;
        }

        verlust.AngelegtVon(vorgang);
        db.Add(verlust);
        await db.SaveChangesAsync(abbruch);

        var ausgegeben = db.Q<Fundsachenausgabe>().Select(a => a.FundsacheId);
        var offene = await db.Q<Fundsache>().AsNoTracking().Where(s => !ausgegeben.Contains(s.Id)).ToListAsync(abbruch);
        var anzahl = Fundabgleich.Treffer(verlust, offene).Count;
        var dringend = Fundregeln.Dringend(e.Kategorie) ? " Hilfsmittel und Brillen behandeln wir vorrangig." : string.Empty;
        if (gast)
        {
            return NaechsteSchritte.Mit((anzahl > 0
                ? "Danke! Es gibt mögliche Treffer im Fundbüro. Wir prüfen sie und melden uns bei Ihnen."
                : "Danke! Bisher ist nichts Passendes abgegeben. Wir melden uns, sobald etwas gefunden wird.") + dringend +
                $" Ihre Kontaktdaten löschen wir spätestens nach {Fundregeln.LoeschfristGastdaten.Days} Tagen.");
        }

        return NaechsteSchritte.Mit((anzahl > 0 ? $"Verlust gemeldet. {anzahl} mögliche(r) Treffer im Fundbüro." : "Verlust gemeldet. Bisher ist nichts Passendes abgegeben.") + dringend,
            new Folgeschritt("Zum Fundbüro", "fundbuero", true));
    }

    // ---------- Automatik ----------

    /// <summary>Löscht Name und Kontakt von Gästen nach der Frist und schließt die Meldung (FA-2003). Liefert die Zahl der bereinigten Meldungen.</summary>
    public async Task<int> GastdatenLoeschenAsync(CancellationToken abbruch = default)
    {
        var grenze = zeit.GetUtcNow() - Fundregeln.LoeschfristGastdaten;
        var alt = await db.Q<Verlustmeldung>()
            .Where(v => v.AngelegtDurch.HandelndePersonId == null && v.AngelegtDurch.Zeitpunkt < grenze && (v.Name != null || v.Kontakt != null)).ToListAsync(abbruch);
        if (alt.Count == 0)
        {
            return 0;
        }

        var vorgang = db.AutomatikVorgang("Gastdaten von Verlustmeldungen gelöscht", $"Löschfrist {Fundregeln.LoeschfristGastdaten.Days} Tage", zeit);
        foreach (var v in alt)
        {
            (v.Name, v.Kontakt) = (null, null);
            v.GeaendertVon(vorgang);
            if (v.BeendetDurchId is null)
            {
                v.BeendetVon(vorgang);
            }
        }

        await db.SaveChangesAsync(abbruch);
        return alt.Count;
    }

    private async Task<Dictionary<Guid, string>> NamenAsync(IEnumerable<Guid?> ids, CancellationToken abbruch)
    {
        var liste = ids.OfType<Guid>().Distinct().ToList();
        return liste.Count == 0
            ? []
            : (await db.Gueltig<Personenname>(Heute).Where(n => liste.Contains(n.PersonId)).ToListAsync(abbruch))
                .GroupBy(n => n.PersonId).ToDictionary(g => g.Key, g => g.First().Anzeigename);
    }
}
