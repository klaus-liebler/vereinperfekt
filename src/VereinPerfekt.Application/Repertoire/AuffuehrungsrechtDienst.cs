using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Ablage;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Karten;
using VereinPerfekt.Domain.Repertoire;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Repertoire;

/// <param name="Verlag">Name; eine unbekannte Organisation wird angelegt.</param>
public sealed record Rechteangaben(string? Verlag, DateOnly? Von, DateOnly? Bis, int? HoechstensVorstellungen, decimal? Abgabesatz, int? MindestbetragCent, string? Vertragsnummer, Guid? DateiId = null);

/// <param name="Gedeckt">So viele Vorstellungen fallen unter dieses Recht.</param>
public sealed record Rechtezeile(Auffuehrungsrecht Recht, string? Verlag, Rechtestand Stand, DateOnly? Seit, string? Bemerkung, int Gedeckt)
{
    /// <summary>Vertrag aus der Ablage, wenn die Person ihn dort lesen darf.</summary>
    public Dateiverweis? Vertrag { get; init; }
}

/// <param name="Pflegen">Wer die Verträge sieht, darf sie auch pflegen.</param>
/// <param name="Benoetigt">Das Werk braucht ein Recht, oder es ist eines eingetragen.</param>
/// <param name="Warnungen">In Worten, leer = alles gedeckt.</param>
public sealed record Rechteansicht(Freigabe Pflegen, bool Abrechnen, bool Benoetigt, IReadOnlyList<Rechtezeile> Rechte, IReadOnlyList<string> Warnungen)
{
    /// <summary>Dateien der Ablage, die als Vertrag zur Wahl stehen.</summary>
    public IReadOnlyList<Dateiverweis> Dateien { get; init; } = [];
}

/// <summary>Warnung zu einem Werk (FA-2712): Sie sperrt nichts.</summary>
public sealed record Rechtewarnung(Guid WerkId, string Werk, string Text);

/// <param name="Karten">Ausgegebene Karten samt Freikarten.</param>
/// <param name="Eingelassen">Am Einlass gezählt; 0, wenn dort nicht gescannt wurde.</param>
/// <param name="Zugeordnet">Ein Kartenverkauf gehört eindeutig zu dieser Vorstellung; sonst fehlen die Zahlen.</param>
public sealed record Abrechnungszeile(string Titel, DateOnly Datum, bool Zugeordnet, int Karten, int Eingelassen, long BruttoCent, long? AbgabeCent);

public sealed record Rechteabrechnung(IReadOnlyList<Abrechnungszeile> Vorstellungen, long BruttoCent, long? AbgabeCent);

/// <summary>
/// Aufführungsrechte je Werk: Bedingungen, Stand, Warnungen und Vorschlag für die Abrechnung (UC-2709, UC-2710, FA-2711 bis FA-2713). Verträge sehen und pflegen Vorstand, Geschäftsführung, Kasse und
/// wer eine Gruppe leitet; Einnahmen sehen nur die drei Erstgenannten.
/// </summary>
public sealed class AuffuehrungsrechtDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, TurnierDienst turniere, VeranstaltungsDienst veranstaltungen, AblageDienst ablage)
{
    /// <summary>So lange nach der ersten Probe erinnert „Heute“ noch an die Anfrage.</summary>
    private const int RueckblickTage = 120;

