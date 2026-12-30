using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Teilhabe;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Application.Turniere;

/// <summary>
/// Codes eines Turniers: der kurze, öffentliche Code der Monitore und die Links der Geräte, die etwas eintragen dürfen (Feld, Medienpult). Letztere kann die
/// Turnierleitung jederzeit wieder ansehen, deshalb liegt ihr Code verschlüsselt neben dem Hash.
/// </summary>
public static class Turniercodes
{
    private const string Zeichen = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";   // ohne 0/O, 1/I: am Fernseher abtippbar

    /// <summary>Öffentlich und nur lesend, dafür zum Merken und Eintippen.</summary>
    public const int Monitorlaenge = 5;

    /// <summary>40 Bit: kurz genug zum Abtippen, zu viele zum Durchprobieren, solange das Turnier läuft.</summary>
    public const int Geraetelaenge = 8;

    public static string Neu(int laenge) => string.Create(laenge, 0, (z, _) =>
    {
        for (var i = 0; i < z.Length; i++)
        {
            z[i] = Zeichen[RandomNumberGenerator.GetInt32(Zeichen.Length)];
        }
    });

    public static Zugangslink Geraet(IFeldschutz schutz, Guid turnierId, Zugangslinkart art, int? feld, Vorgang vorgang, string? code = null)
        => Geraet(schutz, new Zugangslink { TurnierId = turnierId, Art = art, Feld = feld }, vorgang, code);

    /// <summary>Gibt dem Link einen Code, den die Leitung wieder ansehen kann.</summary>
    public static Zugangslink Geraet(IFeldschutz schutz, Zugangslink link, Vorgang vorgang, string? code = null)
    {
        ArgumentNullException.ThrowIfNull(schutz);
        ArgumentNullException.ThrowIfNull(link);
        code ??= Neu(Geraetelaenge);
        link.CodeHash = Zugangslink.Hash(code);
        link.CodeGeschuetzt = schutz.Verschluesseln(code, Bindung(link));
        link.AngelegtVon(vorgang);
        return link;
    }

    /// <summary>Code eines gültigen Geräte-Links. Erst nach der Rechteprüfung aufrufen.</summary>
    internal static string Klartext(IFeldschutz schutz, Zugangslink link) =>
        schutz.Entschluesseln(link.CodeGeschuetzt ?? throw new InvalidOperationException("Dieser Link lässt sich nicht wieder anzeigen."), Bindung(link));

    /// <summary>Ergänzt, was einem Turnier an festen Adressen fehlt: Monitor-Code und je Feld ein Link.</summary>
    internal static async Task ErgaenzenAsync(Datenbank db, IFeldschutz schutz, Turnier t, Vorgang vorgang, CancellationToken abbruch)
    {
        while (t.Monitorcode is null)
        {
            var code = Neu(Monitorlaenge);
            t.Monitorcode = await db.Q<Turnier>().AnyAsync(x => x.Monitorcode == code, abbruch) ? null : code;
        }

        var felder = await db.Q<Zugangslink>().Where(z => z.TurnierId == t.Id && z.Art == Zugangslinkart.Feld && z.BeendetDurchId == null).Select(z => z.Feld).ToListAsync(abbruch);
        db.AddRange(Enumerable.Range(1, t.Felder).Where(f => !felder.Contains(f)).Select(f => Geraet(schutz, t.Id, Zugangslinkart.Feld, f, vorgang)));
    }

    private static string Bindung(Zugangslink link) => $"Zugangslink:{link.Id}";
}
