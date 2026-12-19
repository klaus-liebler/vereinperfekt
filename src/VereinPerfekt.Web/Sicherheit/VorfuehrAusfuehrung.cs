using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Infrastructure.Startdaten;

namespace VereinPerfekt.Web.Sicherheit;

/// <summary>
/// Übergang bis zur Anmeldung mit webkern (Fahrplan I1): In der Entwicklung handelt die Vorführperson der Demodaten
/// (Geschäftsführung, zugleich Trainer und Vater, FA-209). Außerhalb der Entwicklung ist niemand angemeldet – die Dienste sperren dann.
/// </summary>
public sealed class VorfuehrAusfuehrung(IWebHostEnvironment umgebung) : IAusfuehrung
{
    public Guid? PersonId => umgebung.IsDevelopment() ? Demodaten.Vorfuehrperson : null;

    public Kanal Kanal => Kanal.Verwaltung;
}
