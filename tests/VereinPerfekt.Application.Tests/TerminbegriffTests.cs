using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Antraege;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Tests;

/// <summary>Der Verein nennt seine regelmäßigen Termine selbst (FA-235): Vereinsprofil, Mails und das öffentliche Antragsformular.</summary>
public class TerminbegriffTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static readonly DateOnly Heute = new(2026, 12, 19);

    [Fact]
    public async Task Bezeichnung_steht_in_Profil_Mail_Vorlage_und_Antragsformular()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var zeit = new FesteZeit(new DateTimeOffset(Heute.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero));
        var vorstand = await db.Q<Zugang>().Where(z => z.Kennung == "ute.hoffmann").Select(z => z.PersonId).SingleAsync(A);
        var ute = new FesteAusfuehrung(vorstand);
        var profil = new VereinsprofilDienst(db, ute, zeit);
        var antrag = new AntragDienst(db, new FesteAusfuehrung(null), zeit, t.Dienst(db, null, Heute), new Postausgang(db, new FesteAusfuehrung(null), zeit));
        Task AendernAsync(Vereinsart art, Terminbegriff? termin) => profil.AendernAsync(art, null, null, null, null, Heute, termin: termin, abbruch: A);
        async Task<string> MailAsync(string nachname)
        {
            var adresse = $"{nachname}@verein.example.org";
            var r = await antrag.EinreichenAsync(new("Pia", nachname, new(1990, 3, 1), Geschlecht.Weiblich, adresse, null, "Weg 1", "48268", "Greven", [], Datenschutz: true, Satzung: true, Probetraining: true),
                "direkt", null, A);
            return $"{r.Folgeschritte.Meldung}\n{(await db.Q<Postausgangseintrag>().SingleAsync(p => p.Adresse == adresse, A)).Text}";
        }

        (await antrag.FormularAsync(A)).Termin.ZumSchnuppern.ShouldBe("zum Probetraining");

        await AendernAsync(Vereinsart.Musik, null);
        (await antrag.FormularAsync(A)).Termin.ZumSchnuppern.ShouldBe("zur Schnupperprobe");
        (await MailAsync("musik")).ShouldContain("Zuerst geht es zur Schnupperprobe.");
        (await new TextvorlagenDienst(db, ute, zeit, t.Dienst(db, vorstand, Heute)).ListeAsync(A)).ShouldContain(v => v.Name == "Probe fällt aus" && v.Text.StartsWith("die Probe am …") && v.Text.EndsWith("{Absender}"));

        await AendernAsync(Vereinsart.Musik, new(" Übungsabend ", "Übungsabende", Wortartikel.Der));
        (await profil.ProfilAsync(Heute, A)).Termin.ShouldBe(new Terminbegriff("Übungsabend", "Übungsabende", Wortartikel.Der));
        (await MailAsync("eigen")).ShouldContain("Zuerst geht es zum Schnupperübungsabend.");

        // Wie die Vorgabe eingetragen: Der Verein folgt ihr weiter, auch wenn sich die Grundart ändert
        await AendernAsync(Vereinsart.Musik, new("Probe", "Proben", Wortartikel.Die));
        (await profil.ProfilAsync(Heute, A)).EigenerTermin.ShouldBeNull();

        foreach (var falsch in new[] { new Terminbegriff("Probe", "", Wortartikel.Die), new("<b>", "xy", Wortartikel.Die), new("Probe", "Proben", (Wortartikel)(-1)) })
        {
            (await Should.ThrowAsync<FachlicherFehler>(() => AendernAsync(Vereinsart.Sport, falsch))).Grundcode.ShouldBe("TERMINNAME");
        }
    }
}
