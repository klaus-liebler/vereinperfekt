using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Inventar;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Instandhaltung;
using VereinPerfekt.Domain.Inventar;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;
using CorePerfect.Ressourcen;

namespace VereinPerfekt.Application.Instandhaltung;

/// <summary>Gegenstand oder Raum, um den es geht; genau eines von beiden.</summary>
public readonly record struct Ziel(Guid? StueckId, Guid? RaumId)
{
    public static Ziel Stueck(Guid id) => new(id, null);

    public static Ziel Raum(Guid id) => new(null, id);

    /// <summary>Adresse der Seite ohne führenden Schrägstrich.</summary>
    public string Seite => StueckId is { } s ? $"inventar/{s}" : $"raeume/{RaumId}";

    public string Bereich => StueckId is null ? "raeume" : "inventar";
}

/// <param name="Bemerkung">Aus dem letzten Schritt, z. B. „an die Stadt gegeben“.</param>
/// <param name="Bilder">Nur, wenn die Person die Fotos sehen darf.</param>
/// <param name="Kontakt">Für Rückfragen bei einer Meldung ohne Anmeldung, nur für Zuständige.</param>
/// <param name="Bearbeiten">Die Person darf den nächsten Schritt eintragen.</param>
public sealed record Mangelzeile(Guid Id, Ziel Ziel, string Wo, string Text, Dringlichkeit Dringlichkeit, Mangelstatus Status, string? Bemerkung, bool NichtBenutzen, DateOnly Seit, IReadOnlyList<Guid> Bilder, string? Kontakt, bool Bearbeiten);

/// <param name="Befund">Wer zuletzt geprüft hat und was auffiel.</param>
public sealed record Pruefzeile(Guid Id, Ziel Ziel, string Wo, string Name, Pruefintervall Intervall, DateOnly Faellig, Pruefzustand Zustand, Pruefergebnis? Letzte, string? Befund);

/// <summary>Was die öffentliche Seite eines Objekts zeigt: Name und Ort, sonst nichts.</summary>
public sealed record Objektseite(Ziel Ziel, string Code, string Name, string? Ort);

/// <param name="Wofuer">„dieser Raum“, „alle Sporthallen“ usw.</param>
public sealed record Betreuungszeile(Guid Id, string Wofuer, string Wer);

/// <param name="Direkt">Hier selbst eingetragen, lässt sich hier beenden.</param>
/// <param name="Wer">Wer Mängel gemeldet bekommt, auch wenn hier niemand eingetragen ist.</param>
public sealed record Betreuungsstand(IReadOnlyList<Betreuungszeile> Direkt, IReadOnlyList<string> Wer);

/// <summary>Mängel, Prüfungen und Zuständige eines Objekts für seine Seite.</summary>
/// <param name="Bearbeiten">Mängel und Prüfungen bearbeiten.</param>
/// <param name="Personen">Wer zuständig werden kann; leer, wenn die Person das nicht festlegen darf.</param>
public sealed record Instandhaltungsstand(Ziel Ziel, string Code, bool Bearbeiten, IReadOnlyList<Mangelzeile> Maengel, IReadOnlyList<Pruefzeile> Pruefungen, Betreuungsstand Betreuung, IReadOnlyList<Auswahl> Personen);

/// <summary>Mängel und wiederkehrende Prüfungen von Gegenständen und Räumen (UC-1603, UC-1604, UC-1606). Die Regeln rechnet <c>CorePerfect.Ressourcen</c>.</summary>
public sealed class InstandhaltungsDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, Postausgang postausgang)
{
    public DateOnly Heute => Vereinszeit.Heute(zeit);

    private Guid Angemeldet() => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    private async Task PflegenAsync(Ziel z, CancellationToken abbruch)
    {
        if (!await DarfBearbeitenAsync(z, abbruch))
        {
            throw z.StueckId is null
                ? new FachlicherFehler("KEINE_RAUMPFLEGE", "Mängel und Prüfungen bearbeiten hier die Zuständigen, Abteilungsleitung, Vorstand und Geschäftsführung.", "Zuständige, Abteilungsleitung, Vorstand, Geschäftsführung")
                : new FachlicherFehler("KEIN_GERAETEWART", "Mängel und Prüfungen bearbeiten hier die Zuständigen, Gerätewart, Vorstand und Geschäftsführung.", "Zuständige, Gerätewart/Notenwart, Vorstand");
        }
    }

