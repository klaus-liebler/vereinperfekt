using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Ablage;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Verein;
using CorePerfect.Ablage;

namespace VereinPerfekt.Application.Ablage;

/// <summary>
/// Dateiablage je Abteilung, Gruppe und Gremium (UC-1803, FA-1806, WK-1119). Rechte folgen zur Laufzeit aus Mitgliedschaft und Amt: Lesen dürfen die Mitglieder (samt Untergruppen und
/// Eltern), im Gremium nur wer ihm angehört; ablegen darf die Leitung, im Gremium jedes Mitglied. Vorstand und Geschäftsführung dürfen überall beides.
/// </summary>
public sealed partial class AblageDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, IPdftext? pdf = null, OeffentlicheAdresse? adresse = null) : IAblagequelle
{
    private const string Sperre = "Ablage";

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    private static FachlicherFehler Unbekannt() => new("UNBEKANNT", "Diesen Ordner oder diese Datei gibt es nicht (mehr).");

    /// <summary>Ein lesbarer Ordner; <paramref name="Einheit"/> nur beim obersten.</summary>
    private sealed record Knoten(Guid Id, string Name, Guid? UeberId, Guid? Einheit, string? Art, bool Schreiben, bool NurLeitung, IReadOnlyList<Guid> Weg);

    /// <summary>Alle Ordner, die die Person lesen darf. Nur hier wird über Rechte entschieden.</summary>
    private async Task<Dictionary<Guid, Knoten>> BaumAsync(CancellationToken abbruch)
    {
        var ich = ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
        var einheiten = await db.Gueltig<Einheitsangaben>(Heute).AsNoTracking().ToDictionaryAsync(e => e.EinheitId, abbruch);
        var ordner = await db.Q<Ordner>().AsNoTracking().Where(o => o.BeendetDurchId == null).ToListAsync(abbruch);
        var leitet = await Versammlungsrechte.HandelndAsync(db, ich, Heute, abbruch);
        var (schreiben, lesen) = (new HashSet<Guid>(), new HashSet<Guid>());
        if (leitet is null)
        {
            schreiben.UnionWith(einheiten.Keys);
            // Aufgelöste Einheiten mit Dateien bleiben erreichbar, sonst wären die Dateien verloren
            var mitInhalt = ordner.Select(o => o.EinheitId).OfType<Guid>().Concat(await db.Q<Datei>().Where(d => d.EinheitId != null && d.BeendetDurchId == null).Select(d => d.EinheitId!.Value).Distinct().ToListAsync(abbruch))
                .Where(e => !einheiten.ContainsKey(e)).ToHashSet();
            foreach (var alt in (await db.Q<Einheitsangaben>().AsNoTracking().Where(e => e.ErsetztDurchId == null && mitInhalt.Contains(e.EinheitId)).ToListAsync(abbruch)).GroupBy(e => e.EinheitId).Select(g => g.MaxBy(e => e.GueltigVon)!))
            {
                einheiten[alt.EinheitId] = alt;
                schreiben.Add(alt.EinheitId);
            }
        }
        else
        {
            schreiben.UnionWith(leitet);
            lesen.UnionWith(await Versammlungsrechte.MeineEinheitenAsync(db, ich, Heute, abbruch));
            // Wer zu einer Gruppe gehört, liest auch bei der Abteilung und beim Verein mit, aber nie über ein Gremium
            foreach (var start in lesen.Concat(schreiben).ToList())
            {
                for (var e = einheiten.GetValueOrDefault(start)?.UebergeordneteEinheitId; e is { } id && lesen.Add(id); e = einheiten.GetValueOrDefault(id)?.UebergeordneteEinheitId)
                {
                    if (einheiten.GetValueOrDefault(id)?.Art == Einheitsart.Gremium)
                    {
                        lesen.Remove(id);
                        break;
                    }
                }
            }
        }

        var baum = einheiten.Values.Where(e => schreiben.Contains(e.EinheitId) || lesen.Contains(e.EinheitId))
            .Select(e => new Knoten(e.EinheitId, e.Name, null, e.EinheitId, Anzeige.Text(e.Art), schreiben.Contains(e.EinheitId), false, [e.EinheitId])).ToDictionary(k => k.Id);
        var unter = ordner.ToLookup(o => o.EinheitId ?? o.UebergeordneterOrdnerId!.Value);
        var offen = new Queue<Knoten>(baum.Values);
        while (offen.TryDequeue(out var k))
        {
            foreach (var o in unter[k.Id])
            {
                var nurLeitung = k.NurLeitung || o.NurLeitung;
                if (!nurLeitung || k.Schreiben)
                {
                    var neu = new Knoten(o.Id, o.Name, k.Id, null, null, k.Schreiben, nurLeitung, [.. k.Weg, o.Id]);
                    baum[o.Id] = neu;
                    offen.Enqueue(neu);
                }
            }
        }

        return baum;
    }