    private static readonly Rolle[] Leitende = [Rolle.Abteilungsleitung, Rolle.Uebungsleitung];

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    public async Task<Freigabe> DarfAsync(CancellationToken abbruch = default) =>
        ausfuehrung.PersonId is not { } ich ? Freigabe.Nein("NICHT_ANGEMELDET", "Bitte zuerst anmelden.")
        : (await Finanzen.Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch)).Erlaubt || await db.Gueltig<Funktion>(Heute).AnyAsync(f => f.PersonId == ich && Leitende.Contains(f.Rolle), abbruch) ? Freigabe.Ja
        : Freigabe.Nein("KEINE_VERTRAEGE", "Aufführungsverträge sehen Vorstand, Geschäftsführung, Kasse und die Leitungen der Gruppen.", "Vorstand, Leitung der Gruppe");

    // ---- Lesen ----

    /// <returns><c>null</c>, wenn die Person die Verträge nicht sehen darf.</returns>
    public async Task<Rechteansicht?> AnsichtAsync(Guid werkId, CancellationToken abbruch = default)
    {
        if (await DarfAsync(abbruch) is not { Erlaubt: true } darf)
        {
            return null;
        }

        var lage = (await LageAsync(db, [werkId], abbruch)).GetValueOrDefault(werkId) ?? throw Repertoirespeicher.Unbekannt();
        var namen = lage.Rechte.Select(r => r.Recht.OrganisationId).OfType<Guid>().ToList();
        var verlage = await db.Q<Organisation>().Where(o => namen.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Name, abbruch);
        var dateien = await ablage.ZurWahlAsync(abbruch);
        return new(darf, (await Finanzen.Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch)).Erlaubt, lage.Benoetigt,
            lage.Rechte.Select(r => new Rechtezeile(r.Recht, r.Recht.OrganisationId is { } o ? verlage.GetValueOrDefault(o) : null, r.Stand, r.Schritt?.Am, r.Schritt?.Vorgang.Grund,
                lage.Deckung.Count(d => d.RechtId == r.Recht.Id)) { Vertrag = dateien.FirstOrDefault(d => d.Id == r.Recht.DateiId) }).ToList(), Texte(lage, await FristAsync(lage, abbruch))) { Dateien = dateien };
    }

    /// <summary>Für Programm und Kartenverkauf: Werke dieser Veranstaltung, deren Aufführung nicht gedeckt ist. Leer für alle, die sie nicht leiten.</summary>
    public async Task<IReadOnlyList<Rechtewarnung>> FuerVeranstaltungAsync(Guid veranstaltungId, CancellationToken abbruch = default)
    {
        if (!(await veranstaltungen.LeitenAsync(veranstaltungId, abbruch)).Erlaubt)
        {
            return [];
        }

        var punkte = await db.Q<Programmpunkt>().Where(p => p.VeranstaltungId == veranstaltungId && p.BeendetDurchId == null).Select(p => p.Id).ToListAsync(abbruch);
        var werke = await db.Q<Programmfolge>().Where(f => punkte.Contains(f.ProgrammpunktId) && f.BeendetDurchId == null && f.WerkId != null).Select(f => f.WerkId!.Value).Distinct().ToListAsync(abbruch);
        return (await LageAsync(db, werke, abbruch)).Values.Where(l => l.Benoetigt).SelectMany(l => l.Deckung.Where(d => d.Grund is not null && punkte.Contains(d.Vorstellung.ProgrammpunktId))
            .Select(d => new Rechtewarnung(l.Werk.Id, l.Werk.Titel, $"{d.Vorstellung.Datum:dd.MM.yyyy}: {d.Grund}."))).OrderBy(w => w.Werk, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>Für den Probenplan: Stücke der Gruppe, deren Recht fehlt oder nicht reicht. Leer für alle, die die Gruppe nicht leiten.</summary>
    public async Task<IReadOnlyList<Rechtewarnung>> FuerGruppeAsync(Guid einheitId, CancellationToken abbruch = default)
    {
        if (!(await turniere.DarfEinheitLeitenAsync(einheitId, abbruch)).Erlaubt)
        {
            return [];
        }

        var werke = await db.Q<Probenabschnitt>().Where(a => a.EinheitId == einheitId && a.BeendetDurchId == null && a.WerkId != null).Select(a => a.WerkId!.Value).Distinct().ToListAsync(abbruch);
        var liste = new List<Rechtewarnung>();
        foreach (var l in (await LageAsync(db, werke, abbruch)).Values.OrderBy(l => l.Werk.Titel, StringComparer.CurrentCulture))
        {
            liste.AddRange(Texte(l, await FristAsync(l, abbruch)).Select(t => new Rechtewarnung(l.Werk.Id, l.Werk.Titel, t)));
        }

        return liste;
    }

    /// <summary>Vergangene Vorstellungen, die unter dieses Recht fallen, mit Einnahmen aus Kartenverkauf und Abendkasse und der Abgabe als Vorschlag (FA-2713).</summary>
    public async Task<Rechteabrechnung> AbrechnungAsync(Guid rechtId, CancellationToken abbruch = default)
    {
        (await Finanzen.Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        var recht = await RechtAsync(rechtId, abbruch);
        var ids = (await LageAsync(db, [recht.WerkId], abbruch))[recht.WerkId].Deckung.Where(d => d.RechtId == rechtId && d.Vorstellung.Datum <= Heute).Select(d => d.Vorstellung.ProgrammpunktId).ToList();
        var punkte = await db.Q<Programmpunkt>().AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, abbruch);
        var rahmen = punkte.Values.Select(p => p.VeranstaltungId).Distinct().ToList();
        var veranstaltungenJeId = await db.Q<Veranstaltung>().AsNoTracking().Where(v => rahmen.Contains(v.Id)).ToDictionaryAsync(v => v.Id, abbruch);
        var auffuehrungen = (await db.Q<Programmpunkt>().Where(p => rahmen.Contains(p.VeranstaltungId) && p.BeendetDurchId == null && ProgrammfolgeDienst.MitFolge.Contains(p.Art))
            .Select(p => new { p.VeranstaltungId, p.Id, p.Tagversatz }).ToListAsync(abbruch)).ToLookup(p => (p.VeranstaltungId, p.Tagversatz));
        var verkaeufe = (await db.Q<Kartenverkauf>().AsNoTracking().Where(k => rahmen.Contains(k.VeranstaltungId) && k.BeendetDurchId == null).ToListAsync(abbruch)).ToLookup(k => (k.VeranstaltungId, k.Tagversatz));
        var alle = verkaeufe.SelectMany(g => g).Select(k => k.Id).ToList();
        var karten = (await (from k in db.Q<Karte>()
                             join p in db.Q<Kartenpreis>() on k.KartenpreisId equals p.Id
                             where alle.Contains(k.KartenverkaufId) && k.BeendetDurchId == null && k.AusgestelltDurchId != null
                             group new { p.BetragCent, Drin = k.EntwertetDurchId != null } by k.KartenverkaufId into g
                             select new { g.Key, Anzahl = g.Count(), Drin = g.Count(x => x.Drin), Cent = g.Sum(x => (long)x.BetragCent) }).ToListAsync(abbruch)).ToDictionary(x => x.Key);
        var zeilen = ids.Select(id =>
        {
            var p = punkte[id];
            // Mehrere Aufführungen am selben Tag unterscheidet die Uhrzeit
            var dazu = verkaeufe[(p.VeranstaltungId, p.Tagversatz)].Where(k => auffuehrungen[(p.VeranstaltungId, p.Tagversatz)].Count() == 1 || k.Beginn == p.Beginn).ToList();
            var zahlen = dazu.Select(k => karten.GetValueOrDefault(k.Id)).Where(x => x is not null).ToList();
            var brutto = zahlen.Sum(x => x!.Cent);
            return new Abrechnungszeile(p.Titel, veranstaltungenJeId[p.VeranstaltungId].Tag(p), dazu.Count > 0, zahlen.Sum(x => x!.Anzahl), zahlen.Sum(x => x!.Drin), brutto, Rechteregeln.Abgabe(recht.Abgabesatz, recht.MindestbetragCent, brutto));
        }).OrderBy(z => z.Datum).ToList();
        return new(zeilen, zeilen.Sum(z => z.BruttoCent), zeilen.Any(z => z.AbgabeCent is null) ? null : zeilen.Sum(z => z.AbgabeCent));
    }

    // ---- Schreiben ----

    public async Task<NaechsteSchritte> SpeichernAsync(Guid? id, Guid werkId, Rechteangaben angaben, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(angaben);
        (await DarfAsync(abbruch)).Sicherstellen();
        if (angaben.Bis < angaben.Von || angaben.HoechstensVorstellungen is < 1 or > 999 || angaben.Abgabesatz is < 0 or > 100 || angaben.MindestbetragCent is < 0 or > 10_000_000 || angaben.Vertragsnummer?.Length > 100
            || angaben.Verlag?.Length > 200)
        {
            throw new FachlicherFehler("ANGABEN_UNGUELTIG", "Bitte die Angaben prüfen: Der Zeitraum endet nach seinem Anfang, der Abgabesatz liegt zwischen 0 und 100 Prozent.");
        }

        return await Repertoirespeicher.SpeichernAsync(db, ausfuehrung, zeit, id is null ? "Aufführungsrecht eingetragen" : "Aufführungsrecht geändert", async vorgang =>
        {
            var w = await db.Q<Werk>().FirstOrDefaultAsync(x => x.Id == werkId && x.BeendetDurchId == null, abbruch) ?? throw Repertoirespeicher.Unbekannt();
            var r = id is { } i ? await db.Q<Auffuehrungsrecht>().FirstOrDefaultAsync(x => x.Id == i && x.WerkId == werkId && x.BeendetDurchId == null, abbruch) ?? throw Repertoirespeicher.Unbekannt()
                : new Auffuehrungsrecht { WerkId = w.Id };
            // Eine Datei, die man nicht lesen darf, lässt sich nicht verknüpfen; die Verknüpfung eines anderen bleibt aber stehen
            if (angaben.DateiId is { } datei && datei != r.DateiId && (await ablage.ZurWahlAsync(abbruch)).All(d => d.Id != datei))
            {
                throw new FachlicherFehler("DATEI_UNBEKANNT", "Diese Datei gibt es in Ihrer Ablage nicht (mehr).");
            }

            r.DateiId = angaben.DateiId;
            var verlag = string.IsNullOrWhiteSpace(angaben.Verlag) ? null : (Guid?)(await OrganisationsDienst.FindenOderAnlegenAsync(db, angaben.Verlag.Trim(), vorgang.Value, abbruch)).Id;
            (r.OrganisationId, r.Von, r.Bis, r.HoechstensVorstellungen) = (verlag, angaben.Von, angaben.Bis, angaben.HoechstensVorstellungen);
            (r.Abgabesatz, r.MindestbetragCent, r.Vertragsnummer) = (angaben.Abgabesatz, angaben.MindestbetragCent, string.IsNullOrWhiteSpace(angaben.Vertragsnummer) ? null : angaben.Vertragsnummer.Trim());
            if (id is null)
            {
                Repertoirespeicher.Anlegen(db, r, vorgang.Value);
            }
            else
            {
                r.GeaendertVon(vorgang.Value);
            }

            return r.DateiId is null ? NaechsteSchritte.Mit("Das Aufführungsrecht ist gespeichert.", new Folgeschritt("Vertrag in der Ablage ablegen", "/ablage", false)) : NaechsteSchritte.Mit("Das Aufführungsrecht ist gespeichert.");
        }, abbruch);
    }

    /// <param name="am">Tag der Anfrage, des Vertrags usw.</param>
    public async Task<NaechsteSchritte> SchrittAsync(Guid id, Rechtestand nach, DateOnly am, string? bemerkung, CancellationToken abbruch = default)
    {
        (await DarfAsync(abbruch)).Sicherstellen();
        if (am > Heute)
        {
            throw new FachlicherFehler("TAG_UNGUELTIG", "Der Tag darf nicht in der Zukunft liegen.");
        }

        return await Repertoirespeicher.SpeichernAsync(db, ausfuehrung, zeit, "Stand des Aufführungsrechts geändert", async vorgang =>
        {
            var r = await RechtAsync(id, abbruch);
            var stand = (await SchritteAsync(db, [id], abbruch)).GetValueOrDefault(id)?.Nach ?? Rechtestand.Benoetigt;
            if (!Rechteregeln.Naechste(stand).Contains(nach))
            {
                throw new FachlicherFehler("SCHRITT_UNGUELTIG", $"Das Recht ist {Anzeige.Text(stand)}; daraus wird nicht direkt „{Anzeige.Text(nach)}“.");
            }

            var s = new Rechteschritt { AuffuehrungsrechtId = id, Nach = nach, Am = am };
            s.Durch(vorgang.Value);
            db.Add(s);
            var schritt = nach switch
            {
                Rechtestand.Erteilt => new Folgeschritt("Vertrag in der Ablage ablegen", "/ablage", true),
                Rechtestand.Abgerechnet => new Folgeschritt("Rechnung des Verlags buchen", "/finanzen/buchungen", true),
                _ => new Folgeschritt("Zum Werk", WerkDienst.Seite(r.WerkId), true),
            };
            return NaechsteSchritte.Mit($"Aufführungsrecht: {Anzeige.Text(nach)}.", schritt);
        }, abbruch, string.IsNullOrWhiteSpace(bemerkung) ? null : bemerkung.Trim());
    }

    public async Task<NaechsteSchritte> EntfernenAsync(Guid id, CancellationToken abbruch = default)
    {
        (await DarfAsync(abbruch)).Sicherstellen();
        return await Repertoirespeicher.SpeichernAsync(db, ausfuehrung, zeit, "Aufführungsrecht entfernt", async vorgang =>
        {
            var r = await RechtAsync(id, abbruch);
            r.BeendetVon(vorgang.Value);
            return NaechsteSchritte.Mit("Das Aufführungsrecht ist entfernt.", new Folgeschritt("Zum Werk", WerkDienst.Seite(r.WerkId), true));
        }, abbruch);
    }

    // ---- Heute ----

    /// <summary>Stücke im Probenplan der eigenen Gruppen, deren Recht noch nicht angefragt ist, ab zwei Wochen vor der Frist.</summary>
    internal static async Task<IReadOnlyList<Termine.ZuTun>> ZuTunAsync(Datenbank db, Guid person, DateOnly heute, CancellationToken abbruch)
    {
        var gruppen = db.Gueltig<Funktion>(heute).Where(f => f.PersonId == person && Leitende.Contains(f.Rolle)).Select(f => f.EinheitId);
        var werke = await db.Q<Probenabschnitt>().Where(a => gruppen.Contains(a.EinheitId) && a.BeendetDurchId == null && a.WerkId != null).Select(a => a.WerkId!.Value).Distinct().ToListAsync(abbruch);
        var offen = (await LageAsync(db, werke, abbruch)).Values.Where(l => l.Benoetigt && l.ErsteProbe >= heute.AddDays(-RueckblickTage) && l.Rechte.All(r => r.Stand == Rechtestand.Benoetigt)).ToList();
        if (offen.Count == 0)
        {
            return [];
        }

        var plan = await MeldefristDienst.PlanAsync(db, heute, abbruch);
        return offen.Select(l => (l.Werk, Frist: plan.Tag(Meldeart.Auffuehrungsrecht, l.ErsteProbe!.Value))).Where(x => x.Frist <= heute.AddDays(Aufgabenregeln.VorlaufTage)).OrderBy(x => x.Frist)
            .Select(x => new Termine.ZuTun($"{Anzeige.Text(Meldeart.Auffuehrungsrecht)}: {x.Werk.Titel}, {(x.Frist < heute ? $"überfällig seit {x.Frist:dd.MM.}" : $"bis {x.Frist:dd.MM.}")}", $"repertoire/{x.Werk.Id}#rechte")).ToList();
    }

    // ---- Helfer ----

    private sealed record Lage(Werk Werk, bool Benoetigt, IReadOnlyList<(Auffuehrungsrecht Recht, Rechtestand Stand, Rechteschritt? Schritt)> Rechte, IReadOnlyList<Deckung> Deckung, DateOnly? ErsteProbe);

    private async Task<Auffuehrungsrecht> RechtAsync(Guid id, CancellationToken abbruch) =>
        await db.Q<Auffuehrungsrecht>().FirstOrDefaultAsync(r => r.Id == id && r.BeendetDurchId == null, abbruch) ?? throw Repertoirespeicher.Unbekannt();

    private static async Task<Dictionary<Guid, Rechteschritt>> SchritteAsync(Datenbank db, IReadOnlyCollection<Guid> rechte, CancellationToken abbruch) =>
        (await db.Q<Rechteschritt>().AsNoTracking().Include(s => s.Vorgang).Where(s => rechte.Contains(s.AuffuehrungsrechtId)).ToListAsync(abbruch))
        .GroupBy(s => s.AuffuehrungsrechtId).ToDictionary(g => g.Key, g => g.OrderBy(s => s.Vorgang.Zeitpunkt).ThenBy(s => s.Id).Last());

    private static async Task<Dictionary<Guid, Lage>> LageAsync(Datenbank db, IReadOnlyCollection<Guid> werke, CancellationToken abbruch)
    {
        if (werke.Count == 0)
        {
            return [];
        }

        var rechte = await db.Q<Auffuehrungsrecht>().AsNoTracking().Where(r => werke.Contains(r.WerkId) && r.BeendetDurchId == null).OrderBy(r => r.Id).ToListAsync(abbruch);
        var schritte = await SchritteAsync(db, rechte.Select(r => r.Id).ToList(), abbruch);
        var vorstellungen = (await (from f in db.Q<Programmfolge>()
                                    join p in db.Q<Programmpunkt>() on f.ProgrammpunktId equals p.Id
                                    join v in db.Q<Veranstaltung>() on p.VeranstaltungId equals v.Id
                                    where f.WerkId != null && werke.Contains(f.WerkId.Value) && f.BeendetDurchId == null && p.BeendetDurchId == null && v.BeendetDurchId == null
                                    select new { f.WerkId, p.Id, Datum = v.ErsterTag.AddDays(p.Tagversatz), Beginn = p.Beginn ?? v.Beginn }).Distinct().ToListAsync(abbruch)).ToLookup(x => x.WerkId!.Value, x => new Vorstellung(x.Id, x.Datum, x.Beginn));
        var proben = (await (from t in db.Q<Terminabschnitt>()
                             join a in db.Q<Probenabschnitt>() on t.ProbenabschnittId equals a.Id
                             join g in db.Q<Gruppentermin>() on t.GruppenterminId equals g.Id
                             where a.WerkId != null && werke.Contains(a.WerkId.Value) && t.BeendetDurchId == null && a.BeendetDurchId == null && g.BeendetDurchId == null
                             group g.NeuesDatum ?? g.Datum by a.WerkId!.Value into x
                             select new { x.Key, Erste = x.Min() }).ToListAsync(abbruch)).ToDictionary(x => x.Key, x => x.Erste);
        return (await db.Q<Werk>().AsNoTracking().Where(w => werke.Contains(w.Id)).ToListAsync(abbruch)).ToDictionary(w => w.Id, w =>
        {
            var eigene = rechte.Where(r => r.WerkId == w.Id).Select(r => (Recht: r, Stand: schritte.GetValueOrDefault(r.Id)?.Nach ?? Rechtestand.Benoetigt, Schritt: schritte.GetValueOrDefault(r.Id))).ToList();
            return new Lage(w, Rechteregeln.Benoetigt(w, eigene.Count > 0), eigene, Rechteregeln.Decken(eigene.Select(r => (r.Recht, r.Stand)).ToList(), vorstellungen[w.Id]),
                proben.TryGetValue(w.Id, out var erste) ? erste : null);
        });
    }

    private async Task<DateOnly?> FristAsync(Lage l, CancellationToken abbruch) =>
        l.Benoetigt && l.ErsteProbe is { } probe ? (await MeldefristDienst.PlanAsync(db, Heute, abbruch)).Tag(Meldeart.Auffuehrungsrecht, probe) : null;

    /// <summary>Was fehlt, für kommende Vorstellungen und Proben. Vergangenes warnt nicht mehr.</summary>
    private List<string> Texte(Lage l, DateOnly? frist)
    {
        if (!l.Benoetigt)
        {
            return [];
        }

        if (!l.Rechte.Any(r => Rechteregeln.Gilt(r.Stand)))
        {
            return [l.Rechte.Any(r => r.Stand == Rechtestand.Angefragt) ? "Das Aufführungsrecht ist angefragt, aber noch nicht erteilt."
                : (l.Rechte.Any(r => r.Stand == Rechtestand.Abgelehnt) ? "Das Aufführungsrecht ist abgelehnt." : "Es gibt noch kein Aufführungsrecht.")
                    + (frist is { } f ? $" Die Anfrage an den Verlag {(f < Heute ? "war" : "ist")} bis {f:dd.MM.yyyy} fällig." : "")];
        }

        return l.Deckung.Where(d => d.Grund is not null && d.Vorstellung.Datum >= Heute).Select(d => $"Die Vorstellung am {d.Vorstellung.Datum:dd.MM.yyyy} ist nicht gedeckt: {d.Grund}.").ToList();
    }
}
