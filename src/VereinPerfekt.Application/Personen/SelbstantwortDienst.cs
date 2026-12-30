using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Termine;

namespace VereinPerfekt.Application.Personen;

/// <summary>„Antwortet selbst“ für ein minderjähriges Kind.</summary>
/// <param name="Aktiv">Die Eltern haben es eingeschaltet, und das Kind ist alt genug.</param>
/// <param name="Seit">Seit wann, solange eingeschaltet.</param>
/// <param name="Einschalten">Ob es sich einschalten lässt, sonst warum nicht.</param>
/// <param name="Erreichbar">Das Kind hat eine eigene Mailadresse; sonst bekommen nur die Eltern die Einladung, außer das Kind hat die App.</param>
public sealed record Selbstantwortstand(Guid KindId, string Name, int Alter, bool Aktiv, DateOnly? Seit, Freigabe Einschalten, bool Erreichbar);

/// <summary>Die eine Stelle, die weiß, welche Kinder selbst zu- und absagen (FA-506). Ohne Rechteprüfung.</summary>
internal static class Selbstantworten
{
    /// <summary>Wer von diesen Personen selbst antwortet: eingeschaltet und alt genug. Volljährige antworten ohnehin selbst.</summary>
    public static async Task<HashSet<Guid>> VonAsync(Datenbank db, DateOnly tag, IReadOnlyCollection<Guid> personen, CancellationToken abbruch)
    {
        var eingeschaltet = await db.Gueltig<Selbstantwort>(tag).Where(s => personen.Contains(s.KindId)).Select(s => s.KindId).ToListAsync(abbruch);
        if (eingeschaltet.Count == 0)
        {
            return [];
        }

        var ab = (await VereinsprofilDienst.ProfilAsync(db, tag, abbruch)).SelbstantwortAb;
        return (await db.Gueltig<Personenkern>(tag).Where(k => eingeschaltet.Contains(k.PersonId)).ToListAsync(abbruch)).Where(k => Lebensalter.Alter(k.Geburtsdatum, tag) >= ab).Select(k => k.PersonId).ToHashSet();
    }

