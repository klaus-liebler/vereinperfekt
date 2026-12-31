using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Instandhaltung;
using VereinPerfekt.Application.Inventar;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using CorePerfect.Ressourcen;

namespace VereinPerfekt.Application.Termine;

/// <param name="Merkmale">Ja/Nein-Merkmale, die der Raum haben soll.</param>
public sealed record Raumwunsch(DateTime Von, DateTime Bis, Raumnutzung? Nutzung = null, int? Personen = null, bool Stufenlos = false, IReadOnlyCollection<Guid>? Merkmale = null);

/// <param name="Hindernis">Warum er nicht geht; leer = frei.</param>
/// <param name="Hinweise">Was man wissen sollte: „Beamer: nicht bekannt“, offener Mangel.</param>
/// <param name="Platz">Personen bei der gewünschten Nutzung, falls bekannt.</param>
public sealed record Raumvorschlag(RaumAnsicht Raum, string? Hindernis, IReadOnlyList<string> Hinweise, int? Platz);

/// <param name="Wer">Verantwortliche Person; nur für sie selbst und wer Räume verwaltet.</param>
public sealed record Raumreservierungszeile(Guid Id, Guid RaumId, string Raum, DateTime Von, DateTime Bis, string Zweck, string Wer, bool Eigene, bool Freigegeben, Guid? VeranstaltungId = null)
{
    public string Wann => Von.Date == Bis.Date ? $"{Von:dd.MM.yyyy HH:mm} bis {Bis:HH:mm} Uhr" : $"{Von:dd.MM.yyyy HH:mm} bis {Bis:dd.MM.yyyy HH:mm} Uhr";
}

/// <summary>Reservierter Raum auf der Seite der Veranstaltung.</summary>
public sealed record Veranstaltungsraum(Guid RaumId, string Raum, DateTime Von, DateTime Bis, bool Freigegeben);

/// <param name="Direkt">Reserviert ohne Freigabe.</param>
/// <param name="Verwaltet">Gibt frei, lehnt ab und reserviert für andere.</param>
public sealed record Reservierungsrechte(bool Direkt, bool Verwaltet);

/// <summary>Räume außerhalb der Gruppentermine reservieren (UC-708): Leitungen direkt, Mitglieder mit Freigabe (Klaus, 21.12.2026).</summary>
public sealed class ReservierungsDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, RaumDienst raeume, AusstattungsDienst ausstattung, Postausgang postausgang, Veranstaltungen.VeranstaltungsDienst veranstaltungen)
{
    public const int HoechstensTage = 14, VorausTage = 365;

    private static readonly Rolle[] Leitungen = [.. RaumDienst.Pflegend, Rolle.Uebungsleitung, Rolle.Jugendleitung, Rolle.Kassenwart, Rolle.Geraetewart, Rolle.Inklusionsbeauftragte, Rolle.Kinderschutzbeauftragte, Rolle.Sponsoring];

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    private DateTime Jetzt => Vereinszeit.Lokal(zeit.GetUtcNow());

    private Guid Angemeldet() => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    public async Task<Reservierungsrechte> RechteAsync(CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var rollen = await db.Gueltig<Funktion>(Heute).Where(f => f.PersonId == ich).Select(f => f.Rolle).ToListAsync(abbruch);
        return new(rollen.Any(Leitungen.Contains), rollen.Any(RaumDienst.Pflegend.Contains));
    }

