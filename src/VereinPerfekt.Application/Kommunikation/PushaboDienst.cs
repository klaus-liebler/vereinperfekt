using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;

namespace VereinPerfekt.Application.Kommunikation;

public sealed record Pushgeraet(Guid Id, string Geraet, DateTimeOffset AngemeldetAm);

/// <summary>Mitteilungen auf eigenen Geräten ein- und ausschalten (FA-402). Ohne <see cref="VapidSchluessel"/> ist Web Push ausgeschaltet.</summary>
public sealed class PushaboDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, Postausgang postausgang, VapidSchluessel? vapid = null)
{
    /// <summary>Öffentlicher Schlüssel für die Anmeldung im Browser; <c>null</c>, wenn diese Installation keinen Web Push verschickt.</summary>
    public string? OeffentlicherSchluessel => vapid?.Oeffentlich;

    private Guid Angemeldet() => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    public async Task<IReadOnlyList<Pushgeraet>> MeineAsync(CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        return await db.Q<Pushabo>().AsNoTracking().Where(a => a.PersonId == ich && a.BeendetDurchId == null).OrderBy(a => a.AngelegtDurch.Zeitpunkt)
            .Select(a => new Pushgeraet(a.Id, a.Geraet, a.AngelegtDurch.Zeitpunkt)).ToListAsync(abbruch);
    }

    /// <summary>Wie Einladungen und Erinnerungen zu Terminen kommen sollen; leer = noch nicht gewählt, dann gilt beides (UC-714).</summary>
    public async Task<Zustellwahl?> WunschAsync(CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        return await db.Q<Zustellwunsch>().Where(w => w.PersonId == ich).Select(w => (Zustellwahl?)w.Wahl).FirstOrDefaultAsync(abbruch);
    }

    public async Task<NaechsteSchritte> WunschSetzenAsync(Zustellwahl wahl, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        if (!Enum.IsDefined(wahl))
        {
            throw new FachlicherFehler("WAHL_UNGUELTIG", "Bitte Mitteilung, Mail oder beides wählen.");
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync($"zustellwunsch:{ich}", abbruch);
        var w = await db.Q<Zustellwunsch>().FirstOrDefaultAsync(x => x.PersonId == ich, abbruch);
        if (w?.Wahl != wahl)
        {
            var vorgang = db.NeuerVorgang("Weg für Einladungen gewählt", ausfuehrung, zeit);
            if (w is null)
            {
                w = new Zustellwunsch { PersonId = ich, Wahl = wahl };
                w.AngelegtVon(vorgang);
                db.Add(w);
            }
            else
            {
                w.Wahl = wahl;
                w.GeaendertVon(vorgang);
            }

            await db.SaveChangesAsync(abbruch);
        }

        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit(wahl switch
        {
            Zustellwahl.Mail => "Einladungen kommen als Mail.",
            Zustellwahl.Mitteilung => (await postausgang.MitGeraetAsync([ich], abbruch)).Count > 0 ? "Einladungen kommen als Mitteilung. Bleibt eine ohne Antwort, kommt nach einem Tag eine Mail."
                : "Einladungen kommen als Mitteilung, sobald ein Gerät eingeschaltet ist, bis dahin als Mail.",
            _ => "Einladungen kommen als Mitteilung und als Mail.",
        });
    }

    /// <summary>Gerät anmelden. War derselbe Browser schon angemeldet (auch für eine andere Person), endet die frühere Anmeldung.</summary>
    public async Task<NaechsteSchritte> AnmeldenAsync(string? endpunkt, string? p256dh, string? auth, string? browserkennung, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        if (vapid is null)
        {
            throw new FachlicherFehler("PUSH_AUS", "Mitteilungen aufs Handy sind für diesen Verein noch nicht eingeschaltet.");
        }

        if (!Pushregeln.ZulaessigerEndpunkt(endpunkt) || !Pushregeln.GueltigeSchluessel(p256dh, auth))
        {
            throw new FachlicherFehler("PUSH_UNGUELTIG", "Dieser Browser hat keine brauchbare Anmeldung geliefert. Bitte Chrome, Edge, Firefox oder Safari verwenden.");
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync("pushabo", abbruch);
        var vorgang = db.NeuerVorgang("Gerät für Mitteilungen angemeldet", ausfuehrung, zeit);
        foreach (var alt in await db.Q<Pushabo>().Where(a => a.Endpunkt == endpunkt && a.BeendetDurchId == null).ToListAsync(abbruch))
        {
            alt.Beenden(vorgang);
        }

        await db.SaveChangesAsync(abbruch);
        if (await db.Q<Pushabo>().CountAsync(a => a.PersonId == ich && a.BeendetDurchId == null, abbruch) >= Pushregeln.HoechstensGeraete)
        {
            throw new FachlicherFehler("ZU_VIELE_GERAETE", $"Höchstens {Pushregeln.HoechstensGeraete} Geräte. Bitte zuerst ein altes abmelden.");
        }

        var geraet = Pushregeln.Geraetename(browserkennung);
        var abo = new Pushabo { PersonId = ich, Endpunkt = endpunkt!, P256dh = p256dh!, Auth = auth!, Geraet = geraet };
        abo.AngelegtVon(vorgang);
        db.Add(abo);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"Mitteilungen sind auf diesem Gerät eingeschaltet ({geraet}). Schicken Sie sich am besten gleich eine Testmitteilung.");
    }

    public async Task<NaechsteSchritte> AbmeldenAsync(Guid id, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var abo = await db.Q<Pushabo>().FirstOrDefaultAsync(a => a.Id == id && a.PersonId == ich && a.BeendetDurchId == null, abbruch)
                  ?? throw new FachlicherFehler("UNBEKANNT", "Dieses Gerät ist nicht (mehr) angemeldet.");
        abo.Beenden(db.NeuerVorgang("Gerät für Mitteilungen abgemeldet", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"„{abo.Geraet}“ bekommt keine Mitteilungen mehr.");
    }

    public async Task<NaechsteSchritte> TestenAsync(CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var vorgang = Vorgang.Neu("Testmitteilung", zeit.GetUtcNow(), ausfuehrung.Kanal, ich);
        if ((await postausgang.PushEinstellenAsync(vorgang, [ich], "Testmitteilung", "Mitteilungen aus VereinPerfekt kommen auf diesem Gerät an.",
                "mitteilungen", "Testmitteilung", abbruch)).Count == 0)
        {
            throw new FachlicherFehler("KEIN_GERAET", "Es ist noch kein Gerät angemeldet.");
        }

        db.Add(vorgang);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Die Testmitteilung ist unterwegs und sollte in etwa einer Minute ankommen.");
    }
}
