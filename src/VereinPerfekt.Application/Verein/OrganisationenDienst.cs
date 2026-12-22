using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Verein;
using Webkern.Suche;

namespace VereinPerfekt.Application.Verein;

/// <param name="Verwendung">Wo die Organisation vorkommt, z. B. „Turniermeldung (3)“.</param>
public sealed record Organisationszeile(Guid Id, string Name, string? Ort, IReadOnlyList<string> Verwendung);

/// <summary>
/// Fremde Vereine, Verbände und Firmen an einer Stelle (Fahrplan „Kleineres“, FA-232): ansehen, wo sie vorkommen, und umbenennen. Die Verwendung
/// ergibt sich aus dem Modell (alle Fremdschlüssel auf <see cref="Organisation"/>), neue Tabellen zählen also von selbst mit.
/// </summary>
public sealed class OrganisationenDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, MitgliederDienst mitglieder)
{
    public Task<Freigabe> DarfPflegenAsync(CancellationToken abbruch = default) => mitglieder.DarfVerwaltenAsync(abbruch);

    public async Task<IReadOnlyList<Organisationszeile>> ListeAsync(CancellationToken abbruch = default)
    {
        (await DarfPflegenAsync(abbruch)).Sicherstellen();
        var alle = await db.Q<Organisation>().AsNoTracking().OrderBy(o => o.Name).Select(o => new { o.Id, o.Name, o.Ort }).ToListAsync(abbruch);
        var verwendung = (await VerwendungAsync(abbruch)).ToLookup(v => v.OrganisationId);
        return [.. alle.Select(o => new Organisationszeile(o.Id, o.Name, o.Ort,
            [.. verwendung[o.Id].GroupBy(v => v.Tabelle).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{Lesbar(g.Key)} ({g.Sum(v => v.Anzahl)})")]))];
    }

    /// <summary>Neuer Name oder Ort, z. B. nach einer Fusion oder wenn der Name falsch erfasst war. Gilt überall, auch rückwirkend: eine Organisation hat nur einen Namen.</summary>
    public async Task<NaechsteSchritte> UmbenennenAsync(Guid id, string name, string? ort, CancellationToken abbruch = default)
    {
        (await DarfPflegenAsync(abbruch)).Sicherstellen();
        var o = await db.Q<Organisation>().FirstOrDefaultAsync(x => x.Id == id, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diese Organisation gibt es nicht.");
        name = name?.Trim() ?? string.Empty;
        ort = string.IsNullOrWhiteSpace(ort) ? null : ort.Trim();
        if (name.Length is < 2 or > 200 || ort?.Length > 100)
        {
            throw new FachlicherFehler("NAME_UNGUELTIG", "Bitte einen Namen mit 2 bis 200 Zeichen angeben, den Ort mit höchstens 100.");
        }

        if (o.Name == name && o.Ort == ort)
        {
            return NaechsteSchritte.Mit("Es hat sich nichts geändert.");
        }

        var gleich = Suchtext.Normalisieren(name);
        var andere = await db.Q<Organisation>().Where(x => x.Id != id).Select(x => new { x.Name, x.Ort }).ToListAsync(abbruch);
        if (andere.Any(x => Suchtext.Normalisieren(x.Name) == gleich))
        {
            throw new FachlicherFehler("SCHON_VORHANDEN", $"„{name}“ gibt es schon. Namen müssen eindeutig sein, weil Meldungen und Einladungen Organisationen am Namen wiederfinden.");
        }

        var bisher = o.Ort is null ? o.Name : $"{o.Name} ({o.Ort})";
        (o.Name, o.Ort) = (name, ort);
        o.GeaendertVon(db.NeuerVorgang("Organisation umbenannt", ausfuehrung, zeit, $"vorher: {bisher}"));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Heißt jetzt „{name}“{(ort is null ? "" : $" ({ort})")}, überall, wo sie vorkommt.");
    }

    /// <summary>Klassenname mit Umlauten, z. B. „Verbandszugehoerigkeit“ → „Verbandszugehörigkeit“ (nicht nach q, e, a: „Quelle“, „Steuer“).</summary>
    internal static string Lesbar(string typ) =>
        System.Text.RegularExpressions.Regex.Replace(typ, "(?<![qQeEaA])(ae|oe|ue)", m => m.Value switch { "ae" => "ä", "oe" => "ö", _ => "ü" });

    private sealed record Treffer(string Tabelle, Guid OrganisationId, int Anzahl);

    private async Task<List<Treffer>> VerwendungAsync(CancellationToken abbruch)
    {
        var verweise = db.Model.GetEntityTypes().Where(e => Datenbank.Entitaetstypen.Contains(e.ClrType))
            .SelectMany(e => e.GetForeignKeys().Where(f => f.PrincipalEntityType.ClrType == typeof(Organisation) && f.Properties.Count == 1)
                .Select(f => (Name: e.ClrType.Name, Tabelle: e.GetTableName()!, Spalte: f.Properties[0].GetColumnName(),
                    Aktuell: typeof(BitemporaleVersion).IsAssignableFrom(e.ClrType) ? " AND \"ErsetztDurchId\" IS NULL" : "")))
            .ToList();
        if (verweise.Count == 0)
        {
            return [];
        }

        var sql = string.Join("\nUNION ALL\n", verweise.Select(v =>
            $"SELECT '{v.Name}' AS \"Tabelle\", \"{v.Spalte}\" AS \"OrganisationId\", count(*)::int AS \"Anzahl\" FROM \"{v.Tabelle}\" WHERE \"{v.Spalte}\" IS NOT NULL{v.Aktuell} GROUP BY \"{v.Spalte}\""));
        return await db.Database.SqlQuery<Treffer>(FormattableStringFactory.Create(sql)).ToListAsync(abbruch);
    }
}
