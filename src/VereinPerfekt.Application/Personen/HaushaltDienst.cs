using System.ComponentModel;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Personen;

/// <param name="Mitglied">Am Stichtag Mitglied im Verein; nur dann zählt die Person beim Familienhöchstbetrag mit.</param>
public sealed record Haushaltsperson(Guid PersonId, string Name, int? Alter, Haushaltsrolle Rolle, bool Hauptwohnung, DateOnly Seit, DateOnly? Bis, bool Mitglied);

/// <summary>Ein Haushalt der Person am Stichtag mit allen, die dort leben.</summary>
public sealed record Haushaltsansicht(Guid HaushaltId, Postanschrift? Anschrift, bool Hauptwohnung, IReadOnlyList<Haushaltsperson> Personen);

/// <summary>Angaben zu einer Person, die es noch nicht gibt; sie wird ohne Mitgliedschaft angelegt.</summary>
public sealed record NeuePerson(string Vorname, string Nachname, DateOnly? Geburtsdatum = null, string? Mail = null, string? Telefon = null);

/// <param name="FuerNeue">Die einziehende Person ist das Kind; sonst ist sie sorgeberechtigt für die Person, bei der sie einzieht.</param>
public sealed record Sorgeangabe(bool FuerNeue, Sorgeart Art, string? Nachweis = null);

public enum Haushaltsziel
{
    [Description("zieht in den bestehenden Haushalt")]
    Bestehend,
    [Description("zieht dazu, und alle zusammen ziehen an eine neue Anschrift")]
    MitUmzug,
    [Description("beide gründen einen neuen Haushalt")]
    Neu,
}

/// <summary>Partner/in oder Kind in die Familie aufnehmen: genau eine von <see cref="PersonId"/> und <see cref="Neu"/>.</summary>
public sealed record Einzug(Guid BeiPersonId, Haushaltsrolle Rolle, DateOnly Ab)
{
    public Guid? PersonId { get; init; }

    public NeuePerson? Neu { get; init; }

    public Haushaltsziel Ziel { get; init; }

    /// <summary>Nur nötig, wenn die aufnehmende Person mehrere Haushalte hat; sonst ihre Hauptwohnung.</summary>
    public Guid? HaushaltId { get; init; }

    /// <summary>Für einen neuen Haushalt oder den gemeinsamen Umzug.</summary>
    public Postanschrift? Anschrift { get; init; }

    public bool AnschriftUnbekannt { get; init; }

    public Wohnart Wohnart { get; init; }

    /// <summary>Wer aus dem bisherigen Haushalt mitkommt, z. B. Kinder der Partnerin.</summary>
    public IReadOnlyCollection<Guid> Mit { get; init; } = [];

    /// <summary>Neuer Nachname ab demselben Tag, z. B. nach einer Heirat.</summary>
    public string? Nachname { get; init; }

    public Sorgeangabe? Sorge { get; init; }

    public string? Grund { get; init; }

    /// <summary>Ausdrücklich bestätigt trotz Kontakt- oder Auskunftssperre; dann ist der Grund Pflicht.</summary>
    public bool TrotzSperre { get; init; }
}

/// <summary>
/// Haushalt und Familie über die Zeit (UC-212, FA-236): Partner/in oder Kind aufnehmen, umziehen, ausziehen, ein falsches Datum berichtigen. Alles gilt ab einem Tag, der auch in der
/// Vergangenheit oder Zukunft liegen darf; frühere Stände bleiben. Ein gemeinsamer Haushalt bedeutet kein Sorgerecht: Das ändert sich nur, wenn es ausdrücklich angegeben ist.
/// </summary>
public sealed class HaushaltDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, MitgliederDienst mitglieder)
{
    private const string Beitragsregel = "Für den Beitrag zählt der Haushalt am ersten Tag des Abrechnungszeitraums.";

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    public Task<Freigabe> DarfVerwaltenAsync(CancellationToken abbruch = default) => mitglieder.DarfVerwaltenAsync(abbruch);

