using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;
using CorePerfect.Kalender;

namespace VereinPerfekt.Application.Termine;

public enum Ferienstand
{
    Neu,

    /// <summary>Derselbe Zeitraum ist schon eingetragen.</summary>
    Vorhanden,

    /// <summary>Derselbe Eintrag (Kennung der Datei, sonst gleicher Name und überschneidender Zeitraum) mit anderen Tagen: Der Import ändert den vorhandenen Eintrag.</summary>
    Geaendert,

    /// <summary>War eingetragen und wurde aufgehoben; kommt nur auf ausdrückliche Auswahl wieder.</summary>
    Aufgehoben,
}

/// <param name="Zeit">Zeitraum aus der Datei.</param>
/// <param name="Stand">Was der Import damit täte.</param>
/// <param name="Bisher">Bei einer Änderung der heute eingetragene Zeitraum.</param>
/// <param name="Betroffen">So viele Termine fallen dadurch zusätzlich aus.</param>
public sealed record Ferienzeile(Ferienzeitraum Zeit, Ferienstand Stand, Ferienzeitraum? Bisher, int Betroffen)
{
    /// <summary>Nur für die Häkchen dieser Vorschau.</summary>
    public Guid Id { get; } = Ids.Neu();

    /// <summary>In der Vorschau angekreuzt.</summary>
    public bool Vorausgewaehlt => Stand is Ferienstand.Neu or Ferienstand.Geaendert;
}

public sealed record Ferienvorschau(IReadOnlyList<Ferienzeile> Zeilen, int Vergangen, IReadOnlyList<string> Uebersprungen);

public sealed record FerienAnsicht(Guid Id, string Bezeichnung, DateOnly Von, DateOnly Bis, string Einheit, bool DarfAufheben);

/// <summary>
/// Ferien einer Einheit: von Hand oder als Schulferien aus einer hochgeladenen Kalenderdatei (FA-702; Klaus, 20.12.2026): erst Vorschau, dann übernehmen. Dieselbe Datei noch einmal
/// ergibt keine Dubletten. Kein Abruf aus dem Internet.
/// </summary>
public sealed class FerienDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, TurnierDienst turniere)
{
    private DateOnly Heute => Vereinszeit.Heute(zeit);

    /// <summary>Laufende und kommende Ferien aller Einheiten.</summary>
    public async Task<IReadOnlyList<FerienAnsicht>> ListeAsync(CancellationToken abbruch = default)
    {
        _ = ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
        var einheiten = await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);
        var ferien = await db.Q<Ferienzeit>().AsNoTracking().Where(s => s.BeendetDurchId == null && s.Bis >= Heute).OrderBy(s => s.Von).ToListAsync(abbruch);
        var darf = new Dictionary<Guid, bool>();
        foreach (var e in ferien.Select(f => f.EinheitId).Distinct())
        {
            darf[e] = (await Terminplanlader.DarfLeitenAsync(turniere, e, abbruch)).Erlaubt;
        }

