using System.Reflection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Application.Daten;

/// <summary>
/// Datenzugriff der Anwendung (Port, Muster SchulPerfekt). Das Modell entsteht per Konvention aus allen Fachklassen mit
/// <see cref="ZeitlichkeitAttribute"/>; Fremdschlüssel werden aus den Namen der Id-Spalten abgeleitet (<see cref="Fremdschluessel"/>).
/// PostgreSQL-Besonderheiten (Ausschlussbedingungen, Collation) ergänzt die Infrastruktur.
/// </summary>
public abstract class Datenbank(DbContextOptions optionen)
    : Microsoft.AspNetCore.Identity.EntityFrameworkCore.IdentityUserContext<CorePerfect.Sicherheit.Anmeldekonto, Guid,
        IdentityUserClaim<Guid>, IdentityUserLogin<Guid>, IdentityUserToken<Guid>, IdentityUserPasskey<Guid>>(optionen)
{
    public static IReadOnlyList<Type> Entitaetstypen { get; } = typeof(Vorgang).Assembly.GetTypes()
        .Where(t => t is { IsClass: true, IsAbstract: false } && t.GetCustomAttribute<ZeitlichkeitAttribute>() is not null)
        .OrderBy(t => t.FullName, StringComparer.Ordinal)
        .ToList();

    public IQueryable<T> Q<T>() where T : class => Set<T>();

    /// <summary>Legt den Vorgang einer schreibenden Aktion an (wer, wann, über welchen Kanal, warum) und merkt ihn zum Speichern vor.</summary>
    public Vorgang NeuerVorgang(string art, Kern.IAusfuehrung ausfuehrung, TimeProvider zeit, string? grund = null, Guid? zugangslink = null)
    {
        ArgumentNullException.ThrowIfNull(ausfuehrung);
        ArgumentNullException.ThrowIfNull(zeit);
        var vorgang = Vorgang.Neu(art, zeit.GetUtcNow(), zugangslink is null ? ausfuehrung.Kanal : Kanal.Zugangslink, ausfuehrung.PersonId,
            string.IsNullOrWhiteSpace(grund) ? null : grund.Trim(), zugangslink: zugangslink);
        Add(vorgang);
        return vorgang;
    }

    /// <summary>Vorgang der Automatik: ohne handelnde Person, mit der Regel, die gehandelt hat.</summary>
    public Vorgang AutomatikVorgang(string art, string regel, TimeProvider zeit)
    {
        ArgumentNullException.ThrowIfNull(zeit);
        var vorgang = Vorgang.Neu(art, zeit.GetUtcNow(), Kanal.Automatik, regel: regel);
        Add(vorgang);
        return vorgang;
    }

    /// <summary>
    /// Sperre bis zum Ende der laufenden Transaktion, z. B. für fortlaufende Nummern (zwei gleichzeitige Aufnahmen bekommen nicht dieselbe
    /// Mitgliedsnummer). Ohne Transaktion wirkungslos; der Anbieter setzt sie um.
    /// </summary>
    public virtual Task SperrenAsync(string schluessel, CancellationToken abbruch = default) => Task.CompletedTask;

    /// <summary>
    /// Vergisst alles Geladene und nicht Gespeicherte. Eine offene Seite behält ihre Datenbankverbindung; ohne diesen Schnitt sähe ihre nächste Aktion
    /// veraltete Zeilen und speicherte Reste einer abgelehnten mit. Aufzurufen am Anfang einer schreibenden Aktion.
    /// </summary>
    public void NeuBeginnen() => ChangeTracker.Clear();

    /// <summary>
    /// Während des Anonymisierens (FA-221) darf ausnahmsweise gelöscht und geschwärzt werden, auch in bitemporalen Versionen; nur
    /// <c>DatenschutzDienst</c> setzt das, und nur für das nächste Speichern.
    /// </summary>
    internal bool Datenschutzloeschung { get; set; }

    /// <summary>Aktuelle Versionen (aktueller Wissensstand), gültig am Tag.</summary>
    public IQueryable<T> Gueltig<T>(DateOnly tag) where T : BitemporaleVersion =>
        Set<T>().Where(v => v.ErsetztDurchId == null && v.GueltigVon <= tag && (v.GueltigBis == null || tag < v.GueltigBis));

    /// <summary>Stichtagsabfrage: gültig am Tag, bekannt zum Zeitpunkt (bitemporal).</summary>
    public IQueryable<T> AlsStichtag<T>(DateOnly tag, DateTimeOffset bekanntAm) where T : BitemporaleVersion =>
        Set<T>().Where(v => v.GueltigVon <= tag && (v.GueltigBis == null || tag < v.GueltigBis)
                            && v.ErfasstDurch.Zeitpunkt <= bekanntAm
                            && (v.ErsetztDurch == null || bekanntAm < v.ErsetztDurch.Zeitpunkt));

    /// <summary>Aktuelle Versionen, die den Zeitraum [von, bis) überschneiden.</summary>
    public IQueryable<T> Ueberschneidend<T>(DateOnly von, DateOnly? bis) where T : BitemporaleVersion =>
        Set<T>().Where(v => v.ErsetztDurchId == null && (bis == null || v.GueltigVon < bis) && (v.GueltigBis == null || von < v.GueltigBis));

    /// <summary>Wendet eine Änderung aus <see cref="Zeitachse"/> an (ersetzte Versionen sind schon markiert).</summary>
    public void Anwenden<T>(Zeitachse.Aenderung<T> aenderung) where T : BitemporaleVersion
    {
        ArgumentNullException.ThrowIfNull(aenderung);
        Set<T>().AddRange(aenderung.Neu);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        Zeitlichkeitswaechter.Pruefen(ChangeTracker);
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        Zeitlichkeitswaechter.Pruefen(ChangeTracker);
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        // Aufzählungen als Text: lesbar in der Datenbank und robust gegen Umsortieren.
        configurationBuilder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(60);
        configurationBuilder.Properties<decimal>().HavePrecision(12, 4);
        // Zeitpunkte immer in UTC speichern (Q-12).
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UtcKonverter>();
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        base.OnModelCreating(builder);   // ASP.NET Core Identity (Baustein „Anmeldung“ aus coreperfect)
        CorePerfect.Sicherheit.AnmeldeModell.Konfigurieren(builder);
        foreach (var typ in Entitaetstypen)
        {
            var e = builder.Entity(typ);
            e.ToTable(typ.Name);
            if (typeof(BitemporaleVersion).IsAssignableFrom(typ))
            {
                var schluessel = typ.GetCustomAttribute<ZeitlichkeitAttribute>()!.Schluessel;
                if (schluessel.Count > 0)
                {
                    e.HasIndex(schluessel.ToArray());
                }
            }

            foreach (var p in typ.GetProperties().Where(p => p.CanWrite && (p.PropertyType == typeof(Guid) || p.PropertyType == typeof(Guid?))))
            {
                if (p.Name == "Id")
                {
                    continue;
                }

                if (Fremdschluessel.Zusammengesetzt.Contains((typ.Name, p.Name)))
                {
                    continue;   // unten als Schlüssel über zwei Spalten
                }

                var ziel = Fremdschluessel.Ziel(typ, p.Name);
                if (ziel is null)
                {
                    e.HasIndex(p.Name);
                    continue;
                }

                // Mit Navigationseigenschaft (z. B. ErfasstDurch, Vorgang, AngelegtDurch) über diese, sonst ohne.
                var navigation = typ.GetProperty(p.Name[..^2]);
                var beziehung = navigation is not null && navigation.PropertyType == ziel ? e.HasOne(ziel, navigation.Name) : e.HasOne(ziel);
                beziehung.WithMany().HasForeignKey(p.Name).OnDelete(DeleteBehavior.Restrict);
            }

            foreach (var p in typ.GetProperties().Where(p => p.CanWrite && p.PropertyType == typeof(string)))
            {
                if (!Fremdschluessel.LangeTexte.Contains(p.Name))
                {
                    e.Property(p.Name).HasMaxLength(400);
                }
            }
        }

        // Fachliche Eindeutigkeiten
        builder.Entity<Domain.Verein.Mitgliedsnummer>().HasIndex(m => m.Nummer).IsUnique();     // FA-203: nie wiederverwendet
        builder.Entity<Domain.Verein.Mitgliedsnummer>().HasIndex(m => m.PersonId).IsUnique();
        builder.Entity<Domain.Personen.Sorgebeziehung>().HasIndex(s => new { s.KindId, s.PersonId }).IsUnique();
        builder.Entity<Domain.Personen.Dublettenentscheidung>().HasIndex(d => new { d.PersonId, d.AnderePersonId }).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Personen.Dublettenentscheidung>().HasIndex(d => d.PersonId).IsUnique()            // eine Person geht nur in einer anderen auf
            .HasFilter("\"Art\" = 'Zusammengefuehrt' AND \"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Verein.Einheitsangaben>().ToTable(t => t.HasCheckConstraint("Einheitsangaben_Termin", "num_nonnulls(\"Terminname\", \"Terminmehrzahl\", \"Terminartikel\") IN (0, 3)"));
        builder.Entity<Domain.Verein.Einheitsangaben>().ToTable(t => t.HasCheckConstraint("Einheitsangaben_Praegung", "\"Praegung\" IS NULL OR \"Art\" NOT IN ('Verein', 'Gremium')"));
        builder.Entity<Domain.Personen.Dublettenentscheidung>().ToTable(t => t.HasCheckConstraint("Dublettenentscheidung_Paar",
            "\"PersonId\" <> \"AnderePersonId\" AND (\"Art\" <> 'Verschieden' OR \"PersonId\" < \"AnderePersonId\")"));
        builder.Entity<Domain.Identitaet.Zugang>().HasIndex(z => z.Kennung).IsUnique();
        builder.Entity<Domain.Identitaet.Zugang>().HasIndex(z => z.PersonId).IsUnique();
        builder.Entity<Domain.Identitaet.Sicherheitsereignis>().HasIndex(e => e.Zeitpunkt);
        builder.Entity<Vorgang>().HasIndex(v => v.Zeitpunkt);   // Änderungsprotokoll: Zeitraum und Reihenfolge
        builder.Entity<Domain.Identitaet.Zugangslink>().HasIndex(z => z.CodeHash).IsUnique();
        builder.Entity<Domain.Identitaet.Zugangslink>().HasIndex(z => z.PersonId).IsUnique()                    // ein gültiger Kalender-Link je Person
            .HasFilter("\"Art\" = 'Kalender' AND \"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Identitaet.Zugangslink>().HasIndex(z => new { z.TurnierId, z.Feld }).IsUnique()   // ein gültiger Link je Feld
            .HasFilter("\"Art\" = 'Feld' AND \"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Turniere.Turnier>().HasIndex(t => t.Monitorcode).IsUnique();
        builder.Entity<Domain.Turniere.Losprotokoll>().HasIndex(l => l.TurnierId).IsUnique()                    // eine Gruppenauslosung je Turnier
            .HasFilter("\"Zweck\" = 'Gruppeneinteilung'");
        builder.Entity<Domain.Turniere.Gruppeneinteilung>().HasIndex(g => new { g.LosprotokollId, g.TurniermannschaftId }).IsUnique();
        builder.Entity<Domain.Turniere.Losentscheidplatz>().HasIndex(p => new { p.LosprotokollId, p.TurniermannschaftId }).IsUnique();
        builder.Entity<Domain.Turniere.Spiel>().HasIndex(s => new { s.TurnierId, s.Nummer }).IsUnique();
        builder.Entity<Domain.Turniere.Folienplanschritt>().HasIndex(f => new { f.TurnierId, f.Feld, f.Position }).IsUnique();
        builder.Entity<Domain.Turniere.Turnierkriterium>().HasIndex(k => new { k.TurnierId, k.Position }).IsUnique();
        builder.Entity<Domain.Turniere.Kadereintrag>().HasIndex(k => new { k.AuswaertsteilnahmeId, k.PersonId }).IsUnique()
            .HasFilter("\"AuswaertsteilnahmeId\" IS NOT NULL AND \"PersonId\" IS NOT NULL");
        builder.Entity<Domain.Antraege.Antragsentscheidung>().HasIndex(x => x.MitgliedsantragId).IsUnique();     // eine Entscheidung je Antrag
        builder.Entity<Domain.Antraege.Antragsabteilung>().HasIndex(x => new { x.MitgliedsantragId, x.EinheitId }).IsUnique();
        builder.Entity<Domain.Antraege.Einbettungsseite>().HasIndex(x => x.Adresse).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Auswaerts.Auswaertsteilnahme>().HasIndex(a => a.VeranstaltungId).IsUnique();
        builder.Entity<Domain.Auswaerts.Fahrteinwilligung>().HasIndex(e => new { e.KindId, e.VeranstaltungId }).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL").HasAnnotation("Npgsql:NullsDistinct", false);
        builder.Entity<Domain.Auswaerts.Mitfahrt>().HasIndex(m => m.MitfahrgesuchId).IsUnique()                  // ein Auto je Gesuch
            .HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Fundbuero.Fundsachenausgabe>().HasIndex(a => a.FundsacheId).IsUnique();           // eine Übergabe je Fundsache
        builder.Entity<Domain.Kommunikation.Nachrichtenempfaenger>().HasIndex(e => new { e.GruppennachrichtId, e.PersonId, e.FuerPersonId }).IsUnique();
        builder.Entity<Domain.Kommunikation.Lesebestaetigung>().HasIndex(l => new { l.GruppennachrichtId, l.PersonId }).IsUnique();
        builder.Entity<Domain.Teilhabe.Teilhabeangabe>().HasIndex(a => new { a.PersonId, a.Art, a.VorgangId }).IsUnique();     // eine Fassung je Art und Vorgang
        builder.Entity<Domain.Teilhabe.Teilhabefreigabe>().HasIndex(f => new { f.PersonId, f.EinheitId }).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Termine.Gruppentermin>().HasIndex(g => new { g.RegelterminId, g.Datum }).IsUnique()               // eine Abweichung je Tag
            .HasFilter("\"RegelterminId\" IS NOT NULL");
        builder.Entity<Domain.Termine.Gast>().HasIndex(g => new { g.EinheitId, g.MitgliedsantragId }).IsUnique();
        builder.Entity<Domain.Termine.Gastbesuch>().HasIndex(b => new { b.GruppenterminId, b.GastId }).IsUnique();
        builder.Entity<Domain.Termine.Anwesenheit>().HasIndex(a => new { a.GruppenterminId, a.PersonId }).IsUnique();           // je Person ein Eintrag je Termin
        builder.Entity<Domain.Termine.Vertretungsanfrage>().HasIndex(a => new { a.GruppenterminId, a.PersonId }).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Termine.Vertretungsanfrage>().HasIndex(a => a.GruppenterminId, "Vertretungsanfrage_eine_Zusage").IsUnique()       // eine Vertretung je Termin
            .HasFilter("\"Antwort\" = 'Zusage' AND \"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Ablage.Ordner>().ToTable(t => t.HasCheckConstraint("Ordner_Wo", "num_nonnulls(\"EinheitId\", \"UebergeordneterOrdnerId\") = 1"));
        builder.Entity<Domain.Ablage.Datei>().ToTable(t => t.HasCheckConstraint("Datei_Wo", "num_nonnulls(\"EinheitId\", \"OrdnerId\") = 1"));
        builder.Entity<Domain.Ablage.Dateiversion>().HasIndex(v => new { v.DateiId, v.Nummer }).IsUnique();
        builder.Entity<Domain.Ablage.Dateifreigabe>().HasIndex(f => f.CodeHash).IsUnique();
        builder.Entity<Domain.Termine.Abwesenheitsreihe>().HasIndex(r => new { r.AbwesenheitId, r.PersonId }).IsUnique();
        builder.Entity<Domain.Termine.Besetzungsposten>().HasIndex(p => new { p.EinheitId, p.Name }).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Termine.Besetzung>().HasIndex(b => new { b.BesetzungspostenId, b.PersonId, b.ProbenabschnittId }).IsUnique().HasAnnotation("Npgsql:NullsDistinct", false).HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Termine.Besetzungsposten>().ToTable(t => t.HasCheckConstraint("Besetzungsposten_Bedarf",
            "\"Mindestzahl\" BETWEEN 0 AND 200 AND (\"Wunschzahl\" IS NULL OR (\"Wunschzahl\" >= \"Mindestzahl\" AND \"Wunschzahl\" BETWEEN 1 AND 200))"));
        builder.Entity<Domain.Termine.Abschnittsposten>().ToTable(t => t.HasCheckConstraint("Abschnittsposten_Bedarf",
            "(\"Mindestzahl\" IS NULL OR \"Mindestzahl\" BETWEEN 0 AND 200) AND (\"Wunschzahl\" IS NULL OR (\"Mindestzahl\" IS NOT NULL AND \"Wunschzahl\" >= \"Mindestzahl\" AND \"Wunschzahl\" BETWEEN 1 AND 200))"));
        builder.Entity<Domain.Termine.Probenabschnitt>().HasIndex(a => new { a.EinheitId, a.WerkId, a.Titel }).IsUnique().HasAnnotation("Npgsql:NullsDistinct", false).HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Termine.Probenabschnitt>().ToTable(t => t.HasCheckConstraint("Probenabschnitt_Was", "num_nonnulls(\"Titel\", \"WerkId\") > 0"));
        builder.Entity<Domain.Termine.Abschnittsposten>().HasIndex(a => new { a.ProbenabschnittId, a.BesetzungspostenId }).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Termine.Terminabschnitt>().HasIndex(a => new { a.GruppenterminId, a.ProbenabschnittId }).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Finanzen.Forderung>().HasIndex(f => f.Nummer).IsUnique();
        builder.Entity<Domain.Finanzen.Forderung>().HasIndex(f => new { f.BeitragslaufId, f.ZahlerPersonId }).IsUnique();       // je Lauf eine Forderung pro Person
        builder.Entity<Domain.Finanzen.Forderung>().ToTable(t => t.HasCheckConstraint("Forderung_Zahler",
            "num_nonnulls(\"ZahlerPersonId\", \"BestellungId\", \"OrganisationId\") = 1 AND (\"ZahlerPersonId\" IS NOT NULL OR \"BeitragslaufId\" IS NULL)"));
        builder.Entity<Domain.Finanzen.Forderungsposition>().ToTable(t => t.HasCheckConstraint("Forderungsposition_Wofuer",
            "(\"Art\" = 'Ware') = (\"ArtikelpostenId\" IS NOT NULL) AND num_nonnulls(\"LaufstartId\", \"TurniermannschaftId\", \"KarteId\", \"ArtikelpostenId\", \"SponsoringvertragId\") + num_nonnulls(\"PersonId\") BETWEEN (CASE WHEN \"Art\" = 'Versand' THEN 0 ELSE 1 END) AND (CASE WHEN \"Art\" = 'Ware' THEN 2 ELSE 1 END) AND (\"Art\" = 'Ruecklastschrift') = (\"LastschriftId\" IS NOT NULL) AND (\"Art\" IN ('Startgeld', 'Spendenaufschlag')) = (num_nonnulls(\"LaufstartId\", \"TurniermannschaftId\") = 1) AND (\"Art\" = 'Eintritt') = (\"KarteId\" IS NOT NULL) AND (\"Art\" IN ('Sponsoring', 'Umsatzsteuer')) = (\"SponsoringvertragId\" IS NOT NULL) AND CASE WHEN \"Art\" IN ('Grundbeitrag', 'Abteilungsbeitrag', 'AbteilungenHoechstens', 'Aufnahmegebuehr', 'Ermaessigung', 'ErmaessigungAufnahme', 'FamilieHoechstens') THEN TRUE ELSE (\"Art\" = 'Sponsoring') = (\"LeistungAb\" IS NOT NULL) END"));
        builder.Entity<Domain.Finanzen.Forderungsstorno>().HasIndex(s => s.ForderungId).IsUnique();
        builder.Entity<Domain.Finanzen.SepaMandat>().HasIndex(m => m.Referenz).IsUnique();
        builder.Entity<Domain.Finanzen.SepaMandat>().HasIndex(m => m.PersonId).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");   // höchstens ein gültiges
        builder.Entity<Domain.Finanzen.Gutschein>().HasIndex(g => g.Code).IsUnique();
        builder.Entity<Domain.Finanzen.Gutschein>().ToTable(t => t.HasCheckConstraint("Gutschein_Nennwert", "\"NennwertCent\" > 0"));
        builder.Entity<Domain.Finanzen.Zahlung>().ToTable(t => t.HasCheckConstraint("Zahlung_Gutschein", "(\"Art\" = 'Gutschein') = (\"GutscheinId\" IS NOT NULL)"));
        builder.Entity<Domain.Finanzen.Zahlung>().HasIndex(z => z.OnlinezahlungId);   // nicht eindeutig: Scheitert eine Erstattung, kommt ihr Betrag als zweiter Eingang zurück; Doppeltes verhindert die Sperre
        builder.Entity<Domain.Finanzen.Onlinezahlung>().HasIndex(o => new { o.Anbieter, o.Referenz }).IsUnique();
        builder.Entity<Domain.Finanzen.Zahlartfreigabe>().HasIndex(f => new { f.Zweck, f.Zahlart }).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Finanzen.Buchung>().HasIndex(b => b.Nummer).IsUnique();
        builder.Entity<Domain.Finanzen.Buchung>().HasIndex(b => b.Tag);
        builder.Entity<Domain.Finanzen.Buchung>().HasIndex(b => b.StornierteBuchungId).IsUnique();
        builder.Entity<Domain.Finanzen.Buchung>().ToTable(t => t.HasCheckConstraint("Buchung_Werte",
            "\"BetragCent\" <> 0 AND (\"BuchungskategorieId\" IS NULL) = (\"KontoumsatzId\" IS NOT NULL AND \"BarkasseId\" IS NOT NULL) AND (num_nonnulls(\"EinheitId\", \"VeranstaltungId\") = 0 OR \"BuchungskategorieId\" IS NOT NULL)"));
        builder.Entity<Domain.Finanzen.Buchungskategorie>().HasIndex(k => new { k.Name, k.Sphaere }).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Finanzen.Buchungskategorie>().ToTable(t => t.HasCheckConstraint("Buchungskategorie_Spenden", "NOT \"FuerSpenden\" OR \"Sphaere\" = 'Ideell'"));
        builder.Entity<Domain.Finanzen.Spende>().HasIndex(s => s.BuchungId).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Finanzen.Spende>().ToTable(t => t.HasCheckConstraint("Spende_EinSpender", "num_nonnulls(\"SpenderPersonId\", \"OrganisationId\", \"SpenderGeloeschtDurchId\") = 1 AND (num_nonnulls(\"AuslageId\", \"VerguetungsabrechnungId\") = 0 OR \"OrganisationId\" IS NULL) AND num_nonnulls(\"AuslageId\", \"VerguetungsabrechnungId\") < 2 AND (\"VerguetungsabrechnungId\" IS NULL) = (\"AusgabeBuchungId\" IS NULL)"));
        builder.Entity<Domain.Finanzen.Spende>().HasIndex(s => s.AusgabeBuchungId).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Finanzen.Spende>().Ignore(s => s.AusVerzicht);
        builder.Entity<Domain.Finanzen.Spende>().HasIndex(s => s.AuslageId).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Finanzen.Gemeinnuetzigkeit>().ToTable(t => t.HasCheckConstraint("Gemeinnuetzigkeit_Erstattung", "(\"ErstattungLaut\" IS NULL) = (\"ErstattungSeit\" IS NULL)"));
        builder.Entity<Domain.Finanzen.Spendendank>().HasIndex(d => d.SpendeId).IsUnique();
        builder.Entity<Domain.Finanzen.Spendendank>().HasIndex(d => d.SachspendeId).IsUnique();
        builder.Entity<Domain.Finanzen.Spendendank>().ToTable(t => t.HasCheckConstraint("Spendendank_Wofuer", "num_nonnulls(\"SpendeId\", \"SachspendeId\") = 1"));
        builder.Entity<Domain.Finanzen.Sachspende>().ToTable(t => t.HasCheckConstraint("Sachspende_Werte", "num_nonnulls(\"SpenderPersonId\", \"OrganisationId\", \"SpenderGeloeschtDurchId\") = 1 AND \"WertCent\" > 0"));
        builder.Entity<Domain.Finanzen.Unterschriftsbild>().HasIndex(u => u.PersonId).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Finanzen.Zuwendungsbestaetigung>().HasIndex(z => z.Nummer).IsUnique();
        builder.Entity<Domain.Finanzen.Bestaetigungsposition>().ToTable(t => t.HasCheckConstraint("Bestaetigungsposition_Eins", "num_nonnulls(\"SpendeId\", \"SachspendeId\", \"ZahlungId\") = 1"));
        builder.Entity<Domain.Finanzen.Jahresabschluss>().HasIndex(j => j.Jahr).IsUnique();
        builder.Entity<Domain.Finanzen.Planfassung>().HasIndex(f => new { f.Jahr, f.Nummer }).IsUnique();
        builder.Entity<Domain.Finanzen.Planfassung>().HasIndex(f => f.Jahr).IsUnique().HasFilter("\"FestgelegtDurchId\" IS NULL AND \"BeendetDurchId\" IS NULL");   // höchstens ein Entwurf
        builder.Entity<Domain.Finanzen.Planfassung>().ToTable(t => t.HasCheckConstraint("Planfassung_Stand", "num_nonnulls(\"FestgelegtDurchId\", \"BeschlussId\") <> 1 AND num_nonnulls(\"FestgelegtDurchId\", \"BeendetDurchId\") < 2"));
        builder.Entity<Domain.Finanzen.Planposten>().ToTable(t => t.HasCheckConstraint("Planposten_Werte",
            "\"BetragCent\" <> 0 AND num_nonnulls(\"BuchungskategorieId\", \"Quelle\") = 1 AND (\"Quelle\" IS NULL OR \"BetragCent\" > 0)"));
        foreach (var (seite, vorzeichen) in new[] { ("Einnahme", ">"), ("Ausgabe", "<") })   // je Seite, Kategorie, Abteilung und Veranstaltung ein Posten
        {
            builder.Entity<Domain.Finanzen.Planposten>().HasIndex(p => new { p.PlanfassungId, p.BuchungskategorieId, p.Quelle, p.EinheitId, p.VeranstaltungId }, $"Planposten_eine_{seite}").IsUnique().HasAnnotation("Npgsql:NullsDistinct", false)
                .HasFilter($"\"BeendetDurchId\" IS NULL AND \"BetragCent\" {vorzeichen} 0");
        }

        builder.Entity<Domain.Finanzen.Vormerkung>().HasIndex(v => v.BuchungId).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Finanzen.Vormerkung>().ToTable(t => t.HasCheckConstraint("Vormerkung_Werte", "\"BetragCent\" <> 0"));
        builder.Entity<Domain.Finanzen.Kassenpruefung>().HasIndex(p => p.Jahr).IsUnique();
        builder.Entity<Domain.Finanzen.Pruefergebnis>().HasIndex(e => new { e.KassenpruefungId, e.PruefpunktId }).IsUnique();
        builder.Entity<Domain.Finanzen.Stichprobenposition>().HasIndex(x => new { x.StichprobeId, x.BuchungId }).IsUnique();
        builder.Entity<Domain.Finanzen.Pruefbericht>().HasIndex(b => b.KassenpruefungId).IsUnique();
        builder.Entity<Domain.Finanzen.Pruefschwelle>().ToTable(t => t.HasCheckConstraint("Pruefschwelle_Werte", "\"BarCent\" > 0 AND \"RundCent\" > 0"));
        builder.Entity<Domain.Finanzen.Kassenuebergabe>().HasIndex(u => u.KassensturzId).IsUnique();
        builder.Entity<Domain.Finanzen.Kassenuebergabe>().ToTable(t => t.HasCheckConstraint("Kassenuebergabe_Ausgang", "\"BestaetigtDurchId\" IS NULL OR \"BeendetDurchId\" IS NULL"));
        builder.Entity<Domain.Finanzen.Barkasse>().HasIndex(k => k.Name).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Finanzen.Kassenzaehlung>().HasIndex(z => new { z.KassensturzId, z.StueckCent }).IsUnique();
        builder.Entity<Domain.Finanzen.Kassenzaehlung>().ToTable(t => t.HasCheckConstraint("Kassenzaehlung_Werte", "\"Anzahl\" > 0 AND \"StueckCent\" > 0"));
        builder.Entity<Domain.Finanzen.Umsatzzuordnung>().HasIndex(z => z.ZahlungId).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");   // eine Zahlung, ein Umsatz
        builder.Entity<Domain.Finanzen.Kontoumsatz>().HasIndex(u => u.Buchungstag);
        builder.Entity<Domain.Finanzen.Kontoumsatz>().ToTable(t => t.HasCheckConstraint("Kontoumsatz_Betrag", "\"BetragCent\" <> 0"));
        builder.Entity<Domain.Finanzen.Lastschrift>().HasIndex(l => new { l.LastschriftlaufId, l.ForderungId }).IsUnique();
        builder.Entity<Domain.Versammlungen.Tagesordnungspunkt>().HasIndex(p => p.VersammlungsantragId).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Versammlungen.Tagesordnungspunkt>().HasIndex(p => p.VertagterPunktId).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Versammlungen.Versammlungsteilnahme>().HasIndex(t => new { t.VersammlungId, t.PersonId }).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Versammlungen.Versammlungsfunktion>().HasIndex(f => new { f.VersammlungId, f.Aufgabe }).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Versammlungen.Protokollunterschrift>().HasIndex(u => new { u.VersammlungsprotokollId, u.PersonId }).IsUnique();
        builder.Entity<Domain.Versammlungen.Versammlungsunterlage>().ToTable(t => t.HasCheckConstraint("Versammlungsunterlage_Herkunft", "num_nonnulls(\"Inhalt\", \"PruefberichtId\") = 1"));
        builder.Entity<Domain.Versammlungen.Stimmausschluss>().HasIndex(x => new { x.AbstimmungId, x.PersonId }).IsUnique();
        builder.Entity<Domain.Versammlungen.Abstimmungsoption>().HasIndex(o => new { o.AbstimmungId, o.Reihenfolge }).IsUnique();
        builder.Entity<Domain.Versammlungen.Abstimmungsoption>().ToTable(t => t.HasCheckConstraint("Abstimmungsoption_Art",
            "(\"Art\" = 'Person') = (\"PersonId\" IS NOT NULL) AND (\"Art\" = 'Liste') = (\"Listenname\" IS NOT NULL) AND (\"ListeId\" IS NULL OR \"Art\" = 'Person')"));
        builder.Entity<Domain.Versammlungen.Stimmurne>().HasIndex(u => u.AbstimmungId).IsUnique();
        builder.Entity<Domain.Versammlungen.Stimmurne>().HasIndex(u => u.UmfrageId).IsUnique();
        builder.Entity<Domain.Versammlungen.Stimmurne>().ToTable(t => t.HasCheckConstraint("Stimmurne_Wozu", "num_nonnulls(\"AbstimmungId\", \"UmfrageId\") = 1"));
        builder.Entity<Domain.Versammlungen.Stimmvermerk>().HasIndex(v => new { v.StimmurneId, v.PersonId }).IsUnique();   // ein Stimmzettel je Person
        builder.Entity<Domain.Versammlungen.Stimmvermerk>().ToTable(t => t.HasCheckConstraint("Stimmvermerk_Unterschrift", "(\"Verdeckt\" IS NULL) = (\"Unterschrift\" IS NULL)"));
        builder.Entity<Domain.Versammlungen.Stimmnachweis>().HasIndex(n => new { n.StimmurneId, n.Nummer }).IsUnique();   // jede Nummer zählt einmal
        builder.Entity<Domain.Versammlungen.Stimmkreuz>().HasIndex(k => new { k.StimmzettelId, k.AbstimmungsoptionId }).IsUnique();
        builder.Entity<Domain.Versammlungen.Stimmkreuz>().HasIndex(k => new { k.StimmzettelId, k.UmfragepunktId }).IsUnique();
        builder.Entity<Domain.Versammlungen.Stimmkreuz>().ToTable(t => t.HasCheckConstraint("Stimmkreuz_Wozu", "num_nonnulls(\"AbstimmungsoptionId\", \"UmfragepunktId\") = 1"));
        builder.Entity<Domain.Umfragen.Umfragepunkt>().ToTable(t => t.HasCheckConstraint("Umfragepunkt_Was", "num_nonnulls(\"Bezeichnung\", \"Tag\") = 1 AND (\"Beginn\" IS NULL OR \"Tag\" IS NOT NULL)"));
        builder.Entity<Domain.Umfragen.Umfragepunkt>().HasIndex(p => new { p.UmfrageId, p.Reihenfolge }).IsUnique();
        builder.Entity<Domain.Umfragen.Umfragepunkt>().HasIndex(p => p.UmfrageId, "Umfragepunkt_NurEinerFestgelegt").IsUnique().HasFilter("\"FestgelegtDurchId\" IS NOT NULL");
        builder.Entity<Domain.Umfragen.Umfrageantwort>().HasIndex(a => new { a.UmfragepunktId, a.PersonId }).IsUnique();
        builder.Entity<Domain.Kommunikation.Vorlagenbild>().HasIndex(v => v.BildId).IsUnique();
        builder.Entity<Domain.Formulare.Formular>().HasIndex(f => f.Code).IsUnique();
        builder.Entity<Domain.Formulare.Formular>().ToTable(t => t.HasCheckConstraint("Formular_Code", "(\"Code\" IS NULL) = (\"Kreis\" = 'Mitglieder')"));
        builder.Entity<Domain.Formulare.Formularfeld>().HasIndex(f => new { f.FormularId, f.Reihenfolge }).IsUnique();
        builder.Entity<Domain.Formulare.Formularfeld>().ToTable(t => t.HasCheckConstraint("Formularfeld_Auswahl", "(\"Auswahl\" IS NOT NULL) = (\"Art\" IN ('Auswahl', 'Mehrfach'))"));
        builder.Entity<Domain.Formulare.Formularantwort>().HasIndex(a => new { a.FormularId, a.PersonId }).IsUnique();   // öffentliche Antworten ohne Person beliebig oft
        builder.Entity<Domain.Formulare.Formularwert>().HasIndex(w => new { w.FormularantwortId, w.FormularfeldId }).IsUnique();
        builder.Entity<Domain.Versammlungen.Ordnung>().HasIndex(o => o.Name).IsUnique();
        builder.Entity<Domain.Versammlungen.Ordnung>().HasIndex(o => o.Art).IsUnique().HasFilter("\"Art\" = 'Satzung'");
        builder.Entity<Domain.Kommunikation.Fristerinnerung>().HasIndex(e => new { e.PersonId, e.Anlass, e.Stichtag }).IsUnique();
        builder.Entity<Domain.Versammlungen.Umlaufstimme>().HasIndex(s => new { s.UmlaufverfahrenId, s.PersonId }).IsUnique();
        builder.Entity<Domain.Versammlungen.Beschluss>().HasIndex(b => b.AbstimmungId).IsUnique();
        builder.Entity<Domain.Versammlungen.Beschluss>().HasIndex(b => b.UmlaufverfahrenId).IsUnique();
        builder.Entity<Domain.Versammlungen.Vertraulichkeit>().HasIndex(v => v.TagesordnungspunktId).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Versammlungen.Vertraulichkeit>().HasIndex(v => v.UmlaufverfahrenId).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Versammlungen.Vertraulichkeit>().HasIndex(v => v.BeschlussId).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Versammlungen.Einladungsempfaenger>().HasIndex(e => new { e.VersammlungseinladungId, e.PersonId, e.FuerPersonId }).IsUnique();

        builder.Entity<Domain.Auswertungen.Frageaufteilung>().HasIndex(a => new { a.AuswertungsfrageId, a.Position }).IsUnique();
        builder.Entity<Domain.Auswertungen.Frageaufteilung>().HasIndex(a => new { a.AuswertungsfrageId, a.Dimension }).IsUnique();
        builder.Entity<Domain.Auswertungen.Fragefilter>().HasIndex(f => new { f.AuswertungsfrageId, f.Dimension, f.Wert }).IsUnique();
        builder.Entity<Domain.Auswertungen.Auswertungsfrage>().HasIndex(f => f.Kennzahl);
        builder.Entity<Domain.Auswertungen.Auswertungsfrage>().ToTable(t => t.HasCheckConstraint("Auswertungsfrage_Zeitraum",
            "(\"Zeitraumart\" = 'Fest') = (\"Bis\" IS NOT NULL) AND (\"Von\" IS NULL OR \"Bis\" IS NOT NULL)"));

        // Prüfbedingungen: „genau eines von“ statt leerer Pflichtspalten (keine Spalte, die nur je nach Art etwas bedeutet, ohne dass es geprüft wird)
        builder.Entity<Domain.Kommunikation.Postausgangseintrag>().ToTable(t => t.HasCheckConstraint("Postausgangseintrag_Empfaenger",
            """
            num_nonnulls("PushaboId", "EmpfaengerPersonId", "MitgliedsantragId", "BestellungId") = 1 AND ("Weg" = 'Push') = ("PushaboId" IS NOT NULL) AND ("Weg" = 'Push') = ("Adresse" IS NULL)
            """));
        builder.Entity<Domain.Identitaet.Zugangslink>().ToTable(t => t.HasCheckConstraint("Zugangslink_Bezug",
            """
            num_nonnulls("PersonId", "TurnierId", "BestellungId", "KartenverkaufId", "VorverkaufsstelleId", "LaufId") = CASE WHEN "Art" = 'Belegung' THEN 0 ELSE 1 END AND ("RaumId" IS NULL OR "Art" = 'Belegung') AND ("Art" IN ('Kalender', 'Antwort', 'Helfen')) = ("PersonId" IS NOT NULL) AND ("Art" = 'Helfen') = ("VeranstaltungId" IS NOT NULL) AND ("Art" = 'Bestellung') = ("BestellungId" IS NOT NULL) AND ("Art" = 'Einlass') = ("KartenverkaufId" IS NOT NULL) AND ("Art" = 'Vorverkauf') = ("VorverkaufsstelleId" IS NOT NULL) AND ("Art" = 'Startunterlagen') = ("LaufId" IS NOT NULL)
            AND ("Art" = 'Feld') = ("Feld" IS NOT NULL) AND ("Art" = 'Gastverein') = ("OrganisationId" IS NOT NULL)
            AND ("Art" IN ('Antwort', 'Helfen') OR ("Art" IN ('Feld', 'Regie', 'Belegung') AND "BeendetDurchId" IS NULL) = ("CodeGeschuetzt" IS NOT NULL))
            AND ("Art" = 'Antwort') = ("EinladungId" IS NOT NULL) AND ("Art" = 'Antwort') = ("FuerPersonId" IS NOT NULL)
            """));
        builder.Entity<Domain.Regie.Hallenregie>().HasIndex(r => r.TurnierId).IsUnique();
        builder.Entity<Domain.Regie.Hallenregie>().ToTable(t => t.HasCheckConstraint("Hallenregie_Ruhe",
            "(\"RuheVon\" IS NULL) = (\"RuheBis\" IS NULL) AND (\"RuheVon\" IS NULL OR \"RuheVon\" < \"RuheBis\")"));
        builder.Entity<Domain.Regie.Klang>().ToTable(t => t.HasCheckConstraint("Klang_Inhalt", "(\"Inhalt\" IS NULL) <> (\"Datei\" IS NULL)"));
        builder.Entity<Domain.Regie.Klang>().HasIndex(k => k.Datei).IsUnique();
        builder.Entity<Domain.Regie.Jinglezuordnung>().HasIndex(j => new { j.TurnierId, j.Ereignis, j.TurniermannschaftId }).IsUnique();
        builder.Entity<Domain.Regie.Jinglezuordnung>().HasIndex(j => new { j.TurnierId, j.Ereignis }).IsUnique().HasFilter("\"TurniermannschaftId\" IS NULL");
        builder.Entity<Domain.Regie.Jinglezuordnung>().ToTable(t => t.HasCheckConstraint("Jinglezuordnung_Klang",
            "(\"KlangId\" IS NULL) <> (\"Muster\" IS NULL) AND (\"TurniermannschaftId\" IS NULL OR \"Ereignis\" = 'Tor')"));
        builder.Entity<Domain.Turniere.Turnier>().ToTable(t => t.HasCheckConstraint("Turnier_Startgeld", "\"StartgeldCent\" > 0"));
        builder.Entity<Domain.Turniere.Turnier>().ToTable(t => t.HasCheckConstraint("Turnier_LiveTakt",
            $"\"LiveTaktSekunden\" BETWEEN {Domain.Turniere.Liveregeln.TaktMindestens} AND {Domain.Turniere.Liveregeln.TaktHoechstens}"));
        builder.Entity<Domain.Turniere.Turniermannschaft>().HasIndex(m => new { m.TurnierId, m.Setzplatz }).IsUnique();   // zugleich Startnummer
        builder.Entity<Domain.Turniere.Namensfreigabe>().ToTable(t => t.HasCheckConstraint("Namensfreigabe_Fassung",
            "(\"Einwilligung\" IS NULL) = (\"Fassung\" IS NULL) AND (\"TurniermannschaftId\" IS NULL) <> (\"LaufstartId\" IS NULL)"));
        builder.Entity<Domain.Turniere.Turniermannschaft>().ToTable(t => t.HasCheckConstraint("Turniermannschaft_Verein",
            "(\"OrganisationId\" IS NULL OR \"EinheitId\" IS NULL) AND (\"PersonId\" IS NULL OR \"EinheitId\" IS NOT NULL)"));
        builder.Entity<Domain.Turniere.Turniermannschaft>().HasIndex(m => new { m.TurnierId, m.PersonId }).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Turniere.Kadereintrag>().ToTable(t => t.HasCheckConstraint("Kadereintrag_Bezug",
            """
            ("TurniermannschaftId" IS NULL) <> ("AuswaertsteilnahmeId" IS NULL) AND ("PersonId" IS NULL) <> ("Name" IS NULL)
            AND ("PersonId" IS NULL OR "Geburtsjahr" IS NULL)
            """));
        builder.Entity<Domain.Turniere.Losprotokoll>().ToTable(t => t.HasCheckConstraint("Losprotokoll_Gruppe",
            "(\"Zweck\" = 'Gleichstand') = (\"Gruppe\" IS NOT NULL)"));
        builder.Entity<Domain.Termine.Regelterminangaben>().ToTable(t => t.HasCheckConstraint("Regelterminangaben_Zeit", "\"Beginn\" <> \"Ende\""));
        builder.Entity<Domain.Termine.Gruppentermin>().ToTable(t => t.HasCheckConstraint("Gruppentermin_Bezug",
            """
            ("RegelterminId" IS NULL) <> ("EinheitId" IS NULL) AND ("Beginn" IS NULL) = ("Ende" IS NULL) AND ("Beginn" IS NULL OR "Beginn" <> "Ende")
            AND ("RegelterminId" IS NOT NULL OR ("Beginn" IS NOT NULL AND "NeuesDatum" IS NULL))
            """));
        builder.Entity<Domain.Termine.Ferienzeit>().ToTable(t => t.HasCheckConstraint("Ferienzeit_Zeitraum", "\"Von\" <= \"Bis\""));
        builder.Entity<Domain.Termine.Raumsperre>().ToTable(t => t.HasCheckConstraint("Raumsperre_Zeitraum", "\"Von\" <= \"Bis\""));
        builder.Entity<Domain.Termine.Rueckmeldung>().ToTable(t => t.HasCheckConstraint("Rueckmeldung_Bezug",
            """
            num_nonnulls("AuswaertsteilnahmeId", "GruppenterminId", "VeranstaltungId", "ProgrammpunktId", "TurniermannschaftId", "FremdspielId") = 1
            AND ("Mitgebracht" = 0 OR ("VeranstaltungId" IS NOT NULL AND "Antwort" = 'Zusage' AND "Mitgebracht" BETWEEN 1 AND 5))
            """));
        builder.Entity<Domain.Termine.Einladung>().HasIndex(e => new { e.VeranstaltungId, e.EinheitId }).IsUnique().HasFilter("\"VeranstaltungId\" IS NOT NULL");
        builder.Entity<Domain.Termine.Einladung>().ToTable(t => t.HasCheckConstraint("Einladung_WenWozu",
            """
            num_nonnulls("VeranstaltungId", "GruppenterminId", "ProgrammpunktId", "AuswaertsteilnahmeId", "TurniermannschaftId", "FremdspielId") = 1 AND num_nonnulls("EinheitId", "PersonId") = 1
            AND ("PersonId" IS NOT NULL) = ("BesetzungspostenId" IS NOT NULL) AND ("PersonId" IS NULL OR "VeranstaltungId" IS NULL)
            """));
        builder.Entity<Domain.Termine.Gruppeneinstellung>().ToTable(t => t.HasCheckConstraint("Gruppeneinstellung_Einladen",
            $"\"EinladenTageVorher\" BETWEEN 1 AND {Domain.Termine.Einladungsregeln.VorherHoechstens}"));
        builder.Entity<Domain.Termine.Gruppeneinstellung>().ToTable(t => t.HasCheckConstraint("Gruppeneinstellung_Kader",
            $"\"Mindestzahl\" BETWEEN 1 AND {Domain.Termine.Einladungsregeln.KaderHoechstens} AND (\"Wunschzahl\" IS NULL OR (\"Mindestzahl\" IS NOT NULL AND \"Wunschzahl\" BETWEEN \"Mindestzahl\" AND {Domain.Termine.Einladungsregeln.KaderHoechstens}))"));
        builder.Entity<Domain.Termine.Terminstand>().ToTable(t => t.HasCheckConstraint("Terminstand_Entscheidung", "(\"Stand\" = 'Angefragt') = (\"EntscheidungBis\" IS NOT NULL)"));
        builder.Entity<Domain.Termine.Kaderbedarf>().ToTable(t => t.HasCheckConstraint("Kaderbedarf_Bezug",
            $"num_nonnulls(\"AuswaertsteilnahmeId\", \"TurniermannschaftId\", \"FremdspielId\") = 1 AND \"Mindestzahl\" BETWEEN 1 AND {Domain.Termine.Einladungsregeln.KaderHoechstens} AND \"Wunschzahl\" BETWEEN \"Mindestzahl\" AND {Domain.Termine.Einladungsregeln.KaderHoechstens}"));
        builder.Entity<Domain.Termine.Kaderbedarf>().HasIndex(k => k.AuswaertsteilnahmeId).IsUnique();
        builder.Entity<Domain.Termine.Kaderbedarf>().HasIndex(k => k.TurniermannschaftId).IsUnique();
        builder.Entity<Domain.Termine.Kaderbedarf>().HasIndex(k => k.FremdspielId).IsUnique();
        builder.Entity<Domain.Kommunikation.Zustellwunsch>().HasIndex(w => w.PersonId).IsUnique();
        builder.Entity<Domain.Termine.Gast>().ToTable(t => t.HasCheckConstraint("Gast_Herkunft",
            "(\"MitgliedsantragId\" IS NULL) <> (\"Name\" IS NULL) AND (\"MitgliedsantragId\" IS NULL OR \"Telefon\" IS NULL)"));
        builder.Entity<Domain.Termine.Anwesenheit>().ToTable(t => t.HasCheckConstraint("Anwesenheit_Minuten",
            """
            ("Minuten" IS NOT NULL) = ("Rolle" = 'Leitung' AND "Stand" = 'Anwesend') AND ("Minuten" IS NULL OR "Minuten" BETWEEN 1 AND 1440)
            """));
        builder.Entity<Domain.Finanzen.Beitragslauf>().ToTable(t => t.HasCheckConstraint("Beitragslauf_Stand",
            "\"Von\" < \"Bis\" AND (\"FreigegebenDurchId\" IS NULL OR \"BeendetDurchId\" IS NULL)"));
        builder.Entity<Domain.Finanzen.Pflichtstundenregel>().ToTable(t => t.HasCheckConstraint("Pflichtstundenregel_Ersatz", "\"ErsatzCentJeStunde\" >= 0"));
        builder.Entity<Domain.Finanzen.Pflichtstundensatz>().ToTable(t => t.HasCheckConstraint("Pflichtstundensatz_Werte", "\"Minuten\" >= 0 AND \"AbAlter\" >= 0"));
        builder.Entity<Domain.Finanzen.Terminbeitrag>().ToTable(t => t.HasCheckConstraint("Terminbeitrag_Werte",
            "\"BetragCent\" > 0 AND \"AbAlter\" >= 0 AND (\"MonatHoechstensCent\" IS NULL OR \"MonatHoechstensCent\" > 0) AND (\"JahrHoechstensCent\" IS NULL OR \"JahrHoechstensCent\" > 0)"));
        builder.Entity<Domain.Finanzen.Stundengutschrift>().ToTable(t => t.HasCheckConstraint("Stundengutschrift_Minuten", "\"Minuten\" BETWEEN 1 AND 1440"));
        builder.Entity<Domain.Finanzen.Lastschrift>().ToTable(t => t.HasCheckConstraint("Lastschrift_Betrag", "\"BetragCent\" > 0"));
        builder.Entity<Domain.Finanzen.Zahlung>().ToTable(t => t.HasCheckConstraint("Zahlung_Werte",
            "\"BetragCent\" <> 0 AND (\"Art\" = 'Lastschrift') = (\"LastschriftId\" IS NOT NULL) AND (\"Art\" = 'Online') = (\"OnlinezahlungId\" IS NOT NULL) AND (\"Art\" = 'Bar') = (\"BarkasseId\" IS NOT NULL)"));
        builder.Entity<Domain.Finanzen.Onlinezahlung>().ToTable(t => t.HasCheckConstraint("Onlinezahlung_Betrag", "\"BetragCent\" > 0"));
        builder.Entity<Domain.Finanzen.Beitragssatz>().ToTable(t => t.HasCheckConstraint("Beitragssatz_Werte", "\"JahresbetragCent\" >= 0 AND \"AbAlter\" >= 0"));
        builder.Entity<Domain.Finanzen.Ermaessigungssatz>().ToTable(t => t.HasCheckConstraint("Ermaessigungssatz_Prozent",
            "\"Art\" <> 'Haertefall' AND \"Prozent\" BETWEEN 1 AND 100"));
        builder.Entity<Domain.Finanzen.Ermaessigung>().ToTable(t => t.HasCheckConstraint("Ermaessigung_Prozent",
            "(\"Art\" = 'Haertefall') = (\"Prozent\" IS NOT NULL) AND (\"Prozent\" IS NULL OR \"Prozent\" BETWEEN 1 AND 100)"));
        builder.Entity<Domain.Versammlungen.Versammlung>().ToTable(t => t.HasCheckConstraint("Versammlung_Stand",
            "(\"Form\" <> 'Praesenz' OR \"Onlinezugang\" IS NULL) AND (\"Einlasscode\" IS NULL) = (\"EinlassDurchId\" IS NULL) AND (\"EroeffnetDurchId\" IS NULL OR \"EinlassDurchId\" IS NOT NULL) AND (\"GeschlossenDurchId\" IS NULL OR \"EroeffnetDurchId\" IS NOT NULL) AND (\"BeendetDurchId\" IS NULL OR \"EroeffnetDurchId\" IS NULL)"));
        builder.Entity<Domain.Versammlungen.Versammlungsteilnahme>().ToTable(t => t.HasCheckConstraint("Versammlungsteilnahme_Vollmacht", "\"BevollmaechtigtePersonId\" <> \"PersonId\""));
        builder.Entity<Domain.Versammlungen.Abstimmung>().ToTable(t => t.HasCheckConstraint("Abstimmung_Wahl",
            "(\"Sitze\" IS NULL OR \"Sitze\" > 0) AND (\"Rolle\" IS NULL) = (\"EinheitId\" IS NULL) AND (\"Rolle\" IS NULL OR \"Sitze\" IS NOT NULL)"));
        builder.Entity<Domain.Versammlungen.Abstimmungsoption>().ToTable(t => t.HasCheckConstraint("Abstimmungsoption_Person",
            "(\"Art\" = 'Person') = (\"PersonId\" IS NOT NULL) AND (\"Angenommen\" IS NULL OR \"PersonId\" IS NOT NULL) AND (\"Stimmen\" IS NULL OR \"Stimmen\" >= 0)"));
        builder.Entity<Domain.Versammlungen.Umlaufstimme>().ToTable(t => t.HasCheckConstraint("Umlaufstimme_Art", "\"Art\" <> 'Person'"));
        builder.Entity<Domain.Versammlungen.Beschluss>().ToTable(t => t.HasCheckConstraint("Beschluss_Herkunft",
            "num_nonnulls(\"AbstimmungId\", \"UmlaufverfahrenId\", \"EinheitId\") = 1 AND (\"EinheitId\" IS NULL) = (\"Datum\" IS NULL) AND (\"EinheitId\" IS NULL) = (\"Text\" IS NULL)"
            + " AND (\"Stand\" = 'Ersetzt') = (\"ErsetzenderBeschlussId\" IS NOT NULL) AND \"ErsetzenderBeschlussId\" IS DISTINCT FROM \"Id\""));
        builder.Entity<Domain.Versammlungen.Vertraulichkeit>().ToTable(t => t.HasCheckConstraint("Vertraulichkeit_Bezug",
            "num_nonnulls(\"TagesordnungspunktId\", \"UmlaufverfahrenId\", \"BeschlussId\") = 1 AND (\"Thema\" <> 'Person' OR \"PersonId\" IS NOT NULL) AND (\"Thema\" <> 'Organisation' OR \"OrganisationId\" IS NOT NULL)"));
        builder.Entity<Domain.Versammlungen.Satzungsregel>().ToTable(t => t.HasCheckConstraint("Satzungsregel_Wert", "\"Wert\" >= 0"));
        builder.Entity<Domain.Veranstaltungen.Veranstaltung>().Property(v => v.LetzterTag).HasComputedColumnSql("\"ErsterTag\" + \"Tage\" - 1", stored: true);
        builder.Entity<Domain.Veranstaltungen.Veranstaltung>().ToTable(t => t.HasCheckConstraint("Veranstaltung_Tage", $"\"Tage\" BETWEEN 1 AND {Domain.Veranstaltungen.Veranstaltungstage.Hoechstens}"));
        // Schichten dürfen davor (Aufbau) liegen; dass ein Teil nicht nach dem letzten Tag liegt, prüft der Dienst, weil es zwei Tabellen betrifft
        foreach (var teil in new[] { typeof(Domain.Veranstaltungen.Programmpunkt), typeof(Domain.Turniere.Turnier), typeof(Domain.Laeufe.Lauf), typeof(Domain.Versammlungen.Versammlung), typeof(Domain.Karten.Kartenverkauf) })
        {
            builder.Entity(teil).ToTable(t => t.HasCheckConstraint($"{teil.Name}_Tagversatz", "\"Tagversatz\" >= 0"));
        }

        builder.Entity<Domain.Veranstaltungen.Veranstaltungsleitung>().HasIndex(l => new { l.VeranstaltungId, l.PersonId }).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Veranstaltungen.Checklistenfassung>().HasIndex(f => new { f.ChecklistenvorlageId, f.Nummer }).IsUnique();
        builder.Entity<Domain.Veranstaltungen.Checklistenpunkt>().HasIndex(p => new { p.ChecklistenfassungId, p.Reihenfolge }).IsUnique();
        builder.Entity<Domain.Veranstaltungen.Schichtzusage>().HasIndex(z => new { z.SchichtId, z.PersonId }).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Veranstaltungen.Schichtzusage>().ToTable(t => t.HasCheckConstraint("Schichtzusage_Minuten", "\"GeleisteteMinuten\" BETWEEN 0 AND 1440"));
        builder.Entity<Domain.Veranstaltungen.Schicht>().ToTable(t => t.HasCheckConstraint("Schicht_Werte", "\"Bedarf\" > 0 AND \"Beginn\" <> \"Ende\" AND (\"Mindestalter\" IS NULL OR \"Mindestalter\" BETWEEN 0 AND 99)"));
        builder.Entity<Domain.Fremdergebnisse.Fremdwettbewerb>().ToTable(t => t.HasCheckConstraint("Fremdwettbewerb_Bezug",
            "num_nonnulls(\"EinheitId\", \"VeranstaltungId\") = 1 AND (\"Bezeichnung\" IS NULL) = (\"EinheitId\" IS NULL) AND (\"Quelle\" = 'Einfuegen') = (\"Kennung\" IS NULL) AND (\"Endplatz\" IS NULL OR \"Endplatz\" > 0) AND (\"Teilnehmende\" IS NULL OR \"Teilnehmende\" >= \"Endplatz\")"));
        builder.Entity<Domain.Fremdergebnisse.Fremdwettbewerb>().HasIndex(w => w.VeranstaltungId).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Fremdergebnisse.Fremdspiel>().ToTable(t => t.HasCheckConstraint("Fremdspiel_Ergebnis", "(\"PunkteHeim\" IS NULL) = (\"PunkteGast\" IS NULL)"));
        builder.Entity<Domain.Fremdergebnisse.Wertungszahl>().HasIndex(z => new { z.PersonId, z.Art, z.Stand }).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Fremdergebnisse.Wertungszahl>().ToTable(t => t.HasCheckConstraint("Wertungszahl_Wert", "\"Wert\" > 0"));
        builder.Entity<Domain.Fremdergebnisse.Einzelplatzierung>().HasIndex(p => new { p.FremdwettbewerbId, p.PersonId }).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Veranstaltungen.Speiseangebot>().ToTable(t => t.HasCheckConstraint("Speiseangebot_Preis", "\"PreisCent\" >= 0"));
        builder.Entity<Domain.Veranstaltungen.Aufgabe>().ToTable(t => t.HasCheckConstraint("Aufgabe_Bezug",
            "num_nonnulls(\"VeranstaltungId\", \"ProgrammpunktId\", \"TurnierId\", \"VersammlungId\", \"LaufId\") = (CASE WHEN \"Ebene\" IS NULL THEN 0 ELSE 1 END) AND num_nonnulls(\"Ebene\", \"OrganisationId\", \"FoerderantragId\", \"BeschlussId\") <= 1"
            + " AND (\"Fristtage\" IS NULL OR (\"Ebene\" IS NOT NULL AND \"FesteFrist\" IS NULL))"
            + " AND (\"Meldeart\" IS NULL OR (\"Ebene\" IS NOT NULL AND \"Meldeart\" <> 'Auffuehrungsrecht' AND num_nonnulls(\"FesteFrist\", \"Fristtage\") = 0))"));
        builder.Entity<Domain.Veranstaltungen.Checklistenpunkt>().ToTable(t => t.HasCheckConstraint("Checklistenpunkt_Frist", "num_nonnulls(\"Fristtage\", \"Meldeart\") <= 1"));
        builder.Entity<Domain.Laeufe.Lauf>().ToTable(t => t.HasCheckConstraint("Lauf_LiveTakt",
            $"\"LiveTaktSekunden\" BETWEEN {Domain.Turniere.Liveregeln.TaktMindestens} AND {Domain.Turniere.Liveregeln.TaktHoechstens}"));
        builder.Entity<Domain.Laeufe.Laufwettbewerb>().ToTable(t => t.HasCheckConstraint("Laufwettbewerb_Werte",
            "\"NummerVon\" > 0 AND \"NummerVon\" <= \"NummerBis\" AND (\"Hoechstzahl\" IS NULL OR \"Hoechstzahl\" > 0) AND (\"JahrgangAb\" IS NULL OR \"JahrgangBis\" IS NULL OR \"JahrgangAb\" <= \"JahrgangBis\")"));
        builder.Entity<Domain.Laeufe.Startpreis>().ToTable(t => t.HasCheckConstraint("Startpreis_Betrag", "\"BetragCent\" >= 0 AND (\"Kontingent\" IS NULL OR \"Kontingent\" > 0)"));
        builder.Entity<Domain.Laeufe.Laufrabatt>().HasIndex(r => new { r.LaufId, r.Code }).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Laeufe.Laufrabatt>().ToTable(t => t.HasCheckConstraint("Laufrabatt_Hoehe",
            "num_nonnulls(\"Prozent\", \"BetragCent\") = 1 AND (\"Prozent\" IS NULL OR \"Prozent\" BETWEEN 1 AND 100) AND (\"BetragCent\" IS NULL OR \"BetragCent\" > 0) AND (\"Hoechstens\" IS NULL OR \"Hoechstens\" > 0)"));
        builder.Entity<Domain.Laeufe.Laufstart>().HasIndex(s => new { s.LaufwettbewerbId, s.Startnummer }).IsUnique();   // keine Doppelvergabe (FA-2303)
        builder.Entity<Domain.Laeufe.Laufstart>().ToTable(t => t.HasCheckConstraint("Laufstart_Werte",
            "(\"BegleiteterStartId\" IS NULL OR (\"Startnummer\" IS NULL AND NOT \"Warteliste\")) AND (NOT \"Warteliste\" OR \"Startnummer\" IS NULL) AND (\"Vorname\" IS NULL) = (\"Nachname\" IS NULL)"));
        builder.Entity<Domain.Laeufe.Laufergebnis>().ToTable(t => t.HasCheckConstraint("Laufergebnis_Zeit", "\"ZeitMs\" IS NULL OR (\"Stand\" = 'ImZiel' AND \"ZeitMs\" > 0)"));
        builder.Entity<Domain.Karten.Saalplan>().HasIndex(s => s.Name).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Karten.Platzgruppe>().HasIndex(g => new { g.SaalplanId, g.Name }).IsUnique();
        builder.Entity<Domain.Karten.Platz>().HasIndex(p => new { p.SaalplanId, p.Reihe, p.Nummer }).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Karten.Platz>().HasIndex(p => new { p.SaalplanId, p.X, p.Y }).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Karten.Platz>().HasOne<Domain.Karten.Platzgruppe>().WithMany().HasForeignKey(p => new { p.PlatzgruppeId, p.SaalplanId }).HasPrincipalKey(g => new { g.Id, g.SaalplanId }).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<Domain.Karten.Kartenverkauf>().ToTable(t => t.HasCheckConstraint("Kartenverkauf_Werte",
            "(\"SaalplanId\" IS NULL) <> (\"Kontingent\" IS NULL) AND (\"Kontingent\" IS NULL OR \"Kontingent\" > 0) AND \"AbholungMinuten\" BETWEEN 0 AND 1440"));
        builder.Entity<Domain.Karten.Kartenpreis>().HasIndex(p => new { p.KartenverkaufId, p.PlatzgruppeId, p.Name }).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Karten.Kartenpreis>().HasIndex(p => new { p.KartenverkaufId, p.Name }).IsUnique().HasFilter("\"PlatzgruppeId\" IS NULL AND \"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Karten.Kartenpreis>().ToTable(t => t.HasCheckConstraint("Kartenpreis_Betrag", "\"BetragCent\" >= 0 AND (\"Art\" NOT IN ('Begleitung', 'Freikarte') OR \"BetragCent\" = 0)"));
        builder.Entity<Domain.Karten.Karte>().HasIndex(k => new { k.KartenverkaufId, k.PlatzId }).IsUnique().HasFilter("\"PlatzId\" IS NOT NULL AND \"BeendetDurchId\" IS NULL");   // keine Doppelbuchung (FA-1502)
        builder.Entity<Domain.Karten.Karte>().HasIndex(k => k.Code).IsUnique();
        builder.Entity<Domain.Karten.Karte>().HasOne<Domain.Karten.Kartenpreis>().WithMany().HasForeignKey(k => new { k.KartenpreisId, k.KartenverkaufId }).HasPrincipalKey(p => new { p.Id, p.KartenverkaufId }).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<Domain.Karten.Karte>().ToTable(t => t.HasCheckConstraint("Karte_Stand",
            "(\"Code\" IS NULL) = (\"AusgestelltDurchId\" IS NULL) AND (\"EntwertetDurchId\" IS NULL OR \"AusgestelltDurchId\" IS NOT NULL)"));
        builder.Entity<Domain.Finanzen.Bestellung>().ToTable(t => t.HasCheckConstraint("Bestellung_Wer", "\"PersonId\" IS NULL OR num_nonnulls(\"Name\", \"Mail\", \"Telefon\") = 0"));
        builder.Entity<Domain.Finanzen.Bestellung>().ToTable(t => t.HasCheckConstraint("Bestellung_Anschrift", "num_nonnulls(\"Strasse\", \"Postleitzahl\", \"Ort\") IN (0, 3)"));
        builder.Entity<Domain.Karten.Vorverkaufsstelle>().HasIndex(s => new { s.KartenverkaufId, s.OrganisationId }).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Karten.Vorverkaufsstelle>().ToTable(t => t.HasCheckConstraint("Vorverkaufsstelle_Kontingent", "\"Kontingent\" > 0"));
        builder.Entity<Domain.Shop.Teamangabe>().HasIndex(a => new { a.TeambestellungId, a.PersonId }).IsUnique();
        builder.Entity<Domain.Shop.Teambestellung>().ToTable(t => t.HasCheckConstraint("Teambestellung_Zuschuss", "\"ZuschussCent\" >= 0"));
        builder.Entity<Domain.Shop.Teamangabe>().ToTable(t => t.HasCheckConstraint("Teamangabe_Inhalt", "\"ZuschussCent\" IS NULL OR \"ZuschussCent\" >= 0"));
        builder.Entity<Domain.Shop.Artikel>().HasIndex(a => a.Name).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Shop.Artikel>().ToTable(t => t.HasCheckConstraint("Artikel_Sammelbestellung",
            "(\"Mindestmenge\" IS NULL OR (\"Mindestmenge\" > 0 AND \"BestellungBis\" IS NOT NULL)) AND (\"EingetroffenDurchId\" IS NULL OR \"BestellungBis\" IS NOT NULL) AND NOT (\"Gutschein\" AND (\"BestellungBis\" IS NOT NULL OR \"Aufdruck\"))"));
        builder.Entity<Domain.Shop.Artikelvariante>().HasIndex(v => new { v.ArtikelId, v.Name }).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Shop.Artikelpreis>().HasIndex(p => new { p.ArtikelvarianteId, p.Gruppe, p.AbMenge }).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Shop.Artikelpreis>().ToTable(t => t.HasCheckConstraint("Artikelpreis_Betrag", "\"BetragCent\" >= 0 AND \"AbMenge\" > 0"));
        builder.Entity<Domain.Shop.Bestandsbewegung>().ToTable(t => t.HasCheckConstraint("Bestandsbewegung_Menge", "\"Menge\" <> 0 AND (\"EinkaufCent\" IS NULL OR (\"Art\" = 'Eingang' AND \"EinkaufCent\" >= 0))"));
        builder.Entity<Domain.Shop.Artikelposten>().ToTable(t => t.HasCheckConstraint("Artikelposten_Menge", "\"Menge\" > 0 AND (\"Aufdruck\" IS NULL AND \"Rueckennummer\" IS NULL OR \"Menge\" = 1)"));
        builder.Entity<Domain.Shop.Artikelposten>().HasOne<Domain.Shop.Artikelpreis>().WithMany().HasForeignKey(p => new { p.ArtikelpreisId, p.ArtikelvarianteId }).HasPrincipalKey(p => new { p.Id, p.ArtikelvarianteId }).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<Domain.Finanzen.Verguetungsvereinbarung>().ToTable(t => t.HasCheckConstraint("Verguetungsvereinbarung_Satz",
            "num_nonnulls(\"VerguetungsstufeId\", \"SatzCent\") = 1 AND (\"SatzCent\" IS NULL OR \"SatzCent\" > 0)"));
        builder.Entity<Domain.Finanzen.Verguetungsabrechnung>().HasIndex(a => new { a.PersonId, a.Monat }).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Finanzen.Verguetungsabrechnung>().ToTable(t => t.HasCheckConstraint("Verguetungsabrechnung_Verzicht", "num_nonnulls(\"VerzichtDurchId\", \"AuszahlungId\") < 2"));
        builder.Entity<Domain.Finanzen.Auslage>().ToTable(t => t.HasCheckConstraint("Auslage_Werte",
            "\"BetragCent\" > 0 AND (\"FreigegebenDurchId\" IS NOT NULL OR num_nonnulls(\"AuszahlungId\", \"BuchungId\") = 0) AND (\"BeendetDurchId\" IS NULL OR num_nonnulls(\"AuszahlungId\", \"BuchungId\") = 0) AND num_nonnulls(\"VerzichtDurchId\", \"AuszahlungId\") < 2 AND (\"Kilometer\" IS NULL OR \"Kilometer\" > 0 AND \"VeranstaltungId\" IS NOT NULL)"));
        builder.Entity<Domain.Finanzen.Auslage>().HasIndex(a => a.BuchungId).IsUnique();
        builder.Entity<Domain.Finanzen.Auslage>().HasIndex(a => new { a.PersonId, a.VeranstaltungId }).IsUnique().HasFilter("\"Kilometer\" IS NOT NULL AND \"BeendetDurchId\" IS NULL").HasDatabaseName("IX_Auslage_Fahrt");
        builder.Entity<Domain.Finanzen.Buchungsbeleg>().ToTable(t => t.HasCheckConstraint("Buchungsbeleg_Wozu", "num_nonnulls(\"BuchungId\", \"AuslageId\", \"SachspendeId\") = 1"));
        builder.Entity<Domain.Inventar.Inventarstueck>().HasIndex(s => s.Nummer).IsUnique();
        builder.Entity<Domain.Inventar.Inventarstueck>().ToTable(t => t.HasCheckConstraint("Inventarstueck_Werte",
            "\"Nummer\" > 0 AND \"Teile\" > 0 AND (\"AnschaffungCent\" IS NULL OR \"AnschaffungCent\" >= 0) AND (\"Nutzungsjahre\" IS NULL OR \"Nutzungsjahre\" > 0)"));
        builder.Entity<Domain.Inventar.Ausleihe>().HasIndex(a => a.InventarstueckId).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL AND \"WerkteilId\" IS NULL");   // als Ganzes nur an einer Stelle zugleich
        builder.Entity<Domain.Inventar.Ausleihe>().ToTable(t => t.HasCheckConstraint("Ausleihe_Werte", "num_nonnulls(\"PersonId\", \"EinheitId\") = 1 AND (\"KautionCent\" IS NULL OR \"KautionCent\" > 0)"));
        builder.Entity<Domain.Verein.Vereinszeichen>().HasIndex(z => z.OrganisationId).IsUnique();
        builder.Entity<Domain.Verein.Vereinszeichen>().HasIndex(z => z.EinheitId).IsUnique();
        builder.Entity<Domain.Verein.Vereinszeichen>().ToTable(t => t.HasCheckConstraint("Vereinszeichen_Werte", "num_nonnulls(\"OrganisationId\", \"EinheitId\") = 1 AND (\"Farbe\" IS NULL OR \"Farbe\" ~ '^#[0-9a-f]{6}$')"));
        builder.Entity<Domain.Sponsoring.Ansprechpartner>().HasIndex(a => new { a.OrganisationId, a.PersonId }).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Sponsoring.Rechnung>().HasIndex(r => r.ForderungId).IsUnique();
        builder.Entity<Domain.Sponsoring.Spendenkampagne>().HasIndex(k => k.Kennwort).IsUnique();
        builder.Entity<Domain.Sponsoring.Foerderbuchung>().HasIndex(b => b.BuchungId).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");   // keine Doppelförderung
        builder.Entity<Domain.Inventar.Inventarreservierung>().ToTable(t => t.HasCheckConstraint("Inventarreservierung_Wann",
            "num_nonnulls(\"EinheitId\", \"Beginn\", \"Ende\") = (CASE WHEN \"RegelterminId\" IS NULL THEN 3 ELSE 0 END) AND (\"Beginn\" IS NULL OR \"Beginn\" < \"Ende\")"));
        builder.Entity<Domain.Instandhaltung.Mangel>().ToTable(t => t.HasCheckConstraint("Mangel_Woran", "num_nonnulls(\"InventarstueckId\", \"RaumId\") = 1"));
        builder.Entity<Domain.Instandhaltung.Mangelbild>().HasIndex(b => b.BildId).IsUnique();
        builder.Entity<Domain.Instandhaltung.Betreuung>().ToTable(t => t.HasCheckConstraint("Betreuung_Wofuer", "num_nonnulls(\"RaumId\", \"InventarstueckId\", \"Raumart\", \"Kategorie\") = 1"));
        builder.Entity<Domain.Termine.Raum>().HasIndex(r => r.Code).IsUnique();
        builder.Entity<Domain.Inventar.Inventarstueck>().HasIndex(s => s.Code).IsUnique();
        builder.Entity<Domain.Instandhaltung.Prueffrist>().ToTable(t => t.HasCheckConstraint("Prueffrist_Werte", "num_nonnulls(\"InventarstueckId\", \"RaumId\") = 1 AND \"Monate\" > 0"));
        builder.Entity<Domain.Termine.Raumkapazitaet>().HasIndex(k => new { k.RaumId, k.Nutzung }).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Termine.Raumkapazitaet>().ToTable(t => t.HasCheckConstraint("Raumkapazitaet_Personen", "\"Personen\" > 0"));
        builder.Entity<Domain.Termine.Raummerkmal>().HasIndex(m => new { m.RaumId, m.MerkmalId }).IsUnique().HasFilter("\"BeendetDurchId\" IS NULL");
        builder.Entity<Domain.Termine.Raummerkmal>().ToTable(t => t.HasCheckConstraint("Raummerkmal_Wert", "num_nonnulls(\"JaNein\", \"Zahl\", \"MerkmalauswahlId\", \"Text\") = 1"));
        // Die gewählte Auswahl gehört zu diesem Merkmal
        builder.Entity<Domain.Termine.Raummerkmal>().HasOne<Domain.Termine.Merkmalauswahl>().WithMany().HasForeignKey(m => new { m.MerkmalauswahlId, m.MerkmalId }).HasPrincipalKey(a => new { a.Id, a.MerkmalId }).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<Domain.Termine.Raumreservierung>().ToTable(t => t.HasCheckConstraint("Raumreservierung_Wann", "\"Beginn\" < \"Ende\""));
        RepertoireModell(builder);
        ModellErgaenzen(builder);
    }

    /// <summary>Repertoire (Modul 27).</summary>
    private static void RepertoireModell(ModelBuilder builder)
    {
        const string laufend = "\"BeendetDurchId\" IS NULL";
        builder.Entity<Domain.Repertoire.Werk>().HasIndex(w => w.Titel);
        builder.Entity<Domain.Repertoire.Werk>().ToTable(t => t.HasCheckConstraint("Werk_Werte",
            $"(\"DauerSekunden\" IS NULL OR \"DauerSekunden\" > 0) AND (\"Schwierigkeit\" IS NULL OR \"Schwierigkeit\" BETWEEN 1 AND {Domain.Repertoire.Repertoireregeln.SchwierigkeitHoechstens})"));
        builder.Entity<Domain.Repertoire.Urheber>().HasIndex(u => new { u.Nachname, u.Vorname }).IsUnique().HasAnnotation("Npgsql:NullsDistinct", false);
        builder.Entity<Domain.Repertoire.Werkbeitrag>().HasIndex(b => new { b.WerkId, b.UrheberId, b.Art }).IsUnique().HasFilter(laufend);
        builder.Entity<Domain.Repertoire.Werkteil>().HasIndex(t => new { t.WerkId, t.Name }).IsUnique().HasFilter(laufend);
        builder.Entity<Domain.Repertoire.Werkmaterial>().HasIndex(m => new { m.InventarstueckId, m.WerkId, m.WerkteilId, m.Form }).IsUnique().HasAnnotation("Npgsql:NullsDistinct", false).HasFilter(laufend);
        builder.Entity<Domain.Repertoire.Werkmaterial>().ToTable(t => t.HasCheckConstraint("Werkmaterial_Wozu", "num_nonnulls(\"WerkId\", \"WerkteilId\") = 1 AND \"Anzahl\" > 0"));
        builder.Entity<Domain.Repertoire.Meldefrist>().ToTable(t => t.HasCheckConstraint("Meldefrist_Tage", $"abs(\"Tage\") <= {Domain.Repertoire.Fristenplan.HoechstensTage}"));
        builder.Entity<Domain.Repertoire.Auffuehrungsrecht>().ToTable(t => t.HasCheckConstraint("Auffuehrungsrecht_Werte",
            "(\"Von\" IS NULL OR \"Bis\" IS NULL OR \"Von\" <= \"Bis\") AND (\"HoechstensVorstellungen\" IS NULL OR \"HoechstensVorstellungen\" > 0) AND (\"Abgabesatz\" IS NULL OR \"Abgabesatz\" BETWEEN 0 AND 100) AND (\"MindestbetragCent\" IS NULL OR \"MindestbetragCent\" >= 0)"));
        builder.Entity<Domain.Repertoire.Auffuehrungsrecht>().Property(r => r.Abgabesatz).HasPrecision(5, 2);
        builder.Entity<Domain.Repertoire.Musikmeldung>().ToTable(t => t.HasCheckConstraint("Musikmeldung_Werte",
            "\"Art\" <> 'Auffuehrungsrecht' AND (\"Stand\" = 'Erledigt') = (\"Am\" IS NOT NULL) AND (\"Kennung\" IS NULL OR \"Stand\" = 'Erledigt')"));
        builder.Entity<Domain.Repertoire.Postenteil>().HasIndex(p => new { p.BesetzungspostenId, p.WerkteilId }).IsUnique().HasFilter(laufend);
        builder.Entity<Domain.Repertoire.Programmfolge>().ToTable(t => t.HasCheckConstraint("Programmfolge_Was",
            "num_nonnulls(\"WerkId\", \"Titel\") = 1 AND (\"WerkId\" IS NOT NULL OR (num_nonnulls(\"Mitwirkende\", \"Saetze\", \"Ausschnitt\", \"ImHandel\") = 0 AND NOT \"Tontraeger\")) AND (\"ImHandel\" IS NULL OR \"Tontraeger\") AND (\"Mitwirkende\" IS NULL OR \"Mitwirkende\" BETWEEN 1 AND 99999) AND (\"EinheitId\" IS NULL OR \"WerkId\" IS NOT NULL) AND (\"DauerSekunden\" IS NULL OR \"DauerSekunden\" > 0) AND (NOT \"Zugabe\" OR \"WerkId\" IS NOT NULL)"));
    }

    /// <summary>Anbieterspezifische Ergänzungen (Collation, Erweiterungen).</summary>
    protected virtual void ModellErgaenzen(ModelBuilder modell)
    {
    }
}

