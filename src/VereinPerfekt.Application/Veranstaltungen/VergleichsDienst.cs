using System.Globalization;
using CorePerfect.Planung;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Application.Veranstaltungen;

/// <summary>Eine Zahl dieses und des letzten Mals; leer heißt: nichts erfasst oder nichts geplant.</summary>
public sealed record Vergleichszeile(string Was, long? Plan, long? Diesmal, long? Zuletzt, Vergleichsart Art)
{
    /// <summary>Nur wenn beide Zahlen da sind.</summary>
    public long? Unterschied => Diesmal - Zuletzt;

    public string Text(long? wert) => wert is not { } w ? "–" : Art switch
    {
        Vergleichsart.Geld => Geld.Text(w),
        Vergleichsart.Minuten => (w / 60m).ToString("0.#", CultureInfo.GetCultureInfo("de-DE")) + " Std.",
        _ => w.ToString("N0", CultureInfo.GetCultureInfo("de-DE")),
    };

    public string Unterschiedstext => Unterschied is not { } u ? "–" : u == 0 ? "gleich" : (u > 0 ? "+" : "") + Text(u);
}

public enum Vergleichsart
{
    Anzahl,
    Minuten,
    Geld,
}

/// <param name="Vorbei">Die Veranstaltung ist gewesen; vorher sind die Zahlen ein Zwischenstand.</param>
public sealed record Veranstaltungsvergleich(string Name, DateOnly Datum, Guid VeranstaltungId, bool Vorbei, IReadOnlyList<Vergleichszeile> Zeilen);

/// <summary>
/// Vergleich mit der Veranstaltung, aus der diese dupliziert wurde (FA-1406), zur Laufzeit gerechnet. Helfer und Teilnehmende sieht die Leitung, Geld nur, wer das
/// Finanzcockpit sieht; dort stehen dieselben Beträge.
/// </summary>
public sealed class VergleichsDienst(Datenbank db, TimeProvider zeit, VeranstaltungsDienst veranstaltungen, PlanungsDienst planung)
{
    /// <returns>Leer ohne Vorbild, ohne Recht oder wenn es nichts zu vergleichen gibt.</returns>
    public async Task<Veranstaltungsvergleich?> VergleichAsync(Guid veranstaltungId, CancellationToken abbruch = default)
    {
        var v = await veranstaltungen.SehenAsync(veranstaltungId, abbruch);
        if (v.VorbildveranstaltungId is not { } vorbildId || v.Beendet)
        {
            return null;
        }

        var vorbild = await veranstaltungen.LadenAsync(vorbildId, abbruch);
        var zeilen = new List<Vergleichszeile>();
        void Zeile(string was, long? plan, long diesmal, long zuletzt, Vergleichsart art = Vergleichsart.Anzahl)
        {
            if (diesmal != 0 || zuletzt != 0 || plan is > 0)
            {
                zeilen.Add(new(was, plan, diesmal == 0 && plan is null ? null : diesmal, zuletzt == 0 ? null : zuletzt, art));
            }
        }

        if ((await veranstaltungen.LeitenAsync(v, abbruch)).Erlaubt)
        {
            var zahlen = await Veranstaltungszahlen.LadenAsync(db, [v.Id, vorbildId], abbruch);
            var (neu, alt) = (zahlen[v.Id], zahlen[vorbildId]);
            Zeile("Helferinnen und Helfer", null, neu.Helfer, alt.Helfer);
            Zeile("Gebrauchte Plätze in Schichten", null, neu.Plaetze, alt.Plaetze);
            Zeile("Bestätigte Helferstunden", null, neu.Helferminuten, alt.Helferminuten, Vergleichsart.Minuten);
            Zeile("Zugesagt, mit Begleitung", null, neu.Zugesagt, alt.Zugesagt);
            Zeile("Mannschaften im Turnier", null, neu.Mannschaften, alt.Mannschaften);
            Zeile("Anmeldungen zum Lauf", null, neu.Laufende, alt.Laufende);
            Zeile("Verkaufte Karten", null, neu.Verkauft, alt.Verkauft);
            Zeile("Besucher am Einlass", null, neu.Eingelassen, alt.Eingelassen);
            Zeile("Anwesende in der Versammlung", null, neu.Anwesend, alt.Anwesend);
        }

        var (geld, zuletzt) = (await planung.VeranstaltungsgeldAsync(v.Id, abbruch), await planung.VeranstaltungsgeldAsync(vorbildId, abbruch));
        void Geldzeile(string was, Func<Veranstaltungsgeld, Budgetzeile> seite) =>
            Zeile(was, geld is null ? null : seite(geld).PlanCent, geld is null ? 0 : seite(geld).IstCent, zuletzt is null ? 0 : seite(zuletzt).IstCent, Vergleichsart.Geld);
        Geldzeile("Einnahmen", g => g.Einnahmen);
        Geldzeile("Ausgaben", g => g.Ausgaben);
        return zeilen.Count == 0 ? null : new(vorbild.Name, vorbild.ErsterTag, vorbildId, v.LetzterTag < Vereinszeit.Heute(zeit), zeilen);
    }
}
