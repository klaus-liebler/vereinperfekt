using System.Reflection;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Application.Tests;

/// <summary>Architekturregeln des Datenmodells (Muster SchulPerfekt).</summary>
public class DatenmodellTests
{
    [Fact]
    public void Jede_Id_Spalte_hat_ein_Ziel_oder_ist_bewusst_polymorph()
    {
        var offen = Datenbank.Entitaetstypen
            .SelectMany(t => t.GetProperties().Where(p => p.Name.EndsWith("Id", StringComparison.Ordinal) && p.Name != "Id"
                                                          && p.Name is not nameof(BitemporaleVersion.ErfasstDurchId) and not nameof(BitemporaleVersion.ErsetztDurchId)
                                                          && (p.PropertyType == typeof(Guid) || p.PropertyType == typeof(Guid?)))
                .Where(p => Fremdschluessel.Ziel(t, p.Name) is null && !Fremdschluessel.Polymorph.Contains(p.Name))
                .Select(p => $"{t.Name}.{p.Name}"))
            .ToList();
        offen.ShouldBeEmpty();
    }

    [Fact]
    public void Bitemporale_Tabellen_nennen_ihren_Schluessel()
    {
        var ohne = Datenbank.Entitaetstypen.Where(t => typeof(BitemporaleVersion).IsAssignableFrom(t))
            .Where(t => t.GetCustomAttribute<ZeitlichkeitAttribute>()!.Art != Zeitlichkeitsart.Bitemporal
                        || t.GetCustomAttribute<ZeitlichkeitAttribute>()!.Schluessel.Count == 0)
            .Select(t => t.Name).ToList();
        ohne.ShouldBeEmpty();
    }

    [Fact]
    public void Keine_JSON_oder_Listen_Spalten()
    {
        var listen = Datenbank.Entitaetstypen.SelectMany(t => t.GetProperties()
                .Where(p => p.PropertyType != typeof(string) && typeof(System.Collections.IEnumerable).IsAssignableFrom(p.PropertyType))
                .Select(p => $"{t.Name}.{p.Name}"))
            .Except(Dateien).ToList();
        listen.ShouldBeEmpty();
    }

    /// <summary>Dateien: ein unteilbarer Wert, keine Liste. Jede weitere Spalte hier einzeln nennen und begründen.</summary>
    private static readonly string[] Dateien = ["Notfallplan.Geheiminhalt", "Buchungsbeleg.Inhalt", "Ausschreibung.Inhalt", "Zuwendungsbestaetigung.Inhalt", "Pruefbericht.Inhalt", "Versammlungsunterlage.Inhalt", "Versammlungsprotokoll.Inhalt", "Protokollunterschrift.Bild", "Unterschriftsbild.Bild",
        "Klang.Inhalt", "Bild.Inhalt", "Rechnung.Inhalt", "Dateiversion.Inhalt", "Meldevorlage.Inhalt",
        "Stimmurne.OeffentlicherSchluessel", "Stimmurne.GeheimerSchluessel", "Stimmvermerk.Verdeckt", "Stimmvermerk.Unterschrift", "Stimmnachweis.Nummer", "Stimmnachweis.Unterschrift"];   // Schlüssel und Unterschriften (WK-1121)

    private static Zeitlichkeitsart Art(Type t) => t.GetCustomAttribute<ZeitlichkeitAttribute>()!.Art;

    /// <summary>Technische Protokolle mit eigenem Zeitpunkt (ein Vorgang je Zeile brächte nur Masse).</summary>
    private static readonly HashSet<string> TechnischeProtokolle = ["Sicherheitsereignis", "Zustellversuch"];

    /// <summary>Unterzeilen eines Ereignisses, die dessen Vorgang teilen (gehören zu genau einer Zeile mit Vorgang).</summary>
    private static readonly HashSet<string> Unterzeilen = ["Abrechnungsposition", "Abwesenheitsreihe", "Antragsabteilung", "Antragseinwilligung", "Bestaetigungsposition", "Checklistenpunkt", "Einladungsempfaenger", "Forderungsposition", "Frageaufteilung", "Fragefilter", "Fremdtabellenzeile", "Gruppeneinteilung", "Importspalte", "Kassenzaehlung", "Kontoumsatz", "Lastschrift", "Losentscheidplatz", "Nachrichtenempfaenger", "Rundschreibenbild",
        "Stimmvermerk", "Stimmnachweis", "Stimmzettel", "Stimmkreuz"];   // bewusst ohne Vorgang: geheime Wahl (FA-1202)

