using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Kommunikation;

/// <summary>Zeile der Nachrichtenliste; ungelesen heißt: bekommen und noch nicht bestätigt.</summary>
public sealed record NachrichtZeile(Guid Id, string Gruppe, string Betreff, string Von, DateTimeOffset Gesendet, bool VonMir, bool Ungelesen);

/// <summary>Eine empfangende Person. Ohne Benachrichtigung (keine Mailadresse, kein Gerät) sieht sie die Nachricht nur in der App.</summary>
public sealed record Leser(string Name, DateTimeOffset? GelesenAm, bool Benachrichtigt);

/// <summary>Lesestand für ein Gruppenmitglied; gelesen, sobald eine der Personen bestätigt hat. Ohne Leser darf niemand sie bekommen.</summary>
public sealed record LesestandZeile(string Mitglied, IReadOnlyList<Leser> Leser)
{
    public bool Gelesen => Leser.Any(l => l.GelesenAm is not null);
}

public sealed record NachrichtAnsicht(Guid Id, string Gruppe, Empfaengerkreis Kreis, string Betreff, string Text, string Von, DateTimeOffset Gesendet,
    bool DarfBestaetigen, DateTimeOffset? GelesenAm, IReadOnlyList<LesestandZeile>? Lesestand);

/// <summary>
/// Nachrichten der Leitung an ihre Gruppe samt Eltern mit Lesebestätigung (UC-403, FA-404). Es gibt keine Antwort und keinen Chat; Kinder
/// bekommen nie allein eine Nachricht (<see cref="Nachrichtenregeln"/>).
/// </summary>
public sealed class NachrichtenDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, TurnierDienst turniere, Postausgang postausgang)
{
    private static readonly Rolle[] Leitend = [Rolle.Abteilungsleitung, Rolle.Jugendleitung, Rolle.Uebungsleitung];

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    private Guid Angemeldet() => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    /// <summary>Gruppen, denen die angemeldete Person schreiben darf.</summary>
    public async Task<IReadOnlyList<Einheitsangaben>> GruppenAsync(CancellationToken abbruch = default) =>
        (await turniere.EinheitenZumLeitenAsync(abbruch)).Where(e => IstGruppe(e.Art)).ToList();

    private static bool IstGruppe(Einheitsart art) => art is Einheitsart.Gruppe or Einheitsart.Ensemble;

