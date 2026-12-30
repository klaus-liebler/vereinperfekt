using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Finanzen;

/// <summary>Person oder Organisation; genau eines ist gesetzt.</summary>
public sealed record Spender(Guid? PersonId, Guid? OrganisationId);

public sealed record Spendertreffer(Spender Spender, string Name, string? Ort);

/// <param name="BuchungId">Buchung in einer Spendenkategorie.</param>
/// <param name="Nummer">Buchungsnummer.</param>
/// <param name="Tag">Tag des Eingangs.</param>
/// <param name="BetragCent">Betrag.</param>
/// <param name="Angaben">Was die Bank oder die Kasse dazu notiert hat.</param>
/// <param name="SpendeId">Leer, solange niemand zugeordnet ist.</param>
/// <param name="Spender">Name.</param>
/// <param name="Zweck">Wunsch.</param>
/// <param name="NennungErlaubt">Darf öffentlich genannt werden.</param>
/// <param name="Gedankt">Tag des Danks.</param>
/// <param name="Bestaetigung">Nummer der gültigen Bestätigung.</param>
/// <param name="Vorschlag">Wer es nach Konto oder Name sein könnte.</param>
public sealed record Spendenzeile(Guid BuchungId, int Nummer, DateOnly Tag, long BetragCent, string Angaben, Guid? SpendeId, string? Spender, string? Zweck, bool NennungErlaubt,
    DateOnly? Gedankt, int? Bestaetigung, Spendertreffer? Vorschlag, Guid? KampagneId = null);

/// <summary>Noch nicht bestätigte Zuwendungen eines Jahres.</summary>
public sealed record Zuwendende(Spender Spender, string Name, long SpendenCent, long BeitraegeCent, bool AnschriftFehlt);

/// <param name="ZuVielCent">So viel der bestätigten Beiträge ging später zurück (FA-2108); 0 = alles in Ordnung.</param>
public sealed record Bestaetigungszeile(Guid Id, int Nummer, DateOnly Tag, string Name, long BetragCent, bool Zurueckgenommen, long ZuVielCent = 0);

public sealed record Spendenansicht(IReadOnlyList<Spendenzeile> Spenden, IReadOnlyList<Zuwendende> Offen, IReadOnlyList<Bestaetigungszeile> Bestaetigungen, Freigabe DarfBestaetigen);

public sealed record Spendenangaben(Bescheidart Bescheid, string Finanzamt, string Steuernummer, DateOnly BescheidVom, string? Veranlagungszeitraum, string Zwecke, bool BeitraegeAbziehbar,
    string Strasse, string Postleitzahl, string Ort, string? ErstattungLaut = null, DateOnly? ErstattungSeit = null, DateOnly? MaschinellSeit = null);

/// <summary>Angaben zu einer neuen Spenderin, einem Spender oder einer Firma; mit <paramref name="Firma"/> bleiben die Namen leer.</summary>
public sealed record Spenderentwurf(string? Firma, string? Vorname, string? Nachname, string Strasse, string Postleitzahl, string Ort, string? Mail);

/// <summary>
/// Spenden zuordnen, danken und bestätigen (Modul 21). Grundlage sind Buchungen in einer Kategorie für Spenden. ⚑ Der Text der Bestätigung muss vor
/// dem ersten Einsatz mit dem amtlichen Muster des Bundesfinanzministeriums verglichen werden.
/// </summary>
public sealed partial class SpendenDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, Postausgang postausgang, IPdfErzeuger pdf)
{
    public static readonly (string Betreff, string Text) Dankvorgabe = ("Danke für Ihre Spende",
        "{Anrede},\n\nherzlichen Dank für Ihre Spende über {Betrag} vom {Datum}{Zweck}. Sie helfen uns damit sehr.\n\n" +
        "Brauchen Sie eine Zuwendungsbestätigung für das Finanzamt? Melden Sie sich gern bei uns.\n\nMit freundlichen Grüßen\n{Unterschrift}\n{Verein}");

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    public Task<Freigabe> DarfFuehrenAsync(CancellationToken abbruch = default) => Kassenrechte.FuehrenAsync(db, ausfuehrung, Heute, abbruch);

    // ---- Ansicht ----

