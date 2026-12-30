using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Antraege;
using VereinPerfekt.Application.Auswaerts;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Fundbuero;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Laeufe;
using VereinPerfekt.Application.Live;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Application.Regie;
using VereinPerfekt.Application.Teilhabe;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Auswaerts;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Fundbuero;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Laeufe;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Teilhabe;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;
using VereinPerfekt.Web.Oeffentlich;
using VereinPerfekt.Infrastructure.Startdaten;

namespace VereinPerfekt.Web.Startdaten;

/// <summary>
/// Vorführung „Eine turbulente Woche beim SC26 Greven“ (nur Entwicklung mit <see cref="Vorfuehruhr"/>, für die Präsentation mit echten
/// Bildschirmfotos): je Abschnitt die Ereignisse der Geschichte über die echten Dienste, jeweils als die handelnde Person. Jeder Abschnitt
/// läuft höchstens einmal (Vorgang als Marke). Alle Personen, Firmen und Beträge sind erfunden.
/// </summary>
public static class Vereinswoche
{
    /// <summary>Tag des Hallencups, zugleich Bezugstag der Demodaten.</summary>
    public static readonly DateOnly Samstag = new(2027, 4, 24);

    private const string Jonas = "jonas.brinkmann", Ute = "ute.hoffmann", Bernd = "bernd.albers", Petra = "petra.lohmann", Lena = "lena.kemper", Anna = "anna.brinkmann",
        Derya = "derya.yilmaz", Nina = "nina.rolfes", Guenter = "guenter.bussmann", Kerstin = "kerstin.overbeck";

    private const string Konto = "DE89370400440532013000";

    public static async Task<string> AbschnittAsync(IServiceProvider dienste, string abschnitt)
    {
        var log = new StringBuilder();
        var l = new Lauf(dienste, log);
        if (await l.LesenAsync(db => db.Q<Vorgang>().AnyAsync(v => v.Art == "Vereinswoche: " + abschnitt)))
        {
            return $"{abschnitt}: schon gelaufen";
        }

        await (abschnitt switch
        {
            "vorher" => VorherAsync(l),
            "samstag" => SamstagAsync(l),
            "tor" => TorAsync(l),
            "siegerehrung" => SiegerehrungAsync(l),
            "sonntag" => SonntagAsync(l),
            "montag" => MontagAsync(l),
            "montagabend" => MontagabendAsync(l),
            "einzug" => EinzugAsync(l),
            "dienstag" => DienstagAsync(l),
            "freigabe" => FreigabeAsync(l),
            "training" => TrainingAsync(l),
            "mittwoch" => MittwochAsync(l),
            "weihnachtsfeier" => WeihnachtsfeierAsync(l),
            "ruecklaeufer" => RuecklaeuferAsync(l),
            "donnerstag" => DonnerstagAsync(l),
            "sitzung" => SitzungAsync(l),
            "freitag" => FreitagAsync(l),
            "abstimmung" => AbstimmungAsync(l),
            "schluss" => SchlussAsync(l),
            _ => throw new FachlicherFehler("UNBEKANNT", $"Den Abschnitt „{abschnitt}“ gibt es nicht."),
        });
        await using var bereich = dienste.CreateAsyncScope();
        var db = bereich.ServiceProvider.GetRequiredService<Datenbank>();
        db.Add(Vorgang.Neu("Vereinswoche: " + abschnitt, bereich.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow(), Kanal.Startdaten));
        await db.SaveChangesAsync();
        return log.ToString();
    }

    // ---- Vor der Woche (Dienstag, 13. April) ----