    /// <summary>Die Haushalte einer Person am Stichtag, die Hauptwohnung zuerst.</summary>
    public async Task<IReadOnlyList<Haushaltsansicht>> AnsichtAsync(Guid personId, DateOnly tag, CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var eigene = await db.Gueltig<Haushaltsmitgliedschaft>(tag).AsNoTracking().Where(h => h.PersonId == personId).OrderByDescending(h => h.Hauptwohnung).ThenBy(h => h.GueltigVon).ToListAsync(abbruch);
        var ids = eigene.Select(h => h.HaushaltId).ToList();
        var alle = await db.Gueltig<Haushaltsmitgliedschaft>(tag).AsNoTracking().Where(h => ids.Contains(h.HaushaltId)).ToListAsync(abbruch);
        var anschriften = await db.Gueltig<Anschrift>(tag).AsNoTracking().Where(a => ids.Contains(a.HaushaltId)).ToDictionaryAsync(a => a.HaushaltId, a => new Postanschrift(a.Strasse, a.Postleitzahl, a.Ort), abbruch);
        var personen = alle.Select(h => h.PersonId).Distinct().ToList();
        var namen = await NamenAsync(personen, tag, abbruch);
        var geboren = await db.Gueltig<Personenkern>(tag).Where(k => personen.Contains(k.PersonId)).ToDictionaryAsync(k => k.PersonId, k => k.Geburtsdatum, abbruch);
        var mitglied = await (from m in db.Gueltig<Mitgliedschaft>(tag)
                              join e in db.Gueltig<Einheitsangaben>(tag) on m.EinheitId equals e.EinheitId
                              where e.Art == Einheitsart.Verein && personen.Contains(m.PersonId)
                              select m.PersonId).ToListAsync(abbruch);
        return [.. eigene.Select(h => new Haushaltsansicht(h.HaushaltId, anschriften.GetValueOrDefault(h.HaushaltId), h.Hauptwohnung,
            [.. alle.Where(x => x.HaushaltId == h.HaushaltId).OrderByDescending(x => x.Rolle).ThenBy(x => geboren.GetValueOrDefault(x.PersonId)).Select(x => new Haushaltsperson(x.PersonId, namen[x.PersonId].Anzeigename,
                geboren.TryGetValue(x.PersonId, out var g) ? Lebensalter.Alter(g, tag) : null, x.Rolle, x.Hauptwohnung, x.GueltigVon, x.GueltigBis, mitglied.Contains(x.PersonId)))]))];
    }

