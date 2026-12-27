using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Repertoire;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Repertoire;

/// <param name="Stand">Letzter Vermerk; ohne Vermerk offen.</param>
/// <param name="Ueberfaellig">Offen, und die Frist ist vorbei.</param>
public sealed record Meldungszeile(Meldeart Art, DateOnly Frist, Meldestand Stand, DateOnly? Am, string? Kennung, bool Ueberfaellig);

/// <summary>Gespielter Titel mit den Angaben, nach denen die GEMA fragt.</summary>
public sealed record Musiktitel(Guid WerkId, string Titel, string? Untertitel, string? Komposition, string? Bearbeitung, string? Text, string? Verlag, string? Verlagsnummer, int? DauerSekunden, string? Iswc,
    string? GemaWerknummer, string? Ensemble, bool Zugabe, IReadOnlyList<string> Fehlt);

/// <param name="Betrifft">Konzert oder Aufführung mit Musik; sonst gibt es nichts zu melden.</param>
/// <param name="Bestaetigt">Es steht fest, was gespielt wurde.</param>
/// <param name="Titel">Bestätigte Musikstücke; vorher das geplante Programm, damit Lücken früh auffallen.</param>
public sealed record Musikfolgenansicht(bool Betrifft, bool Bestaetigt, IReadOnlyList<Meldungszeile> Meldungen, IReadOnlyList<Musiktitel> Titel);

/// <param name="Mitwirkende">Zahl der Mitwirkenden, falls bekannt.</param>
public sealed record Musikfolgenkopf(string Veranstaltung, DateOnly Datum, string Ort, int? Mitwirkende);

/// <summary>
/// Spalten der ausgegebenen Musikfolge, die einzige Stelle dafür (FA-2709). Es ist eine eigene, neutrale Liste: Die Excel-Vorlage aus dem GEMA-Portal liegt noch nicht vor. Sobald es sie gibt,
/// wird nur diese Zuordnung ersetzt. ⚑
/// </summary>
public static class Musikfolgenspalten
{
    public static IReadOnlyList<(string Name, Func<Musikfolgenkopf, Musiktitel, int, object?> Wert)> Alle { get; } =
    [
        ("Nr.", (_, _, nr) => nr),
        ("Titel", (_, t, _) => t.Untertitel is null ? t.Titel : $"{t.Titel}. {t.Untertitel}"),
        ("Komposition", (_, t, _) => t.Komposition),
        ("Bearbeitung", (_, t, _) => t.Bearbeitung),
        ("Text", (_, t, _) => t.Text),
        ("Verlag", (_, t, _) => t.Verlag),
        ("Verlagsnummer", (_, t, _) => t.Verlagsnummer),
        ("Dauer", (_, t, _) => t.DauerSekunden is { } d ? Repertoireregeln.Dauer(d) : null),
        ("ISWC", (_, t, _) => t.Iswc),
        ("GEMA-Werknummer", (_, t, _) => t.GemaWerknummer),
        ("Zugabe", (_, t, _) => t.Zugabe ? "ja" : "nein"),
        ("Ensemble", (_, t, _) => t.Ensemble),
        ("Veranstaltung", (k, _, _) => k.Veranstaltung),
        ("Datum", (k, _, _) => k.Datum),
        ("Ort", (k, _, _) => k.Ort),
        ("Mitwirkende", (k, _, _) => k.Mitwirkende),
    ];
}

/// <summary>Meldungen zu Konzerten und Vorstellungen: Fristen, Prüfliste, Musikfolge als Datei und Vermerk (UC-2708, FA-2709). Nur für die Leitung der Veranstaltung.</summary>
public sealed class MusikfolgeDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, ProgrammfolgeDienst folge, VeranstaltungsDienst veranstaltungen)
{
    /// <summary>So lange zurück erinnert „Heute“ an offene Meldungen.</summary>
    private const int RueckblickTage = 120;

    private static readonly Meldeart[] Arten = [Meldeart.Veranstaltung, Meldeart.Musikfolge];

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    public async Task<Musikfolgenansicht> AnsichtAsync(Guid programmpunktId, CancellationToken abbruch = default)
    {
        var (f, v) = await LadenAsync(programmpunktId, abbruch);
        var titel = await TitelAsync(f, abbruch);
        var plan = await MeldefristDienst.PlanAsync(db, Heute, abbruch);
        var stand = await StandAsync(db, [programmpunktId], abbruch);
        return new((await MitMusikAsync(db, [v.Id], abbruch)).Contains(programmpunktId), f.Bestaetigt, Arten.Select(a =>
        {
            var (frist, m) = (plan.Tag(a, v.Datum), stand.GetValueOrDefault((programmpunktId, a)));
            var s = m?.Stand ?? Meldestand.Offen;
            return new Meldungszeile(a, frist, s, m?.Am, m?.Kennung, s == Meldestand.Offen && frist < Heute);
        }).ToList(), titel);
    }

