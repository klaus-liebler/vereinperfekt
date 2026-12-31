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

/// <param name="Text">Tag und Uhrzeit, z. B. „Mi 17:00–18:30“.</param>
/// <param name="Hinweis">„ab 01.02.2027“, falls der Termin erst beginnt.</param>
public sealed record Gliederungstermin(string Text, string? Raum, string? Hinweis);

/// <summary>Eine Einheit im Organigramm, wie sie heute gilt (oder ab wann, wenn sie erst beginnt).</summary>
/// <param name="Tiefe">0 = der Verein.</param>
/// <param name="Mitglieder">Heute hier oder in einer Unterebene, jede Person einmal.</param>
/// <param name="NurDarunter">Davon nur in einer Unterebene eingetragen.</param>
/// <param name="Leitungen">Beim Verein und in Gremien der Vorstand und die Geschäftsführung.</param>
/// <param name="Begriffe">Wörter dieser Einheit samt Bezeichnung der regelmäßigen Termine (FA-235, FA-237), eigene oder geerbte.</param>
/// <param name="Hinweise">Was schon geplant ist, z. B. „heißt ab 01.02.2027 Fußball D-Jugend“.</param>
public sealed record Gliederungszeile(Guid Id, string Name, Einheitsart Art, Guid? Ueber, int Tiefe, DateOnly Von, int Mitglieder, int NurDarunter, IReadOnlyList<Leitungszeile> Leitungen,
    IReadOnlyList<Gliederungstermin> Termine, IReadOnlyList<string> Hinweise, Freigabe DarfAendern, Freigabe DarfUnterebene, Freigabe DarfAemter,
    Profilvorlage Begriffe, Terminbegriff? EigenerTermin, Vereinsart? EigenePraegung)
{
    /// <summary>Den Verein selbst ändert das Vereinsprofil, nicht das Organigramm.</summary>
    public bool Pflegbar => GliederungsDienst.Arten.Contains(Art);
}

/// <param name="Zeilen">Der Verein, dann jede Einheit gleich nach ihrer übergeordneten.</param>
public sealed record Gliederung(Guid VereinId, string Verein, IReadOnlyList<Gliederungszeile> Zeilen);

/// <summary>
/// Organigramm (UC-209, FA-218): Abteilungen, Gruppen und Ensembles in beliebiger Tiefe anlegen, umbenennen, umhängen und auflösen ab einem Tag, Leitung
/// eintragen. Der Vorstand und die Geschäftsführung dürfen alles, eine Abteilungsleitung alles unterhalb ihrer Abteilung. Leitungen sind <see cref="Funktion"/>en, keine Kopien.
/// </summary>
public sealed class GliederungsDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, MitgliederDienst mitglieder)
{
    private const string Seite = "mitglieder/gruppen";
    private const string WerDarf = "Vorstand, Geschäftsführung";
    private static readonly Rolle[] Leitungsrollen = [Rolle.Abteilungsleitung, Rolle.Jugendleitung, Rolle.Uebungsleitung, Rolle.Kassenfuehrung];

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    /// <summary>Was sich hier anlegen und umhängen lässt.</summary>
    public static IReadOnlyList<Einheitsart> Arten { get; } = [Einheitsart.Abteilung, Einheitsart.Gruppe, Einheitsart.Ensemble, Einheitsart.Gremium];

    /// <summary>
    /// Ämter, die der Vorstand ohne Wahl vergibt (FA-230). Sieht die Satzung eine Wahl vor, trägt sie das Wahlergebnis der Versammlung ein; Vorstand und
    /// Kassenprüfung nie hier, denn die Kassenprüfung prüft gerade den Vorstand.
    /// </summary>
    public static IReadOnlyList<Rolle> Vereinsaemter { get; } =
        [Rolle.Geschaeftsfuehrung, Rolle.Kassenwart, Rolle.Inklusionsbeauftragte, Rolle.Kinderschutzbeauftragte, Rolle.Geraetewart, Rolle.Objektbetreuung, Rolle.Shop, Rolle.Sponsoring, Rolle.Systemverwaltung];

