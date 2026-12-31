using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Veranstaltungen;

/// <param name="Schichten">Was noch nicht begonnen hat. Namen nur von der Person selbst und denen, die sie vertritt.</param>
public sealed record Helferseite(string Veranstaltung, DateOnly Datum, string Ort, bool Abgesagt, IReadOnlyList<Schichtzeile> Schichten);

/// <summary>
/// Eintragen über den persönlichen Link aus der Helferanfrage, ohne Anmeldung (UC-1402). Der Link gilt für eine Veranstaltung; wen er eintragen darf, wird bei jedem Aufruf
/// geprüft wie angemeldet. Er zeigt nie, wer sonst hilft.
/// </summary>
public sealed partial class SchichtDienst
{
    public const string Linkpfad = "helfen";

    /// <summary>Was der Link zeigt. Liest nur, auch beim Abruf durch ein Mailprogramm.</summary>
    public async Task<Helferseite> LinkseiteAsync(string? code, CancellationToken abbruch = default)
    {
        var link = await OeffnenAsync(code, abbruch);
        var v = await veranstaltungen.LadenAsync(link.VeranstaltungId!.Value, abbruch);
        return new(v.Name, v.ErsterTag, v.Ort, v.Beendet, v.Beendet ? [] : [.. (await PlanAsync(v, link.PersonId!.Value, false, abbruch)).Schichten.Where(s => !s.Begonnen)]);
    }

    public async Task<NaechsteSchritte> EintragenPerLinkAsync(string? code, Guid schichtId, Guid personId, CancellationToken abbruch = default) =>
        await EintragenAsync(schichtId, personId, await OeffnenAsync(code, abbruch), abbruch);

    public async Task<NaechsteSchritte> AustragenPerLinkAsync(string? code, Guid zusageId, CancellationToken abbruch = default) =>
        await AustragenAsync(zusageId, await OeffnenAsync(code, abbruch), abbruch);

    /// <summary>Neuer Link für die Mail; liefert den Absatz mit dem Platzhalter, den erst der Versand durch den Code ersetzt.</summary>
    private string Linkabsatz(Vorgang vorgang, Guid veranstaltung, Guid empfaenger)
    {
        var link = Termine.Einladungspost.MitCode(new Zugangslink { Art = Zugangslinkart.Helfen, VeranstaltungId = veranstaltung, PersonId = empfaenger }, schutz, vorgang);
        db.Add(link);
        return $"\n\nOhne Anmeldung eintragen: {adresse.Server}/{Linkpfad}/{Termine.Einladungspost.Platz(link)}\nDer Link ist persönlich, bitte nicht weitergeben.";
    }

    private static FachlicherFehler Ungueltig() => new("LINK_UNGUELTIG", "Dieser Link gilt nicht mehr. Bitte in VereinPerfekt anmelden oder die Veranstaltungsleitung ansprechen.");

    private async Task<Zugangslink> OeffnenAsync(string? code, CancellationToken abbruch)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 200)
        {
            throw Ungueltig();
        }

        var hash = Zugangslink.Hash(code);
        var link = await db.Q<Zugangslink>().AsNoTracking().FirstOrDefaultAsync(l => l.CodeHash == hash && l.Art == Zugangslinkart.Helfen && l.BeendetDurchId == null, abbruch) ?? throw Ungueltig();
        // Nach dem Austritt gilt der Link nicht weiter: Es muss noch jemand aus der Familie im Verein sein
        var familienkreis = await familie.VertreteneAsync(link.PersonId!.Value, abbruch);
        return await db.Gueltig<Mitgliedschaft>(Heute).AnyAsync(m => familienkreis.Contains(m.PersonId), abbruch) ? link : throw Ungueltig();
    }
}
