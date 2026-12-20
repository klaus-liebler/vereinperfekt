using VereinPerfekt.Domain.Kommunikation;

namespace VereinPerfekt.Domain.Tests.Kommunikation;

public class NachrichtenregelnTests
{
    private static readonly Guid Kind = Guid.NewGuid(), Mutter = Guid.NewGuid(), Trainer = Guid.NewGuid(), Erwachsen = Guid.NewGuid();

    [Fact]
    public void Kinder_bekommen_nur_mit_Eltern_und_eigenem_Zugang_eine_Nachricht()
    {
        Nachrichtenregeln.Empfaenger(Empfaengerkreis.Alle, [new(Kind, false, true, [Mutter])], []).ShouldBe([(Mutter, Kind), (Kind, Kind)], ignoreOrder: true);
        Nachrichtenregeln.Empfaenger(Empfaengerkreis.Alle, [new(Kind, false, false, [Mutter])], []).ShouldBe([(Mutter, Kind)]);
        Nachrichtenregeln.Empfaenger(Empfaengerkreis.Alle, [new(Kind, false, true, [])], []).ShouldBeEmpty();
    }

    [Fact]
    public void Empfaengerkreis_filtert_nach_Rolle()
    {
        Gruppenmitglied[] gruppe = [new(Kind, false, true, [Mutter]), new(Erwachsen, true, false, [])];
        Nachrichtenregeln.Empfaenger(Empfaengerkreis.Eltern, gruppe, [Trainer]).ShouldBe([(Mutter, Kind)]);
        Nachrichtenregeln.Empfaenger(Empfaengerkreis.Leitung, gruppe, [Trainer]).ShouldBe([(Trainer, Trainer)]);
        Nachrichtenregeln.Empfaenger(Empfaengerkreis.Alle, gruppe, [Trainer, Erwachsen]).Count.ShouldBe(4);   // Doppelrolle zählt einmal
    }
}