/// <summary>
/// Setzt die Zeitlichkeit beim Speichern durch, damit sich niemand an ihr vorbeischreibt: Stammsätze und Ereignisse ändern sich nie,
/// bitemporale Versionen nur im Verweis auf den ersetzenden Vorgang und werden nie gelöscht, Arbeitsdaten nur zusammen mit einem neuen
/// Vorgang (<c>GeaendertDurchId</c>, <c>BeendetDurchId</c> …). Löschen von Stammsätzen, Ereignissen und Arbeitsdaten bleibt für Löschfristen erlaubt;
/// beim Anonymisieren auch Löschen und Schwärzen von Versionen (<see cref="Datenbank.Datenschutzloeschung"/>).
/// </summary>
public static class Zeitlichkeitswaechter
{
    public static void Pruefen(Microsoft.EntityFrameworkCore.ChangeTracking.ChangeTracker tracker)
    {
        ArgumentNullException.ThrowIfNull(tracker);
        if (tracker.Context is Datenbank { Datenschutzloeschung: true } db)
        {
            db.Datenschutzloeschung = false;   // gilt für genau ein Speichern
            return;
        }

        foreach (var eintrag in tracker.Entries())
        {
            var typ = eintrag.Entity.GetType();
            var art = typ.GetCustomAttribute<ZeitlichkeitAttribute>()?.Art;
            if (art is null || eintrag.State is not (EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            var geaendert = eintrag.Properties.Where(p => p.IsModified).Select(p => p.Metadata.Name).ToList();
            var fehler = (art, eintrag.State) switch
            {
                (Zeitlichkeitsart.Bitemporal, EntityState.Deleted) => "Bitemporale Versionen werden nie gelöscht, nur ersetzt",
                (Zeitlichkeitsart.Bitemporal, _) when geaendert.Any(p => p != nameof(BitemporaleVersion.ErsetztDurchId)) =>
                    $"Bitemporale Versionen ändern sich nur im Ersetzen ({string.Join(", ", geaendert)})",
                (Zeitlichkeitsart.Stammsatz or Zeitlichkeitsart.Ereignis, EntityState.Modified) =>
                    $"{art} ist unveränderlich ({string.Join(", ", geaendert)})",
                (Zeitlichkeitsart.Arbeitsdaten, EntityState.Modified) when !geaendert.Any(p => p.EndsWith("DurchId", StringComparison.Ordinal)) =>
                    $"Änderung an Arbeitsdaten ohne Vorgang ({string.Join(", ", geaendert)})",
                _ => null,
            };
            if (fehler is not null)
            {
                throw new InvalidOperationException($"{typ.Name}: {fehler}.");
            }
        }
    }
}

/// <summary>Speichert Zeitpunkte als UTC.</summary>
public sealed class UtcKonverter() : Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTimeOffset, DateTimeOffset>(
    v => v.ToUniversalTime(), v => v);

/// <summary>
/// Leitet aus dem Namen einer Id-Spalte die Zieltabelle ab (z. B. KindId → Person, UebergeordneteEinheitId → Einheit). Ein Architekturtest
/// prüft, dass jede Id-Spalte aufgelöst wird oder bewusst polymorph ist.
/// </summary>
public static class Fremdschluessel
{
    public static readonly IReadOnlySet<string> Polymorph = new HashSet<string> { "BezugId", "GegenstandId", "ZeileId" };

    /// <summary>Verweise, die zusammen mit einer zweiten Spalte geprüft werden: Platzgruppe und Platz im selben Saalplan, Preis und Karte im selben Verkauf, Preis und Posten bei derselben Variante.</summary>
    public static readonly IReadOnlySet<(string Tabelle, string Spalte)> Zusammengesetzt = new HashSet<(string, string)> { ("Platz", "PlatzgruppeId"), ("Karte", "KartenpreisId"), ("Artikelposten", "ArtikelpreisId") };

    /// <summary>Verweise auf den Vorgang heißen nach dem, was er getan hat: ErfasstDurchId, AngelegtDurchId, BeendetDurchId …</summary>
    private const string VorgangEndung = "Durch";

    public static readonly IReadOnlySet<string> LangeTexte = new HashSet<string> { "Text", "Grund", "Bemerkung", "Notizen", "Endpunkt", "Geheimtext", "Protokolltext" };

    private static readonly Dictionary<string, string> Synonyme = new()
    {
        ["NimmtZurueck"] = "Vorgang", ["Kind"] = "Person", ["GesperrtePerson"] = "Person", ["HandelndePerson"] = "Person", ["EmpfaengerPerson"] = "Person", ["UebergeordneteEinheit"] = "Einheit",
        ["UebergeordneterRaum"] = "Raum", ["Lageplan"] = "Bild",
        ["FuerPerson"] = "Person", ["ZahlerPerson"] = "Person", ["AnPerson"] = "Person", ["SpenderPerson"] = "Person", ["FahrendePerson"] = "Person", ["MitfahrendePerson"] = "Person",
        ["HeimMannschaft"] = "Turniermannschaft", ["GastMannschaft"] = "Turniermannschaft", ["HeimVorspiel"] = "Spiel", ["GastVorspiel"] = "Spiel",
        ["StornierteBuchung"] = "Buchung", ["AusgabeBuchung"] = "Buchung", ["Liste"] = "Abstimmungsoption", ["BevollmaechtigtePerson"] = "Person", ["ErsetzenderBeschluss"] = "Beschluss", ["VertagterPunkt"] = "Tagesordnungspunkt",
        ["Vorbildveranstaltung"] = "Veranstaltung", ["Vorbildaufgabe"] = "Aufgabe", ["BegleiteterStart"] = "Laufstart", ["BetreuendePerson"] = "Person",
        ["ZusammengefuehrtIn"] = "Organisation", ["AnderePerson"] = "Person", ["VertretendePerson"] = "Person", ["UebergeordneterOrdner"] = "Ordner",
    };

    private static readonly Dictionary<string, Type> TypNachName = Datenbank.Entitaetstypen.ToDictionary(t => t.Name);

    public static Type? Ziel(Type typ, string spalte)
    {
        ArgumentNullException.ThrowIfNull(typ);
        ArgumentNullException.ThrowIfNull(spalte);
        if (Polymorph.Contains(spalte))
        {
            return null;
        }

        var name = spalte[..^2];
        if (name.EndsWith(VorgangEndung, StringComparison.Ordinal))
        {
            name = nameof(Vorgang);
        }
        else if (Synonyme.TryGetValue(name, out var synonym))
        {
            name = synonym;
        }

        return TypNachName.GetValueOrDefault(name);
    }
}