    /// <summary>
    /// Nimmt eine Partnerin, einen Partner oder ein Kind in den Haushalt einer Person auf, auch neu angelegt, aus einem anderen Haushalt, ausgetreten, rückwirkend oder künftig.
    /// Mitgliedschaft, Zahler und Mandate bleiben, wie sie sind.
    /// </summary>
    public async Task<Ergebnis<Guid>> AufnehmenAsync(Einzug e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        db.NeuBeginnen();
        if (e.PersonId is null == e.Neu is null)
        {
            throw new FachlicherFehler("PERSON_FEHLT", "Bitte eine Person auswählen oder den Namen einer neuen eintragen.");
        }

        if (e.PersonId == e.BeiPersonId)
        {
            throw new FachlicherFehler("DIESELBE_PERSON", "Eine Person kann nicht zu sich selbst ziehen.");
        }

        if (e.TrotzSperre && string.IsNullOrWhiteSpace(e.Grund))
        {
            throw new FachlicherFehler("GRUND_FEHLT", "Bitte den Grund angeben, warum die Aufnahme trotz der Sperre richtig ist.");
        }

        var bei = await NameAsync(e.BeiPersonId, abbruch);
        var vorgang = db.NeuerVorgang(e.Rolle == Haushaltsrolle.Kind ? "Kind in die Familie aufgenommen" : "Partner/in in die Familie aufgenommen", ausfuehrung, zeit, e.Grund);
        Guid person;
        Personenname name;
        if (e.Neu is { } neu)
        {
            if (e.Rolle == Haushaltsrolle.Kind && neu.Geburtsdatum is null)
            {
                throw new FachlicherFehler("GEBURT_FEHLT", "Bitte das Geburtsdatum des Kindes angeben.");
            }

            name = FamilienDienst.Anlegen(db, neu, Heute, e.Ab, vorgang);
            person = name.PersonId;
        }
        else
        {
            person = e.PersonId!.Value;
            name = await NameAsync(person, abbruch);
        }

        var geboren = e.Neu is { } n ? n.Geburtsdatum : await db.Q<Personenkern>().Where(k => k.PersonId == person && k.ErsetztDurchId == null).Select(k => (DateOnly?)k.Geburtsdatum).FirstOrDefaultAsync(abbruch);
        if (geboren is { } g && e.Ab < g)
        {
            throw new FachlicherFehler("EINZUG_VOR_GEBURT", $"{name.Anzeigename} ist am {g:dd.MM.yyyy} geboren, früher geht es nicht.");
        }

        // Wer mitkommt, muss am Tag mit einer der beiden zusammenleben.
        var alt = e.Neu is null ? await Haushalte.AmTagAsync(db, person, e.Ab, abbruch) : null;
        var beiHaushalte = await db.Gueltig<Haushaltsmitgliedschaft>(e.Ab).Where(h => h.PersonId == e.BeiPersonId).OrderByDescending(h => h.Hauptwohnung).ThenBy(h => h.GueltigVon).Select(h => h.HaushaltId).ToListAsync(abbruch);
        var beiAlt = beiHaushalte.Select(h => (Guid?)h).FirstOrDefault();
        var mit = await db.Gueltig<Haushaltsmitgliedschaft>(e.Ab).Where(h => e.Mit.Contains(h.PersonId) && (h.HaushaltId == alt || (e.Ziel == Haushaltsziel.Neu && h.HaushaltId == beiAlt))).ToListAsync(abbruch);
        mit = [.. mit.Where(m => m.PersonId != person && m.PersonId != e.BeiPersonId).DistinctBy(m => m.PersonId)];
        if (e.Mit.Any(m => m != person && m != e.BeiPersonId && !mit.Exists(x => x.PersonId == m)))
        {
            throw new FachlicherFehler("NICHT_IM_HAUSHALT", $"Wer mitziehen soll, lebt am {e.Ab:dd.MM.yyyy} nicht im bisherigen Haushalt.");
        }

        if (e.HaushaltId is { } gewaehlt && !beiHaushalte.Contains(gewaehlt))
        {
            throw new FachlicherFehler("NICHT_IM_HAUSHALT", $"{bei.Anzeigename} lebt am {e.Ab:dd.MM.yyyy} nicht in diesem Haushalt.");
        }

        // Noch kein Haushalt an diesem Tag, aber später: Dann beginnt der spätere eben früher.
        var ziel = e.Ziel == Haushaltsziel.Neu ? null : e.HaushaltId ?? beiAlt ?? await db.Q<Haushaltsmitgliedschaft>().Where(h => h.PersonId == e.BeiPersonId && h.ErsetztDurchId == null && h.GueltigVon > e.Ab)
            .OrderBy(h => h.GueltigVon).Select(h => (Guid?)h.HaushaltId).FirstOrDefaultAsync(abbruch);
        var bewohner = ziel is null ? [] : await db.Gueltig<Haushaltsmitgliedschaft>(e.Ab).Where(h => h.HaushaltId == ziel).Select(h => h.PersonId).ToListAsync(abbruch);
        await SperrePruefenAsync([person, .. mit.Where(m => m.HaushaltId == alt).Select(m => m.PersonId)],
            [e.BeiPersonId, .. bewohner, .. mit.Where(m => m.HaushaltId != alt).Select(m => m.PersonId)], e.Ab, e.TrotzSperre, abbruch);

        var ohneAnschrift = false;
        if (ziel is null)
        {
            if (e.Anschrift is null && !e.AnschriftUnbekannt)
            {
                throw new FachlicherFehler("ANSCHRIFT_FEHLT", beiAlt is null
                    ? $"{bei.Anzeigename} hat noch keinen Haushalt. Bitte die gemeinsame Anschrift angeben oder „Anschrift noch unbekannt“ wählen."
                    : "Bitte die Anschrift des neuen Haushalts angeben oder „Anschrift noch unbekannt“ wählen.");
            }

            ohneAnschrift = e.Anschrift is null;
            ziel = Haushalte.Anlegen(db, bei.Nachname, e.Anschrift is { } a ? Haushalte.Geprueft(a) : null, e.Ab, vorgang);
        }
        else if (e.Ziel == Haushaltsziel.MitUmzug)
        {
            await Haushalte.UmziehenAsync(db, ziel.Value, Haushalte.Geprueft(e.Anschrift ?? new("", "", "")), e.Ab, vorgang, abbruch);
        }

        if (!bewohner.Contains(e.BeiPersonId))
        {
            var rolle = await db.Gueltig<Haushaltsmitgliedschaft>(e.Ab).Where(h => h.PersonId == e.BeiPersonId && h.HaushaltId == beiAlt).Select(h => (Haushaltsrolle?)h.Rolle).FirstOrDefaultAsync(abbruch);
            await Haushalte.EinziehenAsync(db, e.BeiPersonId, ziel.Value, e.Rolle == Haushaltsrolle.Erwachsen || rolle is null ? Haushaltsrolle.Erwachsen : rolle.Value, Wohnart.NurHier, e.Ab, beiAlt ?? Guid.Empty, vorgang, abbruch);
        }

        var (geaendert, bis) = await Haushalte.EinziehenAsync(db, person, ziel.Value, e.Rolle, e.Wohnart, e.Ab, null, vorgang, abbruch);
        foreach (var m in mit)
        {
            geaendert |= (await Haushalte.EinziehenAsync(db, m.PersonId, ziel.Value, m.Rolle, e.Wohnart, e.Ab, m.HaushaltId, vorgang, abbruch)).Geaendert;
        }

        var nachname = string.IsNullOrWhiteSpace(e.Nachname) ? null : e.Nachname.Trim();
        if (nachname is not null && nachname != name.Nachname)
        {
            await NachnameAsync(person, nachname, e.Ab, vorgang, abbruch);
            geaendert = true;
        }

        if (e.Sorge is { } s)
        {
            var (kind, sorgend) = s.FuerNeue ? (person, e.BeiPersonId) : (e.BeiPersonId, person);
            await FamilienDienst.SorgeAsync(db, kind, sorgend, s.Art, e.Ab, s.Nachweis, vorgang, abbruch);
            geaendert = true;
        }

        if (!geaendert && e.Ziel == Haushaltsziel.Bestehend)
        {
            throw new FachlicherFehler("SCHON_IM_HAUSHALT", $"{name.Anzeigename} lebt am {e.Ab:dd.MM.yyyy} schon in diesem Haushalt.");
        }

        await db.SaveChangesAsync(abbruch);
        var neuerName = nachname is null ? name.Anzeigename : $"{name.Rufname ?? name.Vorname} {nachname}";
        return new(person, await SchritteAsync(e, person, neuerName, bei.Anzeigename, ohneAnschrift, bis, alt is { } a2 && a2 != ziel ? a2 : null, abbruch));
    }

