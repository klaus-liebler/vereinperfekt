using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Domain.Auswaerts;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;

namespace VereinPerfekt.Application.Auswaerts;

/// <param name="Seit">Seit wann die Eltern in Mitfahrten im Privat-Pkw eingewilligt haben.</param>
public sealed record Mitfahrterlaubnis(Guid KindId, string Name, DateOnly? Seit);

/// <summary>Stand der Einwilligungen eines Kindes zu einem Auswärtsturnier.</summary>
/// <param name="MitfahrtNoetig">Für das Kind ist eine Mitfahrgelegenheit gesucht.</param>
/// <param name="DarfIch">Ich darf für das Kind einwilligen und widerrufen.</param>
public sealed record Fahrterlaubnis(Guid KindId, string Name, bool Mitfahrt, bool MitfahrtNoetig, bool Uebernachtung, bool UebernachtungNoetig, bool DarfIch)
{
    public bool Fehlt => (MitfahrtNoetig && !Mitfahrt) || (UebernachtungNoetig && !Uebernachtung);
}

/// <summary>Die eine Stelle, die weiß, wessen Einwilligung fehlt (UC-1004). Ohne Rechteprüfung.</summary>
internal static class Fahrteinwilligungen
{
    /// <summary>Minderjährige ohne laufende Einwilligung; <paramref name="veranstaltung"/> leer = Mitfahrt im Privat-Pkw, sonst Übernachtung dort.</summary>
    public static async Task<HashSet<Guid>> FehlendAsync(Datenbank db, DateOnly heute, Guid? veranstaltung, IReadOnlyCollection<Guid> personen, CancellationToken abbruch)
    {
        var minderjaehrig = personen.Except(await Familienrechte.VolljaehrigeAsync(db, heute, personen, abbruch)).ToHashSet();
        minderjaehrig.ExceptWith(await db.Q<Fahrteinwilligung>().Where(e => minderjaehrig.Contains(e.KindId) && e.VeranstaltungId == veranstaltung && e.BeendetDurchId == null).Select(e => e.KindId).ToListAsync(abbruch));
        return minderjaehrig;
    }

    /// <param name="alle">Alle Sorgeberechtigten, sonst nur, wer einwilligen darf.</param>
    public static async Task<HashSet<Guid>> ElternAsync(Datenbank db, DateOnly heute, Guid kind, CancellationToken abbruch, bool alle = false) =>
        (await Familienrechte.VertretungenAsync(db, heute, s => s.KindId == kind, abbruch)).Where(v => v.Befugnisse.Contains(alle ? Befugnis.Abmeldung : Befugnis.Einwilligung)).Select(v => v.PersonId).ToHashSet();
}

