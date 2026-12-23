using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Inventar;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Termine;
using CorePerfect.Ressourcen;

namespace VereinPerfekt.Application.Termine;

/// <param name="Auswahl">Wählbare Werte, nur beim Typ Auswahl.</param>
/// <param name="Raeume">Bei so vielen Räumen eingetragen.</param>
public sealed record Merkmalzeile(Merkmal Merkmal, IReadOnlyList<Merkmalauswahl> Auswahl, int Raeume)
{
    public Merkmalsregel Regel => new(Merkmal.Name, Merkmal.Typ, Merkmal.Einheit, Auswahl.ToDictionary(a => a.Id, a => a.Name));
}

/// <param name="Von">Vom Ganzen übernommen, zu dem der Raum gehört; leer = am Raum selbst eingetragen.</param>
public sealed record Ausstattungszeile(Merkmalzeile Merkmal, Merkmalswert Wert, string Anzeige, string? Von);

/// <param name="Kapazitaeten">Personen je Nutzung.</param>
public sealed record Raumausstattung(IReadOnlyDictionary<Raumnutzung, int> Kapazitaeten, IReadOnlyList<Ausstattungszeile> Merkmale);

/// <summary>Kapazität je Nutzung und Ausstattung der Räume nach einem eigenen Merkmalskatalog (FA-701); die Regeln stehen in <c>CorePerfect.Ressourcen</c>.</summary>
public sealed class AusstattungsDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, RaumDienst raeume)
{
    private DateOnly Heute => Vereinszeit.Heute(zeit);

    public async Task<IReadOnlyList<Merkmalzeile>> KatalogAsync(CancellationToken abbruch = default)
    {
        var werte = await db.Q<Merkmalauswahl>().AsNoTracking().Where(a => a.BeendetDurchId == null).ToListAsync(abbruch);
        var anzahl = await db.Q<Raummerkmal>().Where(m => m.BeendetDurchId == null).GroupBy(m => m.MerkmalId).ToDictionaryAsync(g => g.Key, g => g.Count(), abbruch);
        return (await db.Q<Merkmal>().AsNoTracking().Where(m => m.BeendetDurchId == null).ToListAsync(abbruch)).OrderBy(m => m.Name, StringComparer.CurrentCulture)
            .Select(m => new Merkmalzeile(m, werte.Where(a => a.MerkmalId == m.Id).OrderBy(a => a.Name, StringComparer.CurrentCulture).ToList(), anzahl.GetValueOrDefault(m.Id))).ToList();
    }

    /// <summary>Kapazität und Ausstattung aller Räume; Teile übernehmen vom Ganzen, was für sie mitgilt.</summary>
    public async Task<IReadOnlyDictionary<Guid, Raumausstattung>> AlleAsync(CancellationToken abbruch = default)
    {
        var alle = await raeume.ListeAsync(abbruch);
        var katalog = (await KatalogAsync(abbruch)).ToDictionary(k => k.Merkmal.Id);
        // Auch abgeschaffte Auswahlwerte, die noch an einem Raum stehen, haben einen Namen
        var namen = await db.Q<Merkmalauswahl>().ToDictionaryAsync(a => a.Id, a => a.Name, abbruch);
        var kapazitaeten = (await db.Q<Raumkapazitaet>().AsNoTracking().Where(k => k.BeendetDurchId == null).ToListAsync(abbruch)).ToLookup(k => k.RaumId);
        var werte = (await db.Q<Raummerkmal>().AsNoTracking().Where(m => m.BeendetDurchId == null).ToListAsync(abbruch)).ToLookup(m => m.RaumId);
        var ergebnis = new Dictionary<Guid, Raumausstattung>();
        foreach (var r in alle)   // das Ganze steht vor seinen Teilen
        {
            var eigene = werte[r.Id].Where(w => katalog.ContainsKey(w.MerkmalId)).Select(w =>
            {
                var k = katalog[w.MerkmalId];
                return new Ausstattungszeile(k, w.Wert, (k.Regel with { Auswahl = namen }).Anzeige(w.Wert), null);
            }).ToList();
            var ganzes = r.Eigene.UebergeordneterRaumId is { } o ? alle.FirstOrDefault(x => x.Id == o) : null;
            var geerbt = ganzes is null ? [] : ergebnis[ganzes.Id].Merkmale.Where(m => m.Merkmal.Merkmal.GiltFuerTeile && eigene.All(e => e.Merkmal.Merkmal.Id != m.Merkmal.Merkmal.Id)).Select(m => m with { Von = m.Von ?? ganzes.Name });
            ergebnis[r.Id] = new(kapazitaeten[r.Id].OrderBy(k => k.Nutzung).ToDictionary(k => k.Nutzung, k => k.Personen),
                eigene.Concat(geerbt).OrderBy(m => m.Merkmal.Merkmal.Name, StringComparer.CurrentCulture).ToList());
        }

        return ergebnis;
    }

