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

public sealed record Musikurheber(string Nachname, string? Vorname, string Anzeigename);

/// <summary>Was die GEMA zu einem gespielten Stück wissen will und nicht am Werk steht.</summary>
/// <param name="Mitwirkende">Zahl der Musizierenden und Singenden.</param>
/// <param name="Saetze">Gespielte Sätze.</param>
/// <param name="DauerSekunden">Gespielte Dauer, wenn anders als am Werk.</param>
/// <param name="ImHandel">Nur beim Tonträger: Er ist veröffentlicht.</param>
public sealed record Meldeangaben(int? Mitwirkende = null, string? Saetze = null, Ausschnitt? Ausschnitt = null, int? DauerSekunden = null, bool Tontraeger = false, bool? ImHandel = null);

/// <summary>Fehlende Pflichtangabe.</summary>
/// <param name="AmWerk">Wird am Werk ergänzt, sonst am gespielten Stück.</param>
public sealed record Meldeluecke(string Was, bool AmWerk);

/// <summary>Gespielter Titel mit den Angaben, nach denen die GEMA fragt.</summary>
/// <param name="ZeileId">Zeile der Programmfolge.</param>
/// <param name="DauerSekunden">Gespielte Dauer, sonst die des Werks; leer, wenn nur ein Teil gespielt wurde und dessen Dauer fehlt.</param>
public sealed record Musiktitel(Guid ZeileId, Guid WerkId, string Titel, string? Untertitel, IReadOnlyList<Musikurheber> Komposition, IReadOnlyList<Musikurheber> Bearbeitung, IReadOnlyList<Musikurheber> Text, string? Verlag,
    string? Verlagsnummer, int? DauerSekunden, string? Iswc, string? GemaWerknummer, string? Ensemble, bool Zugabe, Meldeangaben Angaben, IReadOnlyList<Meldeluecke> Fehlt);

public enum Musikfolgenformat
{
    /// <summary>Gefüllte Vorlage aus dem GEMA-Portal.</summary>
    Gema,
    /// <summary>Eigene, neutrale Liste.</summary>
    Excel,
    Csv,
}

/// <param name="Betrifft">Konzert oder Aufführung mit Musik; sonst gibt es nichts zu melden.</param>
/// <param name="Bestaetigt">Es steht fest, was gespielt wurde.</param>
/// <param name="Titel">Bestätigte Musikstücke; vorher das geplante Programm, damit Lücken früh auffallen.</param>
/// <param name="Vorlage">Hinterlegte Vorlage der GEMA, sonst <c>null</c>.</param>
public sealed record Musikfolgenansicht(bool Betrifft, bool Bestaetigt, IReadOnlyList<Meldungszeile> Meldungen, IReadOnlyList<Musiktitel> Titel, Vorlagenstand? Vorlage);

public sealed record Musikfolgenkopf(string Veranstaltung, DateOnly Datum, string Ort);

/// <summary>
/// Spalten der eigenen, neutralen Liste (FA-2709) für alle, die keine Vorlage der GEMA hinterlegt haben oder die Angaben anders brauchen. Die Spalten der Vorlage stehen in <see cref="Gemavorlage"/>.
/// </summary>
public static class Musikfolgenspalten
{
    public static IReadOnlyList<(string Name, Func<Musikfolgenkopf, Musiktitel, int, object?> Wert)> Alle { get; } =
    [
        ("Nr.", (_, _, nr) => nr),
        ("Titel", (_, t, _) => t.Untertitel is null ? t.Titel : $"{t.Titel}. {t.Untertitel}"),
        ("Komposition", (_, t, _) => Namen(t.Komposition)),
        ("Bearbeitung", (_, t, _) => Namen(t.Bearbeitung)),
        ("Text", (_, t, _) => Namen(t.Text)),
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
        ("Mitwirkende", (_, t, _) => t.Angaben.Mitwirkende),
        ("Sätze", (_, t, _) => t.Angaben.Saetze),
        ("Ausschnitt", (_, t, _) => t.Angaben.Ausschnitt is { } a ? Anzeige.Text(a) : null),
        ("Wiedergabe", (_, t, _) => t.Angaben.Tontraeger ? "Tonträger" : "live"),
        ("Tonträger veröffentlicht", (_, t, _) => t.Angaben.ImHandel is { } h ? h ? "ja" : "nein" : null),
    ];

