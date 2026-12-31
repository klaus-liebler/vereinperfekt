using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Application.Turniere;

/// <summary>Startgeld für gemeldete Gastmannschaften, gemeinsam für Portal und Turnierleitung. Ohne Rechteprüfung; gerufen in der Transaktion des Dienstes.</summary>
internal static class Turnierstartgeld
{
    /// <summary>
    /// Fordert das Startgeld des Turniers, je Gastverein in einer Bestellung, ohne Verein je Mannschaft. Eigene Mannschaften zahlen nichts. Die Mannschaften
    /// dürfen neu und noch nicht gespeichert sein.
    /// </summary>
    /// <returns>Geforderter Betrag.</returns>
    public static async Task<long> FordernAsync(Datenbank db, Vorgang vorgang, Turnier t, DateOnly turniertag, DateOnly heute, IReadOnlyCollection<Turniermannschaft> mannschaften, CancellationToken abbruch)
    {
        if (t.StartgeldCent is not > 0)
        {
            return 0;
        }

        var summe = 0L;
        foreach (var g in mannschaften.Where(m => m.EinheitId is null).GroupBy(m => m.OrganisationId ?? m.Id))
        {
            await db.SaveChangesAsync(abbruch);
            var bestellung = await Bestellungen(db, t.Id, g.First().OrganisationId, g.First().Id).Select(b => (Guid?)b.Id).FirstOrDefaultAsync(abbruch);
            if (bestellung is null)
            {
                var neu = new Bestellung { Zahlweg = Zahlweg.Ueberweisung };
                neu.AngelegtVon(vorgang);
                db.Add(neu);
                bestellung = neu.Id;
            }

            // Im Einzelturnier kein Name im Beleg: Er bliebe sonst nach der Löschfrist stehen.
            summe += (await BestellDienst.FordernAsync(db, vorgang, bestellung.Value, Startgeldregel.Faellig(heute, turniertag), g.Select(m => new Forderungsposition
            {
                TurniermannschaftId = m.Id, Art = Positionsart.Startgeld, BetragCent = t.StartgeldCent.Value, Text = $"Startgeld {(t.Einzelturnier ? Namensregeln.Startnummer(m.Setzplatz) : m.Name)}",
            }), abbruch)).Cent;
        }

        await db.SaveChangesAsync(abbruch);
        return summe;
    }

    public static Task<bool> ZuruecknehmenAsync(Datenbank db, Vorgang vorgang, IReadOnlyCollection<Guid> mannschaften, DateOnly turniertag, DateOnly heute, CancellationToken abbruch) =>
        Startgeldregel.ZuruecknehmenAsync(db, vorgang, db.Q<Forderungsposition>().Where(p => p.TurniermannschaftId != null && mannschaften.Contains(p.TurniermannschaftId.Value)),
            db.Q<Forderungsposition>().Where(p => p.TurniermannschaftId != null && !mannschaften.Contains(p.TurniermannschaftId.Value)), Startgeldregel.Faellig(heute, turniertag), abbruch);

    public static Task<Dictionary<Guid, Startgeldstand>> StaendeAsync(Datenbank db, IReadOnlyCollection<Guid> mannschaften, CancellationToken abbruch) =>
        Startgeldregel.StaendeAsync(db, db.Q<Forderungsposition>().Where(p => p.TurniermannschaftId != null && mannschaften.Contains(p.TurniermannschaftId.Value)), p => p.TurniermannschaftId!.Value, mannschaften, abbruch);

    /// <summary>Bestellung eines Gastvereins bei diesem Turnier oder, ohne Verein, einer einzelnen Mannschaft. Sie steht nirgends eigens, sondern ergibt sich aus den Belegen.</summary>
    public static IQueryable<Bestellung> Bestellungen(Datenbank db, Guid turnierId, Guid? organisationId, Guid? mannschaftId) =>
        db.Q<Bestellung>().Where(b => db.Q<Forderung>().Any(f => f.BestellungId == b.Id && db.Q<Forderungsposition>().Any(p => p.ForderungId == f.Id
            && db.Q<Turniermannschaft>().Any(m => m.Id == p.TurniermannschaftId && m.TurnierId == turnierId && (organisationId == null ? m.Id == mannschaftId : m.OrganisationId == organisationId)))));
}