    /// <summary>Personenzahl bei einer Nutzung; leer = entfernen.</summary>
    public async Task<NaechsteSchritte> KapazitaetAsync(Guid raumId, Raumnutzung nutzung, int? personen, CancellationToken abbruch = default)
    {
        await RaumPruefenAsync(raumId, abbruch);
        if (personen is < 1 or > 100_000 || !Enum.IsDefined(nutzung))
        {
            throw new FachlicherFehler("KAPAZITAET", "Bitte eine Personenzahl ab 1 angeben oder das Feld leer lassen.");
        }

        var k = await db.Q<Raumkapazitaet>().FirstOrDefaultAsync(x => x.RaumId == raumId && x.Nutzung == nutzung && x.BeendetDurchId == null, abbruch);
        if (k?.Personen != personen)
        {
            var vorgang = db.NeuerVorgang("Kapazität eines Raums geändert", ausfuehrung, zeit);
            k?.BeendetVon(vorgang);
            await db.SaveChangesAsync(abbruch);
            if (personen is { } p)
            {
                var neu = new Raumkapazitaet { RaumId = raumId, Nutzung = nutzung, Personen = p };
                neu.AngelegtVon(vorgang);
                db.Add(neu);
                await db.SaveChangesAsync(abbruch);
            }
        }

        return NaechsteSchritte.Mit(personen is { } n ? $"{Anzeige.Text(nutzung)}: bis {n} Personen." : $"{Anzeige.Text(nutzung)}: keine Angabe mehr.");
    }

    /// <summary>Trägt ein Merkmal am Raum ein; ohne Wert wird es entfernt.</summary>
    public async Task<NaechsteSchritte> SetzenAsync(Guid raumId, Guid merkmalId, Merkmalswert? wert, CancellationToken abbruch = default)
    {
        await RaumPruefenAsync(raumId, abbruch);
        var k = (await KatalogAsync(abbruch)).FirstOrDefault(x => x.Merkmal.Id == merkmalId) ?? throw Unbekannt();
        if (wert is { } w && k.Regel.Fehler(w) is { } fehler)
        {
            throw new FachlicherFehler("WERT", fehler);
        }

        var alt = await db.Q<Raummerkmal>().FirstOrDefaultAsync(x => x.RaumId == raumId && x.MerkmalId == merkmalId && x.BeendetDurchId == null, abbruch);
        if (alt?.Wert != wert)
        {
            var vorgang = db.NeuerVorgang("Ausstattung eines Raums geändert", ausfuehrung, zeit);
            alt?.BeendetVon(vorgang);
            await db.SaveChangesAsync(abbruch);
            if (wert is { } v)
            {
                var neu = new Raummerkmal { RaumId = raumId, MerkmalId = merkmalId, JaNein = v.JaNein, Zahl = v.Zahl, MerkmalauswahlId = v.Auswahl, Text = v.Text?.Trim() };
                neu.AngelegtVon(vorgang);
                db.Add(neu);
                await db.SaveChangesAsync(abbruch);
            }
        }

        return NaechsteSchritte.Mit(wert is { } x ? $"{k.Merkmal.Name}: {k.Regel.Anzeige(x)}." : $"„{k.Merkmal.Name}“ ist entfernt.");
    }

    // ---- Katalog ----

