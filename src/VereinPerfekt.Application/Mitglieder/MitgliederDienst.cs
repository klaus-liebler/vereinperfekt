using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Mitglieder;

/// <summary>
/// Mitglieder und Personen (Modul 2): Liste zum Stichtag, Akte mit allen Rollen und Familie, Aufnahme, Namensänderung ab Datum bzw. Korrektur,
/// Austritt. Rechte prüft der Dienst selbst (Regel aus VhsPerfekt); die Oberfläche zeigt nur die <see cref="Freigabe"/>.
/// </summary>
public sealed class MitgliederDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, Postausgang postausgang)
{
    private static readonly Rolle[] VerwaltendeRollen = [Rolle.Vorstand, Rolle.Geschaeftsfuehrung, Rolle.Systemverwaltung];

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    /// <summary>Lesen: jede Person mit einer Funktion im Verein (Vorstand, Abteilungsleitung, Übungsleitung …).</summary>
    public async Task<Freigabe> DarfLesenAsync(CancellationToken abbruch = default) =>
        await RollenAsync(abbruch) is { Count: > 0 }
            ? Freigabe.Ja
            : Freigabe.Nein("KEINE_FUNKTION", "Die Mitgliederliste sehen nur Personen mit einer Funktion im Verein.", "Vorstand, Geschäftsführung, Abteilungs- und Übungsleitung");

    /// <summary>Schreiben: Vorstand, Geschäftsführung, Systemverwaltung.</summary>
    public async Task<Freigabe> DarfVerwaltenAsync(CancellationToken abbruch = default) =>
        (await RollenAsync(abbruch)).Any(VerwaltendeRollen.Contains)
            ? Freigabe.Ja
            : Freigabe.Nein("NICHT_VERWALTEND", "Mitglieder aufnehmen und ändern darf nur, wer den Verein verwaltet.", "Vorstand, Geschäftsführung");

    private async Task<List<Rolle>> RollenAsync(CancellationToken abbruch)
    {
        if (ausfuehrung.PersonId is not { } person)
        {
            return [];
        }

        return await db.Gueltig<Funktion>(Heute).Where(f => f.PersonId == person).Select(f => f.Rolle).ToListAsync(abbruch);
    }

    /// <summary>Einheiten (Verein, Abteilungen, Gruppen) zum Stichtag, für Filter und Aufnahme.</summary>
    public async Task<IReadOnlyList<Einheitsangaben>> EinheitenAsync(DateOnly stichtag, CancellationToken abbruch = default) =>
        await db.Gueltig<Einheitsangaben>(stichtag).OrderBy(e => e.Art).ThenBy(e => e.Name).ToListAsync(abbruch);

    /// <summary>Mitgliederliste zum Stichtag (FA-202), auf Wunsch nur eine Einheit; Suche und Filter übernimmt die Tabelle (Q-33).</summary>
    public async Task<IReadOnlyList<MitgliedZeile>> ListeAsync(DateOnly stichtag, Guid? einheitId = null, CancellationToken abbruch = default)
    {
        (await DarfLesenAsync(abbruch)).Sicherstellen();
        var mitgliedschaften = await db.Gueltig<Mitgliedschaft>(stichtag)
            .Where(m => einheitId == null || m.EinheitId == einheitId).ToListAsync(abbruch);
        var personen = mitgliedschaften.Select(m => m.PersonId).ToHashSet();
        if (einheitId is not null)
        {
            mitgliedschaften = await db.Gueltig<Mitgliedschaft>(stichtag).Where(m => personen.Contains(m.PersonId)).ToListAsync(abbruch);
        }

        var namen = await db.Gueltig<Personenname>(stichtag).Where(n => personen.Contains(n.PersonId)).ToDictionaryAsync(n => n.PersonId, abbruch);
        var kerne = await db.Gueltig<Personenkern>(stichtag).Where(k => personen.Contains(k.PersonId)).ToDictionaryAsync(k => k.PersonId, abbruch);
        var nummern = await db.Q<Mitgliedsnummer>().Where(n => personen.Contains(n.PersonId)).ToDictionaryAsync(n => n.PersonId, n => n.Nummer, abbruch);
        var einheiten = await db.Gueltig<Einheitsangaben>(stichtag).ToDictionaryAsync(e => e.EinheitId, abbruch);
        var eintritte = (await db.Q<Mitgliedschaft>().Where(m => m.ErsetztDurchId == null && m.GueltigVon <= stichtag).ToListAsync(abbruch)).ToLookup(m => m.PersonId);
        var funktionen = await db.Gueltig<Funktion>(stichtag).Where(f => personen.Contains(f.PersonId)).ToListAsync(abbruch);

        var zeilen = personen.Select(p =>
        {
            var name = namen.GetValueOrDefault(p);
            var kern = kerne.GetValueOrDefault(p);
            var imVerein = mitgliedschaften.Where(m => m.PersonId == p).OrderBy(m => einheiten.GetValueOrDefault(m.EinheitId)?.Art == Einheitsart.Verein ? 0 : 1).First();
            return new MitgliedZeile(p, nummern.TryGetValue(p, out var nr) ? nr : null, name?.Sortiername ?? "(ohne Namen)",
                name?.Anzeigename ?? "(ohne Namen)", kern?.Geburtsdatum, kern is null ? null : Lebensalter.Alter(kern.Geburtsdatum, stichtag),
                mitgliedschaften.Where(m => m.PersonId == p && einheiten.ContainsKey(m.EinheitId) && einheiten[m.EinheitId].Art != Einheitsart.Verein)
                    .Select(m => einheiten[m.EinheitId].Name).Order(StringComparer.CurrentCulture).ToList(),
                funktionen.Where(f => f.PersonId == p).Select(f => Anzeige.Text(f.Rolle)).Distinct().ToList(),
                Anzeige.Text(imVerein.Status), Seit(p, imVerein.EinheitId));
        });

        return zeilen.OrderBy(z => Suchtext.Normalisieren(z.Sortiername), StringComparer.Ordinal).ToList();

        // Zeiträume, die nahtlos aneinander schließen, sind eine Mitgliedschaft
        DateOnly Seit(Guid person, Guid einheit)
        {
            var seit = stichtag;
            foreach (var m in eintritte[person].Where(m => m.EinheitId == einheit).OrderByDescending(m => m.GueltigVon).SkipWhile(m => !m.GiltAm(stichtag)))
            {
                if (m.GueltigBis is { } bis && bis < seit)
                {
                    break;
                }

                seit = m.GueltigVon;
            }

            return seit;
        }
    }