/// <summary>Was der Gastverein im Meldeportal zum Startgeld sieht.</summary>
/// <param name="BetragCent">Startgeld je neuer Meldung; leer = keins.</param>
/// <param name="Forderungen">Nicht stornierte Forderungen mit dem Weg zum Bezahlen.</param>
/// <param name="Name">Ansprechperson für die Zahlung, freiwillig.</param>
/// <param name="Mail">Adresse für die Zahlungsinfo, freiwillig.</param>
/// <param name="Zahlarten">Eingeschaltete Online-Zahlarten.</param>
public sealed record Startgeldportal(int? BetragCent, IReadOnlyList<(OffeneForderung Forderung, Ueberweisungsangaben? Ueberweisung)> Forderungen, string? Name, string? Mail, IReadOnlyList<Onlinezahlart> Zahlarten);

/// <summary>
/// Startgeld für Turniere (FA-819): Die Turnierleitung schaltet es je Turnier ein, Gastvereine zahlen im Meldeportal per Überweisung oder online. Der
/// Betrag gilt vom Tag der Meldung an fest, weil er im Beleg steht.
/// </summary>
public sealed class StartgeldDienst(Datenbank db, TurnierDienst turniere, ZahlungsDienst zahlungen, OnlinezahlungsDienst online, BestellDienst bestellungen, IAusfuehrung ausfuehrung, TimeProvider zeit,
    Turnierereignisse ereignisse)
{
    private const string Mailanlass = "Startgeld Turnier";

    public const int HoechstensCent = 100_000;

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    // ---- Turnierleitung ----

    /// <summary>Startgeld je Mannschaft oder Person; leer oder 0 schaltet es für neue Meldungen aus. Bestehende Forderungen ändern sich nie.</summary>
    /// <param name="turnierId">Turnier.</param>
    /// <param name="cent">Betrag.</param>
    /// <param name="nachfordern">Auch von den schon gemeldeten Gästen fordern, von denen noch nichts gefordert wurde.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<NaechsteSchritte> SetzenAsync(Guid turnierId, int? cent, bool nachfordern, CancellationToken abbruch = default)
    {
        (await turniere.DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        if (cent is < 0 or > HoechstensCent)
        {
            throw new FachlicherFehler("BETRAG_UNGUELTIG", $"Das Startgeld liegt zwischen 0 und {Geld.Text(HoechstensCent)}.");
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        var (t, v) = await turniere.LadenAsync(turnierId, verfolgen: true, abbruch: abbruch);
        var vorgang = db.NeuerVorgang("Startgeld geändert", ausfuehrung, zeit);
        t.StartgeldCent = cent is > 0 ? cent : null;
        t.GeaendertVon(vorgang);
        var summe = 0L;
        if (nachfordern && t.StartgeldCent is not null)
        {
            var gaeste = await db.Q<Turniermannschaft>().Where(m => m.TurnierId == turnierId && m.BeendetDurchId == null && m.EinheitId == null).OrderBy(m => m.Setzplatz).ToListAsync(abbruch);
            var staende = await Turnierstartgeld.StaendeAsync(db, gaeste.ConvertAll(m => m.Id), abbruch);
            summe = await Turnierstartgeld.FordernAsync(db, vorgang, t, v.Tag(t), Heute, gaeste.Where(m => staende[m.Id] == Startgeldstand.Frei).ToList(), abbruch);
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        ereignisse.Melden(turnierId);
        return NaechsteSchritte.Mit((t.StartgeldCent is { } neu ? $"Neue Meldungen von Gästen kosten {Geld.Text(neu)}." : "Neue Meldungen sind kostenlos.")
            + (summe > 0 ? $" Von schon Gemeldeten sind {Geld.Text(summe)} gefordert; bitte sagen Sie es den Vereinen." : string.Empty));
    }

    /// <summary>Fordert das Startgeld einer Mannschaft nach, z. B. nach einem Irrtum beim Erlassen.</summary>
    public async Task<NaechsteSchritte> FordernAsync(Guid mannschaftId, CancellationToken abbruch = default)
    {
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        var (m, t, tag) = await ZumLeitenAsync(mannschaftId, abbruch);
        if (t.StartgeldCent is null || m.EinheitId is not null)
        {
            throw new FachlicherFehler("KEIN_STARTGELD", m.EinheitId is not null ? "Eigene Mannschaften zahlen kein Startgeld." : "Für dieses Turnier ist kein Startgeld eingestellt.");
        }

        if ((await Turnierstartgeld.StaendeAsync(db, [m.Id], abbruch))[m.Id] is Startgeldstand.Offen or Startgeldstand.Bezahlt)
        {
            throw new FachlicherFehler("SCHON_GEFORDERT", $"Von „{m.Name}“ ist das Startgeld schon gefordert.");
        }

        var summe = await Turnierstartgeld.FordernAsync(db, db.NeuerVorgang("Startgeld gefordert", ausfuehrung, zeit), t, tag, Heute, [m], abbruch);
        await transaktion.CommitAsync(abbruch);
        ereignisse.Melden(t.Id);
        return NaechsteSchritte.Mit($"Von „{m.Name}“ sind {Geld.Text(summe)} gefordert.");
    }

    /// <summary>Erlässt das noch nicht gezahlte Startgeld einer Mannschaft; der Beleg wird storniert, der Grund steht im Vorgang.</summary>
    public async Task<NaechsteSchritte> ErlassenAsync(Guid mannschaftId, string grund, CancellationToken abbruch = default)
    {
        if (string.IsNullOrWhiteSpace(grund))
        {
            throw new FachlicherFehler("GRUND_FEHLT", "Bitte einen Grund angeben; er bleibt im Verein.");
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        var (m, t, tag) = await ZumLeitenAsync(mannschaftId, abbruch);
        if ((await Turnierstartgeld.StaendeAsync(db, [m.Id], abbruch))[m.Id] != Startgeldstand.Offen)
        {
            throw new FachlicherFehler("NICHTS_OFFEN", $"Von „{m.Name}“ ist kein Startgeld offen.");
        }

        if (await Turnierstartgeld.ZuruecknehmenAsync(db, db.NeuerVorgang("Startgeld erlassen", ausfuehrung, zeit, grund.Trim()), [m.Id], tag, Heute, abbruch))
        {
            throw new FachlicherFehler("SCHON_GEZAHLT", "Für diese Forderung ist schon Geld eingegangen oder unterwegs. Erstatten kann es nur die Kasse.", abhilfe: new("Offene Forderungen", "finanzen/offen"));
        }

        await transaktion.CommitAsync(abbruch);
        ereignisse.Melden(t.Id);
        return NaechsteSchritte.Mit($"Das Startgeld von „{m.Name}“ ist erlassen.");
    }

    private async Task<(Turniermannschaft Mannschaft, Turnier Turnier, DateOnly Tag)> ZumLeitenAsync(Guid mannschaftId, CancellationToken abbruch)
    {
        var m = await db.Q<Turniermannschaft>().FirstOrDefaultAsync(x => x.Id == mannschaftId && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diese Meldung gibt es nicht.");
        (await turniere.DarfLeitenAsync(m.TurnierId, abbruch)).Sicherstellen();
        var (t, v) = await turniere.LadenAsync(m.TurnierId, abbruch: abbruch);
        return (m, t, v.Tag(t));
    }

    // ---- Meldeportal (ohne Konto) ----

    public async Task<Startgeldportal?> PortalAsync(string code, CancellationToken abbruch = default)
    {
        if (await turniere.GeraetAsync(code, Zugangslinkart.Gastverein, abbruch) is not { } zugang)
        {
            return null;
        }

        var betrag = await db.Q<Turnier>().Where(t => t.Id == zugang.TurnierId).Select(t => t.StartgeldCent).SingleAsync(abbruch);
        var bestellung = await BestellungAsync(zugang, abbruch);
        return new(betrag, bestellung is null ? [] : await zahlungen.BestellungAsync(bestellung.Id, abbruch), bestellung?.Name, bestellung?.Mail, await online.ZahlartenAsync(Zahlungszweck.Startgeld, abbruch));
    }

    /// <summary>Ansprechperson und Adresse für die Zahlungsinfo, freiwillig; mit Adresse geht die Zahlungsinfo gleich hinaus.</summary>
    public async Task<NaechsteSchritte> KontaktAsync(string code, string? name, string? mail, CancellationToken abbruch = default)
    {
        var zugang = await ZugangAsync(code, abbruch);
        var b = await BestellungAsync(zugang, abbruch) ?? throw new FachlicherFehler("NICHTS_OFFEN", "Es ist kein Startgeld zu zahlen; eine Adresse brauchen wir nicht.");
        (name, mail) = (string.IsNullOrWhiteSpace(name) ? null : name.Trim(), string.IsNullOrWhiteSpace(mail) ? null : mail.Trim());
        if (name?.Length > 120 || (mail is not null && !BestellDienst.MailGueltig(mail)))
        {
            throw new FachlicherFehler("KONTAKT_UNGUELTIG", "Bitte Name (höchstens 120 Zeichen) und Mailadresse prüfen.");
        }

        var vorgang = db.NeuerVorgang("Kontakt zum Startgeld angegeben", ausfuehrung, zeit, zugangslink: zugang.Id);
        (b.Name, b.Mail) = (name, mail);
        b.GeaendertVon(vorgang);
        var (t, v) = await turniere.LadenAsync(zugang.TurnierId!.Value, abbruch: abbruch);
        var offen = (await zahlungen.BestellungAsync(b.Id, abbruch)).Where(f => f.Forderung.OffenCent > 0).ToList();
        var zeilen = offen.Select(f => $"- {Geld.Text(f.Forderung.OffenCent)} bis zum {f.Forderung.Faellig:dd.MM.yyyy}"
            + (f.Ueberweisung is { } u ? $"\n  {u.Empfaenger}, IBAN {u.Iban}, Verwendungszweck: {u.Verwendungszweck}" : string.Empty));
        var gesendet = offen.Count > 0 && await bestellungen.MailAsync(vorgang, b, TurnierDienst.Turniername(v, t), v, t, "Startgeld", $"für Ihre Meldung ist noch Startgeld offen:\n\n{string.Join("\n", zeilen)}",
            ("Mannschaften und Zahlung", $"/meldung/{code}"), string.Empty, Mailanlass, abbruch);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit(mail is null ? "Gespeichert, ohne Mailadresse." : gesendet ? "Gespeichert. Die Zahlungsinfo kommt per Mail." : "Gespeichert.");
    }

    /// <summary>Beginnt die Online-Zahlung einer Forderung des Gastvereins; der Link weist aus.</summary>
    public async Task<Uri> BezahlenAsync(string code, Guid forderungId, Onlinezahlart zahlart, Func<Guid, Uri> rueckkehr, CancellationToken abbruch = default)
    {
        var b = await BestellungAsync(await ZugangAsync(code, abbruch), abbruch) ?? throw new FachlicherFehler("FORDERUNG_UNBEKANNT", "Diese Forderung gibt es nicht.");
        return await online.BeginnenAsync(b, forderungId, zahlart, rueckkehr, abbruch);
    }

    private async Task<Zugangslink> ZugangAsync(string code, CancellationToken abbruch) => await turniere.GeraetAsync(code, Zugangslinkart.Gastverein, abbruch)
        ?? throw new FachlicherFehler("LINK_UNGUELTIG", "Dieser Meldelink gilt nicht (mehr). Bitte bei der Turnierleitung nachfragen.");

    private Task<Bestellung?> BestellungAsync(Zugangslink zugang, CancellationToken abbruch) =>
        Turnierstartgeld.Bestellungen(db, zugang.TurnierId!.Value, zugang.OrganisationId, null).OrderBy(b => b.Id).FirstOrDefaultAsync(abbruch);
}
