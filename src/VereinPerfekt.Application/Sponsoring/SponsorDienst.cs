using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Sponsoring;
using VereinPerfekt.Domain.Verein;
using Personenwahl = VereinPerfekt.Application.Veranstaltungen.Personenwahl;

namespace VereinPerfekt.Application.Sponsoring;

/// <param name="LaufendCent">Summe der Jahresbeträge heute laufender Verträge.</param>
/// <param name="EndetAm">Letzter Tag des Vertrags, der zuerst ausläuft, wenn die Verlängerung ansteht.</param>
public sealed record Sponsorzeile(Guid Id, string Name, string? Ort, string? Betreuung, long LaufendCent, DateOnly? EndetAm, DateOnly? LetzterKontakt);

public sealed record Sponsorangaben(string Name, string? Strasse, string? Postleitzahl, string? Ort, Guid? BetreuendePersonId);

public sealed record Ansprechzeile(Guid Id, string Name, string? Aufgabenbereich, string? Telefon, string? Mail);

public sealed record Kontaktzeile(Guid Id, DateOnly Tag, Kontaktanlass Anlass, string Text, string? Wer);

public sealed record Sponsoransicht(Guid Id, Sponsorangaben Angaben, Guid? LogoBildId, string? LogoText, IReadOnlyList<Ansprechzeile> Ansprechpartner, IReadOnlyList<Kontaktzeile> Kontakte,
    IReadOnlyList<Vertragszeile> Vertraege, IReadOnlyList<Aufgabenzeile> Aufgaben, IReadOnlyList<Personenwahl> Waehlbar);

/// <summary>Sponsoren und Förderer mit Ansprechpartnern und Kontaktverlauf (UC-2401). Sie sind dieselben Organisationen wie Gastvereine und Verbände.</summary>
public sealed class SponsorDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, AufgabenDienst aufgaben, SponsoringDienst vertraege)
{
    public DateOnly Heute => Vereinszeit.Heute(zeit);

    public Task<Freigabe> DarfAsync(CancellationToken abbruch = default) => Kassenrechte.SponsoringAsync(db, ausfuehrung, Heute, abbruch);

