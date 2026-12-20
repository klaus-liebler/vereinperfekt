using VereinPerfekt.Domain.Regie;
using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Domain.Tests.Regie;

public class SpielereignisseTests
{
    private static string Lauf(params (Meldungsart Art, int Heim, int Gast, bool Nachgetragen)[] meldungen) =>
        string.Join(" ", Spielereignisse.Ableiten(meldungen.Select(m => new Spielmeldung(Guid.NewGuid(), m.Art, m.Heim, m.Gast, default, m.Nachgetragen)))
            .Select(e => $"{e.Art}{e.Heim switch { true => "H", false => "G", _ => "" }}{e.ToreHeim}:{e.ToreGast}"));

    private static (Meldungsart, int, int, bool) Z(int heim, int gast, bool nachgetragen = false) => (Meldungsart.Zwischenstand, heim, gast, nachgetragen);

    private static (Meldungsart, int, int, bool) E(int heim, int gast) => (Meldungsart.Endstand, heim, gast, false);

    [Fact]
    public void Anpfiff_Tore_und_Spielende_ergeben_sich_aus_den_Meldungen() =>
        Lauf(Z(0, 0), Z(1, 0), Z(1, 1), E(1, 1)).ShouldBe("Anpfiff0:0 TorH1:0 TorG1:1 Spielende1:1");

    [Fact]
    public void Korrektur_nach_unten_und_Sprung_loesen_nichts_aus() =>
        Lauf(Z(1, 0), Z(0, 0), Z(1, 0), Z(3, 0), Z(3, 1), Z(4, 0)).ShouldBe("TorH1:0 TorH1:0 TorG3:1");

    [Fact]
    public void Nachgetragenes_zaehlt_fuer_den_Stand_bleibt_aber_still() =>
        Lauf(Z(1, 0, true), Z(2, 0)).ShouldBe("TorH2:0");

    [Fact]
    public void Korrigierter_Endstand_ist_kein_zweites_Spielende_und_Abweichungen_zaehlen_nicht() =>
        Lauf(E(2, 1), (Meldungsart.Abweichung, 2, 2, false), E(3, 1)).ShouldBe("Spielende2:1");

    [Fact]
    public void Dateiformat_steht_im_Inhalt()
    {
        Regieregeln.Format("ID3\u0004\0\0\0\0\0\0\0\0"u8).ShouldBe(Klangformat.Mp3);
        Regieregeln.Format([0xFF, 0xFB, 0x90, 0, 0, 0, 0, 0, 0, 0, 0, 0]).ShouldBe(Klangformat.Mp3);
        Regieregeln.Format("OggS\0\0\0\0\0\0\0\0"u8).ShouldBe(Klangformat.Ogg);
        Regieregeln.Format("RIFF\0\0\0\0WAVE"u8).ShouldBe(Klangformat.Wav);
        Regieregeln.Format("\0\0\0 ftypM4A "u8).ShouldBe(Klangformat.M4a);
        Regieregeln.Format("<html><body></body></html>"u8).ShouldBeNull();
    }

    [Fact]
    public void Lesezeit_waechst_mit_dem_Text_und_bleibt_begrenzt()
    {
        Regieregeln.Lesezeit("Kuchen ist da").ShouldBe(TimeSpan.FromSeconds(10));
        Regieregeln.Lesezeit(string.Join(' ', Enumerable.Repeat("Wort", 20))).ShouldBe(TimeSpan.FromSeconds(22));
        Regieregeln.Lesezeit(string.Join(' ', Enumerable.Repeat("Wort", 100))).ShouldBe(TimeSpan.FromSeconds(45));
    }
}
