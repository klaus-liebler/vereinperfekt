using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Identitaet;

/// <summary>Anmeldung einer Person: Kennung und ob der Zugang gesperrt ist.</summary>
public sealed record Zugangsangaben(Guid Id, string Kennung, bool Gesperrt);

/// <summary>
/// Zugänge anlegen und Sperren festhalten (Fahrplan „Stammdatenpflege“ Schritt 1, FA-228). Passwort, Passkeys, zweiter Faktor und Zugangslink
/// verwaltet der Baustein „Anmeldung“ aus coreperfect; hier entsteht nur der <see cref="Zugang"/> einer Person und die bitemporale <see cref="Zugangssperre"/>,
/// die Postausgang, Kalender und Nachrichten lesen.
/// </summary>
public sealed partial class ZugangDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, MitgliederDienst mitglieder, Postausgang postausgang)
{
    private DateOnly Heute => Vereinszeit.Heute(zeit);

    public Task<Freigabe> DarfVerwaltenAsync(CancellationToken abbruch = default) => mitglieder.DarfVerwaltenAsync(abbruch);

    public async Task<Zugangsangaben?> ZugangAsync(Guid personId, CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var z = await db.Q<Zugang>().AsNoTracking().FirstOrDefaultAsync(x => x.PersonId == personId, abbruch);
        return z is null ? null : new(z.Id, z.Kennung, await db.Gueltig<Zugangssperre>(Heute).AnyAsync(s => s.ZugangId == z.Id, abbruch));
    }

    /// <summary>„vorname.nachname“, bei Gleichheit mit Zahl.</summary>
    public async Task<string> VorschlagAsync(Guid personId, CancellationToken abbruch = default)
    {
        var n = await db.Q<Personenname>().AsNoTracking().Where(x => x.PersonId == personId && x.ErsetztDurchId == null).OrderByDescending(x => x.GueltigVon).FirstOrDefaultAsync(abbruch)
            ?? throw new FachlicherFehler("PERSON_UNBEKANNT", "Diese Person gibt es nicht.");
        var basis = Kennung($"{n.Rufname ?? n.Vorname}.{n.Nachname}");
        var vergeben = await db.Q<Zugang>().Where(z => z.Kennung.StartsWith(basis)).Select(z => z.Kennung).ToListAsync(abbruch);
        return vergeben.Contains(basis) ? Enumerable.Range(2, 1000).Select(i => $"{basis}{i}").First(k => !vergeben.Contains(k)) : basis;
    }

    /// <summary>Legt den Zugang an; Passwort setzt die Person über den Zugangslink selbst.</summary>
    public async Task<Guid> AnlegenAsync(Guid personId, string kennung, CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        db.NeuBeginnen();
        _ = await VorschlagAsync(personId, abbruch);   // Person vorhanden?
        return await AnlegenOhnePruefungAsync(db, personId, kennung, db.NeuerVorgang("Zugang angelegt", ausfuehrung, zeit, kennung?.Trim().ToLowerInvariant()), abbruch);
    }

    internal static async Task<Guid> AnlegenOhnePruefungAsync(Datenbank db, Guid personId, string kennung, Vorgang vorgang, CancellationToken abbruch)
    {
        kennung = kennung?.Trim().ToLowerInvariant() ?? "";
        if (!KennungMuster().IsMatch(kennung))
        {
            db.NeuBeginnen();
            throw new FachlicherFehler("KENNUNG_UNGUELTIG", "Die Kennung braucht 3 bis 60 Zeichen aus Kleinbuchstaben, Ziffern, Punkt, Bindestrich oder Unterstrich, z. B. „anna.becker“.");
        }

        if (await db.Q<Zugang>().AnyAsync(z => z.PersonId == personId, abbruch))
        {
            db.NeuBeginnen();
            throw new FachlicherFehler("SCHON_ZUGANG", "Diese Person hat schon einen Zugang. Für ein neues Passwort einen Zugangslink erzeugen.");
        }

        if (await db.Q<Zugang>().AnyAsync(z => z.Kennung == kennung, abbruch))
        {
            db.NeuBeginnen();
            throw new FachlicherFehler("KENNUNG_VERGEBEN", $"Die Kennung „{kennung}“ ist schon vergeben.");
        }

        var z = new Zugang { PersonId = personId, Kennung = kennung };
        db.Add(z);
        await db.SaveChangesAsync(abbruch);
        _ = vorgang;
        return z.Id;
    }

