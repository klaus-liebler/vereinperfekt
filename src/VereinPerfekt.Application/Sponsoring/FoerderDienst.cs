using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Application.Verbaende;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Sponsoring;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Sponsoring;

/// <param name="BewilligtCent">Letzter bewilligter Betrag.</param>
public sealed record Foerderzeile(Guid Id, string Bezeichnung, string Geber, Foerderschrittart Stand, DateOnly SeitTag, long? BeantragtCent, long? BewilligtCent, DateOnly? NaechsteFrist);

public sealed record Schrittzeile(Foerderschrittart Art, DateOnly Tag, long? BetragCent, string? Wer);

/// <param name="ZuordnungId">Leer bei einem Vorschlag.</param>
public sealed record Mittelzeile(Guid? ZuordnungId, Guid BuchungId, int Nummer, DateOnly Tag, long BetragCent, string Text, string Kategorie, int Belege);

/// <param name="Mittel">Einnahmen und Ausgaben der Förderung; leer ohne Leserecht an der Kasse.</param>
public sealed record Foerderansicht(Foerderzeile Zeile, string? Text, string? Kostenstelle, IReadOnlyList<Schrittzeile> Schritte, IReadOnlyList<Foerderschrittart> Moeglich, IReadOnlyList<Aufgabenzeile> Fristen,
    IReadOnlyList<Mittelzeile> Mittel, Freigabe DarfKasse)
{
    public long ErhaltenCent => Mittel.Where(m => m.BetragCent > 0).Sum(m => m.BetragCent);

    public long VerwendetCent => -Mittel.Where(m => m.BetragCent < 0).Sum(m => m.BetragCent);
}

/// <param name="Anzahl">Leer, wenn die Gruppe zu klein ist, um sie zu nennen.</param>
public sealed record Antragsgruppe(string Name, int? Anzahl);

/// <param name="Trainerminuten">Abgerechnete Stunden von Trainerinnen und Trainern in den zwölf Monaten davor.</param>
public sealed record Antragszahlen(DateOnly Stichtag, int Mitglieder, IReadOnlyList<Antragsgruppe> Alter, IReadOnlyList<Antragsgruppe> Abteilungen, IReadOnlyList<Anwesenheitszeile> Teilnahme, int Trainerminuten, int Helferminuten,
    int Helfende);

/// <summary>Fördermittel vom Antrag bis zum Verwendungsnachweis (UC-2406). Was ausgegeben wurde, sind Buchungen der Buchhaltung, nie eine zweite Erfassung.</summary>
public sealed class FoerderDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, AufgabenDienst aufgaben)
{
    public DateOnly Heute => Vereinszeit.Heute(zeit);