    /// <summary>Mängel und Prüfungen dieses Objekts bearbeiten.</summary>
    public async Task<bool> DarfBearbeitenAsync(Ziel z, CancellationToken abbruch = default) =>
        (await Betreuungen.LadenAsync(db, Heute, abbruch)).Darf(z, Angemeldet());

    private async Task<string> NameAsync(Ziel z, CancellationToken abbruch) =>
        z.StueckId is { } s ? await db.Q<Inventarstueck>().Where(x => x.Id == s && x.BeendetDurchId == null).Select(x => x.Bezeichnung).FirstOrDefaultAsync(abbruch) ?? throw InventarDienst.Unbekannt()
        : (await RaumDienst.RaeumeAsync(db, Heute, abbruch)).FirstOrDefault(r => r.Id == z.RaumId)?.Pfad ?? throw new FachlicherFehler("RAUM_UNBEKANNT", "Diesen Raum gibt es nicht.", abhilfe: new("Zu den Räumen", "raeume"));

    private static NaechsteSchritte Schritte(Ziel z, string name, string meldung) =>
        NaechsteSchritte.Mit(meldung, new Folgeschritt(z.StueckId is null ? "Räume und Plätze" : "Zum Inventar", z.Bereich, true), new Folgeschritt(name, z.Seite));

    // ---- Lesen, für die Dienste der Bereiche ----

    /// <summary>Offene Mängel, Dringendes zuerst. Das Foto sehen nur Zuständige und wer gemeldet hat.</summary>
    internal static async Task<List<Mangelzeile>> MaengelAsync(Datenbank db, IReadOnlyDictionary<Guid, string> stuecke, IReadOnlyDictionary<Guid, string> raeume, Guid ich, DateOnly heute, CancellationToken abbruch)
    {
        var (s, r) = (stuecke.Keys.ToList(), raeume.Keys.ToList());
        var offen = await db.Q<Mangel>().AsNoTracking().Include(m => m.AngelegtDurch)
            .Where(m => m.BeendetDurchId == null && (m.InventarstueckId != null && s.Contains(m.InventarstueckId.Value) || m.RaumId != null && r.Contains(m.RaumId.Value))).ToListAsync(abbruch);
        var ids = offen.Select(m => m.Id).ToList();
        var schritte = await SchritteAsync(db, ids, abbruch);
        var bilder = (await db.Q<Mangelbild>().AsNoTracking().Where(b => ids.Contains(b.MangelId)).OrderBy(b => b.Id).ToListAsync(abbruch)).ToLookup(b => b.MangelId, b => b.BildId);
        var betreuungen = offen.Count == 0 ? null : await Betreuungen.LadenAsync(db, heute, abbruch);
        return offen.OrderByDescending(m => m.Dringlichkeit).ThenByDescending(m => m.NichtBenutzen).ThenBy(m => m.AngelegtDurch.Zeitpunkt).Select(m =>
        {
            var letzter = schritte.GetValueOrDefault(m.Id);
            var ziel = new Ziel(m.InventarstueckId, m.RaumId);
            var darf = betreuungen!.Darf(ziel, ich);
            return new Mangelzeile(m.Id, ziel, m.InventarstueckId is { } i ? stuecke[i] : raeume[m.RaumId!.Value], m.Text, m.Dringlichkeit, letzter?.Nach ?? Mangelstatus.Gemeldet,
                letzter?.Vorgang.Grund, m.NichtBenutzen, DateOnly.FromDateTime(Vereinszeit.Lokal(m.AngelegtDurch.Zeitpunkt)), darf || m.AngelegtDurch.HandelndePersonId == ich ? bilder[m.Id].ToList() : [],
                darf ? m.Kontakt : null, darf);
        }).ToList();
    }

    /// <summary>Der letzte Schritt je Mangel; wer noch keinen hat, fehlt.</summary>
    private static async Task<Dictionary<Guid, Mangelschritt>> SchritteAsync(Datenbank db, IReadOnlyCollection<Guid> maengel, CancellationToken abbruch) =>
        (await db.Q<Mangelschritt>().AsNoTracking().Include(x => x.Vorgang).Where(x => maengel.Contains(x.MangelId)).ToListAsync(abbruch))
            .GroupBy(x => x.MangelId).ToDictionary(g => g.Key, g => g.OrderBy(x => x.Vorgang.Zeitpunkt).ThenBy(x => x.Id).Last());

