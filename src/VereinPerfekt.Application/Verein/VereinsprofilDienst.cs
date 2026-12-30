using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Verein;

/// <summary>Vereinsprofil lesen und ab einem Datum ändern (Modul 1/13, Q-15). Ändern dürfen Vorstand und Systemverwaltung.</summary>
public sealed class VereinsprofilDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit)
{
    private static readonly Rolle[] Aendernde = [Rolle.Vorstand, Rolle.Systemverwaltung];

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    public Task<Vereinsprofil> ProfilAsync(DateOnly stichtag, CancellationToken abbruch = default) => ProfilAsync(db, stichtag, abbruch);

    /// <summary>Für andere Fachdienste, die nur eine Regel des Vereins brauchen (keine Rechteprüfung, das Profil ist nicht vertraulich).</summary>
    internal static async Task<Vereinsprofil> ProfilAsync(Datenbank db, DateOnly stichtag, CancellationToken abbruch)
    {
        var verein = await db.Gueltig<Einheitsangaben>(stichtag).Where(e => e.Art == Einheitsart.Verein).FirstOrDefaultAsync(abbruch);
        if (verein is null)
        {
            return Vereinsprofil.Aus("Verein", null);
        }

        var einstellung = await db.Gueltig<Vereinseinstellung>(stichtag).FirstOrDefaultAsync(e => e.EinheitId == verein.EinheitId, abbruch);
        var fristen = await db.Gueltig<Aufbewahrungsfrist>(stichtag).Where(f => f.EinheitId == verein.EinheitId).ToListAsync(abbruch);
        return Vereinsprofil.Aus(verein.Name, einstellung, fristen, verein.Termin);
    }

    /// <summary>Wie die regelmäßigen Termine je Einheit und Tag heißen (FA-235): einmal laden, dann ohne weitere Abfrage auflösen.</summary>
    internal static async Task<Terminbegriffe> BegriffeAsync(Datenbank db, CancellationToken abbruch) =>
        new(await db.Q<Einheitsangaben>().AsNoTracking().Where(e => e.ErsetztDurchId == null).ToListAsync(abbruch),
            await db.Q<Vereinseinstellung>().AsNoTracking().Where(e => e.ErsetztDurchId == null).ToListAsync(abbruch));

    /// <summary>Für Menü und Seiten; nicht vertraulich.</summary>
    public Task<Terminbegriffe> BegriffeAsync(CancellationToken abbruch = default) => BegriffeAsync(db, abbruch);

    /// <summary>Wie die Termine einer Einheit an einem Tag heißen.</summary>
    internal static async Task<Terminbegriff> TerminAsync(Datenbank db, Guid einheit, DateOnly tag, CancellationToken abbruch) => (await BegriffeAsync(db, abbruch)).Fuer(einheit, tag);

    /// <summary>Wie die regelmäßigen Termine im ganzen Verein heißen (FA-235).</summary>
    internal static async Task<Terminbegriff> TerminAsync(Datenbank db, DateOnly stichtag, CancellationToken abbruch) => (await ProfilAsync(db, stichtag, abbruch)).Termin;

    /// <summary>Name des eigenen Vereins am Stichtag.</summary>
    internal static async Task<string> VereinsnameAsync(Datenbank db, DateOnly stichtag, CancellationToken abbruch) =>
        await db.Gueltig<Einheitsangaben>(stichtag).Where(e => e.Art == Einheitsart.Verein).Select(e => e.Name).FirstOrDefaultAsync(abbruch) ?? "Verein";