    /// <summary>Stand je minderjähriger Person; Volljährige und Personen ohne Geburtsdatum fehlen.</summary>
    public static async Task<IReadOnlyList<Selbstantwortstand>> StaendeAsync(Datenbank db, DateOnly tag, IReadOnlyCollection<Guid> personen, CancellationToken abbruch)
    {
        var kerne = (await db.Gueltig<Personenkern>(tag).AsNoTracking().Where(k => personen.Contains(k.PersonId)).ToListAsync(abbruch)).Where(k => !Lebensalter.Volljaehrig(k.Geburtsdatum, tag)).ToList();
        if (kerne.Count == 0)
        {
            return [];
        }

        var ids = kerne.Select(k => k.PersonId).ToList();
        var ab = (await VereinsprofilDienst.ProfilAsync(db, tag, abbruch)).SelbstantwortAb;
        var seit = await db.Gueltig<Selbstantwort>(tag).Where(s => ids.Contains(s.KindId)).ToDictionaryAsync(s => s.KindId, s => s.GueltigVon, abbruch);
        var mail = await db.Gueltig<Kontaktweg>(tag).Where(k => ids.Contains(k.PersonId) && k.Art == Kontaktart.Mail).Select(k => k.PersonId).ToListAsync(abbruch);
        var namen = await db.Gueltig<Personenname>(tag).AsNoTracking().Where(n => ids.Contains(n.PersonId)).ToDictionaryAsync(n => n.PersonId, n => n.Rufname ?? n.Vorname, abbruch);
        return kerne.Select(k =>
        {
            var alter = Lebensalter.Alter(k.Geburtsdatum, tag);
            DateOnly? an = seit.TryGetValue(k.PersonId, out var s) ? s : null;
            return new Selbstantwortstand(k.PersonId, namen.GetValueOrDefault(k.PersonId, "?"), alter, an is not null && alter >= ab, an,
                alter >= ab ? Freigabe.Ja : Freigabe.Nein("ZU_JUNG", $"Das geht in diesem Verein ab {ab} Jahren."), mail.Contains(k.PersonId));
        }).OrderBy(s => s.Name, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>
    /// Kind oder Eltern ändern die Antwort des jeweils anderen: Der andere erfährt es (FA-506). Nur für Kinder, die selbst antworten. Speichert nicht.
    /// </summary>
    /// <param name="bisher">Bisherige Antwort samt Vorgang.</param>
    public static async Task WechselMeldenAsync(Datenbank db, Postausgang postausgang, TimeProvider zeit, Rueckmeldung? bisher, Guid kind, Guid ich, Antwort neu, string termin, string link, CancellationToken abbruch)
    {
        var heute = Vereinszeit.Heute(zeit);
        if (bisher?.Antwort is not { } alt || !(await VonAsync(db, heute, [kind], abbruch)).Contains(kind))
        {
            return;
        }

        var vorher = bisher.Vorgang.ZugangslinkId is { } l ? await db.Q<Zugangslink>().Where(x => x.Id == l).Select(x => x.PersonId).FirstOrDefaultAsync(abbruch) : bisher.Vorgang.HandelndePersonId;
        var familie = (await Termine.Einladungspost.EmpfaengerAsync(db, heute, [kind], new HashSet<Guid>(), abbruch)).Select(e => e.Empfaenger).ToHashSet();
        if (vorher is not { } an || an == ich || !familie.Contains(an) || !familie.Contains(ich))
        {
            return;
        }

        var namen = await db.Gueltig<Personenname>(heute).Where(n => n.PersonId == kind || n.PersonId == ich).ToDictionaryAsync(n => n.PersonId, n => n.Rufname ?? n.Vorname, abbruch);
        // Eigener Vorgang ohne Person: Der Vorgang der Rückmeldung wird nach der Frist gelöscht, der Postausgang bleibt
        var vorgang = Vorgang.Neu("Geänderte Antwort in der Familie gemeldet", zeit.GetUtcNow(), Kanal.Automatik, regel: "Kind antwortet selbst, Eltern dürfen ändern (FA-506)");
        db.Add(vorgang);
        const string Betreff = "Ihre Antwort wurde geändert";
        await postausgang.PushEinstellenAsync(vorgang, [an], Betreff, $"{termin}: Jemand aus Ihrer Familie hat anders geantwortet.", link, "Rückmeldung", abbruch);
        foreach (var (person, mail) in await postausgang.MailadressenAsync([an], abbruch))
        {
            postausgang.Einstellen(vorgang, person, Zustellweg.Mail, mail, Betreff,
                $"Guten Tag,\n\n{termin}: {namen.GetValueOrDefault(ich, "Jemand")} hat {(an == kind ? "für Sie" : $"für {namen.GetValueOrDefault(kind, "Ihr Kind")}")} {(neu == Antwort.Zusage ? "zugesagt" : "abgesagt")}. " +
                $"Von Ihnen stand dort eine {(alt == Antwort.Zusage ? "Zusage" : "Absage")}.\n\nEs gilt die letzte Antwort. Am besten sprechen Sie sich kurz ab; ändern können Sie sie weiterhin in VereinPerfekt oder über den Link in Ihrer Einladung.", "Rückmeldung");
        }
    }
}

/// <summary>Eltern überlassen ihrem Kind das Zu- und Absagen und holen es zurück (UC-506, FA-506).</summary>
public sealed class SelbstantwortDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, MitgliederDienst mitglieder, Postausgang postausgang)
{
    private DateOnly Heute => Vereinszeit.Heute(zeit);

    private Guid Angemeldet() => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    /// <summary>Eigene Kinder, für die ich das einstellen darf (Befugnis „Einwilligung“).</summary>
    public async Task<IReadOnlyList<Selbstantwortstand>> MeineKinderAsync(CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        return await Selbstantworten.StaendeAsync(db, Heute, (await Familienrechte.VertretungenAsync(db, Heute, s => s.PersonId == ich, abbruch)).Where(v => v.Befugnisse.Contains(Befugnis.Einwilligung)).Select(v => v.KindId).ToList(), abbruch);
    }

