using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;

namespace VereinPerfekt.Application.Versammlungen;

/// <param name="GiltSeit">Beginn der geltenden Fassung; leer = noch keine.</param>
/// <param name="KuenftigAb">Beginn einer schon beschlossenen Fassung.</param>
/// <param name="Entwurf">Es gibt einen Entwurf (nur für den Vorstand).</param>
public sealed record Ordnungszeile(Guid Id, Ordnungsart Art, string Name, DateOnly? GiltSeit, DateOnly? KuenftigAb, bool Entwurf);

/// <param name="Von">Gilt ab; leer = Entwurf.</param>
/// <param name="Bis">Galt bis ausschließlich; leer = offen.</param>
/// <param name="BeschlossenAm">Datum des Beschlusses.</param>
/// <param name="BeschlossenVon">Gremium; leer, wenn man den Beschluss nicht sehen darf.</param>
/// <param name="EingetragenAm">Vereinsregister.</param>
public sealed record Fassungszeile(Guid Id, string Text, DateOnly? Von, DateOnly? Bis, DateOnly? BeschlossenAm, string? BeschlossenVon, DateOnly? EingetragenAm)
{
    public bool Entwurf => Von is null;

    public bool GiltAm(DateOnly tag) => Von <= tag && (Bis is null || tag < Bis);
}

/// <param name="Fassungen">Neueste zuerst, ein Entwurf ganz oben.</param>
public sealed record Ordnungsansicht(Guid Id, Ordnungsart Art, string Name, IReadOnlyList<Fassungszeile> Fassungen, Freigabe Pflegen);

/// <param name="Nr">Nummer des Abschnitts in der geltenden Fassung, ab 0.</param>
/// <param name="Auszug">Fundstelle; Treffer stehen zwischen <see cref="OrdnungsDienst.TrefferVon"/> und <see cref="OrdnungsDienst.TrefferBis"/>.</param>
public sealed record Ordnungstreffer(Guid OrdnungId, string Ordnung, int Nr, string Titel, string Auszug);

/// <summary>Satzung und Ordnungen in Fassungen (UC-1301 bis UC-1303, FA-1301, FA-1304).</summary>
public sealed class OrdnungsDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, BeschlussDienst beschluesse, VersammlungsDienst versammlungen, IPdfErzeuger pdf)
{
    public const char TrefferVon = '⟦';

    public const char TrefferBis = '⟧';

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    public Task<Freigabe> DarfPflegenAsync(CancellationToken abbruch = default) => versammlungen.DarfRegelnAendernAsync(abbruch);

    public async Task<IReadOnlyList<Ordnungszeile>> ListeAsync(CancellationToken abbruch = default)
    {
        Angemeldet();
        var pflegen = (await DarfPflegenAsync(abbruch)).Erlaubt;
        var geltungen = (await db.Q<Ordnungsgeltung>().AsNoTracking().Where(g => g.ErsetztDurchId == null && (g.GueltigBis == null || g.GueltigBis > Heute)).ToListAsync(abbruch)).ToLookup(g => g.OrdnungId);
        var entwuerfe = (await Entwuerfe().Select(f => f.OrdnungId).ToListAsync(abbruch)).ToHashSet();
        return (await db.Q<Ordnung>().AsNoTracking().ToListAsync(abbruch)).Select(o => new Ordnungszeile(o.Id, o.Art, o.Name, geltungen[o.Id].FirstOrDefault(g => g.GiltAm(Heute))?.GueltigVon,
                geltungen[o.Id].Where(g => g.GueltigVon > Heute).Min(g => (DateOnly?)g.GueltigVon), pflegen && entwuerfe.Contains(o.Id)))
            .Where(o => pflegen || o.GiltSeit is not null || o.KuenftigAb is not null).OrderBy(o => o.Art).ThenBy(o => o.Name, StringComparer.CurrentCulture).ToList();
    }