    /// <summary>Alle Organisationen, um die sich jemand kümmert oder mit denen es einen Kontakt oder Vertrag gibt; auslaufende Verträge zuerst.</summary>
    public async Task<IReadOnlyList<Sponsorzeile>> ListeAsync(CancellationToken abbruch = default)
    {
        (await DarfAsync(abbruch)).Sicherstellen();
        var firmen = await db.Q<Organisation>().AsNoTracking().Where(o => o.BeendetDurchId == null).Where(o => o.BetreuendePersonId != null || db.Q<Sponsorkontakt>().Any(k => k.OrganisationId == o.Id)
            || db.Q<Sponsoringvertrag>().Any(v => v.OrganisationId == o.Id)).ToListAsync(abbruch);
        var zuletzt = await db.Q<Sponsorkontakt>().GroupBy(k => k.OrganisationId).Select(g => new { g.Key, Tag = g.Max(k => k.Tag) }).ToDictionaryAsync(g => g.Key, g => (DateOnly?)g.Tag, abbruch);
        var laufend = (await vertraege.ZeilenAsync(db.Q<Sponsoringvertrag>(), abbruch)).Where(v => v.Stand is Vertragsstand.Laeuft or Vertragsstand.LaeuftAus).ToLookup(v => v.OrganisationId);
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, firmen.Select(o => o.BetreuendePersonId).OfType<Guid>().Distinct().ToList(), abbruch);
        return firmen.Select(o => new Sponsorzeile(o.Id, o.Name, o.Ort, o.BetreuendePersonId is { } p ? namen.GetValueOrDefault(p) : null, laufend[o.Id].Sum(v => v.JahresbetragCent),
                laufend[o.Id].Where(v => v.Stand == Vertragsstand.LaeuftAus).Select(v => (DateOnly?)v.LetzterTag).Min(), zuletzt.GetValueOrDefault(o.Id)))
            .OrderBy(z => z.EndetAm ?? DateOnly.MaxValue).ThenBy(z => z.LaufendCent == 0).ThenBy(z => z.Name, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>Nimmt eine Firma auf; gibt es sie schon (Gastverein, Spender), ist es dieselbe. Zuständig wird, wer sie aufnimmt.</summary>
    public async Task<Ergebnis<Guid>> AufnehmenAsync(string name, CancellationToken abbruch = default)
    {
        (await DarfAsync(abbruch)).Sicherstellen();
        var vorgang = db.NeuerVorgang("Sponsor aufgenommen", ausfuehrung, zeit);
        var o = await OrganisationsDienst.FindenOderAnlegenAsync(db, VersammlungsDienst.Kurz(name, "Bitte den Namen der Firma oder Stiftung angeben"), vorgang, abbruch);
        if (o.BetreuendePersonId is null)
        {
            o.BetreuendePersonId = ausfuehrung.PersonId;
            if (o.AngelegtDurchId != vorgang.Id)
            {
                o.GeaendertVon(vorgang);
            }
        }

        await db.SaveChangesAsync(abbruch);
        return new(o.Id, NaechsteSchritte.Mit($"„{o.Name}“ steht auf der Liste.", new Folgeschritt("Ansprechpartner eintragen", $"/sponsoren/{o.Id}", true)));
    }

    public async Task<Sponsoransicht> AnsichtAsync(Guid id, CancellationToken abbruch = default)
    {
        var o = await FirmaAsync(id, abbruch);
        var logo = await db.Q<Domain.Verein.Vereinszeichen>().Where(z => z.OrganisationId == id).Select(z => z.BildId).FirstOrDefaultAsync(abbruch);
        var partner = await db.Q<Ansprechpartner>().AsNoTracking().Where(a => a.OrganisationId == id && a.BeendetDurchId == null).OrderBy(a => a.Id).ToListAsync(abbruch);
        var kontakte = await db.Q<Sponsorkontakt>().AsNoTracking().Include(k => k.Vorgang).Where(k => k.OrganisationId == id).OrderByDescending(k => k.Tag).ThenByDescending(k => k.Id).ToListAsync(abbruch);
        var ids = partner.Select(a => a.PersonId).ToList();
        var wege = (await db.Gueltig<Kontaktweg>(Heute).AsNoTracking().Where(k => ids.Contains(k.PersonId)).OrderBy(k => k.Reihenfolge).ToListAsync(abbruch)).ToLookup(k => k.PersonId);
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, [.. ids, .. kontakte.Select(k => k.Vorgang.HandelndePersonId).OfType<Guid>()], abbruch);
        var team = await TeamAsync(abbruch);
        if (o.BetreuendePersonId is { } p && team.All(x => x.Id != p))
        {
            team.Add(new(p, (await Versammlungsrechte.NamenAsync(db, Heute, [p], abbruch)).GetValueOrDefault(p, "?")));
        }

        return new(id, new(o.Name, o.Strasse, o.Postleitzahl, o.Ort, o.BetreuendePersonId), logo, (await Bilder.TexteAsync(db, [logo], abbruch)).Values.FirstOrDefault(),
            partner.Select(a => new Ansprechzeile(a.Id, namen.GetValueOrDefault(a.PersonId, "?"), a.Aufgabenbereich, wege[a.PersonId].FirstOrDefault(w => w.Art != Kontaktart.Mail)?.Wert,
                wege[a.PersonId].FirstOrDefault(w => w.Art == Kontaktart.Mail)?.Wert)).ToList(),
            kontakte.Select(k => new Kontaktzeile(k.Id, k.Tag, k.Anlass, k.Text, k.Vorgang.HandelndePersonId is { } w ? namen.GetValueOrDefault(w) : null)).ToList(),
            await vertraege.ZeilenAsync(db.Q<Sponsoringvertrag>().Where(v => v.OrganisationId == id), abbruch), await aufgaben.ZumAnlassAsync(new(OrganisationId: id), abbruch), team);
    }

