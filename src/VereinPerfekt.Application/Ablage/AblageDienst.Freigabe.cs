using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Datenschutz;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Ablage;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using CorePerfect.Ablage;
using CorePerfect.Suche;

namespace VereinPerfekt.Application.Ablage;

/// <summary>Liest den Text aus einem PDF; <c>null</c> bei Scans, Kennwortschutz und kaputten Dateien.</summary>
public interface IPdftext
{
    string? Lesen(byte[] inhalt);
}

/// <param name="Ordner">Ordner mit allen darüber.</param>
public sealed record Dateiverweis(Guid Id, string Name, string Ordner);

/// <summary>Was die öffentliche Seite eines Freigabelinks zeigt, bevor jemand die Datei öffnet.</summary>
public sealed record Freigabeseite(string Verein, string Name, long Groesse, DateOnly Bis);

/// <summary>Suche in Dateien, Links nach außen und Speicherplatz.</summary>
public sealed partial class AblageDienst
{
    /// <summary>So viele Treffer zeigt die Suche.</summary>
    private const int HoechstensTreffer = 50;

    private async Task<Ablagespeicher> SpeicherAsync(CancellationToken abbruch) =>
        new(await db.Q<Dateiversion>().SumAsync(v => (long)v.Inhalt.Length, abbruch), (await Verein.VereinsprofilDienst.ProfilAsync(db, Heute, abbruch)).AblageGrenzeMb * 1024L * 1024);

    // ---- Suche ----