    /// <summary>Akte einer Person zum Stichtag mit allen Rollen, Familie und Datenhistorie.</summary>
    public async Task<Personenakte?> AkteAsync(Guid personId, DateOnly stichtag, CancellationToken abbruch = default)
    {
        (await DarfLesenAsync(abbruch)).Sicherstellen();
        if (!await db.Q<Person>().AnyAsync(p => p.Id == personId, abbruch))
        {
            return null;
        }

        var name = await db.Gueltig<Personenname>(stichtag).FirstOrDefaultAsync(n => n.PersonId == personId, abbruch);
        var kern = await db.Gueltig<Personenkern>(stichtag).FirstOrDefaultAsync(k => k.PersonId == personId, abbruch);
        var nummer = await db.Q<Mitgliedsnummer>().Where(n => n.PersonId == personId).Select(n => (int?)n.Nummer).FirstOrDefaultAsync(abbruch);
        var kontakte = await db.Gueltig<Kontaktweg>(stichtag).Where(k => k.PersonId == personId).OrderBy(k => k.Art).ThenBy(k => k.Reihenfolge)
            .ToListAsync(abbruch);
        var einheiten = await db.Gueltig<Einheitsangaben>(stichtag).ToDictionaryAsync(e => e.EinheitId, abbruch);

        var mitgliedschaften = (await db.Q<Mitgliedschaft>().Where(m => m.PersonId == personId && m.ErsetztDurchId == null).ToListAsync(abbruch))
            .Where(m => einheiten.ContainsKey(m.EinheitId))
            .OrderBy(m => einheiten[m.EinheitId].Art).ThenBy(m => m.GueltigVon)
            .Select(m => new AkteMitgliedschaft(m.EinheitId, einheiten[m.EinheitId].Name, einheiten[m.EinheitId].Art, m.Status, m.GueltigVon, m.GueltigBis))
            .ToList();
        var funktionen = (await db.Q<Funktion>().Where(f => f.PersonId == personId && f.ErsetztDurchId == null).ToListAsync(abbruch))
            .Select(f => new AkteFunktion(einheiten.TryGetValue(f.EinheitId, out var e) ? e.Name : "?", f.Rolle, f.GueltigVon, f.GueltigBis))
            .OrderBy(f => f.Von).ToList();

        return new Personenakte(personId, stichtag, nummer, name, kern, kern is null ? null : Lebensalter.Alter(kern.Geburtsdatum, stichtag),
            kontakte, mitgliedschaften, funktionen, await FamilieAsync(personId, stichtag, abbruch), await HistorieAsync(personId, abbruch),
            (await Briefe.AnschriftenAsync(db, stichtag, [personId], abbruch)).GetValueOrDefault(personId));
    }

