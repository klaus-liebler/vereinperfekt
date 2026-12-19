using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Memory;
using VereinPerfekt.Domain.Antraege;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Web.Oeffentlich;

namespace VereinPerfekt.Web.Tests;

public class AntragsSchnittstelleTests
{
    private sealed class Uhr(DateTimeOffset jetzt) : TimeProvider
    {
        public DateTimeOffset Jetzt { get; set; } = jetzt;

        public override DateTimeOffset GetUtcNow() => Jetzt;
    }

    [Theory]
    [InlineData("#0b6e4f", "#0b6e4f")]
    [InlineData("#abc", "#abc")]
    [InlineData("red", null)]
    [InlineData("#12345g", null)]
    [InlineData("\"><script>", null)]
    public void Farbe_laesst_nur_Hexwerte_durch(string farbe, string? erwartet) => AntragsSchnittstelle.Farbe(farbe).ShouldBe(erwartet);

    [Fact]
    public void Entwurf_meldet_fehlendes_Geburtsdatum_fachlich_und_setzt_unbekanntes_Geschlecht_auf_ohne_Angabe()
    {
        var d = new AntragDaten("A", "B", "", "x", "a@verein.example.org", null, "S", "48268", "O", null, true, true, false, false, null, null, false, null, false,
            null, null, null, null);
        Should.Throw<FachlicherFehler>(() => AntragsSchnittstelle.Entwurf(d)).Grundcode.ShouldBe("GEBURTSDATUM");
        AntragsSchnittstelle.Entwurf(d with { Geburtsdatum = "2001-02-03" }).Geschlecht.ShouldBe(Domain.Personen.Geschlecht.OhneAngabe);
    }

    [Fact]
    public void Rechenaufgabe_braucht_Mindestzeit_gilt_einmal_und_wird_nach_fachlichem_Fehler_wieder_frei()
    {
        var uhr = new Uhr(new DateTimeOffset(2026, 12, 19, 18, 0, 0, TimeSpan.Zero));
        var aufgaben = new Rechenaufgaben(new EphemeralDataProtectionProvider(), new MemoryCache(new MemoryCacheOptions()), uhr);
        var aufgabe = aufgaben.Stellen();
        var loesung = Rechenaufgabe.Loesen(aufgabe);

        aufgaben.Pruefen(aufgabe, loesung)?.Code.ShouldBe("ZU_SCHNELL");
        uhr.Jetzt = uhr.Jetzt.AddSeconds(5);
        aufgaben.Pruefen(aufgabe, "x")?.Code.ShouldBe("PRUEFUNG");
        aufgaben.Pruefen(aufgabe, loesung).ShouldBeNull();
        aufgaben.Pruefen(aufgabe, loesung)?.Code.ShouldBe("DOPPELT");
        aufgaben.Freigeben(aufgabe);
        aufgaben.Pruefen(aufgabe, loesung).ShouldBeNull();
        aufgaben.Pruefen("gefälscht", loesung)?.Code.ShouldBe("PRUEFUNG");
        uhr.Jetzt = uhr.Jetzt.AddMinutes(31);
        aufgaben.Freigeben(aufgabe);
        aufgaben.Pruefen(aufgabe, loesung)?.Code.ShouldBe("PRUEFUNG");
    }
}
