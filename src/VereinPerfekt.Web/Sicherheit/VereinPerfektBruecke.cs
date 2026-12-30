using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using CorePerfect.Sicherheit;

namespace VereinPerfekt.Web.Sicherheit;

/// <summary>
/// Brücke des Bausteins „Anmeldung“ (coreperfect) zu VereinPerfekt: Konten sind die <see cref="Zugang"/>-Sätze, eine Person hat höchstens einen.
/// Aktiv ist ein Zugang, wenn er nicht gesperrt ist und die Person heute eine Rolle im Verein hat (Mitgliedschaft, Funktion oder
/// Sorgebeziehung zu einem Mitglied, FA-209). Funktionen mit Verwaltungs- oder Finanzrechten und Zugriff auf besonders geschützte Daten verlangen einen zweiten Faktor (FA-101).
/// </summary>
internal sealed class VereinPerfektBruecke(Datenbank db, TimeProvider zeit, IConfiguration k, IWebHostEnvironment umgebung, IServiceProvider dienste) : IAnmeldeBruecke
{
    public static readonly IReadOnlySet<Rolle> PflichtZumZweitenFaktor = new HashSet<Rolle>
    {
        Rolle.Vorstand, Rolle.Geschaeftsfuehrung, Rolle.Kassenwart, Rolle.Kassenfuehrung, Rolle.Kassenpruefung, Rolle.Systemverwaltung,
        Rolle.Inklusionsbeauftragte, Rolle.Kinderschutzbeauftragte,   // sehen besonders geschützte Daten (Modul 5, 6)
    };

    private static readonly IReadOnlySet<string> Verwaltung = new HashSet<string>(StringComparer.Ordinal)
    {
        nameof(Rolle.Vorstand), nameof(Rolle.Geschaeftsfuehrung), nameof(Rolle.Systemverwaltung),
    };

    private sealed record Stand(Zugang Zugang, string Name, string? Mail, IReadOnlyList<Rolle> Funktionen, bool Mitglied, bool Sorgend, bool Aktiv);

    private readonly Dictionary<Guid, Stand> stand = [];

    public string Produkt => "VereinPerfekt";

    /// <summary>Klick-Anmeldung ohne Passwort: nur in der Entwicklung und in einer Lerninstanz mit erfundenen Daten (Instanz:Art=Lernen).</summary>
    public bool TestanmeldungErlaubt => umgebung.IsDevelopment() || string.Equals(k["Instanz:Art"], "Lernen", StringComparison.OrdinalIgnoreCase);

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    private async Task<Stand?> StandAsync(Zugang? zugang, CancellationToken abbruch)
    {
        if (zugang is null)
        {
            return null;
        }

        if (stand.TryGetValue(zugang.Id, out var s))
        {
            return s;
        }

        var heute = Heute;
        var p = zugang.PersonId;
        var name = await db.Gueltig<Personenname>(heute).Where(n => n.PersonId == p).Select(n => (n.Rufname ?? n.Vorname) + " " + n.Nachname)
            .FirstOrDefaultAsync(abbruch) ?? zugang.Kennung;
        var mail = await db.Gueltig<Kontaktweg>(heute).Where(w => w.PersonId == p && w.Art == Kontaktart.Mail).OrderBy(w => w.Reihenfolge)
            .Select(w => w.Wert).FirstOrDefaultAsync(abbruch);
        var funktionen = await db.Gueltig<Funktion>(heute).Where(f => f.PersonId == p).Select(f => f.Rolle).Distinct().ToListAsync(abbruch);
        var mitglied = await db.Gueltig<Mitgliedschaft>(heute).AnyAsync(m => m.PersonId == p, abbruch);
        var sorgend = await db.Q<Sorgebeziehung>().Where(b => b.PersonId == p)
            .Join(db.Gueltig<Sorgebeziehungsversion>(heute), b => b.Id, v => v.SorgebeziehungId, (b, v) => b.KindId)
            .AnyAsync(kind => db.Gueltig<Mitgliedschaft>(heute).Any(m => m.PersonId == kind), abbruch);
        var gesperrt = await db.Gueltig<Zugangssperre>(heute).AnyAsync(x => x.ZugangId == zugang.Id, abbruch);
        s = new Stand(zugang, name, mail, funktionen, mitglied, sorgend, !gesperrt && (mitglied || sorgend || funktionen.Count > 0));
        stand[zugang.Id] = s;
        return s;
    }

