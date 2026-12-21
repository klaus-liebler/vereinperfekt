using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Inventar;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Verein;

/// <param name="Bis">Letzter Tag, falls befristet.</param>
public sealed record Leitungszeile(Guid PersonId, string Name, Rolle Rolle, DateOnly Von, DateOnly? Bis);

/// <summary>Eine Abteilung oder Gruppe im Baum, wie sie heute gilt (oder ab wann, wenn sie erst beginnt).</summary>
/// <param name="Tiefe">0 = direkt unter dem Verein.</param>
/// <param name="Mitglieder">Heute in genau dieser Einheit.</param>
/// <param name="Hinweise">Was schon geplant ist, z. B. „heißt ab 01.02.2027 Fußball D-Jugend“.</param>
public sealed record Gliederungszeile(Guid Id, string Name, Einheitsart Art, Guid? Ueber, int Tiefe, DateOnly Von, int Mitglieder, IReadOnlyList<Leitungszeile> Leitungen, IReadOnlyList<string> Hinweise,
    Freigabe DarfAendern, Freigabe DarfGruppeAnlegen);

/// <param name="VereinId">Oberste Einheit, zugleich die Wahl „direkt unter dem Verein“.</param>
public sealed record Gliederung(Guid VereinId, string Verein, IReadOnlyList<Gliederungszeile> Zeilen, Freigabe DarfAbteilungAnlegen);

/// <summary>
/// Abteilungen und Gruppen (UC-209, FA-218): anlegen, umbenennen, umgliedern und auflösen ab einem Tag, Leitung eintragen. Der Vorstand und die
/// Geschäftsführung dürfen alles, eine Abteilungsleitung nur die Gruppen unterhalb ihrer Abteilung. Leitungen sind <see cref="Funktion"/>en, keine Kopien.
/// </summary>
public sealed class GliederungsDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, MitgliederDienst mitglieder)
{
    private const string Seite = "mitglieder/gruppen";
    private const string WerDarf = "Vorstand, Geschäftsführung";
    private static readonly Rolle[] Leitungsrollen = [Rolle.Abteilungsleitung, Rolle.Jugendleitung, Rolle.Uebungsleitung];

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    /// <summary>Welche Leitungen es hier gibt: Eine Abteilungsleitung hat nur die Abteilung.</summary>
    public static IReadOnlyList<Rolle> Rollen(Einheitsart art) => art == Einheitsart.Gruppe ? [Rolle.Uebungsleitung, Rolle.Jugendleitung] : Leitungsrollen;

    public async Task<Gliederung> LadenAsync(CancellationToken abbruch = default)
    {
        (await mitglieder.DarfLesenAsync(abbruch)).Sicherstellen();
        var stand = await StandAsync(abbruch);
        var anzahl = await db.Gueltig<Mitgliedschaft>(Heute).GroupBy(m => m.EinheitId).Select(g => new { g.Key, Zahl = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Zahl, abbruch);
        var funktionen = await db.Q<Funktion>().AsNoTracking().Where(f => f.ErsetztDurchId == null && Leitungsrollen.Contains(f.Rolle) && (f.GueltigBis == null || f.GueltigBis > Heute)).ToListAsync(abbruch);
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, funktionen.Select(f => f.PersonId).Distinct().ToList(), abbruch);
        var leitungen = funktionen.OrderBy(f => f.Rolle).ThenBy(f => f.GueltigVon).ToLookup(f => f.EinheitId,
            f => new Leitungszeile(f.PersonId, namen.GetValueOrDefault(f.PersonId, "?"), f.Rolle, f.GueltigVon, f.GueltigBis?.AddDays(-1)));

        var zeilen = new List<Gliederungszeile>();
        void Dazu(Guid ueber, int tiefe)
        {
            foreach (var e in stand.Einheiten.Values.Where(e => stand.Ueber(e) == ueber).OrderBy(e => e.Name, StringComparer.CurrentCulture))
            {
                zeilen.Add(new(e.EinheitId, e.Name, e.Art, e.UebergeordneteEinheitId, tiefe, stand.Versionen[e.EinheitId].Min(v => v.GueltigVon), anzahl.GetValueOrDefault(e.EinheitId),
                    leitungen[e.EinheitId].ToList(), Hinweise(stand, e), stand.DarfAendern(e), stand.DarfGruppeUnter(e.EinheitId)));
                Dazu(e.EinheitId, tiefe + 1);
            }
        }

        Dazu(stand.Verein.EinheitId, 0);
        return new(stand.Verein.EinheitId, stand.Verein.Name, zeilen, stand.DarfAlles);
    }

