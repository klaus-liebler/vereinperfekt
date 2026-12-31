using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Domain.Auswaerts;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Termine;

/// <summary>Stand gegenüber dem Veranstalter für die Leitung.</summary>
/// <param name="Lage">Leer = nie anders als fest geführt.</param>
/// <param name="Gefragt">Es ging schon eine Anfrage oder Einladung hinaus.</param>
/// <param name="Zugesagt">Zusagen, bei der Vorabanfrage „ich könnte“.</param>
/// <param name="Kader">Je gefragte Mannschaft, nur bei Spielen.</param>
/// <param name="Vorabanfrage">Ob sich der Termin (noch) als Vorabanfrage führen lässt.</param>
/// <param name="Antwortfrist">Vorschlag für neue Einladungen.</param>
public sealed record Vorabansicht(Guid VeranstaltungId, string Titel, DateOnly Datum, TimeOnly? Beginn, Terminlage? Lage, bool Beendet, bool Gefragt, int Zugesagt, int Offen, int Abgesagt, IReadOnlyList<(string Gruppe, Kaderlage Lage)> Kader,
    Freigabe Vorabanfrage, DateOnly Antwortfrist)
{
    public bool Angefragt => Lage?.Stand == Terminzusage.Angefragt && !Beendet;
}

/// <summary>Vorabanfrage und fester Termin (UC-715, FA-725, FA-726): erst fragen, wer könnte, dann dem Veranstalter zusagen oder ablehnen.</summary>
public sealed partial class ZusagenDienst
{
    private VeranstaltungsDienst Rahmen => new(db, ausfuehrung, zeit, turniere, postausgang);

    /// <summary>Für die Leitung der Veranstaltung; für alle anderen leer.</summary>
    public async Task<Vorabansicht?> VorabansichtAsync(Guid veranstaltungId, CancellationToken abbruch = default)
    {
        var v = await db.Q<Veranstaltung>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == veranstaltungId, abbruch) ?? throw Terminplanlader.NichtGefunden();
        if (!(await Rahmen.LeitenAsync(v, abbruch)).Erlaubt)
        {
            return null;
        }

        var lage = (await Terminstaende.LadenAsync(db, [v.Id], abbruch)).GetValueOrDefault(v.Id);
        var ziele = await ZieleAsync(v, abbruch);
        var staende = await StaendeAsync(ziele, abbruch);
        var kader = new List<(string, Kaderlage)>();
        foreach (var (z, s) in staende)
        {
            if (await Besetzungspruefung.KaderAsync(db, Heute, z, s, abbruch) is { } k)
            {
                kader.Add((z.Gruppe, k));
            }
        }

