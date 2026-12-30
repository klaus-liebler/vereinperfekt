using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Antraege;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Termine;

/// <param name="Id">Der Gast, oder der Mitgliedsantrag, solange die Person noch nie da war.</param>
/// <param name="Name">Name.</param>
/// <param name="Alter">Nur aus dem Antrag bekannt.</param>
/// <param name="Telefon">Für den Notfall.</param>
/// <param name="AusAntrag">Hat einen Mitgliedsantrag gestellt.</param>
/// <param name="Da">War bei diesem Termin da.</param>
/// <param name="Besuche">Zahl der Besuche bei dieser Gruppe, soweit noch nicht gelöscht.</param>
/// <param name="Nachfragen">Zeit für die Frage, ob die Person Mitglied werden möchte (UC-206); ab welchem Besuch, steht im Vereinsprofil.</param>
public sealed record Gastzeile(Guid Id, string Name, int? Alter, string? Telefon, bool AusAntrag, bool Da, int Besuche, bool Nachfragen);

public sealed record GaesteAnsicht(Guid EinheitId, Freigabe Erfassen, IReadOnlyList<Gastzeile> Gaeste);

/// <summary>Gäste und Probetraining am Termin (UC-206): nur für die Leitung der Gruppe und die Vertretung dieses Termins.</summary>
public sealed class GastDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, TurnierDienst turniere)
{
    private DateOnly Heute => Vereinszeit.Heute(zeit);

    private Guid Angemeldet() => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    /// <summary><c>null</c>, wenn die angemeldete Person den Termin nicht leitet.</summary>
    public async Task<GaesteAnsicht?> AnsichtAsync(Terminschluessel schluessel, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var v = await Terminplanlader.FindenAsync(db, Heute, schluessel, abbruch);
        return (await Vertretungen.DarfBetreuenAsync(db, turniere, ich, v, Heute, abbruch)).Erlaubt
            ? new(v.EinheitId, ErfassenMoeglich(v, await FristAsync(abbruch)), await ListeAsync(v, abbruch)) : null;
    }

    /// <summary>Speichert, welche Gäste da waren. Nicht genannte waren nicht da; wer dadurch keinen Besuch mehr hat, wird gelöscht.</summary>
    /// <param name="schluessel">Termin.</param>
    /// <param name="da">Kennungen aus der Ansicht.</param>
    /// <param name="neuerName">Spontaner Gast.</param>
    /// <param name="telefon">Seine Nummer für den Notfall, freiwillig.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<NaechsteSchritte> SpeichernAsync(Terminschluessel schluessel, IReadOnlyCollection<Guid> da, string? neuerName, string? telefon, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(da);
        var ich = Angemeldet();
        var (name, nummer) = (Text(neuerName), Text(telefon));
        if (name?.Length > 100 || nummer?.Length > 50 || (name is null && nummer is not null))
        {
            throw new FachlicherFehler("GAST_UNGUELTIG", "Bitte den Namen des Gastes angeben, höchstens 100 Zeichen, und eine Telefonnummer mit höchstens 50 Zeichen.");
        }

        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.SperrenAsync(Terminplanlader.Sperre, abbruch);
        var v = await Terminplanlader.FindenAsync(db, Heute, schluessel, abbruch);
        (await Vertretungen.DarfBetreuenAsync(db, turniere, ich, v, Heute, abbruch)).Sicherstellen();
        ErfassenMoeglich(v, await FristAsync(abbruch)).Sicherstellen();
        var liste = await ListeAsync(v, abbruch);
        if (da.Any(id => liste.All(z => z.Id != id)))
        {
            throw new FachlicherFehler("GAST_UNBEKANNT", "Diesen Gast gibt es hier nicht mehr. Bitte die Seite neu laden.");
        }

