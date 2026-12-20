using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Mitglieder;

/// <param name="Mitbewohnende">Wer noch im selben Haushalt lebt.</param>
/// <param name="Einheiten">Abteilungen und Gruppen, in denen die Person heute Mitglied ist.</param>
public sealed record Pflegeangaben(Postanschrift? Anschrift, IReadOnlyList<string> Mitbewohnende, string? Mail, string? Telefon, IReadOnlyList<Guid> Einheiten);

/// <param name="Jahre">Volle Mitgliedsjahre am Jahrestag.</param>
public sealed record Jubilaeum(Guid PersonId, string Name, int Jahre, DateOnly Eintritt, DateOnly Am, bool Ehrenmitglied);

/// <summary>Laufende Pflege des Bestands (UC-203, UC-1702): Umzug, Kontaktdaten, Abteilungswechsel und Jubiläen. Rechte wie im <see cref="MitgliederDienst"/>.</summary>
public sealed class BestandspflegeDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, MitgliederDienst mitglieder)
{
    /// <summary>Runde Mitgliedsjahre. ⚑ Was der Verein ehrt, regelt seine Ehrungsordnung (FA-1703, noch nicht einstellbar).</summary>
    public static readonly IReadOnlyList<int> Jubilaeumsjahre = [25, 40, 50, 60, 70, 75, 80];

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    public async Task<Pflegeangaben> AngabenAsync(Guid personId, CancellationToken abbruch = default)
    {
        (await mitglieder.DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var haushalt = await HaushaltAsync(personId, Heute, abbruch);
        var andere = haushalt is null ? [] : await db.Gueltig<Haushaltsmitgliedschaft>(Heute).Where(h => h.HaushaltId == haushalt && h.PersonId != personId).Select(h => h.PersonId).ToListAsync(abbruch);
        var namen = await db.Gueltig<Personenname>(Heute).Where(n => andere.Contains(n.PersonId)).ToListAsync(abbruch);
        var kontakte = await db.Gueltig<Kontaktweg>(Heute).Where(k => k.PersonId == personId && k.Verwendung == Kontaktverwendung.Allgemein).OrderBy(k => k.Reihenfolge).ToListAsync(abbruch);
        var einheiten = await (from m in db.Gueltig<Mitgliedschaft>(Heute)
                               join e in db.Gueltig<Einheitsangaben>(Heute) on m.EinheitId equals e.EinheitId
                               where m.PersonId == personId && (e.Art == Einheitsart.Abteilung || e.Art == Einheitsart.Gruppe)
                               select m.EinheitId).ToListAsync(abbruch);
        return new((await Briefe.AnschriftenAsync(db, Heute, [personId], abbruch)).GetValueOrDefault(personId), namen.Select(n => n.Anzeigename).Order(StringComparer.CurrentCulture).ToList(),
            kontakte.FirstOrDefault(k => k.Art == Kontaktart.Mail)?.Wert, kontakte.FirstOrDefault(k => k.Art == Kontaktart.TelefonMobil)?.Wert, einheiten);
    }

    /// <summary>Umzug ab einem Tag: mit dem ganzen Haushalt oder allein in einen neuen. Die alte Anschrift bleibt in der Historie.</summary>
    public async Task<NaechsteSchritte> UmziehenAsync(Guid personId, Postanschrift neu, DateOnly ab, bool ganzerHaushalt, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(neu);
        (await mitglieder.DarfVerwaltenAsync(abbruch)).Sicherstellen();
        if (string.IsNullOrWhiteSpace(neu.Strasse) || string.IsNullOrWhiteSpace(neu.Postleitzahl) || string.IsNullOrWhiteSpace(neu.Ort))
        {
            throw new FachlicherFehler("ANSCHRIFT_UNVOLLSTAENDIG", "Bitte Straße, Postleitzahl und Ort angeben.");
        }

        var name = await NameAsync(personId, abbruch);
        var vorgang = db.NeuerVorgang("Anschrift geändert", ausfuehrung, zeit);
        var haushalt = await HaushaltAsync(personId, ab, abbruch);
        var mit = 1;
        if (haushalt is null || !ganzerHaushalt)
        {
            if (haushalt is { } alt)
            {
                var bisher = await db.Q<Haushaltsmitgliedschaft>().Where(h => h.HaushaltId == alt && h.PersonId == personId && h.ErsetztDurchId == null).ToListAsync(abbruch);
                db.Anwenden(Zeitachse.Setzen(bisher, null, ab, null, vorgang, Erfassungsart.AenderungAbDatum));
            }

            var eigener = new Haushalt { Bezeichnung = $"Haushalt {name.Nachname}" };
            db.Add(eigener);
            db.Add(Zeitachse.Erfassen(new Haushaltsmitgliedschaft { HaushaltId = eigener.Id, PersonId = personId }, ab, null, vorgang));
            haushalt = eigener.Id;
        }
        else
        {
            mit = await db.Gueltig<Haushaltsmitgliedschaft>(ab).CountAsync(h => h.HaushaltId == haushalt, abbruch);
        }

        var anschriften = await db.Q<Anschrift>().Where(a => a.HaushaltId == haushalt && a.ErsetztDurchId == null).ToListAsync(abbruch);
        db.Anwenden(Zeitachse.Setzen(anschriften, new Anschrift { HaushaltId = haushalt.Value, Strasse = neu.Strasse.Trim(), Postleitzahl = neu.Postleitzahl.Trim(), Ort = neu.Ort.Trim() }, ab, null, vorgang,
            anschriften.Count == 0 ? Erfassungsart.Ersterfassung : Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return Schritte(personId, $"Die neue Anschrift gilt ab {ab:dd.MM.yyyy}{(mit > 1 ? $" für alle {mit} im Haushalt" : "")}.", "kontakt");
    }

    /// <summary>Mailadresse und Mobilnummer ab heute; leer = gibt es nicht mehr.</summary>
    public async Task<NaechsteSchritte> KontaktAendernAsync(Guid personId, string? mail, string? telefon, CancellationToken abbruch = default)
    {
        (await mitglieder.DarfVerwaltenAsync(abbruch)).Sicherstellen();
        await NameAsync(personId, abbruch);
        if (Leer(mail) is { } m && !System.Net.Mail.MailAddress.TryCreate(m, out _))
        {
            throw new FachlicherFehler("MAIL_UNGUELTIG", "Diese Mailadresse ist nicht vollständig.");
        }

        var alle = await db.Q<Kontaktweg>().Where(k => k.PersonId == personId && k.ErsetztDurchId == null).ToListAsync(abbruch);
        var aenderungen = new[] { (Art: Kontaktart.Mail, Wert: Leer(mail)), (Art: Kontaktart.TelefonMobil, Wert: Leer(telefon)) }
            .Select(x => (x.Art, x.Wert, Erster: alle.Where(k => k.Art == x.Art && k.Verwendung == Kontaktverwendung.Allgemein && k.GiltAm(Heute)).MinBy(k => k.Reihenfolge)))
            .Where(x => x.Erster?.Wert != x.Wert).ToList();
        if (aenderungen.Count == 0)
        {
            return Schritte(personId, "Es hat sich nichts geändert.", "kontakt");
        }

        var vorgang = db.NeuerVorgang("Kontaktdaten geändert", ausfuehrung, zeit);
        foreach (var (art, wert, erster) in aenderungen)
        {
            var platz = erster?.Reihenfolge ?? (alle.Where(k => k.Art == art).Select(k => (int?)k.Reihenfolge).Max() ?? -1) + 1;
            var bisher = alle.Where(k => k.Art == art && k.Reihenfolge == platz).ToList();
            db.Anwenden(Zeitachse.Setzen(bisher, wert is null ? null : new Kontaktweg { PersonId = personId, Art = art, Reihenfolge = platz, Wert = wert }, Heute, null, vorgang,
                bisher.Count == 0 ? Erfassungsart.Ersterfassung : Erfassungsart.AenderungAbDatum));
        }

        await db.SaveChangesAsync(abbruch);
        return Schritte(personId, "Die Kontaktdaten sind geändert.", "kontakt");
    }

    /// <summary>Wechsel der Abteilungen und Gruppen ab einem Tag; die Mitgliedschaft im Verein bleibt davon unberührt.</summary>
    /// <param name="einheiten">Wo die Person ab dann dabei ist. Zu einer Gruppe gehört immer auch ihre Abteilung.</param>
    public async Task<NaechsteSchritte> AbteilungenAendernAsync(Guid personId, IReadOnlyCollection<Guid> einheiten, DateOnly ab, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(einheiten);
        (await mitglieder.DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var alle = await db.Gueltig<Einheitsangaben>(ab).ToDictionaryAsync(e => e.EinheitId, abbruch);
        static bool Waehlbar(Einheitsangaben? e) => e?.Art is Einheitsart.Abteilung or Einheitsart.Gruppe;
        if (einheiten.Any(e => !Waehlbar(alle.GetValueOrDefault(e))))
        {
            throw new FachlicherFehler("EINHEIT_UNGUELTIG", "Bitte nur Abteilungen und Gruppen wählen, die es an diesem Tag gibt.");
        }

        var ziel = einheiten.ToHashSet();
        foreach (var start in einheiten)
        {
            for (var e = alle[start].UebergeordneteEinheitId; e is { } id && Waehlbar(alle.GetValueOrDefault(id)); e = alle[id].UebergeordneteEinheitId)
            {
                ziel.Add(id);
            }
        }

        var versionen = (await db.Q<Mitgliedschaft>().Where(m => m.PersonId == personId && m.ErsetztDurchId == null).ToListAsync(abbruch)).ToLookup(m => m.EinheitId);
        var imVerein = versionen.SelectMany(g => g).FirstOrDefault(m => alle.GetValueOrDefault(m.EinheitId)?.Art == Einheitsart.Verein && m.GiltAm(ab))
                       ?? throw new FachlicherFehler("KEINE_MITGLIEDSCHAFT", $"Am {ab:dd.MM.yyyy} ist diese Person nicht Mitglied im Verein.");
        var jetzt = versionen.Where(g => Waehlbar(alle.GetValueOrDefault(g.Key)) && g.Any(m => m.GueltigBis is null || m.GueltigBis > ab)).Select(g => g.Key).ToHashSet();
        var (dazu, weg) = (ziel.Where(z => !versionen[z].Any(m => m.GiltAm(ab))).ToList(), jetzt.Except(ziel).ToList());
        if (dazu.Count + weg.Count == 0)
        {
            return Schritte(personId, "Es hat sich nichts geändert.", "mitgliedschaften");
        }

        var vorgang = db.NeuerVorgang("Abteilungen geändert", ausfuehrung, zeit);
        foreach (var e in weg)
        {
            db.Anwenden(Zeitachse.Setzen(versionen[e], null, ab, null, vorgang, Erfassungsart.AenderungAbDatum));
        }

        foreach (var e in dazu)
        {
            // Ein schon erfasster Austritt gilt auch für die neue Abteilung.
            db.Anwenden(Zeitachse.Setzen(versionen[e], new Mitgliedschaft { PersonId = personId, EinheitId = e, Status = imVerein.Status }, ab, imVerein.GueltigBis, vorgang,
                versionen[e].Any() ? Erfassungsart.AenderungAbDatum : Erfassungsart.Ersterfassung));
        }

        await db.SaveChangesAsync(abbruch);
        string Namen(List<Guid> liste) => string.Join(", ", liste.Select(e => alle[e].Name).Order(StringComparer.CurrentCulture));
        return Schritte(personId, $"Ab {ab:dd.MM.yyyy}:{(dazu.Count > 0 ? $" neu in {Namen(dazu)}." : "")}{(weg.Count > 0 ? $" Nicht mehr in {Namen(weg)}." : "")} Der nächste Beitragslauf rechnet damit.", "mitgliedschaften");
    }

    /// <summary>Wer in diesem Jahr rund ist; gezählt wird die letzte ununterbrochene Mitgliedschaft im Verein.</summary>
    public async Task<IReadOnlyList<Jubilaeum>> JubilaeenAsync(int jahr, CancellationToken abbruch = default)
    {
        (await mitglieder.DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var verein = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art == Einheitsart.Verein).Select(e => e.EinheitId).FirstAsync(abbruch);
        var zeitraeume = await db.Q<Mitgliedschaft>().AsNoTracking().Where(m => m.EinheitId == verein && m.ErsetztDurchId == null).ToListAsync(abbruch);
        var liste = new List<Jubilaeum>();
        foreach (var g in zeitraeume.GroupBy(m => m.PersonId))
        {
            var folge = g.OrderByDescending(m => m.GueltigVon).ToList();
            var eintritt = folge[0].GueltigVon;
            foreach (var m in folge.Skip(1))
            {
                if (m.GueltigBis != eintritt)
                {
                    break;   // Lücke: zählt neu
                }

                eintritt = m.GueltigVon;
            }

            var jahre = jahr - eintritt.Year;
            if (Jubilaeumsjahre.Contains(jahre) && folge[0].GiltAm(eintritt.AddYears(jahre)))
            {
                liste.Add(new(g.Key, string.Empty, jahre, eintritt, eintritt.AddYears(jahre), folge[0].Status == Mitgliedsstatus.Ehrenmitglied));
            }
        }

        var personen = liste.Select(j => j.PersonId).ToList();
        var namen = (await db.Gueltig<Personenname>(Heute).Where(n => personen.Contains(n.PersonId)).ToListAsync(abbruch)).ToDictionary(n => n.PersonId, n => n.Anzeigename);
        return liste.Select(j => j with { Name = namen.GetValueOrDefault(j.PersonId, "?") }).OrderByDescending(j => j.Jahre).ThenBy(j => j.Am).ThenBy(j => j.Name, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>Haushalt der Person, bei mehreren die Hauptwohnung.</summary>
    private async Task<Guid?> HaushaltAsync(Guid personId, DateOnly tag, CancellationToken abbruch) =>
        await db.Gueltig<Haushaltsmitgliedschaft>(tag).Where(h => h.PersonId == personId).OrderByDescending(h => h.Hauptwohnung).Select(h => (Guid?)h.HaushaltId).FirstOrDefaultAsync(abbruch);

    private async Task<Personenname> NameAsync(Guid personId, CancellationToken abbruch) =>
        await db.Gueltig<Personenname>(Heute).FirstOrDefaultAsync(n => n.PersonId == personId, abbruch) ?? throw new FachlicherFehler("PERSON_UNBEKANNT", "Diese Person gibt es nicht.");

    private static string? Leer(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static NaechsteSchritte Schritte(Guid personId, string meldung, string anker) => NaechsteSchritte.Mit(meldung, new Folgeschritt("Akte öffnen", $"/personen/{personId}#{anker}", true));
}
