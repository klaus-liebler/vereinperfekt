using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Termine;

public sealed record Gruppenabmeldung(Guid Id, Guid PersonId, string Name, DateOnly Von, DateOnly Bis, int Abgesagt);

/// <param name="Zeilen">Nur was die Leitung für diese Gruppe eingetragen hat; selbst gemeldete Abwesenheiten sieht sie nicht als Zeitraum.</param>
public sealed record Gruppenabmeldungen(IReadOnlyList<Gruppenabmeldung> Zeilen, IReadOnlyList<(Guid Id, string Name)> Mitglieder);

/// <summary>Die Leitung meldet ein Mitglied für einen Zeitraum von ihrer Gruppe ab, z. B. nach einem Anruf (UC-709). Andere Gruppen und Aufgaben bleiben unberührt.</summary>
public sealed partial class AbwesenheitDienst
{
    public async Task<Gruppenabmeldungen> GruppenabmeldungenAsync(Guid einheit, CancellationToken abbruch = default)
    {
        Angemeldet();
        (await Terminplanlader.DarfLeitenAsync(turniere, einheit, abbruch)).Sicherstellen();
        var alle = await db.Q<Abwesenheit>().AsNoTracking().Where(a => a.EinheitId == einheit && a.BeendetDurchId == null && a.Bis >= Heute).ToListAsync(abbruch);
        var mitglieder = await db.Gueltig<Mitgliedschaft>(Heute).Where(m => m.EinheitId == einheit && m.Status == Mitgliedsstatus.Aktiv).Select(m => m.PersonId).Distinct().ToListAsync(abbruch);
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, [.. alle.Select(a => a.PersonId).Union(mitglieder)], abbruch);
        var zeilen = new List<Gruppenabmeldung>();
        foreach (var a in alle)
        {
            zeilen.Add(new(a.Id, a.PersonId, namen.GetValueOrDefault(a.PersonId, "?"), a.Von, a.Bis, (await GeltendeAbsagenAsync(a, abbruch)).Count));
        }

