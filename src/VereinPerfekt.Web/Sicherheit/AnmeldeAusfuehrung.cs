using Microsoft.AspNetCore.Components.Authorization;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Web.Sicherheit;

/// <summary>
/// Wer handelt: die angemeldete Person aus der Sitzung (Baustein „Anmeldung“). Gilt für Seitenaufrufe und Blazor-Verbindungen; der
/// Anmeldezustand liegt dort schon vor (Prerendering bzw. Verbindungsaufbau) und wird bei jeder Änderung (Abmeldung, Sperre) übernommen.
/// </summary>
public sealed class AnmeldeAusfuehrung : IAusfuehrung, IDisposable
{
    private readonly AuthenticationStateProvider anmeldung;
    private Task<AuthenticationState>? zustand;

    public AnmeldeAusfuehrung(AuthenticationStateProvider anmeldung)
    {
        this.anmeldung = anmeldung;
        anmeldung.AuthenticationStateChanged += Geaendert;
    }

    public Guid? PersonId
    {
        get
        {
            try
            {
                zustand ??= anmeldung.GetAuthenticationStateAsync();
            }
            catch (InvalidOperationException)
            {
                return null;   // Anmeldezustand noch nicht gesetzt (außerhalb einer Anfrage)
            }

            return zustand.IsCompletedSuccessfully ? Anspruch.Person(zustand.Result.User) : null;
        }
    }

    public Kanal Kanal => Kanal.Verwaltung;

    private void Geaendert(Task<AuthenticationState> neu) => zustand = neu;

    public void Dispose() => anmeldung.AuthenticationStateChanged -= Geaendert;
}