    /// <summary>Namen mit Tippfehlern, Inhalte nur wörtlich; gefunden wird nur, was die Person lesen darf, und nur in der neuesten Fassung.</summary>
    public async Task<IReadOnlyList<Ablagetreffer>?> SuchenAsync(string text, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        var woerter = text.Split([' ', ',', ';', '"'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(w => w.Length > 1).Distinct(StringComparer.OrdinalIgnoreCase).Take(8).ToList();
        if (woerter.Count == 0)
        {
            return [];
        }

        var baum = await BaumAsync(abbruch);
        var ordner = baum.Keys.ToList();
        var dateien = await db.Q<Datei>().Where(d => d.BeendetDurchId == null && ordner.Contains(d.OrdnerId ?? d.EinheitId!.Value)).Select(d => new { d.Id, d.Name, Wo = d.OrdnerId ?? d.EinheitId!.Value }).ToListAsync(abbruch);
        var versionen = db.Q<Dateiversion>().Where(v => v.Text != null && !db.Q<Dateiversion>().Any(w => w.DateiId == v.DateiId && w.Nummer > v.Nummer));
        foreach (var wort in woerter)
        {
            var klein = wort.ToLowerInvariant();
            versionen = versionen.Where(v => v.Text!.ToLower().Contains(klein));
        }

        var sichtbar = dateien.Select(d => d.Id).ToList();
        var inhalte = await versionen.Where(v => sichtbar.Contains(v.DateiId)).OrderByDescending(v => v.Id).Take(HoechstensTreffer).ToDictionaryAsync(v => v.DateiId, v => v.Text, abbruch);
        var suche = new Suchanfrage(text);
        return dateien.Select(d => (Datei: d, Wert: suche.Bewerten(d.Name))).Where(x => x.Wert > 0 || inhalte.ContainsKey(x.Datei.Id))
            .OrderByDescending(x => x.Wert).ThenBy(x => x.Datei.Name, StringComparer.CurrentCulture).Take(HoechstensTreffer)
            .Select(x => new Ablagetreffer(x.Datei.Id, x.Datei.Name, x.Datei.Wo, Pfad(baum, baum[x.Datei.Wo]), Dateitext.Ausschnitt(inhalte.GetValueOrDefault(x.Datei.Id), woerter))).ToList();
    }

    // ---- Verweise aus anderen Bereichen ----

    /// <summary>Lesbare Dateien zur Auswahl, z. B. für den Vertrag eines Aufführungsrechts.</summary>
    public async Task<IReadOnlyList<Dateiverweis>> ZurWahlAsync(CancellationToken abbruch = default)
    {
        var baum = await BaumAsync(abbruch);
        var ordner = baum.Keys.ToList();
        return (await db.Q<Datei>().Where(d => d.BeendetDurchId == null && ordner.Contains(d.OrdnerId ?? d.EinheitId!.Value)).Select(d => new { d.Id, d.Name, Wo = d.OrdnerId ?? d.EinheitId!.Value }).ToListAsync(abbruch))
            .Select(d => new Dateiverweis(d.Id, d.Name, Pfad(baum, baum[d.Wo]))).OrderBy(d => d.Name, StringComparer.CurrentCulture).ToList();
    }

    // ---- Links nach außen ----

    private IQueryable<Dateifreigabe> Gueltige()
    {
        var heute = Heute;
        return db.Q<Dateifreigabe>().Where(f => f.BeendetDurchId == null && f.GueltigBis >= heute);
    }

    public async Task<IReadOnlyList<Ablagefreigabe>> FreigabenAsync(Guid datei, CancellationToken abbruch = default)
    {
        await DateiAsync(datei, true, abbruch);
        var alle = await Gueltige().Where(f => f.DateiId == datei).OrderBy(f => f.GueltigBis).Select(f => new { f.Id, f.GueltigBis, f.AngelegtDurch.HandelndePersonId, f.AngelegtDurch.Zeitpunkt, Abrufe = db.Q<Freigabeabruf>().Count(a => a.DateifreigabeId == f.Id) }).ToListAsync(abbruch);
        var namen = await NamenAsync(alle.Select(f => f.HandelndePersonId), abbruch);
        return alle.ConvertAll(f => new Ablagefreigabe(f.Id, f.GueltigBis, Name(namen, f.HandelndePersonId), f.Zeitpunkt, f.Abrufe));
    }

    public async Task<string> FreigebenAsync(Guid datei, DateOnly bis, CancellationToken abbruch = default)
    {
        var (d, k, _) = await DateiAsync(datei, true, abbruch);
        if (d.Beendet)
        {
            throw Unbekannt();
        }

        if (k.NurLeitung)
        {
            throw new FachlicherFehler("VERTRAULICH", "Aus einem Ordner nur für die Leitung gibt es keine Links nach außen.");
        }

        Ablageregeln.FreigabePruefen(bis, Heute);
        var code = Zugangslink.LangerCode();
        var f = new Dateifreigabe { DateiId = d.Id, CodeHash = Zugangslink.Hash(code), GueltigBis = bis };
        f.AngelegtVon(db.NeuerVorgang("Datei nach außen freigegeben", ausfuehrung, zeit, $"bis {bis:dd.MM.yyyy}"));
        db.Add(f);
        await db.SaveChangesAsync(abbruch);
        return $"{adresse?.Server}/freigabe/{code}";
    }

    public async Task<NaechsteSchritte> FreigabeWiderrufenAsync(Guid freigabe, CancellationToken abbruch = default)
    {
        var f = await db.Q<Dateifreigabe>().FirstOrDefaultAsync(x => x.Id == freigabe && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diesen Link gibt es nicht (mehr).");
        await DateiAsync(f.DateiId, true, abbruch);
        f.BeendetVon(db.NeuerVorgang("Freigabelink widerrufen", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Der Link gilt nicht mehr.");
    }

    /// <summary>Freigabe zum Code. Liegt die Datei inzwischen im Papierkorb oder in einem Ordner nur für die Leitung, gilt der Link nicht.</summary>
    private async Task<(Dateifreigabe Freigabe, Datei Datei)?> FreigegebenAsync(string? code, CancellationToken abbruch)
    {
        if (string.IsNullOrEmpty(code) || code.Length > 100)
        {
            return null;
        }

        var hash = Zugangslink.Hash(code);
        if (await Gueltige().FirstOrDefaultAsync(f => f.CodeHash == hash, abbruch) is not { } f || await db.Q<Datei>().AsNoTracking().FirstOrDefaultAsync(d => d.Id == f.DateiId && d.BeendetDurchId == null, abbruch) is not { } datei)
        {
            return null;
        }

        for (var o = datei.OrdnerId; o is { } id;)
        {
            var ordner = await db.Q<Ordner>().AsNoTracking().FirstAsync(x => x.Id == id, abbruch);
            if (ordner.NurLeitung)
            {
                return null;
            }

            o = ordner.UebergeordneterOrdnerId;
        }

        return (f, datei);
    }

    /// <summary>Für die Seite hinter dem Link, ohne Anmeldung; <c>null</c> = gilt nicht (mehr).</summary>
    public async Task<Freigabeseite?> FreigabeseiteAsync(string? code, CancellationToken abbruch = default) =>
        await FreigegebenAsync(code, abbruch) is { } x
            ? new(await Verein.VereinsprofilDienst.VereinsnameAsync(db, Heute, abbruch), x.Datei.Name,
                await db.Q<Dateiversion>().Where(v => v.DateiId == x.Datei.Id).OrderByDescending(v => v.Nummer).Select(v => (long)v.Inhalt.Length).FirstAsync(abbruch), x.Freigabe.GueltigBis)
            : null;

    /// <summary>Neueste Fassung über den Link; jeder Abruf steht im Ausgabeprotokoll.</summary>
    public async Task<Ablageinhalt?> FreigabeOeffnenAsync(string? code, CancellationToken abbruch = default)
    {
        if (await FreigegebenAsync(code, abbruch) is not { } x)
        {
            return null;
        }

        var v = await db.Q<Dateiversion>().AsNoTracking().Where(v => v.DateiId == x.Datei.Id).OrderByDescending(v => v.Nummer).FirstAsync(abbruch);
        var abruf = new Freigabeabruf { DateifreigabeId = x.Freigabe.Id };
        abruf.Durch(Vorgang.Neu(Ausgabeprotokoll.Art, zeit.GetUtcNow(), Kanal.Oeffentlich, grund: "Datei aus der Ablage: über einen Link nach außen"));
        db.Add(abruf);
        await db.SaveChangesAsync(abbruch);
        return new(x.Datei.Name, v.Medientyp, v.Inhalt);
    }
}
