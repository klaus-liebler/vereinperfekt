using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Identitaet;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Startdaten;

namespace VereinPerfekt.Application.Tests;

/// <summary>Zugangslink per Mail (FA-228): gespeichert wird nur ein Platzhalter, der Link entsteht beim Versand.</summary>
public class ZugangspostTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = new(2026, 12, 19);
    private static readonly Guid Jonas = Demodaten.Vorfuehrperson;

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static FesteZeit Zeit => new(new DateTimeOffset(Heute.ToDateTime(new(10, 0)), TimeSpan.Zero));

    private sealed class Geber(string? link) : IZugangslinkgeber
    {
        public Task<string?> LinkAsync(Guid zugangId, CancellationToken abbruch = default) => Task.FromResult(link);
    }

    private static Postausgang Post(PostgresDatenbank db, Guid wer, string? link) => new(db, new FesteAusfuehrung(wer), Zeit, zugangslinks: new Geber(link));

    private ZugangDienst Dienst(PostgresDatenbank db, Guid wer) => new(db, new FesteAusfuehrung(wer), Zeit, t.Dienst(db, wer, Heute), Post(db, wer, null));

    [Fact]
    public async Task Link_steht_nur_in_der_verschickten_Mail()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var mails = db.Gueltig<Kontaktweg>(Heute).Where(k => k.Art == Kontaktart.Mail);
        var z = await db.Q<Zugang>().Where(x => x.PersonId != Jonas && mails.Any(m => m.PersonId == x.PersonId)).OrderBy(x => x.Kennung).FirstAsync(A);
        await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, Guid.NewGuid()).LinkSendenAsync(z.PersonId, A));   // ohne Funktion

        await Dienst(db, Jonas).LinkSendenAsync(z.PersonId, A);
        db.ChangeTracker.Clear();
        var e = await db.Q<Postausgangseintrag>().SingleAsync(x => x.Anlass == "Zugangslink" && x.EmpfaengerPersonId == z.PersonId, A);
        e.Text.ShouldContain(z.Kennung);
        e.Text.ShouldNotContain("http");
        (await Post(db, Jonas, null).InhaltAsync(e.Id, A)).Text.ShouldContain("(persönlicher Zugangslink)");
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, Jonas).LinkSendenAsync(z.PersonId, A))).Grundcode.ShouldBe("SCHON_UNTERWEGS");

        var gesendet = (await Post(db, Jonas, "https://verein.example/zugang?konto=1#geheim").WartendeAsync([Zustellweg.Mail], 1000, A)).Single(s => s.Id == e.Id);
        gesendet.Text.ShouldContain("https://verein.example/zugang?konto=1#geheim");
        gesendet.Text.ShouldNotContain("{zugangslink");
        // Zugang inzwischen gesperrt: kein Link, also auch keine Mail
        (await Post(db, Jonas, null).WartendeAsync([Zustellweg.Mail], 1000, A)).ShouldNotContain(s => s.Id == e.Id);
        (await db.Q<Postausgangseintrag>().AsNoTracking().SingleAsync(x => x.Id == e.Id, A)).Text.ShouldNotContain("geheim");
    }

    [Fact]
    public async Task Gesperrt_ohne_Zugang_und_ohne_Mail_geht_nichts_hinaus()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var mails = db.Gueltig<Kontaktweg>(Heute).Where(k => k.Art == Kontaktart.Mail);
        var ohne = await db.Gueltig<Personenname>(Heute).Where(n => !db.Q<Zugang>().Any(z => z.PersonId == n.PersonId) && !mails.Any(m => m.PersonId == n.PersonId)).Select(n => n.PersonId).FirstAsync(A);
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, Jonas).LinkSendenAsync(ohne, A))).Grundcode.ShouldBe("KEIN_ZUGANG");
        var id = await Dienst(db, Jonas).AnlegenAsync(ohne, "ohne.mail", A);
        (await Dienst(db, Jonas).MailAsync(ohne, A)).ShouldBeNull();
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, Jonas).LinkSendenAsync(ohne, A))).Grundcode.ShouldBe("KEINE_MAIL");
        await Dienst(db, Jonas).SperreFesthaltenAsync(id, true, A);
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, Jonas).LinkSendenAsync(ohne, A))).Grundcode.ShouldBe("ZUGANG_GESPERRT");
    }
}