    private async Task<List<AkteBeziehung>> FamilieAsync(Guid personId, DateOnly stichtag, CancellationToken abbruch)
    {
        var vertretungen = await Familienrechte.VertretungenAsync(db, stichtag, s => s.KindId == personId || s.PersonId == personId, abbruch);
        var beteiligte = vertretungen.SelectMany(v => new[] { v.KindId, v.PersonId }).Distinct().ToList();
        var namen = await db.Gueltig<Personenname>(stichtag).Where(n => beteiligte.Contains(n.PersonId)).ToDictionaryAsync(n => n.PersonId, abbruch);

        var familie = new List<AkteBeziehung>();
        foreach (var v in vertretungen)
        {
            var istKind = v.KindId == personId;
            var andere = istKind ? v.PersonId : v.KindId;
            var beschreibung = istKind ? $"{Anzeige.Text(v.Art)} (sorgt für diese Person)" : $"Kind ({Anzeige.Text(v.Art)})";
            familie.Add(new AkteBeziehung(andere, namen.TryGetValue(andere, out var n) ? n.Anzeigename : "?", beschreibung, v.Befugnisse));
        }

        var bezug = await db.Gueltig<Bezugsperson>(stichtag).Where(x => x.KindId == personId || x.PersonId == personId).ToListAsync(abbruch);
        var bezugIds = bezug.SelectMany(x => new[] { x.KindId, x.PersonId }).Except(namen.Keys).ToList();
        foreach (var n in await db.Gueltig<Personenname>(stichtag).Where(n => bezugIds.Contains(n.PersonId)).ToListAsync(abbruch))
        {
            namen[n.PersonId] = n;
        }

        foreach (var x in bezug)
        {
            var andere = x.KindId == personId ? x.PersonId : x.KindId;
            var text = x.KindId == personId ? Anzeige.Text(x.Funktion) : $"{Anzeige.Text(x.Funktion)} für";
            familie.Add(new AkteBeziehung(andere, namen.TryGetValue(andere, out var n) ? n.Anzeigename : "?", text, []));
        }

        return familie;
    }

    private async Task<List<Historienzeile>> HistorieAsync(Guid personId, CancellationToken abbruch)
    {
        var zeilen = new List<Historienzeile>();
        foreach (var n in await db.Q<Personenname>().Include(v => v.ErfasstDurch).Where(v => v.PersonId == personId).ToListAsync(abbruch))
        {
            zeilen.Add(Zeile("Name", $"{n.Vorname} {n.Nachname}", n));
        }

        foreach (var k in await db.Q<Personenkern>().Include(v => v.ErfasstDurch).Where(v => v.PersonId == personId).ToListAsync(abbruch))
        {
            zeilen.Add(Zeile("Geburtsdatum, Geschlecht", $"{k.Geburtsdatum:dd.MM.yyyy}, {Anzeige.Text(k.Geschlecht)}", k));
        }

        foreach (var m in await db.Q<Mitgliedschaft>().Include(v => v.ErfasstDurch).Where(v => v.PersonId == personId).ToListAsync(abbruch))
        {
            var einheit = await db.Q<Einheitsangaben>().Where(e => e.EinheitId == m.EinheitId && e.ErsetztDurchId == null)
                .Select(e => e.Name).FirstOrDefaultAsync(abbruch);
            zeilen.Add(Zeile("Mitgliedschaft", $"{einheit}: {Anzeige.Text(m.Status)}", m));
        }

        foreach (var k in await db.Q<Kontaktweg>().Include(v => v.ErfasstDurch).Where(v => v.PersonId == personId).ToListAsync(abbruch))
        {
            zeilen.Add(Zeile(Anzeige.Text(k.Art), k.Wert, k));
        }

        var wohnzeiten = await db.Q<Haushaltsmitgliedschaft>().Include(v => v.ErfasstDurch).Where(h => h.PersonId == personId).ToListAsync(abbruch);
        var haushalte = wohnzeiten.Select(h => h.HaushaltId).Distinct().ToList();
        var bezeichnungen = await db.Q<Haushalt>().Where(h => haushalte.Contains(h.Id)).ToDictionaryAsync(h => h.Id, h => h.Bezeichnung, abbruch);
        foreach (var h in wohnzeiten)
        {
            zeilen.Add(Zeile("Haushalt", $"{bezeichnungen[h.HaushaltId]}{(h.Hauptwohnung ? "" : " (zweites Zuhause)")}", h));
        }

        var aktuell = wohnzeiten.Where(h => h.IstAktuell).ToList();
        foreach (var a in (await db.Q<Anschrift>().Include(v => v.ErfasstDurch).Where(v => haushalte.Contains(v.HaushaltId)).ToListAsync(abbruch)).Where(v => v.Galt(aktuell)))
        {
            zeilen.Add(Zeile("Anschrift des Haushalts", a.Einzeilig, a));
        }

        return zeilen.OrderByDescending(z => z.Erfasst).ThenBy(z => z.Angabe, StringComparer.Ordinal).ToList();

        static Historienzeile Zeile(string angabe, string wert, BitemporaleVersion v) =>
            new(angabe, wert, v.GueltigVon, v.GueltigBis, v.ErfasstDurch.Zeitpunkt, v.ErfasstDurch.Art, v.Erfassungsart, v.ErfasstDurch.Grund,
                v.ErsetztDurchId is not null, v.ErfasstDurchId);
    }