    [Fact]
    public void Jede_Tabelle_hat_eine_ehrliche_Zeitlichkeit()
    {
        Datenbank.Entitaetstypen.Where(t => t.GetCustomAttribute<ZeitlichkeitAttribute>() is null).Select(t => t.Name).ToList().ShouldBeEmpty();
        // Arbeitsdaten tragen Anlage und Änderung als Vorgang; Ereignisse ihren Vorgang (Ausnahmen: technische Protokolle und Unterzeilen)
        Datenbank.Entitaetstypen.Where(t => Art(t) == Zeitlichkeitsart.Arbeitsdaten && !typeof(Arbeitsdatensatz).IsAssignableFrom(t))
            .Select(t => t.Name).ToList().ShouldBeEmpty();
        Datenbank.Entitaetstypen.Where(t => Art(t) == Zeitlichkeitsart.Ereignis && t != typeof(Vorgang) && !typeof(Ereignissatz).IsAssignableFrom(t)
                                            && !TechnischeProtokolle.Contains(t.Name) && !Unterzeilen.Contains(t.Name))
            .Select(t => t.Name).ToList().ShouldBeEmpty();
    }

    [Fact]
    public void Zeitpunkt_handelnde_Person_und_Grund_stehen_nur_im_Vorgang()
    {
        var doppelt = Datenbank.Entitaetstypen.Where(t => t != typeof(Vorgang) && !TechnischeProtokolle.Contains(t.Name))
            .SelectMany(t => t.GetProperties().Where(p => p.CanWrite && p.DeclaringType != typeof(BitemporaleVersion)
                                                          && (p.Name is "Zeitpunkt" or "Grund" or "HandelndePersonId"
                                                              || p.PropertyType == typeof(DateTimeOffset) || p.PropertyType == typeof(DateTimeOffset?)))
                .Select(p => $"{t.Name}.{p.Name}"))
            .Except(FachlicheZeitpunkte).ToList();
        doppelt.ShouldBeEmpty();
    }

    /// <summary>„Duplizieren ohne Live-Daten“ (FA-1405) kopiert diese Tabellen …</summary>
    private static readonly string[] Struktur = ["Veranstaltung", "Programmpunkt", "Turnier", "Turnierkriterium", "Hinweisfolie", "Folienplanschritt", "Hallenregie", "Jinglezuordnung", "Versammlung", "Tagesordnungspunkt", "Vertraulichkeit", "Aufgabe", "Schicht", "Servicestelle", "Speiseangebot", "Vorlagenanwendung", "Lauf", "Laufrabatt", "Laufwettbewerb", "Startpreis", "Kartenverkauf", "Kartenpreis", "Programmfolge"];

    /// <summary>… und diese nicht: Personen, Anmeldungen, Ergebnisse, Nachweise und Zugänge.</summary>
    private static readonly string[] Livedaten = ["Veranstaltungsleitung", "Einladung", "Rueckmeldung", "Schichtzusage", "Helferanfrage", "Auswaertsteilnahme", "Fahrangebot", "Fahrteinwilligung", "Fremdwettbewerb", "Mitfahrgesuch", "Fundsache", "Verlustmeldung", "Zugangslink", "Turniermannschaft", "Losprotokoll", "Spiel",
        "Versammlungsteilnahme", "Versammlungsfunktion", "Abstimmung", "Versammlungsprotokoll", "Versammlungsunterlage", "Versammlungsantrag", "Versammlungseinladung", "Laufstart", "Karte", "Vorverkaufsstelle", "Sponsoreinblendung", "Durchsage", "Klangeinsatz", "Musikmeldung", "Terminstand", "Auslage", "Buchung", "Planposten", "Vormerkung", "Raumreservierung"];

    /// <summary>Eine neue Tabelle an einer Veranstaltung muss sich entscheiden, sonst fehlt sie beim Duplizieren unbemerkt.</summary>
    [Fact]
    public void Tabellen_einer_Veranstaltung_sind_Struktur_oder_Live_Daten()
    {
        string[] teile = ["Veranstaltung", "Programmpunkt", "Turnier", "Versammlung", "Tagesordnungspunkt", "Aufgabe", "Schicht", "Servicestelle", "Lauf", "Laufwettbewerb", "Kartenverkauf"];
        var tabellen = Datenbank.Entitaetstypen.Where(t => t.GetProperties().Any(p => p.Name.EndsWith("Id", StringComparison.Ordinal) && p.Name != "Id" && Fremdschluessel.Ziel(t, p.Name) is { } ziel && teile.Contains(ziel.Name)))
            .Select(t => t.Name).Order().ToList();
        tabellen.ShouldBe(Struktur.Concat(Livedaten).Order().ToList());
    }

    /// <summary>Zeitpunkte, die etwas in der Welt beschreiben und nicht, wann jemand etwas eingetragen hat.</summary>
    private static readonly string[] FachlicheZeitpunkte =
    [
        "Fundsache.GefundenAm", "Inventarreservierung.Beginn", "Inventarreservierung.Ende", "Raumreservierung.Beginn", "Raumreservierung.Ende", "Verlustmeldung.VerlorenAm", "Spiel.Beginn", "Spielablauf.Geschehen", "Turnier.Meldeschluss",
        "Lauf.MeldungAb", "Lauf.Meldeschluss", "Kartenverkauf.VerkaufAb", "Kartenverkauf.VerkaufBis", "Hinweisfolie.SichtbarAb", "Hinweisfolie.SichtbarBis",
    ];
}
