namespace VereinPerfekt.Domain.Gemeinsam;

/// <summary>
/// Änderungen an bitemporalen Gegenständen (Muster SchulPerfekt FK-00; Q-11): „Änderung ab Datum“, „Korrektur (war schon immer so)“, „Beenden“.
/// Arbeitet auf den aktuellen Versionen <b>eines</b> Gegenstands und liefert, welche Versionen ersetzt und welche neu angelegt werden.
/// Die Datenbank sichert zusätzlich per Ausschlussbedingung, dass sich gültige Versionen nie überlappen.
/// </summary>
public static class Zeitachse
{
    /// <summary>Ergebnis einer Änderung: zu ersetzende und neue Versionen (alle mit demselben Vorgang).</summary>
    public sealed record Aenderung<T>(IReadOnlyList<T> Ersetzt, IReadOnlyList<T> Neu) where T : BitemporaleVersion;

    /// <summary>
    /// Setzt für den Zeitraum [von, bis) den Wert <paramref name="neu"/> (oder nichts, wenn <c>null</c> = beenden).
    /// Bestehende aktuelle Versionen, die den Zeitraum überschneiden, werden ersetzt; ihre Teile außerhalb des Zeitraums bleiben als
    /// Abgrenzung erhalten.
    /// </summary>
    public static Aenderung<T> Setzen<T>(IEnumerable<T> versionenDesGegenstands, T? neu, DateOnly von, DateOnly? bis, Vorgang vorgang,
        Erfassungsart art)
        where T : BitemporaleVersion
    {
        ArgumentNullException.ThrowIfNull(vorgang);
        if (bis is { } b && b <= von)
        {
            throw new FachlicherFehler("ZEITRAUM_UNGUELTIG", $"„Gültig bis“ ({b:dd.MM.yyyy}) muss nach „gültig ab“ ({von:dd.MM.yyyy}) liegen.");
        }

        if (art == Erfassungsart.Korrektur && string.IsNullOrWhiteSpace(vorgang.Grund))
        {
            throw new FachlicherFehler("GRUND_FEHLT", "Eine Korrektur braucht einen Grund.");
        }

        var ersetzt = new List<T>();
        var neue = new List<T>();
        foreach (var alt in versionenDesGegenstands.Where(v => v.IstAktuell && v.Ueberschneidet(von, bis)).ToList())
        {
            ersetzt.Add(alt);
            if (alt.GueltigVon < von)
            {
                var links = (T)alt.KopieOhneWissen();
                links.GueltigBis = von;
                links.Erfassungsart = Erfassungsart.Abgrenzung;
                neue.Add(links);
            }

            if (bis is { } ende && (alt.GueltigBis is null || ende < alt.GueltigBis))
            {
                var rechts = (T)alt.KopieOhneWissen();
                rechts.GueltigVon = ende;
                rechts.Erfassungsart = Erfassungsart.Abgrenzung;
                neue.Add(rechts);
            }
        }

        if (neu is not null)
        {
            neu.GueltigVon = von;
            neu.GueltigBis = bis;
            neu.Erfassungsart = art;
            neue.Add(neu);
        }

        foreach (var n in neue)
        {
            n.ErfasstDurch = vorgang;
            n.ErfasstDurchId = vorgang.Id;
        }

        foreach (var alt in ersetzt)
        {
            alt.ErsetztDurchId = vorgang.Id;
            alt.ErsetztDurch = vorgang;
        }

        return new Aenderung<T>(ersetzt, neue);
    }

    /// <summary>Erste Erfassung ohne bestehende Versionen.</summary>
    public static T Erfassen<T>(T neu, DateOnly von, DateOnly? bis, Vorgang vorgang) where T : BitemporaleVersion =>
        Setzen([], neu, von, bis, vorgang, Erfassungsart.Ersterfassung).Neu.Single();

    /// <summary>Stichtagsabfrage im Speicher: gültig am Tag, bekannt zum Zeitpunkt (null = aktueller Wissensstand).</summary>
    public static IEnumerable<T> AlsStichtag<T>(this IEnumerable<T> versionen, DateOnly gueltigAm, DateTimeOffset? bekanntAm = null)
        where T : BitemporaleVersion =>
        versionen.Where(v => v.GiltAm(gueltigAm) && (bekanntAm is null
            ? v.ErsetztDurchId is null
            : v.ErfasstDurch.Zeitpunkt <= bekanntAm && (v.ErsetztDurch is null || bekanntAm < v.ErsetztDurch.Zeitpunkt)));
}