    public async Task<Ordnungsansicht> AnsichtAsync(Guid id, CancellationToken abbruch = default)
    {
        Angemeldet();
        var o = await db.Q<Ordnung>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, abbruch) ?? throw new FachlicherFehler("ORDNUNG_UNBEKANNT", "Diese Ordnung gibt es nicht.", abhilfe: new("Satzung und Ordnungen", "ordnungen"));
        var pflegen = await DarfPflegenAsync(abbruch);
        var geltungen = await db.Q<Ordnungsgeltung>().AsNoTracking().Where(g => g.OrdnungId == id && g.ErsetztDurchId == null).ToListAsync(abbruch);
        var fassungen = await db.Q<Ordnungsfassung>().AsNoTracking().Where(f => f.OrdnungId == id && f.BeendetDurchId == null).ToListAsync(abbruch);
        var sichtbar = (await beschluesse.LageAsync(abbruch: abbruch)).Beschluesse.ToDictionary(b => b.Id);
        return new(o.Id, o.Art, o.Name, fassungen.Select(f =>
            {
                var g = geltungen.Where(x => x.OrdnungsfassungId == f.Id).OrderBy(x => x.GueltigVon).ToList();
                var b = f.BeschlussId is { } x ? sichtbar.GetValueOrDefault(x) : null;
                return new Fassungszeile(f.Id, f.Text, g.FirstOrDefault()?.GueltigVon, g.LastOrDefault()?.GueltigBis, b?.Datum, b?.Einheit, f.EingetragenAm);
            }).Where(f => !f.Entwurf || pflegen.Erlaubt).OrderByDescending(f => f.Entwurf).ThenByDescending(f => f.Von).ToList(), pflegen);
    }

    public async Task<(Guid Id, NaechsteSchritte Schritte)> AnlegenAsync(Ordnungsart art, string? name, CancellationToken abbruch = default)
    {
        (await DarfPflegenAsync(abbruch)).Sicherstellen();
        var n = art == Ordnungsart.Andere ? VersammlungsDienst.Kurz(name, "Bitte einen Namen angeben") : VersammlungsDienst.Leer(name) is { } eigener ? VersammlungsDienst.Kurz(eigener, "") : Anzeige.Text(art);
        if (!Enum.IsDefined(art) || await db.Q<Ordnung>().AnyAsync(o => o.Name == n || (art == Ordnungsart.Satzung && o.Art == art), abbruch))
        {
            throw new FachlicherFehler("SCHON_VORHANDEN", $"„{n}“ gibt es schon. Legen Sie dort eine neue Fassung an.");
        }

        var o = new Ordnung { Art = art, Name = n };
        o.AngelegtVon(db.NeuerVorgang("Ordnung angelegt", ausfuehrung, zeit));
        db.Add(o);
        await db.SaveChangesAsync(abbruch);
        return (o.Id, NaechsteSchritte.Mit($"„{n}“ ist angelegt. Jetzt fehlt der Wortlaut."));
    }

    /// <summary>Entwurf anlegen oder ändern; je Ordnung gibt es höchstens einen.</summary>
    public async Task<NaechsteSchritte> EntwurfSpeichernAsync(Guid ordnungId, string text, CancellationToken abbruch = default)
    {
        (await DarfPflegenAsync(abbruch)).Sicherstellen();
        if (VersammlungsDienst.Leer(text) is not { Length: <= 200_000 } t)
        {
            throw new FachlicherFehler("WORTLAUT_FEHLT", "Bitte den Wortlaut einfügen (höchstens 200.000 Zeichen).");
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync($"Ordnung {ordnungId}", abbruch);
        await AnsichtAsync(ordnungId, abbruch);
        var vorgang = db.NeuerVorgang("Entwurf einer Ordnung gespeichert", ausfuehrung, zeit);
        if (await Entwuerfe().FirstOrDefaultAsync(f => f.OrdnungId == ordnungId, abbruch) is { } f)
        {
            f.Text = t;
            f.GeaendertVon(vorgang);
        }
        else
        {
            f = new() { OrdnungId = ordnungId, Text = t };
            f.AngelegtVon(vorgang);
            db.Add(f);
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit("Der Entwurf ist gespeichert. Mitglieder sehen ihn erst, wenn er gilt oder als Unterlage in einer Einladung steht.");
    }

    public async Task<NaechsteSchritte> EntwurfVerwerfenAsync(Guid fassungId, CancellationToken abbruch = default)
    {
        (await DarfPflegenAsync(abbruch)).Sicherstellen();
        (await EntwurfAsync(fassungId, abbruch)).BeendetVon(db.NeuerVorgang("Entwurf einer Ordnung verworfen", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Der Entwurf ist verworfen.");
    }

    /// <summary>Entwurf gilt ab einem Tag (UC-1302). Der Beschluss stammt aus der Sammlung oder wird mit Datum und Gremium nachgetragen.</summary>
    /// <param name="fassungId">Entwurf.</param>
    /// <param name="ab">Erster Tag.</param>
    /// <param name="beschlussId">Beschluss aus der Sammlung.</param>
    /// <param name="beschlossenAm">Sonst: Tag des Beschlusses.</param>
    /// <param name="beschlossenVon">Sonst: Einheit, die beschlossen hat.</param>
    /// <param name="eingetragenAm">Satzung: Eintragung im Vereinsregister.</param>
    /// <param name="nichtEingetragen">Der Verein steht nicht im Vereinsregister.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<NaechsteSchritte> InKraftSetzenAsync(Guid fassungId, DateOnly ab, Guid? beschlussId, DateOnly? beschlossenAm, Guid? beschlossenVon, DateOnly? eingetragenAm, bool nichtEingetragen, CancellationToken abbruch = default)
    {
        (await DarfPflegenAsync(abbruch)).Sicherstellen();
        var f = await EntwurfAsync(fassungId, abbruch);
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync($"Ordnung {f.OrdnungId}", abbruch);
        var o = await db.Q<Ordnung>().SingleAsync(x => x.Id == f.OrdnungId, abbruch);
        var vorgang = db.NeuerVorgang("Ordnung in Kraft gesetzt", ausfuehrung, zeit);
        DateOnly beschlossen;
        if (beschlussId is { } b)
        {
            beschlossen = (await beschluesse.LageAsync(nurGeltende: true, abbruch: abbruch)).Beschluesse.FirstOrDefault(x => x.Id == b)?.Datum ?? throw new FachlicherFehler("BESCHLUSS_FEHLT", "Diesen Beschluss gibt es nicht oder er gilt nicht mehr.");
            f.BeschlussId = b;
        }
        else if (beschlossenAm is { } am && beschlossenVon is { } einheit && am <= Heute && am.Year >= 1800
                 && await db.Gueltig<Einheitsangaben>(Heute).AnyAsync(e => e.EinheitId == einheit && (o.Art != Ordnungsart.Satzung || e.Art == Einheitsart.Verein), abbruch))
        {
            beschlossen = am;
            var neu = new Beschluss { EinheitId = einheit, Datum = am, Text = $"{o.Name}: neue Fassung beschlossen." };
            neu.AngelegtVon(vorgang);
            db.Add(neu);
            f.BeschlussId = neu.Id;
        }
        else
        {
            throw new FachlicherFehler("BESCHLUSS_FEHLT", "Bitte den Beschluss wählen oder angeben, wer wann beschlossen hat." + (o.Art == Ordnungsart.Satzung ? " Über die Satzung beschließt der Verein, nicht ein Gremium." : ""));
        }

        if (o.Art == Ordnungsart.Satzung && eingetragenAm is null && !nichtEingetragen)
        {
            throw new FachlicherFehler("REGISTER_FEHLT", "Eine Änderung der Satzung wirkt erst, wenn sie im Vereinsregister eingetragen ist. Bitte den Tag der Eintragung angeben.");
        }

        f.EingetragenAm = o.Art == Ordnungsart.Satzung && !nichtEingetragen ? eingetragenAm : null;
        if (f.EingetragenAm is { } e2 && (e2 < beschlossen || e2 > Heute))
        {
            throw new FachlicherFehler("DATUM_UNGUELTIG", "Der Tag der Eintragung liegt nach dem Beschluss und nicht in der Zukunft.");
        }

        if (ab < (f.EingetragenAm ?? beschlossen))
        {
            throw new FachlicherFehler("DATUM_UNGUELTIG", $"Die Fassung kann frühestens ab {f.EingetragenAm ?? beschlossen:dd.MM.yyyy} gelten.");
        }

        f.GeaendertVon(vorgang);
        // Ältere Fassungen lassen sich nachtragen: Sie gelten dann nur bis zur nächsten schon eingetragenen
        var bisher = await db.Q<Ordnungsgeltung>().Where(g => g.OrdnungId == o.Id && g.ErsetztDurchId == null).ToListAsync(abbruch);
        if (bisher.Any(g => g.GueltigVon == ab))
        {
            throw new FachlicherFehler("DATUM_UNGUELTIG", "An diesem Tag beginnt schon eine andere Fassung.");
        }

        db.Anwenden(Zeitachse.Setzen(bisher, new Ordnungsgeltung { OrdnungId = o.Id, OrdnungsfassungId = f.Id }, ab, bisher.Where(g => g.GueltigVon > ab).Min(g => (DateOnly?)g.GueltigVon), vorgang, Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        var schritte = new List<Folgeschritt> { new("Mitglieder informieren", "/nachrichten", o.Art != Ordnungsart.Satzung) };
        if (o.Art == Ordnungsart.Satzung)
        {
            schritte.Insert(0, new("Regeln aus der Satzung prüfen", "/verwaltung/satzungsregeln", true));
        }

        return NaechsteSchritte.Mit($"„{o.Name}“ gilt in dieser Fassung ab {ab:dd.MM.yyyy}.", [.. schritte]);
    }

    /// <summary>Tagesordnungspunkte kommender Versammlungen, zu denen ein Entwurf passt; über die Satzung nur unter einer Satzungsänderung.</summary>
    public async Task<IReadOnlyList<(Guid PunktId, string Name)>> PunkteAsync(Ordnungsart art, CancellationToken abbruch = default)
    {
        if (!(await DarfPflegenAsync(abbruch)).Erlaubt)
        {
            return [];
        }

        return (await (from p in db.Q<Tagesordnungspunkt>()
                       join v in db.Q<Versammlung>() on p.VersammlungId equals v.Id
                       join r in db.Q<Veranstaltung>() on v.VeranstaltungId equals r.Id
                       where p.BeendetDurchId == null && v.BeendetDurchId == null && v.EroeffnetDurchId == null && r.ErsterTag.AddDays(v.Tagversatz) >= Heute && p.Art == (art == Ordnungsart.Satzung ? Punktart.Satzungsaenderung : Punktart.Antrag)
                       orderby r.ErsterTag.AddDays(v.Tagversatz), p.Reihenfolge
                       select new { p.Id, p.Titel, Name = v.Bezeichnung ?? r.Name, Datum = r.ErsterTag.AddDays(v.Tagversatz) }).ToListAsync(abbruch)).Select(x => (x.Id, $"{x.Name} {x.Datum:dd.MM.yyyy}: {x.Titel}")).ToList();
    }

    /// <summary>Entwurf mit Änderungen als Unterlage zu einem Tagesordnungspunkt (Folgeschritt von UC-1301).</summary>
    public async Task<NaechsteSchritte> InVersammlungGebenAsync(Guid fassungId, Guid punktId, CancellationToken abbruch = default)
    {
        (await DarfPflegenAsync(abbruch)).Sicherstellen();
        await EntwurfAsync(fassungId, abbruch);
        var (name, inhalt) = await PdfAsync(fassungId, abbruch);
        return await versammlungen.UnterlageHinzufuegenAsync(punktId, name, inhalt, abbruch);
    }

    public async Task<(string Name, byte[] Inhalt)> PdfAsync(Guid fassungId, CancellationToken abbruch = default)
    {
        var ordnung = await db.Q<Ordnungsfassung>().Where(f => f.Id == fassungId).Select(f => (Guid?)f.OrdnungId).FirstOrDefaultAsync(abbruch) ?? throw Unbekannt();
        var a = await AnsichtAsync(ordnung, abbruch);
        var f = a.Fassungen.FirstOrDefault(x => x.Id == fassungId) ?? throw Unbekannt();
        var (absender, ort) = await Briefe.BriefkopfAsync(db, Heute, abbruch);
        var text = new List<Absatz>
        {
            new(f.Entwurf ? $"Entwurf, Stand {Heute:dd.MM.yyyy}" : $"Gilt ab {f.Von:dd.MM.yyyy}" + (f.Bis is { } bis ? $" bis {bis.AddDays(-1):dd.MM.yyyy}" : "") + (f.BeschlossenAm is { } am ? $", beschlossen am {am:dd.MM.yyyy}" : "")
                + (f.EingetragenAm is { } e ? $", eingetragen am {e:dd.MM.yyyy}" : ""), Klein: true),
        };
        if (f.Entwurf && a.Fassungen.FirstOrDefault(x => x.GiltAm(Heute)) is { } geltend)
        {
            text.Add(new("Änderungen gegenüber der geltenden Fassung", Fett: true));
            text.AddRange(Ordnungstext.Vergleichen(geltend.Text, f.Text).Where(z => z.Any(s => s.Art != Aenderungsart.Gleich)).SelectMany(z => new[]
            {
                z.Any(s => s.Art != Aenderungsart.Neu) ? new Absatz("Bisher: " + string.Join(' ', z.Where(s => s.Art != Aenderungsart.Neu).Select(s => s.Text))) : null,
                z.Any(s => s.Art != Aenderungsart.Entfallen) ? new Absatz("Neu: " + string.Join(' ', z.Where(s => s.Art != Aenderungsart.Entfallen).Select(s => s.Text))) : null,
            }).OfType<Absatz>());
            text.Add(new("\nVollständiger neuer Wortlaut", Fett: true));
        }

        foreach (var s in Ordnungstext.Abschnitte(f.Text))
        {
            text.AddRange(new[] { s.Titel.Length > 0 ? new Absatz(s.Titel, Fett: true) : null, s.Text.Length > 0 ? new Absatz(s.Text) : null }.OfType<Absatz>());
        }

        return ($"{a.Name}{(f.Entwurf ? " Entwurf" : $" {f.Von:yyyy-MM-dd}")}.pdf", pdf.Erzeugen(new Schriftstueck(absender, [], $"{ort}, {Heute:dd.MM.yyyy}", a.Name, text)));
    }

    /// <summary>Suche in den heute geltenden Fassungen nach Wortstämmen, dazu nach Wortteilen (UC-1303, FA-1304).</summary>
    public async Task<IReadOnlyList<Ordnungstreffer>> SuchenAsync(string suche, CancellationToken abbruch = default)
    {
        Angemeldet();
        if (VersammlungsDienst.Leer(suche) is not { Length: >= 2 and <= 100 } s)
        {
            return [];
        }

        var abschnitte = (await (from g in db.Gueltig<Ordnungsgeltung>(Heute)
                                 join f in db.Q<Ordnungsfassung>() on g.OrdnungsfassungId equals f.Id
                                 join o in db.Q<Ordnung>() on g.OrdnungId equals o.Id
                                 select new { o.Id, o.Name, f.Text }).ToListAsync(abbruch))
            .SelectMany(x => Ordnungstext.Abschnitte(x.Text).Select((a, nr) => (x.Id, x.Name, Nr: nr, Abschnitt: a))).ToList();
        var (titel, texte) = (abschnitte.Select(a => a.Abschnitt.Titel).ToArray(), abschnitte.Select(a => a.Abschnitt.Text).ToArray());
        var optionen = $"StartSel={TrefferVon}, StopSel={TrefferBis}, MaxWords=40, MinWords=20";
        var funde = await db.Database.SqlQuery<Fund>($"""
            SELECT t.nr::int AS "Nr", ts_headline('german', t.text, q.anfrage, {optionen}) AS "Auszug"
            FROM unnest({titel}, {texte}) WITH ORDINALITY AS t(titel, text, nr), websearch_to_tsquery('german', {s}) AS q(anfrage)
            WHERE to_tsvector('german', t.titel || ' ' || t.text) @@ q.anfrage OR strpos(lower(t.titel || ' ' || t.text), lower({s})) > 0
            ORDER BY ts_rank(to_tsvector('german', t.titel || ' ' || t.text), q.anfrage) DESC, t.nr
            LIMIT 30
            """).ToListAsync(abbruch);
        return funde.Select(f => (f, a: abschnitte[f.Nr - 1])).Select(x => new Ordnungstreffer(x.a.Id, x.a.Name, x.a.Nr, x.a.Abschnitt.Titel, x.f.Auszug)).ToList();
    }

    private sealed record Fund(int Nr, string Auszug);

    private IQueryable<Ordnungsfassung> Entwuerfe() => db.Q<Ordnungsfassung>().Where(f => f.BeendetDurchId == null && !db.Q<Ordnungsgeltung>().Any(g => g.OrdnungsfassungId == f.Id));

    private async Task<Ordnungsfassung> EntwurfAsync(Guid id, CancellationToken abbruch) =>
        await Entwuerfe().FirstOrDefaultAsync(f => f.Id == id, abbruch) ?? throw new FachlicherFehler("KEIN_ENTWURF", "Diese Fassung ist kein Entwurf mehr und lässt sich nicht ändern. Legen Sie eine neue Fassung an.");

    private static FachlicherFehler Unbekannt() => new("ORDNUNG_UNBEKANNT", "Diese Fassung gibt es nicht.", abhilfe: new("Satzung und Ordnungen", "ordnungen"));

    private void Angemeldet() => _ = ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
}