        return ferien.Select(f => new FerienAnsicht(f.Id, f.Bezeichnung, f.Von, f.Bis, einheiten.GetValueOrDefault(f.EinheitId, "?"), darf[f.EinheitId])).ToList();
    }

    /// <summary>Trägt ein, wer die Einheit leitet, für den ganzen Verein die Verwaltung.</summary>
    public async Task<NaechsteSchritte> EintragenAsync(Guid einheitId, string? anlass, DateOnly von, DateOnly bis, CancellationToken abbruch = default)
    {
        await DarfAsync(einheitId, abbruch);
        var f = new Ferienzeit { EinheitId = einheitId, Bezeichnung = Terminplanlader.AnlassPruefen(anlass, von, bis, Heute), Von = von, Bis = bis };
        f.AngelegtVon(db.NeuerVorgang("Ferien eingetragen", ausfuehrung, zeit));
        return await Terminplanlader.EintragenAsync(db, f, Heute, abbruch);
    }

    public async Task<NaechsteSchritte> AufhebenAsync(Guid ferienId, CancellationToken abbruch = default)
    {
        var f = await db.Q<Ferienzeit>().FirstOrDefaultAsync(x => x.Id == ferienId && x.BeendetDurchId == null, abbruch)
                ?? throw new FachlicherFehler("UNBEKANNT", "Diese Ferien gibt es nicht mehr.");
        (await Terminplanlader.DarfLeitenAsync(turniere, f.EinheitId, abbruch)).Sicherstellen();
        return await Terminplanlader.AufhebenAsync(db, f, db.NeuerVorgang("Ferien aufgehoben", ausfuehrung, zeit), abbruch);
    }

    /// <summary>Was die Datei enthält und was der Import täte; ändert nichts. Vergangene Zeiträume bleiben außen vor.</summary>
    public async Task<Ferienvorschau> VorschauAsync(Guid einheitId, byte[] datei, CancellationToken abbruch = default)
    {
        await DarfAsync(einheitId, abbruch);
        var inhalt = Lesen(datei);
        var kommend = inhalt.Zeiten.Where(z => z.Bis >= Heute).ToList();
        if (inhalt.Zeiten.Count == 0)
        {
            throw new FachlicherFehler("KEINE_FERIEN", "In der Datei steht kein lesbarer Zeitraum.");
        }

        var bestand = await BestandAsync(einheitId, abbruch);
        var plan = await Terminplanlader.LadenAsync(db, Heute, Heute, abbruch);
        var zeilen = new List<Ferienzeile>();
        foreach (var z in kommend)
        {
            var (stand, alt) = Abgleichen(z, bestand);
            var betroffen = 0;
            if (stand != Ferienstand.Vorhanden)
            {
                var von = z.Von > Heute ? z.Von : Heute;
                var mit = plan with { Ferien = [.. plan.Ferien, new Ferienzeit { EinheitId = einheitId, Bezeichnung = z.Name, Von = z.Von, Bis = z.Bis }] };
                betroffen = mit.Vorkommen(von, z.Bis).Count(v => v.Ausfall is not null) - plan.Vorkommen(von, z.Bis).Count(v => v.Ausfall is not null);
            }

            zeilen.Add(new(z, stand, stand == Ferienstand.Geaendert ? new(alt!.Bezeichnung, alt.Von, alt.Bis) : null, betroffen));
        }

        return new(zeilen, inhalt.Zeiten.Count - kommend.Count, inhalt.Uebersprungen);
    }

    /// <summary>
    /// Übernimmt die ausgewählten Zeiträume. Der Abgleich läuft hier noch einmal, damit doppeltes Absenden oder ein zweiter Import nichts
    /// doppelt einträgt.
    /// </summary>
    public async Task<NaechsteSchritte> UebernehmenAsync(Guid einheitId, IReadOnlyCollection<Ferienzeitraum> auswahl, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(auswahl);
        await DarfAsync(einheitId, abbruch);
        if (auswahl.Count is 0 or > Ferienkalender.HoechstensEintraege
            || auswahl.Any(z => string.IsNullOrWhiteSpace(z.Name) || z.Name.Length > Ferienkalender.HoechstlaengeName || z.Kennung?.Length > Ferienkalender.HoechstlaengeKennung || z.Bis < z.Von
                                || z.Bis < Heute || z.Bis > z.Von.AddDays(365)))
        {
            throw new FachlicherFehler("AUSWAHL_UNGUELTIG", "Bitte mindestens einen kommenden Zeitraum aus der Vorschau auswählen.");
        }

        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.SperrenAsync(Terminplanlader.Sperre, abbruch);
        var bestand = await BestandAsync(einheitId, abbruch);
        Vorgang? vorgang = null;
        var (neu, geaendert) = (0, 0);
        foreach (var z in auswahl.OrderBy(z => z.Von))
        {
            var (stand, alt) = Abgleichen(z, bestand);
            if (stand == Ferienstand.Vorhanden)
            {
                continue;
            }

            vorgang ??= db.NeuerVorgang("Ferien aus Kalenderdatei übernommen", ausfuehrung, zeit);
            if (stand == Ferienstand.Geaendert)
            {
                (alt!.Bezeichnung, alt.Von, alt.Bis, alt.Importkennung) = (z.Name, z.Von, z.Bis, z.Kennung ?? alt.Importkennung);
                alt.GeaendertVon(vorgang);
                geaendert++;
            }
            else
            {
                var s = new Ferienzeit { EinheitId = einheitId, Bezeichnung = z.Name, Von = z.Von, Bis = z.Bis, Importkennung = z.Kennung };
                s.AngelegtVon(vorgang);
                db.Add(s);
                bestand.Add(s);
                neu++;
            }
        }

        await db.SaveChangesAsync(abbruch);
        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        return NaechsteSchritte.Mit(vorgang is null ? "Alles war schon eingetragen; nichts geändert."
                : $"Eingetragen: {neu} neu, {geaendert} geändert. Regeltermine in dieser Zeit fallen aus.",
            new Folgeschritt("Termine ansehen", "regeltermin", true), new Folgeschritt("Gruppen informieren", "nachrichten"));
    }

    private async Task DarfAsync(Guid einheitId, CancellationToken abbruch)
    {
        (await Terminplanlader.DarfLeitenAsync(turniere, einheitId, abbruch)).Sicherstellen();
        if (!await db.Gueltig<Einheitsangaben>(Heute).AnyAsync(e => e.EinheitId == einheitId, abbruch))
        {
            throw new FachlicherFehler("UNBEKANNT", "Diese Gruppe gibt es nicht.");
        }
    }

    /// <summary>Der gemeinsame Baustein kennt unsere Fehler nicht; seine Meldung ist schon für Menschen geschrieben.</summary>
    private static Ferienkalenderinhalt Lesen(byte[] datei)
    {
        try
        {
            return Ferienkalender.Lesen(datei);
        }
        catch (KalenderdateiException e)
        {
            throw new FachlicherFehler(e.Art switch
            {
                Kalenderfehlerart.KeineKalenderdatei => "KEINE_KALENDERDATEI",
                Kalenderfehlerart.DateiZuGross => "DATEI_ZU_GROSS",
                _ => "ZU_VIELE_EINTRAEGE",
            }, e.Message);
        }
    }

    private Task<List<Ferienzeit>> BestandAsync(Guid einheitId, CancellationToken abbruch) =>
        db.Q<Ferienzeit>().Where(s => s.EinheitId == einheitId && s.Bis >= Heute).ToListAsync(abbruch);

    private static (Ferienstand Stand, Ferienzeit? Alt) Abgleichen(Ferienzeitraum z, List<Ferienzeit> bestand)
    {
        var laufend = bestand.Where(s => !s.Beendet).ToList();
        if (laufend.Any(s => s.Von == z.Von && s.Bis == z.Bis))
        {
            return (Ferienstand.Vorhanden, null);
        }

        var alt = (z.Kennung is { } k ? laufend.FirstOrDefault(s => s.Importkennung == k) : null)
                  ?? laufend.FirstOrDefault(s => s.Bezeichnung == z.Name && s.Von <= z.Bis && z.Von <= s.Bis);
        return (alt is not null ? Ferienstand.Geaendert : bestand.Any(s => s.Beendet && ((s.Von == z.Von && s.Bis == z.Bis) || (z.Kennung is not null && s.Importkennung == z.Kennung)))
            ? Ferienstand.Aufgehoben : Ferienstand.Neu, alt);
    }
}