    internal static async Task<List<Pruefzeile>> PruefungenAsync(Datenbank db, IReadOnlyDictionary<Guid, string> stuecke, IReadOnlyDictionary<Guid, string> raeume, DateOnly heute, CancellationToken abbruch)
    {
        var (s, r) = (stuecke.Keys.ToList(), raeume.Keys.ToList());
        var fristen = await db.Q<Prueffrist>().AsNoTracking()
            .Where(f => f.BeendetDurchId == null && (f.InventarstueckId != null && s.Contains(f.InventarstueckId.Value) || f.RaumId != null && r.Contains(f.RaumId.Value))).ToListAsync(abbruch);
        var ids = fristen.Select(f => f.Id).ToList();
        var jeFrist = (await db.Q<Pruefung>().AsNoTracking().Include(p => p.Vorgang).Where(p => ids.Contains(p.PrueffristId)).ToListAsync(abbruch))
            .OrderBy(p => p.GeprueftAm).ThenBy(p => p.Vorgang.Zeitpunkt).ThenBy(p => p.Id).ToLookup(p => p.PrueffristId);
        return fristen.Select(f =>
        {
            var alle = jeFrist[f.Id].Select(p => new Pruefergebnis(p.GeprueftAm, p.Bestanden)).ToList();
            return new Pruefzeile(f.Id, new(f.InventarstueckId, f.RaumId), f.InventarstueckId is { } i ? stuecke[i] : raeume[f.RaumId!.Value], f.Name, f.Intervall, f.Intervall.Faellig(alle), f.Intervall.Zustand(alle, heute),
                alle.Count == 0 ? null : alle[^1], jeFrist[f.Id].LastOrDefault()?.Vorgang.Grund);
        }).OrderByDescending(p => p.Zustand == Pruefzustand.NichtBestanden).ThenBy(p => p.Faellig).ToList();
    }

    /// <summary>Steht unter „Zu tun“.</summary>
    internal static bool Ansteht(Pruefzeile p) => p.Zustand != Pruefzustand.InOrdnung;

    /// <summary>Warum der Gegenstand gerade nicht benutzt werden darf; <c>null</c> = er darf.</summary>
    internal static async Task<string?> StuecksperreAsync(Datenbank db, Guid stueck, DateOnly heute, CancellationToken abbruch) =>
        await db.Q<Mangel>().AnyAsync(m => m.InventarstueckId == stueck && m.NichtBenutzen && m.BeendetDurchId == null, abbruch) ? "wegen eines Mangels gesperrt, bis er behoben ist"
        : (await PruefungenAsync(db, new Dictionary<Guid, string> { [stueck] = "" }, new Dictionary<Guid, string>(), heute, abbruch)).FirstOrDefault(p => p.Zustand == Pruefzustand.NichtBestanden) is { } p
            ? $"gesperrt, bis die Nachprüfung „{p.Name}“ bestanden ist" : null;

    public async Task<(Dateiformat Format, byte[] Inhalt)?> BildAsync(Guid bildId, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var m = await db.Q<Mangel>().AsNoTracking().Include(x => x.AngelegtDurch).FirstOrDefaultAsync(x => db.Q<Mangelbild>().Any(b => b.BildId == bildId && b.MangelId == x.Id), abbruch);
        return m is not null && (m.AngelegtDurch.HandelndePersonId == ich || await DarfBearbeitenAsync(new(m.InventarstueckId, m.RaumId), abbruch)) ? await Bilder.LadenAsync(db, bildId, abbruch) : null;
    }

    public async Task<Instandhaltungsstand> StandAsync(Ziel ziel, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var name = await NameAsync(ziel, abbruch);
        var code = ziel.StueckId is { } s ? await db.Q<Inventarstueck>().Where(x => x.Id == s).Select(x => x.Code).SingleAsync(abbruch) : await db.Q<Raum>().Where(x => x.Id == ziel.RaumId).Select(x => x.Code).SingleAsync(abbruch);
        var (stuecke, raeume) = (new Dictionary<Guid, string>(), new Dictionary<Guid, string>());
        (ziel.StueckId is null ? raeume : stuecke)[(ziel.StueckId ?? ziel.RaumId)!.Value] = name;
        return new(ziel, code, await DarfBearbeitenAsync(ziel, abbruch), await MaengelAsync(db, stuecke, raeume, ich, Heute, abbruch), await PruefungenAsync(db, stuecke, raeume, Heute, abbruch),
            await BetreuungAsync(ziel, abbruch), await PersonenAsync(ziel.StueckId is null, abbruch));
    }

    // ---- Melden ----

    /// <summary>Höchstens so viele offene Meldungen ohne Anmeldung je Objekt; dann wissen die Zuständigen Bescheid.</summary>
    public const int HoechstensOhneAnmeldung = 5;