    /// <summary>Mailadresse, an die der Zugangslink ginge; leer, wenn keine eingetragen ist.</summary>
    public async Task<string?> MailAsync(Guid personId, CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        return (await postausgang.MailadressenAsync([personId], abbruch)).GetValueOrDefault(personId);
    }

    /// <summary>Schickt der Person ihren Zugangslink per Mail. Weder die Verwaltung noch der Postausgang sehen ihn (siehe <see cref="Zugangspost"/>).</summary>
    public async Task<NaechsteSchritte> LinkSendenAsync(Guid personId, CancellationToken abbruch = default)
    {
        var z = await ZugangAsync(personId, abbruch) ?? throw new FachlicherFehler("KEIN_ZUGANG", "Diese Person hat noch keinen Zugang.");
        if (z.Gesperrt)
        {
            throw new FachlicherFehler("ZUGANG_GESPERRT", "Dieser Zugang ist gesperrt. Zuerst entsperren, dann den Link senden.");
        }

        var mail = await MailAsync(personId, abbruch)
            ?? throw new FachlicherFehler("KEINE_MAIL", "Für diese Person ist keine Mailadresse eingetragen. Den Zugangslink bitte anzeigen und persönlich weitergeben.");
        if (await db.Q<Postausgangseintrag>().AnyAsync(e => e.EmpfaengerPersonId == personId && e.Anlass == Zugangspost.Anlass && e.Adresse == mail && e.Unterdrueckt == null
                && !db.Q<Zustellversuch>().Any(v => v.PostausgangseintragId == e.Id && (v.Erfolgreich || v.Endgueltig))
                && db.Q<Zustellversuch>().Count(v => v.PostausgangseintragId == e.Id) < CorePerfect.Post.Zustellregel.HoechstVersuche, abbruch))
        {
            throw new FachlicherFehler("SCHON_UNTERWEGS", "Eine Mail mit dem Zugangslink wartet schon im Postausgang und geht gleich hinaus.");
        }

        var verein = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art == Einheitsart.Verein).Select(e => e.Name).FirstOrDefaultAsync(abbruch) ?? "Ihr Verein";
        var name = (await Personen.Personenverbleib.NamenAsync(db, Heute, [personId], abbruch)).GetValueOrDefault(personId, "");
        db.NeuBeginnen();
        // Die Adresse kann einer ganzen Familie gehören: Der Name sagt, wessen Zugang gemeint ist
        postausgang.Einstellen(db.NeuerVorgang("Zugangslink verschickt", ausfuehrung, zeit), personId, Zustellweg.Mail, mail, $"Zugang zu {verein}",
            $"Guten Tag,\n\nfür {name} gibt es einen Zugang bei {verein}. Der Benutzername ist: {z.Kennung}\n\n" +
            $"Über diesen Link legen Sie Ihr Passwort fest. Er gilt einmal und nur einige Tage:\n{Zugangspost.Marke(z.Id)}\n\n" +
            $"Bitte geben Sie den Link nicht weiter. Wenn Sie keinen Zugang erwartet haben, sagen Sie uns bitte Bescheid.\n\nViele Grüße\n{verein}", Zugangspost.Anlass);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Der Zugangslink geht an {mail}.", new Folgeschritt("Postausgang ansehen", "postausgang"));
    }

    /// <summary>Hält eine Sperre aus der Zugangsverwaltung fest (oder beendet sie); die Anmeldung selbst sperrt coreperfect.</summary>
    public async Task SperreFesthaltenAsync(Guid zugangId, bool gesperrt, CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        db.NeuBeginnen();
        var bisher = await db.Q<Zugangssperre>().Where(s => s.ZugangId == zugangId && s.ErsetztDurchId == null).ToListAsync(abbruch);
        if (bisher.Any(s => s.GiltAm(Heute)) == gesperrt)
        {
            return;
        }

        var vorgang = db.NeuerVorgang(gesperrt ? "Zugang gesperrt" : "Zugang entsperrt", ausfuehrung, zeit);
        db.Anwenden(Zeitachse.Setzen(bisher, gesperrt ? new Zugangssperre { ZugangId = zugangId } : null, Heute, null, vorgang, Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
    }

    internal static string Kennung(string text) => Regex.Replace(Suchtext.Normalisieren(text).Replace(' ', '-'), "[^a-z0-9._-]", "");

    [GeneratedRegex("^[a-z0-9._-]{3,60}$")]
    private static partial Regex KennungMuster();
}