    private static Knoten Schreibbar(Dictionary<Guid, Knoten> baum, Guid id) =>
        !baum.TryGetValue(id, out var k) ? throw Unbekannt()
        : k.Schreiben ? k : throw new FachlicherFehler("KEINE_BEFUGNIS", "Ablegen und ändern darf hier die Leitung, in einem Gremium jedes Mitglied; Vorstand und Geschäftsführung dürfen es überall.");

    private static string Pfad(Dictionary<Guid, Knoten> baum, Knoten k) => string.Join(" › ", k.Weg.Select(w => baum[w].Name));

    private IQueryable<Datei> In(Guid id) => db.Q<Datei>().Where(d => d.EinheitId == id || d.OrdnerId == id);

    public async Task<Ablageansicht> AblageAsync(Guid? ordner, CancellationToken abbruch = default)
    {
        var baum = await BaumAsync(abbruch);
        var hier = ordner is { } id ? baum.GetValueOrDefault(id) ?? throw Unbekannt() : null;
        var zahl = (await db.Q<Datei>().Where(d => d.BeendetDurchId == null).GroupBy(d => new { Wo = d.OrdnerId ?? d.EinheitId!.Value }).Select(g => new { g.Key.Wo, Zahl = g.Count() }).ToListAsync(abbruch)).ToDictionary(g => g.Wo, g => g.Zahl);
        Ablageordner Zeile(Knoten k) => new(k.Id, k.Name, k.UeberId, k.Art, k.Schreiben, k.NurLeitung, zahl.GetValueOrDefault(k.Id));
        var unter = baum.Values.Where(k => k.UeberId == hier?.Id).OrderBy(k => k.Einheit is { } ? Rang(k.Art!) : 0).ThenBy(k => k.Name, StringComparer.CurrentCulture).Select(Zeile).ToList();
        if (hier is null)
        {
            return new([], unter, [], [], 0);
        }

        return new(hier.Weg.Select(w => Zeile(baum[w])).ToList(), unter, await ZeilenAsync(In(hier.Id).Where(d => d.BeendetDurchId == null), abbruch),
            hier.Schreiben ? baum.Values.Where(k => k.Schreiben).Select(k => new Ablageziel(k.Id, Pfad(baum, k))).OrderBy(z => z.Pfad, StringComparer.CurrentCulture).ToList() : [],
            hier.Schreiben ? await In(hier.Id).CountAsync(d => d.BeendetDurchId != null, abbruch) : 0)
        {
            Speicher = hier.Schreiben ? await SpeicherAsync(abbruch) : null,
        };
    }

    private static int Rang(string art) => art == Anzeige.Text(Einheitsart.Verein) ? 0 : art == Anzeige.Text(Einheitsart.Gremium) ? 1 : art == Anzeige.Text(Einheitsart.Abteilung) ? 2 : 3;

