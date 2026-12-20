using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Antraege;
using VereinPerfekt.Application.Auswaerts;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Fundbuero;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Karten;
using VereinPerfekt.Application.Laeufe;
using VereinPerfekt.Application.Live;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Application.Teilhabe;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Infrastructure;

public static class Registrierung
{
    /// <summary>Datenbank (PostgreSQL) und Fachdienste. Verbindung aus <c>ConnectionStrings:Verein</c>.</summary>
    public static IServiceCollection AddVereinPerfekt(this IServiceCollection dienste, IConfiguration konfiguration)
    {
        var verbindung = konfiguration.GetConnectionString("Verein")
            ?? throw new InvalidOperationException("ConnectionStrings:Verein fehlt (Benutzergeheimnisse oder Umgebungsvariable ConnectionStrings__Verein).");
        dienste.AddDbContext<PostgresDatenbank>(o => o.UseNpgsql(verbindung));
        dienste.AddScoped<Datenbank>(s => s.GetRequiredService<PostgresDatenbank>());
        dienste.AddSingleton(TimeProvider.System);
        dienste.AddScoped<MitgliederDienst>();
        dienste.AddScoped<VereinsprofilDienst>();
        dienste.AddScoped<Postausgang>();
        dienste.AddScoped<PushaboDienst>();
        dienste.AddScoped<BeitragsDienst>();
        dienste.AddScoped<StundenkontoDienst>();
        dienste.AddScoped<ZahlungsDienst>();
        dienste.AddScoped<KontoauszugDienst>();
        dienste.AddScoped<BuchhaltungsDienst>();
        dienste.AddScoped<SpendenDienst>();
        dienste.AddScoped<PruefungsDienst>();
        dienste.AddScoped<VersammlungsDienst>();
        dienste.AddScoped<SitzungsDienst>();
        dienste.AddScoped<ProtokollDienst>();
        dienste.AddScoped<BeschlussDienst>();
        dienste.AddScoped<OrdnungsDienst>();
        dienste.AddSingleton<Versammlungsereignisse>();
        dienste.AddSingleton<Application.Kern.IPdfErzeuger, Dokumente.PdfErzeuger>();
        dienste.AddScoped<OnlinezahlungsDienst>();
        dienste.AddScoped<TurnierDienst>();
        dienste.AddScoped<MonitorDienst>();
        dienste.AddScoped<Application.Regie.RegieDienst>();
        dienste.AddScoped<MeldeDienst>();
        dienste.AddSingleton<Turnierereignisse>();
        dienste.AddSingleton<ILivequelle, Livequelle>();
        dienste.AddSingleton<LiveVerteiler>();
        dienste.AddScoped<FundbueroDienst>();
        dienste.AddScoped<NachrichtenDienst>();
        dienste.AddScoped<TeilhabeDienst>();
        dienste.AddScoped<AuswaertsDienst>();
        dienste.AddScoped<AntragDienst>();
        dienste.AddScoped<VeranstaltungsDienst>();
        dienste.AddScoped<AufgabenDienst>();
        dienste.AddScoped<SchichtDienst>();
        dienste.AddScoped<EinladungsDienst>();
        dienste.AddScoped<BestandspflegeDienst>();
        dienste.AddScoped<Application.Verbaende.EhrungsDienst>();
        dienste.AddScoped<Application.Verbaende.GeburtstagsDienst>();
        dienste.AddScoped<Application.Verbaende.VerbandsDienst>();
        dienste.AddScoped<Application.Verbaende.StatistikDienst>();
        dienste.AddScoped<VorlagenDienst>();
        dienste.AddScoped<DuplizierDienst>();
        dienste.AddScoped<LaufDienst>();
        dienste.AddScoped<BestellDienst>();
        dienste.AddScoped<SaalplanDienst>();
        dienste.AddScoped<Application.Shop.ShopDienst>();
        dienste.AddScoped<Application.Finanzen.VerguetungsDienst>();
        dienste.AddScoped<Application.Finanzen.AbrechnungsDienst>();
        dienste.AddScoped<Application.Sponsoring.SponsoringDienst>();
        dienste.AddScoped<Application.Sponsoring.SponsorDienst>();
        dienste.AddScoped<Application.Sponsoring.KampagnenDienst>();
        dienste.AddScoped<Application.Sponsoring.FoerderDienst>();
        dienste.AddScoped<Application.Inventar.InventarDienst>();
        dienste.AddScoped<Application.Inventar.AusleiheDienst>();
        dienste.AddScoped<Application.Shop.ShopkaufDienst>();
        dienste.AddScoped<Application.Shop.ShopausgabeDienst>();
        dienste.AddScoped<KartenDienst>();
        dienste.AddScoped<KartenkaufDienst>();
        dienste.AddScoped<AbendkasseDienst>();
        dienste.AddScoped<EinlassDienst>();
        dienste.AddScoped<LaufmeldeDienst>();
        dienste.AddScoped<LaufergebnisDienst>();
        dienste.AddSingleton(new Application.Kern.OeffentlicheAdresse((konfiguration["Verein:OeffentlicheAdresse"] ?? "http://localhost:5310/").TrimEnd('/')));
        dienste.AddScoped<HeuteDienst>();
        dienste.AddScoped<RaumDienst>();
        dienste.AddScoped<Application.Suche.Allessuche>();
        dienste.AddScoped<FerienDienst>();
        dienste.AddScoped<AnwesenheitDienst>();
        dienste.AddScoped<VertretungDienst>();
        dienste.AddScoped<BesetzungDienst>();
        dienste.AddScoped<GastDienst>();
        dienste.AddScoped<TrainingDienst>();
        dienste.AddScoped<KalenderaboDienst>();
        return dienste;
    }
}