/// <summary>
/// Einwilligungen der Eltern zu Mitfahrten im Privat-Pkw und zu Übernachtungen (UC-1004). Ein Elternteil genügt (⚑ prüfen); wer widerruft, löst bestätigte Mitfahrten bei anderen.
/// </summary>
public sealed class FahrteinwilligungsDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, AuswaertsDienst auswaerts, MitgliederDienst mitglieder, Postausgang post)
{
    private const string Anlass = "Einwilligung zur Fahrt";

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    private Guid Ich => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    /// <summary>Meine minderjährigen Kinder, für die ich einwilligen darf.</summary>
    public async Task<IReadOnlyList<Mitfahrterlaubnis>> MeineKinderAsync(CancellationToken abbruch = default)
    {
        var ich = Ich;
        var kinder = (await Familienrechte.VertretungenAsync(db, Heute, s => s.PersonId == ich, abbruch)).Where(v => v.Befugnisse.Contains(Befugnis.Einwilligung)).Select(v => v.KindId).Distinct().ToList();
        var seit = await db.Q<Fahrteinwilligung>().Where(e => kinder.Contains(e.KindId) && e.VeranstaltungId == null && e.BeendetDurchId == null).Select(e => new { e.KindId, e.AngelegtDurch.Zeitpunkt }).ToDictionaryAsync(e => e.KindId, e => e.Zeitpunkt, abbruch);
        var namen = await Personenverbleib.NamenAsync(db, Heute, kinder, abbruch);
        return kinder.Select(k => new Mitfahrterlaubnis(k, namen.GetValueOrDefault(k, "?"), seit.TryGetValue(k, out var s) ? DateOnly.FromDateTime(Vereinszeit.Lokal(s)) : null)).OrderBy(k => k.Name, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>Für die Leitung alle Kinder, die mitkommen; für Eltern nur die eigenen.</summary>
    public async Task<IReadOnlyList<Fahrterlaubnis>> StandAsync(AuswaertsAnsicht ansicht, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(ansicht);
        var ich = Ich;
        var gesucht = ansicht.Gesuche.Select(g => g.PersonId).ToHashSet();
        var dabei = ansicht.Teilnehmer.Where(t => t.ImKader || t.Antwort == Antwort.Zusage || gesucht.Contains(t.PersonId)).Select(t => t.PersonId).ToList();
        var volljaehrig = await Familienrechte.VolljaehrigeAsync(db, Heute, dabei, abbruch);
        var kinder = ansicht.Teilnehmer.Where(t => dabei.Contains(t.PersonId) && !volljaehrig.Contains(t.PersonId)).ToList();
        var ids = kinder.Select(k => k.PersonId).ToList();
        var (ohneFahrt, ohneNacht) = (await Fahrteinwilligungen.FehlendAsync(db, Heute, null, ids, abbruch), await Fahrteinwilligungen.FehlendAsync(db, Heute, ansicht.VeranstaltungId, ids, abbruch));
        var meine = (await Familienrechte.VertretungenAsync(db, Heute, s => s.PersonId == ich, abbruch)).Where(v => v.Befugnisse.Contains(Befugnis.Einwilligung)).Select(v => v.KindId).ToHashSet();
        return kinder.Select(k => new Fahrterlaubnis(k.PersonId, k.Name, !ohneFahrt.Contains(k.PersonId), gesucht.Contains(k.PersonId), !ohneNacht.Contains(k.PersonId), ansicht.Uebernachtung, meine.Contains(k.PersonId))).ToList();
    }

    /// <summary>Einwilligen oder widerrufen; die Mitgliederverwaltung trägt ein, was ihr schriftlich vorliegt.</summary>
    /// <param name="auswaertsId">Leer = Mitfahrten im Privat-Pkw, sonst die Übernachtung bei diesem Turnier.</param>
    public async Task<NaechsteSchritte> SetzenAsync(Guid kindId, Guid? auswaertsId, bool erlaubt, CancellationToken abbruch = default)
    {
        var ich = Ich;
        if (!(await Fahrteinwilligungen.ElternAsync(db, Heute, kindId, abbruch)).Contains(ich) && !(await mitglieder.DarfVerwaltenAsync(abbruch)).Erlaubt)
        {
            throw new FachlicherFehler("KEINE_BEFUGNIS", "Einwilligen können nur Eltern, die für das Kind einwilligen dürfen. Was schriftlich vorliegt, trägt die Mitgliederverwaltung ein.");
        }

        db.NeuBeginnen();
        var turnier = auswaertsId is { } a ? await auswaerts.LadenAsync(a, abbruch) : null;
        if (turnier is { Teilnahme.Uebernachtung: false })
        {
            throw new FachlicherFehler("KEINE_UEBERNACHTUNG", "Bei diesem Turnier wird nicht übernachtet.");
        }

        var veranstaltung = turnier?.Veranstaltung.Id;
        var da = await db.Q<Fahrteinwilligung>().FirstOrDefaultAsync(e => e.KindId == kindId && e.VeranstaltungId == veranstaltung && e.BeendetDurchId == null, abbruch);
        if (erlaubt == da is not null)
        {
            return NaechsteSchritte.Mit("Das ist schon so eingestellt.");
        }

        if (erlaubt && (await Familienrechte.VolljaehrigeAsync(db, Heute, [kindId], abbruch)).Count > 0)
        {
            throw new FachlicherFehler("VOLLJAEHRIG", "Volljährige brauchen keine Einwilligung.");
        }

        var wozu = veranstaltung is null ? "Mitfahrten im Privat-Pkw" : "Übernachtung";
        var vorgang = db.NeuerVorgang($"Einwilligung in {wozu} {(erlaubt ? "erteilt" : "widerrufen")}", ausfuehrung, zeit);
        if (erlaubt)
        {
            var e = new Fahrteinwilligung { KindId = kindId, VeranstaltungId = veranstaltung };
            e.AngelegtVon(vorgang);
            db.Add(e);
            await db.SaveChangesAsync(abbruch);
            return NaechsteSchritte.Mit(veranstaltung is null ? "Danke! Die Einwilligung gilt für alle Fahrten, bis Sie sie zurücknehmen." : "Danke! Die Einwilligung in die Übernachtung ist eingetragen.");
        }

        da!.BeendetVon(vorgang);
        var geloest = veranstaltung is null ? await MitfahrtenLoesenAsync(kindId, vorgang, abbruch) : 0;
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Die Einwilligung ist zurückgenommen." + (geloest == 0 ? "" : geloest == 1 ? " Eine bestätigte Mitfahrt ist gelöst; die Fahrerin oder der Fahrer weiß Bescheid." : $" {geloest} bestätigte Mitfahrten sind gelöst; die Fahrenden wissen Bescheid."));
    }

    private async Task<int> MitfahrtenLoesenAsync(Guid kindId, Vorgang vorgang, CancellationToken abbruch)
    {
        var eltern = await Fahrteinwilligungen.ElternAsync(db, Heute, kindId, abbruch, alle: true);
        var fahrten = await (from m in db.Q<Mitfahrt>()
                             join g in db.Q<Mitfahrgesuch>() on m.MitfahrgesuchId equals g.Id
                             join a in db.Q<Fahrangebot>() on m.FahrangebotId equals a.Id
                             join v in db.Q<Veranstaltung>() on g.VeranstaltungId equals v.Id
                             where g.MitfahrendePersonId == kindId && m.BeendetDurchId == null && v.LetzterTag >= Heute && !eltern.Contains(a.FahrendePersonId)
                             select new { Mitfahrt = m, a.FahrendePersonId, v.Name, v.ErsterTag }).ToListAsync(abbruch);
        foreach (var f in fahrten)
        {
            f.Mitfahrt.BeendetVon(vorgang);
            await Familienpost.AnAsync(db, post, vorgang, Heute, [f.FahrendePersonId], "auswaerts", "Mitfahrt gelöst", $"zu „{f.Name}“ am {f.ErsterTag:dd.MM.yyyy} fährt ein Kind nicht mehr bei Ihnen mit. Wer noch mitfährt, steht in VereinPerfekt unter „Auswärts“.", "Mitfahrt", abbruch);
        }

        return fahrten.Count;
    }

    /// <summary>Fragt die Eltern aller Kinder, deren Einwilligung fehlt; höchstens einmal am Tag.</summary>
    public async Task<NaechsteSchritte> AnfragenAsync(Guid auswaertsId, CancellationToken abbruch = default)
    {
        (await auswaerts.DarfLeitenAsync(auswaertsId, abbruch)).Sicherstellen();
        var ansicht = await auswaerts.AnsichtAsync(auswaertsId, abbruch);
        var fehlend = (await StandAsync(ansicht, abbruch)).Where(f => f.Fehlt).ToList();
        if (fehlend.Count == 0)
        {
            return NaechsteSchritte.Mit("Alle nötigen Einwilligungen liegen vor.");
        }

        var (link, seit) = ($"auswaerts/{auswaertsId}#einwilligungen", zeit.GetUtcNow().AddHours(-20));
        if (await db.Q<Postausgangseintrag>().AnyAsync(p => p.Anlass == Anlass && p.Betreff.EndsWith(ansicht.Name) && p.Vorgang.Zeitpunkt > seit, abbruch))
        {
            throw new FachlicherFehler("SCHON_GEFRAGT", "Heute sind die Eltern schon gefragt. Bitte bis morgen warten.");
        }

        var vorgang = db.NeuerVorgang("Eltern um Einwilligung gebeten", ausfuehrung, zeit);
        var (erreicht, ohne) = (0, new List<string>());
        foreach (var f in fehlend)
        {
            var was = string.Join(" und ", new[] { f.MitfahrtNoetig && !f.Mitfahrt ? "die Mitfahrt im Privat-Pkw anderer" : null, f.UebernachtungNoetig && !f.Uebernachtung ? "die Übernachtung" : null }.OfType<string>());
            var n = await Familienpost.AnAsync(db, post, vorgang, Heute, [f.KindId], link, $"Einwilligung für {ansicht.Name}",
                $"für „{ansicht.Name}“ am {ansicht.Datum:dd.MM.yyyy} fehlt noch Ihre Einwilligung in {was} ({f.Name}). Bitte in VereinPerfekt beim Turnier unter „Einwilligungen“ entscheiden. Sie ist freiwillig und lässt sich jederzeit zurücknehmen.", Anlass, abbruch);
            erreicht += n > 0 ? 1 : 0;
            if (n == 0)
            {
                ohne.Add(f.Name);
            }
        }

        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Gefragt sind die Eltern von {(erreicht == 1 ? "einem Kind" : $"{erreicht} Kindern")}." + (ohne.Count == 0 ? "" : $" Nicht erreichbar: {string.Join(", ", ohne)}; bitte persönlich ansprechen."));
    }
}