    private static async Task VorherAsync(Lauf l)
    {
        await l.SchrittAsync("Kontoauszug und Kasse 2026 gebucht, Jahr abgeschlossen", () => l.AlsAsync(Bernd, async sp =>
        {
            var (auszug, buch) = (sp.GetRequiredService<KontoauszugDienst>(), sp.GetRequiredService<BuchhaltungsDienst>());
            (string Tag, long Cent, string Name, string Zweck, string Kategorie)[] umsaetze =
            [
                ("2026-02-11", 180_000, "Stadt Auental, Sportamt", "Zuschuss Jugendarbeit 2026", "Zuschüsse"),
                ("2026-03-03", -64_850, "Sportversand Wiesenau", "Trikots E-Jugend", "Geräte, Instrumente und Material"),
                ("2026-04-20", -48_000, "Hallenbetrieb Lindenweg", "Hallenmiete 1. Quartal", "Hallen- und Raummiete"),
                ("2026-05-18", 50_000, "Bäckerei Ostkamp", "Bandenwerbung 2026", "Werbung und Sponsoring"),
                ("2026-06-22", 96_300, "Kasse Sommerfest", "Einnahmen Sommerfest", "Speisen und Getränke"),
                ("2026-06-29", -41_275, "Getränke Brücken", "Getränke Sommerfest", "Wareneinkauf"),
                ("2026-09-14", -120_000, "Landesverband", "Verbandsbeiträge und Versicherung", "Verbandsbeiträge und Versicherungen"),
                ("2026-10-05", 25_000, "Margret Ostendorf", "Spende Jugendabteilung", "Spenden"),
                ("2026-11-16", -72_000, "Nina Rolfes", "Übungsleiterpauschale", "Übungsleitung und Dirigat"),
                ("2026-12-28", -1_890, "Sparbank Auental", "Kontoführung 2026", "Bankgebühren"),
            ];
            await auszug.EinlesenAsync(Auszug("2026-1", 412_500, umsaetze.Select(u => (u.Tag, u.Cent, u.Name, u.Zweck, (string?)null))));
            var kategorien = (await buch.KategorienAsync()).ToDictionary(k => k.Name, k => k.Id);
            foreach (var z in (await auszug.AnsichtAsync()).Umsaetze)
            {
                await buch.UmsatzBuchenAsync(z.Umsatz.Id, new(kategorien[umsaetze.Single(u => u.Cent == z.Umsatz.BetragCent).Kategorie]));
            }

            // Die Vereinskasse führt schon Einnahmen aus diesem Frühjahr; 2026 lief bar über eine eigene Kasse.
            await buch.KasseAnlegenAsync("Turnierkasse 2026");
            var kasse = (await buch.KassenAsync()).Single(k => k.Name == "Turnierkasse 2026").Id;
            foreach (var (tag, cent, was, text, beleg) in new (DateOnly, long, string, string, bool)[]
                     {
                         (new(2026, 1, 12), 15_000, "Durchlaufende Posten", "Anfangsbestand", false), (new(2026, 5, 2), 23_450, "Startgelder", "Startgelder Frühjahrsturnier", true),
                         (new(2026, 5, 2), -6_240, "Wareneinkauf", "Grillgut Frühjahrsturnier", true), (new(2026, 8, 19), -2_995, "Verwaltung und Porto", "Porto und Papier", true),
                         (new(2026, 11, 28), -10_000, "Veranstaltungskosten", "Tontechnik Weihnachtsfeier", false),
                     })
            {
                var (id, _) = await buch.BarBuchenAsync(kasse, tag, cent, new(kategorien[was]), text);
                if (beleg)
                {
                    await buch.BelegHinzufuegenAsync(id, "beleg.pdf", "%PDF-1.7 Beispielbeleg"u8.ToArray());
                }
            }

            await sp.GetRequiredService<PruefungsDienst>().AbschliessenAsync(2026);
        }));
        await l.SchrittAsync("Kassenprüfung 2026 eröffnet", () => l.AlsAsync(Ute, async sp =>
            l.Ziele["kassenpruefung"] = $"/finanzen/pruefung/{(await sp.GetRequiredService<PruefungsDienst>().EroeffnenAsync(2026)).Id}"));
        await l.SchrittAsync("Training am Dienstag findet statt", () => l.AlsAsync(Jonas, async sp =>
            await sp.GetRequiredService<TrainingDienst>().StattfindenAsync(await l.TerminAsync("Fußball E-Jugend", Samstag.AddDays(3)), informieren: false)));
        await l.SchrittAsync("Versammlungen dieser Woche terminiert und eingeladen", () => l.AlsAsync(Ute, async sp =>
        {
            var d = sp.GetRequiredService<VersammlungsDienst>();
            var liste = (await d.ListeAsync()).Kommende;
            var (sitzung, haupt) = (liste.Single(v => v.Name == "Vorstandssitzung").Id, liste.Single(v => v.Name == "Jahreshauptversammlung").Id);
            (l.Ziele["sitzung"], l.Ziele["haupt"]) = ($"/versammlungen/{sitzung}/sitzung", $"/versammlungen/{haupt}/sitzung");
            l.Ziele["haupt-vorbereiten"] = $"/versammlungen/{haupt}";
            var s = (await d.AnsichtAsync(sitzung)).Angaben;
            await d.AendernAsync(sitzung, s with { Datum = Samstag.AddDays(5) });
            await d.EinladenAsync(sitzung, null);
            var h = (await d.AnsichtAsync(haupt)).Angaben;
            await d.AendernAsync(haupt, h with { Datum = Samstag.AddDays(6), Form = Versammlungsform.Hybrid, Onlinezugang = "https://verein.example.org/video" });
            var ordnungen = sp.GetRequiredService<OrdnungsDienst>();
            var satzung = (await ordnungen.ListeAsync()).Single(o => o.Art == Ordnungsart.Satzung).Id;
            l.Ziele["satzung"] = $"/ordnungen/{satzung}";
            var entwurf = (await ordnungen.AnsichtAsync(satzung)).Fassungen.Single(f => f.Entwurf).Id;
            await ordnungen.InVersammlungGebenAsync(entwurf, (await d.AnsichtAsync(haupt)).Punkte.Single(p => p.Art == Punktart.Satzungsaenderung).Id);
            await d.EinladenAsync(haupt, null);
        }));
        await PflichtstundenAsync(l);
        await l.SchrittAsync("Sommertermine nachgezogen", () => l.AlsAsync(Jonas, async sp =>
        {
            var d = sp.GetRequiredService<VeranstaltungsDienst>();
            foreach (var v in await l.LesenAsync(db => db.Q<Veranstaltung>().Where(v => v.Name == "Sonnenwendlauf" || v.Name == "Frühjahrscup E-Jugend").ToListAsync()))
            {
                var lauf = v.Name == "Sonnenwendlauf";
                await d.AendernAsync(v.Id, new(v.EinheitId, lauf ? v.Name : "Sommercup E-Jugend", v.Ort, lauf ? new(2027, 6, 19) : new(2027, 7, 3), v.Beginn, v.Barrierefreiheit));
            }
        }));
    }

    /// <summary>SEPA-Mandate mit veröffentlichten Beispiel-IBANs; keine gehört zu einem echten Menschen.</summary>
    private static readonly (string Vorname, string Nachname, string Iban)[] Mandate =
    [
        ("Elif", "Demir", "DE75512108001245126199"), ("Clara", "Ahlers", "DE02120300000000202051"), ("Karl", "Westhues", "DE02100500000054540402"),
        ("Sophie", "Terhorst", "DE02500105170137075030"), ("Petra", "Lohmann", "DE02370502990000684712"),
    ];

    private static async Task PflichtstundenAsync(Lauf l)
    {
        await l.SchrittAsync("SEPA-Mandate erfasst, Pflichtstunden 2026 vorgelegt", () => l.AlsAsync(Bernd, async sp =>
        {
            var z = sp.GetRequiredService<ZahlungsDienst>();
            foreach (var (vorname, nachname, iban) in Mandate)
            {
                await z.MandatErfassenAsync(await l.PersonAsync(vorname, nachname), new($"{vorname} {nachname}", iban, null, l.Heute.AddDays(-20)));
            }

            l.Ziele["pflichtlauf"] = (await sp.GetRequiredService<BeitragsDienst>().PflichtstundenVorlegenAsync(2026, Samstag.AddDays(3))).LaufId.ToString();
        }));
        await l.SchrittAsync("Ute gibt die Pflichtstunden frei", () => l.AlsAsync(Ute, async sp =>
        {
            var d = sp.GetRequiredService<BeitragsDienst>();
            var id = Guid.Parse(l.Ziele["pflichtlauf"]);
            await d.FreigebenAsync(id, (await d.LaufAsync(id))!.Vorschau!.Pruefwert);
        }));
        await l.SchrittAsync("Lastschriften für den 27. April zusammengestellt", () => l.AlsAsync(Bernd, async sp =>
            l.Ziele["einzug"] = $"/finanzen/einzug/{(await sp.GetRequiredService<ZahlungsDienst>().EinzugErstellenAsync(Samstag.AddDays(3))).EinzugId}"));
    }

    // ---- Samstag, 24. April: Hallencup ----

