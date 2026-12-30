using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Infrastructure.Startdaten;

public static partial class Demodaten
{
    /// <summary>Tage der Familie Reuter, gerechnet vom Starttag.</summary>
    public static (DateOnly Heirat, DateOnly Umzug, DateOnly Geburt) Familientage(DateOnly tag)
    {
        var monat = new DateOnly(tag.Year, tag.Month, 1);
        return (monat.AddMonths(-16).AddDays(13), monat.AddMonths(-7), monat.AddMonths(-2).AddDays(9));
    }

    /// <summary>
    /// Erfundene Familie Reuter für Heirat, Umzug und Geburt mit alten und neuen Ständen (FA-236): Malte wohnt mit Tochter Lotte, Nele Hagemann allein. Nach der Heirat ziehen sie
    /// zusammen, dann um, und Emil kommt dazu, ohne Mitglied zu sein.
    /// </summary>
    private static void Familie(Aufbau d, DateOnly tag, Guid verein, Guid tischtennis, Guid fussball, Guid schach)
    {
        var (heirat, umzug, geburt) = Familientage(tag);
        var malte = d.Person("Malte", "Reuter", new(1987, 5, 8), Geschlecht.Maennlich, new(2016, 2, 1));
        var lotte = d.Person("Lotte", "Reuter", new(tag.Year - 9, 2, 17), Geschlecht.Weiblich, new(tag.Year - 3, 1, 1));
        var nele = d.Person("Nele", "Hagemann", new(1990, 11, 23), Geschlecht.Weiblich, new(2019, 9, 1));
        d.Mitglied(malte, new(2016, 2, 1), Mitgliedsstatus.Aktiv, verein, tischtennis);
        d.Mitglied(lotte, new(tag.Year - 3, 1, 1), Mitgliedsstatus.Aktiv, verein, schach);
        d.Mitglied(nele, new(2019, 9, 1), Mitgliedsstatus.Aktiv, verein, fussball);
        d.Sorge(lotte, malte, Sorgeart.AlleinigesSorgerecht);
        var (ihrer, seiner) = (d.Haushalt("Hagemann", "Rosenweg 4", nele), d.Haushalt("Reuter", "Birkenweg 9", malte, lotte));

        d.Heirat(nele, ihrer, seiner, "Reuter", heirat);
        d.Umzug(seiner, "Am Mühlenbach 17", umzug);
        d.Geburt("Emil", "Reuter", geburt, seiner, malte, nele);
    }
}