    /// <summary>Nimmt ein Mitglied auf (UC-202): Person, Name, Kern, Mitgliedsnummer, Mitgliedschaft im Verein und in Abteilungen.</summary>
    /// <summary>Vorhandene Person, die gemeint sein könnte, auch bei Tippfehlern oder neuem Nachnamen; verhindert doppelte Akten.</summary>
    public async Task<Versammlungen.Personenwahl?> VielleichtSchonDaAsync(string vorname, string nachname, DateOnly? geburtsdatum, CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var bestand = await Bestand.LadenAsync(db, Heute, abbruch);
        return bestand.Index.Bester(new(vorname, nachname, geburtsdatum)) is { } t ? new(t.Wert, bestand.Personen[t.Wert].Anzeige) : null;
    }

    public async Task<(Guid PersonId, NaechsteSchritte Schritte)> AufnehmenAsync(Aufnahme a, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(a);
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        if (string.IsNullOrWhiteSpace(a.Vorname) || string.IsNullOrWhiteSpace(a.Nachname))
        {
            throw new FachlicherFehler("NAME_FEHLT", "Vor- und Nachname sind Pflicht.");
        }

        if (a.Geburtsdatum > a.Eintritt)
        {
            throw new FachlicherFehler("GEBURT_NACH_EINTRITT", "Das Geburtsdatum liegt nach dem Eintritt.");
        }

        var (verein, vereinsname) = await VereinAsync(a.Eintritt, abbruch);
        // Fortlaufende Mitgliedsnummer: gleichzeitige Aufnahmen warten aufeinander (läuft ggf. in der Transaktion des Aufrufers mit).
        var eigeneTransaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await using var transaktion = eigeneTransaktion;
        await db.SperrenAsync("Mitgliedsnummer", abbruch);
        var vorgang = Vorgang.Neu("Mitglied aufgenommen", zeit.GetUtcNow(), ausfuehrung.Kanal, ausfuehrung.PersonId);
        db.Add(vorgang);
        var person = a.PersonId ?? Ids.Neu();
        if (a.PersonId is null)
        {
            db.Add(new Person { Id = person });
            db.Add(Zeitachse.Erfassen(new Personenname { PersonId = person, Vorname = a.Vorname.Trim(), Nachname = a.Nachname.Trim() }, a.Eintritt, null, vorgang));
        }
        else if (!await db.Q<Person>().AnyAsync(p => p.Id == person, abbruch))
        {
            throw new FachlicherFehler("PERSON_UNBEKANNT", "Diese Person gibt es nicht.");
        }

        var kerne = await db.Q<Personenkern>().Where(k => k.PersonId == person && k.ErsetztDurchId == null).ToListAsync(abbruch);
        if (kerne.Count == 0)
        {
            db.Add(Zeitachse.Erfassen(new Personenkern { PersonId = person, Geburtsdatum = a.Geburtsdatum, Geschlecht = a.Geschlecht }, a.Eintritt, null, vorgang));
        }
        else if (kerne.Find(k => k.GiltAm(a.Eintritt)) is { } kern && kern.Geschlecht == Geschlecht.OhneAngabe && a.Geschlecht != Geschlecht.OhneAngabe)
        {
            // Das Kind stand bisher ohne Geschlecht da; das war kein anderes, nur nicht erfasst.
            db.Anwenden(Zeitachse.Setzen(kerne, new Personenkern { PersonId = person, Geburtsdatum = kern.Geburtsdatum, Geschlecht = a.Geschlecht }, a.Eintritt, null, vorgang, Erfassungsart.AenderungAbDatum));
        }

        var bisherige = await db.Q<Mitgliedschaft>().Where(m => m.PersonId == person && m.ErsetztDurchId == null).ToListAsync(abbruch);
        if (bisherige.Exists(m => m.EinheitId == verein && (m.GueltigBis is null || m.GueltigBis > a.Eintritt)))
        {
            throw new FachlicherFehler("SCHON_MITGLIED", $"{a.Vorname} {a.Nachname} ist am {a.Eintritt:dd.MM.yyyy} schon Mitglied.", abhilfe: new("Akte öffnen", $"personen/{person}"));
        }

        // Wer wiederkommt, behält die Nummer.
        var alteNummer = await db.Q<Mitgliedsnummer>().Where(n => n.PersonId == person).Select(n => (int?)n.Nummer).FirstOrDefaultAsync(abbruch);
        var nummer = alteNummer ?? (await db.Q<Mitgliedsnummer>().MaxAsync(n => (int?)n.Nummer, abbruch) ?? 1000) + 1;
        await WohnenAsync(a, person, vorgang, abbruch);
        var begruessung = false;
        if (!string.IsNullOrWhiteSpace(a.Mail))
        {
            var mail = a.Mail.Trim();
            if (!await db.Q<Kontaktweg>().AnyAsync(k => k.PersonId == person && k.Art == Kontaktart.Mail && k.ErsetztDurchId == null && (k.GueltigBis == null || k.GueltigBis > a.Eintritt), abbruch))
            {
                db.Add(Zeitachse.Erfassen(new Kontaktweg { PersonId = person, Art = Kontaktart.Mail, Wert = mail }, a.Eintritt, null, vorgang));
            }

            // Begrüßung über den Postausgang (UC-202), in derselben Transaktion wie die Aufnahme
            postausgang.Einstellen(vorgang, person, Zustellweg.Mail, mail, $"Willkommen beim {vereinsname}",
                $"Hallo {a.Vorname.Trim()},\n\nschön, dass du dabei bist! Deine Mitgliedsnummer ist {nummer}, Mitglied seit {a.Eintritt:dd.MM.yyyy}.\n\n" +
                $"Viele Grüße\n{vereinsname}", "Begrüßung");
            begruessung = true;
        }

        if (alteNummer is null)
        {
            db.Add(new Mitgliedsnummer { PersonId = person, Nummer = nummer });
        }

        foreach (var einheit in a.Abteilungen.Prepend(verein).Distinct())
        {
            var fruehere = bisherige.Where(m => m.EinheitId == einheit).ToList();
            db.Anwenden(Zeitachse.Setzen(fruehere, new Mitgliedschaft { PersonId = person, EinheitId = einheit, Status = a.Status }, a.Eintritt, null, vorgang,
                fruehere.Count == 0 ? Erfassungsart.Ersterfassung : Erfassungsart.AenderungAbDatum));
        }

        await db.SaveChangesAsync(abbruch);
        if (eigeneTransaktion is not null)
        {
            await eigeneTransaktion.CommitAsync(abbruch);
        }

        return (person, NaechsteSchritte.Mit(
            $"{a.Vorname} {a.Nachname} ist Mitglied Nr. {nummer}." + (begruessung ? " Die Begrüßungsmail liegt im Postausgang." : " Ohne Mailadresse gibt es keine Begrüßungsmail."),
            new Folgeschritt("Akte öffnen", $"personen/{person}", true),
            new Folgeschritt("Partner/in oder Kind in die Familie aufnehmen", $"personen/{person}#haushalt"),
            new Folgeschritt("Weiteres Mitglied aufnehmen", "mitglieder/aufnehmen")));
    }

