using CorePerfect.Auslagen;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;

namespace VereinPerfekt.Application.Finanzen;

/// <param name="Zustand">Alter, Zustand, früherer Kaufpreis.</param>
public sealed record Sachspendenangabe(DateOnly Tag, string Bezeichnung, string Zustand, long WertCent, string Wertermittlung, Sachherkunft Herkunft, string? Zweck, bool NennungErlaubt);

/// <param name="Bestaetigung">Nummer der gültigen Bestätigung.</param>
/// <param name="Bestaetigen">Ob jetzt eine ausgestellt werden kann, sonst mit Grund.</param>
public sealed record Sachspendenzeile(Guid Id, Spender Spender, string Name, Sachspendenangabe Angabe, IReadOnlyList<Belegverweis> Belege, DateOnly? Gedankt, int? Bestaetigung, Freigabe Bestaetigen);

/// <summary>Sachspenden (FA-2103), Unterschrift als Bild (FA-2104), zurückgegangene Beiträge (FA-2108) und Sammeldruck (FA-2109).</summary>
public sealed partial class SpendenDienst
{
    // ---- Sachspenden ----

    private static Spender Aus(Sachspende s) => new(s.SpenderPersonId, s.OrganisationId);

    public async Task<IReadOnlyList<Sachspendenzeile>> SachspendenAsync(int jahr, CancellationToken abbruch = default)
    {
        (await Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        var (von, bis) = (new DateOnly(jahr, 1, 1), new DateOnly(jahr, 12, 31));
        var liste = await db.Q<Sachspende>().AsNoTracking().Where(s => s.BeendetDurchId == null && s.Tag >= von && s.Tag <= bis).OrderByDescending(s => s.Tag).ThenByDescending(s => s.Id).ToListAsync(abbruch);
        var ids = liste.Select(s => s.Id).ToList();
        var belege = (await db.Q<Buchungsbeleg>().Where(b => b.SachspendeId != null && ids.Contains(b.SachspendeId.Value)).OrderBy(b => b.Id).Select(b => new { b.SachspendeId, b.Id, b.Dateiname }).ToListAsync(abbruch))
            .ToLookup(b => b.SachspendeId!.Value, b => new Belegverweis(b.Id, b.Dateiname));
        var gedankt = await db.Q<Spendendank>().Where(d => d.SachspendeId != null && ids.Contains(d.SachspendeId.Value)).ToDictionaryAsync(d => d.SachspendeId!.Value, d => d.Vorgang.Zeitpunkt, abbruch);
        var nummern = await SachnummernAsync(ids, abbruch);
        var spender = liste.Select(Aus).Distinct().ToList();
        var namen = await NamenAsync(spender, abbruch);
        var anschriften = await AnschriftenAsync(spender, abbruch);
        var darf = await DarfBestaetigenAsync(abbruch);
        return [.. liste.Select(s => new Sachspendenzeile(s.Id, Aus(s), namen[Aus(s)], new(s.Tag, s.Bezeichnung, s.Zustand, s.WertCent, s.Wertermittlung, s.Herkunft, s.Zweck, s.NennungErlaubt), [.. belege[s.Id]],
            gedankt.TryGetValue(s.Id, out var g) ? DateOnly.FromDateTime(Vereinszeit.Lokal(g)) : null, nummern.TryGetValue(s.Id, out var n) ? n : null,
            nummern.ContainsKey(s.Id) ? Freigabe.Nein("SCHON_BESTAETIGT", $"Schon bestätigt mit Z{n}.") : !darf.Erlaubt ? darf : SachspendeBestaetigbar(belege[s.Id].Any(), anschriften.ContainsKey(Aus(s)))))];
    }

    /// <summary>Der Verein muss den Wert belegen können ⚑; ohne Unterlagen gibt es deshalb keine Bestätigung.</summary>
    private static Freigabe SachspendeBestaetigbar(bool belegt, bool anschrift) =>
        !belegt ? Freigabe.Nein("NACHWEIS_FEHLT", "Für die Bestätigung fehlt ein Nachweis zum Wert, zum Beispiel Rechnung, Gutachten oder ein Foto mit Vergleichsangebot.")
            : !anschrift ? Freigabe.Nein("ANSCHRIFT_FEHLT", "Für die Bestätigung fehlt die Anschrift der Spenderin oder des Spenders.") : Freigabe.Ja;

    private Task<Dictionary<Guid, int>> SachnummernAsync(IReadOnlyCollection<Guid> ids, CancellationToken abbruch) =>
        (from p in db.Q<Bestaetigungsposition>()
         join z in db.Q<Zuwendungsbestaetigung>() on p.ZuwendungsbestaetigungId equals z.Id
         where p.SachspendeId != null && ids.Contains(p.SachspendeId.Value) && z.BeendetDurchId == null
         select new { Id = p.SachspendeId!.Value, z.Nummer }).ToDictionaryAsync(x => x.Id, x => x.Nummer, abbruch);

    public async Task<NaechsteSchritte> SachspendeErfassenAsync(Spender spender, Sachspendenangabe angabe, IReadOnlyList<Belegdatei> belege, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(spender);
        ArgumentNullException.ThrowIfNull(belege);
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        await SpenderPruefenAsync(spender, abbruch);
        var s = new Sachspende { SpenderPersonId = spender.PersonId, OrganisationId = spender.OrganisationId };
        Uebernehmen(s, angabe);
        var vorgang = db.NeuerVorgang("Sachspende erfasst", ausfuehrung, zeit);
        s.AngelegtVon(vorgang);
        db.Add(s);
        SachbelegeAnhaengen(s.Id, belege, vorgang);
        await db.SaveChangesAsync(abbruch);
        return Sachlich($"„{s.Bezeichnung}“ ist als Sachspende erfasst.{(belege.Count == 0 ? " Für eine Bestätigung bitte noch einen Nachweis zum Wert ablegen." : "")}", new Folgeschritt("Ins Inventar aufnehmen", "/inventar"));
    }

    public async Task<NaechsteSchritte> SachspendeAendernAsync(Guid id, Sachspendenangabe angabe, CancellationToken abbruch = default)
    {
        await using var transaktion = await SachsperreAsync(abbruch);
        var s = await SachspendeAsync(id, abbruch);
        await UnbestaetigtAsync(id, abbruch);
        Uebernehmen(s, angabe);
        s.GeaendertVon(db.NeuerVorgang("Sachspende geändert", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return Sachlich("Die Sachspende ist geändert.");
    }

    public async Task<NaechsteSchritte> SachspendeBeendenAsync(Guid id, string? grund, CancellationToken abbruch = default)
    {
        await using var transaktion = await SachsperreAsync(abbruch);
        var s = await SachspendeAsync(id, abbruch);
        await UnbestaetigtAsync(id, abbruch);
        if (string.IsNullOrWhiteSpace(grund) || grund.Trim().Length > 200)
        {
            throw new FachlicherFehler("GRUND_FEHLT", "Bitte kurz den Grund angeben (höchstens 200 Zeichen).");
        }

        s.BeendetVon(db.NeuerVorgang("Sachspende entfernt", ausfuehrung, zeit, grund.Trim()));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return Sachlich("Die Sachspende ist entfernt.");
    }

    public async Task<NaechsteSchritte> SachbelegeAblegenAsync(Guid id, IReadOnlyList<Belegdatei> belege, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(belege);
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        var s = await SachspendeAsync(id, abbruch);
        if (belege.Count == 0)
        {
            throw new FachlicherFehler("ANGABE_FEHLT", "Bitte einen Nachweis wählen.");
        }

        SachbelegeAnhaengen(s.Id, belege, db.NeuerVorgang("Nachweis zur Sachspende abgelegt", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return Sachlich("Der Nachweis ist abgelegt.");
    }

    public async Task<Buchungsbeleg> SachbelegAsync(Guid belegId, CancellationToken abbruch = default)
    {
        (await Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        return await db.Q<Buchungsbeleg>().AsNoTracking().FirstOrDefaultAsync(b => b.Id == belegId && b.SachspendeId != null, abbruch) ?? throw new FachlicherFehler("BELEG_UNBEKANNT", "Diesen Nachweis gibt es nicht.");
    }

    /// <summary>Jede Sachspende hat ihre eigene Bestätigung; das amtliche Muster kennt keine Sammelbestätigung dafür ⚑.</summary>
    public async Task<(Guid Id, NaechsteSchritte Schritte)> SachspendeBestaetigenAsync(Guid id, CancellationToken abbruch = default)
    {
        (await DarfBestaetigenAsync(abbruch)).Sicherstellen();
        await using var transaktion = await SachsperreAsync(abbruch);
        var s = await SachspendeAsync(id, abbruch);
        await UnbestaetigtAsync(id, abbruch);
        SachspendeBestaetigbar(await db.Q<Buchungsbeleg>().AnyAsync(b => b.SachspendeId == id, abbruch), (await AnschriftenAsync([Aus(s)], abbruch)).Count > 0).Sicherstellen();
        var nummer = await NaechsteNummerAsync(abbruch);
        var schluss = await SchlussAsync(abbruch);
        var z = new Zuwendungsbestaetigung { Nummer = nummer, Tag = Heute, Inhalt = pdf.Erzeugen(await SachschriftstueckAsync(nummer, s, schluss, abbruch)) };
        z.AngelegtVon(db.NeuerVorgang("Zuwendungsbestätigung ausgestellt", ausfuehrung, zeit));
        db.AddRange(z, new Bestaetigungsposition { ZuwendungsbestaetigungId = z.Id, SachspendeId = id });
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return (z.Id, NaechsteSchritte.Mit(Ausgestellt(nummer, schluss), new Folgeschritt("Bestätigungen", $"/finanzen/spenden?jahr={s.Tag.Year}#bestaetigungen", true)));
    }

    /// <summary>⚑ Aufbau nach dem Muster „Bestätigung über Sachzuwendungen“ des Bundesfinanzministeriums, noch nicht mit der amtlichen Fassung verglichen.</summary>
    private async Task<Schriftstueck> SachschriftstueckAsync(int nummer, Sachspende s, Bestaetigungsschluss schluss, CancellationToken abbruch)
    {
        var g = await db.Gueltig<Gemeinnuetzigkeit>(Heute).FirstAsync(abbruch);
        var (absender, ort) = await Briefe.BriefkopfAsync(db, Heute, abbruch);
        return new(absender, await AnschriftfeldAsync(Aus(s), abbruch), $"Nr. Z{nummer}, {ort}, {Heute:dd.MM.yyyy}", "Bestätigung über Sachzuwendungen",
        [
            new("im Sinne des § 10b des Einkommensteuergesetzes an eine der in § 5 Abs. 1 Nr. 9 des Körperschaftsteuergesetzes bezeichneten Körperschaften, Personenvereinigungen oder Vermögensmassen"),
            new($"Wert der Zuwendung: {Geld.Text(s.WertCent)}\nin Buchstaben: {Zahlwort.Euro(s.WertCent)}\nTag der Zuwendung: {s.Tag:dd.MM.yyyy}", Fett: true),
            new($"Genaue Bezeichnung der Sachzuwendung mit Alter, Zustand, Kaufpreis usw.: {s.Bezeichnung}; {s.Zustand}"),
            new(s.Herkunft switch
            {
                Sachherkunft.Betriebsvermoegen => "Die Sachzuwendung stammt nach den Angaben des Zuwendenden aus dem Betriebsvermögen. Die Zuwendung wurde nach dem Wert der Entnahme (ggf. mit dem niedrigeren gemeinen Wert) und nach der " +
                                                  "Umsatzsteuer, die auf die Entnahme entfällt, bewertet.",
                Sachherkunft.Privatvermoegen => "Die Sachzuwendung stammt nach den Angaben des Zuwendenden aus dem Privatvermögen.",
                _ => "Der Zuwendende hat trotz Aufforderung keine Angaben zur Herkunft der Sachzuwendung gemacht.",
            }),
            new($"Geeignete Unterlagen, die zur Wertermittlung gedient haben, liegen vor: {s.Wertermittlung}"),
            Bescheidtext(g),
            new($"Es wird bestätigt, dass die Zuwendung nur zur Förderung {g.Zwecke} verwendet wird.", Fett: true),
            .. schluss.Absaetze,
        ]);
    }

    public async Task<NaechsteSchritte> SachspendeDankenAsync(Guid id, CancellationToken abbruch = default)
    {
        await using var transaktion = await SachsperreAsync(abbruch);
        var s = await SachspendeAsync(id, abbruch);
        if (await db.Q<Spendendank>().AnyAsync(d => d.SachspendeId == id, abbruch))
        {
            throw new FachlicherFehler("SCHON_GEDANKT", "Für diese Spende ist schon gedankt.");
        }

        if (s.SpenderPersonId is not { } person || !(await postausgang.MailadressenAsync([person], abbruch)).TryGetValue(person, out var adresse))
        {
            throw new FachlicherFehler("KEINE_MAIL", "Es ist keine Mailadresse bekannt. Bitte den Brief drucken.");
        }

        var (betreff, text) = await DanktextAsync(Anlass(s), "", abbruch);
        var vorgang = db.NeuerVorgang("Für Sachspende gedankt", ausfuehrung, zeit);
        var dank = new Spendendank { SachspendeId = id, PostausgangseintragId = postausgang.Einstellen(vorgang, person, Zustellweg.Mail, adresse, betreff, text, "Spendendank").Id };
        dank.Durch(vorgang);
        db.Add(dank);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit("Der Dank geht per Mail hinaus.", new Folgeschritt("Postausgang ansehen", "/postausgang", true));
    }

    public async Task<byte[]> SachdankbriefAsync(Guid id, CancellationToken abbruch = default)
    {
        await using var transaktion = await SachsperreAsync(abbruch);
        var datei = await BriefAsync(Anlass(await SachspendeAsync(id, abbruch)), abbruch);
        if (!await db.Q<Spendendank>().AnyAsync(d => d.SachspendeId == id, abbruch))
        {
            var dank = new Spendendank { SachspendeId = id };
            dank.Durch(db.NeuerVorgang("Dankesbrief gedruckt", ausfuehrung, zeit));
            db.Add(dank);
            await db.SaveChangesAsync(abbruch);
        }

        await transaktion.CommitAsync(abbruch);
        return datei;
    }

    private static Dankanlass Anlass(Sachspende s) => new(Aus(s), $"„{s.Bezeichnung}“", s.Tag, s.Zweck);

    private async Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> SachsperreAsync(CancellationToken abbruch)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        return transaktion;
    }

    private async Task<Sachspende> SachspendeAsync(Guid id, CancellationToken abbruch) =>
        await db.Q<Sachspende>().FirstOrDefaultAsync(s => s.Id == id && s.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("SPENDE_UNBEKANNT", "Diese Sachspende gibt es nicht (mehr).");

    private async Task UnbestaetigtAsync(Guid id, CancellationToken abbruch)
    {
        if ((await SachnummernAsync([id], abbruch)).TryGetValue(id, out var nummer))
        {
            throw new FachlicherFehler("SCHON_BESTAETIGT", $"Für diese Spende gibt es die Zuwendungsbestätigung Z{nummer}. Bitte zuerst das Original zurückholen und die Bestätigung zurücknehmen.",
                abhilfe: new("Spenden", "finanzen/spenden"));
        }
    }

    private void Uebernehmen(Sachspende s, Sachspendenangabe a)
    {
        ArgumentNullException.ThrowIfNull(a);
        string Pflicht(string? t, int laenge, string was) => t?.Trim() is { Length: > 0 } x && x.Length <= laenge ? x : throw new FachlicherFehler("ANGABE_FEHLT", $"Bitte {was} angeben (höchstens {laenge} Zeichen).");
        if (a.Tag > Heute || a.Tag.Year < 2000)
        {
            throw new FachlicherFehler("TAG_UNGUELTIG", "Bitte den Tag angeben, an dem der Verein den Gegenstand bekommen hat, spätestens heute.");
        }

        if (a.WertCent is <= 0 or >= 100_000_000 || !Enum.IsDefined(a.Herkunft))
        {
            throw new FachlicherFehler("BETRAG_UNGUELTIG", "Bitte einen Wert über 0 € und unter 1 Million Euro angeben.");
        }

        (s.Tag, s.Bezeichnung, s.Zustand, s.WertCent) = (a.Tag, Pflicht(a.Bezeichnung, 200, "die genaue Bezeichnung"), Pflicht(a.Zustand, 400, "Alter, Zustand und, wenn bekannt, den Kaufpreis"), a.WertCent);
        (s.Wertermittlung, s.Herkunft, s.NennungErlaubt) = (Pflicht(a.Wertermittlung, 400, "die Wertermittlung"), a.Herkunft, a.NennungErlaubt);
        s.Zweck = string.IsNullOrWhiteSpace(a.Zweck) ? null : Pflicht(a.Zweck, 200, "den Zweck");
    }

    private void SachbelegeAnhaengen(Guid id, IReadOnlyList<Belegdatei> belege, Vorgang vorgang)
    {
        foreach (var d in Belegpruefung.Pruefen(belege))
        {
            var beleg = new Buchungsbeleg { SachspendeId = id, Dateiname = d.Dateiname, Format = Dateiformate.Erkennen(d.Inhalt)!.Value, Inhalt = d.Inhalt };
            beleg.Durch(vorgang);
            db.Add(beleg);
        }
    }

    private static NaechsteSchritte Sachlich(string text, params Folgeschritt[] weitere) => NaechsteSchritte.Mit(text, [new Folgeschritt("Sachspenden", "/finanzen/spenden/sach", true), .. weitere]);

    // ---- Unterschrift ----

    /// <summary>Die eigene hinterlegte Unterschrift; leer ohne.</summary>
    public async Task<byte[]?> UnterschriftAsync(CancellationToken abbruch = default)
    {
        var ich = ausfuehrung.PersonId;
        return await db.Q<Unterschriftsbild>().Where(u => u.PersonId == ich && u.BeendetDurchId == null).Select(u => u.Bild).FirstOrDefaultAsync(abbruch);
    }

    /// <summary>Name, wie er unter Briefen steht.</summary>
    public async Task<string> EigenerNameAsync(CancellationToken abbruch = default) => ausfuehrung.PersonId is { } i ? (await AnzeigenamenAsync([new(i, null)], abbruch))[new(i, null)] : "";

    public async Task<NaechsteSchritte> UnterschriftSetzenAsync(byte[] bild, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(bild);
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        if (bild.Length is 0 or > Unterschriftsbild.HoechstensBytes || Dateiformate.Erkennen(bild) != Dateiformat.Png)
        {
            throw new FachlicherFehler("BILD_UNGUELTIG", "Die Unterschrift ist nicht angekommen. Bitte noch einmal unterschreiben.");
        }

        var ich = ausfuehrung.PersonId!.Value;
        var vorgang = db.NeuerVorgang("Unterschrift hinterlegt", ausfuehrung, zeit);
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await UnterschriftBeendenAsync(ich, vorgang, abbruch);
        await db.SaveChangesAsync(abbruch);   // je Person nur eine gültige
        var neu = new Unterschriftsbild { PersonId = ich, Bild = bild };
        neu.AngelegtVon(vorgang);
        db.Add(neu);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit("Ihre Unterschrift ist hinterlegt. Sie steht ab jetzt auf Dankesbriefen, die Sie drucken.");
    }

    public async Task<NaechsteSchritte> UnterschriftEntfernenAsync(CancellationToken abbruch = default)
    {
        await UnterschriftBeendenAsync(ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden."), db.NeuerVorgang("Unterschrift entfernt", ausfuehrung, zeit), abbruch);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Ihre Unterschrift ist entfernt. Schon ausgestellte Bestätigungen bleiben, wie sie sind.");
    }

    private async Task UnterschriftBeendenAsync(Guid ich, Vorgang vorgang, CancellationToken abbruch)
    {
        foreach (var u in await db.Q<Unterschriftsbild>().Where(u => u.PersonId == ich && u.BeendetDurchId == null).ToListAsync(abbruch))
        {
            u.Bild = [];
            u.BeendetVon(vorgang);
        }
    }

    // ---- Zurückgegangene Beiträge ----

    /// <summary>
    /// Bestätigungen über Beiträge, von denen später etwas zurückging (Rücklastschrift, Erstattung): Bestätigung → zu viel bestätigte Cent. Der Verein haftet für zu hohe
    /// Bestätigungen; sie gehören zurückgeholt und neu ausgestellt ⚑.
    /// </summary>
    internal static async Task<Dictionary<Guid, long>> ZuVielBestaetigtAsync(Datenbank db, CancellationToken abbruch)
    {
        var bestaetigt = await (from p in db.Q<Bestaetigungsposition>()
                                join b in db.Q<Zuwendungsbestaetigung>() on p.ZuwendungsbestaetigungId equals b.Id
                                join z in db.Q<Zahlung>() on p.ZahlungId equals (Guid?)z.Id
                                where b.BeendetDurchId == null
                                group z.BetragCent by new { b.Id, b.Nummer, z.ForderungId } into g
                                select new { g.Key.Id, g.Key.Nummer, g.Key.ForderungId, Cent = g.Sum() }).ToListAsync(abbruch);
        var forderungen = bestaetigt.Select(b => b.ForderungId).Distinct().ToList();
        var geblieben = await db.Q<Zahlung>().Where(z => forderungen.Contains(z.ForderungId)).GroupBy(z => z.ForderungId).Select(g => new { g.Key, Cent = g.Sum(z => z.BetragCent) }).ToDictionaryAsync(g => g.Key, g => g.Cent, abbruch);
        // Steht eine Forderung auf mehreren Bestätigungen, ist die jüngste zu hoch
        return bestaetigt.GroupBy(b => b.ForderungId).Select(g => (g.MaxBy(b => b.Nummer)!.Id, Cent: g.Sum(b => b.Cent) - geblieben.GetValueOrDefault(g.Key))).Where(x => x.Cent > 0)
            .GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.Sum(x => x.Cent));
    }

    internal static async Task<List<ZuTun>> ZuTunAsync(Datenbank db, IAusfuehrung ausfuehrung, DateOnly heute, CancellationToken abbruch) =>
        !(await Kassenrechte.FuehrenAsync(db, ausfuehrung, heute, abbruch)).Erlaubt || (await ZuVielBestaetigtAsync(db, abbruch)).Keys.ToList() is not { Count: > 0 } ids ? []
            : [.. await ZuVielTexteAsync(db, ids, abbruch)];

    private static async Task<List<ZuTun>> ZuVielTexteAsync(Datenbank db, List<Guid> ids, CancellationToken abbruch) =>
        [.. (await db.Q<Zuwendungsbestaetigung>().Where(b => ids.Contains(b.Id)).OrderBy(b => b.Nummer)
            .Select(b => new { b.Nummer, Jahr = (from p in db.Q<Bestaetigungsposition>() join z in db.Q<Zahlung>() on p.ZahlungId equals (Guid?)z.Id where p.ZuwendungsbestaetigungId == b.Id select z.Buchungstag).Min().Year }).ToListAsync(abbruch))
            .Select(b => new ZuTun($"Zuwendungsbestätigung Z{b.Nummer} ist zu hoch, ein Beitrag ging zurück", $"finanzen/spenden?jahr={b.Jahr}#bestaetigungen"))];

    // ---- Sammeldruck ----

    /// <summary>Mehrere ausgestellte Bestätigungen in einer Datei zum Drucken, nach Nummer; zurückgenommene fehlen.</summary>
    public async Task<byte[]> SammeldateiAsync(IReadOnlyCollection<Guid> ids, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        (await Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        var dateien = await db.Q<Zuwendungsbestaetigung>().Where(z => ids.Contains(z.Id) && z.BeendetDurchId == null && z.Inhalt.Length > 0).OrderBy(z => z.Nummer).Select(z => z.Inhalt).ToListAsync(abbruch);
        return dateien.Count == 0 ? throw new FachlicherFehler("NICHTS_GEWAEHLT", "Bitte mindestens eine gültige Bestätigung anhaken.") : pdf.Zusammenfuegen("Zuwendungsbestätigungen", dateien);
    }
}