    /// <summary>Ein- oder ausschalten ab heute; ein Elternteil genügt, die übrigen und das Kind erfahren es.</summary>
    public async Task<NaechsteSchritte> SetzenAsync(Guid kindId, bool selbst, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var eltern = (await Familienrechte.VertretungenAsync(db, Heute, s => s.KindId == kindId, abbruch)).Where(v => v.Befugnisse.Contains(Befugnis.Einwilligung)).Select(v => v.PersonId).ToList();
        if (!eltern.Contains(ich) && !(await mitglieder.DarfVerwaltenAsync(abbruch)).Erlaubt)
        {
            throw new FachlicherFehler("KEINE_BEFUGNIS", "Das stellen Eltern ein, die für das Kind einwilligen dürfen, oder die Mitgliederverwaltung in ihrem Auftrag.");
        }

        db.NeuBeginnen();
        var stand = (await Selbstantworten.StaendeAsync(db, Heute, [kindId], abbruch)).SingleOrDefault()
            ?? throw new FachlicherFehler("NICHT_MINDERJAEHRIG", "Das gibt es nur für Minderjährige mit eingetragenem Geburtsdatum.");
        if (selbst == stand.Seit is not null)
        {
            return NaechsteSchritte.Mit(selbst ? $"{stand.Name} antwortet schon selbst." : $"Für {stand.Name} antworten schon nur die Eltern.");
        }

        if (selbst)
        {
            stand.Einschalten.Sicherstellen();
        }

        var bisher = await db.Q<Selbstantwort>().Where(s => s.KindId == kindId && s.ErsetztDurchId == null).ToListAsync(abbruch);
        var vorgang = db.NeuerVorgang(selbst ? "Kind antwortet selbst" : "Kind antwortet nicht mehr selbst", ausfuehrung, zeit);
        db.Anwenden(Zeitachse.Setzen(bisher, selbst ? new Selbstantwort { KindId = kindId } : null, Heute, null, vorgang, Erfassungsart.AenderungAbDatum));

        var gruppen = await db.Gueltig<Domain.Verein.Mitgliedschaft>(Heute).Where(m => m.PersonId == kindId).Select(m => m.EinheitId).ToListAsync(abbruch);
        var termin = (await Verein.VereinsprofilDienst.BegriffeAsync(db, abbruch)).Gemeinsam(gruppen, Heute);
        const string Link = "familie";
        var an = eltern.Append(kindId).Where(p => p != ich).Distinct().ToList();
        var betreff = selbst ? "Zu- und Absagen: Ihr Kind antwortet jetzt selbst" : "Zu- und Absagen: Wieder nur die Eltern";
        await postausgang.PushEinstellenAsync(vorgang, eltern.Where(p => p != ich).ToList(), betreff, "Einzelheiten stehen in VereinPerfekt.", Link, "Familie", abbruch);
        foreach (var (person, mail) in await postausgang.MailadressenAsync(an, abbruch))
        {
            var text = person == kindId
                ? selbst ? $"du kannst jetzt selbst zu- und absagen, wenn dein Verein {termin.Zu()}, zu Spielen, Turnieren und Festen einlädt. Deine Eltern bekommen die Einladung auch, sehen deine Antwort und können sie ändern."
                    : "ab jetzt sagen wieder deine Eltern für dich zu und ab."
                : selbst ? $"{stand.Name} sagt ab jetzt selbst zu und ab: {termin.Zu()}, zu Spielen, Turnieren und Festen. Sie bekommen dieselbe Einladung weiterhin, sehen die Antwort und können sie ändern. Mitfahrten, Einwilligungen, Zahlungen, Arbeitseinsätze und längere Abwesenheiten regeln weiter nur die Eltern.\n\nZurücknehmen können Sie das jederzeit in VereinPerfekt unter „Familie“."
                    : $"Für {stand.Name} sagen ab jetzt wieder nur die Eltern zu und ab.";
            postausgang.Einstellen(vorgang, person, Zustellweg.Mail, mail, person == kindId ? selbst ? "Du sagst jetzt selbst zu und ab" : "Deine Eltern sagen wieder zu und ab" : betreff, $"{(person == kindId ? $"Hallo {stand.Name}" : "Guten Tag")},\n\n{text}", "Familie");
        }

        await db.SaveChangesAsync(abbruch);
        var app = selbst && !stand.Erreichbar && (await postausgang.MitGeraetAsync([kindId], abbruch)).Count == 0;
        return NaechsteSchritte.Mit((selbst ? $"{stand.Name} antwortet ab jetzt selbst. Sie bekommen die Einladungen weiter und können Antworten ändern." : $"Für {stand.Name} antworten ab jetzt wieder nur die Eltern.")
            + (app ? $" {stand.Name} hat noch keine eigene Mailadresse und keine App mit Mitteilungen: Bis dahin geht die Einladung nur an die Eltern. Die Mailadresse trägt die Mitgliederverwaltung ein." : ""));
    }
}