    private async Task<List<Ablagezeile>> ZeilenAsync(IQueryable<Datei> dateien, CancellationToken abbruch)
    {
        // Nie die Inhalte mitlesen, nur ihre Länge
        var zeilen = await (from d in dateien
                            join v in db.Q<Dateiversion>() on d.Id equals v.DateiId
                            where !db.Q<Dateiversion>().Any(w => w.DateiId == d.Id && w.Nummer > v.Nummer)
                            select new { d.Id, d.Name, v.Nummer, Groesse = v.Inhalt.Length, v.Vorgang.HandelndePersonId, v.Vorgang.Zeitpunkt, Geloescht = d.BeendetDurch == null ? (DateTimeOffset?)null : d.BeendetDurch.Zeitpunkt }).ToListAsync(abbruch);
        var namen = await NamenAsync(zeilen.Select(z => z.HandelndePersonId), abbruch);
        var ids = zeilen.Select(z => z.Id).ToList();
        var freigaben = await Gueltige().Where(f => ids.Contains(f.DateiId)).GroupBy(f => f.DateiId).Select(g => new { g.Key, Zahl = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Zahl, abbruch);
        return zeilen.OrderBy(z => z.Name, StringComparer.CurrentCulture).Select(z => new Ablagezeile(z.Id, z.Name, z.Nummer, z.Groesse, Name(namen, z.HandelndePersonId), z.Zeitpunkt, z.Geloescht) { Freigaben = freigaben.GetValueOrDefault(z.Id) }).ToList();
    }

    private Task<Dictionary<Guid, string>> NamenAsync(IEnumerable<Guid?> personen, CancellationToken abbruch) =>
        Versammlungsrechte.NamenAsync(db, Heute, personen.OfType<Guid>().Distinct().ToList(), abbruch);

    private static string Name(Dictionary<Guid, string> namen, Guid? person) => person is { } p ? namen.GetValueOrDefault(p, "?") : "System";

    public async Task<IReadOnlyList<Ablagezeile>> PapierkorbAsync(Guid ordner, CancellationToken abbruch = default)
    {
        Schreibbar(await BaumAsync(abbruch), ordner);
        return (await ZeilenAsync(In(ordner).Where(d => d.BeendetDurchId != null), abbruch)).OrderByDescending(z => z.GeloeschtAm).ToList();
    }

    /// <summary>Datei samt Ordner; Gelöschtes finden nur Schreibberechtigte.</summary>
    private async Task<(Datei Datei, Knoten Ordner, Dictionary<Guid, Knoten> Baum)> DateiAsync(Guid id, bool aendern, CancellationToken abbruch)
    {
        var baum = await BaumAsync(abbruch);
        var d = await db.Q<Datei>().Include(x => x.BeendetDurch).FirstOrDefaultAsync(x => x.Id == id, abbruch) ?? throw Unbekannt();
        var k = baum.GetValueOrDefault(d.OrdnerId ?? d.EinheitId!.Value) ?? throw Unbekannt();
        return (d.Beendet && !k.Schreiben) ? throw Unbekannt() : (d, aendern ? Schreibbar(baum, k.Id) : k, baum);
    }

    public async Task<IReadOnlyList<Ablageversion>> VersionenAsync(Guid datei, CancellationToken abbruch = default)
    {
        await DateiAsync(datei, false, abbruch);
        var alle = await db.Q<Dateiversion>().Where(v => v.DateiId == datei).OrderByDescending(v => v.Nummer).Select(v => new { v.Nummer, v.Vorgang.Zeitpunkt, v.Vorgang.HandelndePersonId, Groesse = v.Inhalt.Length }).ToListAsync(abbruch);
        var namen = await NamenAsync(alle.Select(v => v.HandelndePersonId), abbruch);
        return alle.ConvertAll(v => new Ablageversion(v.Nummer, v.Zeitpunkt, Name(namen, v.HandelndePersonId), v.Groesse));
    }

    /// <summary>Inhalt zum Öffnen; ohne Nummer die neueste Fassung.</summary>
    public async Task<Ablageinhalt> OeffnenAsync(Guid datei, int? nummer = null, CancellationToken abbruch = default)
    {
        var (d, _, _) = await DateiAsync(datei, false, abbruch);
        var v = await db.Q<Dateiversion>().AsNoTracking().Where(x => x.DateiId == datei && (nummer == null || x.Nummer == nummer)).OrderByDescending(x => x.Nummer).FirstOrDefaultAsync(abbruch) ?? throw Unbekannt();
        return new(d.Name, v.Medientyp, v.Inhalt);
    }

    /// <summary>Jede Änderung läuft unter einer Sperre, damit Namen im Ordner eindeutig bleiben und kein Ordner verschwindet, in den gerade jemand ablegt.</summary>
    private async Task<NaechsteSchritte> AendernAsync(Func<Task<string>> aktion, CancellationToken abbruch)
    {
        db.NeuBeginnen();
        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.SperrenAsync(Sperre, abbruch);
        var text = await aktion();
        await db.SaveChangesAsync(abbruch);
        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        return NaechsteSchritte.Mit(text);
    }

    private static bool Gleich(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public Task<NaechsteSchritte> HochladenAsync(Guid ordner, IReadOnlyList<Ablagedatei> dateien, CancellationToken abbruch = default) => AendernAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(dateien);
        var k = Schreibbar(await BaumAsync(abbruch), ordner);
        if (dateien.Count is 0 or > Ablageregeln.HoechstensDateien)
        {
            throw new FachlicherFehler("DATEIEN_ANZAHL", $"Bitte eine bis {Ablageregeln.HoechstensDateien} Dateien wählen.");
        }

        var geprueft = dateien.Select(Ablageregeln.Pruefen).ToList();   // erst alle prüfen, dann alle ablegen
        if (geprueft.GroupBy(d => d.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } doppelt)
        {
            throw new FachlicherFehler("NAME_DOPPELT", $"„{doppelt.Key}“ ist zweimal dabei.");
        }

        var da = await In(k.Id).Where(d => d.BeendetDurchId == null).ToListAsync(abbruch);
        var vorgang = db.NeuerVorgang("Datei abgelegt", ausfuehrung, zeit);
        var (neu, fassungen, gleich, bytes) = (0, 0, 0, 0L);
        foreach (var g in geprueft)
        {
            var datei = da.FirstOrDefault(d => Gleich(d.Name, g.Name));
            var nummer = 1;
            if (datei is null)
            {
                datei = new Datei { Name = g.Name, EinheitId = k.Einheit, OrdnerId = k.Einheit is null ? k.Id : null };
                datei.AngelegtVon(vorgang);
                db.Add(datei);
                neu++;
            }
            else
            {
                var letzte = await db.Q<Dateiversion>().AsNoTracking().Where(v => v.DateiId == datei.Id).OrderByDescending(v => v.Nummer).FirstAsync(abbruch);
                if (letzte.Inhalt.AsSpan().SequenceEqual(g.Inhalt))
                {
                    gleich++;
                    continue;
                }

                nummer = letzte.Nummer + 1;
                fassungen++;
            }

            var version = new Dateiversion { DateiId = datei.Id, Nummer = nummer, Medientyp = g.Medientyp, Inhalt = g.Inhalt, Text = Dateitext.Lesen(g, pdf is null ? null : pdf.Lesen) };
            version.Durch(vorgang);
            db.Add(version);
            bytes += g.Inhalt.Length;
        }

        Ablageregeln.PasstHinein(await SpeicherAsync(abbruch), bytes);

        return string.Join(" ", new[]
        {
            neu switch { 0 => null, 1 => "1 Datei ist abgelegt.", _ => $"{neu} Dateien sind abgelegt." },
            fassungen switch { 0 => null, 1 => "1 Datei hat eine neue Version.", _ => $"{fassungen} Dateien haben eine neue Version." },
            gleich switch { 0 => null, 1 => "1 Datei lag schon unverändert hier.", _ => $"{gleich} Dateien lagen schon unverändert hier." },
        }.OfType<string>());
    }, abbruch);