    /// <summary>Das Objekt zum Code auf dem Etikett, auch ohne Anmeldung; <c>null</c> = unbekannt oder ausgemustert.</summary>
    public async Task<Objektseite?> ObjektAsync(string? code, CancellationToken abbruch = default)
    {
        if (Objektcode.Lesen(code) is not { } c)
        {
            return null;
        }

        var raeume = await RaumDienst.RaeumeAsync(db, Heute, abbruch);
        if (await db.Q<Inventarstueck>().AsNoTracking().FirstOrDefaultAsync(s => s.Code == c && s.BeendetDurchId == null, abbruch) is { } s)
        {
            return new(Ziel.Stueck(s.Id), c, s.Bezeichnung, raeume.FirstOrDefault(r => r.Id == s.RaumId)?.Pfad);
        }

        var raum = await db.Q<Raum>().Where(r => r.Code == c).Select(r => (Guid?)r.Id).FirstOrDefaultAsync(abbruch);
        return raeume.FirstOrDefault(r => r.Id == raum) is { } gefunden ? new(Ziel.Raum(gefunden.Id), c, gefunden.Pfad, gefunden.Adresse) : null;
    }

    /// <summary>Meldung über den Code auf dem Etikett, auch ohne Anmeldung. Vor Automaten schützt die Meldeschnittstelle aus coreperfect.</summary>
    public async Task<NaechsteSchritte> MeldenAsync(string code, string? text, Dringlichkeit dringlichkeit, bool nichtBenutzen, IReadOnlyList<byte[]> fotos, string? kontakt, CancellationToken abbruch = default)
    {
        var objekt = await ObjektAsync(code, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Zu diesem Code gibt es nichts (mehr).");
        if (ausfuehrung.PersonId is null && await db.Q<Mangel>().CountAsync(m => m.BeendetDurchId == null && m.InventarstueckId == objekt.Ziel.StueckId && m.RaumId == objekt.Ziel.RaumId && m.AngelegtDurch.HandelndePersonId == null, abbruch) >= HoechstensOhneAnmeldung)
        {
            throw new FachlicherFehler("SCHON_BEKANNT", "Hierzu liegen schon mehrere Meldungen vor; die Zuständigen wissen Bescheid. Bei Gefahr bitte direkt anrufen.");
        }

        return await MeldenAsync(objekt.Ziel, objekt.Name, text, dringlichkeit, nichtBenutzen, fotos, ausfuehrung.PersonId is null ? InventarDienst.Leer(kontakt, 120) : null, abbruch);
    }

    /// <summary>Alle Angemeldeten dürfen melden. Die Zuständigen (<see cref="Betreuungen"/>) erfahren es sofort, bei Gefahr auch Geschäftsführung und Vorstand.</summary>
    public async Task<NaechsteSchritte> MeldenAsync(Ziel ziel, string? text, Dringlichkeit dringlichkeit = Dringlichkeit.Normal, bool nichtBenutzen = false, CancellationToken abbruch = default)
    {
        Angemeldet();
        return await MeldenAsync(ziel, await NameAsync(ziel, abbruch), text, dringlichkeit, nichtBenutzen, [], null, abbruch);
    }

    private async Task<NaechsteSchritte> MeldenAsync(Ziel ziel, string name, string? text, Dringlichkeit dringlichkeit, bool nichtBenutzen, IReadOnlyList<byte[]> fotos, string? kontakt, CancellationToken abbruch)
    {
        var was = VersammlungsDienst.Kurz(text, "Bitte kurz beschreiben, was kaputt ist oder fehlt");
        if (!Enum.IsDefined(dringlichkeit))
        {
            throw new FachlicherFehler("DRINGLICHKEIT", "Bitte sagen, wie eilig es ist.");
        }

        var vorgang = db.NeuerVorgang("Mangel gemeldet", ausfuehrung, zeit);
        var m = new Mangel { InventarstueckId = ziel.StueckId, RaumId = ziel.RaumId, Text = was, Dringlichkeit = dringlichkeit, NichtBenutzen = nichtBenutzen, Kontakt = kontakt };
        m.AngelegtVon(vorgang);
        db.Add(m);
        foreach (var foto in fotos)
        {
            var bild = new Mangelbild { MangelId = m.Id, BildId = Bilder.Neu(db, vorgang, foto, was)!.Value };
            bild.AngelegtVon(vorgang);
            db.Add(bild);
        }

        var gefahr = dringlichkeit == Dringlichkeit.Gefahr;
        var betreuungen = await Betreuungen.LadenAsync(db, Heute, abbruch);
        var an = (gefahr ? betreuungen.BeiGefahr(ziel) : betreuungen.Fuer(ziel)).Where(p => p != ausfuehrung.PersonId).ToList();
        await Familienpost.AnAsync(db, postausgang, vorgang, Heute, an, ziel.Seite, $"{(gefahr ? "Gefahr" : "Mangel")} gemeldet: {name}",
            $"jemand hat {(gefahr ? "eine Gefahr" : "einen Mangel")} gemeldet: {name}, „{was}“.{(gefahr ? $" Bitte gleich ansehen{(ziel.RaumId is null ? "" : " und den Raum wenn nötig sperren")}." : "")}", "Mangel", abbruch);
        await db.SaveChangesAsync(abbruch);
        var meldung = (gefahr ? "Danke! Die Zuständigen sind benachrichtigt. Bei akuter Gefahr bitte alle fernhalten und selbst anrufen." : "Danke! Die Zuständigen sind benachrichtigt.")
            + (!nichtBenutzen ? "" : ziel.RaumId is null ? " Der Gegenstand ist gesperrt, bis der Mangel behoben ist." : " Ob der Raum gesperrt wird, entscheiden die Zuständigen.");
        return ausfuehrung.PersonId is null ? NaechsteSchritte.Mit(meldung) : Schritte(ziel, name, meldung);
    }

    // ---- Zuständige ----

    /// <summary>Wer sich um das Objekt kümmert; ohne eigenen Eintrag steht da, wer es sonst ist.</summary>
    public async Task<Betreuungsstand> BetreuungAsync(Ziel ziel, CancellationToken abbruch = default)
    {
        Angemeldet();
        var eigene = await db.Q<Betreuung>().AsNoTracking().Where(b => b.BeendetDurchId == null && b.RaumId == ziel.RaumId && b.InventarstueckId == ziel.StueckId && b.Raumart == null && b.Kategorie == null).ToListAsync(abbruch);
        var alle = (await Betreuungen.LadenAsync(db, Heute, abbruch)).Fuer(ziel);
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, alle.Concat(eigene.Select(b => b.PersonId)).Distinct().ToList(), abbruch);
        return new(eigene.Select(b => new Betreuungszeile(b.Id, "", namen.GetValueOrDefault(b.PersonId, "?"))).ToList(), alle.Select(p => namen.GetValueOrDefault(p, "?")).OrderBy(n => n, StringComparer.CurrentCulture).ToList());
    }