    /// <summary>Welche Leitungen und Ämter es hier gibt: Eine Abteilungsleitung hat nur die Abteilung; im Gremium sitzt man ohne Wahl nur als Mitglied.</summary>
    public static IReadOnlyList<Rolle> Rollen(Einheitsart art) => art switch
    {
        Einheitsart.Gruppe => [Rolle.Uebungsleitung, Rolle.Jugendleitung, Rolle.Kassenfuehrung],
        Einheitsart.Verein => Vereinsaemter,
        Einheitsart.Gremium => [Rolle.Gremiumsmitglied],
        _ => Leitungsrollen,
    };

    public async Task<Gliederung> LadenAsync(CancellationToken abbruch = default)
    {
        (await mitglieder.DarfLesenAsync(abbruch)).Sicherstellen();
        var stand = await StandAsync(abbruch);
        var je = (await db.Gueltig<Mitgliedschaft>(Heute).Select(m => new { m.EinheitId, m.PersonId }).ToListAsync(abbruch)).ToLookup(m => m.EinheitId, m => m.PersonId);
        var funktionen = await db.Q<Funktion>().AsNoTracking().Where(f => f.ErsetztDurchId == null && (f.GueltigBis == null || f.GueltigBis > Heute)).ToListAsync(abbruch);
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, funktionen.Select(f => f.PersonId).Distinct().ToList(), abbruch);
        var leitungen = funktionen.OrderBy(f => f.Rolle).ThenBy(f => f.GueltigVon).ToLookup(f => f.EinheitId,
            f => new Leitungszeile(f.PersonId, namen.GetValueOrDefault(f.PersonId, "?"), f.Rolle, f.GueltigVon, f.GueltigBis?.AddDays(-1)));
        var termine = await TermineAsync(abbruch);
        var begriffe = await VereinsprofilDienst.BegriffeAsync(db, abbruch);

        var zeilen = new List<Gliederungszeile>();
        HashSet<Guid> Dazu(Einheitsangaben e, int tiefe)
        {
            var platz = zeilen.Count;
            var pflegbar = Arten.Contains(e.Art);
            var darunter = new HashSet<Guid>();
            // Gremien stehen vor den Abteilungen, wie in jedem Organigramm
            foreach (var u in stand.Unter(e.EinheitId).OrderBy(u => u.Art != Einheitsart.Gremium).ThenBy(u => u.Name, StringComparer.CurrentCulture))
            {
                darunter.UnionWith(Dazu(u, tiefe + 1));
            }

            var hier = je[e.EinheitId].ToHashSet();
            darunter.ExceptWith(hier);
            zeilen.Insert(platz, new(e.EinheitId, e.Name, e.Art, e.UebergeordneteEinheitId, tiefe, stand.Versionen[e.EinheitId].Min(v => v.GueltigVon), hier.Count + darunter.Count, darunter.Count,
                leitungen[e.EinheitId].ToList(), termine[e.EinheitId].ToList(), Hinweise(stand, e), stand.DarfAendern(e), stand.DarfUnter(e.EinheitId), stand.DarfAemter(e),
                begriffe.Vorlage(e.EinheitId, Heute), e.Termin, e.Praegung));
            hier.UnionWith(darunter);
            return hier;
        }

