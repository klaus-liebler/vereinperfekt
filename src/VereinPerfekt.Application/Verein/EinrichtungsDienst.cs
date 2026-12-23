using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Identitaet;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Verein;

/// <summary>Angaben für die Ersteinrichtung einer leeren Datenbank.</summary>
public sealed record Einrichtung(string Vereinsname, Vereinsart Art, CorePerfect.Kalender.Bundesland? Bundesland, string Vorname, string Nachname, DateOnly Geburtsdatum,
    string Mail, string Kennung);

/// <summary>
/// Ersteinrichtung (FA-228): In einer leeren Datenbank gibt es weder Verein noch Zugang. Wer den Einrichtungscode aus dem Serverprotokoll kennt, legt
/// den Verein und die erste Person mit Geschäftsführung an und setzt danach über den Zugangslink das Passwort. Sobald ein Verein besteht, ist der Weg zu.
/// </summary>
public sealed class EinrichtungsDienst(Datenbank db, TimeProvider zeit)
{
    private DateOnly Heute => Vereinszeit.Heute(zeit);

    public async Task<bool> NoetigAsync(CancellationToken abbruch = default) =>
        !await db.Q<Einheitsangaben>().AnyAsync(e => e.Art == Einheitsart.Verein && e.ErsetztDurchId == null, abbruch);

    /// <returns>Der neue Zugang (für den Zugangslink).</returns>
    public async Task<Guid> EinrichtenAsync(Einrichtung e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        await using var tx = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync("Einrichtung", abbruch);
        if (!await NoetigAsync(abbruch))
        {
            throw new FachlicherFehler("SCHON_EINGERICHTET", "Der Verein ist schon eingerichtet. Bitte anmelden.");
        }

        var (verein, vorname, nachname, mail) = (e.Vereinsname?.Trim() ?? "", e.Vorname?.Trim() ?? "", e.Nachname?.Trim() ?? "", e.Mail?.Trim() ?? "");
        if (verein.Length is < 2 or > 120 || vorname.Length == 0 || nachname.Length == 0 || !mail.Contains('@', StringComparison.Ordinal) || e.Geburtsdatum >= Heute)
        {
            throw new FachlicherFehler("ANGABEN_FEHLEN", "Bitte Vereinsname, Vorname, Nachname, Geburtsdatum und Mailadresse angeben.");
        }

        var vorgang = db.Add(Vorgang.Neu("Verein eingerichtet", zeit.GetUtcNow(), Kanal.Verwaltung, grund: verein)).Entity;
        var einheit = new Einheit();
        db.Add(einheit);
        db.Add(Zeitachse.Erfassen(new Einheitsangaben { EinheitId = einheit.Id, Name = verein, Art = Einheitsart.Verein }, Heute, null, vorgang));
        db.Add(Zeitachse.Erfassen(new Vereinseinstellung { EinheitId = einheit.Id, Art = e.Art, Bundesland = e.Bundesland }, Heute, null, vorgang));
        var person = new Person();
        db.Add(person);
        db.Add(Zeitachse.Erfassen(new Personenname { PersonId = person.Id, Vorname = vorname, Nachname = nachname }, e.Geburtsdatum, null, vorgang));
        db.Add(Zeitachse.Erfassen(new Personenkern { PersonId = person.Id, Geburtsdatum = e.Geburtsdatum, Geschlecht = Geschlecht.OhneAngabe }, e.Geburtsdatum, null, vorgang));
        db.Add(Zeitachse.Erfassen(new Kontaktweg { PersonId = person.Id, Art = Kontaktart.Mail, Wert = mail }, Heute, null, vorgang));
        db.Add(Zeitachse.Erfassen(new Funktion { PersonId = person.Id, EinheitId = einheit.Id, Rolle = Rolle.Geschaeftsfuehrung }, Heute, null, vorgang));
        await db.SaveChangesAsync(abbruch);
        var zugang = await ZugangDienst.AnlegenOhnePruefungAsync(db, person.Id, e.Kennung, vorgang, abbruch);
        await tx.CommitAsync(abbruch);
        return zugang;
    }
}
