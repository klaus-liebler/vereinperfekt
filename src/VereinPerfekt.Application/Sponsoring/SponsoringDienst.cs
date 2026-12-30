using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Sponsoring;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Sponsoring;

/// <summary>Logo für die Folie „Sponsoren“; ohne Logo steht dort der Name.</summary>
public sealed record Sponsorlogo(Guid OrganisationId, string Name, bool MitLogo);

public sealed record Leistungsangabe(Leistungsart Art, string Text);

public sealed record Paketentwurf(string Bezeichnung, string? Text, long JahrespreisCent, int? Kontingent, Guid BuchungskategorieId, int UmsatzsteuerProzent, IReadOnlyList<Leistungsangabe> Leistungen);

/// <param name="Vergeben">So viele Verträge laufen heute.</param>
public sealed record Paketzeile(Guid Id, Paketentwurf Angaben, string Kategorie, int Vergeben);

public enum Vertragsstand
{
    Kuenftig,
    Laeuft,
    LaeuftAus,
    Beendet,
}

public sealed record Vertragszeile(Guid Id, Guid OrganisationId, string Firma, string Paket, DateOnly Ab, DateOnly LetzterTag, long JahresbetragCent, Zahlungsrhythmus Rhythmus, Vertragsstand Stand,
    int LeistungenOffen, int LeistungenGesamt);

/// <param name="ForderungId">Leer, solange keine (gültige) Rechnung geschrieben ist.</param>
public sealed record Ratenzeile(Rate Rate, Guid? ForderungId, int? Nummer, bool Bezahlt, bool Berechenbar);

public sealed record Nachweiszeile(Guid Id, DateOnly Tag, string? Text, Guid? BildId, string? Bildtext);

public sealed record Leistungszeile(Guid Id, Leistungsart Art, string Text, IReadOnlyList<Nachweiszeile> Nachweise);

public sealed record Vertragsansicht(Vertragszeile Zeile, string Verein, int UmsatzsteuerProzent, IReadOnlyList<Ratenzeile> Raten, IReadOnlyList<Leistungszeile> Leistungen, Einblendungen? Einblendungen);

public sealed record Quelle(string Name, long Cent);

/// <param name="Auslaufend">Laufzeiten, die in dem Jahr endeten.</param>
/// <param name="Verlaengert">Davon ohne Lücke verlängert.</param>
public sealed record Foerderauswertung(int Jahr, IReadOnlyList<Quelle> Quellen, int Auslaufend, int Verlaengert);

/// <summary>Sponsoringpakete, Verträge, Gegenleistungen und Rechnungen (UC-2402 bis UC-2404). Spenden laufen ausschließlich über <see cref="SpendenDienst"/>.</summary>
public sealed class SponsoringDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, IPdfErzeuger pdf)
{
    public DateOnly Heute => Vereinszeit.Heute(zeit);