    /// <summary>
    /// Umzug ab einem Tag: mit dem ganzen Haushalt an eine neue Anschrift, oder allein bzw. mit einzelnen Personen in einen eigenen Haushalt (Auszug, Trennung). Die alte Anschrift
    /// bleibt in der Historie, wer nicht mitzieht, bleibt im bisherigen Haushalt.
    /// </summary>
    /// <param name="neu"><c>null</c> = Anschrift noch unbekannt, nur beim Auszug.</param>
    /// <param name="mit">Wer mitzieht und wie; ein Kind kann das bisherige Zuhause als zweites behalten oder umgekehrt.</param>
    public async Task<NaechsteSchritte> UmziehenAsync(Guid personId, Postanschrift? neu, DateOnly ab, bool ganzerHaushalt, IReadOnlyDictionary<Guid, Wohnart>? mit = null, string? grund = null,
        CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        db.NeuBeginnen();
        var name = await NameAsync(personId, abbruch);
        var haushalt = await Haushalte.AmTagAsync(db, personId, ab, abbruch);
        var bewohner = haushalt is null ? [] : await db.Gueltig<Haushaltsmitgliedschaft>(ab).Where(h => h.HaushaltId == haushalt).ToListAsync(abbruch);
        if (mit?.Keys.Any(m => !bewohner.Exists(b => b.PersonId == m)) == true)
        {
            throw new FachlicherFehler("NICHT_IM_HAUSHALT", $"Wer mitziehen soll, lebt am {ab:dd.MM.yyyy} nicht im bisherigen Haushalt.");
        }

        if (ganzerHaushalt && haushalt is { } h)
        {
            await Haushalte.UmziehenAsync(db, h, Haushalte.Geprueft(neu ?? new("", "", "")), ab, db.NeuerVorgang("Anschrift geändert", ausfuehrung, zeit, grund), abbruch);
            await db.SaveChangesAsync(abbruch);
            return Akte(personId, $"Die neue Anschrift gilt ab {ab:dd.MM.yyyy}{(bewohner.Count > 1 ? $" für alle {bewohner.Count} im Haushalt" : "")}.");
        }

        var vorgang = db.NeuerVorgang(bewohner.Count > 1 ? "Aus dem Haushalt ausgezogen" : "Anschrift geändert", ausfuehrung, zeit, grund);
        var eigener = Haushalte.Anlegen(db, name.Nachname, neu is null ? null : Haushalte.Geprueft(neu), ab, vorgang);
        var (_, bis) = await Haushalte.EinziehenAsync(db, personId, eigener, bewohner.Find(b => b.PersonId == personId)?.Rolle is Haushaltsrolle.Kind && await MinderjaehrigAsync(personId, ab, abbruch) ? Haushaltsrolle.Kind : Haushaltsrolle.Erwachsen,
            Wohnart.NurHier, ab, haushalt ?? Guid.Empty, vorgang, abbruch);
        foreach (var (person, art) in (mit ?? new Dictionary<Guid, Wohnart>()).Where(m => m.Key != personId))
        {
            await Haushalte.EinziehenAsync(db, person, eigener, bewohner.First(b => b.PersonId == person).Rolle, art, ab, haushalt, vorgang, abbruch);
        }

        await db.SaveChangesAsync(abbruch);
        var andere = mit?.Keys.Count(m => m != personId) ?? 0;
        return Akte(personId, $"{name.Anzeigename} hat ab {ab:dd.MM.yyyy} einen eigenen Haushalt{(andere > 0 ? $" mit {andere} weiteren {(andere == 1 ? "Person" : "Personen")}" : "")}.{Spaeter(bis)}" +
            $"{(neu is null ? " Die Anschrift fehlt noch." : "")} {(bewohner.Count > 1 ? $"{Beitragsregel} Sorgerecht, Zahler und Mandate bleiben, wie sie sind." : "")}".TrimEnd());
    }