    private async Task WohnenAsync(Aufnahme a, Guid person, Vorgang vorgang, CancellationToken abbruch)
    {
        ArgumentNullException.ThrowIfNull(a.Wohnen);
        if (a.Wohnen.Art == Wohnangabe.WieBisher && await Haushalte.AmTagAsync(db, person, a.Eintritt, abbruch) is null)
        {
            throw new FachlicherFehler("ANSCHRIFT_FEHLT", "Für diese Person ist noch kein Haushalt eingetragen. Bitte Haushalt oder Anschrift angeben oder „Anschrift unbekannt“ wählen.");
        }

        if (a.Wohnen.Art is Wohnangabe.WieBisher or Wohnangabe.Unbekannt)
        {
            return;
        }

        var bewohner = a.Wohnen.Art == Wohnangabe.Eigener ? [] : await db.Q<Haushaltsmitgliedschaft>().Where(h => h.HaushaltId == a.Wohnen.HaushaltId && h.ErsetztDurchId == null && (h.GueltigBis == null || h.GueltigBis > a.Eintritt))
            .Select(h => h.PersonId).Distinct().ToListAsync(abbruch);
        if (a.Wohnen.Art == Wohnangabe.Haushalt && bewohner.Count == 0)
        {
            throw new FachlicherFehler("HAUSHALT_UNBEKANNT", "In diesem Haushalt lebt am Eintrittstag niemand. Bitte neu auswählen.");
        }

        if (a.PersonId is not null && (await Haushalte.SperrenAsync(db, [person], bewohner, a.Eintritt, abbruch)).Count > 0)
        {
            throw new FachlicherFehler("SPERRE_BESTAETIGEN", "Zwischen dieser Person und jemandem in diesem Haushalt ist eine Sperre eingetragen. Bitte zuerst in der Akte unter „Haushalt“ mit Bestätigung und Grund aufnehmen.",
                abhilfe: new("Akte öffnen", $"personen/{person}#haushalt"));
        }

        var haushalt = a.Wohnen.Art == Wohnangabe.Haushalt ? a.Wohnen.HaushaltId : Haushalte.Anlegen(db, a.Nachname, Haushalte.Geprueft(a.Wohnen.Anschrift!), a.Eintritt, vorgang);
        await Haushalte.EinziehenAsync(db, person, haushalt, Lebensalter.Volljaehrig(a.Geburtsdatum, a.Eintritt) ? Haushaltsrolle.Erwachsen : Haushaltsrolle.Kind, Wohnart.NurHier, a.Eintritt, Guid.Empty, vorgang, abbruch);
    }

