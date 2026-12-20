using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Verbaende;

public sealed record Geburtstagswahl(Guid PersonId, string Name, bool Ich, bool Erteilt);

/// <param name="Alter">Wie alt die Person an diesem Tag wird.</param>
public sealed record Geburtstag(Guid PersonId, string Name, DateOnly Tag, int Alter, IReadOnlyList<string> Gruppen, bool Gegruesst);

/// <param name="Leitet">Ob es Gruppen gibt, deren Geburtstage die Person sehen darf.</param>
public sealed record Geburtstagsansicht(IReadOnlyList<Geburtstagswahl> Eigene, bool Leitet, IReadOnlyList<Geburtstag> Bald);

/// <summary>Geburtstage der eigenen Gruppe für die Leitung (UC-1704): nur mit Einwilligung, bei Kindern durch die Eltern. Das Geburtsjahr zeigt die Liste nicht, nur das Alter.</summary>
public sealed class GeburtstagsDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, Postausgang postausgang)
{
    public const int Vorschautage = 30;
    private const string Anlass = "Geburtstag";
    private static readonly Rolle[] Leitend = [Rolle.Uebungsleitung, Rolle.Jugendleitung, Rolle.Abteilungsleitung];

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    private Guid Ich => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    public async Task<Geburtstagsansicht> AnsichtAsync(CancellationToken abbruch = default)
    {
        var eigene = await EigeneAsync(abbruch);
        var erteilt = await ErteiltAsync(eigene, abbruch);
        var namen = await NamenAsync(eigene, abbruch);
        var gruppen = await GeleitetAsync(abbruch);
        return new(eigene.Where(namen.ContainsKey).Select(p => new Geburtstagswahl(p, namen[p].Anzeigename, p == Ich, erteilt.Contains(p))).OrderByDescending(w => w.Ich).ThenBy(w => w.Name, StringComparer.CurrentCulture).ToList(),
            gruppen.Count > 0, await BaldAsync(gruppen, abbruch));
    }