    private static async Task SamstagAsync(Lauf l)
    {
        var cup = await l.CupAsync();
        l.Ziele["live"] = "/" + Liveschnittstelle.Pfad(cup);
        l.Ziele["monitor"] = $"/m/{Demodaten.DemoMonitorcode}";
        l.Ziele["feldmonitor"] = $"/m/{Demodaten.DemoMonitorcode}/1";
        l.Ziele["feld"] = $"/feld/{Demodaten.DemoFeldcode(1)}";
        l.Ziele["cup"] = $"/turniere/{cup}/live";
        l.Ziele["cup-leitung"] = $"/turniere/{cup}";
        l.Ziele["karten"] = $"/karten/{LiveVerteiler.Code(await l.LesenAsync(db => db.Q<VereinPerfekt.Domain.Karten.Kartenverkauf>().Select(k => k.Id).FirstAsync()))}";
        var laeufe = await l.LesenAsync(db => db.Q<VereinPerfekt.Domain.Laeufe.Lauf>().ToDictionaryAsync(x => x.Bezeichnung, x => x.Id));
        l.Ziele["abendlauf"] = "/" + Liveschnittstelle.Pfad(laeufe["Auentaler Abendlauf"]);
        await l.SchrittAsync("Zwischenstand gemeldet", async () =>
        {
            await l.AlsAsync((Guid?)null, async sp =>
            {
                var spiel = await l.LesenAsync(db => db.Q<Spiel>().Where(s => s.TurnierId == cup && s.Feld == 1 && s.Nummer > 6).OrderBy(s => s.Nummer).Select(s => s.Id).FirstAsync());
                var (dienst, code) = (sp.GetRequiredService<TurnierDienst>(), l.Ziele["feld"].Split('/')[^1]);
                await dienst.AblaufPerFeldAsync(code, spiel, Ablaufart.Anpfiff, new(Guid.CreateVersion7(), TimeSpan.FromMinutes(7)));
                await dienst.ZwischenstandPerFeldAsync(code, spiel, 1, 0);
            });
        });
        await l.SchrittAsync("Medienpult gekoppelt", () => l.AlsAsync(Jonas, async sp => l.Ziele["pult"] = "/" + (await sp.GetRequiredService<RegieDienst>().PultLinkAsync(cup)).Wert));
        await l.SchrittAsync("Brille gefunden, passt zu Annas Verlustmeldung", () => l.AlsAsync(Jonas, async sp =>
        {
            var f = sp.GetRequiredService<FundbueroDienst>();
            var veranstaltung = await l.LesenAsync(db => db.Q<Veranstaltung>().Where(v => v.Name == "Hallencup E-Jugend").Select(v => v.Id).SingleAsync());
            await f.ErfassenAsync(new(Fundkategorie.Brille, "Kinder-Sportbrille mit rotem Gummiband", "Halle, hinter dem Tor Feld 1", l.Jetzt.AddMinutes(-15), veranstaltung, "Kiste am Turniertisch"));
        }));
    }

    /// <summary>Ein Tor auf Feld 1, während Monitor oder Pult geöffnet sind.</summary>
    private static Task TorAsync(Lauf l) => l.SchrittAsync("Tor auf Feld 1", () => l.AlsAsync((Guid?)null, async sp =>
    {
        var cup = await l.CupAsync();
        var spiel = await l.LesenAsync(db => db.Q<Spiel>().Where(s => s.TurnierId == cup && s.Feld == 1 && s.Nummer > 6).OrderBy(s => s.Nummer).Select(s => s.Id).FirstAsync());
        await sp.GetRequiredService<TurnierDienst>().ZwischenstandPerFeldAsync(Demodaten.DemoFeldcode(1), spiel, 2, 0);
    }));

    private static async Task SiegerehrungAsync(Lauf l)
    {
        var cup = await l.CupAsync();
        await l.SchrittAsync("Gruppenphase zu Ende gespielt", () => l.AlsAsync(Jonas, async sp => await SpieleAsync(l, sp, cup, Spielstufe.Gruppenphase)));
        await l.SchrittAsync("Endrunde bestätigt und gespielt", () => l.AlsAsync(Jonas, async sp =>
        {
            await sp.GetRequiredService<TurnierDienst>().EndrundeBestaetigenAsync(cup);
            await SpieleAsync(l, sp, cup, null);
        }));
        await l.SchrittAsync("Brille zurückgegeben", () => l.AlsAsync(Jonas, async sp =>
        {
            var f = sp.GetRequiredService<FundbueroDienst>();
            var a = await f.AnsichtAsync();
            var brille = a.Offen.Single(x => x.Kategorie == Fundkategorie.Brille);
            await f.AusgebenAsync(brille.Id, "Anna Brinkmann", "Band und Glasstärke beschrieben", a.Verluste.Single(v => v.Kategorie == Fundkategorie.Brille && v.ErledigtAm is null).Id);
        }));
    }

    /// <summary>Trägt alle noch offenen Spiele der Stufe ein (<c>null</c> = Endrunde), mit festen Ergebnissen ohne Unentschieden.</summary>
    private static async Task SpieleAsync(Lauf l, IServiceProvider sp, Guid cup, Spielstufe? stufe)
    {
        var t = sp.GetRequiredService<TurnierDienst>();
        (int H, int G)[] tore = [(2, 0), (1, 3), (2, 1), (0, 1), (3, 2), (1, 2), (4, 1)];
        var offen = await l.LesenAsync(db => db.Q<Spiel>().Where(s => s.TurnierId == cup && (stufe == null ? s.Stufe != Spielstufe.Gruppenphase : s.Stufe == stufe)
                                                                     && !db.Q<Ergebnismeldung>().Any(m => m.SpielId == s.Id && m.Art == Meldungsart.Endstand))
            .OrderBy(s => s.Beginn).ThenBy(s => s.Feld).Select(s => new { s.Id, s.Nummer }).ToListAsync());
        foreach (var s in offen)
        {
            var (h, g) = tore[s.Nummer % tore.Length];
            await t.EintragenAsync(s.Id, h, g);
        }
    }

    // ---- Sonntag, 25. April: Post am Küchentisch ----

    private static async Task SonntagAsync(Lauf l)
    {
        await l.SchrittAsync("Mitgliedsantrag über die Vereinswebsite (TYPO3)", () => l.AlsAsync((Guid?)null, async sp =>
            await sp.GetRequiredService<AntragDienst>().EinreichenAsync(new("Leni", "Vogt", new(2016, 8, 23), Geschlecht.Weiblich, "familie.vogt@verein.example.org", "0171 0000004", "Amselweg 7", "48268", "Greven",
                ["fussball"], true, true, ErziehungsberechtigtName: "Marek Vogt", ErziehungsberechtigtMail: "familie.vogt@verein.example.org", ErziehungsberechtigteZustimmung: true,
                Unterstuetzung: "Leni trägt Hörgeräte. Bitte beim Sprechen anschauen und Übungen kurz vormachen.", Probetraining: true), "typo3", "https://www.verein.example.org")));
        await l.SchrittAsync("Derya ergänzt Emirs Teilhabeprofil, auch für Vertretungen", () => l.AlsAsync(Derya, async sp =>
        {
            var d = sp.GetRequiredService<TeilhabeDienst>();
            var emir = await l.PersonAsync("Emir", "Yilmaz");
            var team = await l.EinheitAsync("Inklusionsteam Fußball");
            l.Ziele["profil"] = $"/teilhabe/{emir}";
            var angaben = (await d.ProfilAsync(emir)).Angaben.Where(a => a.Art != Teilhabeart.Kommunikation).ToList();
            angaben.Add(new(Teilhabeart.Kommunikation, "Kurze Sätze, eine Aufgabe nach der anderen. Ein Bild oder Vormachen hilft.", Teilhabesicht.Uebungsleitung));
            await d.SpeichernAsync(emir, angaben, [new(team, true)], true);
        }));
        await l.SchrittAsync("Anna nimmt Noah zum Auental-Cup mit", () => l.AlsAsync(Anna, async sp =>
        {
            var d = sp.GetRequiredService<AuswaertsDienst>();
            var cup = (await d.ListeAsync()).Single(x => x.Name.StartsWith("Auental-Cup", StringComparison.Ordinal)).Id;
            l.Ziele["auswaerts"] = $"/auswaerts/{cup}";
            var a = await d.AnsichtAsync(cup);
            await d.ZuordnenAsync(a.Gesuche.Single().Id, a.Angebote.Single().Id);
        }));
    }

