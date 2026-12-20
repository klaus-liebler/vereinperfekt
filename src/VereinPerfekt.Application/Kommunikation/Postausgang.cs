using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Antraege;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Kommunikation;

/// <summary>Port zur Zustellung (Mail, Push). Echte Adapter erst nach Prüfung; in Entwicklung und Demo der Mock (Demo-Schutz, Q-13).</summary>
public interface IZustellung
{
    string Name { get; }

    Task<(bool Erfolgreich, string? Bemerkung)> ZustellenAsync(Postausgangseintrag eintrag, CancellationToken abbruch = default);
}

/// <summary>Zeile der Postausgangsübersicht.</summary>
public sealed record PostausgangZeile(Guid Id, DateTimeOffset Eingestellt, string Empfaenger, string Adresse, string Betreff, string Anlass,
    Zustellstand Stand, int Versuche, string? Bemerkung);

/// <summary>
/// Postausgang (Q-13): Fachdienste stellen Nachrichten in derselben Transaktion ein wie ihre Änderung; der Versand läuft getrennt und
/// wiederholt Fehlschläge bis <see cref="Zustellregel.HoechstVersuche"/>.
/// </summary>
public sealed class Postausgang(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit)
{
    /// <summary>Nachricht einstellen (ohne zu speichern – das macht der aufrufende Dienst mit seiner Änderung).</summary>
    public Postausgangseintrag Einstellen(Vorgang vorgang, Guid empfaenger, Zustellweg weg, string adresse, string betreff, string text, string anlass)
    {
        ArgumentNullException.ThrowIfNull(vorgang);
        return Einstellen(new Postausgangseintrag
        {
            VorgangId = vorgang.Id, EmpfaengerPersonId = empfaenger, Weg = weg, Adresse = adresse, Betreff = betreff, Text = text, Anlass = anlass,
        });
    }

    /// <summary>Mail zu einem Mitgliedsantrag (UC-201) an die antragstellende oder erziehungsberechtigte Person, die es als Person noch nicht gibt.</summary>
    /// <remarks>Mit <paramref name="unterdrueckt"/> wird sie nur dokumentiert, nicht verschickt.</remarks>
    public Postausgangseintrag Einstellen(Vorgang vorgang, Mitgliedsantrag antrag, string adresse, string betreff, string text, string anlass,
        Unterdrueckungsgrund? unterdrueckt = null)
    {
        ArgumentNullException.ThrowIfNull(vorgang);
        ArgumentNullException.ThrowIfNull(antrag);
        return Einstellen(new Postausgangseintrag
        {
            VorgangId = vorgang.Id, MitgliedsantragId = antrag.Id, Weg = Zustellweg.Mail, Adresse = adresse, Betreff = betreff, Text = text, Anlass = anlass,
            Unterdrueckt = unterdrueckt,
        });
    }

    private Postausgangseintrag Einstellen(Postausgangseintrag e)
    {
        db.Add(e);
        return e;
    }

    /// <summary>Ein Versanddurchlauf: alle wartenden Nachrichten über den Adapter; liefert die Zahl der Versuche.</summary>
    public async Task<int> VersendenAsync(IZustellung zustellung, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(zustellung);
        var wartend = await db.Q<Postausgangseintrag>()
            .Where(e => e.Unterdrueckt == null && !db.Q<Zustellversuch>().Any(v => v.PostausgangseintragId == e.Id && v.Erfolgreich)
                        && db.Q<Zustellversuch>().Count(v => v.PostausgangseintragId == e.Id) < Zustellregel.HoechstVersuche)
            .OrderBy(e => e.Id).Take(100).ToListAsync(abbruch);
        foreach (var e in wartend)
        {
            bool ok;
            string? bemerkung;
            try
            {
                (ok, bemerkung) = await zustellung.ZustellenAsync(e, abbruch);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                (ok, bemerkung) = (false, ex.GetType().Name);
            }

            db.Add(new Zustellversuch { PostausgangseintragId = e.Id, Zeitpunkt = zeit.GetUtcNow(), Erfolgreich = ok, Kanal = zustellung.Name, Bemerkung = bemerkung });
        }

        await db.SaveChangesAsync(abbruch);
        return wartend.Count;
    }

    public async Task<Freigabe> DarfEinsehenAsync(CancellationToken abbruch = default)
    {
        if (ausfuehrung.PersonId is not { } person)
        {
            return Freigabe.Nein("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
        }

        var heute = Vereinszeit.Heute(zeit);
        return await db.Gueltig<Funktion>(heute).AnyAsync(f => f.PersonId == person
                   && (f.Rolle == Rolle.Vorstand || f.Rolle == Rolle.Geschaeftsfuehrung || f.Rolle == Rolle.Systemverwaltung), abbruch)
            ? Freigabe.Ja
            : Freigabe.Nein("NICHT_VERWALTEND", "Den Postausgang sehen Vorstand, Geschäftsführung und Systemverwaltung.", "Vorstand, Geschäftsführung");
    }

    public async Task<IReadOnlyList<PostausgangZeile>> UebersichtAsync(CancellationToken abbruch = default)
    {
        (await DarfEinsehenAsync(abbruch)).Sicherstellen();
        var heute = Vereinszeit.Heute(zeit);
        var eintraege = await db.Q<Postausgangseintrag>()
            .Join(db.Q<Vorgang>(), e => e.VorgangId, v => v.Id, (e, v) => new { e, v.Zeitpunkt })
            .OrderByDescending(x => x.Zeitpunkt).Take(200).ToListAsync(abbruch);
        var ids = eintraege.Select(x => x.e.Id).ToList();
        var versuche = (await db.Q<Zustellversuch>().Where(v => ids.Contains(v.PostausgangseintragId)).ToListAsync(abbruch))
            .ToLookup(v => v.PostausgangseintragId);
        var personen = eintraege.Select(x => x.e.EmpfaengerPersonId).OfType<Guid>().Distinct().ToList();
        var namen = await db.Gueltig<Personenname>(heute).Where(n => personen.Contains(n.PersonId)).ToDictionaryAsync(n => n.PersonId, abbruch);
        var antragIds = eintraege.Select(x => x.e.MitgliedsantragId).OfType<Guid>().Distinct().ToList();
        var antraege = await db.Q<Mitgliedsantrag>().AsNoTracking().Where(a => antragIds.Contains(a.Id))
            .Select(a => new { a.Id, Name = a.Vorname + " " + a.Nachname, a.Mail, a.ErziehungsberechtigtName }).ToDictionaryAsync(a => a.Id, abbruch);
        return eintraege.Select(x =>
        {
            var v = versuche[x.e.Id].OrderBy(y => y.Zeitpunkt).ToList();
            var empfaenger = x.e.EmpfaengerPersonId is { } p ? namen.GetValueOrDefault(p)?.Anzeigename
                : x.e.MitgliedsantragId is { } id && antraege.TryGetValue(id, out var a)
                    ? a.Mail == x.e.Adresse ? $"{a.Name} (Antrag)" : $"{a.ErziehungsberechtigtName} (Antrag {a.Name})"
                    : null;
            return new PostausgangZeile(x.e.Id, x.Zeitpunkt, empfaenger ?? "?", x.e.Adresse,
                x.e.Betreff, x.e.Anlass, x.e.Unterdrueckt is null ? Zustellregel.Stand(v) : Zustellstand.Unterdrueckt, v.Count,
                x.e.Unterdrueckt is { } grund ? $"{grund}: nicht verschickt, wird nicht nachgeholt" : v.LastOrDefault()?.Bemerkung);
        }).ToList();
    }
}