        return new([.. zeilen.OrderBy(z => z.Name, StringComparer.CurrentCulture).ThenBy(z => z.Von)],
            [.. mitglieder.Select(p => (p, namen.GetValueOrDefault(p, "?"))).OrderBy(p => p.Item2, StringComparer.CurrentCulture)]);
    }

    /// <summary>Welche Termine der Gruppe in den Zeitraum fallen; ändert nichts.</summary>
    public async Task<IReadOnlyList<(DateOnly Datum, TimeOnly Beginn)>> GruppentermineAsync(Guid einheit, DateOnly von, DateOnly bis, CancellationToken abbruch = default)
    {
        Angemeldet();
        (await Terminplanlader.DarfLeitenAsync(turniere, einheit, abbruch)).Sicherstellen();
        Abwesenheitsregeln.Pruefen(von, bis, Heute).Sicherstellen();
        return [.. (await KommendeAsync(einheit, von, bis, abbruch)).Select(v => (v.Datum, v.Beginn))];
    }

    private async Task<List<Terminvorkommen>> KommendeAsync(Guid einheit, DateOnly von, DateOnly bis, CancellationToken abbruch)
    {
        var ab = von < Heute ? Heute : von;
        return (await Terminplanlader.LadenAsync(db, Heute, ab, abbruch)).Vorkommen(ab, bis, new HashSet<Guid> { einheit }).Where(v => v.Ausfall is null && !Rueckmeldungen.Begonnen(v, zeit)).ToList();
    }

    public async Task<NaechsteSchritte> VonGruppeAbmeldenAsync(Guid einheit, Guid person, DateOnly von, DateOnly bis, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        db.NeuBeginnen();
        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.SperrenAsync(Terminplanlader.Sperre, abbruch);
        (await Terminplanlader.DarfLeitenAsync(turniere, einheit, abbruch)).Sicherstellen();
        Abwesenheitsregeln.Pruefen(von, bis, Heute).Sicherstellen();
        if (!await db.Gueltig<Mitgliedschaft>(Heute).AnyAsync(m => m.EinheitId == einheit && m.PersonId == person && m.Status == Mitgliedsstatus.Aktiv, abbruch))
        {
            throw new FachlicherFehler("NICHT_IN_GRUPPE", "Bitte ein aktives Mitglied dieser Gruppe wählen.");
        }

        var name = (await Versammlungsrechte.NamenAsync(db, Heute, [person], abbruch)).GetValueOrDefault(person, "?");
        if (await db.Q<Abwesenheit>().AnyAsync(a => a.PersonId == person && a.EinheitId == einheit && a.BeendetDurchId == null && a.Von <= bis && a.Bis >= von, abbruch))
        {
            throw new FachlicherFehler("SCHON_GEMELDET", $"{name} ist in dieser Zeit schon von der Gruppe abgemeldet. Zum Ändern bitte erst „Doch da“ wählen.");
        }

        var vorgang = db.NeuerVorgang("Von der Gruppe abgemeldet", ausfuehrung, zeit);
        var neu = new Abwesenheit { PersonId = person, EinheitId = einheit, Von = von, Bis = bis, TermineAbsagen = true };
        neu.AngelegtVon(vorgang);
        db.Add(neu);
        if (person != ich)
        {
            var gruppe = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.EinheitId == einheit).Select(e => e.Name).FirstAsync(abbruch);
            await Familienpost.AnAsync(db, postausgang, vorgang, Heute, [person], "abwesenheit", $"{gruppe}: abgemeldet",
                $"die Leitung hat {name} vom {von:dd.MM.} bis {bis:dd.MM.yyyy} bei {gruppe} abgemeldet. Stimmt das nicht, wählen Sie unter „Abwesenheit“ bitte „Doch da“.\n\nAbwesenheit in VereinPerfekt: abwesenheit", "Abwesenheit", abbruch);
        }

        await db.SaveChangesAsync(abbruch);
        var abgesagt = await GruppeAbsagenAsync(neu, [], null, abbruch);
        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        return NaechsteSchritte.Mit($"{name} ist vom {von:dd.MM.} bis {bis:dd.MM.yyyy} abgemeldet"
            + (abgesagt switch { 0 => "; zurzeit steht kein weiterer Termin an.", 1 => ": 1 Termin.", _ => $": {abgesagt} Termine." }), new Folgeschritt("Termine der Gruppe", $"regeltermin?gruppe={einheit}"));
    }

    /// <summary>Sagt die Termine der einen Gruppe ab, wo es noch keine Absage gibt. Schon selbst Beantwortetes (<paramref name="beantwortet"/>) bleibt.</summary>
    private async Task<int> GruppeAbsagenAsync(Abwesenheit a, HashSet<Terminschluessel> beantwortet, Automatikauftrag? auftrag, CancellationToken abbruch)
    {
        var termine = (await KommendeAsync(a.EinheitId!.Value, a.Von, a.Bis, abbruch)).Where(v => !beantwortet.Contains(v.Schluessel)).ToList();
        var letzte = await Rueckmeldungen.LetzteAsync(db, termine.Select(v => v.Abweichung?.Id).OfType<Guid>().ToList(), abbruch);
        var abgesagt = 0;
        foreach (var v in termine.Where(v => v.Abweichung is not { } g || letzte.GetValueOrDefault((g.Id, a.PersonId))?.Antwort != Antwort.Absage))
        {
            try
            {
                await anwesenheit.AntwortenAsync(v.Schluessel, a.PersonId, Antwort.Absage, null, abbruch, a.Id, auftrag);
                abgesagt++;
            }
            catch (FachlicherFehler)
            {
                // z. B. nach Probenplan nicht eingeladen oder ausgetreten; die Prüfungen liegen vor dem ersten Schreiben
            }
        }

        return abgesagt;
    }
}