    private static void NameFrei(Dictionary<Guid, Knoten> baum, IEnumerable<Ordner> geschwister, string name)
    {
        if (geschwister.FirstOrDefault(o => Gleich(o.Name, name)) is { } da)
        {
            throw new FachlicherFehler("NAME_VERGEBEN", baum.ContainsKey(da.Id) ? $"Einen Ordner „{name}“ gibt es hier schon." : "Dieser Name geht hier nicht, bitte einen anderen wählen.");
        }
    }

    private Task<List<Ordner>> UnterAsync(Guid id, CancellationToken abbruch) => db.Q<Ordner>().Where(o => o.BeendetDurchId == null && (o.EinheitId == id || o.UebergeordneterOrdnerId == id)).ToListAsync(abbruch);

    public Task<NaechsteSchritte> OrdnerAnlegenAsync(Guid ueber, string name, bool vertraulich, CancellationToken abbruch = default) => AendernAsync(async () =>
    {
        var baum = await BaumAsync(abbruch);
        var k = Schreibbar(baum, ueber);
        name = Ablageregeln.Name(name);
        if (k.Weg.Count >= Ablageregeln.HoechstensEbenen)
        {
            throw new FachlicherFehler("ZU_TIEF", $"Ordner gehen höchstens {Ablageregeln.HoechstensEbenen} Ebenen tief.");
        }

        NameFrei(baum, await UnterAsync(ueber, abbruch), name);
        var o = new Ordner { Name = name, NurLeitung = vertraulich && !k.NurLeitung, EinheitId = k.Einheit, UebergeordneterOrdnerId = k.Einheit is null ? k.Id : null };
        o.AngelegtVon(db.NeuerVorgang("Ordner angelegt", ausfuehrung, zeit));
        db.Add(o);
        return $"Der Ordner „{name}“ ist angelegt.";
    }, abbruch);

