using CorePerfect.Sicherheit;
using VereinPerfekt.Application.Identitaet;
using VereinPerfekt.Application.Kern;

namespace VereinPerfekt.Web.Sicherheit;

/// <summary>Zugangslinks aus dem Baustein „Anmeldung“ für den Versand per Mail, der ohne Anfrage im Hintergrund läuft.</summary>
internal sealed class Zugangslinkgeber(Zugaenge zugaenge, IAnmeldeBruecke bruecke, OeffentlicheAdresse adresse) : IZugangslinkgeber
{
    public async Task<string?> LinkAsync(Guid zugangId, CancellationToken abbruch = default) =>
        await bruecke.KontoAsync(zugangId, abbruch) is { Aktiv: true } ? $"{adresse.Server}/{await zugaenge.ZugangslinkAsync(zugangId)}" : null;
}