    // ---- Montag, 26. April: krank, und die Halle ist zu ----

    private static async Task MontagAsync(Lauf l)
    {
        l.Ziele["team-dienstag"] = $"/regeltermin/termin/{await l.TerminAsync("Inklusionsteam Fußball", Samstag.AddDays(3))}";
        await l.SchrittAsync("Wasserschaden: Sporthalle gesperrt", () => l.AlsAsync(Jonas, async sp =>
        {
            var d = sp.GetRequiredService<RaumDienst>();
            var halle = (await d.ListeAsync()).Single(r => r.Name == "Sporthalle Lindenweg").Id;
            await d.SperrenAsync(halle, "Wasserschaden in der Halle", Samstag.AddDays(2), Samstag.AddDays(9));
        }));
        await l.SchrittAsync("Inklusionsteam auf den Kunstrasenplatz verlegt", () => l.AlsAsync(Nina, async sp =>
        {
            var d = sp.GetRequiredService<TrainingDienst>();
            var platz = (await sp.GetRequiredService<RaumDienst>().ListeAsync()).Single(r => r.Name == "Kunstrasenplatz").Id;
            await d.VerlegenAsync(await l.TerminAsync("Inklusionsteam Fußball", Samstag.AddDays(3)), Samstag.AddDays(3), new(17, 30), new(19, 0), platz, "Stufenloser Zugang über das Vereinsheim");
        }));
        await l.SchrittAsync("Nina ist krank und fragt Vertretungen an", () => l.AlsAsync(Nina, async sp =>
            await sp.GetRequiredService<VertretungDienst>().AnfragenAsync(await l.TerminAsync("Inklusionsteam Fußball", Samstag.AddDays(3)),
                [await l.PersonAsync(Lena), await l.PersonAsync(Petra)], "Mich hat die Grippe erwischt. Die Übungen für Dienstag liegen im Vereinsheim, Tim begleitet Emir.")));
    }