    /// <summary>Mitglieder, für die reserviert werden kann; nur für die Verwaltung der Räume.</summary>
    public async Task<IReadOnlyList<Auswahl>> PersonenAsync(CancellationToken abbruch = default)
    {
        if (!(await RechteAsync(abbruch)).Verwaltet)
        {
            return [];
        }

        var personen = await db.Gueltig<Mitgliedschaft>(Heute).Select(m => m.PersonId).Distinct().ToListAsync(abbruch);
        return (await Versammlungsrechte.NamenAsync(db, Heute, personen, abbruch)).Select(n => new Auswahl(n.Key, n.Value)).OrderBy(p => p.Name, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>Alle Räume zum Wunsch: freie und passende zuerst, bei den anderen steht, warum es nicht geht.</summary>
    public async Task<IReadOnlyList<Raumvorschlag>> VorschlaegeAsync(Raumwunsch wunsch, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(wunsch);
        var ich = Angemeldet();
        ZeitPruefen(wunsch.Von, wunsch.Bis);
        var alle = await raeume.ListeAsync(abbruch);
        var stand = await ausstattung.AlleAsync(abbruch);
        var katalog = (await ausstattung.KatalogAsync(abbruch)).Where(k => wunsch.Merkmale?.Contains(k.Merkmal.Id) == true).ToList();
        var plan = await PlanAsync(wunsch.Von, abbruch);
        var belegt = Belegungen(plan, wunsch.Von, wunsch.Bis);
        var namen = alle.ToDictionary(r => r.Id, r => r.Pfad);
        var maengel = (await InstandhaltungsDienst.MaengelAsync(db, new Dictionary<Guid, string>(), namen, ich, Heute, abbruch)).ToLookup(m => m.Ziel.RaumId!.Value);
        var gesperrt = await UngeprueftAsync(namen, abbruch);
        return alle.Select(r =>
        {
            var hinweise = maengel[r.Id].Where(m => m.NichtBenutzen || m.Dringlichkeit != Dringlichkeit.Normal).Select(m => $"Mangel gemeldet: {m.Text}").ToList();
            var platz = wunsch.Nutzung is { } n && stand[r.Id].Kapazitaeten.TryGetValue(n, out var p) ? p : (int?)null;
            string? hindernis = Belegungsregeln.ImWeg(Neu(r.Id, wunsch.Von, wunsch.Bis), belegt, plan.Raeume).FirstOrDefault() is { } b ? ImWegText(b)
                : gesperrt.Contains(r.Id) ? "gesperrt bis zur bestandenen Nachprüfung"
                : wunsch.Personen > platz ? $"nur für {platz} Personen"
                : wunsch.Stufenlos && r.Stufenlos == false ? "nicht stufenlos" : null;
            if (wunsch.Personen is not null && platz is null)
            {
                hinweise.Add("Personenzahl: nicht bekannt");
            }

            if (wunsch.Stufenlos && r.Stufenlos is null)
            {
                hinweise.Add("stufenlos: nicht bekannt");
            }

            foreach (var k in katalog)
            {
                var wert = stand[r.Id].Merkmale.FirstOrDefault(m => m.Merkmal.Merkmal.Id == k.Merkmal.Id)?.Wert;
                switch (k.Regel.Erfuellt(wert, new(JaNein: true)))
                {
                    case false: hindernis ??= $"{k.Merkmal.Name}: nein"; break;
                    case null: hinweise.Add($"{k.Merkmal.Name}: nicht bekannt"); break;
                }
            }

            return new Raumvorschlag(r, hindernis, hinweise, platz);
        }).OrderBy(v => v.Hindernis is not null).ThenBy(v => v.Hinweise.Count).ToList();   // sonst Baumreihenfolge
    }

    /// <summary>Reserviert oder fragt an, je nach Recht. Eine Anfrage hält den Raum schon frei.</summary>
    /// <param name="person">Verantwortlich; leer = die angemeldete Person. Für andere nur durch die Verwaltung der Räume.</param>
    public async Task<NaechsteSchritte> ReservierenAsync(Guid raumId, DateTime von, DateTime bis, string? zweck, Guid? person = null, Guid? veranstaltung = null, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var rechte = await RechteAsync(abbruch);
        ZeitPruefen(von, bis);
        var text = VersammlungsDienst.Kurz(zweck, "Bitte sagen, wofür Sie den Raum brauchen");
        if (person is { } p && p != ich && (!rechte.Verwaltet || (await PersonenAsync(abbruch)).All(x => x.Id != p)))
        {
            throw new FachlicherFehler("FUER_ANDERE", "Für andere reservieren Abteilungsleitung, Vorstand und Geschäftsführung, und nur für Mitglieder.", "Abteilungsleitung, Vorstand, Geschäftsführung");
        }

        if (veranstaltung is { } fuer)
        {
            var v = await veranstaltungen.ZumLeitenAsync(fuer, abbruch);
            if (DateOnly.FromDateTime(von) > v.LetzterTag.AddDays(HoechstensTage) || DateOnly.FromDateTime(bis) < v.ErsterTag.AddDays(-HoechstensTage))
            {
                throw new FachlicherFehler("ZEIT_PASST_NICHT", $"„{v.Name}“ ist {v.ImSatz()}. Bitte den Zeitraum prüfen.");
            }
        }

        db.NeuBeginnen();
        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.SperrenAsync(Terminplanlader.Sperre, abbruch);
        var namen = (await raeume.ListeAsync(abbruch)).ToDictionary(r => r.Id, r => r.Pfad);
        if (!namen.TryGetValue(raumId, out var raum))
        {
            throw new FachlicherFehler("RAUM_UNBEKANNT", "Diesen Raum gibt es nicht.");
        }

        if ((await UngeprueftAsync(namen, abbruch)).Contains(raumId))
        {
            throw new FachlicherFehler("GESPERRT", $"{raum} ist gesperrt, bis eine Nachprüfung bestanden ist.", abhilfe: new("Raum ansehen", $"raeume/{raumId}"));
        }

        var plan = await PlanAsync(von, abbruch);
        if (Belegungsregeln.ImWeg(Neu(raumId, von, bis), Belegungen(plan, von, bis), plan.Raeume).FirstOrDefault() is { } b)
        {
            throw new FachlicherFehler("RAUM_BELEGT", $"{raum} ist nicht frei: {ImWegText(b)}.", abhilfe: new("Belegungsplan ansehen", $"regeltermin/belegung?ab={b.Von:yyyy-MM-dd}"));
        }

        var vorgang = db.NeuerVorgang(rechte.Direkt ? "Raum reserviert" : "Raum angefragt", ausfuehrung, zeit);
        var r = new Raumreservierung { RaumId = raumId, PersonId = person ?? ich, Beginn = Zeitpunkt(von), Ende = Zeitpunkt(bis), Zweck = text, VeranstaltungId = veranstaltung };
        r.AngelegtVon(vorgang);
        if (rechte.Direkt)
        {
            (r.FreigegebenDurch, r.FreigegebenDurchId) = (vorgang, vorgang.Id);
        }

        db.Add(r);
        await db.SaveChangesAsync(abbruch);
        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        return NaechsteSchritte.Mit(rechte.Direkt ? $"{raum} ist reserviert." : $"{raum} ist angefragt und so lange frei gehalten. Sie bekommen Bescheid, sobald jemand entschieden hat.",
            new Folgeschritt("Belegungsplan ansehen", $"regeltermin/belegung?ab={von:yyyy-MM-dd}", true));
    }

    /// <summary>Kommende und laufende: die eigenen, für die Verwaltung der Räume alle. Anfragen zuerst.</summary>
    public async Task<IReadOnlyList<Raumreservierungszeile>> ListeAsync(CancellationToken abbruch = default)
    {
        var (ich, verwaltet, jetzt) = (Angemeldet(), (await RechteAsync(abbruch)).Verwaltet, zeit.GetUtcNow());
        var alle = await db.Q<Raumreservierung>().AsNoTracking().Where(r => r.BeendetDurchId == null && r.Ende > jetzt && (verwaltet || r.PersonId == ich)).ToListAsync(abbruch);
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, alle.Select(r => r.PersonId).Distinct().ToList(), abbruch);
        var raum = (await raeume.ListeAsync(abbruch)).ToDictionary(r => r.Id, r => r.Pfad);
        return alle.OrderBy(r => r.Freigegeben).ThenBy(r => r.Beginn).Select(r => new Raumreservierungszeile(r.Id, r.RaumId, raum.GetValueOrDefault(r.RaumId, "?"), Vereinszeit.Lokal(r.Beginn), Vereinszeit.Lokal(r.Ende),
            r.Zweck, namen.GetValueOrDefault(r.PersonId, "?"), r.PersonId == ich, r.Freigegeben, r.VeranstaltungId)).ToList();
    }

    /// <summary>Kommende Veranstaltungen, die die Person leitet; dafür kann sie einen Raum reservieren.</summary>
    public async Task<IReadOnlyList<Veranstaltungen.Veranstaltungszeile>> VeranstaltungenAsync(CancellationToken abbruch = default) =>
        [.. (await veranstaltungen.ListeAsync(abbruch)).Kommende.Where(v => v.Leite && !v.Abgesagt)];

    /// <summary>Räume einer Veranstaltung. Wer die Seite sieht, darf auch das wissen; das prüft der Aufrufer über die Ansicht der Veranstaltung.</summary>
    public async Task<IReadOnlyList<Veranstaltungsraum>> ZuVeranstaltungAsync(Guid veranstaltung, CancellationToken abbruch = default)
    {
        Angemeldet();
        var alle = await db.Q<Raumreservierung>().AsNoTracking().Where(r => r.VeranstaltungId == veranstaltung && r.BeendetDurchId == null).OrderBy(r => r.Beginn).ToListAsync(abbruch);
        var raum = alle.Count == 0 ? [] : (await raeume.ListeAsync(abbruch)).ToDictionary(r => r.Id, r => r.Pfad);
        return [.. alle.Select(r => new Veranstaltungsraum(r.RaumId, raum.GetValueOrDefault(r.RaumId, "?"), Vereinszeit.Lokal(r.Beginn), Vereinszeit.Lokal(r.Ende), r.Freigegeben))];
    }

    public async Task<NaechsteSchritte> FreigebenAsync(Guid id, CancellationToken abbruch = default)
    {
        (await raeume.DarfPflegenAsync(abbruch)).Sicherstellen();
        var r = await LadenAsync(id, abbruch);
        if (r.Freigegeben)
        {
            return NaechsteSchritte.Mit("Die Reservierung ist schon freigegeben.");
        }

        var vorgang = db.NeuerVorgang("Raumreservierung freigegeben", ausfuehrung, zeit);
        (r.FreigegebenDurch, r.FreigegebenDurchId) = (vorgang, vorgang.Id);
        r.GeaendertVon(vorgang);
        await BescheidAsync(r, vorgang, "freigegeben", null, abbruch);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Freigegeben; die Person bekommt Bescheid.");
    }

    /// <summary>Zurückziehen (selbst) oder ablehnen und aufheben (Verwaltung, mit Grund).</summary>
    public async Task<NaechsteSchritte> AufhebenAsync(Guid id, string? grund, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var r = await LadenAsync(id, abbruch);
        if (r.PersonId == ich)
        {
            r.BeendetVon(db.NeuerVorgang("Raumreservierung zurückgezogen", ausfuehrung, zeit, InventarDienst.Leer(grund, 400)));
            await db.SaveChangesAsync(abbruch);
            return NaechsteSchritte.Mit("Die Reservierung ist zurückgezogen; der Raum ist wieder frei.");
        }

        (await raeume.DarfPflegenAsync(abbruch)).Sicherstellen();
        var text = VersammlungsDienst.Kurz(grund, "Bitte kurz sagen, warum es nicht geht");
        var wort = r.Freigegeben ? "aufgehoben" : "abgelehnt";
        var vorgang = db.NeuerVorgang($"Raumreservierung {wort}", ausfuehrung, zeit, text);
        r.BeendetVon(vorgang);
        await BescheidAsync(r, vorgang, wort, text, abbruch);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Die Reservierung ist {wort}; die Person bekommt Bescheid.");
    }

    /// <summary>Löscht vergangene Reservierungen nach der Aufbewahrungsfrist (wie Ausleihen).</summary>
    public async Task<int> AlteLoeschenAsync(CancellationToken abbruch = default)
    {
        var frist = Aufbewahrungsfristen.Aus(await db.Gueltig<Aufbewahrungsfrist>(Heute).ToListAsync(abbruch)).Ausleihen;
        var grenze = zeit.GetUtcNow().AddDays(-frist);
        var alte = await db.Q<Raumreservierung>().Where(r => r.Ende < grenze).ToListAsync(abbruch);
        if (alte.Count == 0)
        {
            return 0;
        }

        db.RemoveRange(alte);
        db.Add(Vorgang.Neu("Raumreservierungen gelöscht", zeit.GetUtcNow(), Kanal.Automatik, regel: $"Löschfrist {frist} Tage nach dem Ende", grund: $"{alte.Count} Reservierungen"));
        await db.SaveChangesAsync(abbruch);
        return alte.Count;
    }

    private async Task BescheidAsync(Raumreservierung r, Vorgang vorgang, string wort, string? grund, CancellationToken abbruch)
    {
        var raum = (await RaumDienst.RaeumeAsync(db, Heute, abbruch)).FirstOrDefault(x => x.Id == r.RaumId)?.Pfad ?? "Raum";
        await Familienpost.AnAsync(db, postausgang, vorgang, Heute, [r.PersonId], "raeume/reservieren", $"Raum {wort}: {raum}",
            $"Ihre Reservierung für {raum} ab {Vereinszeit.Lokal(r.Beginn):dd.MM.yyyy HH:mm} Uhr ({r.Zweck}) ist {wort}.{(grund is null ? "" : $"\n\nGrund: {grund}")}", "Raumreservierung", abbruch);
    }

    private async Task<Raumreservierung> LadenAsync(Guid id, CancellationToken abbruch)
    {
        var jetzt = zeit.GetUtcNow();
        return await db.Q<Raumreservierung>().FirstOrDefaultAsync(r => r.Id == id && r.BeendetDurchId == null && r.Ende > jetzt, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diese Reservierung gibt es nicht mehr.");
    }

    /// <summary>Räume, deren letzte Prüfung nicht bestanden wurde, samt Teilen und dem Ganzen.</summary>
    private async Task<HashSet<Guid>> UngeprueftAsync(IReadOnlyDictionary<Guid, string> namen, CancellationToken abbruch)
    {
        var betroffen = (await InstandhaltungsDienst.PruefungenAsync(db, new Dictionary<Guid, string>(), namen, Heute, abbruch)).Where(p => p.Zustand == Pruefzustand.NichtBestanden).Select(p => p.Ziel.RaumId!.Value).ToList();
        var baum = new Raumbaum(await db.Gueltig<Raumangaben>(Heute).ToDictionaryAsync(r => r.RaumId, r => r.UebergeordneterRaumId, abbruch));
        return namen.Keys.Where(r => betroffen.Any(b => baum.Ueberschneidet(b, r))).ToHashSet();
    }

    private Task<Terminplan> PlanAsync(DateTime von, CancellationToken abbruch) => Terminplanlader.LadenAsync(db, Heute, DateOnly.FromDateTime(von).AddDays(-1), abbruch);

    private static IReadOnlyList<Belegungseintrag> Belegungen(Terminplan plan, DateTime von, DateTime bis) => plan.Belegungen(DateOnly.FromDateTime(von), DateOnly.FromDateTime(bis));

    private static Belegungseintrag Neu(Guid raum, DateTime von, DateTime bis) => new("neu", raum, von, bis, "", Belegungsart.Reservierung);

    /// <summary>Ohne Namen und Zweck; wer reserviert hat, geht andere nichts an.</summary>
    private static string ImWegText(Belegungseintrag b) => b.Art switch
    {
        Belegungsart.Sperre => $"gesperrt bis {b.Bis.AddDays(-1):dd.MM.yyyy} ({b.Titel})",
        Belegungsart.Termin => $"Termin einer Gruppe am {b.Von:dd.MM.yyyy}, {b.Von:HH:mm} bis {b.Bis:HH:mm} Uhr",
        _ => $"{(b.Art == Belegungsart.Anfrage ? "schon angefragt" : "schon reserviert")} ab {b.Von:dd.MM.yyyy HH:mm} Uhr",
    };

    private void ZeitPruefen(DateTime von, DateTime bis)
    {
        if (von >= bis || bis <= Jetzt || bis - von > TimeSpan.FromDays(HoechstensTage) || von > Jetzt.AddDays(VorausTage))
        {
            throw new FachlicherFehler("ZEITRAUM", $"Bitte Beginn und Ende angeben: nicht vorbei, höchstens {HoechstensTage} Tage lang und höchstens ein Jahr voraus.");
        }
    }

    private static DateTimeOffset Zeitpunkt(DateTime lokal) => new DateTimeOffset(lokal, Vereinszeit.Zone.GetUtcOffset(lokal)).ToUniversalTime();
}
