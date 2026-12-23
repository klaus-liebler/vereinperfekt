using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;
using CorePerfect.Gestaltung;

namespace VereinPerfekt.Application.Kommunikation;

/// <summary>Empfänger: einzelne Personen, ganze Einheiten samt allem darunter oder beides.</summary>
public sealed record Empfaengerwahl(IReadOnlyCollection<Guid> Personen, IReadOnlyCollection<Guid> Einheiten, Rundschreibenkreis Kreis = Rundschreibenkreis.Mitglieder)
{
    public static Empfaengerwahl Genau(IReadOnlyCollection<Guid> personen) => new(personen, []);
}

public sealed record Rundschreibenzeile(Guid Id, DateTimeOffset Gesendet, string Betreff, string? Von, int Empfaenger);

public sealed record Rundschreibenansicht(Guid Id, DateTimeOffset Gesendet, string Betreff, string? Von, string Html);

/// <summary>
/// Rundschreiben (UC-406, FA-227): gestaltet, mit Anrede je Person, bei Minderjährigen an die Eltern. Jede Person bekommt es einmal, die Adressen der
/// anderen sieht niemand. Gesendetes bleibt im Archiv und dient als Vorlage. Wer es bekommen hat, liest es auch in der App.
/// </summary>
public sealed class RundschreibenDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, MitgliederDienst mitglieder, TextvorlagenDienst vorlagen, Postausgang postausgang)
{
    public const string Anlass = "Rundschreiben";

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    public Task<Freigabe> DarfSendenAsync(CancellationToken abbruch = default) => mitglieder.DarfVerwaltenAsync(abbruch);

    /// <summary>Einheiten zur Wahl, jede unter ihrer übergeordneten.</summary>
    public async Task<IReadOnlyList<(Guid Id, string Name, int Tiefe)>> EinheitenAsync(CancellationToken abbruch = default)
    {
        (await DarfSendenAsync(abbruch)).Sicherstellen();
        var alle = await db.Gueltig<Einheitsangaben>(Heute).Select(e => new { e.EinheitId, e.Name, e.UebergeordneteEinheitId }).ToListAsync(abbruch);
        var ids = alle.Select(e => e.EinheitId).ToHashSet();
        IEnumerable<(Guid, string, int)> Ast(Guid? ueber, int tiefe) => alle.Where(e => ueber is null ? e.UebergeordneteEinheitId is not { } u || !ids.Contains(u) : e.UebergeordneteEinheitId == ueber)
            .OrderBy(e => e.Name, StringComparer.CurrentCulture).SelectMany(e => Ast(e.EinheitId, tiefe + 1).Prepend((e.EinheitId, e.Name, tiefe)));
        return [.. Ast(null, 0)];
    }

    /// <summary>Vorlagen des Vereins und die letzten Rundschreiben.</summary>
    public async Task<IReadOnlyList<Rundschreibenmuster>> MusterAsync(CancellationToken abbruch = default)
    {
        (await DarfSendenAsync(abbruch)).Sicherstellen();
        var frueher = await db.Q<Rundschreiben>().AsNoTracking().OrderByDescending(r => r.Id).Take(20).Select(r => new { r, r.Vorgang.Zeitpunkt }).ToListAsync(abbruch);
        return [.. (await vorlagen.ListeAsync(abbruch)).Select(v => new Rundschreibenmuster("Vorlagen", v.Name, v.Betreff, v.Text)),
            .. frueher.Select(f => Muster(f.r, $"{f.r.Betreff} ({Vereinszeit.Lokal(f.Zeitpunkt):dd.MM.yyyy})"))];
    }

