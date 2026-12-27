using CorePerfect.Kataloge;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Repertoire;

namespace VereinPerfekt.Application.Repertoire;

/// <summary>Fremder Katalog mit Titeldaten gedruckter Noten und Texte (FA-2714). Ohne Adapter bleibt die Eingabe von Hand.</summary>
public interface IWerkkatalog
{
    /// <summary>Für die Oberfläche, z. B. „Deutsche Nationalbibliothek“.</summary>
    string Name { get; }

    /// <exception cref="KatalogException">Nicht erreichbar.</exception>
    Task<IReadOnlyList<Katalogtreffer>> SuchenAsync(Katalogbestand bestand, string titel, string? urheber, CancellationToken abbruch = default);
}

/// <param name="Angaben">Vorbelegung für das Formular; gespeichert wird erst, wenn jemand sie geprüft hat.</param>
/// <param name="WerkId">Diese Ausgabe steht schon im Repertoire.</param>
public sealed record Katalogvorschlag(Katalogtreffer Treffer, Werkangaben Angaben, Guid? WerkId);

/// <summary>Sucht Werke im Katalog und schlägt die Angaben vor (UC-2701, FA-2714). Speichert nichts; übertragen werden nur Titel und Urheber aus der Eingabe.</summary>
public sealed class KatalogDienst(Datenbank db, WerkDienst werke, IEnumerable<IWerkkatalog> kataloge)
{
    private readonly IWerkkatalog? katalog = kataloge.FirstOrDefault();

    /// <summary>Name des eingerichteten Katalogs; leer = keiner.</summary>
    public string? Name => katalog?.Name;

    public async Task<IReadOnlyList<Katalogvorschlag>> SuchenAsync(Werkart art, string? titel, string? urheber, CancellationToken abbruch = default)
    {
        (await werke.DarfPflegenAsync(abbruch)).Sicherstellen();
        if (katalog is null)
        {
            throw new FachlicherFehler("KEIN_KATALOG", "Es ist kein Katalog eingerichtet. Bitte die Angaben von Hand eintragen.");
        }

        if (titel is null || titel.Count(char.IsLetterOrDigit) < 3 || titel.Length > 200 || urheber?.Length > 100)
        {
            throw new FachlicherFehler("TITEL_FEHLT", "Bitte mindestens drei Buchstaben des Titels angeben.");
        }

        IReadOnlyList<Katalogtreffer> treffer;
        try
        {
            treffer = await katalog.SuchenAsync(art == Werkart.Musik ? Katalogbestand.Noten : Katalogbestand.Texte, titel.Trim(), string.IsNullOrWhiteSpace(urheber) ? null : urheber.Trim(), abbruch);
        }
        catch (KatalogException)
        {
            throw new FachlicherFehler("KATALOG_GESTOERT", "Der Katalog ist gerade nicht erreichbar. Bitte später noch einmal suchen oder die Angaben von Hand eintragen.");
        }

        var kennungen = treffer.Select(t => t.Kennung).ToList();
        var vorhanden = (await db.Q<Werk>().Where(w => w.BeendetDurchId == null && kennungen.Contains(w.Katalogkennung!)).Select(w => new { w.Katalogkennung, w.Id }).ToListAsync(abbruch)).ToLookup(w => w.Katalogkennung, w => (Guid?)w.Id);
        return treffer.Select(t => new Katalogvorschlag(t, Angaben(art, t), vorhanden[t.Kennung].FirstOrDefault())).ToList();
    }

    private static Werkangaben Angaben(Werkart art, Katalogtreffer t) => new(art, Kurz(t.Titel, 200), Kurz(t.Untertitel, 200), null, null, Kurz(t.Verlag, 200), Kurz(t.Verlagsnummer, 50), Kurz(t.Standardnummer, 30), t.Jahr, null, null, null,
        t.Personen.Select(p => (Art: Beitrag(p.Rolle), p.Nachname, p.Vorname)).Where(p => p.Art is not null).Select(p => new Beitragsangabe(p.Art!.Value, Kurz(p.Nachname, 100), Kurz(p.Vorname, 100))).ToList(), t.Kennung);

    private static Beitragsart? Beitrag(Katalogrolle rolle) => rolle switch
    {
        Katalogrolle.Komposition => Beitragsart.Komposition,
        Katalogrolle.Bearbeitung => Beitragsart.Bearbeitung,
        Katalogrolle.Text => Beitragsart.Text,
        Katalogrolle.Uebersetzung => Beitragsart.Uebersetzung,
        Katalogrolle.Choreografie => Beitragsart.Choreografie,
        _ => null,
    };

    private static string? Kurz(string? text, int hoechstens) => text?.Length > hoechstens ? text[..(hoechstens - 1)] + "…" : text;
}