    /// <summary>Ein selbst angelegter Ordner; die obersten heißen wie ihre Einheit.</summary>
    private async Task<Ordner> EigenerAsync(Dictionary<Guid, Knoten> baum, Guid id, CancellationToken abbruch) => Schreibbar(baum, id).Einheit is null
        ? await db.Q<Ordner>().FirstAsync(o => o.Id == id, abbruch) : throw new FachlicherFehler("OBERSTER_ORDNER", "Der oberste Ordner gehört zur Abteilung, Gruppe oder zum Gremium und heißt wie sie.");

    public Task<NaechsteSchritte> OrdnerUmbenennenAsync(Guid ordner, string name, CancellationToken abbruch = default) => AendernAsync(async () =>
    {
        var baum = await BaumAsync(abbruch);
        var o = await EigenerAsync(baum, ordner, abbruch);
        name = Ablageregeln.Name(name);
        NameFrei(baum, (await UnterAsync(baum[ordner].UeberId!.Value, abbruch)).Where(x => x.Id != ordner), name);
        o.Name = name;
        o.GeaendertVon(db.NeuerVorgang("Ordner umbenannt", ausfuehrung, zeit));
        return $"Der Ordner heißt jetzt „{name}“.";
    }, abbruch);

    public Task<NaechsteSchritte> OrdnerEntfernenAsync(Guid ordner, CancellationToken abbruch = default) => AendernAsync(async () =>
    {
        var baum = await BaumAsync(abbruch);
        var o = await EigenerAsync(baum, ordner, abbruch);
        var dateien = await In(ordner).ToListAsync(abbruch);
        if (dateien.Any(d => !d.Beendet) || (await UnterAsync(ordner, abbruch)).Count > 0)
        {
            throw new FachlicherFehler("ORDNER_NICHT_LEER", $"Im Ordner „{o.Name}“ liegt noch etwas. Bitte Dateien und Unterordner zuerst verschieben oder löschen.");
        }

        var vorgang = db.NeuerVorgang("Ordner entfernt", ausfuehrung, zeit);
        foreach (var d in dateien)
        {
            // Der Papierkorb zieht eine Ebene höher, sonst ließe sich daraus nichts mehr holen
            (d.EinheitId, d.OrdnerId) = (o.EinheitId, o.UebergeordneterOrdnerId);
            d.GeaendertVon(vorgang);
        }

        o.BeendetVon(vorgang);
        return $"Der Ordner „{o.Name}“ ist entfernt.";
    }, abbruch);

    public Task<NaechsteSchritte> DateiAendernAsync(Guid datei, string name, Guid ordner, CancellationToken abbruch = default) => AendernAsync(async () =>
    {
        var (d, von, baum) = await DateiAsync(datei, true, abbruch);
        var nach = Schreibbar(baum, ordner);
        name = Ablageregeln.NeuerName(d.Name, name);
        if (d.Beendet)
        {
            throw Unbekannt();
        }

        if ((await In(ordner).Where(x => x.Id != datei && x.BeendetDurchId == null).Select(x => x.Name).ToListAsync(abbruch)).Any(x => Gleich(x, name)))
        {
            throw new FachlicherFehler("NAME_VERGEBEN", $"In „{nach.Name}“ liegt schon eine Datei „{name}“.");
        }

        (d.Name, d.EinheitId, d.OrdnerId) = (name, nach.Einheit, nach.Einheit is null ? nach.Id : null);
        d.GeaendertVon(db.NeuerVorgang(von.Id == nach.Id ? "Datei umbenannt" : "Datei verschoben", ausfuehrung, zeit));
        return von.Id == nach.Id ? $"Die Datei heißt jetzt „{name}“." : $"„{name}“ liegt jetzt in {Pfad(baum, nach)}.";
    }, abbruch);