    /// <summary>
    /// Berichtigt den Tag, an dem jemand in den Haushalt gezogen ist, für alle aus demselben Vorgang. Der bisherige Haushalt endet entsprechend früher oder später. Wer in den falschen
    /// Haushalt eingetragen wurde, nimmt den Vorgang im Änderungsprotokoll zurück.
    /// </summary>
    public async Task<NaechsteSchritte> EinzugBerichtigenAsync(Guid personId, Guid haushaltId, DateOnly eingetragen, DateOnly richtig, string grund, CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        db.NeuBeginnen();
        var erste = await db.Q<Haushaltsmitgliedschaft>().FirstOrDefaultAsync(h => h.PersonId == personId && h.HaushaltId == haushaltId && h.GueltigVon == eingetragen && h.ErsetztDurchId == null, abbruch)
            ?? throw new FachlicherFehler("NICHT_IM_HAUSHALT", $"Zum {eingetragen:dd.MM.yyyy} ist kein Einzug eingetragen.");
        if (richtig == eingetragen)
        {
            throw new FachlicherFehler("NICHTS_GEAENDERT", "Das ist der Tag, der schon eingetragen ist.");
        }

        var vorgang = db.NeuerVorgang("Einzug berichtigt", ausfuehrung, zeit, grund);
        var zusammen = await db.Q<Haushaltsmitgliedschaft>().Where(h => h.HaushaltId == haushaltId && h.GueltigVon == eingetragen && h.ErfasstDurchId == erste.ErfasstDurchId && h.ErsetztDurchId == null).ToListAsync(abbruch);
        var schonDa = await db.Q<Haushaltsmitgliedschaft>().AnyAsync(h => h.HaushaltId == haushaltId && h.ErsetztDurchId == null && h.GueltigVon < eingetragen, abbruch);
        var (von, bis) = richtig < eingetragen ? (richtig, eingetragen) : (eingetragen, richtig);
        foreach (var h in zusammen)
        {
            var geboren = await db.Q<Personenkern>().Where(k => k.PersonId == h.PersonId && k.ErsetztDurchId == null).Select(k => (DateOnly?)k.Geburtsdatum).FirstOrDefaultAsync(abbruch);
            var alle = await db.Q<Haushaltsmitgliedschaft>().Where(x => x.PersonId == h.PersonId && x.ErsetztDurchId == null).ToListAsync(abbruch);
            var vorher = alle.Where(x => x.GueltigBis == eingetragen).ToList();
            if (richtig < geboren || (h.GueltigBis is { } ende && richtig >= ende) || vorher.Exists(x => richtig <= x.GueltigVon))
            {
                throw new FachlicherFehler("DATUM_UNMOEGLICH", $"Der {richtig:dd.MM.yyyy} passt nicht: Er liegt vor der Geburt, vor dem Einzug in den bisherigen Haushalt oder nach dem Auszug.");
            }

            foreach (var x in vorher)
            {
                // Was seit dem Einzug im bisherigen Haushalt gilt (zweites Zuhause oder nichts), gilt dann schon früher; beim späteren Einzug gilt das Alte länger.
                var danach = richtig > eingetragen ? x : alle.Find(y => y.HaushaltId == x.HaushaltId && y.GueltigVon == eingetragen);
                db.Anwenden(Zeitachse.Setzen(alle.Where(y => y.HaushaltId == x.HaushaltId), (Haushaltsmitgliedschaft?)danach?.KopieOhneWissen(), von, bis, vorgang, Erfassungsart.Korrektur));
            }

            if (!vorher.Exists(x => x.HaushaltId == haushaltId))
            {
                db.Anwenden(Zeitachse.Setzen(alle.Where(y => y.HaushaltId == haushaltId && y.IstAktuell), richtig < eingetragen ? (Haushaltsmitgliedschaft)h.KopieOhneWissen() : null, von, bis, vorgang, Erfassungsart.Korrektur));
            }
        }

        // Ein damals gegründeter Haushalt: Seine erste Anschrift gilt dann auch ab dem richtigen Tag.
        var anschriften = await db.Q<Anschrift>().Where(a => a.HaushaltId == haushaltId && a.ErsetztDurchId == null).ToListAsync(abbruch);
        if (richtig < eingetragen && !schonDa && anschriften.MinBy(a => a.GueltigVon) is { } anschrift && anschrift.GueltigVon == eingetragen)
        {
            db.Anwenden(Zeitachse.Setzen(anschriften, (Anschrift)anschrift.KopieOhneWissen(), von, bis, vorgang, Erfassungsart.Korrektur));
        }

        await db.SaveChangesAsync(abbruch);
        return Akte(personId, $"Berichtigt: im Haushalt seit {richtig:dd.MM.yyyy}{(zusammen.Count > 1 ? $", für alle {zusammen.Count} aus demselben Vorgang" : "")}. {Beitragsregel} Schon Abgerechnetes verrechnet der nächste Lauf.");
    }

