using CorePerfect.Oberflaeche.Anforderungen;

namespace VereinPerfekt.Web.Tests;

/// <summary>Zu jeder Anforderung aus coreperfect steht ein Stand; kommt mit einem neuen coreperfect-Stand eine dazu, schlägt dieser Test fehl.</summary>
public sealed class AnforderungenTests
{
    [Fact]
    public void Zu_jeder_coreperfect_Anforderung_steht_ein_Stand()
    {
        var ordner = new DirectoryInfo(AppContext.BaseDirectory);
        while (ordner is not null && !File.Exists(Path.Combine(ordner.FullName, "VereinPerfekt.slnx")))
        {
            ordner = ordner.Parent;
        }

        var wurzel = ordner.ShouldNotBeNull().FullName;
        Anforderungsabdeckung.Befunde(Path.Combine(wurzel, "extern", "coreperfect"), Path.Combine(wurzel, "docs", "sicherheit-und-betrieb.md"),
            Path.Combine(wurzel, "docs", "coreperfect-anforderungen.md")).ShouldBeEmpty();
    }
}