    /// <summary>Erhaltene, selbst geschriebene und an selbst geleitete Gruppen gerichtete Nachrichten, neueste zuerst.</summary>
    public async Task<IReadOnlyList<NachrichtZeile>> ListeAsync(CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var geleitet = db.Gueltig<Funktion>(Heute).Where(f => f.PersonId == ich && Leitend.Contains(f.Rolle)).Select(f => f.EinheitId);
        var nachrichten = await db.Q<Gruppennachricht>().AsNoTracking().Include(n => n.Vorgang)
            .Where(n => n.Vorgang.HandelndePersonId == ich || geleitet.Contains(n.EinheitId)
                        || db.Q<Nachrichtenempfaenger>().Any(e => e.GruppennachrichtId == n.Id && e.PersonId == ich))
            .OrderByDescending(n => n.Vorgang.Zeitpunkt).Take(100).ToListAsync(abbruch);
        var ungelesen = (await Ungelesen(db, ich).Select(n => n.Id).ToListAsync(abbruch)).ToHashSet();
        var namen = await NamenAsync(nachrichten.Select(n => n.Vorgang.HandelndePersonId).OfType<Guid>(), abbruch);
        var gruppen = await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);
        return nachrichten.Select(n => new NachrichtZeile(n.Id, gruppen.GetValueOrDefault(n.EinheitId, "?"), n.Betreff, Name(namen, n.Vorgang.HandelndePersonId),
            n.Vorgang.Zeitpunkt, n.Vorgang.HandelndePersonId == ich, ungelesen.Contains(n.Id))).ToList();
    }

    /// <summary>Nachrichten, die die Person bekommen, aber weder bestätigt noch selbst geschrieben hat.</summary>
    internal static IQueryable<Gruppennachricht> Ungelesen(Datenbank db, Guid person) =>
        db.Q<Gruppennachricht>().Where(n => n.Vorgang.HandelndePersonId != person
            && db.Q<Nachrichtenempfaenger>().Any(e => e.GruppennachrichtId == n.Id && e.PersonId == person)
            && !db.Q<Lesebestaetigung>().Any(l => l.GruppennachrichtId == n.Id && l.PersonId == person));

    /// <summary>Nachricht lesen; den Lesestand sieht nur die Leitung der Gruppe. Ansehen allein zählt nicht als gelesen.</summary>
    public async Task<NachrichtAnsicht> AnsichtAsync(Guid id, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var n = await db.Q<Gruppennachricht>().AsNoTracking().Include(x => x.Vorgang).FirstOrDefaultAsync(x => x.Id == id, abbruch) ?? throw NichtGefunden();
        var empfaenger = await db.Q<Nachrichtenempfaenger>().AsNoTracking().Where(e => e.GruppennachrichtId == id).ToListAsync(abbruch);
        var bekommen = empfaenger.Any(e => e.PersonId == ich);
        var leitung = (await turniere.DarfEinheitLeitenAsync(n.EinheitId, abbruch)).Erlaubt;
        var absender = n.Vorgang.HandelndePersonId;
        if (!bekommen && !leitung && absender != ich)
        {
            throw NichtGefunden();   // dieselbe Antwort wie oben: fremde Nachrichten lassen sich nicht erraten
        }

        var gelesen = await db.Q<Lesebestaetigung>().AsNoTracking().Where(l => l.GruppennachrichtId == id)
            .Select(l => new { l.PersonId, l.Vorgang.Zeitpunkt }).ToDictionaryAsync(l => l.PersonId, l => l.Zeitpunkt, abbruch);
        if (absender is { } a)
        {
            gelesen[a] = n.Vorgang.Zeitpunkt;
        }

        var gruppe = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.EinheitId == n.EinheitId).Select(e => e.Name).FirstOrDefaultAsync(abbruch);
        var von = Name(await NamenAsync(absender is { } p ? [p] : [], abbruch), absender);
        return new(n.Id, gruppe ?? "?", n.Kreis, n.Betreff, n.Text, von, n.Vorgang.Zeitpunkt, bekommen && !gelesen.ContainsKey(ich),
            bekommen && absender != ich && gelesen.TryGetValue(ich, out var am) ? am : null,
            leitung ? await LesestandAsync(n, empfaenger, gelesen, abbruch) : null);
    }

    private async Task<IReadOnlyList<LesestandZeile>> LesestandAsync(Gruppennachricht n, List<Nachrichtenempfaenger> empfaenger,
        Dictionary<Guid, DateTimeOffset> gelesen, CancellationToken abbruch)
    {
        // Wer benachrichtigt wurde, folgt aus dem Postausgang: seine Einträge hängen am selben Vorgang
        var post = await db.Q<Postausgangseintrag>().AsNoTracking().Where(e => e.VorgangId == n.VorgangId)
            .Select(e => new { e.EmpfaengerPersonId, e.PushaboId }).ToListAsync(abbruch);
        var geraete = post.Select(e => e.PushaboId).OfType<Guid>().ToList();
        var benachrichtigt = post.Select(e => e.EmpfaengerPersonId).OfType<Guid>()
            .Concat(await db.Q<Pushabo>().Where(g => geraete.Contains(g.Id)).Select(g => g.PersonId).ToListAsync(abbruch)).ToHashSet();

        // Wer damals zur Gruppe gehörte, für wen es aber niemanden gab: aus der Historie, nicht gespeichert
        var tag = DateOnly.FromDateTime(Vereinszeit.Lokal(n.Vorgang.Zeitpunkt));
        var mitglieder = n.Kreis == Empfaengerkreis.Leitung ? [] : await db.AlsStichtag<Mitgliedschaft>(tag, n.Vorgang.Zeitpunkt)
            .Where(m => m.EinheitId == n.EinheitId && m.Status == Mitgliedsstatus.Aktiv).Select(m => m.PersonId).ToListAsync(abbruch);
        var erwachsene = await Familienrechte.VolljaehrigeAsync(db, tag, mitglieder, abbruch);
        var je = empfaenger.ToLookup(e => e.FuerPersonId, e => e.PersonId);
        var fuer = je.Select(g => g.Key).Union(mitglieder.Where(m => !erwachsene.Contains(m))).ToList();
        var namen = await NamenAsync(fuer.Concat(empfaenger.Select(e => e.PersonId)), abbruch);
        return fuer.Select(f => new LesestandZeile(Name(namen, f), je[f]
                .Select(p => new Leser(Name(namen, p), gelesen.TryGetValue(p, out var am) ? am : null, p == n.Vorgang.HandelndePersonId || benachrichtigt.Contains(p)))
                .OrderBy(l => l.Name, StringComparer.CurrentCulture).ToList()))
            .OrderBy(z => z.Gelesen).ThenBy(z => z.Mitglied, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>Nachricht an die Gruppe schicken: in der App, per Mail und als Mitteilung aufs Handy (dort ohne Betreff und Namen).</summary>
    public async Task<Guid> SendenAsync(Guid einheitId, Empfaengerkreis kreis, string? betreff, string? text, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var gruppe = await db.Gueltig<Einheitsangaben>(Heute).FirstOrDefaultAsync(e => e.EinheitId == einheitId, abbruch);
        if (gruppe is null || !IstGruppe(gruppe.Art) || !(await turniere.DarfEinheitLeitenAsync(einheitId, abbruch)).Erlaubt)
        {
            throw new FachlicherFehler("KEINE_GRUPPENLEITUNG", "An eine Gruppe schreibt ihre Übungs-, Jugend- oder Abteilungsleitung, der Vorstand oder die Geschäftsführung.");
        }

        (betreff, text) = (betreff?.Trim() ?? "", text?.ReplaceLineEndings("\n").Trim() ?? "");
        if (betreff.Length is 0 or > Nachrichtenregeln.HoechstlaengeBetreff || text.Length is 0 or > Nachrichtenregeln.HoechstlaengeText
            || betreff.Any(char.IsControl) || !Enum.IsDefined(kreis))
        {
            throw new FachlicherFehler("NACHRICHT_UNVOLLSTAENDIG",
                $"Bitte Betreff (höchstens {Nachrichtenregeln.HoechstlaengeBetreff} Zeichen) und Text (höchstens {Nachrichtenregeln.HoechstlaengeText} Zeichen) angeben.");
        }

        var empfaenger = await EmpfaengerAsync(einheitId, kreis, abbruch);
        var personen = empfaenger.Select(e => e.Person).Where(p => p != ich).ToHashSet();
        if (personen.Count == 0)
        {
            throw new FachlicherFehler("NIEMAND_ERREICHBAR", "In diesem Empfängerkreis gibt es außer Ihnen niemanden, der die Nachricht bekommen darf.");
        }

        var vorgang = db.NeuerVorgang("Nachricht an Gruppe", ausfuehrung, zeit);
        var n = new Gruppennachricht { EinheitId = einheitId, Kreis = kreis, Betreff = betreff, Text = text };
        n.Durch(vorgang);
        db.Add(n);
        db.AddRange(empfaenger.Select(e => new Nachrichtenempfaenger { GruppennachrichtId = n.Id, PersonId = e.Person, FuerPersonId = e.Fuer }));

        var namen = await NamenAsync(personen.Append(ich), abbruch);
        foreach (var (person, mail) in await postausgang.MailadressenAsync(personen, abbruch))
        {
            postausgang.Einstellen(vorgang, person, Zustellweg.Mail, mail, $"{gruppe.Name}: {betreff}",
                $"Hallo {Name(namen, person)},\n\n{Name(namen, ich)} schreibt an {gruppe.Name}:\n\n{text}\n\nBitte in VereinPerfekt als gelesen bestätigen (nachrichten/{n.Id}).",
                "Gruppennachricht");
        }

        await postausgang.PushEinstellenAsync(vorgang, personen, "Neue Nachricht", $"{gruppe.Name}: bitte lesen und bestätigen.", $"nachrichten/{n.Id}",
            "Gruppennachricht", abbruch);
        await db.SaveChangesAsync(abbruch);
        return n.Id;
    }

    private async Task<IReadOnlySet<(Guid Person, Guid Fuer)>> EmpfaengerAsync(Guid einheitId, Empfaengerkreis kreis, CancellationToken abbruch)
    {
        var mitglieder = await db.Gueltig<Mitgliedschaft>(Heute).Where(m => m.EinheitId == einheitId && m.Status == Mitgliedsstatus.Aktiv)
            .Select(m => m.PersonId).Distinct().ToListAsync(abbruch);
        var leitung = await db.Gueltig<Funktion>(Heute).Where(f => f.EinheitId == einheitId && Leitend.Contains(f.Rolle)).Select(f => f.PersonId).ToListAsync(abbruch);
        var volljaehrige = await Familienrechte.VolljaehrigeAsync(db, Heute, mitglieder, abbruch);
        var vertretende = await Familienrechte.ZustellberechtigteAsync(db, Heute, mitglieder, abbruch);
        var gesperrt = db.Gueltig<Zugangssperre>(Heute).Select(s => s.ZugangId);
        var zugaenge = (await db.Q<Zugang>().Where(z => mitglieder.Contains(z.PersonId) && !gesperrt.Contains(z.Id)).Select(z => z.PersonId).ToListAsync(abbruch)).ToHashSet();
        return Nachrichtenregeln.Empfaenger(kreis,
            mitglieder.Select(m => new Gruppenmitglied(m, volljaehrige.Contains(m), zugaenge.Contains(m), vertretende[m].ToList())), leitung);
    }

    /// <summary>Als gelesen bestätigen; ein zweites Mal ändert nichts.</summary>
    public async Task BestaetigenAsync(Guid id, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        if (!await db.Q<Nachrichtenempfaenger>().AnyAsync(e => e.GruppennachrichtId == id && e.PersonId == ich, abbruch))
        {
            throw NichtGefunden();
        }

        if (!await Ungelesen(db, ich).AnyAsync(n => n.Id == id, abbruch))
        {
            return;
        }

        var l = new Lesebestaetigung { GruppennachrichtId = id, PersonId = ich };
        l.Durch(db.NeuerVorgang("Nachricht gelesen", ausfuehrung, zeit));
        db.Add(l);
        await db.SaveChangesAsync(abbruch);
    }

    /// <summary>
    /// Löscht Gruppennachrichten nach der Frist im Vereinsprofil (FA-404): samt Empfängern, Lesebestätigungen und den verschickten Kopien im
    /// Postausgang, sonst bliebe der Text dort stehen. Vom Versand bleibt der Vorgang (wer, wann, ohne Inhalt); der Vorgang einer
    /// Lesebestätigung sagt nur, wer wann gelesen hat, und geht mit. Liefert die Zahl der gelöschten Nachrichten.
    /// </summary>
    public async Task<int> AbgelaufeneLoeschenAsync(CancellationToken abbruch = default)
    {
        var frist = (await Verein.VereinsprofilDienst.ProfilAsync(db, Heute, abbruch)).Fristen.Nachrichten;
        var grenze = zeit.GetUtcNow().AddDays(-frist);
        var nachrichten = await db.Q<Gruppennachricht>().Where(n => n.Vorgang.Zeitpunkt < grenze).ToListAsync(abbruch);
        if (nachrichten.Count == 0)
        {
            return 0;
        }

        var ids = nachrichten.Select(n => n.Id).ToList();
        var vorgaenge = nachrichten.Select(n => n.VorgangId).ToList();
        var post = await db.Q<Postausgangseintrag>().Where(e => vorgaenge.Contains(e.VorgangId)).ToListAsync(abbruch);
        var postIds = post.Select(e => e.Id).ToList();
        var gelesen = await db.Q<Lesebestaetigung>().Include(l => l.Vorgang).Where(l => ids.Contains(l.GruppennachrichtId)).ToListAsync(abbruch);
        db.RemoveRange(await db.Q<Zustellversuch>().Where(v => postIds.Contains(v.PostausgangseintragId)).ToListAsync(abbruch));
        db.RemoveRange(post);
        db.RemoveRange(gelesen);
        db.RemoveRange(gelesen.Select(l => l.Vorgang));
        db.RemoveRange(await db.Q<Nachrichtenempfaenger>().Where(e => ids.Contains(e.GruppennachrichtId)).ToListAsync(abbruch));
        db.RemoveRange(nachrichten);
        db.Add(Vorgang.Neu("Nachrichten gelöscht", zeit.GetUtcNow(), Kanal.Automatik, regel: $"Löschfrist {frist} Tage nach dem Versand",
            grund: $"{nachrichten.Count} Nachrichten, {gelesen.Count} Lesebestätigungen"));
        await db.SaveChangesAsync(abbruch);
        return nachrichten.Count;
    }

    private static FachlicherFehler NichtGefunden() => new("NACHRICHT_UNBEKANNT", "Diese Nachricht gibt es nicht, oder sie ging nicht an Sie.");

    private static string Name(Dictionary<Guid, string> namen, Guid? person) => person is { } p ? namen.GetValueOrDefault(p, "?") : "?";

    private async Task<Dictionary<Guid, string>> NamenAsync(IEnumerable<Guid> personen, CancellationToken abbruch)
    {
        var ids = personen.Distinct().ToList();
        return (await db.Gueltig<Personenname>(Heute).Where(n => ids.Contains(n.PersonId)).ToListAsync(abbruch)).ToDictionary(n => n.PersonId, n => n.Anzeigename);
    }
}
