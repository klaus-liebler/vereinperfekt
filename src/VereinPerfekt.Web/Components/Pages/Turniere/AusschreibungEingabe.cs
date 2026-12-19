using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Web.Components.Pages.Turniere;

/// <summary>Formularwerte der Ausschreibung (Turnier anlegen und Turnierleitung).</summary>
public sealed class AusschreibungEingabe
{
    public DateTime? Meldeschluss { get; set; }

    public Kaderangabe Angabe { get; set; } = Kaderangabe.Namen;

    public int Vorlauf { get; set; }

    public bool Rueckennummer { get; set; }

    public bool Position { get; set; }

    public bool Pass { get; set; }

    public int? JahrgangAb { get; set; }

    public int? JahrgangBis { get; set; }

    public int? Hoechstzahl { get; set; }

    public DateTimeOffset? MeldeschlussUtc => Meldeschluss is { } m ? new DateTimeOffset(m, Vereinszeit.Zone.GetUtcOffset(m)) : null;

    public Kaderregeln Regeln => new(JahrgangAb, JahrgangBis, Hoechstzahl, Pass, Angabe, Rueckennummer, Position, Vorlauf == 0 ? null : Vorlauf);

    public static AusschreibungEingabe Aus(DateTimeOffset? meldeschluss, Kaderregeln r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new()
        {
            Meldeschluss = meldeschluss is { } m ? Vereinszeit.Lokal(m) : null, Angabe = r.Angabe, Vorlauf = r.VorlaufMinuten ?? 0,
            Rueckennummer = r.RueckennummerPflicht, Position = r.PositionPflicht, Pass = r.PassnummerPflicht, JahrgangAb = r.JahrgangAb,
            JahrgangBis = r.JahrgangBis, Hoechstzahl = r.Hoechstzahl,
        };
    }
}