    private async Task RechtAsync(CancellationToken abbruch) => (await Kassenrechte.SponsoringAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();

    public async Task<IReadOnlyList<Foerderzeile>> ListeAsync(CancellationToken abbruch = default)
    {
        await RechtAsync(abbruch);
        return (await ZeilenAsync(db.Q<Foerderantrag>().Where(a => a.BeendetDurchId == null), abbruch)).OrderBy(z => z.Stand is Foerderschrittart.Abgelehnt or Foerderschrittart.Nachgewiesen)
            .ThenBy(z => z.NaechsteFrist ?? DateOnly.MaxValue).ThenByDescending(z => z.SeitTag).ToList();
    }

    private async Task<List<Foerderzeile>> ZeilenAsync(IQueryable<Foerderantrag> auswahl, CancellationToken abbruch)
    {
        var antraege = await (from a in auswahl join o in db.Q<Organisation>() on a.OrganisationId equals o.Id select new { a.Id, a.Bezeichnung, Geber = o.Name }).ToListAsync(abbruch);
        var ids = antraege.Select(a => a.Id).ToList();
        var schritte = (await db.Q<Foerderschritt>().AsNoTracking().Where(s => ids.Contains(s.FoerderantragId)).OrderBy(s => s.Tag).ThenBy(s => s.Id).ToListAsync(abbruch)).ToLookup(s => s.FoerderantragId);
        var fristen = await db.Q<Domain.Veranstaltungen.Aufgabe>().Where(a => a.FoerderantragId != null && ids.Contains(a.FoerderantragId.Value) && a.BeendetDurchId == null && a.ErledigtDurchId == null && a.FesteFrist != null)
            .GroupBy(a => a.FoerderantragId!.Value).Select(g => new { g.Key, Frist = g.Min(a => a.FesteFrist) }).ToDictionaryAsync(g => g.Key, g => g.Frist, abbruch);
        return antraege.Select(a =>
        {
            long? Betrag(Foerderschrittart art) => schritte[a.Id].LastOrDefault(s => s.Art == art)?.BetragCent;
            var letzter = schritte[a.Id].Last();
            return new Foerderzeile(a.Id, a.Bezeichnung, a.Geber, letzter.Art, letzter.Tag, Betrag(Foerderschrittart.Beantragt), Betrag(Foerderschrittart.Bewilligt), fristen.GetValueOrDefault(a.Id));
        }).ToList();
    }

    public async Task<Ergebnis<Guid>> AnlegenAsync(string geber, string bezeichnung, string? text, Guid? einheitId, DateOnly tag, long beantragtCent, CancellationToken abbruch = default)
    {
        await RechtAsync(abbruch);
        var name = VersammlungsDienst.Kurz(bezeichnung, "Bitte sagen, wofür die Förderung ist");
        var von = VersammlungsDienst.Kurz(geber, "Bitte angeben, wer fördert");
        BetragPruefen(beantragtCent);
        if (tag > Heute || text?.Length > 4000)
        {
            throw new FachlicherFehler("ANTRAG_UNGUELTIG", "Der Tag des Antrags liegt in der Zukunft, oder der Text ist zu lang.");
        }

        if (einheitId is { } e && !await db.Gueltig<Einheitsangaben>(Heute).AnyAsync(x => x.EinheitId == e && x.Art != Einheitsart.Verein, abbruch))
        {
            throw new FachlicherFehler("KOSTENSTELLE_UNBEKANNT", "Diese Abteilung gibt es nicht.");
        }

        var vorgang = db.NeuerVorgang("Förderung beantragt", ausfuehrung, zeit);
        var a = new Foerderantrag { OrganisationId = (await OrganisationsDienst.FindenOderAnlegenAsync(db, von, vorgang, abbruch)).Id, Bezeichnung = name, Text = VersammlungsDienst.Leer(text), EinheitId = einheitId };
        a.AngelegtVon(vorgang);
        var s = new Foerderschritt { FoerderantragId = a.Id, Art = Foerderschrittart.Beantragt, Tag = tag, BetragCent = beantragtCent };
        s.Durch(vorgang);
        db.AddRange(a, s);
        await db.SaveChangesAsync(abbruch);
        return new(a.Id, NaechsteSchritte.Mit($"„{name}“ ist angelegt.", new Folgeschritt("Frist vormerken", $"/foerderung/{a.Id}#frist", true)));
    }

    /// <summary>Abteilungen und Gruppen, für die eine Förderung bestimmt sein kann.</summary>
    public async Task<IReadOnlyList<(Guid Id, string Name)>> KostenstellenAsync(CancellationToken abbruch = default)
    {
        await RechtAsync(abbruch);
        return (await db.Gueltig<Einheitsangaben>(Heute).Where(x => x.Art != Einheitsart.Verein).OrderBy(x => x.Name).Select(x => new { x.EinheitId, x.Name }).ToListAsync(abbruch)).Select(x => (x.EinheitId, x.Name)).ToList();
    }

    private static void BetragPruefen(long cent)
    {
        if (cent is < 1 or > 10_000_000_000)
        {
            throw new FachlicherFehler("BETRAG_UNGUELTIG", "Bitte einen Betrag über 0 Euro angeben.");
        }
    }

    private async Task<Foerderantrag> AntragAsync(Guid id, CancellationToken abbruch)
    {
        await RechtAsync(abbruch);
        return await db.Q<Foerderantrag>().FirstOrDefaultAsync(a => a.Id == id && a.BeendetDurchId == null, abbruch)
            ?? throw new FachlicherFehler("UNBEKANNT", "Diesen Antrag gibt es nicht (mehr).", abhilfe: new("Fördermittel", "foerderung"));
    }

    public async Task<Foerderansicht> AnsichtAsync(Guid id, CancellationToken abbruch = default)
    {
        var a = await AntragAsync(id, abbruch);
        var zeile = (await ZeilenAsync(db.Q<Foerderantrag>().Where(x => x.Id == id), abbruch)).Single();
        var schritte = await db.Q<Foerderschritt>().AsNoTracking().Include(s => s.Vorgang).Where(s => s.FoerderantragId == id).OrderBy(s => s.Tag).ThenBy(s => s.Id).ToListAsync(abbruch);
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, schritte.Select(s => s.Vorgang.HandelndePersonId).OfType<Guid>().Distinct().ToList(), abbruch);
        var kostenstelle = a.EinheitId is { } e ? await db.Gueltig<Einheitsangaben>(Heute).Where(x => x.EinheitId == e).Select(x => x.Name).FirstOrDefaultAsync(abbruch) : null;
        var kasse = await Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch);
        return new(zeile, a.Text, kostenstelle, schritte.Select(s => new Schrittzeile(s.Art, s.Tag, s.BetragCent, s.Vorgang.HandelndePersonId is { } p ? namen.GetValueOrDefault(p) : null)).ToList(),
            Moeglich(zeile.Stand), await aufgaben.ZumAnlassAsync(new(FoerderantragId: id), abbruch), kasse.Erlaubt ? await MittelAsync(id, abbruch) : [], kasse);
    }

    /// <summary>Was nach einem Stand kommen kann; abgerufen und nachgewiesen wird auch in Teilen.</summary>
    internal static IReadOnlyList<Foerderschrittart> Moeglich(Foerderschrittart stand) => stand switch
    {
        Foerderschrittart.Beantragt => [Foerderschrittart.Bewilligt, Foerderschrittart.Abgelehnt],
        Foerderschrittart.Bewilligt => [Foerderschrittart.Abgerufen, Foerderschrittart.Nachgewiesen],
        Foerderschrittart.Abgerufen => [Foerderschrittart.Abgerufen, Foerderschrittart.Nachgewiesen],
        _ => [],
    };

    /// <summary>Nächster Schritt des Antrags. Mit <paramref name="nachweisBis"/> entsteht gleich die Aufgabe für den Verwendungsnachweis.</summary>
    public async Task<NaechsteSchritte> SchrittAsync(Guid id, Foerderschrittart art, DateOnly tag, long? betragCent, DateOnly? nachweisBis = null, CancellationToken abbruch = default)
    {
        await AntragAsync(id, abbruch);
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync($"Foerderantrag {id}", abbruch);
        var zeile = (await ZeilenAsync(db.Q<Foerderantrag>().Where(x => x.Id == id), abbruch)).Single();
        if (!Moeglich(zeile.Stand).Contains(art))
        {
            throw new FachlicherFehler("SCHRITT_PASST_NICHT", $"Der Antrag ist {Anzeige.Text(zeile.Stand)}. Dieser Schritt passt dazu nicht.");
        }

        if (tag > Heute || tag < zeile.SeitTag)
        {
            throw new FachlicherFehler("TAG_UNGUELTIG", $"Der Tag liegt zwischen dem {zeile.SeitTag:dd.MM.yyyy} und heute.");
        }

        if (art is Foerderschrittart.Bewilligt or Foerderschrittart.Abgerufen)
        {
            BetragPruefen(betragCent ?? 0);
        }

        if (art == Foerderschrittart.Abgerufen
            && await db.Q<Foerderschritt>().Where(s => s.FoerderantragId == id && s.Art == Foerderschrittart.Abgerufen).SumAsync(s => s.BetragCent ?? 0, abbruch) + betragCent > zeile.BewilligtCent)
        {
            throw new FachlicherFehler("MEHR_ALS_BEWILLIGT", $"Bewilligt sind {Geld.Text(zeile.BewilligtCent ?? 0)}, mehr lässt sich nicht abrufen.");
        }

        var s = new Foerderschritt { FoerderantragId = id, Art = art, Tag = tag, BetragCent = art == Foerderschrittart.Abgelehnt ? null : betragCent };
        s.Durch(db.NeuerVorgang($"Förderung {Anzeige.Text(art)}", ausfuehrung, zeit));
        db.Add(s);
        await db.SaveChangesAsync(abbruch);
        if (art == Foerderschrittart.Bewilligt && nachweisBis is { } bis)
        {
            await aufgaben.AnlegenAsync(new(null, null, null, "Verwendungsnachweis einreichen", null, bis, null, ausfuehrung.PersonId), new Aufgabenanlass(FoerderantragId: id), abbruch);
        }

        await transaktion.CommitAsync(abbruch);
        return Schritte(id, $"Der Antrag ist jetzt {Anzeige.Text(art)}.", art == Foerderschrittart.Bewilligt ? "Einnahmen und Ausgaben zuordnen" : "Zum Antrag");
    }

    /// <summary>Frist oder Auflage als Aufgabe (FA-2406).</summary>
    public async Task<NaechsteSchritte> FristAsync(Guid id, string text, DateOnly bis, CancellationToken abbruch = default)
    {
        await AntragAsync(id, abbruch);
        await aufgaben.AnlegenAsync(new(null, null, null, text, null, bis, null, ausfuehrung.PersonId), new Aufgabenanlass(FoerderantragId: id), abbruch);
        return Schritte(id, "Die Frist steht auf der Aufgabenliste.", "Zum Antrag");
    }

    public async Task<NaechsteSchritte> VerwerfenAsync(Guid id, CancellationToken abbruch = default)
    {
        var a = await AntragAsync(id, abbruch);
        if (await db.Q<Foerderbuchung>().AnyAsync(b => b.FoerderantragId == id && b.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("HAT_BUCHUNGEN", "Zu diesem Antrag gehören Buchungen. Er bleibt für den Nachweis erhalten.");
        }

        a.BeendetVon(db.NeuerVorgang("Förderantrag entfernt", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"„{a.Bezeichnung}“ ist entfernt.", new Folgeschritt("Fördermittel", "/foerderung", true));
    }

    // ---- Mittel ----

    private async Task KasseAsync(Guid antrag, CancellationToken abbruch)
    {
        await AntragAsync(antrag, abbruch);
        (await Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
    }

    private Task<List<Mittelzeile>> MittelAsync(Guid id, CancellationToken abbruch) =>
        (from z in db.Q<Foerderbuchung>().Where(z => z.FoerderantragId == id && z.BeendetDurchId == null)
         join b in Offene() on z.BuchungId equals b.Id
         join k in db.Q<Buchungskategorie>() on b.BuchungskategorieId equals k.Id
         join u in db.Q<Kontoumsatz>() on b.KontoumsatzId equals u.Id into us
         from u in us.DefaultIfEmpty()
         orderby b.Tag, b.Nummer
         select new Mittelzeile(z.Id, b.Id, b.Nummer, b.Tag, b.BetragCent, b.Text ?? u.Verwendungszweck ?? "", k.Name, db.Q<Buchungsbeleg>().Count(x => x.BuchungId == b.Id))).ToListAsync(abbruch);

    /// <summary>Buchungen mit Kategorie, die weder Storno noch storniert sind.</summary>
    private IQueryable<Buchung> Offene() => db.Q<Buchung>().Where(b => b.BuchungskategorieId != null && b.StornierteBuchungId == null && !db.Q<Buchung>().Any(x => x.StornierteBuchungId == b.Id));

    /// <summary>Buchungen, die noch zu keiner Förderung gehören, die neuesten zuerst; mit Kostenstelle nur die der Gruppe.</summary>
    public async Task<IReadOnlyList<Mittelzeile>> VorschlaegeAsync(Guid id, string? suche, CancellationToken abbruch = default)
    {
        await KasseAsync(id, abbruch);
        var antrag = await db.Q<Foerderantrag>().AsNoTracking().SingleAsync(a => a.Id == id, abbruch);
        var t = (suche ?? "").Trim().ToLowerInvariant();
        return await (from b in Offene()
                      where (antrag.EinheitId == null || b.EinheitId == antrag.EinheitId) && !db.Q<Foerderbuchung>().Any(z => z.BuchungId == b.Id && z.BeendetDurchId == null)
                      join k in db.Q<Buchungskategorie>() on b.BuchungskategorieId equals k.Id
                      where !k.FuerSpenden
                      join u in db.Q<Kontoumsatz>() on b.KontoumsatzId equals u.Id into us
                      from u in us.DefaultIfEmpty()
                      where t == "" || (b.Text ?? "").ToLower().Contains(t) || (u.Verwendungszweck ?? "").ToLower().Contains(t) || (u.Gegenname ?? "").ToLower().Contains(t) || k.Name.ToLower().Contains(t)
                      orderby b.Nummer descending
                      select new Mittelzeile(null, b.Id, b.Nummer, b.Tag, b.BetragCent, b.Text ?? u.Verwendungszweck ?? "", k.Name, 0)).Take(20).ToListAsync(abbruch);
    }

    public async Task<NaechsteSchritte> ZuordnenAsync(Guid id, Guid buchungId, CancellationToken abbruch = default)
    {
        await KasseAsync(id, abbruch);
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        if (!await Offene().AnyAsync(b => b.Id == buchungId && !db.Q<Buchungskategorie>().Any(k => k.Id == b.BuchungskategorieId && k.FuerSpenden), abbruch))
        {
            throw new FachlicherFehler("BUCHUNG_PASST_NICHT", "Diese Buchung ist storniert oder eine Spende.");
        }

        if (await db.Q<Foerderbuchung>().AnyAsync(z => z.BuchungId == buchungId && z.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("SCHON_GEFOERDERT", "Diese Buchung gehört schon zu einer Förderung. Doppelt nachweisen geht nicht.");
        }

        var z = new Foerderbuchung { FoerderantragId = id, BuchungId = buchungId };
        z.AngelegtVon(db.NeuerVorgang("Buchung der Förderung zugeordnet", ausfuehrung, zeit));
        db.Add(z);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return Schritte(id, "Zugeordnet.", "Zum Antrag");
    }

    public async Task<NaechsteSchritte> LoesenAsync(Guid zuordnungId, CancellationToken abbruch = default)
    {
        var z = await db.Q<Foerderbuchung>().FirstOrDefaultAsync(x => x.Id == zuordnungId && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diese Zuordnung gibt es nicht (mehr).");
        await KasseAsync(z.FoerderantragId, abbruch);
        z.BeendetVon(db.NeuerVorgang("Zuordnung zur Förderung gelöst", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return Schritte(z.FoerderantragId, "Gelöst.", "Zum Antrag");
    }

    /// <summary>Verwendungsnachweis als Tabelle: jede Einnahme und Ausgabe mit Buchungsnummer und Zahl der Belege.</summary>
    public async Task<byte[]> NachweisAsync(Guid id, CancellationToken abbruch = default)
    {
        await KasseAsync(id, abbruch);
        var mittel = await MittelAsync(id, abbruch);
        var text = new StringBuilder("Buchung;Tag;Kategorie;Text;Einnahme;Ausgabe;Belege\r\n");
        foreach (var m in mittel)
        {
            text.AppendJoin(';', $"B{m.Nummer}", m.Tag.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture), Csv.Feld(m.Kategorie), Csv.Feld(m.Text), Zahl(Math.Max(0, m.BetragCent)), Zahl(Math.Max(0, -m.BetragCent)), m.Belege).Append("\r\n");
        }

        text.AppendJoin(';', "Summe", "", "", "", Zahl(mittel.Where(m => m.BetragCent > 0).Sum(m => m.BetragCent)), Zahl(-mittel.Where(m => m.BetragCent < 0).Sum(m => m.BetragCent)), "").Append("\r\n");
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text.ToString())];

        static string Zahl(long cent) => (cent / 100m).ToString("0.00", CultureInfo.GetCultureInfo("de-DE"));
    }

    // ---- Zahlen für Anträge ----

    /// <summary>Zusammengefasste Zahlen für Anträge (UC-2407): keine Namen, kleine Gruppen ohne Zahl.</summary>
    public async Task<Antragszahlen> ZahlenAsync(DateOnly stichtag, CancellationToken abbruch = default)
    {
        await RechtAsync(abbruch);
        if (stichtag > Heute)
        {
            throw new FachlicherFehler("TAG_UNGUELTIG", "Der Stichtag liegt in der Zukunft.");
        }

        var s = await StatistikDienst.RechnenAsync(db, stichtag, Heute, abbruch);
        var ab = stichtag.AddYears(-1);
        var minuten = await (from p in db.Q<Abrechnungsposition>()
                             join v in db.Q<Verguetungsabrechnung>() on p.VerguetungsabrechnungId equals v.Id
                             where v.BeendetDurchId == null && p.Tag > ab && p.Tag <= stichtag
                             select p.Minuten ?? 0).SumAsync(abbruch);
        return new(stichtag, s.Gesamt, Verdecken(s.Alter.Select(a => (Anzeige.Text(a.Gruppe), a.Summe)).ToList()), Verdecken(s.Abteilungen), s.Anwesenheit, minuten, s.Arbeitsminuten, s.Helfende);
    }

    /// <summary>
    /// Gruppen unter <see cref="Sponsoringregeln.KleinsteGruppe"/> bekommen keine Zahl. Fehlt nur eine, ließe sie sich aus der Gesamtzahl ausrechnen; dann fehlt auch die nächstgrößere.
    /// </summary>
    internal static IReadOnlyList<Antragsgruppe> Verdecken(IReadOnlyList<(string Name, int Anzahl)> gruppen)
    {
        var verdeckt = gruppen.Where(g => g.Anzahl is > 0 and < Sponsoringregeln.KleinsteGruppe).Select(g => g.Name).ToHashSet();
        if (verdeckt.Count == 1 && gruppen.Where(g => g.Anzahl >= Sponsoringregeln.KleinsteGruppe).OrderBy(g => g.Anzahl).Select(g => g.Name).FirstOrDefault() is { } naechste)
        {
            verdeckt.Add(naechste);
        }

        return gruppen.Select(g => new Antragsgruppe(g.Name, verdeckt.Contains(g.Name) ? null : g.Anzahl)).ToList();
    }

    private static NaechsteSchritte Schritte(Guid id, string text, string weiter) => NaechsteSchritte.Mit(text, new Folgeschritt(weiter, $"/foerderung/{id}", true));
}
