using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Repertoire;
using VereinPerfekt.Application.Teilhabe;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Regie;
using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Application.Regie;

public sealed record Regieeinstellung(int AbsenkungDb, int BlendeMillisekunden, int HoechstlautstaerkeProzent, Jingleausloesung Ausloesung, TimeOnly? RuheVon, TimeOnly? RuheBis, Toranimation Toranimation);

public sealed record Klangzeile(Guid Id, string Bezeichnung, Klangart Art, string Urheber, Musiklizenz Lizenz, string? Quelle, bool GemaPflichtig, bool Serverdatei, int? DauerSekunden = null);

public sealed record Klangangaben(string Bezeichnung, Klangart Art, string Urheber, Musiklizenz Lizenz, string? Quelle, bool GemaPflichtig, int? DauerSekunden = null);

public sealed record Jinglezeile(Spielereignisart Ereignis, Guid? MannschaftId, Guid? KlangId, Klangmuster? Muster);

/// <param name="Einsaetze">Wie oft das Stück beim Turnier lief.</param>
public sealed record Nutzungszeile(Klangzeile Klang, int Einsaetze, DateTimeOffset Zuletzt);

public sealed record Regieansicht(string Name, Regieeinstellung Einstellung, IReadOnlyList<Klangzeile> Klaenge, IReadOnlyList<Jinglezeile> Jingles, IReadOnlyList<MannschaftAnsicht> Mannschaften,
    IReadOnlyList<Nutzungszeile> Nutzung, string? Pultpfad);

/// <summary>Ereignis mit den öffentlichen Namen (bei Einzelturnieren ohne Einwilligung nur die Startnummer).</summary>
public sealed record Regieereignis(Spielereignis Ereignis, int Feld, string Heim, string Gast, Guid? MannschaftId)
{
    public string? Mannschaft => Ereignis.Heim switch { true => Heim, false => Gast, _ => null };

    /// <summary>Schlachtruf der Mannschaft zum Ansagen am Pult (FA-815).</summary>
    public string? Schlachtruf { get; init; }
}

/// <summary>Was die Monitore gerade groß zeigen.</summary>
public sealed record Monitoreinblendung(Regieereignis? Tor, string? Durchsage, DateTimeOffset? DurchsageBis, Toranimation Animation);

/// <summary>Stand für das Pult.</summary>
public sealed record Pultstand(string Name, DateTimeOffset Jetzt, Regieeinstellung Einstellung, DateTimeOffset? RuheVon, DateTimeOffset? RuheBis, IReadOnlyList<Klangzeile> Klaenge, IReadOnlyList<Jinglezeile> Jingles,
    IReadOnlyList<Regieereignis> Ereignisse, IReadOnlyList<SpielAnsicht> Naechste, IReadOnlyList<HinweisAnsicht> Hinweise, string? Musikhinweis);

/// <summary>
/// Hallenregie (Modul 26): Klänge, Jingles und Durchsagen eines Turniers. Einrichten darf die Turnierleitung; das Pult arbeitet mit einem Link ohne
/// Konto (FA-2609) und sieht nur, was öffentlich ist.
/// </summary>
public sealed class RegieDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, TurnierDienst turniere, MonitorDienst monitore, Turnierereignisse ereignisse, IMedienordner medien, IFeldschutz schutz)
{
    public const int DurchsageHoechstens = 300;

    // ---- Einrichten ----