    private static async Task MontagabendAsync(Lauf l)
    {
        await l.SchrittAsync("Familie Yilmaz zieht um", () => l.AlsAsync(Jonas, async sp =>
        {
            var derya = await l.PersonAsync(Derya);
            await sp.GetRequiredService<VereinPerfekt.Application.Personen.HaushaltDienst>().UmziehenAsync(derya, new("Mühlenstiege 8", "48268", "Greven"), new(2027, 5, 15), true);
            l.Ziele["umzug"] = $"/personen/{derya}";
        }));
        await l.SchrittAsync("Lena sagt zu", () => l.AlsAsync(Lena, async sp =>
            await sp.GetRequiredService<VertretungDienst>().AntwortenAsync(await l.TerminAsync("Inklusionsteam Fußball", Samstag.AddDays(3)), Antwort.Zusage)));
        await l.SchrittAsync("Nachricht an die E-Jugend", async () =>
        {
            var gruppe = await l.EinheitAsync("Fußball E-Jugend");
            await l.AlsAsync(Jonas, async sp =>
                l.Ziele["nachricht"] = $"/nachrichten/{await sp.GetRequiredService<NachrichtenDienst>().SendenAsync(gruppe, Empfaengerkreis.Alle, "Halle gesperrt, Training am Dienstag fällt aus",
                    "Liebe Eltern, liebe Kinder,\n\nin der Sporthalle Lindenweg gab es einen Wasserschaden. Sie bleibt bis zum 3. Mai zu. Unser Training am Dienstag fällt deshalb aus.\n\nAm Samstag, 8. Mai, fahren wir zum Auental-Cup. Wer noch nicht geantwortet hat: Bitte bis Samstag in der App zu- oder absagen.\n\nViele Grüße\nJonas")}");
            await l.AlsAsync(Anna, sp => sp.GetRequiredService<NachrichtenDienst>().BestaetigenAsync(Guid.Parse(l.Ziele["nachricht"].Split('/')[^1])));
        });
        await l.SchrittAsync("Antrag von Tobias angenommen", () => l.AlsAsync(Jonas, async sp =>
        {
            var d = sp.GetRequiredService<AntragDienst>();
            await d.AnnehmenAsync((await d.ListeAsync()).Single(a => a.Name.Contains("Kröger", StringComparison.Ordinal)).Id);
        }));
    }

    // ---- Dienstag, 27. April: Geld ----

    private static Task EinzugAsync(Lauf l) => l.SchrittAsync("Lastschriften gebucht", () => l.AlsAsync(Bernd, sp =>
        sp.GetRequiredService<ZahlungsDienst>().EinzugBuchenAsync(Guid.Parse(l.Ziele["einzug"].Split('/')[^1]), l.Heute)));

    private static async Task DienstagAsync(Lauf l) =>
        await l.SchrittAsync("Beitragslauf vorgelegt", () => l.AlsAsync(Bernd, async sp =>
            l.Ziele["beitragslauf"] = $"/finanzen/beitragslauf/{(await sp.GetRequiredService<BeitragsDienst>().VorlegenAsync(l.Heute, l.Heute.AddDays(28))).LaufId}"));

    private static async Task FreigabeAsync(Lauf l)
    {
        await l.SchrittAsync("Beitragslauf freigegeben", () => l.AlsAsync(Ute, async sp =>
        {
            var d = sp.GetRequiredService<BeitragsDienst>();
            var id = Guid.Parse(l.Ziele["beitragslauf"].Split('/')[^1]);
            await d.FreigebenAsync(id, (await d.LaufAsync(id))!.Vorschau!.Pruefwert);
        }));
        await l.SchrittAsync("Kontoauszug eingelesen", () => l.AlsAsync(Bernd, async sp =>
        {
            var forderungen = (await sp.GetRequiredService<ZahlungsDienst>().ForderungenAsync()).Where(f => f.OffenCent > 0 && f.Faellig == l.Heute.AddDays(28) && !Mandate.Any(m => f.Zahler.Contains(m.Nachname, StringComparison.Ordinal))).OrderBy(f => f.Nummer).ToList();
            var bezahlt = forderungen.Where(f => !f.Zahler.Contains("Brinkmann", StringComparison.Ordinal)).Take(4).ToList();
            var d = sp.GetRequiredService<KontoauszugDienst>();
            var stand = (await d.AnsichtAsync(true)).Stand!;
            var tag = l.Heute.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            await d.EinlesenAsync(Auszug("2027-1", stand.SaldoCent, bezahlt.Select(f => (tag, f.OffenCent, f.Zahler, $"Beitrag RE{f.Nummer}", (string?)null))
                .Append((tag, 50_000, "Tischlerei Holtkamp GmbH", "Spende Inklusionsteam", "DE75512108001245126199"))
                .Append((tag, -8_640, "Sportversand Wiesenau", "Rechnung 4711 Leibchen", null))));
        }));
        await l.SchrittAsync("Spende gebucht, zugeordnet, bedankt", () => l.AlsAsync(Bernd, async sp =>
        {
            var (auszug, buch, spenden) = (sp.GetRequiredService<KontoauszugDienst>(), sp.GetRequiredService<BuchhaltungsDienst>(), sp.GetRequiredService<SpendenDienst>());
            var umsatz = (await auszug.AnsichtAsync()).Umsaetze.Single(u => u.Umsatz.BetragCent == 50_000).Umsatz.Id;
            await buch.UmsatzBuchenAsync(umsatz, new((await buch.KategorienAsync()).Single(k => k.FuerSpenden).Id, await l.EinheitAsync("Inklusionssport")));
            var firma = await spenden.AnlegenAsync(new("Tischlerei Holtkamp GmbH", null, null, "Werkstraße 5", "48268", "Greven", "info@verein.example.org"));
            var zeile = (await spenden.AnsichtAsync(l.Heute.Year)).Spenden.Single(s => s.BetragCent == 50_000 && s.Tag == l.Heute);
            await spenden.ZuordnenAsync(zeile.BuchungId, firma, "zwei Sporträder für das Inklusionsteam", true);
            await spenden.DankbriefAsync((await spenden.AnsichtAsync(l.Heute.Year)).Spenden.Single(s => s.BetragCent == 50_000 && s.Tag == l.Heute).SpendeId!.Value);
        }));
        await l.SchrittAsync("Kassenprüfung begonnen", () => l.AlsAsync(Guenter, async sp =>
        {
            var d = sp.GetRequiredService<PruefungsDienst>();
            var id = Guid.Parse(l.Ziele["kassenpruefung"].Split('/')[^1]);
            foreach (var p in (await d.AnsichtAsync(id)).Punkte.Take(3))
            {
                await d.PunktBeurteilenAsync(id, p.Id, Pruefurteil.InOrdnung);
            }

            await d.ZiehenAsync(id, 3);
            foreach (var s in (await d.AnsichtAsync(id)).Stichprobe.Take(2))
            {
                await d.StichprobeBeurteilenAsync(s.Id, Pruefurteil.InOrdnung);
            }

            var ohneBeleg = (await sp.GetRequiredService<BuchhaltungsDienst>().BuchungenAsync(2026)).Single(b => b.BetragCent == -10_000).Nummer;
            await d.FeststellenAsync(id, ohneBeleg, "Zur Tontechnik der Weihnachtsfeier fehlt der Beleg.");
        }));
    }

    private static async Task TrainingAsync(Lauf l)
    {
        await l.SchrittAsync("Lena führt die Anwesenheit des Inklusionsteams", () => l.AlsAsync(Lena, async sp =>
        {
            var termin = await l.TerminAsync("Inklusionsteam Fußball", Samstag.AddDays(3));
            l.Ziele["team-gruppe"] = $"/teilhabe/gruppe/{await l.EinheitAsync("Inklusionsteam Fußball")}";
            var d = sp.GetRequiredService<AnwesenheitDienst>();
            var liste = (await d.TeilnahmeAsync(termin)).Liste.Where(z => z.Rolle != Anwesenheitsrolle.Leitung).ToList();
            await d.ErfassenAsync(termin, liste.Select(z => new Anwesenheitseintrag(z.PersonId, Anwesenheitsstand.Anwesend)).ToList());
            var g = sp.GetRequiredService<GastDienst>();
            var gaeste = await g.AnsichtAsync(termin);
            await g.SpeichernAsync(termin, gaeste!.Gaeste.Select(x => x.Id).ToList(), null, null);
        }));
    }

    // ---- Mittwoch, 28. April: Feste planen ----

    private static async Task MittwochAsync(Lauf l)
    {
        var fest = await l.LesenAsync(db => db.Q<Veranstaltung>().Where(v => v.Name == "Sommerfest").Select(v => v.Id).SingleAsync());
        l.Ziele["fest"] = $"/veranstaltungen/{fest}";
        var verein = await l.EinheitAsync("SC26 Greven");
        await l.SchrittAsync("Schichten: Lena sucht Ersatz, Petra und Derya helfen", async () =>
        {
            await l.AlsAsync(Lena, async sp =>
            {
                var d = sp.GetRequiredService<SchichtDienst>();
                var grill = (await d.PlanAsync(fest)).Schichten.Single(s => s.Angaben.Titel == "Grill");
                await d.ErsatzSuchenAsync(grill.Helfer.Single().ZusageId, true);
            });
            foreach (var (wer, schicht) in new[] { (Petra, "Kuchen und Kaffee"), (Derya, "Aufbau") })
            {
                await l.AlsAsync(wer, async sp =>
                {
                    var d = sp.GetRequiredService<SchichtDienst>();
                    await d.EintragenAsync((await d.PlanAsync(fest)).Schichten.Single(s => s.Angaben.Titel == schicht).Id, await l.PersonAsync(wer));
                });
            }

            await l.AlsAsync(Anna, sp => sp.GetRequiredService<SchichtDienst>().AnfragenAsync(fest, verein));
        });
        await l.SchrittAsync("Anmeldungen zum Sonnenwendlauf, eine mit Guide", async () =>
        {
            var lauf = await l.LesenAsync(db => db.Q<VereinPerfekt.Domain.Laeufe.Lauf>().Where(x => x.Bezeichnung == "Sonnenwendlauf").Select(x => x.Id).SingleAsync());
            l.Ziele["lauf"] = $"/lauf/{LiveVerteiler.Code(lauf)}";
            l.Ziele["lauf-leitung"] = $"/veranstaltungen/laeufe/{lauf}";
            await l.AlsAsync((Guid?)null, async sp =>
            {
                var d = sp.GetRequiredService<LaufmeldeDienst>();
                var w = (await d.InfoAsync(LiveVerteiler.Code(lauf)))!.Wettbewerbe.ToDictionary(x => x.Angaben.Name, x => x.Id);
                foreach (var (mail, starts) in new (string, Startwunsch[])[]
                         {
                             ("svea.harms", [new(w["10 km"], "Svea", "Harms", 1989, Laufwertung.Frauen, Verein: "LG Auental", NameOeffentlich: true)]),
                             ("familie.dirks", [new(w["Walking 5 km"], "Onno", "Dirks", 1961, Laufwertung.Maenner), new(w["Bambini 400 m"], "Lotta", "Dirks", 2020, Laufwertung.Frauen)]),
                             ("rieke.bremer", [new(w["10 km"], "Rieke", "Bremer", 1994, Laufwertung.Frauen, Startart.Rollstuhl, "FC Wiesenau Lauftreff", true)]),
                             ("hauke.evers", [new(w["10 km"], "Hauke", "Evers", 1978, Laufwertung.Maenner, NameOeffentlich: true, Begleitung: new("Maike", "Evers", 1980))]),
                         })
                {
                    var code = (await d.AnmeldenAsync(LiveVerteiler.Code(lauf), new($"{starts[0].Vorname} {starts[0].Nachname}", $"{mail}@verein.example.org", null, starts, true, true))).Wert;
                    l.Ziele["lauf-start"] = $"/lauf/start/{code}";
                }
            });
        });
    }

    private static async Task WeihnachtsfeierAsync(Lauf l)
    {
        await l.SchrittAsync("Weihnachtsfeier: Einladung an alle", () => l.AlsAsync(Jonas, async sp =>
        {
            var verein = await l.EinheitAsync("SC26 Greven");
            var (id, _) = await sp.GetRequiredService<VeranstaltungsDienst>().AnlegenAsync(new(verein, "Weihnachtsfeier 2027", "Bürgersaal Auental", new(2027, 12, 11), new(17, 0),
                "Stufenloser Eingang, rollstuhlgerechtes WC, ruhiger Nebenraum"));
            l.Ziele["weihnachtsfeier"] = $"/veranstaltungen/{id}";
            await sp.GetRequiredService<EinladungsDienst>().EinladenAsync(id, verein, "Letztes Jahr war der Saal zu klein. Deshalb laden wir früh ein, mit Familien und Freunden. Bitte sagt uns, wie viele ihr seid und was wir beim Essen beachten sollen.",
                new(2027, 11, 20));
        }));
        await l.SchrittAsync("Die ersten Antworten", async () =>
        {
            var id = Guid.Parse(l.Ziele["weihnachtsfeier"].Split('/')[^1]);
            foreach (var (wer, antwort, dazu, bemerkung) in new (string, Antwort, int?, string?)[]
                     {
                         (Anna, Antwort.Zusage, 2, "Einmal ohne Nüsse, bitte."), (Lena, Antwort.Zusage, 1, null), (Petra, Antwort.Zusage, null, "Ich helfe gern beim Aufbau."),
                         (Bernd, Antwort.Zusage, 1, null), (Derya, Antwort.Zusage, 1, "Ein Platz am Rand wäre schön."), (Guenter, Antwort.Absage, null, null),
                     })
            {
                await l.AlsAsync(wer, async sp => await sp.GetRequiredService<EinladungsDienst>().AntwortenAsync(id, await l.PersonAsync(wer), antwort, dazu, bemerkung));
            }
        });
    }

    // ---- Donnerstag, 29. April: Vorstand ----

    private static Task RuecklaeuferAsync(Lauf l) => l.SchrittAsync("Rücklastschrift gebucht, freundlich erinnert", () => l.AlsAsync(Bernd, async sp =>
    {
        var d = sp.GetRequiredService<ZahlungsDienst>();
        var zurueck = (await d.EinzugAsync(Guid.Parse(l.Ziele["einzug"].Split('/')[^1])))!.Lastschriften.Single(x => x.Zahler.Contains("Demir", StringComparison.Ordinal));
        await d.RueckgabeBuchenAsync(zurueck.Id, l.Heute, "Konto erloschen");
        await d.ErinnernAsync((await d.ForderungenAsync()).Single(f => f.Nummer == zurueck.Forderung).Id, l.Heute.AddDays(21));
    }));

    private static async Task DonnerstagAsync(Lauf l)
    {
        var vorstand = await l.EinheitAsync("Vorstand");
        await l.SchrittAsync("Umlaufbeschluss gestartet", () => l.AlsAsync(Ute, async sp =>
        {
            var d = sp.GetRequiredService<BeschlussDienst>();
            await d.UmlaufStartenAsync(vorstand, "Der Verein mietet bis zum Ende der Hallensperrung die Turnhalle Wiesenau für 320 Euro.", "Ohne Ausweichhalle fallen neun Trainings aus. Die Halle ist stufenlos erreichbar.",
                l.Heute.AddDays(1), null);
            await d.UmlaufAbstimmenAsync((await d.LageAsync()).Umlaeufe.Single().Id, Optionsart.Ja);
        }));
    }

    private static async Task SitzungAsync(Lauf l)
    {
        await l.SchrittAsync("Bernd stimmt im Umlauf zu", () => l.AlsAsync(Bernd, async sp =>
        {
            var d = sp.GetRequiredService<BeschlussDienst>();
            await d.UmlaufAbstimmenAsync((await d.LageAsync()).Umlaeufe.Single().Id, Optionsart.Ja);
        }));
        var id = Guid.Parse(l.Ziele["sitzung"].Split('/')[2]);
        var (ute, bernd) = (await l.PersonAsync(Ute), await l.PersonAsync(Bernd));
        await l.SchrittAsync("Vorstandssitzung mit Beschluss zur Ballmaschine", () => l.AlsAsync(Ute, async sp =>
        {
            var d = sp.GetRequiredService<SitzungsDienst>();
            await d.EinlassOeffnenAsync(id);
            await d.EintragenAsync(id, ute, null, false);
            await d.EintragenAsync(id, bernd, null, false);
            await d.EroeffnenAsync(id, ute, bernd);
            foreach (var p in (await d.AnsichtAsync(id)).Punkte)
            {
                if (p.Art == Punktart.Antrag && p.Titel.Contains("Ballmaschine", StringComparison.Ordinal))
                {
                    await d.AbstimmungEroeffnenAsync(p.Id, new("Der Verein kauft die Ballmaschine für höchstens 1.450 Euro.", Abstimmungsverfahren.Handzeichen, Mehrheit.Einfach, null, [], null, null));
                    var offen = (await d.AnsichtAsync(id)).OffeneAbstimmung!;
                    await d.AbstimmungBeendenAsync(offen.Id, offen.Optionen.ToDictionary(o => o.Id, o => o.Art == Optionsart.Ja ? 2 : 0));
                }

                await d.PunktFuehrenAsync(p.Id, p.Art == Punktart.Wahl ? Punktstand.Vertagt : Punktstand.Behandelt, p.Art == Punktart.Formalie ? "Ute Hoffmann begrüßt und stellt die Beschlussfähigkeit fest." : null);
            }

            await d.SchliessenAsync(id, true);
            await sp.GetRequiredService<ProtokollDienst>().FertigstellenAsync(id, null);
        }));
    }

    // ---- Freitag, 30. April: Jahreshauptversammlung ----

    private static Guid Hauptversammlung(Lauf l) => Guid.Parse(l.Ziele["haupt"].Split('/')[2]);

    private static async Task FreitagAsync(Lauf l)
    {
        await l.SchrittAsync("Kassenprüfung berichtet", async () =>
        {
            var id = Guid.Parse(l.Ziele["kassenpruefung"].Split('/')[^1]);
            await l.AlsAsync(Bernd, async sp =>
            {
                var d = sp.GetRequiredService<PruefungsDienst>();
                await d.AntwortenAsync((await d.AnsichtAsync(id)).Feststellungen.Single().Id, "Der Beleg lag noch im Ordner der Weihnachtsfeier und ist jetzt beigelegt.");
            });
            await l.AlsAsync(Guenter, async sp =>
            {
                var d = sp.GetRequiredService<PruefungsDienst>();
                var a = await d.AnsichtAsync(id);
                foreach (var p in a.Punkte.Where(p => p.Urteil is null))
                {
                    await d.PunktBeurteilenAsync(id, p.Id, Pruefurteil.InOrdnung);
                }

                foreach (var s in a.Stichprobe.Where(s => s.Urteil is null))
                {
                    await d.StichprobeBeurteilenAsync(s.Id, Pruefurteil.InOrdnung);
                }

                await d.ErledigenAsync(a.Feststellungen.Single().Id);
                await d.BerichtenAsync(id, true, "Die Kasse ist ordentlich geführt.");
            });
        });
        await l.SchrittAsync("Einlass zur Jahreshauptversammlung", async () =>
        {
            string code = "";
            await l.AlsAsync(Ute, async sp =>
            {
                var d = sp.GetRequiredService<SitzungsDienst>();
                await d.EinlassOeffnenAsync(Hauptversammlung(l));
                code = (await d.AnsichtAsync(Hauptversammlung(l))).Einlasscode!;
                foreach (var p in new[] { await l.PersonAsync(Ute), await l.PersonAsync("Karl", "Westhues"), await l.PersonAsync("Sophie", "Terhorst"), await l.PersonAsync("Clara", "Ahlers") })
                {
                    await d.EintragenAsync(Hauptversammlung(l), p, null, false);
                }
            });
            l.Ziele["einlass"] = $"{l.Ziele["haupt"]}?code={code}";
            foreach (var wer in new[] { Jonas, Bernd, Petra, Lena, Guenter })
            {
                await l.AlsAsync(wer, sp => sp.GetRequiredService<SitzungsDienst>().AnmeldenAsync(Hauptversammlung(l), code, false));
            }

            await l.AlsAsync(Derya, sp => sp.GetRequiredService<SitzungsDienst>().AnmeldenAsync(Hauptversammlung(l), null, true));
        });
    }

    private static async Task AbstimmungAsync(Lauf l)
    {
        await l.SchrittAsync("Anna ist da, Tagesordnung bis zur Satzungsänderung", () => l.AlsAsync(Ute, async sp =>
        {
            var d = sp.GetRequiredService<SitzungsDienst>();
            var id = Hauptversammlung(l);
            await d.EintragenAsync(id, await l.PersonAsync(Anna), null, false);
            await d.EroeffnenAsync(id, await l.PersonAsync(Ute), await l.PersonAsync(Lena));
            foreach (var p in (await d.AnsichtAsync(id)).Punkte)
            {
                if (p.Art == Punktart.Satzungsaenderung)
                {
                    await d.AbstimmungEroeffnenAsync(p.Id, new("§ 12 der Satzung bekommt den neuen Wortlaut: Die Jugend erhält Sitz und Stimme im Vorstand.", Abstimmungsverfahren.Elektronisch, Mehrheit.ZweiDrittel,
                        null, [], null, null));
                    break;
                }

                if (p.Art == Punktart.Entlastung)
                {
                    await d.AbstimmungEroeffnenAsync(p.Id, new("Der Vorstand wird für das Jahr 2026 entlastet.", Abstimmungsverfahren.Handzeichen, Mehrheit.Einfach, null, [], null, null,
                        [.. (await d.EntlastbareAsync(id)).Select(e => e.PersonId)]));   // wer entlastet wird, stimmt nicht mit
                    var offen = (await d.AnsichtAsync(id)).OffeneAbstimmung!;
                    var enthaltungen = Math.Min(1, offen.Stimmen - 1);
                    await d.AbstimmungBeendenAsync(offen.Id, offen.Optionen.ToDictionary(o => o.Id, o => o.Art switch { Optionsart.Ja => offen.Stimmen - enthaltungen, Optionsart.Enthaltung => enthaltungen, _ => 0 }));
                }

                await d.PunktFuehrenAsync(p.Id, p.Art == Punktart.Wahl ? Punktstand.Offen : Punktstand.Behandelt, p.Art == Punktart.Bericht ? "Der Bericht liegt dem Protokoll bei." : null);
            }
        }));
        await l.SchrittAsync("Die ersten stimmen ab", () => StimmenAsync(l, [Jonas, Bernd, Petra, Guenter], Optionsart.Ja));
    }

    private static async Task SchlussAsync(Lauf l)
    {
        await l.SchrittAsync("Alle haben abgestimmt", async () =>   // Anna stimmt selbst am Handy ab (aufnahmen.json): Ihr Stimmzettel gehört zu ihrem Browser
        {
            await StimmenAsync(l, [Ute, "Karl Westhues", "Sophie Terhorst", "Clara Ahlers"], Optionsart.Ja);
            await StimmenAsync(l, [Lena], Optionsart.Nein);
        });
        await l.SchrittAsync("Ergebnis festgestellt, Protokoll fertig", () => l.AlsAsync(Ute, async sp =>
        {
            var d = sp.GetRequiredService<SitzungsDienst>();
            var id = Hauptversammlung(l);
            await d.AbstimmungBeendenAsync((await d.AnsichtAsync(id)).OffeneAbstimmung!.Id, new Dictionary<Guid, int>());
            foreach (var p in (await d.AnsichtAsync(id)).Punkte.Where(p => p.Stand == Punktstand.Offen && p.Art != Punktart.Wahl))
            {
                await d.PunktFuehrenAsync(p.Id, Punktstand.Behandelt, null);
            }

            await d.SchliessenAsync(id, true);
            await sp.GetRequiredService<ProtokollDienst>().FertigstellenAsync(id, null);
        }));
    }

    private static async Task StimmenAsync(Lauf l, string[] wer, Optionsart stimme)
    {
        foreach (var name in wer)
        {
            var person = name.Contains(' ') ? await l.PersonAsync(name.Split(' ')[0], name.Split(' ')[1]) : await l.PersonAsync(name);
            await l.AlsAsync(person, async sp =>
            {
                var d = sp.GetRequiredService<SitzungsDienst>();
                var offen = (await d.AnsichtAsync(Hauptversammlung(l))).OffeneAbstimmung!;
                var geraet = new CorePerfect.Stimmgeheimnis.Stimmgeraet(offen.Urne!.Schluessel);
                var unterschrift = geraet.Aufdecken(await d.StimmzettelAusgebenAsync(offen.Id, person, geraet.Verdeckt));
                await sp.GetRequiredService<StimmabgabeDienst>().EinwerfenAsync(offen.Urne.Id, geraet.Nummer, unterschrift, [offen.Optionen.Single(o => o.Art == stimme).Id]);
            });
        }
    }

    // ---- Helfer ----

    /// <summary>Kontoauszug im Format camt.053 mit erfundenen Umsätzen.</summary>
    private static byte[] Auszug(string id, long anfang, IEnumerable<(string Tag, long Cent, string Name, string Zweck, string? Iban)> umsaetze)
    {
        var liste = umsaetze.ToList();
        static string Betrag(long cent) => (Math.Abs(cent) / 100m).ToString("0.00", CultureInfo.InvariantCulture);
        static string Seite(long cent) => cent < 0 ? "DBIT" : "CRDT";
        var bis = liste.Max(u => u.Tag);
        string Saldo(string art, long cent) =>
            $"<Bal><Tp><CdOrPrtry><Cd>{art}</Cd></CdOrPrtry></Tp><Amt Ccy=\"EUR\">{Betrag(cent)}</Amt><CdtDbtInd>{Seite(cent)}</CdtDbtInd><Dt><Dt>{bis}</Dt></Dt></Bal>";
        var eintraege = string.Concat(liste.Select(u =>
        {
            var p = u.Cent > 0 ? "Dbtr" : "Cdtr";
            return $"<Ntry><Amt Ccy=\"EUR\">{Betrag(u.Cent)}</Amt><CdtDbtInd>{Seite(u.Cent)}</CdtDbtInd><Sts><Cd>BOOK</Cd></Sts><BookgDt><Dt>{u.Tag}</Dt></BookgDt><NtryDtls><TxDtls><Amt Ccy=\"EUR\">{Betrag(u.Cent)}</Amt>"
                   + $"<CdtDbtInd>{Seite(u.Cent)}</CdtDbtInd><RltdPties><{p}><Pty><Nm>{u.Name}</Nm></Pty></{p}>{(u.Iban is null ? "" : $"<{p}Acct><Id><IBAN>{u.Iban}</IBAN></Id></{p}Acct>")}</RltdPties>"
                   + $"<RmtInf><Ustrd>{u.Zweck}</Ustrd></RmtInf></TxDtls></NtryDtls></Ntry>";
        }));
        return Encoding.UTF8.GetBytes($"<Document xmlns=\"urn:iso:std:iso:20022:tech:xsd:camt.053.001.08\"><BkToCstmrStmt><Stmt><Id>{id}</Id><Acct><Id><IBAN>{Konto}</IBAN></Id></Acct>"
                                      + $"{Saldo("OPBD", anfang)}{Saldo("CLBD", anfang + liste.Sum(u => u.Cent))}{eintraege}</Stmt></BkToCstmrStmt></Document>");
    }

    private sealed class Lauf(IServiceProvider wurzel, StringBuilder log)
    {
        public ConcurrentDictionary<string, string> Ziele { get; } = wurzel.GetRequiredService<Vorfuehrziele>().Stand;

        public DateTimeOffset Jetzt => wurzel.GetRequiredService<TimeProvider>().GetUtcNow();

        public DateOnly Heute => Vereinszeit.Heute(wurzel.GetRequiredService<TimeProvider>());

        public async Task AlsAsync(string kennung, Func<IServiceProvider, Task> arbeit) => await AlsAsync(await PersonAsync(kennung), arbeit);

        /// <summary>Führt die Arbeit in einem eigenen Bereich als diese Person aus (<c>null</c> = nicht angemeldet).</summary>
        public async Task AlsAsync(Guid? person, Func<IServiceProvider, Task> arbeit)
        {
            await using var bereich = wurzel.CreateAsyncScope();
            var sp = bereich.ServiceProvider;
            var identitaet = person is { } p ? new ClaimsIdentity([new Claim(Sicherheit.Anspruch.PersonId, p.ToString())], "Vorführung") : new ClaimsIdentity();
            ((IHostEnvironmentAuthenticationStateProvider)sp.GetRequiredService<AuthenticationStateProvider>())
                .SetAuthenticationState(Task.FromResult(new AuthenticationState(new(identitaet))));
            await arbeit(sp);
        }

        public async Task SchrittAsync(string name, Func<Task> schritt)
        {
            try
            {
                await schritt();
                log.AppendLine("✓ " + name);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.AppendLine(CultureInfo.InvariantCulture, $"✗ {name}: {e.GetType().Name}: {e.Message} {e.StackTrace?.Split('\n').FirstOrDefault(z => z.Contains("Vereinswoche", StringComparison.Ordinal))?.Trim()}");
            }
        }

        public async Task<T> LesenAsync<T>(Func<Datenbank, Task<T>> abfrage)
        {
            await using var bereich = wurzel.CreateAsyncScope();
            return await abfrage(bereich.ServiceProvider.GetRequiredService<Datenbank>());
        }

        public Task<Guid> PersonAsync(string kennung) => LesenAsync(db => db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync());

        public Task<Guid> PersonAsync(string vorname, string nachname) =>
            LesenAsync(db => db.Gueltig<Personenname>(Heute).Where(n => n.Vorname == vorname && n.Nachname == nachname).Select(n => n.PersonId).SingleAsync());

        public Task<Guid> EinheitAsync(string name) => LesenAsync(db => db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Name == name).Select(e => e.EinheitId).SingleAsync());

        public Task<Guid> CupAsync() => LesenAsync(db => db.Q<Turnier>().Where(t => db.Q<Veranstaltung>().Any(v => v.Id == t.VeranstaltungId && v.Name == "Hallencup E-Jugend")).Select(t => t.Id).SingleAsync());

        /// <summary>Der regelmäßige Termin der Gruppe an diesem Tag, auch wenn er verlegt ist.</summary>
        public async Task<Terminschluessel> TerminAsync(string gruppe, DateOnly tag)
        {
            var einheit = await EinheitAsync(gruppe);
            return await LesenAsync(async db => new Terminschluessel(await db.Q<Regeltermin>().Where(r => r.EinheitId == einheit).Select(r => r.Id).FirstAsync(), tag));
        }
    }
}