        // Wer in zwei Programmpunkten mitwirkt, zählt einmal: mit einer Absage irgendwo als Absage
        var je = staende.SelectMany(x => x.Stand.Personen.Select(p => (Person: p, Stand: x.Stand.Kommt(p)))).GroupBy(x => x.Person).Select(g => g.Max(x => x.Stand)).ToList();
        return new(v.Id, v.Name, v.ErsterTag, v.Beginn, lage, v.Beendet, staende.Any(x => x.Stand.Einladung is not null || x.Stand.Aushilfeneinladungen.Count > 0), je.Count(s => s == CorePerfect.Ressourcen.Zusagestand.Kommt),
            je.Count(s => s == CorePerfect.Ressourcen.Zusagestand.Offen), je.Count(s => s == CorePerfect.Ressourcen.Zusagestand.Abgesagt), kader, Fuehrbar(v, lage, ziele, staende),
            Einladungsregeln.Antwortfrist(Heute, v.ErsterTag, lage?.Stand == Terminzusage.Angefragt ? lage.EntscheidungBis : null));
    }

    private Freigabe Fuehrbar(Veranstaltung v, Terminlage? lage, IReadOnlyCollection<Einladungsziel> ziele, IReadOnlyCollection<(Einladungsziel, Zusagestaende Stand)> staende) =>
        v.Beendet || v.LetzterTag < Heute ? Freigabe.Nein("VORBEI", "Diese Veranstaltung ist vorbei oder abgesagt.")
        : ziele.Count == 0 ? Freigabe.Nein("NICHTS_ZU_FRAGEN", "Bitte zuerst eine Aufführung ins Programm nehmen.")
        : lage?.Stand == Terminzusage.Zugesagt || (lage is null && staende.Any(x => x.Stand.Einladung is not null || x.Stand.Aushilfeneinladungen.Count > 0))
            ? Freigabe.Nein("SCHON_FEST", "Die Mitglieder wissen schon, dass der Termin feststeht. Er wird nicht wieder zur Vorabanfrage.") : Freigabe.Ja;

    /// <summary>Führt die Veranstaltung als Vorabanfrage oder verschiebt den Tag der Entscheidung.</summary>
    public async Task<NaechsteSchritte> AnfragenAsync(Guid veranstaltungId, DateOnly entscheidungBis, CancellationToken abbruch = default) => await UnterSperreAsync(async () =>
    {
        var v = await ZumLeitenAsync(veranstaltungId, abbruch);
        var ziele = await ZieleAsync(v, abbruch);
        Fuehrbar(v, (await Terminstaende.LadenAsync(db, [v.Id], abbruch)).GetValueOrDefault(v.Id), ziele, await StaendeAsync(ziele, abbruch)).Sicherstellen();
        EntscheidungPruefen(entscheidungBis, v.ErsterTag, Heute);
        StandSetzen(db, v.Id, Terminzusage.Angefragt, entscheidungBis, db.NeuerVorgang("Als Vorabanfrage geführt", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"„{v.Name}“ ist eine Vorabanfrage; Sie entscheiden bis zum {entscheidungBis:dd.MM.yyyy}.");
    }, abbruch);

    internal static void EntscheidungPruefen(DateOnly entscheidungBis, DateOnly termin, DateOnly heute)
    {
        if (entscheidungBis < heute || entscheidungBis > termin)
        {
            throw new FachlicherFehler("ENTSCHEIDUNGSFRIST", "Bitte angeben, bis wann der Verein entscheidet: ab heute und nicht nach dem Termin.");
        }
    }

    internal static void StandSetzen(Datenbank db, Guid veranstaltungId, Terminzusage stand, DateOnly? entscheidungBis, Vorgang vorgang)
    {
        var s = new Terminstand { VeranstaltungId = veranstaltungId, Stand = stand, EntscheidungBis = entscheidungBis };
        s.Durch(vorgang);
        db.Add(s);
    }

    /// <summary>
    /// Der Verein hat dem Veranstalter zugesagt (FA-726): „Ich könnte“ gilt als Zusage und bekommt Bescheid, wer abgesagt hat, bleibt in Ruhe, wer offen ist, bekommt die Einladung.
    /// Hat der Veranstalter Tag oder Beginn geändert, gelten die alten Antworten nicht mehr und alle werden neu gefragt.
    /// </summary>
    public async Task<NaechsteSchritte> VeranstalterZusagenAsync(Guid veranstaltungId, DateOnly antwortBis, string? text = null, DateOnly? datum = null, TimeOnly? beginn = null, CancellationToken abbruch = default)
    {
        var worte = text?.ReplaceLineEndings("\n").Trim() ?? string.Empty;
        if (worte.Length > 2000)
        {
            throw new FachlicherFehler("EINGABE_UNGUELTIG", "Der Text hat höchstens 2.000 Zeichen.");
        }

        return await UnterSperreAsync(async () =>
        {
            var v = await AngefragtAsync(veranstaltungId, abbruch);
            var neu = (datum is { } d && d != v.ErsterTag) || (beginn is { } b && b != v.Beginn);
            if ((datum ?? v.ErsterTag) < Heute)
            {
                throw new FachlicherFehler("VERGANGEN", "Der Termin liegt in der Vergangenheit.");
            }

            if (antwortBis < Heute || antwortBis > (datum ?? v.ErsterTag))
            {
                throw new FachlicherFehler("ANTWORTFRIST", "Um Antwort bitten können Sie ab heute bis zum Tag des Termins.");
            }

            var vorgang = db.NeuerVorgang("Veranstalter zugesagt", ausfuehrung, zeit);
            if (neu)
            {
                (v.ErsterTag, v.Beginn) = (datum ?? v.ErsterTag, beginn ?? v.Beginn);
                v.GeaendertVon(vorgang);
            }

            StandSetzen(db, v.Id, Terminzusage.Zugesagt, null, vorgang);
            await db.SaveChangesAsync(abbruch);   // die Nachrichten sollen den neuen Stand und Tag zeigen
            var (zugesagt, offen) = (new List<(Einladung, Einladungsziel, IReadOnlySet<Guid>)>(), new List<(Einladung, Einladungsziel, IReadOnlySet<Guid>)>());
            foreach (var (z, s) in await StaendeAsync(await ZieleAsync(v, abbruch), abbruch))
            {
                foreach (var alt in s.Aushilfeneinladungen.Append(s.Einladung).OfType<Einladung>())
                {
                    var e = new Einladung { EinheitId = alt.EinheitId, PersonId = alt.PersonId, BesetzungspostenId = alt.BesetzungspostenId, AntwortBis = antwortBis, Text = worte, AntwortenGelten = !neu }.Zu(z);
                    e.Durch(vorgang);
                    db.Add(e);
                    var um = alt.PersonId is { } aushilfe ? new HashSet<Guid> { aushilfe } : s.Personen.Where(p => !s.Aushilfen.ContainsKey(p)).ToHashSet();
                    if (neu && alt.PersonId is { } einzeln && s.Antworten.GetValueOrDefault(einzeln)?.Antwort is not null)
                    {
                        OeffnenFuer(z, einzeln, vorgang);   // für die Gruppe erledigt das die neue Einladung
                    }

                    zugesagt.Add((e, z, um.Where(p => !neu && s.Antworten.GetValueOrDefault(p)?.Antwort == Antwort.Zusage).ToHashSet()));
                    offen.Add((e, z, um.Where(p => neu || s.Antworten.GetValueOrDefault(p)?.Antwort is null).ToHashSet()));
                }
            }

            var (dabei, nicht1) = await Post.SendenAsync(vorgang, zugesagt, Einladungsanlass.Fest, abbruch);
            var (gefragt, nicht2) = await Post.SendenAsync(vorgang, offen, Einladungsanlass.Einladung, abbruch);
            await db.SaveChangesAsync(abbruch);
            var wer = zugesagt.Count == 0 ? "Eingeladen ist noch niemand."
                : neu ? $"Tag oder Uhrzeit sind neu, deshalb sind alle neu gefragt. {Bekommen(gefragt)}" : $"Wer könnte, ist dabei und bekommt Bescheid ({dabei}); wer noch nicht geantwortet hat, bekommt die Einladung ({gefragt}).";
            return NaechsteSchritte.Mit($"„{v.Name}“ ist ein fester Termin. {wer}{await NichtErreichbarAsync(nicht1.Union(nicht2).ToHashSet(), abbruch)} Haben Sie dem Veranstalter schon geantwortet?");
        }, abbruch);
    }

    /// <summary>
    /// Der Verein nimmt nicht teil (FA-726): Der Termin endet, alle Gefragten außer denen, die schon abgesagt hatten, bekommen Bescheid, auf beiden Wegen. Geht auch, wenn schon zugesagt war.
    /// </summary>
    public async Task<NaechsteSchritte> NichtTeilnehmenAsync(Guid veranstaltungId, string? grund = null, CancellationToken abbruch = default)
    {
        var worte = grund?.ReplaceLineEndings("\n").Trim() ?? string.Empty;
        if (worte.Length > 1000)
        {
            throw new FachlicherFehler("EINGABE_UNGUELTIG", "Der Grund hat höchstens 1.000 Zeichen.");
        }

        return await UnterSperreAsync(async () =>
        {
            var v = await ZumLeitenAsync(veranstaltungId, abbruch);
            var angefragt = (await Terminstaende.LadenAsync(db, [v.Id], abbruch)).GetValueOrDefault(v.Id)?.Stand == Terminzusage.Angefragt;
            if (!angefragt && !await db.Q<Auswaertsteilnahme>().AnyAsync(a => a.VeranstaltungId == v.Id, abbruch))
            {
                throw new FachlicherFehler("KEINE_ANFRAGE", "Eine eigene Veranstaltung sagen Sie auf ihrer Seite ab.");
            }

            (await Rahmen.AbsagenDarfAsync(v, abbruch)).Sicherstellen();
            var staende = await StaendeAsync(await ZieleAsync(v, abbruch), abbruch);
            var vorgang = db.NeuerVorgang(angefragt ? "Vorabanfrage abgelehnt" : "Teilnahme abgesagt", ausfuehrung, zeit, worte.Length > 0 ? worte : null);
            v.BeendetVon(vorgang);
            var angebote = await db.Q<Fahrangebot>().Where(x => x.VeranstaltungId == v.Id && x.BeendetDurchId == null).ToListAsync(abbruch);
            var gesuche = await db.Q<Mitfahrgesuch>().Where(x => x.VeranstaltungId == v.Id && x.BeendetDurchId == null).ToListAsync(abbruch);
            var ids = gesuche.ConvertAll(g => g.Id);
            foreach (var x in (await db.Q<Mitfahrt>().Where(m => ids.Contains(m.MitfahrgesuchId) && m.BeendetDurchId == null).ToListAsync(abbruch)).Cast<BeendbarerArbeitsdatensatz>().Concat(angebote).Concat(gesuche))
            {
                x.BeendetVon(vorgang);
            }

            var (betreff, satz) = ($"Wir nehmen nicht teil: {v.Name}", $"wir nehmen nicht teil: {v.Name} {v.ImSatz()}.{(worte.Length > 0 ? $"\n\n{worte}" : "")}");
            var um = staende.SelectMany(x => x.Stand.Personen.Where(p => (x.Stand.Einladung is not null || x.Stand.Aushilfen.ContainsKey(p) || x.Stand.Antworten.ContainsKey(p)) && x.Stand.Antworten.GetValueOrDefault(p)?.Antwort != Antwort.Absage)).ToHashSet();
            var paare = await Einladungspost.EmpfaengerAsync(db, Heute, um, staende.SelectMany(x => x.Stand.Aushilfen.Keys).ToHashSet(), abbruch);
            var an = paare.Select(p => p.Empfaenger).Distinct().ToList();
            var erreicht = (await postausgang.PushEinstellenAsync(vorgang, an, "Wir nehmen nicht teil", $"{v.Name}, {v.ErsterTag:dd.MM.}. Der Termin entfällt.", "/", Einladungsanlass.Abgelehnt, abbruch)).ToHashSet();
            foreach (var (person, mail) in await postausgang.MailadressenAsync(an, abbruch))
            {
                postausgang.Einstellen(vorgang, person, Zustellweg.Mail, mail, betreff, $"Guten Tag,\n\n{satz}\n\nDer Termin entfällt, Sie brauchen nichts weiter zu tun.", Einladungsanlass.Abgelehnt);
                erreicht.Add(person);
            }

            // Wo schon Karten oder Schichten dranhängen, erfahren auch diese Personen davon
            await SchichtDienst.AlleHelferAsync(db, postausgang, vorgang, Heute, v, betreff, $"{satz} Ihre Schicht entfällt.", abbruch);
            await db.SaveChangesAsync(abbruch);
            return NaechsteSchritte.Mit($"„{v.Name}“ ist beendet: Wir nehmen nicht teil. {(um.Count == 0 ? "Gefragt war noch niemand." : Bekommen(erreicht.Count))} {(angefragt ? "Haben Sie dem Veranstalter schon geantwortet?" : "Bitte auch dem Veranstalter absagen.")}");
        }, abbruch);
    }

    /// <summary>Am Tag der Entscheidung und danach steht auf der Startseite der Leitung, dass der Veranstalter auf eine Antwort wartet.</summary>
    internal static async Task<IReadOnlyList<ZuTun>> ZuTunAsync(Datenbank db, Guid ich, DateOnly heute, CancellationToken abbruch)
    {
        var geleitet = db.Gueltig<Funktion>(heute).Where(f => f.PersonId == ich && f.Rolle == Rolle.Uebungsleitung).Select(f => f.EinheitId);
        var alle = await db.Q<Veranstaltung>().AsNoTracking().Where(v => v.BeendetDurchId == null && v.LetzterTag >= heute && db.Q<Terminstand>().Any(s => s.VeranstaltungId == v.Id)
            && (geleitet.Contains(v.EinheitId) || db.Q<Veranstaltungsleitung>().Any(l => l.VeranstaltungId == v.Id && l.PersonId == ich && l.BeendetDurchId == null))).ToListAsync(abbruch);
        var lagen = await Terminstaende.LadenAsync(db, alle.ConvertAll(v => v.Id), abbruch);
        var ergebnis = new List<ZuTun>();
        foreach (var v in alle.Where(v => lagen[v.Id] is { Stand: Terminzusage.Angefragt } l && l.EntscheidungBis <= heute).OrderBy(v => lagen[v.Id].EntscheidungBis))
        {
            var teilnahme = await db.Q<Auswaertsteilnahme>().Where(a => a.VeranstaltungId == v.Id).Select(a => (Guid?)a.Id).FirstOrDefaultAsync(abbruch);
            var kader = teilnahme is { } a && (await Einladungsziele.SpieleAsync(db, heute, [a], abbruch)).FirstOrDefault() is { } z ? await Besetzungspruefung.KaderAsync(db, heute, z, abbruch) : null;
            ergebnis.Add(new($"Dem Veranstalter antworten: {v.Name} am {v.ErsterTag:dd.MM.}{(kader is null ? "" : $" ({kader.Text(true)})")}", teilnahme is { } t ? $"auswaerts/{t}" : $"veranstaltungen/{v.Id}"));
        }

        return ergebnis;
    }

    /// <summary>Auch fremde Veranstaltungen, an denen der Verein teilnimmt; die Veranstaltungsseiten kennen nur eigene.</summary>
    private async Task<Veranstaltung> ZumLeitenAsync(Guid id, CancellationToken abbruch)
    {
        var v = await db.Q<Veranstaltung>().FirstOrDefaultAsync(x => x.Id == id, abbruch) ?? throw Terminplanlader.NichtGefunden();
        (await Rahmen.LeitenAsync(v, abbruch)).Sicherstellen();
        return v.Beendet ? throw new FachlicherFehler("ABGESAGT", "Dieser Termin ist schon beendet.") : v;
    }

    private async Task<Veranstaltung> AngefragtAsync(Guid veranstaltungId, CancellationToken abbruch)
    {
        var v = await ZumLeitenAsync(veranstaltungId, abbruch);
        return (await Terminstaende.LadenAsync(db, [v.Id], abbruch)).GetValueOrDefault(v.Id)?.Stand == Terminzusage.Angefragt ? v
            : throw new FachlicherFehler("KEINE_ANFRAGE", "Dieser Termin steht schon fest.");
    }

    /// <summary>Die Antwort gilt nicht mehr, die Frage ist wieder offen.</summary>
    private void OeffnenFuer(Einladungsziel z, Guid person, Vorgang vorgang)
    {
        var r = new Rueckmeldung { PersonId = person }.Zu(z);
        r.Durch(vorgang);
        db.Add(r);
    }

    /// <summary>Alles in dieser Veranstaltung, wozu man Gruppen fragen kann: das Auswärtsturnier selbst oder ihre Aufführungen, je beteiligter Gruppe.</summary>
    private async Task<List<Einladungsziel>> ZieleAsync(Veranstaltung v, CancellationToken abbruch)
    {
        var teilnahmen = await db.Q<Auswaertsteilnahme>().Where(a => a.VeranstaltungId == v.Id).Select(a => a.Id).ToListAsync(abbruch);
        var punkte = await db.Q<Programmpunkt>().Where(p => p.VeranstaltungId == v.Id && p.BeendetDurchId == null && Einladungsziele.Auffuehrungsarten.Contains(p.Art)).Select(p => p.Id).ToListAsync(abbruch);
        var gruppen = (await db.Q<Einladung>().Where(e => e.ProgrammpunktId != null && punkte.Contains(e.ProgrammpunktId.Value)).Select(e => new { Punkt = e.ProgrammpunktId!.Value,
                Einheit = e.EinheitId ?? db.Q<Besetzungsposten>().Where(p => p.Id == e.BesetzungspostenId).Select(p => (Guid?)p.EinheitId).First() }).ToListAsync(abbruch))
            .Select(x => (x.Punkt, x.Einheit!.Value)).Concat(punkte.Select(p => (p, v.EinheitId))).Distinct().ToList();
        return [.. await Einladungsziele.SpieleAsync(db, Heute, teilnahmen, abbruch), .. await Einladungsziele.AuffuehrungenAsync(db, Heute, gruppen, abbruch)];
    }

    /// <summary>Stand je Ziel; Gruppen, die nie gefragt wurden, fehlen, außer beim Auswärtsturnier, wo auch ohne Einladung geantwortet werden kann.</summary>
    private async Task<List<(Einladungsziel Ziel, Zusagestaende Stand)>> StaendeAsync(IReadOnlyList<Einladungsziel> ziele, CancellationToken abbruch)
    {
        var ergebnis = new List<(Einladungsziel, Zusagestaende)>();
        foreach (var gruppe in ziele.GroupBy(z => z.EinheitId))
        {
            var stand = await Besetzungspruefung.StandAsync(db, Heute, gruppe.ToList(), abbruch);
            ergebnis.AddRange(gruppe.Select(z => (z, stand[z.Schluesseltext])).Where(x => x.z.Spiel || x.Item2.Einladung is not null || x.Item2.Aushilfeneinladungen.Count > 0));
        }

        return ergebnis;
    }
}