    public async Task<Regieansicht> AnsichtAsync(Guid turnierId, CancellationToken abbruch = default)
    {
        (await turniere.DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        var a = await turniere.EigeneAnsichtAsync(turnierId, abbruch);
        var nutzung = await db.Q<Klangeinsatz>().Where(e => e.TurnierId == turnierId).GroupBy(e => e.KlangId)
            .Select(g => new { g.Key, Zahl = g.Count(), Zuletzt = g.Max(e => e.Vorgang.Zeitpunkt) }).ToListAsync(abbruch);
        var ids = nutzung.Select(n => n.Key).ToList();
        var gespielt = (await Zeilen(db.Q<Klang>().Where(k => ids.Contains(k.Id))).ToListAsync(abbruch)).ToDictionary(k => k.Id);   // auch entfernte
        return new(a.Name, await EinstellungAsync(turnierId, abbruch), await KlaengeAsync(abbruch), await JinglesAsync(turnierId, abbruch), a.Mannschaften,
            nutzung.Select(n => new Nutzungszeile(gespielt[n.Key], n.Zahl, n.Zuletzt)).OrderByDescending(n => n.Klang.GemaPflichtig).ThenBy(n => n.Klang.Bezeichnung, StringComparer.CurrentCulture).ToList(),
            await db.Q<Zugangslink>().AsNoTracking().FirstOrDefaultAsync(z => z.TurnierId == turnierId && z.Art == Zugangslinkart.Regie && z.BeendetDurchId == null, abbruch) is { } link
                ? $"regie/{Turniercodes.Klartext(schutz, link)}" : null);
    }

    /// <summary>
    /// Gespielte Titel, die zur GEMA gehören, in derselben Ausgabe wie die Musikfolge eines Konzerts (FA-2709): je Einsatz eine Zeile in der Reihenfolge des Abspielens, denn die Vorlage kennt keine Anzahl.
    /// ⚑ Ob ein Turnier zu melden ist, klärt der Verein mit der GEMA.
    /// </summary>
    public async Task<(byte[] Inhalt, string Art, string Name)> MusikfolgeAsync(Guid turnierId, Musikfolgenformat format, CancellationToken abbruch = default)
    {
        (await turniere.DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        var a = await turniere.EigeneAnsichtAsync(turnierId, abbruch);
        var gespielt = await db.Q<Klangeinsatz>().Where(e => e.TurnierId == turnierId).OrderBy(e => e.Vorgang.Zeitpunkt).ThenBy(e => e.Id).Select(e => new { e.Id, e.KlangId }).ToListAsync(abbruch);
        var ids = gespielt.Select(e => e.KlangId).ToHashSet();
        var klaenge = (await Zeilen(db.Q<Klang>().Where(k => k.GemaPflichtig && ids.Contains(k.Id))).ToListAsync(abbruch)).ToDictionary(k => k.Id);
        var titel = gespielt.Where(e => klaenge.ContainsKey(e.KlangId)).Select(e =>
        {
            var k = klaenge[e.KlangId];
            bool? imHandel = k.Lizenz switch { Musiklizenz.Gekauft => true, Musiklizenz.EigeneAufnahme => false, _ => null };
            return new Musiktitel(e.Id, k.Id, k.Bezeichnung, null, [new(k.Urheber, null, k.Urheber)], [], [], null, null, k.DauerSekunden, null, null, null, false, new(Tontraeger: true, ImHandel: imHandel),
                k.DauerSekunden is null ? [new("Dauer", true)] : []);
        }).ToList();
        return titel.Count == 0 ? throw new FachlicherFehler("KEINE_MUSIK", "Bei diesem Turnier lief noch kein Titel, der zur GEMA-Meldung gehört.")
            : await MusikfolgeDienst.AusgebenAsync(db, format, new(a.Name, a.Datum, a.Ort), titel, false, $"musikfolge-turnier-{a.Datum:yyyy-MM-dd}{(titel.Any(t => t.Fehlt.Count > 0) ? "-unvollstaendig" : "")}", abbruch);
    }

    /// <summary>Hinterlegte Vorlage der GEMA, sonst <c>null</c>.</summary>
    public Task<Vorlagenstand?> VorlageAsync(CancellationToken abbruch = default) => MeldefristDienst.VorlageAsync(db, abbruch);

    public async Task<NaechsteSchritte> EinstellenAsync(Guid turnierId, Regieeinstellung e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        (await turniere.DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        if (e.AbsenkungDb is < 6 or > 60 || e.BlendeMillisekunden is < 50 or > 5000 || e.HoechstlautstaerkeProzent is < 10 or > 100)
        {
            throw new FachlicherFehler("EINSTELLUNG", "Absenkung 6 bis 60 dB, Blende 50 bis 5.000 Millisekunden, Höchstlautstärke 10 bis 100 Prozent.");
        }

        if (e.RuheVon is null != e.RuheBis is null || e.RuheVon >= e.RuheBis)
        {
            throw new FachlicherFehler("RUHEZEIT", "Bitte Beginn und Ende der ruhigen Zeit angeben, das Ende nach dem Beginn.");
        }

        var vorgang = db.NeuerVorgang("Hallenregie eingestellt", ausfuehrung, zeit);
        var r = await db.Q<Hallenregie>().FirstOrDefaultAsync(x => x.TurnierId == turnierId, abbruch);
        if (r is null)
        {
            r = new Hallenregie { TurnierId = turnierId };
            r.AngelegtVon(vorgang);
            db.Add(r);
        }
        else
        {
            r.GeaendertVon(vorgang);
        }

        (r.AbsenkungDb, r.BlendeMillisekunden, r.HoechstlautstaerkeProzent, r.Ausloesung, r.RuheVon, r.RuheBis) =
            (e.AbsenkungDb, e.BlendeMillisekunden, e.HoechstlautstaerkeProzent, e.Ausloesung, e.RuheVon, e.RuheBis);
        var t = await db.Q<Turnier>().SingleAsync(x => x.Id == turnierId, abbruch);
        if (t.Toranimation != e.Toranimation)
        {
            t.Toranimation = e.Toranimation;
            t.GeaendertVon(vorgang);
        }

        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(turnierId);
        return Schritte(turnierId, "Gespeichert. Pult und Monitore übernehmen es sofort.");
    }

    public async Task<NaechsteSchritte> HochladenAsync(Guid turnierId, Klangangaben e, byte[] inhalt, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(inhalt);
        (await turniere.DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        if (inhalt.Length > Klang.HoechstensBytes)
        {
            throw new FachlicherFehler("DATEI_ZU_GROSS", $"Eine Datei darf höchstens {Klang.HoechstensBytes / 1024 / 1024} MB groß sein.");
        }

        var format = Regieregeln.Format(inhalt) ?? throw new FachlicherFehler("FORMAT_UNBEKANNT", "Bitte eine Datei als MP3, OGG, WAV oder M4A wählen.");
        var k = new Klang { Format = format, Inhalt = inhalt };
        Uebertragen(k, Geprueft(e));
        k.AngelegtVon(db.NeuerVorgang("Klang hochgeladen", ausfuehrung, zeit));
        db.Add(k);
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(turnierId);
        return Schritte(turnierId, $"„{k.Bezeichnung}“ ist da.");
    }

    /// <summary>Titel, Urheber und Lizenz nachtragen oder berichtigen, z. B. bei einer Datei aus dem Serverordner (FA-2612).</summary>
    public async Task<NaechsteSchritte> AngabenAendernAsync(Guid turnierId, Guid klangId, Klangangaben e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        (await turniere.DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        var k = await db.Q<Klang>().FirstOrDefaultAsync(x => x.Id == klangId && x.BeendetDurchId == null, abbruch) ?? throw Unbekannt();
        Uebertragen(k, Geprueft(e));
        k.GeaendertVon(db.NeuerVorgang("Angaben zum Klang geändert", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(turnierId);
        return Schritte(turnierId, $"Die Angaben zu „{k.Bezeichnung}“ sind gespeichert.");
    }

    private static Klangangaben Geprueft(Klangangaben e)
    {
        var quelle = VersammlungsDienst.Leer(e.Quelle);
        if (Regieregeln.Quellenmangel(e.Lizenz, quelle) is { } mangel)
        {
            throw new FachlicherFehler("QUELLE_FEHLT", mangel);
        }

        if (e.DauerSekunden is < 1 or > 86_400)
        {
            throw new FachlicherFehler("DAUER", "Bitte die Dauer als Minuten und Sekunden angeben, z. B. 3:45.");
        }

        if (quelle?.Length > 400)
        {
            throw new FachlicherFehler("ZU_LANG", "Die Quelle darf höchstens 400 Zeichen haben.");
        }

        return e with
        {
            Quelle = quelle, Bezeichnung = VersammlungsDienst.Kurz(e.Bezeichnung, "Bitte einen Titel angeben."), Urheber = VersammlungsDienst.Kurz(e.Urheber, "Bitte angeben, von wem das Stück ist."),
        };
    }

    internal static void Uebertragen(Klang k, Klangangaben e) =>
        (k.Bezeichnung, k.Art, k.Urheber, k.Lizenz, k.Quelle, k.GemaPflichtig, k.DauerSekunden) = (e.Bezeichnung, e.Art, e.Urheber, e.Lizenz, e.Quelle, e.GemaPflichtig, e.DauerSekunden);

    /// <summary>Nimmt einen Klang aus dem Angebot; Zuordnungen fallen auf den eingebauten Klang zurück, die Nutzungsliste bleibt.</summary>
    public async Task<NaechsteSchritte> EntfernenAsync(Guid turnierId, Guid klangId, CancellationToken abbruch = default)
    {
        (await turniere.DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        var k = await db.Q<Klang>().FirstOrDefaultAsync(x => x.Id == klangId && x.BeendetDurchId == null, abbruch) ?? throw Unbekannt();
        db.RemoveRange(await db.Q<Jinglezuordnung>().Where(j => j.KlangId == klangId).ToListAsync(abbruch));
        k.BeendetVon(db.NeuerVorgang("Klang entfernt", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(turnierId);
        return Schritte(turnierId, $"„{k.Bezeichnung}“ ist entfernt.");
    }

    /// <summary>Legt den Klang zu einem Ereignis fest; ohne Klang und Muster gilt wieder die Vorgabe.</summary>
    public async Task<NaechsteSchritte> ZuordnenAsync(Guid turnierId, Jinglezeile e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        (await turniere.DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        if (e.KlangId is not null && e.Muster is not null)
        {
            throw new FachlicherFehler("KLANG_UNGUELTIG", "Bitte entweder eine Datei oder einen eingebauten Klang wählen.");
        }

        if (e.KlangId is { } klang && !await db.Q<Klang>().AnyAsync(k => k.Id == klang && k.BeendetDurchId == null, abbruch))
        {
            throw Unbekannt();
        }

        if (e.MannschaftId is { } m && (e.Ereignis != Spielereignisart.Tor || !await db.Q<Turniermannschaft>().AnyAsync(x => x.Id == m && x.TurnierId == turnierId && x.BeendetDurchId == null, abbruch)))
        {
            throw new FachlicherFehler("MANNSCHAFT_UNGUELTIG", "Einen eigenen Jingle gibt es für Tore einer Mannschaft dieses Turniers.");
        }

        var vorgang = db.NeuerVorgang("Jingle zugeordnet", ausfuehrung, zeit);
        var j = await db.Q<Jinglezuordnung>().FirstOrDefaultAsync(x => x.TurnierId == turnierId && x.Ereignis == e.Ereignis && x.TurniermannschaftId == e.MannschaftId, abbruch);
        if (e.KlangId is null && e.Muster is null)
        {
            if (j is not null)
            {
                db.Remove(j);
            }
        }
        else
        {
            if (j is null)
            {
                j = new Jinglezuordnung { TurnierId = turnierId, Ereignis = e.Ereignis, TurniermannschaftId = e.MannschaftId };
                j.AngelegtVon(vorgang);
                db.Add(j);
            }
            else
            {
                j.GeaendertVon(vorgang);
            }

            (j.KlangId, j.Muster) = (e.KlangId, e.Muster);
        }

        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(turnierId);
        return Schritte(turnierId, "Der Jingle ist zugeordnet.");
    }

    /// <summary>Link für das Gerät am Mischpult (FA-2609); ein neuer Link ersetzt den alten.</summary>
    public async Task<Ergebnis<string>> PultLinkAsync(Guid turnierId, CancellationToken abbruch = default)
    {
        (await turniere.DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        var vorgang = db.NeuerVorgang("Link für das Medienpult erzeugt", ausfuehrung, zeit);
        foreach (var alt in await db.Q<Zugangslink>().Where(z => z.TurnierId == turnierId && z.Art == Zugangslinkart.Regie && z.BeendetDurchId == null).ToListAsync(abbruch))
        {
            alt.SperrenVon(vorgang);
        }

        var code = Turniercodes.Neu(Turniercodes.Geraetelaenge);
        db.Add(Turniercodes.Geraet(schutz, turnierId, Zugangslinkart.Regie, null, vorgang, code));
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(turnierId);
        return new($"regie/{code}", NaechsteSchritte.Mit("Der Link ist bereit. Bitte am Gerät öffnen, das an der Lautsprecheranlage hängt."));
    }

    // ---- Pult (mit Link) ----

    public async Task<Guid?> TurnierAsync(string code, CancellationToken abbruch = default) => (await turniere.GeraetAsync(code, Zugangslinkart.Regie, abbruch))?.TurnierId;

    public async Task<Pultstand> PultAsync(string code, CancellationToken abbruch = default)
    {
        var (turnierId, _) = await LinkAsync(code, abbruch);
        medien.Nachsehen();
        var (a, jetzt) = (await turniere.AnsichtAsync(turnierId, abbruch), zeit.GetUtcNow());
        var e = await EinstellungAsync(turnierId, abbruch);
        DateTimeOffset? Am(TimeOnly? um) => um is { } u ? Domain.Karten.Kartenregeln.Beginn(a.Datum, u) : null;
        return new(a.Name, jetzt, e, Am(e.RuheVon), Am(e.RuheBis), await KlaengeAsync(abbruch), await JinglesAsync(turnierId, abbruch), await EreignisseAsync(a, jetzt, abbruch),
            a.Spiele.Where(s => !s.Gespielt).OrderBy(s => s.Beginn).ThenBy(s => s.Feld).Take(4).ToList(), await monitore.HinweiseAsync(turnierId, true, abbruch), medien.Hinweis);
    }

    /// <returns>Entweder der Inhalt oder der Pfad einer Datei im Medienordner.</returns>
    public async Task<(Klangformat Format, byte[]? Inhalt, string? Pfad)> DateiAsync(string code, Guid klangId, CancellationToken abbruch = default)
    {
        await LinkAsync(code, abbruch);
        var k = await db.Q<Klang>().AsNoTracking().Where(x => x.Id == klangId && x.BeendetDurchId == null).Select(x => new { x.Format, x.Inhalt, x.Datei }).FirstOrDefaultAsync(abbruch) ?? throw Unbekannt();
        return k.Datei is { } datei
            ? (k.Format, null, medien.Pfad(datei) ?? throw new FachlicherFehler("DATEI_FEHLT", "Diese Datei liegt nicht mehr auf dem Server."))
            : (k.Format, k.Inhalt, null);
    }

    /// <summary>Die Durchsage steht sofort als Text auf allen Monitoren, auch wenn die Regie selbst spricht.</summary>
    public async Task DurchsagenAsync(string code, string? text, CancellationToken abbruch = default)
    {
        var (turnierId, link) = await LinkAsync(code, abbruch);
        if (VersammlungsDienst.Leer(text) is not { Length: <= DurchsageHoechstens } kurz)
        {
            throw new FachlicherFehler("TEXT_UNGUELTIG", $"Eine Durchsage hat 1 bis {DurchsageHoechstens} Zeichen.");
        }

        var d = new Durchsage { TurnierId = turnierId, Text = kurz };
        d.Durch(db.NeuerVorgang("Durchsage", ausfuehrung, zeit, zugangslink: link));
        db.Add(d);
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(turnierId);
    }

    public async Task GespieltAsync(string code, Guid klangId, CancellationToken abbruch = default)
    {
        var (turnierId, link) = await LinkAsync(code, abbruch);
        if (!await db.Q<Klang>().AnyAsync(k => k.Id == klangId, abbruch))
        {
            throw Unbekannt();
        }

        var e = new Klangeinsatz { TurnierId = turnierId, KlangId = klangId };
        e.Durch(db.NeuerVorgang("Klang gespielt", ausfuehrung, zeit, zugangslink: link));
        db.Add(e);
        await db.SaveChangesAsync(abbruch);
    }

    // ---- Monitor (öffentlich) ----

    /// <param name="felder">Nur Tore auf diesen Feldern; leer = alle.</param>
    public async Task<Monitoreinblendung> EinblendungAsync(Turnieransicht a, IReadOnlySet<int> felder, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(felder);
        var jetzt = zeit.GetUtcNow();
        var e = await EinstellungAsync(a.Id, abbruch);
        var tor = e.Toranimation == Toranimation.Aus ? null
            : (await EreignisseAsync(a, jetzt, abbruch)).LastOrDefault(x => x.Ereignis.Art == Spielereignisart.Tor && (felder.Count == 0 || felder.Contains(x.Feld)));
        var ab = jetzt.AddMinutes(-1);
        var d = await db.Q<Durchsage>().AsNoTracking().Where(x => x.TurnierId == a.Id && x.Vorgang.Zeitpunkt > ab).OrderByDescending(x => x.Vorgang.Zeitpunkt).ThenByDescending(x => x.Id)
            .Select(x => new { x.Text, x.Vorgang.Zeitpunkt }).FirstOrDefaultAsync(abbruch);
        var bis = d is null ? (DateTimeOffset?)null : d.Zeitpunkt + Regieregeln.Lesezeit(d.Text);
        var ruhig = Regieregeln.Ruhig(e.RuheVon, e.RuheBis, TimeOnly.FromDateTime(Vereinszeit.Lokal(jetzt)));
        return new(tor, bis > jetzt ? d!.Text : null, bis, ruhig && e.Toranimation == Toranimation.Bewegt ? Toranimation.Ruhig : e.Toranimation);
    }

    // ---- Gemeinsames ----

    private async Task<IReadOnlyList<Regieereignis>> EreignisseAsync(Turnieransicht a, DateTimeOffset jetzt, CancellationToken abbruch)
    {
        var ab = jetzt - Regieregeln.Frisch;
        var spiele = a.Spiele.ToDictionary(s => s.Id);
        var ids = spiele.Keys.ToList();
        var anpfiffe = (await db.Q<Spielablauf>().AsNoTracking().Where(x => ids.Contains(x.SpielId) && x.Art == Ablaufart.Anpfiff && x.Geschehen >= ab).ToListAsync(abbruch))
            .Select(x => new Regieereignis(new(x.Id, Spielereignisart.Anpfiff, null, 0, 0, x.Geschehen), spiele[x.SpielId].Feld, spiele[x.SpielId].HeimText, spiele[x.SpielId].GastText, null)).ToList();
        var bewegt = await db.Q<Ergebnismeldung>().Where(m => ids.Contains(m.SpielId) && m.Vorgang.Zeitpunkt >= ab).Select(m => m.SpielId).Distinct().ToListAsync(abbruch);
        if (bewegt.Count == 0)
        {
            return anpfiffe;
        }

        var meldungen = await db.Q<Ergebnismeldung>().AsNoTracking().Include(m => m.Vorgang).Where(m => bewegt.Contains(m.SpielId)).ToListAsync(abbruch);
        return meldungen.GroupBy(m => m.SpielId).SelectMany(g =>
        {
            var s = spiele[g.Key];
            return Spielereignisse.Ableiten(g.OrderBy(m => m.Vorgang.Zeitpunkt).ThenBy(m => m.Id)
                    .Select(m => new Spielmeldung(m.Id, m.Art, m.ToreHeim, m.ToreGast, m.Vorgang.Zeitpunkt, m.Vorgang.Grund is not null)))
                .Select(e => e.Art == Spielereignisart.Spielende && s.Bezeichnung == "Finale" ? e with { Art = Spielereignisart.Turniersieg } : e)
                .Select(e => new Regieereignis(e, s.Feld, s.HeimText, s.GastText, e.Heim switch { true => s.Heim, false => s.Gast, _ => null })
                { Schlachtruf = a.Zeichen(e.Heim switch { true => s.Heim, false => s.Gast, _ => null })?.Schlachtruf });
        }).Concat(anpfiffe).Where(e => e.Ereignis.Zeitpunkt >= ab).OrderBy(e => e.Ereignis.Zeitpunkt).ToList();
    }

    private async Task<Regieeinstellung> EinstellungAsync(Guid turnierId, CancellationToken abbruch)
    {
        var r = await db.Q<Hallenregie>().AsNoTracking().FirstOrDefaultAsync(x => x.TurnierId == turnierId, abbruch) ?? new Hallenregie();
        var animation = await db.Q<Turnier>().Where(t => t.Id == turnierId).Select(t => t.Toranimation).FirstOrDefaultAsync(abbruch);
        return new(r.AbsenkungDb, r.BlendeMillisekunden, r.HoechstlautstaerkeProzent, r.Ausloesung, r.RuheVon, r.RuheBis, animation);
    }

    private async Task<IReadOnlyList<Klangzeile>> KlaengeAsync(CancellationToken abbruch) =>
        (await Zeilen(db.Q<Klang>().Where(k => k.BeendetDurchId == null)).ToListAsync(abbruch)).OrderBy(k => k.Art).ThenBy(k => k.Bezeichnung, StringComparer.CurrentCulture).ToList();

    /// <summary>Ohne den Inhalt: Dateien sind groß.</summary>
    private static IQueryable<Klangzeile> Zeilen(IQueryable<Klang> klaenge) => klaenge.Select(k => new Klangzeile(k.Id, k.Bezeichnung, k.Art, k.Urheber, k.Lizenz, k.Quelle, k.GemaPflichtig, k.Datei != null, k.DauerSekunden));

    private async Task<IReadOnlyList<Jinglezeile>> JinglesAsync(Guid turnierId, CancellationToken abbruch)
    {
        var liste = await db.Q<Jinglezuordnung>().AsNoTracking().Where(j => j.TurnierId == turnierId).Select(j => new Jinglezeile(j.Ereignis, j.TurniermannschaftId, j.KlangId, j.Muster)).ToListAsync(abbruch);
        return [.. liste, .. Enum.GetValues<Spielereignisart>().Where(a => !liste.Any(j => j.Ereignis == a && j.MannschaftId is null)).Select(a => new Jinglezeile(a, null, null, Regieregeln.Vorgabe(a)))];
    }

    private async Task<(Guid TurnierId, Guid Link)> LinkAsync(string code, CancellationToken abbruch) =>
        await turniere.GeraetAsync(code, Zugangslinkart.Regie, abbruch) is { TurnierId: { } t } z ? (t, z.Id)
            : throw new FachlicherFehler("LINK_UNGUELTIG", "Dieser Link für das Medienpult gilt nicht mehr. Bitte bei der Turnierleitung einen neuen holen.");

    private static FachlicherFehler Unbekannt() => new("KLANG_UNBEKANNT", "Diesen Klang gibt es nicht (mehr).");

    private static NaechsteSchritte Schritte(Guid turnierId, string meldung) => NaechsteSchritte.Mit(meldung, new Folgeschritt("Zum Turnier", $"/turniere/{turnierId}"));
}