    /// <summary>
    /// Ändert den Namen ab einem Datum (z. B. Heirat) oder korrigiert ihn („war schon immer so“, mit Grund) – FA-201.
    /// </summary>
    public async Task<NaechsteSchritte> NameAendernAsync(Guid personId, string vorname, string nachname, DateOnly ab, Erfassungsart art,
        string? grund, CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        if (art is not (Erfassungsart.AenderungAbDatum or Erfassungsart.Korrektur))
        {
            throw new FachlicherFehler("ART_UNGUELTIG", "Erlaubt sind „Änderung ab Datum“ und „Korrektur“.");
        }

        var versionen = await db.Q<Personenname>().Where(n => n.PersonId == personId && n.ErsetztDurchId == null).ToListAsync(abbruch);
        if (versionen.Count == 0)
        {
            throw new FachlicherFehler("PERSON_UNBEKANNT", "Zu dieser Person gibt es keinen Namen.");
        }

        var vorgang = Vorgang.Neu(art == Erfassungsart.Korrektur ? "Name korrigiert" : "Name geändert", zeit.GetUtcNow(), ausfuehrung.Kanal,
            ausfuehrung.PersonId, string.IsNullOrWhiteSpace(grund) ? null : grund.Trim());
        // Korrektur gilt für den ganzen bisherigen Zeitraum, Änderung ab dem Datum bis offen.
        var von = art == Erfassungsart.Korrektur ? versionen.Min(v => v.GueltigVon) : ab;
        var alt = versionen.Find(v => v.GiltAm(von)) ?? versionen.MinBy(v => v.GueltigVon)!;
        var aenderung = Zeitachse.Setzen(versionen, new Personenname { PersonId = personId, Vorname = vorname.Trim(), Rufname = alt.Vorname == vorname.Trim() ? alt.Rufname : null, Nachname = nachname.Trim(), Geburtsname = alt.Geburtsname },
            von, null, vorgang, art);
        db.Add(vorgang);
        db.Anwenden(aenderung);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit(art == Erfassungsart.Korrektur ? "Name korrigiert." : $"Name gilt ab {ab:dd.MM.yyyy}.",
            new Folgeschritt("Datenhistorie ansehen", $"personen/{personId}#historie", true));
    }