        var neue = liste.Where(z => !z.Da && da.Contains(z.Id)).ToList();
        var weg = liste.Where(z => z.Da && !da.Contains(z.Id)).Select(z => z.Id).ToList();
        if (neue.Count + weg.Count > 0 || name is not null)
        {
            var vorgang = db.NeuerVorgang("Gäste eingetragen", ausfuehrung, zeit);
            var termin = (await Terminplanlader.GruppenterminAsync(db, schluessel, vorgang, abbruch)).Termin;
            void Besuch(Guid gast)
            {
                var b = new Gastbesuch { GruppenterminId = termin.Id, GastId = gast };
                b.AngelegtVon(vorgang);
                db.Add(b);
            }

            Guid Neu(Gast gast)
            {
                gast.AngelegtVon(vorgang);
                db.Add(gast);
                return gast.Id;
            }

            foreach (var z in neue)
            {
                // Wer zum ersten Mal kommt, steht in der Liste mit seinem Antrag
                Besuch(z.AusAntrag && z.Besuche == 0 ? Neu(new Gast { EinheitId = v.EinheitId, MitgliedsantragId = z.Id }) : z.Id);
            }

            if (name is not null)
            {
                Besuch(Neu(new Gast { EinheitId = v.EinheitId, Name = name, Telefon = nummer }));
            }

            db.RemoveRange(await db.Q<Gastbesuch>().Where(b => b.GruppenterminId == termin.Id && weg.Contains(b.GastId)).ToListAsync(abbruch));
            await db.SaveChangesAsync(abbruch);
            await OhneBesuchLoeschenAsync(abbruch);
        }

        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        var anzahl = da.Distinct().Count() + (name is null ? 0 : 1);
        return NaechsteSchritte.Mit(anzahl switch { 0 => "Gespeichert: keine Gäste.", 1 => "Gespeichert: 1 Gast war da.", _ => $"Gespeichert: {anzahl} Gäste waren da." });
    }

    /// <summary>Löscht Besuche nach der Frist im Vereinsprofil und Gäste ohne Besuch (Automatik, täglich). Liefert die Zahl der gelöschten Besuche.</summary>
    public async Task<int> AlteLoeschenAsync(CancellationToken abbruch = default)
    {
        var frist = await FristAsync(abbruch);
        var grenze = Heute.AddDays(-frist);
        var alte = await db.Q<Gastbesuch>().Where(b => db.Q<Gruppentermin>().Any(g => g.Id == b.GruppenterminId && (g.NeuesDatum ?? g.Datum) < grenze)).ToListAsync(abbruch);
        if (alte.Count == 0)
        {
            return 0;
        }

        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        db.RemoveRange(alte);
        db.Add(Vorgang.Neu("Gäste gelöscht", zeit.GetUtcNow(), Kanal.Automatik, regel: $"Löschfrist {frist} Tage nach dem Besuch", grund: $"{alte.Count} Besuche"));
        await db.SaveChangesAsync(abbruch);
        await OhneBesuchLoeschenAsync(abbruch);
        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        return alte.Count;
    }

    private async Task OhneBesuchLoeschenAsync(CancellationToken abbruch)
    {
        db.RemoveRange(await db.Q<Gast>().Where(g => !db.Q<Gastbesuch>().Any(b => b.GastId == g.Id)).ToListAsync(abbruch));
        await db.SaveChangesAsync(abbruch);
    }

    private Freigabe ErfassenMoeglich(Terminvorkommen v, int frist) =>
        v.Ausfall is not null ? Freigabe.Nein("FAELLT_AUS", "Der Termin fällt aus.")
        : v.Datum > Heute ? Freigabe.Nein("NOCH_NICHT", "Gäste lassen sich ab dem Tag des Termins eintragen.")
        : v.Datum < Heute.AddDays(-frist) ? Freigabe.Nein("FRIST_VORBEI", $"Gäste werden nach {frist} Tagen gelöscht und lassen sich danach nicht mehr eintragen.")
        : Freigabe.Ja;

    private async Task<int> FristAsync(CancellationToken abbruch) => (await VereinsprofilDienst.ProfilAsync(db, Heute, abbruch)).Fristen.Gaeste;

    /// <summary>Bisherige Gäste der Gruppe und offene Anträge mit Wunsch „erst Probetraining“ für sie oder eine Einheit darüber; alphabetisch.</summary>
    private async Task<List<Gastzeile>> ListeAsync(Terminvorkommen v, CancellationToken abbruch)
    {
        var gaeste = await db.Q<Gast>().AsNoTracking().Where(g => g.EinheitId == v.EinheitId).ToListAsync(abbruch);
        var ids = gaeste.Select(g => g.Id).ToList();
        var besuche = (await db.Q<Gastbesuch>().AsNoTracking().Where(b => ids.Contains(b.GastId)).ToListAsync(abbruch)).ToLookup(b => b.GastId, b => b.GruppenterminId);

        var eltern = await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, e => e.UebergeordneteEinheitId, abbruch);
        var einheiten = eltern.Keys.Where(e => Terminplan.Gehoert(v.EinheitId, e, eltern)).ToList();
        var bekannt = gaeste.Select(g => g.MitgliedsantragId).OfType<Guid>().ToList();
        var antraege = await db.Q<Mitgliedsantrag>().AsNoTracking()
            .Where(a => bekannt.Contains(a.Id) || (a.Probetraining && db.Q<Antragsabteilung>().Any(x => x.MitgliedsantragId == a.Id && einheiten.Contains(x.EinheitId))))
            .Select(a => new { a.Id, Name = a.Vorname + " " + a.Nachname, a.Geburtsdatum, a.Telefon, Offen = !db.Q<Antragsentscheidung>().Any(e => e.MitgliedsantragId == a.Id) })
            .ToDictionaryAsync(a => a.Id, abbruch);

        var ab = (await VereinsprofilDienst.ProfilAsync(db, Heute, abbruch)).NachfragenAbBesuch;
        bool Da(Guid gast) => v.Abweichung is { } a && besuche[gast].Contains(a.Id);
        // Über wen entschieden ist, der ist Mitglied oder kommt nicht mehr: nur noch an Terminen, an denen er als Gast da war
        return gaeste.Where(g => g.MitgliedsantragId is not { } a || antraege[a].Offen || Da(g.Id))
            .Select(g => g.MitgliedsantragId is { } a
                ? new Gastzeile(g.Id, antraege[a].Name, Lebensalter.Alter(antraege[a].Geburtsdatum, Heute), antraege[a].Telefon, true, Da(g.Id), besuche[g.Id].Count(), besuche[g.Id].Count() >= ab)
                : new Gastzeile(g.Id, g.Name!, null, g.Telefon, false, Da(g.Id), besuche[g.Id].Count(), besuche[g.Id].Count() >= ab))
            .Concat(antraege.Values.Where(a => a.Offen && !bekannt.Contains(a.Id)).Select(a => new Gastzeile(a.Id, a.Name, Lebensalter.Alter(a.Geburtsdatum, Heute), a.Telefon, true, false, 0, false)))
            .OrderBy(z => z.Name, StringComparer.CurrentCulture).ToList();
    }

    private static string? Text(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
