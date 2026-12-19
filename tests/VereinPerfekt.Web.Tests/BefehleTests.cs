using VereinPerfekt.Web.Components;
using Webkern.Oberflaeche.Befehle;

namespace VereinPerfekt.Web.Tests;

public sealed class BefehleTests
{
    private static readonly Befehlsregister Register = Befehlsregister.Erstellen(VereinPerfektBefehle.Registrieren);

    [Fact]
    public void Jede_Seite_hat_einen_Befehl_oder_ist_ausgenommen()
    {
        Routenabdeckung.Fehlende(Register, typeof(App).Assembly, Webkern.Sicherheit.AnmeldeOberflaeche.Seiten).ShouldBeEmpty();
        Routenabdeckung.VerwaisteAusnahmen(Register, typeof(App).Assembly, Webkern.Sicherheit.AnmeldeOberflaeche.Seiten).ShouldBeEmpty();
    }

    [Fact]
    public void Jede_Ansicht_hat_eine_Nummer() =>
        Routenabdeckung.OhneNummer(Register, typeof(App).Assembly, Webkern.Sicherheit.AnmeldeOberflaeche.Seiten).ShouldBeEmpty();
}