    /// <summary>
    /// Geburtsdatum und Geschlecht (Fahrplan „Kleineres“): Das Geburtsdatum lässt sich nur korrigieren, das Geschlecht auch ab einem Datum ändern
    /// (z. B. Änderung des Geschlechtseintrags). Ein Geburtsdatum nach dem Beginn einer Sorgebeziehung oder Mitgliedschaft passt nicht.
    /// </summary>
    public async Task<NaechsteSchritte> KernAendernAsync(Guid personId, DateOnly geburtsdatum, Geschlecht geschlecht, DateOnly ab, Erfassungsart art, string? grund,
        CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        if (art is not (Erfassungsart.AenderungAbDatum or Erfassungsart.Korrektur))
        {
            throw new FachlicherFehler("ART_UNGUELTIG", "Erlaubt sind „Änderung ab Datum“ und „Korrektur“.");
        }

        if (art == Erfassungsart.Korrektur && string.IsNullOrWhiteSpace(grund))
        {
            throw new FachlicherFehler("GRUND_FEHLT", "Eine Korrektur braucht einen Grund.");
        }

        if (geburtsdatum >= Heute || !Enum.IsDefined(geschlecht))
        {
            throw new FachlicherFehler("ANGABE_UNGUELTIG", "Bitte ein Geburtsdatum in der Vergangenheit und ein Geschlecht aus der Liste angeben.");
        }

        var versionen = await db.Q<Personenkern>().Where(k => k.PersonId == personId && k.ErsetztDurchId == null).ToListAsync(abbruch);
        var bisher = versionen.FirstOrDefault(k => k.GiltAm(art == Erfassungsart.Korrektur ? Heute : ab)) ?? versionen.MaxBy(k => k.GueltigVon);
        if (bisher is not null && art == Erfassungsart.AenderungAbDatum && bisher.Geburtsdatum != geburtsdatum)
        {
            throw new FachlicherFehler("GEBURT_NUR_KORREKTUR", "Das Geburtsdatum ändert sich nicht ab einem Tag; bitte „Korrektur“ wählen.");
        }

        if (bisher is not null && bisher.Geburtsdatum == geburtsdatum && bisher.Geschlecht == geschlecht)
        {
            return NaechsteSchritte.Mit("Es hat sich nichts geändert.");
        }

        var sorgeAb = await (from v in db.Q<Domain.Personen.Sorgebeziehungsversion>()
                             join s in db.Q<Domain.Personen.Sorgebeziehung>() on v.SorgebeziehungId equals s.Id
                             where s.KindId == personId && v.ErsetztDurchId == null
                             select (DateOnly?)v.GueltigVon).MinAsync(abbruch);
        if (sorgeAb is { } s0 && s0 < geburtsdatum)
        {
            throw new FachlicherFehler("SORGE_VOR_GEBURT", $"Die Sorgebeziehung beginnt am {s0:dd.MM.yyyy}, also vor diesem Geburtsdatum. Bitte zuerst die Familie prüfen.");
        }

        var vorgang = db.NeuerVorgang(art == Erfassungsart.Korrektur ? "Geburtsdatum oder Geschlecht korrigiert" : "Geschlecht geändert", ausfuehrung, zeit,
            string.IsNullOrWhiteSpace(grund) ? null : grund.Trim());
        // Korrektur: vom Geburtstag an, wie es schon immer war. Änderung: ab dem Tag.
        var von = art == Erfassungsart.Korrektur ? new[] { geburtsdatum }.Concat(versionen.Select(v => v.GueltigVon)).Min() : ab;
        db.Anwenden(Zeitachse.Setzen(versionen, new Personenkern { PersonId = personId, Geburtsdatum = geburtsdatum, Geschlecht = geschlecht }, von, null, vorgang, art));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit(art == Erfassungsart.Korrektur ? "Geburtsdatum und Geschlecht korrigiert." : $"Geschlecht gilt ab {ab:dd.MM.yyyy}.",
            new Folgeschritt("Datenhistorie ansehen", $"personen/{personId}#historie", true));
    }

    /// <summary>Status der Mitgliedschaft (aktiv, passiv, ruhend …) ab einem Tag, im Verein und auf Wunsch in allen Abteilungen.</summary>
    public async Task<NaechsteSchritte> StatusAendernAsync(Guid personId, Mitgliedsstatus status, DateOnly ab, bool ueberall, CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        if (!Enum.IsDefined(status))
        {
            throw new FachlicherFehler("STATUS_UNGUELTIG", "Bitte einen Status aus der Liste wählen.");
        }

        var (verein, _) = await VereinAsync(ab, abbruch);
        var alle = await db.Q<Mitgliedschaft>().Where(m => m.PersonId == personId && m.ErsetztDurchId == null && (ueberall || m.EinheitId == verein)).ToListAsync(abbruch);
        var betroffen = alle.GroupBy(m => m.EinheitId).Where(g => g.Any(m => m.GiltAm(ab) && m.Status != status)).ToList();
        if (betroffen.Count == 0)
        {
            throw new FachlicherFehler(alle.Any(m => m.GiltAm(ab)) ? "UNVERAENDERT" : "KEINE_MITGLIEDSCHAFT",
                alle.Any(m => m.GiltAm(ab)) ? "Der Status ist schon so." : $"Am {ab:dd.MM.yyyy} besteht keine Mitgliedschaft.");
        }

        var vorgang = db.NeuerVorgang("Mitgliedsstatus geändert", ausfuehrung, zeit, Anzeige.Text(status));
        foreach (var g in betroffen)
        {
            // bis zum geplanten Ende (Austritt) bleibt es dabei
            var bis = g.Where(m => m.GiltAm(ab)).Select(m => m.GueltigBis).Single();
            db.Anwenden(Zeitachse.Setzen(g, new Mitgliedschaft { PersonId = personId, EinheitId = g.Key, Status = status }, ab, bis, vorgang, Erfassungsart.AenderungAbDatum));
        }

        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Status ab {ab:dd.MM.yyyy}: {Anzeige.Text(status)} ({betroffen.Count} {(betroffen.Count == 1 ? "Mitgliedschaft" : "Mitgliedschaften")}). Beiträge rechnen ab dann danach.");
    }