    /// <summary>Wer als Leitung in Frage kommt: Mitglieder und alle, die schon eine Funktion haben (auch Übungsleitungen ohne Mitgliedschaft).</summary>
    public async Task<IReadOnlyList<Personenwahl>> PersonenAsync(CancellationToken abbruch = default)
    {
        (await mitglieder.DarfLesenAsync(abbruch)).Sicherstellen();
        var ids = await db.Gueltig<Funktion>(Heute).Select(f => f.PersonId).Union(db.Gueltig<Mitgliedschaft>(Heute).Select(m => m.PersonId)).ToListAsync(abbruch);
        return (await Versammlungsrechte.NamenAsync(db, Heute, ids, abbruch)).Select(n => new Personenwahl(n.Key, n.Value)).OrderBy(n => n.Name, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>Legt eine Abteilung (unter dem Verein) oder eine Gruppe (unter Verein, Abteilung oder Gruppe) ab einem Tag an.</summary>
    public async Task<Ergebnis<Guid>> AnlegenAsync(Einheitsart art, string? name, Guid ueber, DateOnly ab, CancellationToken abbruch = default)
    {
        await using var transaktion = await SperreAsync(abbruch);
        var stand = await StandAsync(abbruch);
        (art switch
        {
            Einheitsart.Abteilung => stand.DarfAlles,
            Einheitsart.Gruppe => stand.DarfGruppeUnter(ueber),
            _ => throw new FachlicherFehler("ART_UNGUELTIG", "Hier entstehen nur Abteilungen und Gruppen."),
        }).Sicherstellen();
        var einheit = new Einheit();
        var angaben = new Einheitsangaben { EinheitId = einheit.Id, Name = Name(name), Art = art, UebergeordneteEinheitId = ueber };
        Pruefen(stand, angaben, ab, null);
        var vorgang = db.NeuerVorgang(art == Einheitsart.Abteilung ? "Abteilung angelegt" : "Gruppe angelegt", ausfuehrung, zeit);
        db.AddRange(einheit, Zeitachse.Erfassen(angaben, ab, null, vorgang));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);

        var profil = await VereinsprofilDienst.ProfilAsync(db, Heute, abbruch);
        var id = einheit.Id;
        var schritte = new List<Folgeschritt>();
        if (art == Einheitsart.Abteilung)
        {
            schritte.Add(new($"{profil.Vorlage.Gruppe} in {angaben.Name} anlegen", $"{Seite}?unter={id}#anlegen", true));
        }

        schritte.Add(new("Leitung eintragen", $"{Seite}?einheit={id}#leitung", art == Einheitsart.Gruppe && !stand.DarfAlles.Erlaubt));
        if (stand.DarfAlles.Erlaubt)
        {
            schritte.Insert(schritte.Count - 1, new("Mitglieder zuordnen", $"{Seite}?einheit={id}#zuordnen", art == Einheitsart.Gruppe));
        }

        // Termine lassen sich erst planen, wenn es die Gruppe gibt.
        if (ab <= Heute)
        {
            schritte.Add(new($"{profil.Vorlage.Regeltermin} anlegen", $"training/neu?gruppe={id}"));
        }

        return new(id, new($"{angaben.Name} ist angelegt{(ab > Heute ? $" und beginnt am {ab:dd.MM.yyyy}" : "")}.", schritte));
    }

    /// <summary>Neuer Name, neue Einordnung oder beides ab einem Tag. Frühere Zeiträume bleiben, wie sie waren.</summary>
    public async Task<NaechsteSchritte> AendernAsync(Guid id, string? name, Guid ueber, DateOnly ab, CancellationToken abbruch = default)
    {
        await using var transaktion = await SperreAsync(abbruch);
        var stand = await StandAsync(abbruch);
        var versionen = Versionen(stand, id);
        var bisher = versionen.FirstOrDefault(v => v.GiltAm(ab)) ?? throw new FachlicherFehler("GAB_ES_NICHT", $"Am {ab:dd.MM.yyyy} gibt es {stand.Einheiten[id].Name} nicht.");
        if (versionen.Where(v => v.GueltigVon > ab).Select(v => (DateOnly?)v.GueltigVon).Min() is { } geplant)
        {
            throw new FachlicherFehler("SCHON_GEPLANT", $"Für den {geplant:dd.MM.yyyy} ist schon eine Änderung geplant. Bitte diesen Tag oder einen späteren wählen, dann ersetzt die neue Angabe die geplante.");
        }

        var neu = new Einheitsangaben { EinheitId = id, Name = Name(name), Art = bisher.Art, UebergeordneteEinheitId = ueber };
        var umgegliedert = ueber != bisher.UebergeordneteEinheitId;
        if (umgegliedert)
        {
            (bisher.Art == Einheitsart.Gruppe ? stand.DarfGruppeUnter(ueber) : stand.DarfAlles).Sicherstellen();
        }
        else if (neu.Name == bisher.Name)
        {
            return NaechsteSchritte.Mit("Es hat sich nichts geändert.");
        }

        // Eine schon geplante Auflösung bleibt bestehen.
        Pruefen(stand, neu, ab, bisher.GueltigBis);
        var vorgang = db.NeuerVorgang(umgegliedert ? "Einheit umgegliedert" : "Einheit umbenannt", ausfuehrung, zeit);
        db.Anwenden(Zeitachse.Setzen(versionen, neu, ab, bisher.GueltigBis, vorgang, Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);

        var meldung = neu.Name == bisher.Name ? $"{neu.Name} ist ab {ab:dd.MM.yyyy} neu eingeordnet." : $"{bisher.Name} heißt ab {ab:dd.MM.yyyy} {neu.Name}{(umgegliedert ? " und ist neu eingeordnet" : "")}.";
        if (umgegliedert && stand.Einheiten.GetValueOrDefault(ueber) is { } ziel)
        {
            var fehlen = await db.Gueltig<Mitgliedschaft>(ab).Where(m => m.EinheitId == id && !db.Gueltig<Mitgliedschaft>(ab).Any(z => z.EinheitId == ueber && z.PersonId == m.PersonId)).CountAsync(abbruch);
            if (fehlen > 0)
            {
                return NaechsteSchritte.Mit($"{meldung} {fehlen} aus {neu.Name} {(fehlen == 1 ? "ist" : "sind")} noch nicht in {ziel.Name}.", new Folgeschritt($"In {ziel.Name} aufnehmen", $"{Seite}?einheit={ueber}#zuordnen", true));
            }
        }

        return NaechsteSchritte.Mit(meldung);
    }

    /// <summary>
    /// Löst eine Abteilung oder Gruppe nach einem letzten Tag auf. Untergruppen, spätere Termine und Veranstaltungen müssen vorher weg; Mitgliedschaften und
    /// Leitungen enden mit, wenn das ausdrücklich gewünscht ist.
    /// </summary>
    public async Task<NaechsteSchritte> AufloesenAsync(Guid id, DateOnly letzterTag, bool mitgliedschaftenBeenden, CancellationToken abbruch = default)
    {
        await using var transaktion = await SperreAsync(abbruch);
        var stand = await StandAsync(abbruch);
        var versionen = Versionen(stand, id);
        var ende = letzterTag.AddDays(1);
        var name = (versionen.FirstOrDefault(v => v.GiltAm(letzterTag)) ?? throw new FachlicherFehler("GAB_ES_NICHT", $"Am {letzterTag:dd.MM.yyyy} gibt es {stand.Einheiten[id].Name} nicht.")).Name;
        var unter = stand.Versionen.SelectMany(g => g).Where(v => v.UebergeordneteEinheitId == id && Laeuft(v)).Select(v => v.Name).Distinct().Order(StringComparer.CurrentCulture).ToList();
        if (unter.Count > 0)
        {
            throw new FachlicherFehler("HAT_GRUPPEN", $"Zu {name} gehören danach noch: {string.Join(", ", unter)}. Bitte zuerst auflösen oder anders einordnen.");
        }

        var regeltermine = db.Q<Regeltermin>().Where(r => r.EinheitId == id).Select(r => r.Id);
        if (await db.Q<Regelterminangaben>().AnyAsync(a => regeltermine.Contains(a.RegelterminId) && a.ErsetztDurchId == null && (a.GueltigBis == null || a.GueltigBis > ende), abbruch)
            || await db.Q<Gruppentermin>().AnyAsync(g => g.EinheitId == id && g.BeendetDurchId == null && g.Datum >= ende, abbruch))
        {
            throw new FachlicherFehler("HAT_TERMINE", $"{name} hat nach dem {letzterTag:dd.MM.yyyy} noch Termine. Bitte zuerst beenden oder absagen.", null, new("Termine der Gruppe öffnen", $"training?gruppe={id}"));
        }

        var veranstaltungen = await db.Q<Veranstaltung>().Where(v => v.EinheitId == id && v.BeendetDurchId == null && v.Datum >= ende).OrderBy(v => v.Datum).Select(v => v.Name).Take(3).ToListAsync(abbruch);
        if (veranstaltungen.Count > 0)
        {
            throw new FachlicherFehler("HAT_VERANSTALTUNGEN", $"{name} ist danach noch verantwortlich für: {string.Join(", ", veranstaltungen)}.", null, new("Veranstaltungen öffnen", "veranstaltungen"));
        }

        var mitgliedschaften = (await db.Q<Mitgliedschaft>().Where(m => m.EinheitId == id && m.ErsetztDurchId == null).ToListAsync(abbruch)).GroupBy(m => m.PersonId).Where(g => g.Any(Laeuft)).ToList();
        var funktionen = (await db.Q<Funktion>().Where(f => f.EinheitId == id && f.ErsetztDurchId == null).ToListAsync(abbruch)).GroupBy(f => (f.PersonId, f.Rolle)).Where(g => g.Any(Laeuft)).ToList();
        if (mitgliedschaften.Count + funktionen.Count > 0 && !mitgliedschaftenBeenden)
        {
            throw new FachlicherFehler("NOCH_BESETZT", $"In {name} sind danach noch {Zahl(mitgliedschaften.Count, "Mitglied", "Mitglieder")} und {Zahl(funktionen.Count, "Leitung", "Leitungen")}. Bitte ankreuzen, dass sie mit der Auflösung enden.");
        }

        var vorgang = db.NeuerVorgang("Einheit aufgelöst", ausfuehrung, zeit, name);
        db.Anwenden(Zeitachse.Setzen(versionen, null, ende, null, vorgang, Erfassungsart.AenderungAbDatum));
        foreach (var m in mitgliedschaften)
        {
            db.Anwenden(Zeitachse.Setzen(m, null, ende, null, vorgang, Erfassungsart.AenderungAbDatum));
        }

        foreach (var f in funktionen)
        {
            db.Anwenden(Zeitachse.Setzen(f, null, ende, null, vorgang, Erfassungsart.AenderungAbDatum));
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);

        var geliehen = await (from a in db.Q<Ausleihe>()
                              join s in db.Q<Inventarstueck>() on a.InventarstueckId equals s.Id
                              where a.EinheitId == id && a.BeendetDurchId == null
                              orderby s.Bezeichnung
                              select new { s.Id, s.Bezeichnung }).ToListAsync(abbruch);
        return new($"{name} endet am {letzterTag:dd.MM.yyyy}.{(mitgliedschaften.Count > 0 ? $" Damit {(mitgliedschaften.Count == 1 ? "endet" : "enden")} auch {Zahl(mitgliedschaften.Count, "Mitgliedschaft", "Mitgliedschaften")} dort, nicht die im Verein." : "")}",
            geliehen.Select(g => new Folgeschritt($"Rückgabe klären: {g.Bezeichnung}", $"inventar/{g.Id}")).ToList());

        bool Laeuft(BitemporaleVersion v) => v.GueltigBis is null || v.GueltigBis > ende;
    }

    /// <summary>Trägt eine Leitung ab einem Tag ein. Damit bekommt die Person auch die Rechte im Programm, deshalb nie für sich selbst.</summary>
    public async Task<NaechsteSchritte> LeitungEintragenAsync(Guid id, Guid person, Rolle rolle, DateOnly ab, CancellationToken abbruch = default)
    {
        await using var transaktion = await SperreAsync(abbruch);
        var stand = await StandAsync(abbruch);
        var einheit = Versionen(stand, id).FirstOrDefault(v => v.GiltAm(ab)) ?? throw new FachlicherFehler("GAB_ES_NICHT", $"Am {ab:dd.MM.yyyy} gibt es {stand.Einheiten[id].Name} nicht.");
        if (!Rollen(einheit.Art).Contains(rolle))
        {
            throw new FachlicherFehler("ROLLE_UNGUELTIG", $"„{Anzeige.Text(rolle)}“ gibt es hier nicht.");
        }

        if (person == ausfuehrung.PersonId)
        {
            throw new FachlicherFehler("NICHT_SELBST", "Sich selbst trägt niemand als Leitung ein, weil damit Rechte verbunden sind. Bitte jemand anderen darum.", WerDarf);
        }

        var name = (await Versammlungsrechte.NamenAsync(db, Heute, [person], abbruch)).GetValueOrDefault(person) ?? throw new FachlicherFehler("PERSON_UNBEKANNT", "Bitte eine Person wählen.");
        var bisher = await db.Q<Funktion>().Where(f => f.PersonId == person && f.EinheitId == id && f.Rolle == rolle && f.ErsetztDurchId == null).ToListAsync(abbruch);
        if (bisher.Any(f => f.GiltAm(ab) && f.GueltigBis is null))
        {
            throw new FachlicherFehler("SCHON_EINGETRAGEN", $"{name} hat diese Aufgabe schon.");
        }

        var bis = Versionen(stand, id).Any(v => v.GueltigBis is null) ? null : Versionen(stand, id).Max(v => v.GueltigBis);
        db.Anwenden(Zeitachse.Setzen(bisher, new Funktion { PersonId = person, EinheitId = id, Rolle = rolle }, ab, bis, db.NeuerVorgang("Leitung eingetragen", ausfuehrung, zeit),
            bisher.Count == 0 ? Erfassungsart.Ersterfassung : Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        var schritte = new List<Folgeschritt> { new("Akte öffnen", $"personen/{person}#funktionen", true) };
        if (stand.DarfAlles.Erlaubt)
        {
            schritte.Add(new("Zugang prüfen", "verwaltung/zugaenge"));
        }

        return new($"{name}: {Anzeige.Text(rolle)} in {einheit.Name} ab {ab:dd.MM.yyyy}. Damit gelten auch die Rechte im Programm.", schritte);
    }

    public async Task<NaechsteSchritte> LeitungBeendenAsync(Guid id, Guid person, Rolle rolle, DateOnly letzterTag, CancellationToken abbruch = default)
    {
        await using var transaktion = await SperreAsync(abbruch);
        var stand = await StandAsync(abbruch);
        Versionen(stand, id);
        var ende = letzterTag.AddDays(1);
        var bisher = await db.Q<Funktion>().Where(f => f.PersonId == person && f.EinheitId == id && f.Rolle == rolle && f.ErsetztDurchId == null).ToListAsync(abbruch);
        if (!Leitungsrollen.Contains(rolle) || !bisher.Any(f => f.GueltigBis is null || f.GueltigBis > ende))
        {
            throw new FachlicherFehler("KEINE_LEITUNG", $"Nach dem {letzterTag:dd.MM.yyyy} ist hier nichts mehr zu beenden.");
        }

        db.Anwenden(Zeitachse.Setzen(bisher, null, ende, null, db.NeuerVorgang("Leitung beendet", ausfuehrung, zeit), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"{Anzeige.Text(rolle)} in {stand.Einheiten[id].Name} endet am {letzterTag:dd.MM.yyyy}.", new Folgeschritt("Nachfolge eintragen", $"{Seite}?einheit={id}#leitung", true));
    }

    // ---- Hilfen ----

    /// <summary>Zwei gleichzeitige Änderungen am Baum könnten zusammen einen Kreis oder doppelte Namen ergeben, deshalb nacheinander.</summary>
    private async Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> SperreAsync(CancellationToken abbruch)
    {
        var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync("Gliederung", abbruch);
        return transaktion;
    }

    private async Task<Stand> StandAsync(CancellationToken abbruch)
    {
        var alle = await db.Q<Einheitsangaben>().Where(e => e.ErsetztDurchId == null).ToListAsync(abbruch);
        var ich = ausfuehrung.PersonId;
        var funktionen = await db.Gueltig<Funktion>(Heute).AsNoTracking().Where(f => f.PersonId == ich).ToListAsync(abbruch);
        return new(alle, Heute, (await mitglieder.DarfVerwaltenAsync(abbruch)).Erlaubt, funktionen.Where(f => f.Rolle == Rolle.Abteilungsleitung).Select(f => f.EinheitId).ToHashSet());
    }

    /// <summary>Alle Versionen einer Einheit, die die angemeldete Person ändern darf.</summary>
    private static List<Einheitsangaben> Versionen(Stand stand, Guid id)
    {
        var einheit = stand.Einheiten.GetValueOrDefault(id) ?? throw new FachlicherFehler("UNBEKANNT", "Diese Abteilung oder Gruppe gibt es nicht mehr.");
        stand.DarfAendern(einheit).Sicherstellen();
        return stand.Versionen[id].ToList();
    }

    private static string Name(string? name) => string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100
        ? throw new FachlicherFehler("NAME_FEHLT", "Bitte einen Namen mit höchstens 100 Zeichen angeben.") : name.Trim();

    /// <summary>Prüft Namen und Einordnung im ganzen Zeitraum, auch gegen schon geplante Änderungen der anderen Einheiten.</summary>
    private static void Pruefen(Stand stand, Einheitsangaben neu, DateOnly ab, DateOnly? bis)
    {
        var andere = stand.Versionen.SelectMany(g => g).Where(v => v.EinheitId != neu.EinheitId).ToList();
        if (andere.FirstOrDefault(v => v.Ueberschneidet(ab, bis) && Suchtext.Normalisieren(v.Name) == Suchtext.Normalisieren(neu.Name)) is { } gleich)
        {
            throw new FachlicherFehler("NAME_VERGEBEN", $"„{gleich.Name}“ gibt es schon. Bitte einen Namen wählen, der eindeutig ist.");
        }

        var tage = andere.SelectMany(v => new[] { v.GueltigVon, v.GueltigBis ?? ab }).Where(t => t > ab && (bis is null || t < bis)).Append(ab).Distinct().Order();
        foreach (var tag in tage)
        {
            var baum = andere.Where(v => v.GiltAm(tag)).ToDictionary(v => v.EinheitId);
            if (neu.UebergeordneteEinheitId is not { } ueber || (ueber != neu.EinheitId && !baum.ContainsKey(ueber)))
            {
                throw new FachlicherFehler("EINORDNUNG_UNGUELTIG", $"Die übergeordnete Einheit gibt es am {tag:dd.MM.yyyy} nicht.");
            }

            for (Guid? e = ueber; e is { } id; e = baum.GetValueOrDefault(id)?.UebergeordneteEinheitId)
            {
                if (id == neu.EinheitId)
                {
                    throw new FachlicherFehler("KREIS", $"{neu.Name} kann nicht zu sich selbst oder zu einer eigenen Untergruppe gehören.");
                }
            }

            if (neu.Art == Einheitsart.Gruppe ? baum[ueber].Art == Einheitsart.Gremium : baum[ueber].Art != Einheitsart.Verein)
            {
                throw new FachlicherFehler("EINORDNUNG_UNGUELTIG", neu.Art == Einheitsart.Gruppe ? "Eine Gruppe gehört nicht zu einem Gremium." : "Eine Abteilung gehört direkt zum Verein.");
            }
        }
    }

    private static List<string> Hinweise(Stand stand, Einheitsangaben heute)
    {
        var hinweise = new List<string>();
        var vorher = heute;
        if (heute.GueltigVon > stand.Heute)
        {
            hinweise.Add($"beginnt am {heute.GueltigVon:dd.MM.yyyy}");
        }

        foreach (var v in stand.Versionen[heute.EinheitId].Where(v => v.GueltigVon > heute.GueltigVon).OrderBy(v => v.GueltigVon))
        {
            if (v.Name != vorher.Name)
            {
                hinweise.Add($"heißt ab {v.GueltigVon:dd.MM.yyyy} {v.Name}");
            }

            if (v.UebergeordneteEinheitId != vorher.UebergeordneteEinheitId)
            {
                hinweise.Add($"gehört ab {v.GueltigVon:dd.MM.yyyy} zu {stand.Einheiten.GetValueOrDefault(v.UebergeordneteEinheitId ?? stand.Verein.EinheitId, stand.Verein).Name}");
            }

            vorher = v;
        }

        if (vorher.GueltigBis is { } ende)
        {
            hinweise.Add($"endet am {ende.AddDays(-1):dd.MM.yyyy}");
        }

        return hinweise;
    }

    private static string Zahl(int n, string eins, string viele) => $"{n} {(n == 1 ? eins : viele)}";

    /// <summary>Alle aktuellen Versionen mit den Rechten der angemeldeten Person.</summary>
    private sealed class Stand
    {
        private readonly HashSet<Guid> eigene;

        public Stand(List<Einheitsangaben> alle, DateOnly heute, bool alles, HashSet<Guid> geleitet)
        {
            Heute = heute;
            Versionen = alle.ToLookup(v => v.EinheitId);
            Verein = alle.FirstOrDefault(v => v.Art == Einheitsart.Verein && v.GiltAm(heute)) ?? throw new FachlicherFehler("KEIN_VEREIN", "Es ist noch kein Verein angelegt.");
            // Heute gültig, sonst die erste kommende Version; Aufgelöstes fehlt.
            Einheiten = alle.Where(v => v.Art is Einheitsart.Abteilung or Einheitsart.Gruppe or Einheitsart.Ensemble && (v.GueltigBis is null || v.GueltigBis > heute)).GroupBy(v => v.EinheitId)
                .ToDictionary(g => g.Key, g => g.MinBy(v => v.GueltigVon)!);
            DarfAlles = alles ? Freigabe.Ja : Freigabe.Nein("NICHT_VERWALTEND", "Abteilungen ändert nur, wer den Verein verwaltet.", WerDarf);
            eigene = Einheiten.Keys.Where(id => Pfad(id).Any(geleitet.Contains)).ToHashSet();
        }

        public DateOnly Heute { get; }

        public ILookup<Guid, Einheitsangaben> Versionen { get; }

        public Dictionary<Guid, Einheitsangaben> Einheiten { get; }

        public Einheitsangaben Verein { get; }

        public Freigabe DarfAlles { get; }

        /// <summary>Wo die Einheit im Baum steht; ohne bekannte übergeordnete Einheit direkt unter dem Verein, damit sie nie verschwindet.</summary>
        public Guid Ueber(Einheitsangaben e) => e.UebergeordneteEinheitId is { } u && Einheiten.ContainsKey(u) ? u : Verein.EinheitId;

        public Freigabe DarfGruppeUnter(Guid ueber) => DarfAlles.Erlaubt || eigene.Contains(ueber) ? Freigabe.Ja : FremdeAbteilung;

        public Freigabe DarfAendern(Einheitsangaben e) => e.Art == Einheitsart.Gruppe ? DarfGruppeUnter(Ueber(e)) : DarfAlles;

        private static Freigabe FremdeAbteilung => Freigabe.Nein("FREMDE_ABTEILUNG", "Gruppen ändert die Leitung der Abteilung, zu der sie gehören.", $"{WerDarf}, Abteilungsleitung der eigenen Abteilung");

        private IEnumerable<Guid> Pfad(Guid id)
        {
            for (var (e, schritte) = ((Guid?)id, 0); e is { } x && schritte < 20; e = Einheiten.GetValueOrDefault(x)?.UebergeordneteEinheitId, schritte++)
            {
                yield return x;
            }
        }
    }
}
