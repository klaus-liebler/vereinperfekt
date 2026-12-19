using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Verein;

/// <summary>Vereinsprofil lesen und ab einem Datum ändern (Modul 1/13, Q-15). Ändern dürfen Vorstand und Systemverwaltung.</summary>
public sealed class VereinsprofilDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit)
{
    private static readonly Rolle[] Aendernde = [Rolle.Vorstand, Rolle.Systemverwaltung];

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    public async Task<Vereinsprofil> ProfilAsync(DateOnly stichtag, CancellationToken abbruch = default)
    {
        var verein = await db.Gueltig<Einheitsangaben>(stichtag).Where(e => e.Art == Einheitsart.Verein).FirstOrDefaultAsync(abbruch);
        if (verein is null)
        {
            return Vereinsprofil.Aus("Verein", null);
        }

        var einstellung = await db.Gueltig<Vereinseinstellung>(stichtag).FirstOrDefaultAsync(e => e.EinheitId == verein.EinheitId, abbruch);
        return Vereinsprofil.Aus(verein.Name, einstellung);
    }

    public async Task<Freigabe> DarfAendernAsync(CancellationToken abbruch = default)
    {
        if (ausfuehrung.PersonId is not { } person)
        {
            return Freigabe.Nein("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
        }

        return await db.Gueltig<Funktion>(Heute).AnyAsync(f => f.PersonId == person && Aendernde.Contains(f.Rolle), abbruch)
            ? Freigabe.Ja
            : Freigabe.Nein("NICHT_VORSTAND", "Das Vereinsprofil ändern Vorstand oder Systemverwaltung.", "Vorstand, Systemverwaltung");
    }

    /// <summary>Setzt die Einstellungen ab dem Datum (bis offen); frühere Zeiträume bleiben erhalten.</summary>
    public async Task<NaechsteSchritte> AendernAsync(Vereinsart art, int? stimmrechtAb, int? selbstbedienungAb, int? eigeneMailAb, bool? turniere,
        DateOnly ab, CancellationToken abbruch = default)
    {
        (await DarfAendernAsync(abbruch)).Sicherstellen();
        foreach (var (wert, name) in new[] { (stimmrechtAb, "Stimmrecht"), (selbstbedienungAb, "Selbstbedienung"), (eigeneMailAb, "Eigene Mail") })
        {
            if (wert is < 0 or > 99)
            {
                throw new FachlicherFehler("ALTER_UNGUELTIG", $"{name}: Alter zwischen 0 und 99 angeben.");
            }
        }

        var verein = await db.Gueltig<Einheitsangaben>(ab).Where(e => e.Art == Einheitsart.Verein).Select(e => (Guid?)e.EinheitId).FirstOrDefaultAsync(abbruch)
                     ?? throw new FachlicherFehler("KEIN_VEREIN", "Es ist noch kein Verein angelegt.");
        var bisher = await db.Q<Vereinseinstellung>().Where(e => e.EinheitId == verein && e.ErsetztDurchId == null).ToListAsync(abbruch);
        var vorgang = Vorgang.Neu("Vereinsprofil geändert", zeit.GetUtcNow(), ausfuehrung.Kanal, ausfuehrung.PersonId);
        db.Add(vorgang);
        db.Anwenden(Zeitachse.Setzen(bisher, new Vereinseinstellung
        {
            EinheitId = verein, Art = art, StimmrechtAb = stimmrechtAb, SelbstbedienungAb = selbstbedienungAb, EigeneMailAb = eigeneMailAb, Turniere = turniere,
        }, ab, null, vorgang, Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Vereinsprofil gilt ab {ab:dd.MM.yyyy}.", new Folgeschritt("Zur Startseite", "/", true));
    }
}