    private async Task RechtAsync(CancellationToken abbruch) => (await Kassenrechte.SponsoringAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();

    /// <summary>Für den Kopf des Angebotsblatts.</summary>
    public Task<string> VereinAsync(CancellationToken abbruch = default) => Verein.VereinsprofilDienst.VereinsnameAsync(db, Heute, abbruch);

    // ---- Pakete ----

    public async Task<IReadOnlyList<Paketzeile>> PaketeAsync(CancellationToken abbruch = default)
    {
        await RechtAsync(abbruch);
        var angaben = await db.Gueltig<Paketangaben>(Heute).AsNoTracking().OrderByDescending(a => a.JahrespreisCent).ToListAsync(abbruch);
        var leistungen = (await db.Q<Paketleistung>().AsNoTracking().Where(l => l.BeendetDurchId == null).OrderBy(l => l.Id).ToListAsync(abbruch)).ToLookup(l => l.SponsoringpaketId);
        var kategorien = await db.Q<Buchungskategorie>().ToDictionaryAsync(k => k.Id, k => k.Name, abbruch);
        var belegt = await (from a in db.Gueltig<Vertragsangaben>(Heute)
                            join v in db.Q<Sponsoringvertrag>() on a.SponsoringvertragId equals v.Id
                            group v by v.SponsoringpaketId into g
                            select new { g.Key, Zahl = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Zahl, abbruch);
        return angaben.Select(a => new Paketzeile(a.SponsoringpaketId, new(a.Bezeichnung, a.Text, a.JahrespreisCent, a.Kontingent, a.BuchungskategorieId, a.UmsatzsteuerProzent,
            leistungen[a.SponsoringpaketId].Select(l => new Leistungsangabe(l.Art, l.Text)).ToList()), kategorien[a.BuchungskategorieId], belegt.GetValueOrDefault(a.SponsoringpaketId))).ToList();
    }

    /// <summary>Kategorien, in denen Sponsoring zählen kann: nie eine für Spenden (FA-2403).</summary>
    public async Task<IReadOnlyList<Buchungskategorie>> KategorienAsync(CancellationToken abbruch = default)
    {
        await RechtAsync(abbruch);
        return await db.Q<Buchungskategorie>().AsNoTracking().Where(k => k.BeendetDurchId == null && !k.FuerSpenden && k.Sphaere != Sphaere.Ideell).OrderBy(k => k.Name).ToListAsync(abbruch);
    }

    /// <summary>Neues Paket oder neue Angaben ab heute. Laufende Verträge behalten Betrag und Gegenleistungen.</summary>
    public async Task<Ergebnis<Guid>> PaketSpeichernAsync(Guid? id, Paketentwurf e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        await RechtAsync(abbruch);
        var name = VersammlungsDienst.Kurz(e.Bezeichnung, "Bitte das Paket benennen");
        if (e.JahrespreisCent is < 0 or > 100_000_000 || e.Kontingent is < 1 or > 1000 || e.UmsatzsteuerProzent is not (0 or 7 or 19) || e.Text?.Length > 4000)
        {
            throw new FachlicherFehler("PAKET_UNGUELTIG", "Bitte Preis, Anzahl und Umsatzsteuer (0, 7 oder 19 Prozent) prüfen.");
        }

        if (e.Leistungen.Count is 0 or > 20 || e.Leistungen.Any(l => !Enum.IsDefined(l.Art)))
        {
            throw new FachlicherFehler("LEISTUNG_FEHLT", "Bitte mindestens eine Gegenleistung nennen. Ohne Gegenleistung wäre es eine Spende.");
        }

        if ((await KategorienAsync(abbruch)).All(k => k.Id != e.BuchungskategorieId))
        {
            throw new FachlicherFehler("KATEGORIE_PASST_NICHT", "Sponsoring zählt zur Vermögensverwaltung oder zum wirtschaftlichen Geschäftsbetrieb, nie zu den Spenden.", abhilfe: new("Kategorien", "finanzen/kategorien"));
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        var vorgang = db.NeuerVorgang(id is null ? "Sponsoringpaket angelegt" : "Sponsoringpaket geändert", ausfuehrung, zeit);
        Guid paket;
        if (id is not { } vorhanden)
        {
            var neu = new Sponsoringpaket();
            db.Add(neu);
            paket = neu.Id;
        }
        else
        {
            paket = vorhanden;
            await db.SperrenAsync($"Sponsoringpaket {paket}", abbruch);
            if (!await db.Gueltig<Paketangaben>(Heute).AnyAsync(a => a.SponsoringpaketId == paket, abbruch))
            {
                throw Unbekannt();
            }

            if (e.Kontingent is { } k && Sponsoringregeln.HoechstensGleichzeitig(await LaufzeitenAsync(paket, null, abbruch), Heute, DateOnly.MaxValue) is var h && h > k)
            {
                throw new FachlicherFehler("SCHON_VERGEBEN", $"Von diesem Paket laufen schon {h} Verträge gleichzeitig.");
            }
        }

        db.Anwenden(Zeitachse.Setzen(await db.Q<Paketangaben>().Where(a => a.SponsoringpaketId == paket && a.ErsetztDurchId == null).ToListAsync(abbruch), new Paketangaben
        {
            SponsoringpaketId = paket, Bezeichnung = name, Text = VersammlungsDienst.Leer(e.Text), JahrespreisCent = e.JahrespreisCent, Kontingent = e.Kontingent,
            BuchungskategorieId = e.BuchungskategorieId, UmsatzsteuerProzent = e.UmsatzsteuerProzent,
        }, Heute, null, vorgang, Erfassungsart.AenderungAbDatum));
        var weg = await db.Q<Paketleistung>().Where(l => l.SponsoringpaketId == paket && l.BeendetDurchId == null).ToListAsync(abbruch);
        foreach (var l in e.Leistungen)
        {
            var text = VersammlungsDienst.Kurz(l.Text, "Bitte jede Gegenleistung beschreiben");
            if (weg.FirstOrDefault(x => x.Art == l.Art && x.Text == text) is { } gleich)
            {
                weg.Remove(gleich);
                continue;
            }

            var neu = new Paketleistung { SponsoringpaketId = paket, Art = l.Art, Text = text };
            neu.AngelegtVon(vorgang);
            db.Add(neu);
        }

        weg.ForEach(l => l.BeendetVon(vorgang));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return new(paket, NaechsteSchritte.Mit($"„{name}“ ist im Angebot.", new Folgeschritt("Sponsoren ansprechen", "/sponsoren", true)));
    }

    public async Task<NaechsteSchritte> PaketBeendenAsync(Guid id, CancellationToken abbruch = default)
    {
        await RechtAsync(abbruch);
        var angaben = await db.Q<Paketangaben>().Where(a => a.SponsoringpaketId == id && a.ErsetztDurchId == null).ToListAsync(abbruch);
        if (!angaben.Any(a => a.GiltAm(Heute)))
        {
            throw Unbekannt();
        }

        // Gilt noch heute, damit auch ein Vertrag von heute die Angaben zu seinem Paket findet.
        db.Anwenden(Zeitachse.Setzen(angaben, null, Heute.AddDays(1), null, db.NeuerVorgang("Sponsoringpaket aus dem Angebot genommen", ausfuehrung, zeit), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Ab morgen nicht mehr im Angebot. Laufende Verträge bleiben.", new Folgeschritt("Pakete", "/sponsoren/pakete", true));
    }

    // ---- Verträge ----

    /// <summary>Verträge, die bald auslaufen und noch nicht verlängert sind; für „Heute“ beim Sponsoringteam.</summary>
    internal static async Task<int> LaufenAusAsync(Datenbank db, Guid person, DateOnly heute, CancellationToken abbruch)
    {
        if (!await Kassenrechte.Sponsoringteam(db, heute).ContainsAsync(person, abbruch))
        {
            return 0;
        }

        var grenze = heute.AddDays(Sponsoringregeln.VerlaengerungVorlaufTage);
        return await db.Gueltig<Vertragsangaben>(heute).CountAsync(a => a.GueltigBis <= grenze
            && !db.Q<Vertragsangaben>().Any(n => n.SponsoringvertragId == a.SponsoringvertragId && n.ErsetztDurchId == null && n.GueltigVon == a.GueltigBis), abbruch);
    }

    /// <summary>Gültige Laufzeiten aller Verträge über das Paket.</summary>
    private async Task<List<(DateOnly Ab, DateOnly? Bis)>> LaufzeitenAsync(Guid paket, Guid? ohne, CancellationToken abbruch) =>
        (await (from a in db.Q<Vertragsangaben>()
                join v in db.Q<Sponsoringvertrag>() on a.SponsoringvertragId equals v.Id
                where v.SponsoringpaketId == paket && a.ErsetztDurchId == null && v.Id != ohne
                select new { a.GueltigVon, a.GueltigBis }).ToListAsync(abbruch)).Select(a => (a.GueltigVon, a.GueltigBis)).ToList();

    private async Task KontingentAsync(Guid paket, Guid? vertrag, DateOnly ab, DateOnly bis, CancellationToken abbruch)
    {
        await db.SperrenAsync($"Sponsoringpaket {paket}", abbruch);
        if ((await NeuesteAsync(paket, abbruch)).Kontingent is { } k && Sponsoringregeln.HoechstensGleichzeitig(await LaufzeitenAsync(paket, vertrag, abbruch), ab, bis) >= k)
        {
            throw new FachlicherFehler("KONTINGENT_ERREICHT", $"Dieses Paket gibt es nur {k}-mal, und in der Laufzeit ist es schon vergeben.", abhilfe: new("Pakete", "sponsoren/pakete"));
        }
    }

    /// <summary>Die Angaben von heute; ist das Paket nicht mehr im Angebot, die letzten.</summary>
    private async Task<Paketangaben> NeuesteAsync(Guid paket, CancellationToken abbruch) =>
        Neueste(await db.Q<Paketangaben>().AsNoTracking().Where(a => a.SponsoringpaketId == paket && a.ErsetztDurchId == null).ToListAsync(abbruch));

    private Paketangaben Neueste(IEnumerable<Paketangaben> angaben) => angaben.Where(a => a.GueltigVon <= Heute).MaxBy(a => a.GueltigVon) ?? throw Unbekannt();

    private static void Pruefen(int monate, long betragCent, Zahlungsrhythmus rhythmus)
    {
        if (monate is < 1 or > 120 || betragCent is < 100 or > 100_000_000 || !Enum.IsDefined(rhythmus))
        {
            throw new FachlicherFehler("VERTRAG_UNGUELTIG", "Bitte eine Laufzeit von 1 bis 120 Monaten und einen Betrag ab 1 Euro im Jahr angeben.");
        }
    }

    /// <summary>Schließt einen Vertrag; die Gegenleistungen kommen aus dem Paket und lassen sich danach anpassen.</summary>
    public async Task<Ergebnis<Guid>> VertragAnlegenAsync(Guid organisationId, Guid paketId, DateOnly ab, int monate, long jahresbetragCent, Zahlungsrhythmus rhythmus, CancellationToken abbruch = default)
    {
        await RechtAsync(abbruch);
        Pruefen(monate, jahresbetragCent, rhythmus);
        if (ab.Year is < 2000 or > 2200 || !await db.Q<Organisation>().AnyAsync(o => o.Id == organisationId, abbruch) || !await db.Gueltig<Paketangaben>(Heute).AnyAsync(a => a.SponsoringpaketId == paketId, abbruch))
        {
            throw new FachlicherFehler("VERTRAG_UNGUELTIG", "Bitte ein Paket aus dem Angebot und den Beginn wählen.", abhilfe: new("Pakete", "sponsoren/pakete"));
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await KontingentAsync(paketId, null, ab, ab.AddMonths(monate), abbruch);
        var vorgang = db.NeuerVorgang("Sponsoringvertrag geschlossen", ausfuehrung, zeit);
        var vertrag = new Sponsoringvertrag { OrganisationId = organisationId, SponsoringpaketId = paketId };
        db.AddRange(vertrag, Zeitachse.Erfassen(new Vertragsangaben { SponsoringvertragId = vertrag.Id, JahresbetragCent = jahresbetragCent, Rhythmus = rhythmus }, ab, ab.AddMonths(monate), vorgang));
        foreach (var l in await db.Q<Paketleistung>().AsNoTracking().Where(l => l.SponsoringpaketId == paketId && l.BeendetDurchId == null).OrderBy(l => l.Id).ToListAsync(abbruch))
        {
            Leistung(vertrag.Id, l.Art, l.Text, vorgang);
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return new(vertrag.Id, NaechsteSchritte.Mit("Der Vertrag steht.", new Folgeschritt("Rechnung schreiben", $"/sponsoren/vertrag/{vertrag.Id}", true)));
    }

    /// <summary>Verlängert ab dem bisherigen Ende, auf Wunsch mit neuem Betrag (UC-2403).</summary>
    public async Task<NaechsteSchritte> VerlaengernAsync(Guid id, int monate, long jahresbetragCent, Zahlungsrhythmus rhythmus, CancellationToken abbruch = default)
    {
        await RechtAsync(abbruch);
        Pruefen(monate, jahresbetragCent, rhythmus);
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        var vertrag = await db.Q<Sponsoringvertrag>().FirstOrDefaultAsync(v => v.Id == id, abbruch) ?? throw Unbekannt();
        await db.SperrenAsync($"Sponsoringpaket {vertrag.SponsoringpaketId}", abbruch);
        var bisher = await AngabenAsync(id, abbruch);
        var ab = bisher[^1].GueltigBis!.Value;
        if (ab.AddMonths(3) < Heute)
        {
            throw new FachlicherFehler("SCHON_LANGE_BEENDET", "Dieser Vertrag ist länger als drei Monate beendet. Bitte einen neuen anlegen.", abhilfe: new("Zur Firma", $"sponsoren/{vertrag.OrganisationId}#vertrag"));
        }

        await KontingentAsync(vertrag.SponsoringpaketId, id, ab, ab.AddMonths(monate), abbruch);
        db.Anwenden(Zeitachse.Setzen(bisher, new Vertragsangaben { SponsoringvertragId = id, JahresbetragCent = jahresbetragCent, Rhythmus = rhythmus }, ab, ab.AddMonths(monate),
            db.NeuerVorgang("Sponsoringvertrag verlängert", ausfuehrung, zeit), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return Schritte(id, $"Verlängert bis {ab.AddMonths(monate).AddDays(-1):dd.MM.yyyy}.");
    }

    /// <summary>Beendet den Vertrag vorzeitig nach <paramref name="letzterTag"/>.</summary>
    public async Task<NaechsteSchritte> BeendenAsync(Guid id, DateOnly letzterTag, string grund, CancellationToken abbruch = default)
    {
        await RechtAsync(abbruch);
        var warum = VersammlungsDienst.Kurz(grund, "Bitte den Grund angeben");
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var bisher = await AngabenAsync(id, abbruch);
        var ende = letzterTag.AddDays(1);
        if (ende <= bisher[0].GueltigVon || ende >= bisher[^1].GueltigBis)
        {
            throw new FachlicherFehler("ENDE_UNGUELTIG", "Der letzte Tag muss innerhalb der Laufzeit liegen.");
        }

        if ((await BerechnetAsync(id, abbruch)).Any(b => b.Ab >= ende))
        {
            throw new FachlicherFehler("SCHON_BERECHNET", "Für die Zeit danach gibt es schon eine Rechnung. Bitte sie erst stornieren.", abhilfe: new("Offene Forderungen", "finanzen/offen"));
        }

        db.Anwenden(Zeitachse.Setzen(bisher, null, ende, null, db.NeuerVorgang("Sponsoringvertrag beendet", ausfuehrung, zeit, warum), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return Schritte(id, $"Der Vertrag endet am {letzterTag:dd.MM.yyyy}.");
    }

    private async Task<List<Vertragsangaben>> AngabenAsync(Guid id, CancellationToken abbruch) =>
        await db.Q<Vertragsangaben>().Where(a => a.SponsoringvertragId == id && a.ErsetztDurchId == null).OrderBy(a => a.GueltigVon).ToListAsync(abbruch) is { Count: > 0 } alle ? alle : throw Unbekannt();

    /// <summary>Ohne Rechteprüfung. Betrag und Rhythmus von heute, sonst die ersten bzw. letzten.</summary>
    internal async Task<IReadOnlyList<Vertragszeile>> ZeilenAsync(IQueryable<Sponsoringvertrag> auswahl, CancellationToken abbruch)
    {
        var vertraege = await auswahl.AsNoTracking().ToListAsync(abbruch);
        var ids = vertraege.Select(v => v.Id).ToList();
        var angaben = (await db.Q<Vertragsangaben>().AsNoTracking().Where(a => ids.Contains(a.SponsoringvertragId) && a.ErsetztDurchId == null).OrderBy(a => a.GueltigVon).ToListAsync(abbruch))
            .ToLookup(a => a.SponsoringvertragId);
        var pakete = (await db.Q<Paketangaben>().AsNoTracking().Where(a => a.ErsetztDurchId == null).ToListAsync(abbruch)).ToLookup(a => a.SponsoringpaketId);
        var firmen = vertraege.Select(v => v.OrganisationId).Distinct().ToList();
        var namen = await db.Q<Organisation>().Where(o => firmen.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Name, abbruch);
        var leistungen = (await db.Q<Gegenleistung>().Where(g => ids.Contains(g.SponsoringvertragId) && g.BeendetDurchId == null)
            .Select(g => new { g.SponsoringvertragId, Erbracht = db.Q<Leistungsnachweis>().Any(n => n.GegenleistungId == g.Id) }).ToListAsync(abbruch)).ToLookup(g => g.SponsoringvertragId, g => g.Erbracht);
        return vertraege.Select(v =>
        {
            var (ab, ende) = (angaben[v.Id].First().GueltigVon, angaben[v.Id].Last().GueltigBis!.Value);
            var a = angaben[v.Id].LastOrDefault(x => x.GueltigVon <= Heute) ?? angaben[v.Id].First();
            var stand = ab > Heute ? Vertragsstand.Kuenftig : ende <= Heute ? Vertragsstand.Beendet
                : ende <= Heute.AddDays(Sponsoringregeln.VerlaengerungVorlaufTage) ? Vertragsstand.LaeuftAus : Vertragsstand.Laeuft;
            return new Vertragszeile(v.Id, v.OrganisationId, namen[v.OrganisationId], Neueste(pakete[v.SponsoringpaketId]).Bezeichnung, ab, ende.AddDays(-1), a.JahresbetragCent, a.Rhythmus, stand,
                leistungen[v.Id].Count(e => !e), leistungen[v.Id].Count());
        }).OrderBy(z => z.Stand == Vertragsstand.Beendet).ThenBy(z => z.LetzterTag).ToList();
    }

    public async Task<Vertragsansicht> VertragAsync(Guid id, CancellationToken abbruch = default)
    {
        await RechtAsync(abbruch);
        var zeile = (await ZeilenAsync(db.Q<Sponsoringvertrag>().Where(v => v.Id == id), abbruch)).FirstOrDefault() ?? throw Unbekannt();
        var berechnet = (await BerechnetAsync(id, abbruch)).ToDictionary(b => b.Ab);
        var raten = (await AngabenAsync(id, abbruch)).SelectMany(a => Sponsoringregeln.Raten(a.GueltigVon, a.GueltigBis!.Value, a.JahresbetragCent, a.Rhythmus)).Select(r =>
        {
            var b = berechnet.GetValueOrDefault(r.Ab);
            return new Ratenzeile(b is null ? r : r with { NettoCent = b.NettoCent }, b?.ForderungId, b?.Nummer, b?.Bezahlt ?? false, b is null && r.Ab <= Heute.AddDays(Sponsoringregeln.RechnungVorlaufTage));
        }).ToList();
        var leistungen = await db.Q<Gegenleistung>().AsNoTracking().Where(g => g.SponsoringvertragId == id && g.BeendetDurchId == null).OrderBy(g => g.Id).ToListAsync(abbruch);
        var ids = leistungen.Select(g => g.Id).ToList();
        var nachweise = (await db.Q<Leistungsnachweis>().AsNoTracking().Where(n => ids.Contains(n.GegenleistungId)).OrderByDescending(n => n.Tag).ThenByDescending(n => n.Id).ToListAsync(abbruch))
            .ToLookup(n => n.GegenleistungId);
        var texte = await Bilder.TexteAsync(db, nachweise.SelectMany(n => n).Select(n => n.BildId), abbruch);
        var paket = await db.Q<Sponsoringvertrag>().Where(v => v.Id == id).Select(v => v.SponsoringpaketId).SingleAsync(abbruch);
        return new(zeile, await Verein.VereinsprofilDienst.VereinsnameAsync(db, Heute, abbruch), (await NeuesteAsync(paket, abbruch)).UmsatzsteuerProzent, raten,
            leistungen.Select(g => new Leistungszeile(g.Id, g.Art, g.Text,
                nachweise[g.Id].Select(n => new Nachweiszeile(n.Id, n.Tag, n.Text, n.BildId, n.BildId is { } b ? texte.GetValueOrDefault(b) : null)).ToList())).ToList(),
            leistungen.Exists(g => g.Art == Leistungsart.Monitor)
                ? await EinblendungsDienst.SummeAsync(db, await db.Q<Sponsoringvertrag>().Where(v => v.Id == id).Select(v => v.OrganisationId).SingleAsync(abbruch), zeile.Ab, zeile.LetzterTag.AddDays(1), abbruch) : null);
    }

    // ---- Gegenleistungen ----

    private void Leistung(Guid vertrag, Leistungsart art, string text, Vorgang vorgang)
    {
        var g = new Gegenleistung { SponsoringvertragId = vertrag, Art = art, Text = text };
        g.AngelegtVon(vorgang);
        db.Add(g);
    }

    public async Task<NaechsteSchritte> LeistungErgaenzenAsync(Guid vertragId, Leistungsart art, string text, CancellationToken abbruch = default)
    {
        await RechtAsync(abbruch);
        var was = VersammlungsDienst.Kurz(text, "Bitte die Gegenleistung beschreiben");
        if (!Enum.IsDefined(art) || !await db.Q<Sponsoringvertrag>().AnyAsync(v => v.Id == vertragId, abbruch))
        {
            throw Unbekannt();
        }

        Leistung(vertragId, art, was, db.NeuerVorgang("Gegenleistung ergänzt", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return Schritte(vertragId, "Ergänzt.");
    }

    public async Task<NaechsteSchritte> LeistungStreichenAsync(Guid gegenleistungId, CancellationToken abbruch = default)
    {
        var g = await LeistungAsync(gegenleistungId, abbruch);
        g.BeendetVon(db.NeuerVorgang("Gegenleistung gestrichen", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return Schritte(g.SponsoringvertragId, "Gestrichen.");
    }

    /// <summary>Belegt, dass es die Leistung gab: Tag, Notiz oder Foto.</summary>
    public async Task<NaechsteSchritte> NachweisAsync(Guid gegenleistungId, DateOnly tag, string? text, byte[]? foto = null, string? alternativtext = null, CancellationToken abbruch = default)
    {
        var g = await LeistungAsync(gegenleistungId, abbruch);
        if (tag > Heute || text?.Length > 400 || (foto is null && string.IsNullOrWhiteSpace(text)))
        {
            throw new FachlicherFehler("NACHWEIS_UNVOLLSTAENDIG", "Bitte einen Tag bis heute und eine kurze Notiz oder ein Foto angeben.");
        }

        var vorgang = db.NeuerVorgang("Gegenleistung nachgewiesen", ausfuehrung, zeit);
        var n = new Leistungsnachweis { GegenleistungId = g.Id, Tag = tag, Text = VersammlungsDienst.Leer(text), BildId = Bilder.Neu(db, vorgang, foto, alternativtext) };
        n.Durch(vorgang);
        db.Add(n);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Der Nachweis ist abgelegt.", new Folgeschritt("Bericht für den Sponsor", $"/sponsoren/vertrag/{g.SponsoringvertragId}/bericht", true));
    }

    private async Task<Gegenleistung> LeistungAsync(Guid id, CancellationToken abbruch)
    {
        await RechtAsync(abbruch);
        return await db.Q<Gegenleistung>().FirstOrDefaultAsync(g => g.Id == id && g.BeendetDurchId == null, abbruch) ?? throw Unbekannt();
    }

    // ---- Rechnung ----

    private sealed record Berechnet(DateOnly Ab, long NettoCent, Guid ForderungId, int Nummer, bool Bezahlt);

    private Task<List<Berechnet>> BerechnetAsync(Guid vertrag, CancellationToken abbruch) =>
        (from p in db.Q<Forderungsposition>()
         join f in db.Q<Forderung>() on p.ForderungId equals f.Id
         where p.Art == Positionsart.Sponsoring && p.SponsoringvertragId == vertrag && !db.Q<Forderungsstorno>().Any(s => s.ForderungId == f.Id)
         select new Berechnet(p.LeistungAb!.Value, p.BetragCent, f.Id, f.Nummer,
             db.Q<Zahlung>().Where(z => z.ForderungId == f.Id).Sum(z => z.BetragCent) >= db.Q<Forderungsposition>().Where(x => x.ForderungId == f.Id).Sum(x => x.BetragCent))).ToListAsync(abbruch);

    /// <summary>Schreibt die Rechnung für den Zeitraum ab <paramref name="ab"/> als Forderung und PDF (FA-2403). ⚑ Pflichtangaben und Steuersatz prüfen.</summary>
    public async Task<NaechsteSchritte> RechnungAsync(Guid vertragId, DateOnly ab, CancellationToken abbruch = default)
    {
        await RechtAsync(abbruch);
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        await db.SperrenAsync(BeitragsDienst.Sperre, abbruch);   // gemeinsame Rechnungsnummern mit dem Beitragslauf
        var v = await VertragAsync(vertragId, abbruch);
        var r = v.Raten.FirstOrDefault(x => x.Rate.Ab == ab) ?? throw Unbekannt();
        if (!r.Berechenbar)
        {
            throw new FachlicherFehler("NICHT_BERECHENBAR", r.ForderungId is null ? $"Diese Rechnung lässt sich frühestens {Sponsoringregeln.RechnungVorlaufTage} Tage vor dem Zeitraum schreiben."
                : $"Für diesen Zeitraum gibt es schon die Rechnung RE{r.Nummer}.");
        }

        var firma = await db.Q<Organisation>().AsNoTracking().SingleAsync(o => o.Id == v.Zeile.OrganisationId, abbruch);
        if (firma.Strasse is null || firma.Postleitzahl is null || firma.Ort is null)
        {
            throw new FachlicherFehler("ANSCHRIFT_FEHLT", $"Für die Rechnung fehlt die Anschrift von „{firma.Name}“.", abhilfe: new("Anschrift eintragen", $"sponsoren/{firma.Id}"));
        }

        var steuernummer = await db.Gueltig<Gemeinnuetzigkeit>(Heute).Select(g => g.Steuernummer).FirstOrDefaultAsync(abbruch)
            ?? throw new FachlicherFehler("STEUERNUMMER_FEHLT", "Auf der Rechnung muss die Steuernummer des Vereins stehen. Bitte erst eintragen.", "Kassenwart/in", new("Steuernummer eintragen", "finanzen/spenden/angaben"));
        var konto = await ZahlungsDienst.KontoAsync(db, Heute, abbruch)
            ?? throw new FachlicherFehler("KONTO_FEHLT", "Für die Rechnung fehlt das Vereinskonto.", "Kassenwart/in", new("Vereinskonto", "finanzen/konto"));
        var steuer = Sponsoringregeln.Umsatzsteuer(r.Rate.NettoCent, v.UmsatzsteuerProzent);
        var zeitraum = $"{r.Rate.Ab:dd.MM.yyyy} bis {r.Rate.Bis.AddDays(-1):dd.MM.yyyy}";
        var vorgang = db.NeuerVorgang("Rechnung an Sponsor geschrieben", ausfuehrung, zeit);
        var f = new Forderung
        {
            Nummer = (await db.Q<Forderung>().MaxAsync(x => (int?)x.Nummer, abbruch) ?? 0) + 1, OrganisationId = firma.Id,
            Faellig = (r.Rate.Ab > Heute ? r.Rate.Ab : Heute).AddDays(Sponsoringregeln.ZahlungszielTage),
        };
        f.Durch(vorgang);
        db.AddRange(f, new Forderungsposition { ForderungId = f.Id, SponsoringvertragId = vertragId, LeistungAb = ab, Art = Positionsart.Sponsoring, BetragCent = r.Rate.NettoCent, Text = $"{v.Zeile.Paket}, {zeitraum}" });
        if (steuer != 0)
        {
            db.Add(new Forderungsposition { ForderungId = f.Id, SponsoringvertragId = vertragId, Art = Positionsart.Umsatzsteuer, BetragCent = steuer, Text = $"{v.UmsatzsteuerProzent} % Umsatzsteuer" });
        }

        var (absender, ort) = await Briefe.BriefkopfAsync(db, Heute, abbruch);
        var rechnung = new Rechnung
        {
            ForderungId = f.Id,
            Inhalt = pdf.Erzeugen(new Schriftstueck(absender, [firma.Name, firma.Strasse, $"{firma.Postleitzahl} {firma.Ort}"], $"{ort}, {Heute:dd.MM.yyyy}", $"Rechnung RE{f.Nummer}",
            [
                new("Guten Tag,"),
                new($"für das Sponsoring „{v.Zeile.Paket}“ im Zeitraum {zeitraum} berechnen wir:"),
                new($"Nettobetrag: {Geld.Text(r.Rate.NettoCent)}\n" + (steuer != 0 ? $"zuzüglich {v.UmsatzsteuerProzent} % Umsatzsteuer: {Geld.Text(steuer)}" : "Umsatzsteuer wird nicht berechnet (§ 19 UStG, Kleinunternehmer).")),
                new($"Rechnungsbetrag: {Geld.Text(r.Rate.NettoCent + steuer)}", Fett: true),
                new("Unsere Leistungen:\n" + string.Join("\n", v.Leistungen.Select(l => $"– {l.Text}"))),
                new($"Bitte überweisen Sie den Betrag bis zum {f.Faellig:dd.MM.yyyy}:\n{konto.Kontoinhaber}\nIBAN {Iban.Lesbar(konto.Iban)}\nVerwendungszweck: {ZahlungsDienst.Verwendungszweck(f.Nummer, sponsor: true)}"),
                new("Vielen Dank für Ihre Unterstützung."),
                new($"Steuernummer {steuernummer}. Diese Rechnung ist keine Zuwendungsbestätigung.", Klein: true),
            ])),
        };
        rechnung.Durch(vorgang);
        db.Add(rechnung);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return Schritte(vertragId, $"Rechnung RE{f.Nummer} über {Geld.Text(r.Rate.NettoCent + steuer)} ist geschrieben, fällig am {f.Faellig:dd.MM.yyyy}. Bitte herunterladen und verschicken.");
    }

    public async Task<(string Name, byte[] Inhalt)> RechnungLadenAsync(Guid forderungId, CancellationToken abbruch = default)
    {
        await RechtAsync(abbruch);
        var r = await (from x in db.Q<Rechnung>() join f in db.Q<Forderung>() on x.ForderungId equals f.Id where f.Id == forderungId select new { f.Nummer, x.Inhalt }).FirstOrDefaultAsync(abbruch) ?? throw Unbekannt();
        return ($"Rechnung-RE{r.Nummer}.pdf", r.Inhalt);
    }

    /// <summary>Logo oder Foto eines Nachweises fürs Sponsoringteam.</summary>
    public async Task<(Dateiformat Format, byte[] Inhalt)?> BildAsync(Guid bildId, CancellationToken abbruch = default)
    {
        await RechtAsync(abbruch);
        return await db.Q<Leistungsnachweis>().AnyAsync(n => n.BildId == bildId, abbruch) || await db.Q<Domain.Verein.Vereinszeichen>().AnyAsync(z => z.BildId == bildId, abbruch)
            ? await Bilder.LadenAsync(db, bildId, abbruch) : null;
    }

    // ---- Monitor, Website, Druck ----

    /// <summary>Wo ein Logo öffentlich stehen kann; nur dann ist es ohne Anmeldung abrufbar.</summary>
    private static readonly Leistungsart[] Oeffentlich = [Leistungsart.Monitor, Leistungsart.Website, Leistungsart.Programmheft, Leistungsart.Urkunde];

    /// <summary>Wem diese Gegenleistung an diesem Tag zusteht, z. B. die Folie auf dem Monitor. Öffentlich, deshalb nur Name und Logo.</summary>
    internal static async Task<IReadOnlyList<Sponsorlogo>> LogosAsync(Datenbank db, DateOnly heute, Leistungsart art, CancellationToken abbruch) =>
        await db.Q<Organisation>().Where(o => MitLeistung(db, heute, new[] { art }).Contains(o.Id)).OrderBy(o => o.Name).Select(o => new Sponsorlogo(o.Id, o.Name, db.Q<Domain.Verein.Vereinszeichen>().Any(z => z.OrganisationId == o.Id && z.BildId != null))).ToListAsync(abbruch);

    /// <summary>Wer heute auf der Vereinswebsite steht; öffentlich.</summary>
    public Task<IReadOnlyList<Sponsorlogo>> WebsiteAsync(CancellationToken abbruch = default) => LogosAsync(db, Heute, Leistungsart.Website, abbruch);

    /// <summary>Dasselbe samt Bildern, für Urkunden und Programmhefte.</summary>
    internal static async Task<IReadOnlyList<Sponsorbild>> BilderAsync(Datenbank db, DateOnly tag, Leistungsart art, CancellationToken abbruch) =>
        (await (from o in db.Q<Organisation>()
                where MitLeistung(db, tag, new[] { art }).Contains(o.Id)
                orderby o.Name
                select new { o.Name, Logo = db.Q<Domain.Verein.Vereinszeichen>().Where(z => z.OrganisationId == o.Id).Select(z => db.Q<Bild>().Where(b => b.Id == z.BildId).Select(b => b.Inhalt).FirstOrDefault()).FirstOrDefault() })
            .ToListAsync(abbruch)).Select(o => new Sponsorbild(o.Name, o.Logo)).ToList();

    private static IQueryable<Guid> MitLeistung(Datenbank db, DateOnly heute, Leistungsart[] arten) =>
        from a in db.Gueltig<Vertragsangaben>(heute)
        join v in db.Q<Sponsoringvertrag>() on a.SponsoringvertragId equals v.Id
        where db.Q<Gegenleistung>().Any(g => g.SponsoringvertragId == v.Id && arten.Contains(g.Art) && g.BeendetDurchId == null)
        select v.OrganisationId;

    /// <summary>Öffentliches Logo eines Sponsors, solange es irgendwo öffentlich stehen darf.</summary>
    public async Task<(Dateiformat Format, byte[] Inhalt)?> LogoAsync(Guid organisationId, CancellationToken abbruch = default)
    {
        var offen = MitLeistung(db, Heute, Oeffentlich);
        return await db.Q<Domain.Verein.Vereinszeichen>().Where(z => z.OrganisationId == organisationId && offen.Contains(organisationId)).Select(z => z.BildId).FirstOrDefaultAsync(abbruch) is { } bild
            ? await Bilder.LadenAsync(db, bild, abbruch) : null;
    }

    // ---- Auswertung ----

    /// <summary>Einnahmen je Quelle nach dem Tag des Geldflusses und wie viele auslaufende Verträge verlängert wurden (FA-2407).</summary>
    public async Task<Foerderauswertung> AuswertungAsync(int jahr, CancellationToken abbruch = default)
    {
        await RechtAsync(abbruch);
        if (jahr is < 2000 or > 2200)
        {
            throw new FachlicherFehler("JAHR_UNGUELTIG", "Dieses Jahr gibt es hier nicht.");
        }

        var (von, bis) = (new DateOnly(jahr, 1, 1), new DateOnly(jahr + 1, 1, 1));
        var gezahlt = db.Q<Zahlung>().Where(z => z.Buchungstag >= von && z.Buchungstag < bis && z.Art != Zahlungsart.Gutschein);
        var positionen = (await db.Q<Forderungsposition>().Where(p => gezahlt.Any(z => z.ForderungId == p.ForderungId)).Select(p => new { p.ForderungId, p.Art, p.BetragCent }).ToListAsync(abbruch)).ToLookup(p => p.ForderungId);
        var zahlungen = (await gezahlt.Select(z => new { z.ForderungId, z.BetragCent }).ToListAsync(abbruch))
            .SelectMany(z => Geldfluss.Aufteilen(z.BetragCent, positionen[z.ForderungId].GroupBy(p => p.Art).Select(g => (g.Key, g.Sum(p => (long)p.BetragCent))), Positionsart.Grundbeitrag)).Select(t => (Art: t.Wohin, t.BetragCent)).ToList();
        var buchungen = await (from b in db.Q<Buchung>()
                               join k in db.Q<Buchungskategorie>() on b.BuchungskategorieId equals k.Id
                               where b.Tag >= von && b.Tag < bis && (b.BetragCent > 0) == (b.StornierteBuchungId == null)
                               select new { b.BetragCent, k.FuerSpenden, Gefoerdert = db.Q<Foerderbuchung>().Any(f => f.BuchungId == (b.StornierteBuchungId ?? b.Id) && f.BeendetDurchId == null) }).ToListAsync(abbruch);
        long Aus(params Positionsart[] arten) => zahlungen.Where(z => arten.Contains(z.Art)).Sum(z => z.BetragCent);
        var (sponsoring, veranstaltungen, shop) = (Aus(Positionsart.Sponsoring, Positionsart.Umsatzsteuer), Aus(Positionsart.Startgeld, Positionsart.Eintritt), Aus(Positionsart.Ware, Positionsart.Versand));
        var aufschlaege = Aus(Positionsart.Spendenaufschlag);
        var laufzeiten = await db.Q<Vertragsangaben>().AsNoTracking().Where(a => a.ErsetztDurchId == null).ToListAsync(abbruch);
        var ausgelaufen = laufzeiten.Where(a => a.GueltigBis > von && a.GueltigBis <= bis && a.GueltigBis <= Heute).ToList();
        return new(jahr,
        [
            new("Beiträge", zahlungen.Sum(z => z.BetragCent) - sponsoring - veranstaltungen - shop - aufschlaege), new("Spenden", buchungen.Where(b => b.FuerSpenden).Sum(b => b.BetragCent) + aufschlaege), new("Sponsoring", sponsoring),
            new("Fördermittel", buchungen.Where(b => b.Gefoerdert && !b.FuerSpenden).Sum(b => b.BetragCent)), new("Startgelder und Eintritte", veranstaltungen), new("Vereinsshop", shop),
            new("Sonstige Buchungen", buchungen.Where(b => !b.Gefoerdert && !b.FuerSpenden).Sum(b => b.BetragCent)),
        ], ausgelaufen.Count, ausgelaufen.Count(a => laufzeiten.Any(x => x.SponsoringvertragId == a.SponsoringvertragId && x.GueltigVon == a.GueltigBis)));
    }

    private static FachlicherFehler Unbekannt() => new("UNBEKANNT", "Diesen Eintrag gibt es nicht (mehr).", abhilfe: new("Sponsoren", "sponsoren"));

    private static NaechsteSchritte Schritte(Guid vertrag, string text) => NaechsteSchritte.Mit(text, new Folgeschritt("Zum Vertrag", $"/sponsoren/vertrag/{vertrag}", true));
}