    public async Task<Spendenansicht> AnsichtAsync(int jahr, CancellationToken abbruch = default)
    {
        (await Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        var (von, bis) = (new DateOnly(jahr, 1, 1), new DateOnly(jahr, 12, 31));
        var zeilen = await (from b in Spendenbuchungen()
                            where b.Tag >= von && b.Tag <= bis
                            join u in db.Q<Kontoumsatz>() on b.KontoumsatzId equals u.Id into us
                            from u in us.DefaultIfEmpty()
                            join s in db.Q<Spende>().Where(s => s.BeendetDurchId == null) on b.Id equals s.BuchungId into ss
                            from s in ss.DefaultIfEmpty()
                            orderby b.Nummer descending
                            select new
                            {
                                b.Id, b.Nummer, b.Tag, b.BetragCent, b.Text, u.Gegenname, u.Verwendungszweck, u.GegenIban, Spende = s,
                                Gedankt = db.Q<Spendendank>().Where(d => d.SpendeId == s.Id).Select(d => (DateTimeOffset?)d.Vorgang.Zeitpunkt).FirstOrDefault(),
                                Bestaetigt = (from p in db.Q<Bestaetigungsposition>()
                                              join z in db.Q<Zuwendungsbestaetigung>() on p.ZuwendungsbestaetigungId equals z.Id
                                              where p.SpendeId == s.Id && z.BeendetDurchId == null
                                              select (int?)z.Nummer).FirstOrDefault(),
                            }).AsNoTracking().ToListAsync(abbruch);
        var offen = await OffeneAsync(jahr, null, abbruch);
        var nummern = await BestaetigungenAsync(von, bis, abbruch);
        var zuViel = await ZuVielBestaetigtAsync(db, abbruch);
        var ibans = zeilen.Where(z => z.Spende is null).Select(z => z.GegenIban).OfType<string>().Distinct().ToList();
        var fruehere = (await (from s in db.Q<Spende>()
                               join b in db.Q<Buchung>() on s.BuchungId equals b.Id
                               join u in db.Q<Kontoumsatz>() on b.KontoumsatzId equals u.Id
                               where s.BeendetDurchId == null && s.SpenderGeloeschtDurchId == null && u.GegenIban != null && ibans.Contains(u.GegenIban)
                               select new { u.GegenIban, b.Nummer, s.SpenderPersonId, s.OrganisationId }).ToListAsync(abbruch))
            .GroupBy(x => x.GegenIban!).ToDictionary(g => g.Key, g => g.MaxBy(x => x.Nummer) is { } x ? new Spender(x.SpenderPersonId, x.OrganisationId) : null);
        var nachName = new Dictionary<string, Spender>();
        foreach (var name in zeilen.Where(z => z.Spende is null).Select(z => z.Gegenname).OfType<string>().Distinct())
        {
            // Nur ein einziger, genau passender Name ist ein brauchbarer Vorschlag.
            if ((await TrefferAsync(name, true, abbruch)) is [var einer])
            {
                nachName[name] = einer.Spender;
            }
        }

        Spender? Vorschlag(string? iban, string? name) => (iban is null ? null : fruehere.GetValueOrDefault(iban)) ?? (name is null ? null : nachName.GetValueOrDefault(name));
        var alle = zeilen.Select(z => z.Spende is { } s ? Aus(s) : Vorschlag(z.GegenIban, z.Gegenname)).OfType<Spender>()
            .Concat(offen.Select(o => o.Spender)).Concat(nummern.Select(n => n.Spender)).Distinct().ToList();
        var namen = await NamenAsync(alle, abbruch);
        var anschriften = await AnschriftenAsync(offen.Select(o => o.Spender).Distinct().ToList(), abbruch);
        return new(zeilen.Select(z => new Spendenzeile(z.Id, z.Nummer, z.Tag, z.BetragCent, z.Text ?? string.Join(": ", new[] { z.Gegenname, z.Verwendungszweck }.Where(t => !string.IsNullOrWhiteSpace(t))),
                z.Spende?.Id, z.Spende is null ? null : namen[Aus(z.Spende)], z.Spende?.Zweck, z.Spende?.NennungErlaubt ?? false, z.Gedankt is { } g ? DateOnly.FromDateTime(Vereinszeit.Lokal(g)) : null, z.Bestaetigt,
                z.Spende is null && Vorschlag(z.GegenIban, z.Gegenname) is { } v ? new(v, namen[v], null) : null, z.Spende?.SpendenkampagneId)).ToList(),
            offen.GroupBy(o => o.Spender).Select(g => new Zuwendende(g.Key, namen[g.Key], g.Where(o => o.SpendeId is not null).Sum(o => o.Cent), g.Where(o => o.SpendeId is null).Sum(o => o.Cent),
                !anschriften.ContainsKey(g.Key))).OrderBy(z => z.Name, StringComparer.CurrentCulture).ToList(),
            nummern.Select(n => new Bestaetigungszeile(n.Id, n.Nummer, n.Tag, namen[n.Spender], n.Cent, n.Beendet, zuViel.GetValueOrDefault(n.Id))).ToList(),
            await DarfBestaetigenAsync(abbruch));
    }

    /// <summary>Einnahmen in einer Spendenkategorie, die nicht storniert sind.</summary>
    private IQueryable<Buchung> Spendenbuchungen() =>
        from b in db.Q<Buchung>()
        join k in db.Q<Buchungskategorie>() on b.BuchungskategorieId equals k.Id
        where k.FuerSpenden && b.BetragCent > 0 && b.StornierteBuchungId == null && !db.Q<Buchung>().Any(x => x.StornierteBuchungId == b.Id)
        select b;

    private static Spender Aus(Spende s) => new(s.SpenderPersonId, s.OrganisationId);

    private sealed record Bestaetigt(Guid Id, int Nummer, DateOnly Tag, Spender Spender, long Cent, bool Beendet);

    private async Task<List<Bestaetigt>> BestaetigungenAsync(DateOnly von, DateOnly bis, CancellationToken abbruch)
    {
        // Wer die Bestätigung bekommen hat und über welchen Betrag, folgt aus den Positionen. Gezeigt wird nach dem Jahr der Zuwendung.
        // Eine spätere Rückzahlung, die schon abgezogen ist, zählt nicht für ihr eigenes Jahr.
        var imJahr = from p in db.Q<Bestaetigungsposition>()
                     where db.Q<Spende>().Any(s => s.Id == p.SpendeId && db.Q<Buchung>().Any(b => b.Id == s.BuchungId && b.Tag >= von && b.Tag <= bis))
                           || db.Q<Sachspende>().Any(s => s.Id == p.SachspendeId && s.Tag >= von && s.Tag <= bis)
                           || db.Q<Zahlung>().Any(z => z.Id == p.ZahlungId && z.BetragCent > 0 && z.Buchungstag >= von && z.Buchungstag <= bis)
                     select p.ZuwendungsbestaetigungId;
        var positionen = await (from p in db.Q<Bestaetigungsposition>()
                                join z in db.Q<Zuwendungsbestaetigung>() on p.ZuwendungsbestaetigungId equals z.Id
                                join sa in db.Q<Sachspende>() on p.SachspendeId equals sa.Id into sas
                                from sa in sas.DefaultIfEmpty()
                                join s in db.Q<Spende>() on p.SpendeId equals s.Id into ss
                                from s in ss.DefaultIfEmpty()
                                join b in db.Q<Buchung>() on s.BuchungId equals b.Id into bs
                                from b in bs.DefaultIfEmpty()
                                join za in db.Q<Zahlung>() on p.ZahlungId equals za.Id into zas
                                from za in zas.DefaultIfEmpty()
                                join f in db.Q<Forderung>() on za.ForderungId equals f.Id into fs
                                from f in fs.DefaultIfEmpty()
                                where imJahr.Contains(z.Id)
                                select new
                                {
                                    z.Id, z.Nummer, z.Tag, Beendet = z.BeendetDurchId != null, SpenderPersonId = s.SpenderPersonId ?? sa.SpenderPersonId, OrganisationId = s.OrganisationId ?? sa.OrganisationId, Zahler = f.ZahlerPersonId,
                                    Cent = (long?)b.BetragCent ?? (long?)sa.WertCent ?? za.BetragCent,
                                }).ToListAsync(abbruch);
        return positionen.GroupBy(p => p.Id).Select(g => new Bestaetigt(g.Key, g.First().Nummer, g.First().Tag, new(g.First().SpenderPersonId ?? g.First().Zahler, g.First().OrganisationId),
            g.Sum(p => p.Cent), g.First().Beendet)).OrderByDescending(b => b.Nummer).ToList();
    }

    // ---- Spender ----

    public async Task<IReadOnlyList<Spendertreffer>> SuchenAsync(string text, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        return string.IsNullOrWhiteSpace(text) || text.Trim().Length < 2 ? [] : await TrefferAsync(text, false, abbruch);
    }

    private async Task<List<Spendertreffer>> TrefferAsync(string text, bool genau, CancellationToken abbruch)
    {
        var t = text.Trim().ToLowerInvariant();
        var personen = await db.Gueltig<Personenname>(Heute)
            .Where(n => genau ? (n.Vorname + " " + n.Nachname).ToLower() == t || (n.Nachname + ", " + n.Vorname).ToLower() == t || (n.Nachname + " " + n.Vorname).ToLower() == t
                : (n.Vorname + " " + n.Nachname).ToLower().Contains(t) || (n.Nachname + ", " + n.Vorname).ToLower().Contains(t))
            .OrderBy(n => n.Nachname).ThenBy(n => n.Vorname).Take(10).ToListAsync(abbruch);
        var firmen = await db.Q<Organisation>().AsNoTracking().Where(o => o.BeendetDurchId == null).Where(o => genau ? o.Name.ToLower() == t : o.Name.ToLower().Contains(t)).OrderBy(o => o.Name).Take(10).ToListAsync(abbruch);
        var orte = await AnschriftenAsync(personen.Select(p => new Spender(p.PersonId, null)).ToList(), abbruch);
        return personen.Select(p => new Spendertreffer(new(p.PersonId, null), p.Sortiername, orte.TryGetValue(new(p.PersonId, null), out var a) ? a.Ort : null))
            .Concat(firmen.Select(o => new Spendertreffer(new(null, o.Id), o.Name, o.Ort))).ToList();
    }

    /// <summary>Legt Nichtmitglieder und Firmen an oder ergänzt die Anschrift einer Organisation gleichen Namens.</summary>
    public async Task<Spender> AnlegenAsync(Spenderentwurf e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        var (strasse, plz, ort) = AnschriftPruefen(e.Strasse, e.Postleitzahl, e.Ort);
        var vorgang = db.NeuerVorgang("Spender angelegt", ausfuehrung, zeit);
        if (!string.IsNullOrWhiteSpace(e.Firma))
        {
            var name = e.Firma.Trim();
            var firma = await db.Q<Organisation>().FirstOrDefaultAsync(o => o.BeendetDurchId == null && o.Name.ToLower() == name.ToLower(), abbruch);
            if (firma is null)
            {
                firma = new Organisation { Name = name };
                firma.AngelegtVon(vorgang);
                db.Add(firma);
            }
            else
            {
                firma.GeaendertVon(vorgang);
            }

            (firma.Strasse, firma.Postleitzahl, firma.Ort) = (strasse, plz, ort);
            await db.SaveChangesAsync(abbruch);
            return new(null, firma.Id);
        }

        if (string.IsNullOrWhiteSpace(e.Vorname) || string.IsNullOrWhiteSpace(e.Nachname))
        {
            throw new FachlicherFehler("NAME_FEHLT", "Bitte Vor- und Nachnamen oder den Namen der Firma angeben.");
        }

        var mail = string.IsNullOrWhiteSpace(e.Mail) ? null : e.Mail.Trim();
        if (mail is not null && !System.Net.Mail.MailAddress.TryCreate(mail, out _))
        {
            throw new FachlicherFehler("MAIL_UNGUELTIG", "Die Mailadresse stimmt nicht.");
        }

        var person = new Person();
        var haushalt = new Haushalt { Bezeichnung = $"Haushalt {e.Nachname.Trim()}" };
        db.AddRange(person, haushalt, Zeitachse.Erfassen(new Personenname { PersonId = person.Id, Vorname = e.Vorname.Trim(), Nachname = e.Nachname.Trim() }, Heute, null, vorgang),
            Zeitachse.Erfassen(new Anschrift { HaushaltId = haushalt.Id, Strasse = strasse, Postleitzahl = plz, Ort = ort }, Heute, null, vorgang),
            Zeitachse.Erfassen(new Haushaltsmitgliedschaft { HaushaltId = haushalt.Id, PersonId = person.Id, Rolle = Haushaltsrolle.Erwachsen }, Heute, null, vorgang));
        if (mail is not null)
        {
            db.Add(Zeitachse.Erfassen(new Kontaktweg { PersonId = person.Id, Art = Kontaktart.Mail, Wert = mail }, Heute, null, vorgang));
        }

        await db.SaveChangesAsync(abbruch);
        return new(person.Id, null);
    }

    public async Task<NaechsteSchritte> ZuordnenAsync(Guid buchungId, Spender spender, string? zweck, bool nennungErlaubt, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(spender);
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        if (!await Spendenbuchungen().AnyAsync(b => b.Id == buchungId, abbruch))
        {
            throw new FachlicherFehler("KEINE_SPENDE", "Diese Buchung steht nicht (mehr) in einer Kategorie für Spenden.");
        }

        await SpenderPruefenAsync(spender, abbruch);

        if (zweck?.Trim().Length > 200)
        {
            throw new FachlicherFehler("ZU_LANG", "Der Zweck ist zu lang (höchstens 200 Zeichen).");
        }

        if (await db.Q<Spende>().AnyAsync(s => s.BuchungId == buchungId && s.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("SCHON_ZUGEORDNET", "Diese Spende ist schon zugeordnet.");
        }

        var spende = new Spende
        {
            BuchungId = buchungId, SpenderPersonId = spender.PersonId, OrganisationId = spender.OrganisationId, Zweck = string.IsNullOrWhiteSpace(zweck) ? null : zweck.Trim(),
            NennungErlaubt = nennungErlaubt,
        };
        spende.AngelegtVon(db.NeuerVorgang("Spende zugeordnet", ausfuehrung, zeit));
        db.Add(spende);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit("Die Spende ist zugeordnet.", new Folgeschritt("Danken", "/finanzen/spenden", true));
    }

    private async Task SpenderPruefenAsync(Spender spender, CancellationToken abbruch)
    {
        if ((spender.PersonId is null) == (spender.OrganisationId is null)
            || !(spender.PersonId is { } p ? await db.Q<Person>().AnyAsync(x => x.Id == p, abbruch) : await db.Q<Organisation>().AnyAsync(x => x.Id == spender.OrganisationId, abbruch)))
        {
            throw new FachlicherFehler("SPENDER_FEHLT", "Bitte wählen, wer gespendet hat.");
        }
    }

    public async Task<NaechsteSchritte> NennungAendernAsync(Guid spendeId, bool erlaubt, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        var s = await SpendeAsync(spendeId, abbruch);
        s.NennungErlaubt = erlaubt;
        s.GeaendertVon(db.NeuerVorgang(erlaubt ? "Nennung als Spender erlaubt" : "Nennung als Spender widerrufen", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit(erlaubt ? "Darf öffentlich genannt werden." : "Wird nicht öffentlich genannt.", new Folgeschritt("Spenden", "/finanzen/spenden", true));
    }

    /// <summary>Falsch zugeordnet: geht nur, solange nichts bestätigt ist.</summary>
    public async Task<NaechsteSchritte> LoesenAsync(Guid spendeId, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var s = await SpendeAsync(spendeId, abbruch);
        if (s.AusVerzicht)
        {
            throw new FachlicherFehler("AUS_VERZICHT", "Diese Spende ist der Verzicht auf eine Auslage oder Vergütung. Stimmt sie nicht, bitte die Buchung stornieren.", abhilfe: new("Buchungen", "finanzen/buchungen"));
        }

        await BeendenAsync(db, s, db.NeuerVorgang("Spende gelöst", ausfuehrung, zeit), abbruch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit("Die Zuordnung ist aufgehoben.", new Folgeschritt("Neu zuordnen", "/finanzen/spenden", true));
    }

    /// <summary>Auch beim Storno der Buchung: Eine bestätigte Spende darf nicht verschwinden.</summary>
    internal static async Task BeendenAsync(Datenbank db, Spende spende, Vorgang vorgang, CancellationToken abbruch)
    {
        var nummer = await (from p in db.Q<Bestaetigungsposition>()
                            join z in db.Q<Zuwendungsbestaetigung>() on p.ZuwendungsbestaetigungId equals z.Id
                            where p.SpendeId == spende.Id && z.BeendetDurchId == null
                            select (int?)z.Nummer).FirstOrDefaultAsync(abbruch);
        if (nummer is not null)
        {
            throw new FachlicherFehler("SCHON_BESTAETIGT", $"Für diese Spende gibt es die Zuwendungsbestätigung Z{nummer}. Bitte zuerst das Original zurückholen und die Bestätigung zurücknehmen.",
                abhilfe: new("Spenden", "finanzen/spenden"));
        }

        spende.BeendetVon(vorgang);
    }

    private async Task<Spende> SpendeAsync(Guid id, CancellationToken abbruch) =>
        await db.Q<Spende>().FirstOrDefaultAsync(s => s.Id == id && s.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("SPENDE_UNBEKANNT", "Diese Spende gibt es nicht (mehr).");

    // ---- Dank ----

    public async Task<(string Betreff, string Text)> DankvorlageAsync(CancellationToken abbruch = default)
    {
        (await Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        return await db.Gueltig<Textvorlage>(Heute).FirstOrDefaultAsync(v => v.Art == Textvorlagenart.Spendendank, abbruch) is { } v ? (v.Betreff, v.Text) : Dankvorgabe;
    }

    public async Task<NaechsteSchritte> DankvorlageAendernAsync(string betreff, string text, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        if (string.IsNullOrWhiteSpace(betreff) || string.IsNullOrWhiteSpace(text) || betreff.Length > 200 || text.Length > 4000)
        {
            throw new FachlicherFehler("VORLAGE_UNGUELTIG", "Bitte Betreff (höchstens 200 Zeichen) und Text (höchstens 4000 Zeichen) angeben.");
        }

        if (System.Text.RegularExpressions.Regex.Matches(text, @"\{(\w+)\}").Select(m => m.Groups[1].Value).FirstOrDefault(p => !Platzhalter.Contains(p)) is { } fremd)
        {
            throw new FachlicherFehler("PLATZHALTER_UNBEKANNT", $"Den Platzhalter {{{fremd}}} gibt es nicht. Möglich sind: {string.Join(", ", Platzhalter)}.");
        }

        var verein = await VereinAsync(abbruch);
        var bisher = await db.Q<Textvorlage>().Where(v => v.EinheitId == verein && v.Art == Textvorlagenart.Spendendank && v.ErsetztDurchId == null).ToListAsync(abbruch);
        db.Anwenden(Zeitachse.Setzen(bisher, new Textvorlage { EinheitId = verein, Art = Textvorlagenart.Spendendank, Betreff = betreff.Trim(), Text = text.Trim().ReplaceLineEndings("\n") }, Heute, null,
            db.NeuerVorgang("Dankesbrief geändert", ausfuehrung, zeit), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Der Dankesbrief ist gespeichert.", new Folgeschritt("Spenden", "/finanzen/spenden", true));
    }

    public static readonly IReadOnlyList<string> Platzhalter = ["Anrede", "Name", "Betrag", "Datum", "Zweck", "Unterschrift", "Verein"];

    /// <summary>Dankt per Mail über den Postausgang.</summary>
    public async Task<NaechsteSchritte> DankenAsync(Guid spendeId, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var s = await SpendeAsync(spendeId, abbruch);
        if (await db.Q<Spendendank>().AnyAsync(d => d.SpendeId == spendeId, abbruch))
        {
            throw new FachlicherFehler("SCHON_GEDANKT", "Für diese Spende ist schon gedankt.");
        }

        if (s.SpenderPersonId is not { } person || !(await postausgang.MailadressenAsync([person], abbruch)).TryGetValue(person, out var adresse))
        {
            throw new FachlicherFehler("KEINE_MAIL", "Es ist keine Mailadresse bekannt. Bitte den Brief drucken.");
        }

        var (betreff, text) = await DanktextAsync(await AnlassAsync(s, abbruch), "", abbruch);
        var vorgang = db.NeuerVorgang("Für Spende gedankt", ausfuehrung, zeit);
        var dank = new Spendendank { SpendeId = spendeId, PostausgangseintragId = postausgang.Einstellen(vorgang, person, Zustellweg.Mail, adresse, betreff, text, "Spendendank").Id };
        dank.Durch(vorgang);
        db.Add(dank);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit("Der Dank geht per Mail hinaus.", new Folgeschritt("Postausgang ansehen", "/postausgang", true));
    }

    /// <summary>Dankesbrief zum Drucken; beim ersten Mal gilt die Spende damit als bedankt.</summary>
    public async Task<byte[]> DankbriefAsync(Guid spendeId, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var s = await SpendeAsync(spendeId, abbruch);
        var datei = await BriefAsync(await AnlassAsync(s, abbruch), abbruch);
        if (!await db.Q<Spendendank>().AnyAsync(d => d.SpendeId == spendeId, abbruch))
        {
            var dank = new Spendendank { SpendeId = spendeId };
            dank.Durch(db.NeuerVorgang("Dankesbrief gedruckt", ausfuehrung, zeit));
            db.Add(dank);
            await db.SaveChangesAsync(abbruch);
        }

        await transaktion.CommitAsync(abbruch);
        return datei;
    }

    /// <param name="Was">Betrag oder Gegenstand.</param>
    private sealed record Dankanlass(Spender Spender, string Was, DateOnly Tag, string? Zweck);

    private async Task<Dankanlass> AnlassAsync(Spende s, CancellationToken abbruch)
    {
        var b = await db.Q<Buchung>().Where(b => b.Id == s.BuchungId).Select(b => new { b.BetragCent, b.Tag }).FirstAsync(abbruch);
        return new(Aus(s), Geld.Text(b.BetragCent), b.Tag, s.Zweck);
    }

    /// <summary>Steht im Text vor dem Namen, wo im Brief das Bild der Unterschrift hinkommt.</summary>
    private const string Bildstelle = "\u0001";

    private async Task<byte[]> BriefAsync(Dankanlass d, CancellationToken abbruch)
    {
        var bild = await UnterschriftAsync(abbruch);
        var (betreff, text) = await DanktextAsync(d, bild is null ? "" : Bildstelle, abbruch);
        var (absender, ort) = await Briefe.BriefkopfAsync(db, Heute, abbruch);
        return pdf.Erzeugen(new Schriftstueck(absender, await AnschriftfeldAsync(d.Spender, abbruch), $"{ort}, {Heute:dd.MM.yyyy}", betreff, text.Split("\n\n").SelectMany(a =>
            a.Split(Bildstelle, 2) is [var davor, var danach] ? new[] { new Absatz(davor.TrimEnd()), new Absatz(danach, Bild: bild) } : [new Absatz(a)]).ToList()));
    }

    private async Task<(string Betreff, string Text)> DanktextAsync(Dankanlass d, string vorUnterschrift, CancellationToken abbruch)
    {
        var name = (await AnzeigenamenAsync([d.Spender], abbruch))[d.Spender];
        var anrede = "Guten Tag";
        if (d.Spender.PersonId is { } p)
        {
            var nachname = await db.Gueltig<Personenname>(Heute).Where(n => n.PersonId == p).Select(n => n.Nachname).FirstOrDefaultAsync(abbruch);
            anrede += (await db.Gueltig<Personenkern>(Heute).Where(k => k.PersonId == p).Select(k => (Geschlecht?)k.Geschlecht).FirstOrDefaultAsync(abbruch)) switch
            {
                Geschlecht.Weiblich => $" Frau {nachname}",
                Geschlecht.Maennlich => $" Herr {nachname}",
                _ => $" {name}",
            };
        }

        var ich = await EigenerNameAsync(abbruch);
        var werte = new Dictionary<string, string>
        {
            ["Anrede"] = anrede, ["Name"] = name, ["Betrag"] = d.Was, ["Datum"] = $"{d.Tag:dd.MM.yyyy}", ["Zweck"] = d.Zweck is { } z ? $" für „{z}“" : "",
            ["Unterschrift"] = vorUnterschrift + ich, ["Verein"] = await VereinsprofilDienst.VereinsnameAsync(db, Heute, abbruch),
        };
        var (betreff, text) = await DankvorlageAsync(abbruch);
        // In einem Durchgang, damit Angaben mit geschweiften Klammern nicht selbst ersetzt werden.
        string Fuellen(string t) => System.Text.RegularExpressions.Regex.Replace(t, @"\{(\w+)\}", m => werte.GetValueOrDefault(m.Groups[1].Value, m.Value));
        return (Fuellen(betreff).Replace(Bildstelle, "", StringComparison.Ordinal), Fuellen(text));
    }

    // ---- Angaben des Vereins ----

    public async Task<Spendenangaben?> AngabenAsync(CancellationToken abbruch = default)
    {
        (await Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        var g = await db.Gueltig<Gemeinnuetzigkeit>(Heute).FirstOrDefaultAsync(abbruch);
        var a = await db.Gueltig<Vereinsanschrift>(Heute).FirstOrDefaultAsync(abbruch);
        return g is null ? null : new(g.Bescheid, g.Finanzamt, g.Steuernummer, g.BescheidVom, g.Veranlagungszeitraum, g.Zwecke, g.BeitraegeAbziehbar, a?.Strasse ?? "", a?.Postleitzahl ?? "", a?.Ort ?? "", g.ErstattungLaut, g.ErstattungSeit, g.MaschinellSeit);
    }

    public async Task<NaechsteSchritte> AngabenAendernAsync(Spendenangaben e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        var (strasse, plz, ort) = AnschriftPruefen(e.Strasse, e.Postleitzahl, e.Ort);
        if (new[] { e.Finanzamt, e.Steuernummer, e.Zwecke }.Any(string.IsNullOrWhiteSpace) || e.Zwecke.Length > 400 || e.BescheidVom > Heute || e.BescheidVom.Year < 2000)
        {
            throw new FachlicherFehler("ANGABE_FEHLT", "Bitte Finanzamt, Steuernummer, Zwecke und das Datum des Bescheids angeben, so wie sie im Bescheid stehen.");
        }

        if (e.Bescheid == Bescheidart.Freistellung && string.IsNullOrWhiteSpace(e.Veranlagungszeitraum))
        {
            throw new FachlicherFehler("ZEITRAUM_FEHLT", "Bitte den letzten Veranlagungszeitraum aus dem Bescheid angeben, zum Beispiel „2022 bis 2024“.");
        }

        var laut = string.IsNullOrWhiteSpace(e.ErstattungLaut) ? null : e.ErstattungLaut.Trim();
        if (laut?.Length > 200 || (laut is null) != (e.ErstattungSeit is null) || e.ErstattungSeit > Heute)
        {
            throw new FachlicherFehler("ANSPRUCH_UNVOLLSTAENDIG", "Für den Verzicht als Spende bitte die Regelung nennen (höchstens 200 Zeichen) und seit wann sie gilt, oder beides leer lassen.");
        }

        if (e.MaschinellSeit is { } anzeige && (anzeige > Heute || anzeige.Year < 2000))
        {
            throw new FachlicherFehler("ANZEIGE_UNGUELTIG", "Bitte das Datum angeben, an dem Sie dem Finanzamt das maschinelle Verfahren angezeigt haben, oder das Feld leer lassen.");
        }

        var verein = await VereinAsync(abbruch);
        var vorgang = db.NeuerVorgang("Angaben zur Gemeinnützigkeit geändert", ausfuehrung, zeit);
        var bisher = await db.Q<Gemeinnuetzigkeit>().Where(g => g.EinheitId == verein && g.ErsetztDurchId == null).ToListAsync(abbruch);
        db.Anwenden(Zeitachse.Setzen(bisher, new Gemeinnuetzigkeit
        {
            EinheitId = verein, Bescheid = e.Bescheid, Finanzamt = e.Finanzamt.Trim(), Steuernummer = e.Steuernummer.Trim(), BescheidVom = e.BescheidVom,
            Veranlagungszeitraum = e.Bescheid == Bescheidart.Freistellung ? e.Veranlagungszeitraum!.Trim() : null, Zwecke = e.Zwecke.Trim(), BeitraegeAbziehbar = e.BeitraegeAbziehbar,
            ErstattungLaut = laut, ErstattungSeit = e.ErstattungSeit, MaschinellSeit = e.MaschinellSeit,
        }, Heute, null, vorgang, Erfassungsart.AenderungAbDatum));
        var anschriften = await db.Q<Vereinsanschrift>().Where(a => a.EinheitId == verein && a.ErsetztDurchId == null).ToListAsync(abbruch);
        if (!anschriften.Any(a => a.GiltAm(Heute) && (a.Strasse, a.Postleitzahl, a.Ort) == (strasse, plz, ort)))
        {
            db.Anwenden(Zeitachse.Setzen(anschriften, new Vereinsanschrift { EinheitId = verein, Strasse = strasse, Postleitzahl = plz, Ort = ort }, Heute, null, vorgang, Erfassungsart.AenderungAbDatum));
        }

        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Die Angaben sind gespeichert.", new Folgeschritt("Spenden", "/finanzen/spenden", true));
    }

    // ---- Bestätigung ----

    /// <summary>Ob der Verein gerade Zuwendungsbestätigungen ausstellen darf (§ 63 Abs. 5 AO).</summary>
    public async Task<Freigabe> DarfBestaetigenAsync(CancellationToken abbruch = default)
    {
        if (await DarfFuehrenAsync(abbruch) is { Erlaubt: false } nein)
        {
            return nein;
        }

        if ((await VereinsprofilDienst.ProfilAsync(db, Heute, abbruch)).Vorlage.Art == Vereinsart.Partei)
        {
            return Freigabe.Nein("PARTEI", "Für Parteien gilt ein anderes Muster (§ 34g EStG). Das stellt die Partei selbst aus.");
        }

        var g = await db.Gueltig<Gemeinnuetzigkeit>(Heute).FirstOrDefaultAsync(abbruch);
        return g is null || !await db.Gueltig<Vereinsanschrift>(Heute).AnyAsync(abbruch)
            ? Freigabe.Nein("KEIN_BESCHEID", "Bitte zuerst die Angaben aus dem Freistellungsbescheid und die Anschrift des Vereins eintragen.", "Kassenwart/in")
            : g.BestaetigenBis < Heute
                ? Freigabe.Nein("BESCHEID_ABGELAUFEN", $"Der Bescheid vom {g.BescheidVom:dd.MM.yyyy} ist zu alt. Bestätigungen waren damit bis {g.BestaetigenBis:dd.MM.yyyy} erlaubt.", "Kassenwart/in")
                : Freigabe.Ja;
    }

    /// <param name="Text">Art der Zuwendung.</param>
    /// <param name="Verzicht">Verzicht auf die Erstattung von Aufwendungen; auch das ist eine Geldzuwendung, muss aber genannt sein.</param>
    private sealed record Zuwendung(Spender Spender, Guid? SpendeId, IReadOnlyList<Guid> Zahlungen, DateOnly Tag, long Cent, string Text, bool Verzicht = false);

    /// <summary>Zugeordnete Spenden und, wo abziehbar, gezahlte Beiträge des Jahres ohne gültige Bestätigung.</summary>
    private async Task<List<Zuwendung>> OffeneAsync(int jahr, Spender? nur, CancellationToken abbruch)
    {
        var (von, bis) = (new DateOnly(jahr, 1, 1), new DateOnly(jahr, 12, 31));
        var bestaetigt = from p in db.Q<Bestaetigungsposition>()
                         join z in db.Q<Zuwendungsbestaetigung>() on p.ZuwendungsbestaetigungId equals z.Id
                         where z.BeendetDurchId == null
                         select p;
        var spenden = await (from s in db.Q<Spende>()
                             join b in db.Q<Buchung>() on s.BuchungId equals b.Id
                             where s.BeendetDurchId == null && s.SpenderGeloeschtDurchId == null && b.Tag >= von && b.Tag <= bis && !bestaetigt.Any(p => p.SpendeId == s.Id)
                             select new { Spende = s, b.Tag, b.BetragCent }).AsNoTracking().ToListAsync(abbruch);
        var liste = spenden.Select(s => new Zuwendung(Aus(s.Spende), s.Spende.Id, [], s.Tag, s.BetragCent, "Geldzuwendung", s.Spende.AusVerzicht)).ToList();
        if (await db.Gueltig<Gemeinnuetzigkeit>(Heute).AnyAsync(g => g.BeitraegeAbziehbar, abbruch))
        {
            var zahlungen = await (from z in db.Q<Zahlung>()
                                   join f in db.Q<Forderung>() on z.ForderungId equals f.Id
                                   // Auch was später zurückging, mindert den Beitrag dieses Jahres
                                   where z.Buchungstag >= von && (z.Buchungstag <= bis || z.BetragCent < 0) && !bestaetigt.Any(p => p.ZahlungId == z.Id)
                                         // Startgeld und Shop sind das Entgelt für eine Leistung, keine Zuwendung.
                                         && f.ZahlerPersonId != null
                                         && !db.Q<Forderungsposition>().Any(p => p.ForderungId == f.Id && p.Art == Positionsart.Ware)
                                         // Der Ersatz für Pflichtstunden und der Beitrag je besuchtem Termin gelten hier nicht als abziehbarer Beitrag (⚑ prüfen).
                                         && !db.Q<Beitragslauf>().Any(l => l.Id == f.BeitragslaufId && l.Art != Laufart.Beitrag)
                                   select new { z.Id, z.ForderungId, z.Buchungstag, z.BetragCent, f.ZahlerPersonId }).ToListAsync(abbruch);
            // Je Forderung zählt, was nach Rücklastschriften und Erstattungen geblieben ist.
            liste.AddRange(zahlungen.GroupBy(z => z.ForderungId).Where(g => g.Sum(z => z.BetragCent) > 0 && g.Any(z => z.BetragCent > 0 && z.Buchungstag <= bis))
                .Select(g => new Zuwendung(new(g.First().ZahlerPersonId, null), null, g.Select(z => z.Id).ToList(), g.Where(z => z.BetragCent > 0).Max(z => z.Buchungstag), g.Sum(z => z.BetragCent), "Mitgliedsbeitrag")));
        }

        return liste.Where(z => nur is null || z.Spender == nur).OrderBy(z => z.Tag).ToList();
    }

    /// <summary>Eine Bestätigung über alles, was für das Jahr noch offen ist: eine Zuwendung einzeln, mehrere als Sammelbestätigung.</summary>
    public async Task<(Guid Id, NaechsteSchritte Schritte)> BestaetigenAsync(int jahr, Spender spender, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(spender);
        (await DarfBestaetigenAsync(abbruch)).Sicherstellen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var zuwendungen = await OffeneAsync(jahr, spender, abbruch);
        if (zuwendungen.Count == 0)
        {
            throw new FachlicherFehler("NICHTS_OFFEN", "Für dieses Jahr ist schon alles bestätigt.");
        }

        var nummer = await NaechsteNummerAsync(abbruch);
        var schluss = await SchlussAsync(abbruch);
        var z = new Zuwendungsbestaetigung { Nummer = nummer, Tag = Heute, Inhalt = pdf.Erzeugen(await SchriftstueckAsync(nummer, jahr, spender, zuwendungen, schluss, abbruch)) };
        z.AngelegtVon(db.NeuerVorgang("Zuwendungsbestätigung ausgestellt", ausfuehrung, zeit));
        db.Add(z);
        db.AddRange(zuwendungen.SelectMany(x => x.SpendeId is { } s ? [new Bestaetigungsposition { ZuwendungsbestaetigungId = z.Id, SpendeId = s }]
            : x.Zahlungen.Select(za => new Bestaetigungsposition { ZuwendungsbestaetigungId = z.Id, ZahlungId = za })));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return (z.Id, NaechsteSchritte.Mit(Ausgestellt(nummer, schluss), new Folgeschritt("Bestätigungen", "/finanzen/spenden", true)));
    }

    public async Task<(string Name, byte[] Inhalt)> DateiAsync(Guid id, CancellationToken abbruch = default)
    {
        (await Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        var z = await db.Q<Zuwendungsbestaetigung>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, abbruch) ?? throw BestaetigungFehlt();
        return z.Inhalt.Length == 0
            ? throw new FachlicherFehler("DOPPEL_GELOESCHT", $"Das Doppel von Z{z.Nummer} ist nach Ablauf der Aufbewahrungsfrist gelöscht.")
            : ($"zuwendungsbestaetigung-z{z.Nummer}.pdf", z.Inhalt);
    }

    /// <summary>Nur wenn das Original wieder da ist, sonst wäre dieselbe Spende zweimal bestätigt.</summary>
    public async Task<NaechsteSchritte> ZuruecknehmenAsync(Guid id, bool originalZurueck, string grund, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        if (!originalZurueck || string.IsNullOrWhiteSpace(grund))
        {
            throw new FachlicherFehler("ORIGINAL_FEHLT", "Bitte einen Grund angeben und bestätigen, dass das Original zurück oder nie herausgegangen ist.");
        }

        var z = await db.Q<Zuwendungsbestaetigung>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw BestaetigungFehlt();
        z.BeendetVon(db.NeuerVorgang("Zuwendungsbestätigung zurückgenommen", ausfuehrung, zeit, grund.Trim()));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Z{z.Nummer} gilt nicht mehr. Das Doppel bleibt im Archiv.", new Folgeschritt("Neu ausstellen", "/finanzen/spenden", true));
    }

    /// <summary>⚑ Wortlaut nach dem Muster des Bundesfinanzministeriums, noch nicht mit der amtlichen Fassung verglichen.</summary>
    private async Task<Schriftstueck> SchriftstueckAsync(int nummer, int jahr, Spender spender, List<Zuwendung> zuwendungen, Bestaetigungsschluss schluss, CancellationToken abbruch)
    {
        var g = await db.Gueltig<Gemeinnuetzigkeit>(Heute).FirstAsync(abbruch);
        var (absender, ort) = await Briefe.BriefkopfAsync(db, Heute, abbruch);
        var summe = zuwendungen.Sum(z => z.Cent);
        var sammel = zuwendungen.Count > 1;
        var nurSpenden = zuwendungen.All(z => z.SpendeId is not null);
        var art = nurSpenden ? "Geldzuwendung" : zuwendungen.Exists(z => z.SpendeId is not null) ? "Geldzuwendung/Mitgliedsbeitrag" : "Mitgliedsbeitrag";
        var absaetze = new List<Absatz>
        {
            new("im Sinne des § 10b des Einkommensteuergesetzes an eine der in § 5 Abs. 1 Nr. 9 des Körperschaftsteuergesetzes bezeichneten Körperschaften, Personenvereinigungen oder Vermögensmassen"),
            new($"{(sammel ? "Gesamtbetrag" : "Betrag")} der Zuwendung: {Geld.Text(summe)}\nin Buchstaben: {Zahlwort.Euro(summe)}\n" +
                (sammel ? $"Zeitraum der Sammelbestätigung: 01.01.{jahr} bis 31.12.{jahr}" : $"Tag der Zuwendung: {zuwendungen[0].Tag:dd.MM.yyyy}\nArt der Zuwendung: {zuwendungen[0].Text}"), Fett: true),
        };
        if (!sammel)
        {
            absaetze.Add(new($"Es handelt sich {(zuwendungen[0].Verzicht ? "" : "nicht ")}um den Verzicht auf Erstattung von Aufwendungen."));
        }

        absaetze.Add(Bescheidtext(g));
        absaetze.Add(new($"Es wird bestätigt, dass die Zuwendung nur zur Förderung {g.Zwecke} verwendet wird.", Fett: true));
        if (!g.BeitraegeAbziehbar)
        {
            absaetze.Add(new("Es wird bestätigt, dass es sich nicht um einen Mitgliedsbeitrag handelt, dessen Abzug nach § 10b Abs. 1 des Einkommensteuergesetzes ausgeschlossen ist."));
        }

        if (sammel)
        {
            absaetze.Add(new("Es wird bestätigt, dass über die in der Gesamtsumme enthaltenen Zuwendungen keine weiteren Bestätigungen, weder formelle Zuwendungsbestätigungen noch Beitragsquittungen oder Ähnliches ausgestellt " +
                             "wurden und werden.\nOb es sich um den Verzicht auf Erstattung von Aufwendungen handelt, ist der Anlage zur Sammelbestätigung zu entnehmen."));
        }

        absaetze.AddRange(schluss.Absaetze);
        return new(absender, await AnschriftfeldAsync(spender, abbruch), $"Nr. Z{nummer}, {ort}, {Heute:dd.MM.yyyy}", (sammel ? "Sammelbestätigung" : "Bestätigung") + $" über {art}{(sammel && art == "Geldzuwendung" ? "en" : "")}", absaetze,
            !sammel ? null : [new($"Anlage zur Sammelbestätigung Z{nummer}", ["Datum", "Art der Zuwendung", "Verzicht auf Erstattung von Aufwendungen", "Betrag"],
                zuwendungen.Select(z => (IReadOnlyList<string>)[$"{z.Tag:dd.MM.yyyy}", z.Text, z.Verzicht ? "ja" : "nein", Geld.Text(z.Cent)]).Append(["Gesamtsumme", "", "", Geld.Text(summe)]).ToList())]);
    }

    private static Absatz Bescheidtext(Gemeinnuetzigkeit g) => new(g.Bescheid == Bescheidart.Freistellung
        ? $"Wir sind wegen Förderung {g.Zwecke} nach dem Freistellungsbescheid bzw. nach der Anlage zum Körperschaftsteuerbescheid des Finanzamtes {g.Finanzamt}, StNr. {g.Steuernummer}, vom {g.BescheidVom:dd.MM.yyyy} " +
          $"für den letzten Veranlagungszeitraum {g.Veranlagungszeitraum} nach § 5 Abs. 1 Nr. 9 des Körperschaftsteuergesetzes von der Körperschaftsteuer und nach § 3 Nr. 6 des Gewerbesteuergesetzes von der Gewerbesteuer befreit."
        : $"Die Einhaltung der satzungsmäßigen Voraussetzungen nach den §§ 51, 59, 60 und 61 AO wurde vom Finanzamt {g.Finanzamt}, StNr. {g.Steuernummer}, mit Bescheid vom {g.BescheidVom:dd.MM.yyyy} nach § 60a AO gesondert " +
          $"festgestellt. Zweck nach unserer Satzung ist die Förderung {g.Zwecke}.");

    /// <summary>Unterschrift und Hinweis am Ende jeder Bestätigung.</summary>
    private sealed record Bestaetigungsschluss(IReadOnlyList<Absatz> Absaetze, bool MitUnterschrift);

    /// <summary>
    /// Mit eingesetzter Unterschrift nur, wenn das Verfahren dem Finanzamt angezeigt ist und die ausstellende Person ihre Unterschrift hinterlegt hat ⚑ (R 10b.1 Abs. 4 EStR); sonst wird von Hand unterschrieben.
    /// </summary>
    private async Task<Bestaetigungsschluss> SchlussAsync(CancellationToken abbruch)
    {
        var g = await db.Gueltig<Gemeinnuetzigkeit>(Heute).FirstAsync(abbruch);
        var bild = g.MaschinellSeit is null ? null : await UnterschriftAsync(abbruch);
        var ich = await EigenerNameAsync(abbruch);
        const string Unten = "______________________________________________\nOrt, Datum und Unterschrift des Zuwendungsempfängers";
        var absaetze = new List<Absatz>();
        if (bild is null)
        {
            absaetze.Add(new("\n\n" + Unten));
        }
        else
        {
            absaetze.Add(new($"{(await Briefe.BriefkopfAsync(db, Heute, abbruch)).Ort}, {Heute:dd.MM.yyyy}, {ich}\n{Unten}", Bild: bild));
            absaetze.Add(new($"Diese Bestätigung ist maschinell erstellt. Das Verfahren ist dem Finanzamt {g.Finanzamt} am {g.MaschinellSeit:dd.MM.yyyy} angezeigt.", Klein: true));
        }

        absaetze.Add(new("Hinweis: Wer vorsätzlich oder grob fahrlässig eine unrichtige Zuwendungsbestätigung erstellt oder veranlasst, dass Zuwendungen nicht zu den in der Zuwendungsbestätigung angegebenen steuerbegünstigten Zwecken " +
                         "verwendet werden, haftet für die entgangene Steuer (§ 10b Abs. 4 EStG, § 9 Abs. 3 KStG, § 9 Nr. 5 GewStG).\nDiese Bestätigung wird nicht als Nachweis für die steuerliche Berücksichtigung der Zuwendung anerkannt, " +
                         "wenn das Datum des Freistellungsbescheides länger als 5 Jahre bzw. das Datum der Feststellung der Einhaltung der satzungsmäßigen Voraussetzungen nach § 60a Abs. 1 AO länger als 3 Jahre seit Ausstellung des " +
                         "Bescheides zurückliegt (§ 63 Abs. 5 AO).", Klein: true));
        return new(absaetze, bild is not null);
    }

    private static string Ausgestellt(int nummer, Bestaetigungsschluss s) =>
        $"Zuwendungsbestätigung Z{nummer} ist ausgestellt{(s.MitUnterschrift ? ", mit Ihrer Unterschrift" : ". Bitte drucken und unterschreiben")}.";

    private async Task<int> NaechsteNummerAsync(CancellationToken abbruch) => await db.Q<Zuwendungsbestaetigung>().MaxAsync(z => (int?)z.Nummer, abbruch) + 1 ?? 1;

    // ---- Hilfen ----

    private async Task<Guid> VereinAsync(CancellationToken abbruch) =>
        await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art == Einheitsart.Verein).Select(e => (Guid?)e.EinheitId).FirstOrDefaultAsync(abbruch)
        ?? throw new FachlicherFehler("KEIN_VEREIN", "Es ist noch kein Verein angelegt.");

    private async Task<IReadOnlyList<string>> AnschriftfeldAsync(Spender s, CancellationToken abbruch) =>
        (await AnschriftenAsync([s], abbruch)).TryGetValue(s, out var a) ? [(await AnzeigenamenAsync([s], abbruch))[s], a.Strasse, $"{a.Postleitzahl} {a.Ort}"]
            : throw new FachlicherFehler("ANSCHRIFT_FEHLT", "Für diesen Brief fehlt die Anschrift der Spenderin oder des Spenders.");

    private async Task<Dictionary<Spender, (string Strasse, string Postleitzahl, string Ort)>> AnschriftenAsync(IReadOnlyCollection<Spender> spender, CancellationToken abbruch)
    {
        var personen = spender.Select(s => s.PersonId).OfType<Guid>().ToList();
        var firmen = spender.Select(s => s.OrganisationId).OfType<Guid>().ToList();
        var ergebnis = (await db.Q<Organisation>().AsNoTracking().Where(o => firmen.Contains(o.Id) && o.Strasse != null && o.Postleitzahl != null && o.Ort != null).ToListAsync(abbruch))
            .ToDictionary(o => new Spender(null, o.Id), o => (o.Strasse!, o.Postleitzahl!, o.Ort!));
        foreach (var (person, w) in await Briefe.AnschriftenAsync(db, Heute, personen, abbruch))
        {
            ergebnis[new(person, null)] = (w.Strasse, w.Postleitzahl, w.Ort);
        }

        return ergebnis;
    }

    /// <summary>„Nachname, Vorname“ für Listen.</summary>
    private async Task<Dictionary<Spender, string>> NamenAsync(IReadOnlyCollection<Spender> spender, CancellationToken abbruch)
    {
        var personen = await Zahlerregel.NamenAsync(db, Heute, spender.Select(s => s.PersonId).OfType<Guid>().ToList(), abbruch);
        var ids = spender.Select(s => s.OrganisationId).OfType<Guid>().ToList();
        var firmen = await db.Q<Organisation>().Where(o => ids.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Name, abbruch);
        return spender.Distinct().ToDictionary(s => s, s => s.PersonId is { } p ? personen[p] : s.OrganisationId is { } o ? firmen[o] : "Name nach Frist gelöscht");
    }

    /// <summary>„Vorname Nachname“ für Briefe.</summary>
    private async Task<Dictionary<Spender, string>> AnzeigenamenAsync(IReadOnlyCollection<Spender> spender, CancellationToken abbruch) =>
        (await NamenAsync(spender, abbruch)).ToDictionary(x => x.Key, x => x.Key.PersonId is not null && x.Value.Split(", ") is [var nach, var vor] ? $"{vor} {nach}" : x.Value);

    internal static (string Strasse, string Postleitzahl, string Ort) AnschriftPruefen(string strasse, string plz, string ort) =>
        new[] { strasse, plz, ort }.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 100)
            ? throw new FachlicherFehler("ANSCHRIFT_FEHLT", "Bitte Straße, Postleitzahl und Ort angeben.") : (strasse.Trim(), plz.Trim(), ort.Trim());

    private static FachlicherFehler BestaetigungFehlt() => new("BESTAETIGUNG_UNBEKANNT", "Diese Bestätigung gibt es nicht (mehr).");
}
