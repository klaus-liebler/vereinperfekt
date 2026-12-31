using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Laeufe;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Antraege;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Karten;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Laeufe;
using VereinPerfekt.Domain.Shop;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;

namespace VereinPerfekt.Application.Finanzen;

/// <summary>
/// Was alle Bestellungen von Gästen gemeinsam haben, gleich ob Startplatz, Eintrittskarte oder Artikel: persönlicher Link, Mails, Forderung, Online-Zahlung und
/// Löschfrist. Plätze und Preise prüft der jeweilige Dienst.
/// </summary>
public sealed class BestellDienst(Datenbank db, TimeProvider zeit, Postausgang postausgang, OnlinezahlungsDienst online, OeffentlicheAdresse adresse)
{
    private DateOnly Heute => Vereinszeit.Heute(zeit);

    // ---- Persönlicher Link ----

    /// <summary>Neuer persönlicher Link. Frühere bleiben gültig, damit auch die alte Mail noch ans Ziel führt.</summary>
    internal string Link(Bestellung bestellung, Vorgang vorgang)
    {
        var code = Zugangslink.LangerCode();
        var link = new Zugangslink { Art = Zugangslinkart.Bestellung, BestellungId = bestellung.Id, CodeHash = Zugangslink.Hash(code) };
        link.AngelegtVon(vorgang);
        db.Add(link);
        return code;
    }

