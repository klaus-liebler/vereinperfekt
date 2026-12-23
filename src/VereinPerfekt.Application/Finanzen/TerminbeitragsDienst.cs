using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Auswaerts;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Finanzen;

public sealed record Terminsatzzeile(string Gruppe, Terminbeitrag Satz);

/// <param name="BetragCent"><c>null</c> = die Gruppe zahlt nichts mehr je Termin.</param>
public sealed record Terminsatzentwurf(long? BetragCent, int AbAlter = 0, long? MonatHoechstensCent = null, long? JahrHoechstensCent = null);

/// <param name="Quartal">Gezeigtes Quartal.</param>
/// <param name="Abgeschlossen">Erst dann lässt es sich abrechnen.</param>
/// <param name="Saetze">Was am ersten Tag des Quartals gilt.</param>
/// <param name="Gruppen">Zur Auswahl für eine neue Regel.</param>
/// <param name="OhneAnwesenheit">Termine, für die noch niemand die Anwesenheit eingetragen hat; sie fehlen in der Rechnung.</param>
/// <param name="TeilweiseGeloescht">Die Löschfrist hat schon Anwesenheit dieses Quartals entfernt.</param>
/// <param name="DarfFuehren">Ob die angemeldete Person ändern und vorlegen darf.</param>
public sealed record Terminbeitragsuebersicht(Abrechnungszeitraum Quartal, bool Abgeschlossen, IReadOnlyList<Terminsatzzeile> Saetze, IReadOnlyList<Einheitsangaben> Gruppen,
    IReadOnlyList<(string Gruppe, int Termine)> OhneAnwesenheit, bool TeilweiseGeloescht, Freigabe DarfFuehren);

/// <summary>Besuchte Termine, die noch nicht abgerechnet sind.</summary>
public sealed record MeineTermine(string Quartal, string Name, string Text, long BetragCent);

/// <summary>
/// Beitrag je besuchtem Termin (UC-311, FA-311): Regel je Gruppe, Befreiungen und die eigene Aufstellung. Gerechnet wird in <see cref="Terminabrechnung"/>,
/// abgerechnet über den <see cref="BeitragsDienst"/>.
/// </summary>
public sealed class TerminbeitragsDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, AuswaertsDienst familie)
{
    private static readonly Folgeschritt Ansehen = new("Beitrag je Termin ansehen", "/finanzen/terminbeitraege", true);

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    private Task<Freigabe> DarfFuehrenAsync(CancellationToken abbruch) => Kassenrechte.FuehrenAsync(db, ausfuehrung, Heute, abbruch);

    /// <summary>Eigene Besuche und die der Familie im laufenden und im letzten Quartal, soweit sie etwas kosten und noch nicht abgerechnet sind.</summary>
    public async Task<IReadOnlyList<MeineTermine>> MeineAsync(CancellationToken abbruch = default)
    {
        var ich = ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
        var meine = (await familie.VertreteneAsync(ich, abbruch)).Append(ich).ToHashSet();
        var namen = await Zahlerregel.NamenAsync(db, Heute, [.. meine], abbruch);
        var jetzt = Terminabrechnung.Quartal(Heute);
        var ergebnis = new List<MeineTermine>();
        foreach (var q in new[] { Terminabrechnung.Quartal(jetzt.Von.AddDays(-1)), jetzt })
        {
            var posten = (await Terminabrechnung.RechnenAsync(db, q.Von, meine, abbruch)).Posten;
            var berechnet = posten.Count == 0 ? [] : await Terminabrechnung.BerechnetAsync(db, q.Von, abbruch);
            ergebnis.AddRange(posten.Where(p => !berechnet.ContainsKey((p.PersonId, p.EinheitId!.Value)))
                .Select(p => new MeineTermine(q.Text, namen[p.PersonId], p.Text, p.BetragCent)).OrderBy(m => m.Name, StringComparer.CurrentCulture));
        }

        return ergebnis;
    }