    private async Task SperrePruefenAsync(IReadOnlyCollection<Guid> einziehende, IReadOnlyCollection<Guid> bewohner, DateOnly ab, bool trotzdem, CancellationToken abbruch)
    {
        if (trotzdem || await Haushalte.SperrenAsync(db, einziehende, bewohner, ab, abbruch) is not [var s, ..])
        {
            return;
        }

        var namen = await NamenAsync([s.KindId, s.GesperrtePersonId], ab, abbruch);
        throw new FachlicherFehler("SPERRE_BESTAETIGEN",
            $"Für {namen[s.KindId].Anzeigename} ist eine {Anzeige.Text(s.Art)} gegen {namen[s.GesperrtePersonId].Anzeigename} eingetragen. Nur mit ausdrücklicher Bestätigung und Grund geht es weiter; die Sperre bleibt bestehen.");
    }

    private async Task<NaechsteSchritte> SchritteAsync(Einzug e, Guid person, string name, string bei, bool ohneAnschrift, DateOnly? bis, Guid? alterHaushalt, CancellationToken abbruch)
    {
        var schritte = new List<Folgeschritt> { new($"Akte von {name} ansehen", $"personen/{person}#haushalt", true) };
        if (ohneAnschrift)
        {
            schritte.Add(new("Anschrift eintragen, sobald sie bekannt ist", $"personen/{e.BeiPersonId}"));
        }

        if (e.Rolle == Haushaltsrolle.Kind && await MinderjaehrigAsync(person, e.Ab, abbruch) && !await db.Q<Sorgebeziehung>().AnyAsync(s => s.KindId == person, abbruch))
        {
            schritte.Add(new($"Sorgeberechtigte für {name} eintragen (der Haushalt allein bedeutet kein Sorgerecht)", $"personen/{person}#familie"));
        }

        var mitglied = await db.Q<Mitgliedschaft>().AnyAsync(m => m.PersonId == person && m.ErsetztDurchId == null && (m.GueltigBis == null || m.GueltigBis > Heute), abbruch);
        if (!mitglied)
        {
            schritte.Add(new($"{name} als Mitglied aufnehmen", $"mitglieder/aufnehmen?person={person}"));
        }
        else if (e.Rolle == Haushaltsrolle.Erwachsen && (await Finanzen.Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch)).Erlaubt)
        {
            schritte.Add(new("Zahlt künftig eine Person für beide? Zahler prüfen", $"finanzen/person/{person}"));
        }