    /// <param name="auswahl">Wählbare Werte, nur beim Typ Auswahl.</param>
    public async Task<NaechsteSchritte> MerkmalAnlegenAsync(string? name, Merkmalstyp typ, string? einheit, bool giltFuerTeile, IReadOnlyCollection<string> auswahl, CancellationToken abbruch = default)
    {
        (await raeume.DarfPflegenAsync(abbruch)).Sicherstellen();
        var bezeichnung = VersammlungsDienst.Kurz(name, "Bitte sagen, wie das Merkmal heißt");
        var werte = auswahl.Select(a => a.Trim()).Where(a => a.Length > 0).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
        if (!Enum.IsDefined(typ) || typ == Merkmalstyp.Auswahl && werte.Count < 2 || werte.Any(w => w.Length > 100))
        {
            throw new FachlicherFehler("AUSWAHL", "Bitte mindestens zwei Werte zur Auswahl angeben, je höchstens 100 Zeichen.");
        }

        if ((await KatalogAsync(abbruch)).Any(k => string.Equals(k.Merkmal.Name, bezeichnung, StringComparison.CurrentCultureIgnoreCase)))
        {
            throw new FachlicherFehler("SCHON_DA", $"„{bezeichnung}“ gibt es schon.");
        }

        var vorgang = db.NeuerVorgang("Ausstattungsmerkmal angelegt", ausfuehrung, zeit);
        var m = new Merkmal { Name = bezeichnung, Typ = typ, Einheit = typ == Merkmalstyp.Zahl ? InventarDienst.Leer(einheit, 20) : null, GiltFuerTeile = giltFuerTeile };
        m.AngelegtVon(vorgang);
        db.Add(m);
        foreach (var w in typ == Merkmalstyp.Auswahl ? werte : [])
        {
            Ergaenzen(m.Id, w, vorgang);
        }

        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"„{m.Name}“ lässt sich jetzt bei jedem Raum eintragen.", new Folgeschritt("Räume und Plätze", "raeume", true));
    }

    public async Task<NaechsteSchritte> AuswahlErgaenzenAsync(Guid merkmalId, string? name, CancellationToken abbruch = default)
    {
        (await raeume.DarfPflegenAsync(abbruch)).Sicherstellen();
        var k = (await KatalogAsync(abbruch)).FirstOrDefault(x => x.Merkmal.Id == merkmalId && x.Merkmal.Typ == Merkmalstyp.Auswahl) ?? throw Unbekannt();
        var wert = VersammlungsDienst.Kurz(name, "Bitte den neuen Wert angeben");
        if (k.Auswahl.Any(a => string.Equals(a.Name, wert, StringComparison.CurrentCultureIgnoreCase)))
        {
            throw new FachlicherFehler("SCHON_DA", $"„{wert}“ gibt es schon.");
        }

        Ergaenzen(merkmalId, wert, db.NeuerVorgang("Auswahlwert ergänzt", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"„{wert}“ ist wählbar.");
    }

    /// <summary>Nicht mehr neu wählbar; wo der Wert schon steht, bleibt er.</summary>
    public async Task<NaechsteSchritte> AuswahlBeendenAsync(Guid auswahlId, CancellationToken abbruch = default)
    {
        (await raeume.DarfPflegenAsync(abbruch)).Sicherstellen();
        var a = await db.Q<Merkmalauswahl>().FirstOrDefaultAsync(x => x.Id == auswahlId && x.BeendetDurchId == null, abbruch) ?? throw Unbekannt();
        a.BeendetVon(db.NeuerVorgang("Auswahlwert beendet", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"„{a.Name}“ ist nicht mehr wählbar. Wo es schon eingetragen ist, bleibt es stehen.");
    }

    /// <summary>Das Merkmal verschwindet auch bei allen Räumen.</summary>
    public async Task<NaechsteSchritte> MerkmalBeendenAsync(Guid merkmalId, CancellationToken abbruch = default)
    {
        (await raeume.DarfPflegenAsync(abbruch)).Sicherstellen();
        var m = await db.Q<Merkmal>().FirstOrDefaultAsync(x => x.Id == merkmalId && x.BeendetDurchId == null, abbruch) ?? throw Unbekannt();
        var vorgang = db.NeuerVorgang("Ausstattungsmerkmal beendet", ausfuehrung, zeit);
        m.BeendetVon(vorgang);
        foreach (var w in await db.Q<Raummerkmal>().Where(x => x.MerkmalId == merkmalId && x.BeendetDurchId == null).ToListAsync(abbruch))
        {
            w.BeendetVon(vorgang);
        }

        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"„{m.Name}“ ist aus dem Katalog genommen.");
    }

    private void Ergaenzen(Guid merkmal, string name, Vorgang vorgang)
    {
        var a = new Merkmalauswahl { MerkmalId = merkmal, Name = name };
        a.AngelegtVon(vorgang);
        db.Add(a);
    }

    private async Task RaumPruefenAsync(Guid raumId, CancellationToken abbruch)
    {
        (await raeume.DarfPflegenAsync(abbruch)).Sicherstellen();
        if (!await db.Gueltig<Raumangaben>(Heute).AnyAsync(r => r.RaumId == raumId, abbruch))
        {
            throw new FachlicherFehler("RAUM_UNBEKANNT", "Diesen Raum gibt es nicht.");
        }
    }

    private static FachlicherFehler Unbekannt() => new("UNBEKANNT", "Dieses Merkmal gibt es nicht (mehr).");
}