    internal async Task<(Guid Link, Bestellung Bestellung)?> ZugangAsync(string? code, CancellationToken abbruch)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 64)
        {
            return null;
        }

        var hash = Zugangslink.Hash(code);
        var link = await db.Q<Zugangslink>().AsNoTracking().FirstOrDefaultAsync(z => z.CodeHash == hash && z.Art == Zugangslinkart.Bestellung && z.BeendetDurchId == null, abbruch);
        return link is null ? null : (link.Id, await db.Q<Bestellung>().SingleAsync(b => b.Id == link.BestellungId, abbruch));
    }

    internal static FachlicherFehler LinkUngueltig() => new("LINK_UNGUELTIG", "Dieser Link gilt nicht (mehr).");

    // ---- Mail ----

    internal static bool MailGueltig(string mail) => mail.Length <= 200 && MailAddress.TryCreate(mail, out var m) && m.Address == mail && m.Host.Contains('.', StringComparison.Ordinal);

    /// <summary>
    /// Die Adresse ist ungeprüft und kann Fremden gehören: Im Text steht deshalb nichts frei Eingegebenes, und je Adresse gibt es höchstens
    /// <see cref="Antragsregeln.BestaetigungenJeTag"/> Mails in 24 Stunden (wie beim Mitgliedsantrag).
    /// </summary>
    /// <param name="vorgang">Vorgang, zu dem die Mail gehört.</param>
    /// <param name="bestellung">Empfänger; ohne Mailadresse geschieht nichts.</param>
    /// <param name="wozu">Name des Laufs oder der Vorstellung.</param>
    /// <param name="v">Veranstaltung.</param>
    /// <param name="teil">Programmpunkt: Tag und Ort.</param>
    /// <param name="betreff">Betreff ohne Namen der Veranstaltung.</param>
    /// <param name="inhalt">Was geschehen ist.</param>
    /// <param name="seite">Was auf der persönlichen Seite steht, und deren Pfad mit Code.</param>
    /// <param name="anhang">Text nach dem Link, z. B. Bedingungen.</param>
    /// <param name="anlass">Für die Mailgrenze und den Postausgang.</param>
    /// <param name="abbruch">Abbruch.</param>
    /// <returns>Ob eine Mail rausgeht.</returns>
    internal Task<bool> MailAsync(Vorgang vorgang, Bestellung bestellung, string wozu, Veranstaltung v, ITagespunkt teil, string betreff, string inhalt, (string Was, string Pfad) seite, string anhang, string anlass,
        CancellationToken abbruch) => MailAsync(vorgang, bestellung, wozu, $"{wozu}, {v.Tag(teil):dd.MM.yyyy}, {v.OrtVon(teil)}\n\n", betreff, inhalt, seite, anhang, anlass, abbruch);

    /// <summary>Dasselbe ohne Veranstaltung; <paramref name="bezug"/> ist leer oder ein Absatz mit Leerzeile am Ende.</summary>
    internal async Task<bool> MailAsync(Vorgang vorgang, Bestellung bestellung, string wozu, string bezug, string betreff, string inhalt, (string Was, string Pfad) seite, string anhang, string anlass,
        CancellationToken abbruch)
    {
        if (bestellung.Mail is null)
        {
            return false;
        }

        var seit = vorgang.Zeitpunkt.AddHours(-24);
        var zuviel = await db.Q<Postausgangseintrag>().CountAsync(p => p.Anlass == anlass && p.Adresse == bestellung.Mail && p.Unterdrueckt == null && p.Vorgang.Zeitpunkt > seit, abbruch) >= Antragsregeln.BestaetigungenJeTag;
        var verein = await VereinsprofilDienst.VereinsnameAsync(db, Heute, abbruch);
        postausgang.Einstellen(vorgang, bestellung, $"{wozu}: {betreff}",
            $"Guten Tag,\n\n{inhalt}\n\n{bezug}Ihre persönliche Seite mit {seite.Was}:\n{adresse.Server}{seite.Pfad}\n" +
            $"Bitte geben Sie diesen Link nicht weiter.\n{anhang}\nViele Grüße\n{verein}", anlass, zuviel ? Unterdrueckungsgrund.Mailgrenze : null);
        return !zuviel;
    }

    /// <summary>Schreibt allen Gästen mit gültigem Startplatz oder gültiger Karte, z. B. wenn die Veranstaltung ausfällt; speichert nicht. Liefert die Zahl der Mails.</summary>
    internal static async Task<int> AlleBenachrichtigenAsync(Datenbank db, Postausgang postausgang, Vorgang vorgang, Guid veranstaltungId, string betreff, string text, CancellationToken abbruch)
    {
        var gaeste = await db.Q<Bestellung>().Where(b => b.Mail != null
            && (db.Q<Laufstart>().Any(s => s.BestellungId == b.Id && s.BeendetDurchId == null && db.Q<Laufwettbewerb>().Any(w => w.Id == s.LaufwettbewerbId
                    && db.Q<Lauf>().Any(l => l.Id == w.LaufId && l.VeranstaltungId == veranstaltungId && l.BeendetDurchId == null)))
                || db.Q<Forderung>().Any(f => f.BestellungId == b.Id && db.Q<Forderungsposition>().Any(p => p.ForderungId == f.Id && db.Q<Turniermannschaft>().Any(m => m.Id == p.TurniermannschaftId && m.BeendetDurchId == null
                    && db.Q<Turnier>().Any(t => t.Id == m.TurnierId && t.VeranstaltungId == veranstaltungId))))
                || db.Q<Karte>().Any(k => k.BestellungId == b.Id && k.BeendetDurchId == null && db.Q<Kartenverkauf>().Any(x => x.Id == k.KartenverkaufId && x.VeranstaltungId == veranstaltungId && x.BeendetDurchId == null))))
            .ToListAsync(abbruch);
        gaeste.ForEach(b => postausgang.Einstellen(vorgang, b, betreff, $"Guten Tag,\n\n{text}\n\nDiese Nachricht geht an alle Angemeldeten und alle mit Karten.", "Veranstaltung geändert"));
        return gaeste.Count;
    }

    // ---- Geld ----

    /// <summary>Fordert die Positionen in einer Forderung; was nichts kostet, fehlt darin. Ohne zu speichern, in der Transaktion des rufenden Dienstes.</summary>
    /// <param name="db">Datenbank.</param>
    /// <param name="vorgang">Vorgang des rufenden Dienstes.</param>
    /// <param name="bestellungId">Wer bestellt hat.</param>
    /// <param name="faellig">Fällig am.</param>
    /// <param name="positionen">Wofür.</param>
    /// <param name="abbruch">Abbruch.</param>
    /// <param name="mitglied">Zahlt ein Mitglied, geht die Forderung an diese Person.</param>
    /// <param name="auchKostenloses">Hält fest, dass etwas jetzt nichts mehr kostet: Ohne Position gälte ein stornierter Startplatz weiter als offen.</param>
    /// <returns>Geforderter Betrag und die Forderung; leer, wenn nichts zu zahlen ist.</returns>
    internal static async Task<(long Cent, Guid? Forderung)> FordernAsync(Datenbank db, Vorgang vorgang, Guid bestellungId, DateOnly faellig, IEnumerable<Forderungsposition> positionen, CancellationToken abbruch, Guid? mitglied = null, bool auchKostenloses = false)
    {
        var posten = positionen.Where(p => p.BetragCent > 0 || auchKostenloses).ToList();
        if (posten.Count == 0)
        {
            return (0, null);
        }

        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        // Auch der Beitragslauf vergibt Nummern und sperrt dafür seinen eigenen Schlüssel.
        await db.SperrenAsync(BeitragsDienst.Sperre, abbruch);
        var f = new Forderung { Nummer = (await db.Q<Forderung>().MaxAsync(x => (int?)x.Nummer, abbruch) ?? 0) + 1, BestellungId = mitglied is null ? bestellungId : null, ZahlerPersonId = mitglied, Faellig = faellig };
        f.Durch(vorgang);
        db.Add(f);
        foreach (var p in posten)
        {
            p.ForderungId = f.Id;
            db.Add(p);
        }

        return (posten.Sum(p => p.BetragCent), f.Id);
    }

    internal static void Stornieren(Datenbank db, Guid forderungId, Vorgang vorgang)
    {
        var storno = new Forderungsstorno { ForderungId = forderungId };
        storno.Durch(vorgang);
        db.Add(storno);
    }

    /// <summary>Beginnt die Online-Zahlung einer Forderung dieser Bestellung; der Code weist aus (FA-1503).</summary>
    public async Task<Uri> BezahlenAsync(string code, Guid forderungId, Onlinezahlart zahlart, Func<Guid, Uri> rueckkehr, CancellationToken abbruch = default)
    {
        var (_, b) = await ZugangAsync(code, abbruch) ?? throw LinkUngueltig();
        return await online.BeginnenAsync(b, forderungId, zahlart, rueckkehr, abbruch);
    }

    // ---- Löschen ----

    /// <summary>
    /// Automatik, täglich: löscht nach der Frist Kontakt, Mails und Links, und bei Läufen die Namen aller ohne Einwilligung. Startnummer, Jahrgang und
    /// Ergebnis bleiben für die Ergebnisliste, Karten ohne Namen und Forderungen für die Buchhaltung. Es zählt die späteste Veranstaltung der Bestellung,
    /// im Shop der Tag der Bestellung oder Ausgabe.
    /// </summary>
    public async Task<int> AlteLoeschenAsync(CancellationToken abbruch = default)
    {
        var frist = (await VereinsprofilDienst.ProfilAsync(db, Heute, abbruch)).Fristen.Bestellungen;
        var grenze = Heute.AddDays(-frist);
        var bezuege = (from s in db.Q<Laufstart>()
                       join w in db.Q<Laufwettbewerb>() on s.LaufwettbewerbId equals w.Id
                       join l in db.Q<Lauf>() on w.LaufId equals l.Id
                       join v in db.Q<Veranstaltung>() on l.VeranstaltungId equals v.Id
                       select new { s.BestellungId, Datum = v.ErsterTag.AddDays(l.Tagversatz) })
            .Concat(from k in db.Q<Karte>()
                    join x in db.Q<Kartenverkauf>() on k.KartenverkaufId equals x.Id
                    join v in db.Q<Veranstaltung>() on x.VeranstaltungId equals v.Id
                    select new { k.BestellungId, Datum = v.ErsterTag.AddDays(x.Tagversatz) })
            .Concat(from p in db.Q<Forderungsposition>()
                    join f in db.Q<Forderung>() on p.ForderungId equals f.Id
                    join m in db.Q<Turniermannschaft>() on p.TurniermannschaftId equals m.Id
                    join t in db.Q<Turnier>() on m.TurnierId equals t.Id
                    join v in db.Q<Veranstaltung>() on t.VeranstaltungId equals v.Id
                    where f.BestellungId != null
                    select new { BestellungId = f.BestellungId!.Value, Datum = v.ErsterTag.AddDays(t.Tagversatz) });
        var seit = new DateTimeOffset(grenze.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var waren = db.Q<Artikelposten>();   // gehören zu keiner Veranstaltung: Es zählt die Ausgabe, und nichts darf noch abzuholen sein
        var alte = await db.Q<Bestellung>().Where(b => (b.Name != null || b.Mail != null || b.Telefon != null || b.Strasse != null) && (bezuege.Any(x => x.BestellungId == b.Id) || waren.Any(x => x.BestellungId == b.Id))
                && !bezuege.Any(x => x.BestellungId == b.Id && x.Datum >= grenze)
                && !waren.Any(x => x.BestellungId == b.Id && (x.AngelegtDurch.Zeitpunkt >= seit || x.AusgegebenDurch!.Zeitpunkt >= seit || (x.AusgegebenDurchId == null && x.BeendetDurchId == null))))
            .ToListAsync(abbruch);
        if (alte.Count == 0)
        {
            return 0;
        }

        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        var vorgang = db.AutomatikVorgang("Bestellungen von Gästen gelöscht", $"Löschfrist {frist} Tage nach der Veranstaltung", zeit);
        var ids = alte.Select(m => m.Id).ToList();
        var starts = await db.Q<Laufstart>().Where(s => ids.Contains(s.BestellungId)).ToListAsync(abbruch);
        var freigaben = await Startplaetze.NamensfreigabenAsync(db, db.Q<Laufstart>().Where(s => ids.Contains(s.BestellungId)), abbruch);
        foreach (var s in starts)
        {
            s.Rueckruf = false;
            if (s.Beendet || freigaben.GetValueOrDefault(s.Id) is null)
            {
                (s.Vorname, s.Nachname, s.Verein) = (null, null, null);
            }

            s.GeaendertVon(vorgang);
        }

        foreach (var m in alte)
        {
            (m.Name, m.Mail, m.Telefon) = (null, null, null);
            (m.Strasse, m.Postleitzahl, m.Ort) = (null, null, null);
            m.GeaendertVon(vorgang);
        }

        foreach (var link in await db.Q<Zugangslink>().Where(z => z.BestellungId != null && ids.Contains(z.BestellungId.Value) && z.BeendetDurchId == null).ToListAsync(abbruch))
        {
            link.BeendetVon(vorgang);
        }

        db.RemoveRange(await db.Q<Postausgangseintrag>().Where(p => p.BestellungId != null && ids.Contains(p.BestellungId.Value)).ToListAsync(abbruch));
        await db.SaveChangesAsync(abbruch);
        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        return alte.Count;
    }
}