        var kinderAllein = alterHaushalt is { } alt && await db.Gueltig<Haushaltsmitgliedschaft>(e.Ab).Where(h => h.HaushaltId == alt).Select(h => h.Rolle).ToListAsync(abbruch) is { Count: > 0 } rest && rest.TrueForAll(r => r == Haushaltsrolle.Kind);
        return new($"{name} gehört ab {e.Ab:dd.MM.yyyy} zum Haushalt von {bei}.{Spaeter(bis)}{(kinderAllein ? " Im bisherigen Haushalt leben jetzt nur noch Kinder, bitte prüfen." : "")} {Beitragsregel}" +
            (mitglied && e.Rolle == Haushaltsrolle.Erwachsen ? " Wer zahlt und welches Mandat gilt, bleibt unverändert." : ""), schritte);
    }

    private static string Spaeter(DateOnly? bis) => bis is { } b ? $" Das gilt bis zum schon eingetragenen Wechsel am {b:dd.MM.yyyy}." : "";

    private static NaechsteSchritte Akte(Guid personId, string meldung) => NaechsteSchritte.Mit(meldung, new Folgeschritt("Akte öffnen", $"personen/{personId}#haushalt", true));

    private async Task NachnameAsync(Guid person, string nachname, DateOnly ab, Vorgang vorgang, CancellationToken abbruch)
    {
        var versionen = await db.Q<Personenname>().Where(n => n.PersonId == person && n.ErsetztDurchId == null).ToListAsync(abbruch);
        versionen.AddRange(db.ChangeTracker.Entries<Personenname>().Where(n => n.State == EntityState.Added && n.Entity.PersonId == person).Select(n => n.Entity));
        var alt = versionen.Find(n => n.GiltAm(ab)) ?? versionen.MinBy(n => n.GueltigVon)!;
        db.Anwenden(Zeitachse.Setzen(versionen, new Personenname { PersonId = person, Vorname = alt.Vorname, Rufname = alt.Rufname, Nachname = nachname, Geburtsname = alt.Geburtsname ?? alt.Nachname }, ab, null, vorgang,
            Erfassungsart.AenderungAbDatum));
    }

    private async Task<bool> MinderjaehrigAsync(Guid person, DateOnly tag, CancellationToken abbruch) =>
        await db.Gueltig<Personenkern>(tag).Where(k => k.PersonId == person).Select(k => (DateOnly?)k.Geburtsdatum).FirstOrDefaultAsync(abbruch) is { } g && !Lebensalter.Volljaehrig(g, tag);

    private async Task<Personenname> NameAsync(Guid person, CancellationToken abbruch) =>
        (await NamenAsync([person], Heute, abbruch)).GetValueOrDefault(person) ?? throw new FachlicherFehler("PERSON_UNBEKANNT", "Diese Person gibt es nicht.");

    /// <summary>Name am Tag, sonst der nächstliegende bekannte: Ein künftiges Mitglied hat heute noch keinen gültigen Namen.</summary>
    private async Task<Dictionary<Guid, Personenname>> NamenAsync(IReadOnlyCollection<Guid> personen, DateOnly tag, CancellationToken abbruch) =>
        (await db.Q<Personenname>().AsNoTracking().Where(n => personen.Contains(n.PersonId) && n.ErsetztDurchId == null).ToListAsync(abbruch))
        .GroupBy(n => n.PersonId).ToDictionary(g => g.Key, g => g.FirstOrDefault(n => n.GiltAm(tag)) ?? g.MaxBy(n => n.GueltigVon)!);
}