    private static Fachkonto Fach(Stand s) => new(s.Zugang.Id, s.Zugang.Kennung, s.Name, s.Mail, Rollentexte(s), s.Aktiv,
        s.Funktionen.Any(PflichtZumZweitenFaktor.Contains));

    private static List<string> Rollentexte(Stand s)
    {
        var texte = s.Funktionen.Select(f => Anzeige.Text(f)).ToList();
        if (s.Mitglied)
        {
            texte.Add("Mitglied");
        }

        if (s.Sorgend)
        {
            texte.Add("Elternteil/Sorgeberechtigt");
        }

        return texte;
    }

    /// <summary>Sperre aus der Zugangsverwaltung auch in VereinPerfekt festhalten (keine Mitteilungen, kein Kalender-Abo mehr).</summary>
    public Task GesperrtAsync(Guid konto, bool gesperrt, CancellationToken abbruch = default) =>
        dienste.GetRequiredService<Application.Identitaet.ZugangDienst>().SperreFesthaltenAsync(konto, gesperrt, abbruch);

    public async Task<Fachkonto?> KontoAsync(Guid id, CancellationToken abbruch = default) =>
        await StandAsync(await db.Q<Zugang>().SingleOrDefaultAsync(z => z.Id == id, abbruch), abbruch) is { } s ? Fach(s) : null;

    public async Task<Fachkonto?> KontoNachKennungAsync(string kennung, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(kennung);
        var name = kennung.Trim().ToLowerInvariant();
        return await StandAsync(await db.Q<Zugang>().SingleOrDefaultAsync(z => z.Kennung == name, abbruch), abbruch) is { } s ? Fach(s) : null;
    }

    /// <summary>Keine Zuordnung über die Mailadresse: in Familien teilen sich Personen oft eine Adresse.</summary>
    public Task<Fachkonto?> KontoNachMailAsync(string email, CancellationToken abbruch = default) => Task.FromResult<Fachkonto?>(null);

    public async Task<IReadOnlyList<Fachkonto>> KontenAsync(CancellationToken abbruch = default)
    {
        var liste = new List<Fachkonto>();
        foreach (var z in await db.Q<Zugang>().OrderBy(z => z.Kennung).ToListAsync(abbruch))
        {
            if (await StandAsync(z, abbruch) is { } s)
            {
                liste.Add(Fach(s));
            }
        }

        return liste;
    }

    public IEnumerable<Claim> Claims(Fachkonto konto)
    {
        ArgumentNullException.ThrowIfNull(konto);
        if (!stand.TryGetValue(konto.Id, out var s))
        {
            s = StandAsync(db.Q<Zugang>().Single(z => z.Id == konto.Id), CancellationToken.None).GetAwaiter().GetResult()!;
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.Name, s.Name),
            new(ClaimTypes.NameIdentifier, s.Zugang.Id.ToString()),
            new(Anspruch.PersonId, s.Zugang.PersonId.ToString()),
        };
        claims.AddRange(s.Funktionen.Select(f => new Claim(ClaimTypes.Role, f.ToString())));
        if (s.Mitglied)
        {
            claims.Add(new Claim(ClaimTypes.Role, "Mitglied"));
        }

        if (s.Sorgend)
        {
            claims.Add(new Claim(ClaimTypes.Role, "Elternteil"));
        }

        return claims;
    }

    public bool IstVerwaltung(ClaimsPrincipal benutzer)
    {
        ArgumentNullException.ThrowIfNull(benutzer);
        return benutzer.FindAll(ClaimTypes.Role).Any(r => Verwaltung.Contains(r.Value));
    }

    public async Task ProtokollierenAsync(string art, Guid? konto, string text, CancellationToken abbruch = default)
    {
        db.Add(new Sicherheitsereignis { Zeitpunkt = zeit.GetUtcNow(), Art = art, ZugangId = konto, Text = text });
        await db.SaveChangesAsync(abbruch);
    }
}