    /// <summary>Der letzte Austritt der Person, der sich noch zurücknehmen lässt (über das Änderungsprotokoll).</summary>
    public async Task<Guid?> LetzterAustrittAsync(Guid personId, CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var vorgaenge = db.Q<Mitgliedschaft>().Where(m => m.PersonId == personId).Select(m => m.ErfasstDurchId);
        return await db.Q<Vorgang>().Where(v => v.Art == "Austritt" && vorgaenge.Contains(v.Id) && !db.Q<Vorgang>().Any(z => z.NimmtZurueckId == v.Id))
            .OrderByDescending(v => v.Zeitpunkt).Select(v => (Guid?)v.Id).FirstOrDefaultAsync(abbruch);
    }

    /// <summary>Austritt zum Datum (UC-204): beendet alle laufenden Mitgliedschaften; Funktionen bleiben und werden als Folgeschritt angeboten.</summary>
    public async Task<NaechsteSchritte> AustretenAsync(Guid personId, DateOnly zum, string? grund, CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var laufend = await db.Q<Mitgliedschaft>()
            .Where(m => m.PersonId == personId && m.ErsetztDurchId == null && (m.GueltigBis == null || m.GueltigBis > zum)).ToListAsync(abbruch);
        if (laufend.Count == 0)
        {
            throw new FachlicherFehler("KEINE_MITGLIEDSCHAFT", $"Zum {zum:dd.MM.yyyy} besteht keine Mitgliedschaft mehr.");
        }

        var vorgang = Vorgang.Neu("Austritt", zeit.GetUtcNow(), ausfuehrung.Kanal, ausfuehrung.PersonId, grund);
        db.Add(vorgang);
        foreach (var gruppe in laufend.GroupBy(m => m.EinheitId))
        {
            db.Anwenden(Zeitachse.Setzen(gruppe, null, zum, null, vorgang, Erfassungsart.AenderungAbDatum));
        }

        await db.SaveChangesAsync(abbruch);
        var hatFunktionen = await db.Q<Funktion>().AnyAsync(f => f.PersonId == personId && f.ErsetztDurchId == null && (f.GueltigBis == null || f.GueltigBis > zum), abbruch);
        var schritte = new List<Folgeschritt> { new("Akte öffnen", $"personen/{personId}", !hatFunktionen) };
        if (hatFunktionen)
        {
            schritte.Insert(0, new Folgeschritt("Funktionen der Person prüfen", $"personen/{personId}#funktionen", true));
        }

        // FA-1603: Was noch bei der Person ist, soll zurück, bevor sie weg ist
        var geliehen = await Inventar.InventarDienst.OffeneAsync(db, a => a.PersonId == personId, abbruch);
        schritte.AddRange(geliehen.Select(g => new Folgeschritt($"Rückgabe klären: {g.Bezeichnung}", $"inventar/{g.StueckId}")));
        // UC-204: offene Pflichtstunden bis zum Austritt. Der Ersatzbetrag läuft nach dem Jahresende über die Kasse
        var stunden = (await Finanzen.Stundenrechnung.RechnenAsync(db, zum.AddDays(-1).Year, Vereinszeit.Heute(zeit), abbruch)).Konten.GetValueOrDefault(personId)?.Fehlend ?? 0;
        if (stunden > 0 && (await Finanzen.Kassenrechte.LesenAsync(db, ausfuehrung, Vereinszeit.Heute(zeit), abbruch)).Erlaubt)
        {
            schritte.Add(new Folgeschritt("Pflichtstunden ansehen", $"finanzen/pflichtstunden?jahr={zum.AddDays(-1).Year}"));
        }

        return new NaechsteSchritte($"Austritt zum {zum:dd.MM.yyyy} erfasst.{(geliehen.Count > 0 ? $" Noch ausgeliehen: {string.Join(", ", geliehen.Select(g => g.Bezeichnung))}." : "")}{(stunden > 0 ? $" Bis dahin fehlen {zum.AddDays(-1).Year} noch {Finanzen.Stundenrechnung.Stunden(stunden)} Arbeitseinsatz." : "")}", schritte);
    }

    private async Task<(Guid Id, string Name)> VereinAsync(DateOnly tag, CancellationToken abbruch) =>
        await db.Gueltig<Einheitsangaben>(tag).Where(e => e.Art == Einheitsart.Verein).Select(e => new { e.EinheitId, e.Name }).FirstOrDefaultAsync(abbruch)
            is { } v ? (v.EinheitId, v.Name) : throw new FachlicherFehler("KEIN_VEREIN", "Es ist noch kein Verein angelegt.");
}