    /// <summary>Wer zuständig sein kann: alle mit einer Funktion, die Sponsoren betreuen darf.</summary>
    private async Task<List<Personenwahl>> TeamAsync(CancellationToken abbruch)
    {
        var ids = await Kassenrechte.Sponsoringteam(db, Heute).ToListAsync(abbruch);
        return (await Versammlungsrechte.NamenAsync(db, Heute, ids, abbruch)).Select(n => new Personenwahl(n.Key, n.Value)).OrderBy(n => n.Name, StringComparer.CurrentCulture).ToList();
    }

    public async Task<NaechsteSchritte> AendernAsync(Guid id, Sponsorangaben e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        var o = await FirmaAsync(id, abbruch);
        var name = VersammlungsDienst.Kurz(e.Name, "Bitte den Namen angeben");
        var gleich = Suchtext.Normalisieren(name);
        if ((await db.Q<Organisation>().Where(x => x.Id != id && x.BeendetDurchId == null).Select(x => x.Name).ToListAsync(abbruch)).Any(n => Suchtext.Normalisieren(n) == gleich))
        {
            throw new FachlicherFehler("SCHON_VORHANDEN", $"„{name}“ gibt es schon.");
        }

        if (e.BetreuendePersonId is { } p && p != o.BetreuendePersonId && !await Kassenrechte.Sponsoringteam(db, Heute).ContainsAsync(p, abbruch))
        {
            throw new FachlicherFehler("PERSON_PASST_NICHT", "Zuständig sein können Sponsoringteam, Kasse, Vorstand und Geschäftsführung.");
        }

        (o.Name, o.Strasse, o.Postleitzahl, o.Ort, o.BetreuendePersonId) = (name, Feld(e.Strasse), Feld(e.Postleitzahl), Feld(e.Ort), e.BetreuendePersonId);
        o.GeaendertVon(db.NeuerVorgang("Sponsor geändert", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return Schritte(id, "Gespeichert.");

        static string? Feld(string? t) => string.IsNullOrWhiteSpace(t) ? null : VersammlungsDienst.Kurz(t, "Bitte kürzer fassen");
    }

    public async Task<NaechsteSchritte> LogoAsync(Guid id, byte[]? inhalt, string? alternativtext, CancellationToken abbruch = default)
    {
        var o = await FirmaAsync(id, abbruch);
        var vorgang = db.NeuerVorgang(inhalt is null ? "Logo entfernt" : "Logo gespeichert", ausfuehrung, zeit);
        var alt = await Verein.ZeichenDienst.BildSetzenAsync(db, o.Id, null, inhalt, alternativtext, vorgang, abbruch);
        await db.SaveChangesAsync(abbruch);
        await Bilder.LoeschenAsync(db, alt, abbruch);
        return Schritte(id, inhalt is null ? "Das Logo ist entfernt." : "Das Logo ist gespeichert. Auf dem Monitor erscheint es, wenn der Vertrag das vorsieht.");
    }

    public async Task<NaechsteSchritte> AnsprechpartnerAsync(Guid id, string vorname, string nachname, string? aufgabenbereich, string? telefon, string? mail, CancellationToken abbruch = default)
    {
        await FirmaAsync(id, abbruch);
        var (vor, nach) = (VersammlungsDienst.Kurz(vorname, "Bitte Vor- und Nachnamen angeben"), VersammlungsDienst.Kurz(nachname, "Bitte Vor- und Nachnamen angeben"));
        var adresse = VersammlungsDienst.Leer(mail);
        if (adresse is not null && !System.Net.Mail.MailAddress.TryCreate(adresse, out _))
        {
            throw new FachlicherFehler("MAIL_UNGUELTIG", "Die Mailadresse stimmt nicht.");
        }

        var vorgang = db.NeuerVorgang("Ansprechpartner eingetragen", ausfuehrung, zeit);
        var person = new Person();
        var a = new Ansprechpartner { OrganisationId = id, PersonId = person.Id, Aufgabenbereich = VersammlungsDienst.Leer(aufgabenbereich) };
        a.AngelegtVon(vorgang);
        db.AddRange(person, a, Zeitachse.Erfassen(new Personenname { PersonId = person.Id, Vorname = vor, Nachname = nach }, Heute, null, vorgang));
        foreach (var (art, wert) in new[] { (Kontaktart.TelefonFest, VersammlungsDienst.Leer(telefon)), (Kontaktart.Mail, adresse) })
        {
            if (wert is not null)
            {
                db.Add(Zeitachse.Erfassen(new Kontaktweg { PersonId = person.Id, Art = art, Wert = VersammlungsDienst.Kurz(wert, "Bitte kürzer fassen") }, Heute, null, vorgang));
            }
        }

        await db.SaveChangesAsync(abbruch);
        return Schritte(id, $"{vor} {nach} ist eingetragen.");
    }

    public async Task<NaechsteSchritte> AnsprechpartnerEntfernenAsync(Guid ansprechpartnerId, CancellationToken abbruch = default)
    {
        (await DarfAsync(abbruch)).Sicherstellen();
        var a = await db.Q<Ansprechpartner>().FirstOrDefaultAsync(x => x.Id == ansprechpartnerId && x.BeendetDurchId == null, abbruch) ?? throw Unbekannt();
        a.BeendetVon(db.NeuerVorgang("Ansprechpartner ausgetragen", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return Schritte(a.OrganisationId, "Ausgetragen.");
    }

    /// <summary>Hält ein Gespräch fest und merkt auf Wunsch den nächsten Schritt als Aufgabe vor.</summary>
    public async Task<NaechsteSchritte> KontaktAsync(Guid id, DateOnly tag, Kontaktanlass anlass, string text, string? naechsterSchritt = null, DateOnly? bis = null, CancellationToken abbruch = default)
    {
        var o = await FirmaAsync(id, abbruch);
        if (tag > Heute || !Enum.IsDefined(anlass) || string.IsNullOrWhiteSpace(text) || text.Length > 4000)
        {
            throw new FachlicherFehler("KONTAKT_UNVOLLSTAENDIG", "Bitte einen Tag bis heute und kurz notieren, was besprochen wurde.");
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        var k = new Sponsorkontakt { OrganisationId = id, Tag = tag, Anlass = anlass, Text = text.Trim() };
        k.Durch(db.NeuerVorgang("Kontakt mit Sponsor notiert", ausfuehrung, zeit));
        db.Add(k);
        await db.SaveChangesAsync(abbruch);
        if (VersammlungsDienst.Leer(naechsterSchritt) is { } was)
        {
            await aufgaben.AnlegenAsync(new(null, null, null, was, null, bis, null, o.BetreuendePersonId ?? ausfuehrung.PersonId), new Aufgabenanlass(OrganisationId: id), abbruch);
        }

        await transaktion.CommitAsync(abbruch);
        return Schritte(id, VersammlungsDienst.Leer(naechsterSchritt) is null ? "Notiert." : "Notiert. Der nächste Schritt steht auf der Aufgabenliste.");
    }

    private async Task<Organisation> FirmaAsync(Guid id, CancellationToken abbruch)
    {
        (await DarfAsync(abbruch)).Sicherstellen();
        return await db.Q<Organisation>().FirstOrDefaultAsync(o => o.Id == id, abbruch) ?? throw Unbekannt();
    }

    private static FachlicherFehler Unbekannt() => new("UNBEKANNT", "Diesen Eintrag gibt es nicht (mehr).", abhilfe: new("Sponsoren", "sponsoren"));

    private static NaechsteSchritte Schritte(Guid id, string text) => NaechsteSchritte.Mit(text, new Folgeschritt("Vertrag anlegen", $"/sponsoren/{id}#vertrag", true));
}