    public async Task<Rundschreibenmuster> AlsVorlageAsync(Guid id, CancellationToken abbruch = default)
    {
        (await DarfSendenAsync(abbruch)).Sicherstellen();
        return Muster(await db.Q<Rundschreiben>().AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, abbruch) ?? throw Unbekannt(), "");
    }

    public async Task<IReadOnlyList<Rundschreibenzeile>> ArchivAsync(CancellationToken abbruch = default)
    {
        (await DarfSendenAsync(abbruch)).Sicherstellen();
        var zahl = await (from p in Empfaenger() group p by p.RundschreibenId into g select new { g.Key, Anzahl = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Anzahl, abbruch);
        var zeilen = await (from r in db.Q<Rundschreiben>()
                            orderby r.Id descending
                            select new { r.Id, r.Vorgang.Zeitpunkt, r.Betreff, Von = r.Vorgang.HandelndePersonId }).ToListAsync(abbruch);
        var namen = await NamenAsync(zeilen.Select(z => z.Von).OfType<Guid>(), Heute, abbruch);
        var werte = await TextvorlagenDienst.WerteAsync(db, Heute, "", abbruch);
        return zeilen.ConvertAll(z => new Rundschreibenzeile(z.Id, z.Zeitpunkt, TextvorlagenDienst.Einsetzen(z.Betreff, new Dictionary<string, string>(werte)
        {
            ["Absender"] = z.Von is { } v ? namen.GetValueOrDefault(v, "") : "", ["Datum"] = TextvorlagenDienst.Datum(DateOnly.FromDateTime(Vereinszeit.Lokal(z.Zeitpunkt))),
        }), z.Von is { } p ? namen.GetValueOrDefault(p) : null, zahl.GetValueOrDefault(z.Id)));
    }

    /// <summary>Zum Lesen: für die Verwaltung und für alle, die es bekommen haben.</summary>
    public async Task<Rundschreibenansicht> LesenAsync(Guid id, CancellationToken abbruch = default)
    {
        await SichtbarAsync([id], abbruch);
        var r = await db.Q<Rundschreiben>().AsNoTracking().Include(r => r.Vorgang).FirstOrDefaultAsync(r => r.Id == id, abbruch) ?? throw Unbekannt();
        var (werte, von) = await WerteAsync(db, r, abbruch);
        return new(r.Id, r.Vorgang.Zeitpunkt, TextvorlagenDienst.Einsetzen(r.Betreff, werte), von, Rundschreibentext.Html("", TextvorlagenDienst.Einsetzen(r.Text, werte), null, a => a));
    }

    /// <summary>Bild aus einem Rundschreiben, das die Person sehen darf.</summary>
    public async Task<(Dateiformat Format, byte[] Inhalt)?> BildAsync(Guid id, CancellationToken abbruch = default)
    {
        await SichtbarAsync(await db.Q<Rundschreibenbild>().Where(b => b.BildId == id).Select(b => b.RundschreibenId).ToListAsync(abbruch), abbruch);
        return await Bilder.LadenAsync(db, id, abbruch);
    }

    public async Task<Rundschreibenvorschau> VorschauAsync(Empfaengerwahl an, Rundschreibenangabe angabe, CancellationToken abbruch = default)
    {
        var e = await VorbereitenAsync(an, angabe, abbruch);
        var erste = e.Mails.Keys.Concat(e.Geraete).Select(p => e.Personen[p]).OrderBy(p => p.Nachname, StringComparer.CurrentCulture).ThenBy(p => p.Vorname, StringComparer.CurrentCulture).First();
        return new($"{erste.Vorname} {erste.Nachname}", TextvorlagenDienst.Einsetzen(e.Angabe.Betreff, e.Werte),
            Rundschreibentext.Html(Anreden.Fuer(e.Angabe.Anrede, erste, e.Angabe.GemeinsameAnrede), TextvorlagenDienst.Einsetzen(e.Angabe.Text, e.Werte), null, a => a),
            e.Mails.Keys.Union(e.Geraete).Count(), [.. e.Nicht.Select(n => n.Name)]);
    }

    /// <summary>Per Mail und als Mitteilung aufs Handy.</summary>
    public async Task<Sammelergebnis> SendenAsync(Empfaengerwahl an, Rundschreibenangabe angabe, CancellationToken abbruch = default)
    {
        var e = await VorbereitenAsync(an, angabe, abbruch);
        var betreff = TextvorlagenDienst.Einsetzen(e.Angabe.Betreff, e.Werte);
        var vorgang = db.NeuerVorgang(Anlass, ausfuehrung, zeit, $"{betreff} (an {(e.Ausgewaehlt == 1 ? "eine Person" : $"{e.Ausgewaehlt} Ausgewählte")})");
        var r = new Rundschreiben { Betreff = e.Angabe.Betreff, Text = e.Angabe.Text, Anrede = e.Angabe.Anrede, GemeinsameAnrede = e.Angabe.GemeinsameAnrede };
        r.Durch(vorgang);
        db.Add(r);
        foreach (var (adresse, inhalt) in e.Angabe.Bilder)
        {
            var bild = Bilder.Neu(db, vorgang, inhalt, "Bild aus einem Rundschreiben")!.Value;   // die Beschreibung steht im Text
            r.Text = r.Text.Replace($"({adresse}", $"({Rundschreiben.Bildpfad}{bild}", StringComparison.Ordinal);
        }

        db.AddRange(Bildnummern(r.Text).Select(b => new Rundschreibenbild { RundschreibenId = r.Id, BildId = b }));
        var text = TextvorlagenDienst.Einsetzen(r.Text, e.Werte);
        foreach (var (person, mail) in e.Mails)
        {
            postausgang.Einstellen(vorgang, person, Zustellweg.Mail, mail, betreff, Rundschreibentext.Klartext(Anreden.Fuer(r.Anrede, e.Personen[person], r.GemeinsameAnrede), text, null), Anlass).RundschreibenId = r.Id;
        }

        await postausgang.PushEinstellenAsync(vorgang, e.Geraete, betreff, "Einzelheiten stehen in VereinPerfekt.", $"rundschreiben/{r.Id}", Anlass, abbruch, r.Id);
        await db.SaveChangesAsync(abbruch);
        var n = e.Mails.Keys.Union(e.Geraete).Count();
        return new(NaechsteSchritte.Mit($"Das Rundschreiben geht an {(n == 1 ? "eine Person" : $"{n} Personen")}.{Sammellauf.Hinweis(e.Nicht)}",
            new Folgeschritt("Rundschreiben ansehen", $"rundschreiben/{r.Id}", true), new Folgeschritt("Postausgang ansehen", "postausgang")), e.Nicht);
    }

    // ---- Für den Postausgang ----

    /// <summary>Gestaltete Fassung zu einem Eintrag im Postausgang; die Anrede steht nur dort.</summary>
    /// <param name="cid">Bilder als Anhang der Mail statt über ihre Adresse.</param>
    internal static async Task<Dictionary<Guid, Func<string, string>>> GestaltetAsync(Datenbank db, IReadOnlyCollection<Guid> rundschreiben, bool cid, CancellationToken abbruch)
    {
        var fertig = new Dictionary<Guid, Func<string, string>>();
        foreach (var r in await db.Q<Rundschreiben>().AsNoTracking().Include(r => r.Vorgang).Where(r => rundschreiben.Contains(r.Id)).ToListAsync(abbruch))
        {
            var text = TextvorlagenDienst.Einsetzen(r.Text, (await WerteAsync(db, r, abbruch)).Werte);
            fertig[r.Id] = klartext => Rundschreibentext.Mailrahmen(Rundschreibentext.Html(Rundschreibentext.AnredeAus(klartext), text, null,
                a => cid ? $"cid:{a[(a.LastIndexOf('/') + 1)..]}" : a));
        }

        return fertig;
    }

    internal static async Task<ILookup<Guid, Mailbild>> MailbilderAsync(Datenbank db, IReadOnlyCollection<Guid> rundschreiben, CancellationToken abbruch)
    {
        var verweise = await db.Q<Rundschreibenbild>().AsNoTracking().Where(b => rundschreiben.Contains(b.RundschreibenId)).ToListAsync(abbruch);
        var ids = verweise.Select(v => v.BildId).Distinct().ToList();
        var bilder = await db.Q<Bild>().AsNoTracking().Where(b => ids.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => new Mailbild(b.Id.ToString(), b.Format == Dateiformat.Png ? "image/png" : "image/jpeg", b.Inhalt), abbruch);
        return verweise.ToLookup(v => v.RundschreibenId, v => bilder[v.BildId]);
    }

    // ---- Hilfen ----

    private sealed record Vorbereitet(Rundschreibenangabe Angabe, Dictionary<string, string> Werte, int Ausgewaehlt, IReadOnlyDictionary<Guid, string> Mails, IReadOnlyList<Guid> Geraete,
        Dictionary<Guid, Angesprochen> Personen, IReadOnlyList<Ausgelassen> Nicht);

    private async Task<Vorbereitet> VorbereitenAsync(Empfaengerwahl an, Rundschreibenangabe angabe, CancellationToken abbruch)
    {
        ArgumentNullException.ThrowIfNull(an);
        ArgumentNullException.ThrowIfNull(angabe);
        (await DarfSendenAsync(abbruch)).Sicherstellen();
        angabe = angabe.Bereinigt();
        angabe.Pruefen().Sicherstellen();
        var personen = await AufloesenAsync(an, abbruch);
        if (personen.Count == 0)
        {
            throw new FachlicherFehler("AUSWAHL_FEHLT", an.Einheiten.Count > 0 ? "In der Auswahl ist heute niemand." : "Bitte auswählen, wer das Rundschreiben bekommt.");
        }

        await BilderPruefenAsync(angabe, abbruch);
        var ich = ausfuehrung.PersonId!.Value;
        var absender = (await NamenAsync([ich], Heute, abbruch)).GetValueOrDefault(ich, "");
        var werte = await TextvorlagenDienst.WerteAsync(db, Heute, absender, abbruch);
        if (!angabe.Text.Contains("{Absender}", StringComparison.Ordinal) && !angabe.Text.Contains(absender, StringComparison.Ordinal))
        {
            angabe = angabe with { Text = $"{angabe.Text}\n\n{{Absender}}" };
        }

        TextvorlagenDienst.Einsetzen(angabe.Betreff + angabe.Text, werte);   // lehnt unbekannte Platzhalter ab
        var paare = await Versammlungsrechte.EmpfaengerAsync(db, personen.Select(p => new Teilnahmeberechtigt(p, "ohne Stimme")).ToList(), Heute, abbruch);
        var empfaenger = paare.Select(p => p.Person).Distinct().ToList();
        var mails = await postausgang.MailadressenAsync(empfaenger, abbruch);
        var geraete = await postausgang.MitGeraetAsync(empfaenger, abbruch);
        var erreicht = paare.Where(p => mails.ContainsKey(p.Person) || geraete.Contains(p.Person)).Select(p => p.Fuer).ToHashSet();
        if (erreicht.Count == 0)
        {
            throw new FachlicherFehler("NIEMAND_ERREICHBAR", "Von den Ausgewählten hat niemand eine Mailadresse oder ein angemeldetes Gerät.");
        }

        var namen = await NamenAsync(personen, Heute, abbruch);
        return new(angabe, werte, personen.Count, mails, geraete, await AngesprochenAsync(empfaenger, abbruch),
            [.. personen.Where(p => !erreicht.Contains(p)).Select(p => new Ausgelassen(p, namen.GetValueOrDefault(p, "?"), "keine Mailadresse")).OrderBy(a => a.Name, StringComparer.CurrentCulture)]);
    }

    private async Task<IReadOnlyList<Guid>> AufloesenAsync(Empfaengerwahl an, CancellationToken abbruch)
    {
        var personen = an.Personen.ToHashSet();
        if (an.Einheiten.Count > 0)
        {
            var angaben = await db.Gueltig<Einheitsangaben>(Heute).Select(e => new { e.EinheitId, e.UebergeordneteEinheitId }).ToListAsync(abbruch);
            var einheiten = an.Einheiten.ToHashSet();
            for (var vorher = -1; vorher != einheiten.Count;)
            {
                vorher = einheiten.Count;
                einheiten.UnionWith(angaben.Where(a => a.UebergeordneteEinheitId is { } u && einheiten.Contains(u)).Select(a => a.EinheitId));
            }

            if (an.Kreis != Rundschreibenkreis.Leitung)
            {
                personen.UnionWith(await db.Gueltig<Mitgliedschaft>(Heute).Where(m => einheiten.Contains(m.EinheitId)).Select(m => m.PersonId).ToListAsync(abbruch));
            }

            if (an.Kreis != Rundschreibenkreis.Mitglieder)
            {
                personen.UnionWith(await db.Gueltig<Funktion>(Heute).Where(f => einheiten.Contains(f.EinheitId)).Select(f => f.PersonId).ToListAsync(abbruch));
            }
        }

        return [.. personen];
    }

    private async Task BilderPruefenAsync(Rundschreibenangabe angabe, CancellationToken abbruch)
    {
        var bekannt = Bildnummern(angabe.Text).ToList();
        var vorhanden = await db.Q<Rundschreibenbild>().Where(b => bekannt.Contains(b.BildId)).Select(b => b.BildId).Distinct().CountAsync(abbruch);
        if (vorhanden != bekannt.Count || bekannt.Count + angabe.Bilder.Count != Gestaltungstext.Bildadressen(angabe.Text).Count)
        {
            throw new FachlicherFehler("BILD_FEHLT", "Ein Bild im Text ist nicht mehr da oder kommt von einer fremden Seite. Bitte entfernen und noch einmal einfügen.");
        }
    }

    private async Task SichtbarAsync(IReadOnlyCollection<Guid> rundschreiben, CancellationToken abbruch)
    {
        var ich = ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
        if (!await Empfaenger().AnyAsync(e => rundschreiben.Contains(e.RundschreibenId) && e.PersonId == ich, abbruch) && !(await DarfSendenAsync(abbruch)).Erlaubt)
        {
            throw Unbekannt();   // verrät nicht, dass es das gibt
        }
    }

    private sealed class Empfaengerpaar
    {
        public Guid RundschreibenId { get; init; }

        public Guid PersonId { get; init; }
    }

    /// <summary>Jede Person je Rundschreiben einmal, ob Mail oder Gerät.</summary>
    private IQueryable<Empfaengerpaar> Empfaenger() =>
        (from e in db.Q<Postausgangseintrag>()
         from a in db.Q<Pushabo>().Where(a => a.Id == e.PushaboId).DefaultIfEmpty()
         where e.RundschreibenId != null && (e.EmpfaengerPersonId != null || a != null)
         select new Empfaengerpaar { RundschreibenId = e.RundschreibenId!.Value, PersonId = e.EmpfaengerPersonId ?? a.PersonId }).Distinct();

    private async Task<Dictionary<Guid, Angesprochen>> AngesprochenAsync(IReadOnlyCollection<Guid> personen, CancellationToken abbruch)
    {
        var geschlecht = await db.Gueltig<Personenkern>(Heute).Where(k => personen.Contains(k.PersonId)).ToDictionaryAsync(k => k.PersonId, k => k.Geschlecht, abbruch);
        return await db.Gueltig<Personenname>(Heute).Where(n => personen.Contains(n.PersonId)).ToDictionaryAsync(n => n.PersonId,
            n => new Angesprochen(n.Rufname ?? n.Vorname, n.Nachname, geschlecht.TryGetValue(n.PersonId, out var g) ? g switch { Geschlecht.Weiblich => true, Geschlecht.Maennlich => false, _ => null } : null), abbruch);
    }

    private async Task<Dictionary<Guid, string>> NamenAsync(IEnumerable<Guid> personen, DateOnly tag, CancellationToken abbruch) => await NamenAsync(db, personen, tag, abbruch);

    private static async Task<Dictionary<Guid, string>> NamenAsync(Datenbank db, IEnumerable<Guid> personen, DateOnly tag, CancellationToken abbruch)
    {
        var ids = personen.Distinct().ToList();
        return await db.Gueltig<Personenname>(tag).Where(n => ids.Contains(n.PersonId)).ToDictionaryAsync(n => n.PersonId, n => n.Anzeigename, abbruch);
    }

    /// <summary>Platzhalter, wie sie am Tag des Versands galten.</summary>
    private static async Task<(Dictionary<string, string> Werte, string? Von)> WerteAsync(Datenbank db, Rundschreiben r, CancellationToken abbruch)
    {
        var tag = DateOnly.FromDateTime(Vereinszeit.Lokal(r.Vorgang.Zeitpunkt));
        var von = r.Vorgang.HandelndePersonId is { } p ? (await NamenAsync(db, [p], tag, abbruch)).GetValueOrDefault(p) : null;
        return (await TextvorlagenDienst.WerteAsync(db, tag, von ?? "", abbruch), von);
    }

    private static Rundschreibenmuster Muster(Rundschreiben r, string name) => new("Früher gesendet", name, r.Betreff, r.Text, r.Anrede, r.GemeinsameAnrede);

    private static IEnumerable<Guid> Bildnummern(string text) => Gestaltungstext.Bildadressen(text).Where(a => a.StartsWith(Rundschreiben.Bildpfad, StringComparison.Ordinal))
        .Select(a => Guid.TryParse(a[Rundschreiben.Bildpfad.Length..], out var id) ? id : Guid.Empty);

    private static FachlicherFehler Unbekannt() => new("UNBEKANNT", "Dieses Rundschreiben gibt es nicht.");
}
