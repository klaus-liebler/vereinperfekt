using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Auswaerts;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Application.Auswaerts;

/// <param name="Moeglich">Ob sich jetzt Kilometer einreichen lassen, sonst warum nicht.</param>
public sealed record Fahrtkosten(int SatzCent, Freigabe Moeglich);

/// <summary>
/// Kilometer im Privat-Pkw zu einem Auswärtsturnier (UC-1005): werden zur <see cref="Auslage"/> ohne Beleg und laufen dann wie jede andere durch Freigabe und Erstattung oder
/// werden durch Verzicht zur Spende (FA-2101 ⚑ steuerlich prüfen). Der Verein legt den Satz im Vereinsprofil fest.
/// </summary>
public sealed class FahrtkostenDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, AuswaertsDienst auswaerts)
{
    private const int Hoechstens = 3000;

    private const int Monate = 3;

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    /// <summary>Leer, wenn der Verein nichts erstattet oder ich nicht fahre.</summary>
    public async Task<Fahrtkosten?> FuerMichAsync(Guid auswaertsId, CancellationToken abbruch = default)
    {
        var ich = ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
        if ((await VereinsprofilDienst.ProfilAsync(db, Heute, abbruch)).KilometersatzCent is not { } satz)
        {
            return null;
        }

        var a = await auswaerts.LadenAsync(auswaertsId, abbruch);
        if (!await db.Q<Fahrangebot>().AnyAsync(f => f.VeranstaltungId == a.Veranstaltung.Id && f.FahrendePersonId == ich && f.BeendetDurchId == null, abbruch)
            && !await db.Q<Kadereintrag>().AnyAsync(k => k.AuswaertsteilnahmeId == auswaertsId && k.PersonId == ich && k.Aufgestellt && k.Rolle != Kaderrolle.Spieler, abbruch))
        {
            return null;
        }

        return new(satz, await db.Q<Auslage>().AnyAsync(x => x.PersonId == ich && x.VeranstaltungId == a.Veranstaltung.Id && x.Kilometer != null && x.BeendetDurchId == null, abbruch)
            ? Freigabe.Nein("SCHON_EINGEREICHT", "Ihre Kilometer sind eingereicht. Der Stand steht unter „Meine Auslagen“.")
            : Heute < a.Datum ? Freigabe.Nein("NOCH_NICHT", "Kilometer lassen sich ab dem Tag des Turniers eintragen.")
            : Heute > a.Datum.AddMonths(Monate) ? Freigabe.Nein("ZU_SPAET", $"Kilometer lassen sich bis {Monate} Monate nach dem Turnier einreichen.") : Freigabe.Ja);
    }

    public async Task<NaechsteSchritte> EinreichenAsync(Guid auswaertsId, int kilometer, CancellationToken abbruch = default)
    {
        var fahrt = await FuerMichAsync(auswaertsId, abbruch) ?? throw new FachlicherFehler("NICHT_ANGEBOTEN", "Fahrten erstattet der Verein nur, wenn er einen Satz festgelegt hat und Sie zum Turnier gefahren sind.");
        fahrt.Moeglich.Sicherstellen();
        if (kilometer is < 1 or > Hoechstens)
        {
            throw new FachlicherFehler("KILOMETER", $"Bitte 1 bis {Hoechstens} gefahrene Kilometer angeben, hin und zurück zusammen.");
        }

        db.NeuBeginnen();
        var a = await auswaerts.LadenAsync(auswaertsId, abbruch);
        var auslage = new Auslage
        {
            PersonId = ausfuehrung.PersonId!.Value, EinheitId = a.EinheitId, VeranstaltungId = a.Veranstaltung.Id, Tag = a.Datum, Kilometer = kilometer, BetragCent = (long)kilometer * fahrt.SatzCent,
            Zweck = $"Fahrt mit dem Privat-Pkw nach {a.Veranstaltung.Ort}, {kilometer} km zu {Geld.Text(fahrt.SatzCent)}",
        };
        auslage.AngelegtVon(db.NeuerVorgang("Fahrtkosten eingereicht", ausfuehrung, zeit));
        db.Add(auslage);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"{Geld.Text(auslage.BetragCent)} für {kilometer} km sind eingereicht. Nach der Freigabe erstattet die Kasse.", new Folgeschritt("Stand ansehen oder auf die Erstattung verzichten", "auslagen", true));
    }
}