        Dazu(stand.Verein, 0);
        return new(stand.Verein.EinheitId, stand.Verein.Name, zeilen);
    }

    /// <summary>Laufende und kommende Regeltermine je Einheit.</summary>
    private async Task<ILookup<Guid, Gliederungstermin>> TermineAsync(CancellationToken abbruch)
    {
        var alle = await (from a in db.Q<Regelterminangaben>()
                          join r in db.Q<Regeltermin>() on a.RegelterminId equals r.Id
                          where a.ErsetztDurchId == null && (a.GueltigBis == null || a.GueltigBis > Heute)
                          select new { r.EinheitId, a.RegelterminId, a.Wochentag, a.Beginn, a.Ende, a.RaumId, a.GueltigVon }).ToListAsync(abbruch);
        var raeume = await db.Gueltig<Raumangaben>(Heute).ToDictionaryAsync(r => r.RaumId, r => r.Name, abbruch);
        return alle.GroupBy(a => a.RegelterminId).Select(g => g.MinBy(a => a.GueltigVon)!).OrderBy(a => a.Wochentag).ThenBy(a => a.Beginn)
            .ToLookup(a => a.EinheitId, a => new Gliederungstermin($"{Anzeige.Text(a.Wochentag)[..2]} {a.Beginn:HH:mm}–{a.Ende:HH:mm}",
                a.RaumId is { } r ? raeume.GetValueOrDefault(r) : null, a.GueltigVon > Heute ? $"ab {a.GueltigVon:dd.MM.yyyy}" : null));
    }

    /// <summary>Wer als Leitung in Frage kommt: Mitglieder und alle, die schon eine Funktion haben (auch Übungsleitungen ohne Mitgliedschaft).</summary>
    public async Task<IReadOnlyList<Personenwahl>> PersonenAsync(CancellationToken abbruch = default)
    {
        (await mitglieder.DarfLesenAsync(abbruch)).Sicherstellen();
        var ids = await db.Gueltig<Funktion>(Heute).Select(f => f.PersonId).Union(db.Gueltig<Mitgliedschaft>(Heute).Select(m => m.PersonId)).ToListAsync(abbruch);
        return (await Versammlungsrechte.NamenAsync(db, Heute, ids, abbruch)).Select(n => new Personenwahl(n.Key, n.Value)).OrderBy(n => n.Name, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>Legt eine Einheit unter dem Verein oder einer anderen Einheit ab einem Tag an, beliebig tief.</summary>
    public Task<Ergebnis<Guid>> AnlegenAsync(Einheitsart art, string? name, Guid ueber, DateOnly ab, CancellationToken abbruch = default) => AnlegenAsync(art, name, ueber, ab, null, null, abbruch);

    /// <param name="termin">Eigene Bezeichnung der regelmäßigen Termine (FA-235); <c>null</c> = nach der Prägung oder wie in der übergeordneten Einheit.</param>
    /// <param name="praegung">Welche Wörter hier passen (FA-237); <c>null</c> = wie in der übergeordneten Einheit.</param>
    public async Task<Ergebnis<Guid>> AnlegenAsync(Einheitsart art, string? name, Guid ueber, DateOnly ab, Terminbegriff? termin, Vereinsart? praegung = null, CancellationToken abbruch = default)
    {
        await using var transaktion = await SperreAsync(abbruch);
        var stand = await StandAsync(abbruch);
        stand.DarfUnter(ueber).Sicherstellen();
        if (art == Einheitsart.Gremium)
        {
            stand.DarfAlles.Sicherstellen();
        }

        var einheit = new Einheit();
        var angaben = new Einheitsangaben { EinheitId = einheit.Id, Name = Name(name), Art = art, UebergeordneteEinheitId = ueber, Praegung = praegung, Termin = Eigener(termin, praegung) };
        Pruefen(stand, angaben, ab, null);
        var vorgang = db.NeuerVorgang($"{Anzeige.Text(art)} angelegt", ausfuehrung, zeit);
        db.AddRange(einheit, Zeitachse.Erfassen(angaben, ab, null, vorgang));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);

        var begriffe = (await VereinsprofilDienst.BegriffeAsync(db, abbruch)).Vorlage(einheit.Id, ab);
        var id = einheit.Id;
        var schritte = new List<Folgeschritt>();
        if (art == Einheitsart.Abteilung)
        {
            schritte.Add(new($"{begriffe.Gruppe} in {angaben.Name} anlegen", Verweis(id, "neu"), true));
        }

        schritte.Add(new(art == Einheitsart.Gremium ? "Mitglieder des Gremiums eintragen" : "Leitung eintragen", Verweis(id, "leitung"), art == Einheitsart.Gremium || (art != Einheitsart.Abteilung && !stand.DarfAlles.Erlaubt)));
        if (stand.DarfAlles.Erlaubt && art != Einheitsart.Gremium)
        {
            schritte.Insert(schritte.Count - 1, new("Mitglieder zuordnen", Verweis(id, "mitglieder"), art != Einheitsart.Abteilung));
        }

        // Termine lassen sich erst planen, wenn es die Gruppe gibt.
        if (ab <= Heute && art != Einheitsart.Gremium)
        {
            schritte.Add(new($"{begriffe.Termin.Einzahl} anlegen", $"regeltermin/neu?gruppe={id}"));
        }

        return new(id, new($"{angaben.Name} ist angelegt{(ab > Heute ? $" und beginnt am {ab:dd.MM.yyyy}" : "")}.", schritte));
    }

    /// <summary>Neuer Name, neue Art oder andere Bezeichnung der Termine ab einem Tag. Frühere Zeiträume bleiben, wie sie waren.</summary>
    /// <param name="termin">Eigene Bezeichnung der regelmäßigen Termine (FA-235); <c>null</c> = nach der Prägung oder wie in der übergeordneten Einheit.</param>
    /// <param name="praegung">Welche Wörter hier passen (FA-237); <c>null</c> = wie in der übergeordneten Einheit.</param>
    public Task<NaechsteSchritte> AendernAsync(Guid id, string? name, Einheitsart art, DateOnly ab, Terminbegriff? termin, Vereinsart? praegung = null, CancellationToken abbruch = default) =>
        SetzenAsync(id, e => (e.Name, e.Art, e.Praegung, e.Termin) = (Name(name), art, praegung, Eigener(termin, praegung)), ab, abbruch);

    /// <summary>Was die Prägung schon sagt, steht nicht noch einmal da.</summary>
    private static Terminbegriff? Eigener(Terminbegriff? termin, Vereinsart? praegung) =>
        Terminbegriff.Pruefen(termin) is { } t && t != (praegung is { } p ? Profilvorlage.Fuer(p).Termin : null) ? t : null;

    /// <summary>Gehört ab einem Tag zu einer anderen Einheit, mit allem, was darunter hängt.</summary>
    public Task<NaechsteSchritte> UmhaengenAsync(Guid id, Guid ueber, DateOnly ab, CancellationToken abbruch = default) =>
        SetzenAsync(id, e => e.UebergeordneteEinheitId = ueber, ab, abbruch);

    private async Task<NaechsteSchritte> SetzenAsync(Guid id, Action<Einheitsangaben> aendern, DateOnly ab, CancellationToken abbruch)
    {
        await using var transaktion = await SperreAsync(abbruch);
        var stand = await StandAsync(abbruch);
        var versionen = Versionen(stand, id);
        var bisher = versionen.FirstOrDefault(v => v.GiltAm(ab)) ?? throw new FachlicherFehler("GAB_ES_NICHT", $"Am {ab:dd.MM.yyyy} gibt es {stand.Einheiten[id].Name} nicht.");
        if (versionen.Where(v => v.GueltigVon > ab).Select(v => (DateOnly?)v.GueltigVon).Min() is { } geplant)
        {
            throw new FachlicherFehler("SCHON_GEPLANT", $"Für den {geplant:dd.MM.yyyy} ist schon eine Änderung geplant. Bitte diesen Tag oder einen späteren wählen, dann ersetzt die neue Angabe die geplante.");
        }

        var neu = bisher.Neu();
        aendern(neu);
        var ueber = neu.UebergeordneteEinheitId ?? stand.Verein.EinheitId;
        var umgegliedert = ueber != bisher.UebergeordneteEinheitId;
        if (umgegliedert)
        {
            stand.DarfUnter(ueber).Sicherstellen();
        }
        else if (neu.Name == bisher.Name && neu.Art == bisher.Art && neu.Termin == bisher.Termin && neu.Praegung == bisher.Praegung)
        {
            return NaechsteSchritte.Mit("Es hat sich nichts geändert.");
        }

        if (neu.Art != bisher.Art && Einheitsart.Gremium is var g && (neu.Art == g || bisher.Art == g))
        {
            throw new FachlicherFehler("ART_GREMIUM", "Aus einem Gremium wird keine Abteilung oder Gruppe und umgekehrt: Mitglieder und Leitung haben dort eine andere Bedeutung. Bitte neu anlegen.");
        }

        var rollen = Rollen(neu.Art);
        if (neu.Art != bisher.Art && await db.Q<Funktion>().AnyAsync(f => f.EinheitId == id && f.ErsetztDurchId == null && Leitungsrollen.Contains(f.Rolle) && !rollen.Contains(f.Rolle) && (f.GueltigBis == null || f.GueltigBis > ab), abbruch))
        {
            throw new FachlicherFehler("LEITUNG_PASST_NICHT", $"Eine Abteilungsleitung hat nur eine Abteilung. Bitte die Leitung von {bisher.Name} zuerst beenden.", null, new("Leitung öffnen", Verweis(id, "leitung")));
        }

        // Eine schon geplante Auflösung bleibt bestehen.
        Pruefen(stand, neu, ab, bisher.GueltigBis);
        var vorgang = db.NeuerVorgang(umgegliedert ? "Einheit umgegliedert" : "Einheit geändert", ausfuehrung, zeit);
        db.Anwenden(Zeitachse.Setzen(versionen, neu, ab, bisher.GueltigBis, vorgang, Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);

        var meldung = umgegliedert ? $"{neu.Name} gehört ab {ab:dd.MM.yyyy} zu {stand.Einheiten.GetValueOrDefault(ueber, stand.Verein).Name}."
            : neu.Name == bisher.Name && neu.Art == bisher.Art && neu.Praegung != bisher.Praegung ? $"{neu.Name}: Ab {ab:dd.MM.yyyy} gelten die Wörter {(neu.Praegung is { } p ? $"für {Anzeige.Text(p)}" : "der übergeordneten Einheit")}{(neu.Termin is { } eigen ? $", regelmäßige Termine heißen „{eigen.Werfall}“" : "")}."
            : neu.Name == bisher.Name && neu.Art == bisher.Art ? $"{neu.Name}: Regelmäßige Termine heißen ab {ab:dd.MM.yyyy} {(neu.Termin is { } t ? $"„{t.Werfall}“" : "wie in der übergeordneten Einheit")}."
            : neu.Name == bisher.Name ? $"{neu.Name} ist ab {ab:dd.MM.yyyy} geändert." : $"{bisher.Name} heißt ab {ab:dd.MM.yyyy} {neu.Name}.";
        if (umgegliedert && stand.Einheiten.GetValueOrDefault(ueber) is { } ziel)
        {
            var fehlen = await db.Gueltig<Mitgliedschaft>(ab).Where(m => m.EinheitId == id && !db.Gueltig<Mitgliedschaft>(ab).Any(z => z.EinheitId == ueber && z.PersonId == m.PersonId)).CountAsync(abbruch);
            if (fehlen > 0)
            {
                return NaechsteSchritte.Mit($"{meldung} {fehlen} aus {neu.Name} {(fehlen == 1 ? "ist" : "sind")} noch nicht in {ziel.Name}.", new Folgeschritt($"In {ziel.Name} aufnehmen", Verweis(ueber, "mitglieder"), true));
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
            throw new FachlicherFehler("HAT_TERMINE", $"{name} hat nach dem {letzterTag:dd.MM.yyyy} noch Termine. Bitte zuerst beenden oder absagen.", null, new("Termine der Gruppe öffnen", $"regeltermin?gruppe={id}"));
        }

        var veranstaltungen = await db.Q<Veranstaltung>().Where(v => v.EinheitId == id && v.BeendetDurchId == null && v.LetzterTag >= ende).OrderBy(v => v.ErsterTag).Select(v => v.Name).Take(3).ToListAsync(abbruch);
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

        var geliehen = await Inventar.InventarDienst.OffeneAsync(db, a => a.EinheitId == id, abbruch);
        return new($"{name} endet am {letzterTag:dd.MM.yyyy}.{(mitgliedschaften.Count > 0 ? $" Damit {(mitgliedschaften.Count == 1 ? "endet" : "enden")} auch {Zahl(mitgliedschaften.Count, "Mitgliedschaft", "Mitgliedschaften")} dort, nicht die im Verein." : "")}",
            geliehen.Select(g => new Folgeschritt($"Rückgabe klären: {g.Bezeichnung}", $"inventar/{g.StueckId}")).ToList());

        bool Laeuft(BitemporaleVersion v) => v.GueltigBis is null || v.GueltigBis > ende;
    }

    /// <summary>Trägt eine Leitung ab einem Tag ein. Damit bekommt die Person auch die Rechte im Programm, deshalb nie für sich selbst.</summary>
    public async Task<NaechsteSchritte> LeitungEintragenAsync(Guid id, Guid person, Rolle rolle, DateOnly ab, CancellationToken abbruch = default)
    {
        await using var transaktion = await SperreAsync(abbruch);
        var stand = await StandAsync(abbruch);
        var versionen = Amtsversionen(stand, id);
        var einheit = versionen.FirstOrDefault(v => v.GiltAm(ab)) ?? throw new FachlicherFehler("GAB_ES_NICHT", $"Am {ab:dd.MM.yyyy} gibt es {versionen[0].Name} nicht.");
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

        var bis = versionen.Any(v => v.GueltigBis is null) ? null : versionen.Max(v => v.GueltigBis);
        db.Anwenden(Zeitachse.Setzen(bisher, new Funktion { PersonId = person, EinheitId = id, Rolle = rolle }, ab, bis, db.NeuerVorgang(einheit.Art == Einheitsart.Abteilung || Leitungsrollen.Contains(rolle) ? "Leitung eingetragen" : "Amt vergeben", ausfuehrung, zeit, Anzeige.Text(rolle)),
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
        var versionen = Amtsversionen(stand, id);
        var ende = letzterTag.AddDays(1);
        var bisher = await db.Q<Funktion>().Where(f => f.PersonId == person && f.EinheitId == id && f.Rolle == rolle && f.ErsetztDurchId == null).ToListAsync(abbruch);
        if (!versionen.Any(v => Rollen(v.Art).Contains(rolle)) || !bisher.Any(f => f.GueltigBis is null || f.GueltigBis > ende))
        {
            throw new FachlicherFehler("KEINE_LEITUNG", $"Nach dem {letzterTag:dd.MM.yyyy} ist hier nichts mehr zu beenden.");
        }

        db.Anwenden(Zeitachse.Setzen(bisher, null, ende, null, db.NeuerVorgang("Leitung beendet", ausfuehrung, zeit), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"{Anzeige.Text(rolle)} in {versionen[0].Name} endet am {letzterTag:dd.MM.yyyy}.", new Folgeschritt("Nachfolge eintragen", Verweis(id, "leitung"), true));
    }

    /// <summary>Art des Vorgangs; daran erkennen die Wahlvorschläge, dass ein Platz seit der letzten Wahl frei ist (FA-1208).</summary>
    internal const string Ruecktritt = "Rücktritt eingetragen";

    /// <summary>
    /// Ein gewähltes Amt endet vor der nächsten Wahl, durch Rücktritt oder weil die Person ausfällt (FA-1212). Die Erklärung selbst gilt nach Satzung und BGB; hier steht nur,
    /// ab wann das Amt und die Rechte im Programm enden, mit Grund im Protokoll.
    /// </summary>
    public async Task<NaechsteSchritte> RuecktrittAsync(Guid id, Guid person, Rolle rolle, DateOnly letzterTag, string? grund, CancellationToken abbruch = default)
    {
        await using var transaktion = await SperreAsync(abbruch);
        var stand = await StandAsync(abbruch);
        stand.DarfAlles.Sicherstellen();
        var name = VersammlungsDienst.Kurz(grund, "Bitte den Grund nennen, z. B. „Rücktritt, Brief vom 3. Mai“");
        var ende = letzterTag.AddDays(1);
        var bisher = await db.Q<Funktion>().Where(f => f.PersonId == person && f.EinheitId == id && f.Rolle == rolle && f.ErsetztDurchId == null).ToListAsync(abbruch);
        if (!Gewaehlt(rolle) || !bisher.Any(f => f.GueltigVon < ende && (f.GueltigBis is null || f.GueltigBis > ende)))
        {
            throw new FachlicherFehler("KEIN_AMT", $"Nach dem {letzterTag:dd.MM.yyyy} ist hier kein gewähltes Amt mehr zu beenden.");
        }

        var weitere = (await db.Gueltig<Funktion>(ende).Where(f => f.PersonId != person && (f.Rolle == Rolle.Vorstand || f.Rolle == Rolle.Geschaeftsfuehrung)).Select(f => new { f.PersonId, f.Rolle }).ToListAsync(abbruch)).Distinct().ToList();
        if (weitere.Count == 0)
        {
            throw new FachlicherFehler("NIEMAND_UEBRIG", "Danach könnte niemand mehr den Verein im Programm verwalten. Bitte zuerst eine Geschäftsführung oder die Nachfolge eintragen.", null, new("Ämter öffnen", Verweis(stand.Verein.EinheitId, "leitung")));
        }

        db.Anwenden(Zeitachse.Setzen(bisher, null, ende, null, db.NeuerVorgang(Ruecktritt, ausfuehrung, zeit, name), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return new($"{Anzeige.Text(rolle)}: Das Amt endet am {letzterTag:dd.MM.yyyy}, die Rechte im Programm auch."
            + (rolle == Rolle.Vorstand ? $" Bitte prüfen, ob der Vorstand noch vollständig ist{(weitere.Any(w => w.Rolle == Rolle.Vorstand) ? "" : "; im Programm steht niemand mehr")} (Satzung, § 26 BGB ⚑), und die Änderung zum Vereinsregister anmelden (§ 67 BGB ⚑)." : ""),
            [new("Versammlung mit Nachwahl vorbereiten", "veranstaltungen/neu", true)]);
    }

    /// <summary>Vergibt die Versammlung; hier lässt sich das Amt nur beenden.</summary>
    public static bool Gewaehlt(Rolle rolle) => rolle is Rolle.Vorstand or Rolle.Kassenpruefung;

    // ---- Hilfen ----

    /// <summary>Öffnet im Organigramm den passenden Dialog.</summary>
    private static string Verweis(Guid id, string aktion) => $"{Seite}?einheit={id}&aktion={aktion}";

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
        var einheit = stand.Einheiten.GetValueOrDefault(id) ?? throw new FachlicherFehler("UNBEKANNT", "Diese Einheit gibt es nicht mehr.");
        stand.DarfAendern(einheit).Sicherstellen();
        return stand.Versionen[id].ToList();
    }

    /// <summary>Wo Leitungen und Ämter vergeben werden: auch im Verein selbst, dort und in Gremien nur durch Vorstand oder Geschäftsführung.</summary>
    private static List<Einheitsangaben> Amtsversionen(Stand stand, Guid id)
    {
        if (id == stand.Verein.EinheitId)
        {
            stand.DarfAlles.Sicherstellen();
            return stand.Versionen[id].ToList();
        }

        var einheit = stand.Einheiten.GetValueOrDefault(id) ?? throw new FachlicherFehler("UNBEKANNT", "Diese Einheit gibt es nicht mehr.");
        stand.DarfAemter(einheit).Sicherstellen();
        return stand.Versionen[id].ToList();
    }

    private static string Name(string? name) => string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100
        ? throw new FachlicherFehler("NAME_FEHLT", "Bitte einen Namen mit höchstens 100 Zeichen angeben.") : name.Trim();

    /// <summary>Prüft Namen und Einordnung im ganzen Zeitraum, auch gegen schon geplante Änderungen der anderen Einheiten.</summary>
    private static void Pruefen(Stand stand, Einheitsangaben neu, DateOnly ab, DateOnly? bis)
    {
        if (!Arten.Contains(neu.Art))
        {
            throw new FachlicherFehler("ART_UNGUELTIG", "Hier entstehen nur Abteilungen, Gruppen, Ensembles und Gremien.");
        }

        if (neu.Praegung is { } praegung && (neu.Art == Einheitsart.Gremium || !Enum.IsDefined(praegung)))
        {
            throw new FachlicherFehler("PRAEGUNG", "Eine Prägung (Sport, Musik, Theater, Partei) haben nur Abteilungen, Gruppen und Ensembles.");
        }

        if (neu.Art == Einheitsart.Gremium && neu.Termin is not null)
        {
            throw new FachlicherFehler("TERMINNAME", "Ein Gremium hat keine regelmäßigen Termine; bitte die Bezeichnung leer lassen.");
        }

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

            if (baum[ueber].Art == Einheitsart.Gremium)
            {
                throw new FachlicherFehler("EINORDNUNG_UNGUELTIG", "Zu einem Gremium gehören keine Abteilungen und Gruppen.");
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

            if (v.Art != vorher.Art)
            {
                hinweise.Add($"ist ab {v.GueltigVon:dd.MM.yyyy} {Anzeige.Text(v.Art)}");
            }

            if (v.Praegung != vorher.Praegung)
            {
                hinweise.Add($"Wörter ab {v.GueltigVon:dd.MM.yyyy} {(v.Praegung is { } p ? $"für {Anzeige.Text(p)}" : "wie darüber")}");
            }

            if (v.Termin != vorher.Termin)
            {
                hinweise.Add($"Termine heißen ab {v.GueltigVon:dd.MM.yyyy} {(v.Termin is { } t ? $"„{t.Werfall}“" : "wie darüber")}");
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
        private readonly HashSet<Guid> eigene = [];
        private readonly ILookup<Guid, Einheitsangaben> unter;

        public Stand(List<Einheitsangaben> alle, DateOnly heute, bool alles, HashSet<Guid> geleitet)
        {
            Heute = heute;
            Versionen = alle.ToLookup(v => v.EinheitId);
            Verein = alle.FirstOrDefault(v => v.Art == Einheitsart.Verein && v.GiltAm(heute)) ?? throw new FachlicherFehler("KEIN_VEREIN", "Es ist noch kein Verein angelegt.");
            // Heute gültig, sonst die erste kommende Version; Aufgelöstes fehlt.
            Einheiten = alle.Where(v => v.Art != Einheitsart.Verein && (v.GueltigBis is null || v.GueltigBis > heute)).GroupBy(v => v.EinheitId)
                .ToDictionary(g => g.Key, g => g.MinBy(v => v.GueltigVon)!);
            DarfAlles = alles ? Freigabe.Ja : Freigabe.Nein("NICHT_VERWALTEND", "Die eigene Abteilung selbst ändert nur, wer den Verein verwaltet.", WerDarf);
            unter = Einheiten.Values.ToLookup(Ueber);
            // Wer eine Abteilung leitet, leitet alles darunter mit
            void Dazu(Guid id)
            {
                if (eigene.Add(id))
                {
                    unter[id].ToList().ForEach(e => Dazu(e.EinheitId));
                }
            }

            geleitet.Where(Einheiten.ContainsKey).ToList().ForEach(Dazu);
        }

        public DateOnly Heute { get; }

        public ILookup<Guid, Einheitsangaben> Versionen { get; }

        public Dictionary<Guid, Einheitsangaben> Einheiten { get; }

        public Einheitsangaben Verein { get; }

        public Freigabe DarfAlles { get; }

        /// <summary>Wo die Einheit im Baum steht; ohne bekannte übergeordnete Einheit direkt unter dem Verein, damit sie nie verschwindet.</summary>
        public Guid Ueber(Einheitsangaben e) => e.UebergeordneteEinheitId is { } u && Einheiten.ContainsKey(u) ? u : Verein.EinheitId;

        public IEnumerable<Einheitsangaben> Unter(Guid id) => unter[id];

        public Freigabe DarfUnter(Guid ueber) => Einheiten.GetValueOrDefault(ueber)?.Art == Einheitsart.Gremium ? Gremium
            : DarfAlles.Erlaubt || eigene.Contains(ueber) ? Freigabe.Ja : FremdeAbteilung;

        public Freigabe DarfAendern(Einheitsangaben e) => e.Art == Einheitsart.Verein ? VereinsprofilStattdessen
            : e.Art == Einheitsart.Gremium ? DarfAlles
            : DarfAlles.Erlaubt || eigene.Contains(Ueber(e)) ? Freigabe.Ja : eigene.Contains(e.EinheitId) ? DarfAlles : FremdeAbteilung;

        /// <summary>Ämter im Verein und Mitglieder der Gremien vergeben Vorstand und Geschäftsführung; Leitungen von Abteilungen wie bisher.</summary>
        public Freigabe DarfAemter(Einheitsangaben e) => e.Art is Einheitsart.Verein or Einheitsart.Gremium ? DarfAlles : DarfAendern(e);

        private static Freigabe Gremium => Freigabe.Nein("NICHT_HIER", "Zu einem Gremium gehören keine Abteilungen und Gruppen.");

        private static Freigabe VereinsprofilStattdessen => Freigabe.Nein("NICHT_HIER", "Name und Regeln des Vereins stehen im Vereinsprofil; Ämter über „Ämter“.");

        private static Freigabe FremdeAbteilung => Freigabe.Nein("FREMDE_ABTEILUNG", "Das ändert die Leitung der Abteilung, zu der es gehört.", $"{WerDarf}, Abteilungsleitung der eigenen Abteilung");
    }
}