    public async Task<Freigabe> DarfAendernAsync(CancellationToken abbruch = default)
    {
        if (ausfuehrung.PersonId is not { } person)
        {
            return Freigabe.Nein("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
        }

        return await db.Gueltig<Funktion>(Heute).AnyAsync(f => f.PersonId == person && Aendernde.Contains(f.Rolle), abbruch)
            ? Freigabe.Ja
            : Freigabe.Nein("NICHT_VORSTAND", "Das Vereinsprofil ändern Vorstand oder Systemverwaltung.", "Vorstand, Systemverwaltung");
    }

    /// <summary>Neuer Vereinsname ab einem Datum (z. B. nach Satzungsänderung und Eintragung, FA-228); der alte bleibt für frühere Zeiträume.</summary>
    public async Task<NaechsteSchritte> NameAendernAsync(string name, DateOnly ab, string? grund, CancellationToken abbruch = default)
    {
        (await DarfAendernAsync(abbruch)).Sicherstellen();
        name = name?.Trim() ?? "";
        if (name.Length is < 2 or > 120)
        {
            throw new FachlicherFehler("NAME_UNGUELTIG", "Bitte einen Vereinsnamen mit 2 bis 120 Zeichen angeben.");
        }

        var aktuell = await db.Gueltig<Einheitsangaben>(ab).FirstOrDefaultAsync(e => e.Art == Einheitsart.Verein, abbruch)
                      ?? throw new FachlicherFehler("KEIN_VEREIN", "Zu diesem Datum gibt es keinen Verein.");
        if (aktuell.Name == name)
        {
            throw new FachlicherFehler("UNVERAENDERT", "Der Verein heißt schon so.");
        }

        var bisher = await db.Q<Einheitsangaben>().Where(e => e.EinheitId == aktuell.EinheitId && e.ErsetztDurchId == null).ToListAsync(abbruch);
        AbTag(bisher, ab, db.NeuerVorgang("Vereinsname geändert", ausfuehrung, zeit, grund), e => e.Name = name);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Der Verein heißt ab {ab:dd.MM.yyyy} „{name}“. Briefe, Bescheinigungen und Monitore zeigen ab dann den neuen Namen.");
    }

    /// <summary>Ändert eine Angabe des Vereins ab einem Tag in jeder Version, die dann noch gilt; geplante Änderungen der übrigen Angaben bleiben.</summary>
    private void AbTag(IReadOnlyList<Einheitsangaben> versionen, DateOnly ab, Vorgang vorgang, Action<Einheitsangaben> aendern)
    {
        foreach (var v in versionen.Where(v => v.Ueberschneidet(ab, null)).ToList())
        {
            var neu = v.Neu();
            aendern(neu);
            db.Anwenden(Zeitachse.Setzen([v], neu, v.GueltigVon > ab ? v.GueltigVon : ab, v.GueltigBis, vorgang, Erfassungsart.AenderungAbDatum));
        }
    }

    /// <summary>Anschrift am Stichtag, <c>null</c> = noch keine eingetragen.</summary>
    public Task<Vereinsanschrift?> AnschriftAsync(DateOnly stichtag, CancellationToken abbruch = default) => db.Gueltig<Vereinsanschrift>(stichtag).AsNoTracking().FirstOrDefaultAsync(abbruch);

    /// <summary>Neue Anschrift des Vereins ab einem Datum (FA-234); dieselbe, die in Briefen und Zuwendungsbestätigungen steht.</summary>
    public async Task<NaechsteSchritte> AnschriftAendernAsync(string strasse, string postleitzahl, string ort, DateOnly ab, CancellationToken abbruch = default)
    {
        (await DarfAendernAsync(abbruch)).Sicherstellen();
        (strasse, postleitzahl, ort) = Finanzen.SpendenDienst.AnschriftPruefen(strasse, postleitzahl, ort);
        var verein = await db.Gueltig<Einheitsangaben>(ab).Where(e => e.Art == Einheitsart.Verein).Select(e => (Guid?)e.EinheitId).FirstOrDefaultAsync(abbruch)
                     ?? throw new FachlicherFehler("KEIN_VEREIN", "Zu diesem Datum gibt es keinen Verein.");
        var bisher = await db.Q<Vereinsanschrift>().Where(a => a.EinheitId == verein && a.ErsetztDurchId == null).ToListAsync(abbruch);
        if (bisher.Any(a => a.GiltAm(ab) && a.GueltigBis is null && (a.Strasse, a.Postleitzahl, a.Ort) == (strasse, postleitzahl, ort)))
        {
            throw new FachlicherFehler("UNVERAENDERT", "Diese Anschrift ist schon eingetragen.");
        }

        db.Anwenden(Zeitachse.Setzen(bisher, new Vereinsanschrift { EinheitId = verein, Strasse = strasse, Postleitzahl = postleitzahl, Ort = ort }, ab, null,
            db.NeuerVorgang("Anschrift des Vereins geändert", ausfuehrung, zeit), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Ab {ab:dd.MM.yyyy} gilt die Anschrift {strasse}, {postleitzahl} {ort}. Sie steht in Briefen, Bescheinigungen und Zuwendungsbestätigungen. Bitte auch dem Vereinsregister, dem Finanzamt und der Bank mitteilen (⚑).");
    }

    /// <summary>Setzt die Einstellungen ab dem Datum (bis offen); frühere Zeiträume bleiben erhalten.</summary>
    /// <param name="fristen">Aufbewahrungsfristen; <c>null</c> oder ein Wert gleich der Vorgabe heißt: der Verein folgt der Vorgabe.</param>
    public async Task<NaechsteSchritte> AendernAsync(Vereinsart art, int? stimmrechtAb, int? selbstbedienungAb, int? eigeneMailAb, bool? turniere,
        DateOnly ab, Aufbewahrungsfristen? fristen = null, CorePerfect.Kalender.Bundesland? land = null, int? selbstantwortAb = null, int? nachfragenAbBesuch = null, int? gutscheinJahre = null, int? fundwertgrenzeCent = null, Domain.Fundbuero.Fundverbleib? fundverbleib = null, int? kilometersatzCent = null, int? ablageGrenzeMb = null, Terminbegriff? termin = null, CancellationToken abbruch = default)
    {
        (await DarfAendernAsync(abbruch)).Sicherstellen();
        foreach (var (wert, name) in new[] { (stimmrechtAb, "Stimmrecht"), (selbstbedienungAb, "Selbstbedienung"), (eigeneMailAb, "Eigene Mail"), (selbstantwortAb, "Selbst zu- und absagen") })
        {
            if (wert is < 0 or > 99)
            {
                throw new FachlicherFehler("ALTER_UNGUELTIG", $"{name}: Alter zwischen 0 und 99 angeben.");
            }
        }

        if (gutscheinJahre is < 1 or > 10)
        {
            throw new FachlicherFehler("GUTSCHEIN_FRIST", "Gutscheine gelten 1 bis 10 Jahre bis zum Jahresende.");
        }

        if (fundwertgrenzeCent is < 0 or > 1_000_000 || (fundverbleib is { } w && !Domain.Fundbuero.Fundregeln.Wege.Contains(w)))
        {
            throw new FachlicherFehler("FUNDSACHEN", "Fundsachen: bitte eine Wertgrenze von 0 bis 10.000 € und einen Verbleib aus der Liste angeben.");
        }

        if (kilometersatzCent is < 1 or > 100)
        {
            throw new FachlicherFehler("KILOMETERSATZ", "Bitte 1 bis 100 Cent je Kilometer angeben oder das Feld leer lassen.");
        }

        if (ablageGrenzeMb is < 100 or > 1_000_000)
        {
            throw new FachlicherFehler("ABLAGE_GRENZE", "Ablage: bitte 100 bis 1.000.000 MB angeben.");
        }

        termin = Terminbegriff.Pruefen(termin);
        if (termin == Profilvorlage.Fuer(art).Termin)
        {
            termin = null;   // wie die Vorgabe: der Verein folgt ihr
        }

        if (nachfragenAbBesuch is < 1 or > 99)
        {
            throw new FachlicherFehler("BESUCHE_UNGUELTIG", "Nachfragen bei Gästen: bitte eine Zahl von 1 bis 99 angeben.");
        }

        if (land is { } l && !Enum.IsDefined(l))
        {
            throw new FachlicherFehler("LAND_UNBEKANNT", "Bitte ein Bundesland aus der Liste wählen.");
        }

        var vorgabe = Aufbewahrungsfristen.Vorgabe;
        var f = fristen ?? vorgabe;
        foreach (var name in Enum.GetValues<Aufbewahrungsart>())
        {
            var (von, bis) = Aufbewahrungsfristen.Spanne(name);
            if (f.Tage(name) < von || f.Tage(name) > bis)
            {
                throw new FachlicherFehler("FRIST_UNGUELTIG", $"{Anzeige.Text(name)}: Frist zwischen {von} und {bis} Tagen angeben.");
            }
        }

        var verein = await db.Gueltig<Einheitsangaben>(ab).Where(e => e.Art == Einheitsart.Verein).Select(e => (Guid?)e.EinheitId).FirstOrDefaultAsync(abbruch)
                     ?? throw new FachlicherFehler("KEIN_VEREIN", "Es ist noch kein Verein angelegt.");
        var bisher = await db.Q<Vereinseinstellung>().Where(e => e.EinheitId == verein && e.ErsetztDurchId == null).ToListAsync(abbruch);
        var vorgang = db.NeuerVorgang("Vereinsprofil geändert", ausfuehrung, zeit);
        db.Anwenden(Zeitachse.Setzen(bisher, new Vereinseinstellung
        {
            EinheitId = verein, Art = art, StimmrechtAb = stimmrechtAb, SelbstbedienungAb = selbstbedienungAb, EigeneMailAb = eigeneMailAb, Turniere = turniere,
            Bundesland = land, SelbstantwortAb = selbstantwortAb, NachfragenAbBesuch = nachfragenAbBesuch, GutscheinJahre = gutscheinJahre, FundwertgrenzeCent = fundwertgrenzeCent, Fundverbleib = fundverbleib, KilometersatzCent = kilometersatzCent, AblageGrenzeMb = ablageGrenzeMb == Vereinsprofil.AblageVorgabeMb ? null : ablageGrenzeMb,
        }, ab, null, vorgang, Erfassungsart.AenderungAbDatum));

        // Die Bezeichnung der Termine steht wie bei jeder Einheit an ihren Angaben
        var angaben = await db.Q<Einheitsangaben>().Where(e => e.EinheitId == verein && e.ErsetztDurchId == null).ToListAsync(abbruch);
        AbTag([.. angaben.Where(e => e.Termin != termin)], ab, vorgang, e => e.Termin = termin);

        // Fristen je Datenart: eine Version nur, wo der Verein von der Vorgabe abweicht; zurück zur Vorgabe beendet die Abweichung.
        var bisherigeFristen = await db.Q<Aufbewahrungsfrist>().Where(x => x.EinheitId == verein && x.ErsetztDurchId == null).ToListAsync(abbruch);
        foreach (var fristart in Enum.GetValues<Aufbewahrungsart>())
        {
            var tage = f.Tage(fristart);
            var eigene = bisherigeFristen.Where(x => x.Art == fristart).ToList();
            if (tage == vorgabe.Tage(fristart) ? eigene.Any(x => x.Ueberschneidet(ab, null)) : !eigene.Any(x => x.GiltAm(ab) && x.Tage == tage))
            {
                db.Anwenden(Zeitachse.Setzen(eigene, tage == vorgabe.Tage(fristart) ? null : new Aufbewahrungsfrist { EinheitId = verein, Art = fristart, Tage = tage },
                    ab, null, vorgang, Erfassungsart.AenderungAbDatum));
            }
        }

        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Vereinsprofil gilt ab {ab:dd.MM.yyyy}.", new Folgeschritt("Zur Startseite", "/", true));
    }
}