    /// <summary>Zuständige ganzer Bereiche: je Raumart (<paramref name="raeume"/>) oder je Inventarkategorie.</summary>
    public async Task<IReadOnlyList<Betreuungszeile>> BereichsbetreuungAsync(bool raeume, CancellationToken abbruch = default)
    {
        Angemeldet();
        var alle = await db.Q<Betreuung>().AsNoTracking().Where(b => b.BeendetDurchId == null && (raeume ? b.Raumart != null : b.Kategorie != null)).ToListAsync(abbruch);
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, alle.Select(b => b.PersonId).Distinct().ToList(), abbruch);
        return alle.Select(b => new Betreuungszeile(b.Id, b.Raumart is { } r ? Anzeige.Text(r) : Anzeige.Text(b.Kategorie!.Value), namen.GetValueOrDefault(b.PersonId, "?"))).OrderBy(b => b.Wofuer, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>Mitglieder, die zuständig sein können; nur für wer den Bereich pflegt.</summary>
    public async Task<IReadOnlyList<Auswahl>> PersonenAsync(bool raeume, CancellationToken abbruch = default)
    {
        if (!await PflegtBereichAsync(raeume, abbruch))
        {
            return [];
        }

        var personen = await db.Gueltig<Mitgliedschaft>(Heute).Select(m => m.PersonId).Distinct().ToListAsync(abbruch);
        return (await Versammlungsrechte.NamenAsync(db, Heute, personen, abbruch)).Select(n => new Auswahl(n.Key, n.Value)).OrderBy(p => p.Name, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>Trägt eine Person ein: für ein Objekt, eine Raumart oder eine Inventarkategorie (genau eines).</summary>
    public async Task<NaechsteSchritte> ZustaendigAsync(Guid person, Ziel? ziel, Raumart? raumart = null, Inventarkategorie? kategorie = null, CancellationToken abbruch = default)
    {
        if (new object?[] { ziel, raumart, kategorie }.Count(x => x is not null) != 1)
        {
            throw new FachlicherFehler("WOFUER", "Bitte sagen, wofür die Person zuständig ist.");
        }

        var raeume = ziel is { StueckId: null } || raumart is not null;
        await BereichPflegenAsync(raeume, abbruch);
        var wo = ziel is { } z ? await NameAsync(z, abbruch) : raumart is { } a ? Anzeige.Text(a) : Anzeige.Text(kategorie!.Value);
        if ((await PersonenAsync(raeume, abbruch)).FirstOrDefault(p => p.Id == person) is not { } wer)
        {
            throw new FachlicherFehler("PERSON", "Bitte ein Mitglied auswählen.");
        }

        var (raum, stueck) = (ziel?.RaumId, ziel?.StueckId);
        if (await db.Q<Betreuung>().AnyAsync(b => b.BeendetDurchId == null && b.PersonId == person && b.RaumId == raum && b.InventarstueckId == stueck && b.Raumart == raumart && b.Kategorie == kategorie, abbruch))
        {
            throw new FachlicherFehler("SCHON_DA", $"{wer.Name} ist hier schon zuständig.");
        }

        var neu = new Betreuung { PersonId = person, RaumId = raum, InventarstueckId = stueck, Raumart = raumart, Kategorie = kategorie };
        neu.AngelegtVon(db.NeuerVorgang("Zuständigkeit eingetragen", ausfuehrung, zeit));
        db.Add(neu);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"{wer.Name} ist zuständig: {wo}. Mängel kommen jetzt dort an.");
    }

    public async Task<NaechsteSchritte> BetreuungBeendenAsync(Guid id, CancellationToken abbruch = default)
    {
        Angemeldet();
        var b = await db.Q<Betreuung>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diese Zuständigkeit gibt es nicht mehr.");
        await BereichPflegenAsync(b.RaumId is not null || b.Raumart is not null, abbruch);
        b.BeendetVon(db.NeuerVorgang("Zuständigkeit beendet", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Die Zuständigkeit ist beendet.");
    }

    private Task<bool> PflegtBereichAsync(bool raeume, CancellationToken abbruch)
    {
        var (ich, rollen) = (Angemeldet(), raeume ? RaumDienst.Pflegend : InventarDienst.Pflegende);
        return db.Gueltig<Funktion>(Heute).AnyAsync(f => f.PersonId == ich && rollen.Contains(f.Rolle), abbruch);
    }

    private async Task BereichPflegenAsync(bool raeume, CancellationToken abbruch)
    {
        if (!await PflegtBereichAsync(raeume, abbruch))
        {
            throw new FachlicherFehler("KEINE_PFLEGE", $"Zuständige tragen {(raeume ? "Abteilungsleitung" : "Gerätewart")}, Objektbetreuung, Vorstand und Geschäftsführung ein.", "Räume und Inventar, Vorstand, Geschäftsführung");
        }
    }

    // ---- Zu tun ----

    /// <summary>Für „Heute“: offene Mängel und anstehende Prüfungen, die die Person bearbeiten darf.</summary>
    internal static async Task<List<ZuTun>> ZuTunAsync(Datenbank db, Guid ich, DateOnly heute, CancellationToken abbruch)
    {
        var ergebnis = new List<ZuTun>();
        var betreuungen = await Betreuungen.LadenAsync(db, heute, abbruch);
        var stuecke = await db.Q<Inventarstueck>().Where(s => s.BeendetDurchId == null).ToDictionaryAsync(s => s.Id, _ => "", abbruch);
        var raeume = await db.Gueltig<Raumangaben>(heute).ToDictionaryAsync(r => r.RaumId, _ => "", abbruch);
        var maengel = (await MaengelAsync(db, stuecke, raeume, ich, heute, abbruch)).Where(m => m.Bearbeiten).ToList();
        var pruefungen = (await PruefungenAsync(db, stuecke, raeume, heute, abbruch)).Where(p => Ansteht(p) && betreuungen.Darf(p.Ziel, ich)).ToList();
        void Melden(int n, string bereich, string eins, string viele, string anker)
        {
            if (n > 0)
            {
                ergebnis.Add(new($"{(bereich == "raeume" ? "Räume" : "Inventar")}: {n} {(n == 1 ? eins : viele)}", $"{bereich}#{anker}"));
            }
        }

        foreach (var b in new[] { "raeume", "inventar" })
        {
            Melden(maengel.Count(m => m.Ziel.Bereich == b), b, "Mangel ist offen", "Mängel sind offen", "maengel");
            Melden(pruefungen.Count(p => p.Ziel.Bereich == b), b, "Prüfung steht an", "Prüfungen stehen an", "pruefungen");
        }

        return ergebnis;
    }

    // ---- Ablauf ----

    /// <summary>Nächster Schritt im Ablauf. Ist der Mangel erledigt, endet die Raumsperre, und wer gemeldet hat, erfährt es.</summary>
    public async Task<NaechsteSchritte> SchrittAsync(Guid mangelId, Mangelstatus nach, string? bemerkung, CancellationToken abbruch = default)
    {
        db.NeuBeginnen();
        var m = await db.Q<Mangel>().Include(x => x.AngelegtDurch).FirstOrDefaultAsync(x => x.Id == mangelId, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diesen Mangel gibt es nicht.");
        var ziel = new Ziel(m.InventarstueckId, m.RaumId);
        await PflegenAsync(ziel, abbruch);
        var von = (await SchritteAsync(db, [m.Id], abbruch)).GetValueOrDefault(m.Id)?.Nach ?? Mangelstatus.Gemeldet;
        if (Mangelablauf.Hindernis(von, nach, bemerkung) is { } hindernis)
        {
            throw new FachlicherFehler(von.Abgeschlossen() ? "SCHON_ERLEDIGT" : "SCHRITT", hindernis);
        }

        var vorgang = db.NeuerVorgang($"Mangel: {Wort(nach)}", ausfuehrung, zeit, InventarDienst.Leer(bemerkung, 400));
        var schritt = new Mangelschritt { MangelId = m.Id, Nach = nach };
        schritt.Durch(vorgang);
        db.Add(schritt);
        var name = await NameAsync(ziel, abbruch);
        var sperren = nach.Abgeschlossen() ? await db.Q<Raumsperre>().Where(s => s.MangelId == m.Id && s.BeendetDurchId == null).ToListAsync(abbruch) : [];
        sperren.ForEach(s => s.BeendetVon(vorgang));
        if (nach.Abgeschlossen())
        {
            m.BeendetVon(vorgang);
            if (m.AngelegtDurch.HandelndePersonId is { } melder && melder != ausfuehrung.PersonId)
            {
                await Familienpost.AnAsync(db, postausgang, vorgang, Heute, [melder], ziel.Seite, $"Ihr gemeldeter Mangel ist {Wort(nach)}: {name}",
                    $"danke für Ihre Meldung „{m.Text}“ ({name}). Sie ist jetzt {Wort(nach)}{(vorgang.Grund is { } g ? $": {g}" : "")}.", "Mangel", abbruch);
            }
        }

        await db.SaveChangesAsync(abbruch);
        return Schritte(ziel, name, $"Der Mangel ist {Wort(nach)}.{(sperren.Count > 0 ? " Die Raumsperre ist aufgehoben; die Termine finden wieder statt." : "")}");
    }

    private static string Wort(Mangelstatus s) => s switch
    {
        Mangelstatus.InArbeit => "in Arbeit",
        Mangelstatus.Weitergegeben => "weitergegeben",
        Mangelstatus.Behoben => "behoben",
        Mangelstatus.Abgelehnt => "abgelehnt",
        _ => "gemeldet",
    };

    // ---- Prüffristen ----

    public async Task<NaechsteSchritte> PrueffristAsync(Ziel ziel, string? name, Pruefintervall intervall, CancellationToken abbruch = default)
    {
        await PflegenAsync(ziel, abbruch);
        var wo = await NameAsync(ziel, abbruch);
        if (!intervall.Gueltig)
        {
            throw new FachlicherFehler("MONATE", $"Bitte einen Abstand zwischen 1 und {Pruefintervall.HoechstensMonate} Monaten angeben.");
        }

        var f = new Prueffrist
        {
            InventarstueckId = ziel.StueckId, RaumId = ziel.RaumId, Name = VersammlungsDienst.Kurz(name, "Bitte sagen, was geprüft wird"), Monate = intervall.Monate, ErstesMal = intervall.ErstesMal, FesterStichtag = intervall.FesterStichtag,
        };
        f.AngelegtVon(db.NeuerVorgang("Prüffrist eingetragen", ausfuehrung, zeit));
        db.Add(f);
        await db.SaveChangesAsync(abbruch);
        return Schritte(ziel, wo, $"„{f.Name}“ steht {Pruefintervall.VorlaufTage} Tage vorher unter „Zu tun“.");
    }

    public async Task<NaechsteSchritte> PrueffristBeendenAsync(Guid fristId, CancellationToken abbruch = default)
    {
        var (f, ziel, wo) = await FristLadenAsync(fristId, abbruch);
        f.BeendetVon(db.NeuerVorgang("Prüffrist beendet", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return Schritte(ziel, wo, $"„{f.Name}“ wird nicht mehr geprüft.");
    }

    /// <summary>Trägt eine Prüfung ein. Nicht bestanden sperrt einen Gegenstand, bis eine Nachprüfung bestanden ist; ein Raum lässt sich dann nicht mehr reservieren.</summary>
    public async Task<NaechsteSchritte> GeprueftAsync(Guid fristId, DateOnly am, bool bestanden, string? werUndWas, CancellationToken abbruch = default)
    {
        var (f, ziel, wo) = await FristLadenAsync(fristId, abbruch);
        if (am > Heute)
        {
            throw new FachlicherFehler("DATUM", "Die Prüfung kann nicht in der Zukunft liegen.");
        }

        var p = new Pruefung { PrueffristId = fristId, GeprueftAm = am, Bestanden = bestanden };
        p.Durch(db.NeuerVorgang("Prüfung eingetragen", ausfuehrung, zeit, VersammlungsDienst.Kurz(werUndWas, "Bitte eintragen, wer geprüft hat und was auffiel")));
        db.Add(p);
        await db.SaveChangesAsync(abbruch);
        var stand = (await PruefungenAsync(db, ziel.StueckId is { } s ? new Dictionary<Guid, string> { [s] = wo } : [], ziel.RaumId is { } r ? new Dictionary<Guid, string> { [r] = wo } : [], Heute, abbruch)).First(x => x.Id == f.Id);
        return Schritte(ziel, wo, stand.Zustand != Pruefzustand.NichtBestanden ? $"Eingetragen. Die nächste Prüfung ist am {stand.Faellig:dd.MM.yyyy} fällig."
            : ziel.RaumId is null ? "Eingetragen. Der Gegenstand ist gesperrt, bis eine Nachprüfung bestanden ist."
            : "Eingetragen. Reservieren geht erst wieder nach einer bestandenen Nachprüfung. Sollen auch die Termine der Gruppen ausfallen, sperren Sie den Raum bitte selbst.");
    }

    private async Task<(Prueffrist Frist, Ziel Ziel, string Wo)> FristLadenAsync(Guid id, CancellationToken abbruch)
    {
        Angemeldet();
        var f = await db.Q<Prueffrist>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("FRIST_UNBEKANNT", "Diese Prüffrist gibt es nicht mehr.");
        var ziel = new Ziel(f.InventarstueckId, f.RaumId);
        await PflegenAsync(ziel, abbruch);
        return (f, ziel, await NameAsync(ziel, abbruch));
    }

    // ---- Automatik ----

    /// <summary>Löscht Fotos und Kontakte erledigter Mängel nach der Aufbewahrungsfrist; die Meldung selbst bleibt als Nachweis.</summary>
    public async Task<int> AlteFotosLoeschenAsync(CancellationToken abbruch = default)
    {
        var frist = Aufbewahrungsfristen.Aus(await db.Gueltig<Aufbewahrungsfrist>(Heute).ToListAsync(abbruch)).Ausleihen;
        var grenze = zeit.GetUtcNow().AddDays(-frist);
        var alte = await db.Q<Mangel>().Where(m => m.BeendetDurch!.Zeitpunkt < grenze && (m.Kontakt != null || db.Q<Mangelbild>().Any(b => b.MangelId == m.Id))).ToListAsync(abbruch);
        if (alte.Count == 0)
        {
            return 0;
        }

        var vorgang = db.AutomatikVorgang("Fotos und Kontakte von Mängeln gelöscht", $"Löschfrist {frist} Tage nach der Erledigung", zeit);
        foreach (var m in alte.Where(m => m.Kontakt is not null))
        {
            m.Kontakt = null;
            m.GeaendertVon(vorgang);
        }

        var ids = alte.Select(m => m.Id).ToList();
        var zuordnungen = await db.Q<Mangelbild>().Where(b => ids.Contains(b.MangelId)).ToListAsync(abbruch);
        var bilder = zuordnungen.Select(b => b.BildId).ToList();
        db.RemoveRange(zuordnungen);
        await db.SaveChangesAsync(abbruch);
        await db.Q<Bild>().Where(b => bilder.Contains(b.Id)).ExecuteDeleteAsync(abbruch);
        return alte.Count;
    }
}