    /// <param name="tag">Irgendein Tag des Quartals.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<Terminbeitragsuebersicht> UebersichtAsync(DateOnly tag, CancellationToken abbruch = default)
    {
        (await Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        var q = Terminabrechnung.Quartal(tag);
        var einheiten = await db.Gueltig<Einheitsangaben>(q.Bis).AsNoTracking().ToListAsync(abbruch);
        var namen = einheiten.ToDictionary(e => e.EinheitId, e => e.Name);
        var saetze = await db.Gueltig<Terminbeitrag>(q.Von).AsNoTracking().ToListAsync(abbruch);
        var aelteste = await Terminabrechnung.AeltesteAsync(db, Heute, abbruch);
        var ab = q.Von > aelteste ? q.Von : aelteste;
        var ohne = saetze.Count == 0 || ab > q.Bis || ab > Heute ? []
            : (await AnwesenheitDienst.OhneAnwesenheitAsync(db, Heute, zeit, saetze.Select(s => s.EinheitId).ToHashSet(), Heute.DayNumber - ab.DayNumber, abbruch)).Where(v => v.Datum <= q.Bis).ToList();
        return new(q, q.Bis < Heute,
            saetze.Select(s => new Terminsatzzeile(namen.GetValueOrDefault(s.EinheitId, "Frühere Gruppe"), s)).OrderBy(z => z.Gruppe, StringComparer.CurrentCulture).ToList(),
            einheiten.Where(e => e.Art is not (Einheitsart.Verein or Einheitsart.Gremium)).OrderBy(e => e.Name, StringComparer.CurrentCulture).ToList(),
            ohne.GroupBy(v => v.EinheitId).Select(g => (namen.GetValueOrDefault(g.Key, "Frühere Gruppe"), g.Count())).OrderBy(g => g.Item1, StringComparer.CurrentCulture).ToList(),
            q.Von < aelteste, await DarfFuehrenAsync(abbruch));
    }

    /// <param name="einheitId">Gruppe oder Abteilung mit eigenen Terminen.</param>
    /// <param name="entwurf">Neue Regel.</param>
    /// <param name="ab">Erster Tag eines Quartals, frühestens des laufenden; so gilt in jedem Quartal genau eine Regel.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<NaechsteSchritte> SatzSetzenAsync(Guid einheitId, Terminsatzentwurf entwurf, DateOnly ab, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(entwurf);
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        if (ab != Terminabrechnung.Quartal(ab).Von || ab < Terminabrechnung.Quartal(Heute).Von || ab > Heute.AddYears(5))
        {
            throw new FachlicherFehler("QUARTAL_UNGUELTIG", "Die Regel kann ab dem Beginn des laufenden oder eines späteren Quartals gelten. Frühere Quartale bleiben, wie sie waren.");
        }

        if (entwurf.BetragCent is <= 0 or > 10_000 || entwurf.MonatHoechstensCent is <= 0 or > 100_000 || entwurf.JahrHoechstensCent is <= 0 or > 1_000_000)
        {
            throw new FachlicherFehler("BETRAG_UNGUELTIG", "Bitte mehr als 0 und höchstens 100 € je Termin, 1.000 € im Monat und 10.000 € im Jahr angeben.");
        }

        if (entwurf.AbAlter is < 0 or > 120)
        {
            throw new FachlicherFehler("ALTER_UNGUELTIG", "Bitte ein Alter zwischen 0 und 120 angeben.");
        }

        var gruppe = await db.Gueltig<Einheitsangaben>(ab).Where(e => e.EinheitId == einheitId && e.Art != Einheitsart.Verein && e.Art != Einheitsart.Gremium).Select(e => e.Name).FirstOrDefaultAsync(abbruch)
                     ?? throw new FachlicherFehler("EINHEIT_UNBEKANNT", "Diese Abteilung oder Gruppe gibt es am gewählten Tag nicht.");
        var bisher = await db.Q<Terminbeitrag>().Where(s => s.EinheitId == einheitId && s.ErsetztDurchId == null).ToListAsync(abbruch);
        db.Anwenden(Zeitachse.Setzen(bisher, entwurf.BetragCent is { } cent ? new Terminbeitrag
        {
            EinheitId = einheitId, BetragCent = cent, AbAlter = entwurf.AbAlter, MonatHoechstensCent = entwurf.MonatHoechstensCent, JahrHoechstensCent = entwurf.JahrHoechstensCent,
        } : null, ab, null, db.NeuerVorgang("Beitrag je Termin geändert", ausfuehrung, zeit), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit(entwurf.BetragCent is { } c ? $"{gruppe}: {Geld.Text(c)} je besuchtem Termin, gültig ab {ab:dd.MM.yyyy}." : $"{gruppe}: Ab {ab:dd.MM.yyyy} kostet ein Termin nichts mehr.",
            Ansehen, new Folgeschritt("Gruppe informieren", "nachrichten"));
    }

    // ---- Befreiung einer Person ----

    public async Task<IReadOnlyList<Befreiung>> BefreiungenAsync(Guid personId, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        return await Befreiungen.LadenAsync(db, personId, Befreiungsart.Terminbeitrag, abbruch);
    }

    /// <param name="personId">Das Mitglied.</param>
    /// <param name="grund"><c>null</c> = ab dem Datum nicht mehr befreit.</param>
    /// <param name="ab">Gilt ab.</param>
    /// <param name="bis">Letzter Tag; leer = bis auf Weiteres.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<NaechsteSchritte> BefreienAsync(Guid personId, Befreiungsgrund? grund, DateOnly ab, DateOnly? bis, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        if (!await db.Q<Person>().AnyAsync(p => p.Id == personId, abbruch))
        {
            throw new FachlicherFehler("PERSON_UNBEKANNT", "Diese Person gibt es nicht.");
        }

        await Befreiungen.SetzenAsync(db, personId, Befreiungsart.Terminbeitrag, grund, ab, bis, db.NeuerVorgang("Befreiung vom Beitrag je Termin geändert", ausfuehrung, zeit), abbruch);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit(grund is null ? $"Ab {ab:dd.MM.yyyy} kosten besuchte Termine wieder den üblichen Beitrag." : "Die Befreiung ist eingetragen.", Ansehen);
    }
}