    private async Task<List<Geburtstag>> BaldAsync(Dictionary<Guid, string> gruppen, CancellationToken abbruch)
    {
        var ids = gruppen.Keys.ToList();
        var mitglied = (await db.Gueltig<Mitgliedschaft>(Heute).Where(m => ids.Contains(m.EinheitId) && m.PersonId != Ich).Select(m => new { m.PersonId, m.EinheitId }).ToListAsync(abbruch)).ToLookup(m => m.PersonId, m => gruppen[m.EinheitId]);
        var erteilt = await ErteiltAsync(mitglied.Select(m => m.Key).ToList(), abbruch);
        var kerne = await db.Gueltig<Personenkern>(Heute).AsNoTracking().Where(k => erteilt.Contains(k.PersonId)).ToListAsync(abbruch);
        // Gestern und vorgestern noch zeigen: Wer am Wochenende Geburtstag hatte, wird beim nächsten Training gegrüßt
        var bald = kerne.Select(k => (k.PersonId, k.Geburtsdatum, Tag: Naechster(k.Geburtsdatum, Heute.AddDays(-2)))).Where(k => k.Tag <= Heute.AddDays(Vorschautage)).ToList();
        var namen = await NamenAsync(bald.Select(b => b.PersonId).ToList(), abbruch);
        var gegruesst = await GegruesstAsync(abbruch);
        return bald.Select(b => new Geburtstag(b.PersonId, namen[b.PersonId].Anzeigename, b.Tag, b.Tag.Year - b.Geburtsdatum.Year, mitglied[b.PersonId].Order(StringComparer.CurrentCulture).ToList(), gegruesst.Contains(Betreff(namen[b.PersonId]))))
            .OrderBy(b => b.Tag).ThenBy(b => b.Name, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>Erster Geburtstag ab dem Tag; wer am 29. Februar geboren ist, feiert sonst am 28.</summary>
    internal static DateOnly Naechster(DateOnly geburt, DateOnly ab) => geburt.AddYears(ab.Year - geburt.Year) is var t && t >= ab ? t : geburt.AddYears(ab.Year - geburt.Year + 1);

    public async Task<NaechsteSchritte> SetzenAsync(Guid personId, bool erteilt, CancellationToken abbruch = default)
    {
        if (!(await EigeneAsync(abbruch)).Contains(personId))
        {
            throw new FachlicherFehler("KEINE_BEFUGNIS", "Das entscheiden die Person selbst oder ihre Eltern.");
        }

        if ((await ErteiltAsync([personId], abbruch)).Contains(personId) != erteilt)
        {
            var f = new Geburtstagsfreigabe { PersonId = personId, Erteilt = erteilt, Fassung = erteilt ? Ehrungsregeln.Geburtstagsfassung : null };
            f.Durch(db.NeuerVorgang(erteilt ? "Geburtstag freigegeben" : "Freigabe des Geburtstags widerrufen", ausfuehrung, zeit));
            db.Add(f);
            await db.SaveChangesAsync(abbruch);
        }

        return NaechsteSchritte.Mit(erteilt ? "Die Leitung sieht jetzt den Geburtstag." : "Die Leitung sieht den Geburtstag nicht mehr.");
    }

    /// <summary>Gruß per Mail und Mitteilung, bei Kindern an die Eltern; je Geburtstag einmal.</summary>
    public async Task<NaechsteSchritte> GruessenAsync(Guid personId, string? text, CancellationToken abbruch = default)
    {
        var g = (await BaldAsync(await GeleitetAsync(abbruch), abbruch)).FirstOrDefault(b => b.PersonId == personId) ?? throw new FachlicherFehler("KEIN_GEBURTSTAG", "Hier steht gerade kein Geburtstag an.");
        if (g.Tag > Heute)
        {
            throw new FachlicherFehler("ZU_FRUEH", $"Der Gruß geht am {g.Tag:dd.MM.}, nicht vorher.");
        }

        if (string.IsNullOrWhiteSpace(text) || text.Length > 1000)
        {
            throw new FachlicherFehler("TEXT_FEHLT", "Bitte einen kurzen Gruß schreiben.");
        }

        if (g.Gegruesst)
        {
            throw new FachlicherFehler("SCHON_GEGRUESST", $"{g.Name} hat schon einen Gruß bekommen.");
        }

        var vorgang = db.NeuerVorgang("Geburtstagsgruß geschickt", ausfuehrung, zeit);
        var namen = await NamenAsync([personId, Ich], abbruch);
        var erreicht = await Familienpost.AnAsync(db, postausgang, vorgang, Heute, [personId], "/", Betreff(namen[personId]), $"{text.Trim()}\n\n{namen[Ich].Anzeigename}", Anlass, abbruch);
        if (erreicht == 0)
        {
            db.NeuBeginnen();
            throw new FachlicherFehler("NICHT_ERREICHBAR", $"Für {g.Name} ist keine Mailadresse bekannt. Bitte persönlich gratulieren.");
        }

        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Der Gruß an {g.Name} ist unterwegs.");
    }

    private static string Betreff(Personenname n) => $"Alles Gute zum Geburtstag, {n.Vorname} {n.Nachname}!";

    private async Task<HashSet<string>> GegruesstAsync(CancellationToken abbruch)
    {
        var ab = zeit.GetUtcNow().AddDays(-60);
        return (await db.Q<Postausgangseintrag>().Where(e => e.Anlass == Anlass && e.Vorgang.Zeitpunkt > ab).Select(e => e.Betreff).ToListAsync(abbruch)).ToHashSet();
    }

    /// <summary>Über wen die angemeldete Person entscheidet: sich selbst ab 18 und Kinder mit der Befugnis „Einwilligung“.</summary>
    private async Task<List<Guid>> EigeneAsync(CancellationToken abbruch)
    {
        var ich = Ich;
        return (await Familienrechte.VolljaehrigeAsync(db, Heute, [ich], abbruch))
            .Concat((await Familienrechte.VertretungenAsync(db, Heute, s => s.PersonId == ich, abbruch)).Where(v => v.Befugnisse.Contains(Befugnis.Einwilligung)).Select(v => v.KindId)).Distinct().ToList();
    }

    private async Task<HashSet<Guid>> ErteiltAsync(List<Guid> personen, CancellationToken abbruch) =>
        (await db.Q<Geburtstagsfreigabe>().Where(f => personen.Contains(f.PersonId)).Select(f => new { f.PersonId, f.Erteilt, f.Vorgang.Zeitpunkt }).ToListAsync(abbruch))
        .GroupBy(f => f.PersonId).Where(g => g.MaxBy(f => f.Zeitpunkt)!.Erteilt).Select(g => g.Key).ToHashSet();

    private async Task<Dictionary<Guid, string>> GeleitetAsync(CancellationToken abbruch)
    {
        var ich = Ich;
        var ids = await db.Gueltig<Funktion>(Heute).Where(f => f.PersonId == ich && Leitend.Contains(f.Rolle)).Select(f => f.EinheitId).Distinct().ToListAsync(abbruch);
        return await db.Gueltig<Einheitsangaben>(Heute).Where(e => ids.Contains(e.EinheitId) && e.Art != Einheitsart.Verein).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);
    }

    private async Task<Dictionary<Guid, Personenname>> NamenAsync(List<Guid> personen, CancellationToken abbruch) =>
        await db.Gueltig<Personenname>(Heute).AsNoTracking().Where(n => personen.Contains(n.PersonId)).ToDictionaryAsync(n => n.PersonId, abbruch);
}