    public Task<NaechsteSchritte> InPapierkorbAsync(Guid datei, CancellationToken abbruch = default) => AendernAsync(async () =>
    {
        var (d, _, _) = await DateiAsync(datei, true, abbruch);
        if (!d.Beendet)
        {
            d.BeendetVon(db.NeuerVorgang("Datei in den Papierkorb gelegt", ausfuehrung, zeit));
        }

        return $"„{d.Name}“ liegt im Papierkorb und lässt sich {Ablageregeln.PapierkorbTage} Tage lang zurückholen.";
    }, abbruch);

    public Task<NaechsteSchritte> WiederherstellenAsync(Guid datei, CancellationToken abbruch = default) => AendernAsync(async () =>
    {
        var (d, k, _) = await DateiAsync(datei, true, abbruch);
        if (d.Beendet)
        {
            var namen = await In(k.Id).Where(x => x.BeendetDurchId == null).Select(x => x.Name).ToListAsync(abbruch);
            var (stamm, endung) = (Path.GetFileNameWithoutExtension(d.Name), Path.GetExtension(d.Name));
            stamm = stamm.Length > 90 ? stamm[..90] : stamm;
            for (var n = 1; namen.Any(x => Gleich(x, d.Name)); n++)
            {
                d.Name = $"{stamm} (zurückgeholt{(n > 1 ? $" {n}" : "")}){endung}";
            }

            (d.BeendetDurch, d.BeendetDurchId) = (null, null);
            d.GeaendertVon(db.NeuerVorgang("Datei wiederhergestellt", ausfuehrung, zeit));
        }

        return $"„{d.Name}“ ist wieder da.";
    }, abbruch);

    /// <summary>Tägliche Automatik: Was länger als die Frist im Papierkorb liegt, wird mit allen Versionen endgültig gelöscht.</summary>
    public async Task<int> PapierkorbLeerenAsync(CancellationToken abbruch = default)
    {
        var grenze = zeit.GetUtcNow().AddDays(-Ablageregeln.PapierkorbTage);
        db.NeuBeginnen();
        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.SperrenAsync(Sperre, abbruch);
        var ids = await db.Q<Datei>().Where(d => d.BeendetDurch != null && d.BeendetDurch.Zeitpunkt <= grenze).Select(d => d.Id).ToListAsync(abbruch);
        var linkgrenze = Heute.AddDays(-(await Verein.VereinsprofilDienst.ProfilAsync(db, Heute, abbruch)).Fristen.Nachrichten);
        var links = db.Q<Dateifreigabe>().Where(f => ids.Contains(f.DateiId) || f.GueltigBis < linkgrenze);
        await db.Q<Freigabeabruf>().Where(a => links.Any(f => f.Id == a.DateifreigabeId)).ExecuteDeleteAsync(abbruch);
        await links.ExecuteDeleteAsync(abbruch);
        if (ids.Count > 0)
        {
            await db.Q<Dateiversion>().Where(v => ids.Contains(v.DateiId)).ExecuteDeleteAsync(abbruch);
            await db.Q<Domain.Repertoire.Auffuehrungsrecht>().Where(r => r.DateiId != null && ids.Contains(r.DateiId.Value)).ExecuteUpdateAsync(x => x.SetProperty(r => r.DateiId, (Guid?)null), abbruch);
            await db.Q<Datei>().Where(d => ids.Contains(d.Id)).ExecuteDeleteAsync(abbruch);
            db.Add(Vorgang.Neu("Papierkorb der Ablage geleert", zeit.GetUtcNow(), Kanal.Automatik, regel: $"Papierkorb {Ablageregeln.PapierkorbTage} Tage", grund: $"{ids.Count} Dateien"));
            await db.SaveChangesAsync(abbruch);
        }

        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        return ids.Count;
    }
}