    private static string? Namen(IReadOnlyList<Musikurheber> wer) => wer.Count == 0 ? null : string.Join(", ", wer.Select(u => u.Anzeigename));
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
            var (frist, m) = (plan.Tag(a, f.Datum), stand.GetValueOrDefault((programmpunktId, a)));
            var s = m?.Stand ?? Meldestand.Offen;
            return new Meldungszeile(a, frist, s, m?.Am, m?.Kennung, s == Meldestand.Offen && frist < Heute);
        }).ToList(), titel, await MeldefristDienst.VorlageAsync(db, abbruch));
    }

    /// <summary>Ergänzt Angaben zu einem gespielten Stück.</summary>
    /// <param name="anzahlFuerAlle">Die Zahl der Mitwirkenden gilt für alle Stücke dieser Aufführung.</param>
    public async Task<NaechsteSchritte> ErgaenzenAsync(Guid zeileId, Meldeangaben angaben, bool anzahlFuerAlle, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(angaben);
        var punkt = await db.Q<Programmfolge>().Where(f => f.Id == zeileId && f.BeendetDurchId == null).Select(f => (Guid?)f.ProgrammpunktId).FirstOrDefaultAsync(abbruch) ?? throw Repertoirespeicher.Unbekannt();
        await LadenAsync(punkt, abbruch);
        AnzahlPruefen(angaben.Mitwirkende);
        var saetze = string.IsNullOrWhiteSpace(angaben.Saetze) ? null : angaben.Saetze.Trim();
        if (saetze?.Length > 200 || (angaben.Ausschnitt is { } a && !Enum.IsDefined(a)))
        {
            throw new FachlicherFehler("ANGABEN_UNGUELTIG", "Bitte die Angaben prüfen; die Sätze haben höchstens 200 Zeichen.");
        }

        if (angaben.DauerSekunden is < 1 or > 86_400)
        {
            throw new FachlicherFehler("DAUER", "Bitte die Dauer als Minuten und Sekunden angeben, z. B. 3:45.");
        }

        return await Repertoirespeicher.SpeichernAsync(db, ausfuehrung, zeit, "Angaben zur Musikfolge ergänzt", async vorgang =>
        {
            var alle = await db.Q<Programmfolge>().Where(f => f.ProgrammpunktId == punkt && f.BeendetDurchId == null && f.WerkId != null && f.BestaetigtDurchId != null).ToListAsync(abbruch);
            var f = alle.FirstOrDefault(x => x.Id == zeileId) ?? throw new FachlicherFehler("NICHT_BESTAETIGT", "Bitte zuerst bestätigen, was gespielt wurde.");
            (f.Mitwirkende, f.Saetze, f.Ausschnitt, f.DauerSekunden, f.Tontraeger, f.ImHandel) =
                (angaben.Mitwirkende, saetze, angaben.Ausschnitt, angaben.DauerSekunden, angaben.Tontraeger, angaben.Tontraeger ? angaben.ImHandel : null);
            f.GeaendertVon(vorgang.Value);
            foreach (var x in alle.Where(x => anzahlFuerAlle && x.Mitwirkende != angaben.Mitwirkende))
            {
                x.Mitwirkende = angaben.Mitwirkende;
                x.GeaendertVon(vorgang.Value);
            }

            return NaechsteSchritte.Mit("Die Angaben sind gespeichert.", new Folgeschritt("Zum Programm", $"/veranstaltungen/programm/{punkt}", true));
        }, abbruch);
    }

    /// <summary>Musikfolge als gefüllte Vorlage der GEMA oder als eigene Liste; erst wenn feststeht, was gespielt wurde. Fehlt eine Pflichtangabe, steht das im Dateinamen.</summary>
    public async Task<(byte[] Inhalt, string Art, string Name)> DateiAsync(Guid programmpunktId, Musikfolgenformat format, CancellationToken abbruch = default)
    {
        var (f, v) = await LadenAsync(programmpunktId, abbruch);
        if (!f.Bestaetigt)
        {
            throw new FachlicherFehler("NICHT_BESTAETIGT", "Bitte zuerst bestätigen, was gespielt wurde.", abhilfe: new("Zum Programm", $"veranstaltungen/programm/{programmpunktId}"));
        }

        var titel = await TitelAsync(f, abbruch);
        if (titel.Count == 0)
        {
            throw new FachlicherFehler("KEINE_MUSIK", "Unter dem Gespielten ist kein Musikstück aus dem Repertoire.");
        }

        var punkt = await db.Q<Programmpunkt>().Where(p => p.Id == programmpunktId).Select(p => new { p.Ort, p.Art }).SingleAsync(abbruch);
        var name = $"musikfolge-{f.Datum:yyyy-MM-dd}{(titel.Any(t => t.Fehlt.Count > 0) ? "-unvollstaendig" : "")}";
        var kopf = new Musikfolgenkopf(f.Titel == v.Name ? v.Name : $"{v.Name}: {f.Titel}", f.Datum, punkt.Ort ?? v.Ort);
        return await AusgebenAsync(db, format, kopf, titel, punkt.Art == Programmart.Vorstellung, name, abbruch);
    }

    /// <summary>Dieselbe Ausgabe für Konzerte und die gespielten Titel der Hallenregie.</summary>
    internal static async Task<(byte[] Inhalt, string Art, string Name)> AusgebenAsync(Datenbank db, Musikfolgenformat format, Musikfolgenkopf kopf, IReadOnlyList<Musiktitel> titel, bool aufrunden, string name, CancellationToken abbruch)
    {
        const string Excelart = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
        if (format == Musikfolgenformat.Gema)
        {
            var vorlage = await db.Q<Meldevorlage>().AsNoTracking().OrderByDescending(m => m.Vorgang.Zeitpunkt).ThenByDescending(m => m.Id).Select(m => m.Inhalt).FirstOrDefaultAsync(abbruch)
                ?? throw new FachlicherFehler("VORLAGE_FEHLT", "Es ist noch keine Vorlage der GEMA hinterlegt.", abhilfe: new("Vorlage hochladen", "verwaltung/meldefristen"));
            return (Gemavorlage.Fuellen(Gemavorlage.Oeffnen(vorlage), titel, aufrunden), Excelart, $"gema-{name}.xlsx");
        }

        var spalten = Musikfolgenspalten.Alle.Select(s => s.Name).ToList();
        var zeilen = titel.Select((t, i) => (IReadOnlyList<object?>)Musikfolgenspalten.Alle.Select(s => s.Wert(kopf, t, i + 1)).ToList()).ToList();
        return format == Musikfolgenformat.Csv
            ? ([.. System.Text.Encoding.UTF8.Preamble, .. System.Text.Encoding.UTF8.GetBytes(string.Concat(zeilen.Prepend([.. spalten]).Select(z => string.Join(';', z.Select(w => Csv.Feld(w is DateOnly d ? $"{d:dd.MM.yyyy}" : w?.ToString()))) + "\r\n")))],
                "text/csv; charset=utf-8", $"{name}.csv")
            : (CorePerfect.Tabellen.Tabellenschreiber.Excel("Musikfolge", spalten, zeilen), Excelart, $"{name}.xlsx");
    }

    /// <summary>Vermerkt eine Meldung als erledigt, nicht nötig oder doch offen und hakt die passenden Aufgaben der Checkliste mit ab.</summary>
    /// <param name="am">Tag der Meldung, nur bei „erledigt“.</param>
    public async Task<NaechsteSchritte> VermerkenAsync(Guid programmpunktId, Meldeart art, Meldestand stand, DateOnly? am, string? kennung, CancellationToken abbruch = default)
    {
        var (f, v) = await LadenAsync(programmpunktId, abbruch);
        kennung = string.IsNullOrWhiteSpace(kennung) || stand != Meldestand.Erledigt ? null : kennung.Trim();
        am = stand == Meldestand.Erledigt ? am ?? Heute : null;
        if (!Arten.Contains(art) || !Enum.IsDefined(stand) || kennung?.Length > 100)
        {
            throw new FachlicherFehler("VERMERK_UNGUELTIG", "Bitte die Angaben prüfen; die Vorgangsnummer hat höchstens 100 Zeichen.");
        }

        if (am > Heute || (art == Meldeart.Musikfolge && am < f.Datum))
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
        var meine = await db.Q<Veranstaltung>().AsNoTracking().Where(v => v.BeendetDurchId == null && v.LetzterTag >= von && v.ErsterTag <= bis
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
            var (tag, link) = (meine[p.VeranstaltungId].Tag(p), $"veranstaltungen/programm/{p.Id}");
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

    internal static void AnzahlPruefen(int? mitwirkende)
    {
        if (mitwirkende is < 1 or > 99_999)
        {
            throw new FachlicherFehler("ANZAHL_UNGUELTIG", "Bitte die Zahl der Mitwirkenden prüfen.");
        }
    }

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
        var folgen = zeilen.Select(z => z.Id).ToList();
        var gespielt = await db.Q<Programmfolge>().AsNoTracking().Where(x => folgen.Contains(x.Id)).ToDictionaryAsync(x => x.Id, abbruch);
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
            var g = gespielt[z.Id];
            List<Musikurheber> Wer(params Beitragsart[] arten) => [.. beitraege[w.Id].Where(b => arten.Contains(b.Art)).Select(b => new Musikurheber(b.U.Nachname, b.U.Vorname, b.U.Anzeigename)).Distinct()];
            var komposition = Wer(Beitragsart.Komposition);
            // Nur ein Teil gespielt: Die Dauer des ganzen Werks wäre falsch
            var teil = g.Saetze is not null || g.Ausschnitt is Ausschnitt.Fragment or Ausschnitt.Beides;
            var dauer = g.DauerSekunden ?? (teil ? null : w.DauerSekunden);
            var luecken = new List<Meldeluecke>();
            if (komposition.Count == 0) { luecken.Add(new("Komposition", true)); }
            if (dauer is null) { luecken.Add(teil ? new("gespielte Dauer", false) : new("Dauer", true)); }
            if (f.Bestaetigt && g.Mitwirkende is null) { luecken.Add(new("Zahl der Mitwirkenden", false)); }
            if (g is { Tontraeger: true, ImHandel: null }) { luecken.Add(new("Tonträger veröffentlicht?", false)); }
            return new Musiktitel(z.Id, w.Id, w.Titel, w.Untertitel, komposition, Wer(Beitragsart.Bearbeitung), Wer(Beitragsart.Text, Beitragsart.Uebersetzung), w.OrganisationId is { } o ? verlagsnamen.GetValueOrDefault(o) : null,
                w.Verlagsnummer, dauer, w.Iswc, w.GemaWerknummer, z.Ensemble, z.Zugabe, new(g.Mitwirkende, g.Saetze, g.Ausschnitt, g.DauerSekunden, g.Tontraeger, g.ImHandel), luecken);
        }).ToList();
    }
}