    /// <summary>Musikfolge als Excel oder CSV; erst wenn feststeht, was gespielt wurde.</summary>
    public async Task<(byte[] Inhalt, string Art, string Name)> DateiAsync(Guid programmpunktId, int? mitwirkende, bool csv, CancellationToken abbruch = default)
    {
        var (f, v) = await LadenAsync(programmpunktId, abbruch);
        if (!f.Bestaetigt)
        {
            throw new FachlicherFehler("NICHT_BESTAETIGT", "Bitte zuerst bestätigen, was gespielt wurde.", abhilfe: new("Zum Programm", $"veranstaltungen/programm/{programmpunktId}"));
        }

        if (mitwirkende is < 1 or > 9999)
        {
            throw new FachlicherFehler("ANZAHL_UNGUELTIG", "Bitte die Zahl der Mitwirkenden prüfen.");
        }

        var titel = await TitelAsync(f, abbruch);
        if (titel.Count == 0)
        {
            throw new FachlicherFehler("KEINE_MUSIK", "Unter dem Gespielten ist kein Musikstück aus dem Repertoire.");
        }

        var ort = await db.Q<Programmpunkt>().Where(p => p.Id == programmpunktId).Select(p => p.Ort).SingleAsync(abbruch) ?? v.Ort;
        var kopf = new Musikfolgenkopf(f.Titel == v.Name ? v.Name : $"{v.Name}: {f.Titel}", v.Datum, ort, mitwirkende);
        var spalten = Musikfolgenspalten.Alle.Select(s => s.Name).ToList();
        var zeilen = titel.Select((t, i) => (IReadOnlyList<object?>)Musikfolgenspalten.Alle.Select(s => s.Wert(kopf, t, i + 1)).ToList()).ToList();
        var name = $"musikfolge-{v.Datum:yyyy-MM-dd}";
        return csv
            ? ([.. System.Text.Encoding.UTF8.Preamble, .. System.Text.Encoding.UTF8.GetBytes(string.Concat(zeilen.Prepend([.. spalten]).Select(z => string.Join(';', z.Select(w => Csv.Feld(w is DateOnly d ? $"{d:dd.MM.yyyy}" : w?.ToString()))) + "\r\n")))],
                "text/csv; charset=utf-8", $"{name}.csv")
            : (CorePerfect.Tabellen.Tabellenschreiber.Excel("Musikfolge", spalten, zeilen), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{name}.xlsx");
    }

    /// <summary>Vermerkt eine Meldung als erledigt, nicht nötig oder doch offen und hakt die passenden Aufgaben der Checkliste mit ab.</summary>
    /// <param name="am">Tag der Meldung, nur bei „erledigt“.</param>
    public async Task<NaechsteSchritte> VermerkenAsync(Guid programmpunktId, Meldeart art, Meldestand stand, DateOnly? am, string? kennung, CancellationToken abbruch = default)
    {
        var (_, v) = await LadenAsync(programmpunktId, abbruch);
        kennung = string.IsNullOrWhiteSpace(kennung) || stand != Meldestand.Erledigt ? null : kennung.Trim();
        am = stand == Meldestand.Erledigt ? am ?? Heute : null;
        if (!Arten.Contains(art) || !Enum.IsDefined(stand) || kennung?.Length > 100)
        {
            throw new FachlicherFehler("VERMERK_UNGUELTIG", "Bitte die Angaben prüfen; die Vorgangsnummer hat höchstens 100 Zeichen.");
        }

        if (am > Heute || (art == Meldeart.Musikfolge && am < v.Datum))
        {
            throw new FachlicherFehler("TAG_UNGUELTIG", art == Meldeart.Musikfolge ? "Die Musikfolge lässt sich erst nach der Aufführung einreichen, und der Tag darf nicht in der Zukunft liegen." : "Der Tag darf nicht in der Zukunft liegen.");
        }

        return await Repertoirespeicher.SpeichernAsync(db, ausfuehrung, zeit, "Meldung an die GEMA vermerkt", async vorgang =>
        {
            var m = new Musikmeldung { ProgrammpunktId = programmpunktId, Art = art, Stand = stand, Am = am, Kennung = kennung };
            m.Durch(vorgang.Value);
            db.Add(m);
            var abgehakt = 0;
            if (stand != Meldestand.Offen)
            {
                // Eine Aufgabe für die ganze Veranstaltung ist erst fertig, wenn alle ihre Aufführungen gemeldet sind
                var andere = (await MitMusikAsync(db, [v.Id], abbruch)).Where(p => p != programmpunktId).ToList();
                var staende = await StandAsync(db, andere, abbruch);
                var alle = andere.All(p => staende.GetValueOrDefault((p, art)) is { Stand: not Meldestand.Offen });
                foreach (var a in (await Aufgabenbezug.AufgabenAsync(db, v.Id, abbruch)).Where(a => a.Meldeart == art && !a.Erledigt && (a.ProgrammpunktId == programmpunktId || (alle && a.VeranstaltungId is not null))))
                {
                    (a.ErledigtDurch, a.ErledigtDurchId) = (vorgang.Value, vorgang.Value.Id);
                    abgehakt++;
                }
            }

            return NaechsteSchritte.Mit($"{Anzeige.Text(art)}: {(stand == Meldestand.Erledigt ? $"erledigt am {am:dd.MM.yyyy}" : Anzeige.Text(stand))}.{(abgehakt > 0 ? " Die Aufgabe in der Checkliste ist abgehakt." : "")}",
                new Folgeschritt("Zur Veranstaltung", $"/veranstaltungen/{v.Id}", true));
        }, abbruch);
    }

    /// <summary>
    /// Hinweise für „Heute“, an die benannte Leitung oder wer die Veranstaltung angelegt hat: Gespieltes bestätigen, offene Meldungen ab zwei Wochen vor der Frist. Steht die Meldung schon als
    /// Aufgabe in der Checkliste, kommt sie von dort.
    /// </summary>
    internal static async Task<IReadOnlyList<Termine.ZuTun>> ZuTunAsync(Datenbank db, Guid person, DateOnly heute, CancellationToken abbruch)
    {
        var (von, bis) = (heute.AddDays(-RueckblickTage), heute.AddDays(Fristenplan.HoechstensTage));
        var meine = await db.Q<Veranstaltung>().AsNoTracking().Where(v => v.BeendetDurchId == null && v.Datum >= von && v.Datum <= bis
            && db.Q<Programmpunkt>().Any(p => p.VeranstaltungId == v.Id && p.BeendetDurchId == null && ProgrammfolgeDienst.MitFolge.Contains(p.Art))
            && (db.Q<Veranstaltungsleitung>().Any(l => l.VeranstaltungId == v.Id && l.BeendetDurchId == null)
                ? db.Q<Veranstaltungsleitung>().Any(l => l.VeranstaltungId == v.Id && l.BeendetDurchId == null && l.PersonId == person) : v.AngelegtDurch.HandelndePersonId == person)).ToDictionaryAsync(v => v.Id, abbruch);
        if (meine.Count == 0)
        {
            return [];
        }

        var ids = meine.Keys.ToList();
        var punkte = await db.Q<Programmpunkt>().AsNoTracking().Where(p => ids.Contains(p.VeranstaltungId) && p.BeendetDurchId == null && ProgrammfolgeDienst.MitFolge.Contains(p.Art)).ToListAsync(abbruch);
        var alle = punkte.Select(p => p.Id).ToList();
        var musik = await MitMusikAsync(db, ids, abbruch);
        var offen = (await db.Q<Programmfolge>().Where(f => alle.Contains(f.ProgrammpunktId) && f.BeendetDurchId == null).GroupBy(f => f.ProgrammpunktId)
            .Select(g => new { g.Key, Bestaetigt = g.Any(f => f.BestaetigtDurchId != null) }).ToListAsync(abbruch)).Where(g => !g.Bestaetigt).Select(g => g.Key).ToHashSet();
        var stand = await StandAsync(db, alle, abbruch);
        var aufgaben = (await db.Q<Aufgabe>().Where(a => a.Meldeart != null && a.BeendetDurchId == null && ((a.VeranstaltungId != null && ids.Contains(a.VeranstaltungId.Value)) || (a.ProgrammpunktId != null && alle.Contains(a.ProgrammpunktId.Value))))
            .Select(a => new { Ziel = (a.ProgrammpunktId ?? a.VeranstaltungId)!.Value, a.Meldeart }).ToListAsync(abbruch)).Select(a => (a.Ziel, a.Meldeart!.Value)).ToHashSet();
        var plan = await MeldefristDienst.PlanAsync(db, heute, abbruch);
        var liste = new List<(DateOnly Tag, Termine.ZuTun Zeile)>();
        foreach (var p in punkte)
        {
            var (tag, link) = (meine[p.VeranstaltungId].Datum, $"veranstaltungen/programm/{p.Id}");
            if (tag < heute && offen.Contains(p.Id))
            {
                liste.Add((tag, new($"Was wurde aufgeführt? {p.Titel} am {tag:dd.MM.} bestätigen", link)));
            }

            foreach (var art in musik.Contains(p.Id) ? Arten : [])
            {
                var frist = plan.Tag(art, tag);
                if (frist <= heute.AddDays(Aufgabenregeln.VorlaufTage) && (art != Meldeart.Musikfolge || tag <= heute) && stand.GetValueOrDefault((p.Id, art)) is null or { Stand: Meldestand.Offen }
                    && !aufgaben.Contains((p.Id, art)) && !aufgaben.Contains((p.VeranstaltungId, art)))
                {
                    liste.Add((frist, new($"{Anzeige.Text(art)}: {p.Titel}, {(frist < heute ? $"überfällig seit {frist:dd.MM.}" : $"bis {frist:dd.MM.}")}", $"{link}#gema")));
                }
            }
        }

        return liste.OrderBy(x => x.Tag).Select(x => x.Zeile).ToList();
    }

    // ---- Helfer ----

    private async Task<(Folgenansicht Folge, Veranstaltung V)> LadenAsync(Guid programmpunktId, CancellationToken abbruch)
    {
        var f = await folge.AnsichtAsync(programmpunktId, abbruch);
        return (f, await veranstaltungen.ZumLeitenAsync(f.VeranstaltungId, abbruch));
    }

    /// <summary>Konzerte immer, Vorstellungen nur mit einem Musikstück im Programm.</summary>
    private static async Task<HashSet<Guid>> MitMusikAsync(Datenbank db, IReadOnlyCollection<Guid> veranstaltungen, CancellationToken abbruch) =>
        [.. await db.Q<Programmpunkt>().Where(p => veranstaltungen.Contains(p.VeranstaltungId) && p.BeendetDurchId == null && (p.Art == Programmart.Konzert
            || (p.Art == Programmart.Vorstellung && db.Q<Programmfolge>().Any(f => f.ProgrammpunktId == p.Id && f.BeendetDurchId == null && db.Q<Werk>().Any(w => w.Id == f.WerkId && w.Art == Werkart.Musik)))))
            .Select(p => p.Id).ToListAsync(abbruch)];

    private static async Task<Dictionary<(Guid, Meldeart), Musikmeldung>> StandAsync(Datenbank db, IReadOnlyCollection<Guid> punkte, CancellationToken abbruch) =>
        (await db.Q<Musikmeldung>().AsNoTracking().Include(m => m.Vorgang).Where(m => punkte.Contains(m.ProgrammpunktId)).ToListAsync(abbruch))
        .GroupBy(m => (m.ProgrammpunktId, m.Art)).ToDictionary(g => g.Key, g => g.OrderBy(m => m.Vorgang.Zeitpunkt).ThenBy(m => m.Id).Last());

    private async Task<List<Musiktitel>> TitelAsync(Folgenansicht f, CancellationToken abbruch)
    {
        var zeilen = f.Zeilen.Where(z => z.WerkId is not null && z.Bestaetigt == f.Bestaetigt).ToList();
        var ids = zeilen.Select(z => z.WerkId!.Value).ToList();
        var werke = await db.Q<Werk>().AsNoTracking().Where(w => ids.Contains(w.Id) && w.Art == Werkart.Musik).ToDictionaryAsync(w => w.Id, abbruch);
        var verlage = werke.Values.Select(w => w.OrganisationId).OfType<Guid>().ToList();
        var verlagsnamen = await db.Q<Organisation>().Where(o => verlage.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Name, abbruch);
        var beitraege = (await (from b in db.Q<Werkbeitrag>()
                                join u in db.Q<Urheber>() on b.UrheberId equals u.Id
                                where ids.Contains(b.WerkId) && b.BeendetDurchId == null
                                orderby u.Nachname
                                select new { b.WerkId, b.Art, U = u }).ToListAsync(abbruch)).ToLookup(b => b.WerkId);
        return zeilen.Where(z => werke.ContainsKey(z.WerkId!.Value)).Select(z =>
        {
            var w = werke[z.WerkId!.Value];
            string? Wer(params Beitragsart[] arten) => string.Join(", ", beitraege[w.Id].Where(b => arten.Contains(b.Art)).Select(b => b.U.Anzeigename)) is { Length: > 0 } s ? s : null;
            var komposition = Wer(Beitragsart.Komposition);
            return new Musiktitel(w.Id, w.Titel, w.Untertitel, komposition, Wer(Beitragsart.Bearbeitung), Wer(Beitragsart.Text, Beitragsart.Uebersetzung), w.OrganisationId is { } o ? verlagsnamen.GetValueOrDefault(o) : null,
                w.Verlagsnummer, w.DauerSekunden, w.Iswc, w.GemaWerknummer, z.Ensemble, z.Zugabe, [.. new[] { komposition is null ? "Komposition" : null, w.DauerSekunden is null ? "Dauer" : null }.OfType<string>()]);
        }).ToList();
    }
}
