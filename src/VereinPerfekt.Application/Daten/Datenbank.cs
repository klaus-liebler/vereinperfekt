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
    : Microsoft.AspNetCore.Identity.EntityFrameworkCore.IdentityUserContext<Webkern.Sicherheit.Anmeldekonto, Guid,
        IdentityUserClaim<Guid>, IdentityUserLogin<Guid>, IdentityUserToken<Guid>, IdentityUserPasskey<Guid>>(optionen)
{
    public static IReadOnlyList<Type> Entitaetstypen { get; } = typeof(Vorgang).Assembly.GetTypes()
        .Where(t => t is { IsClass: true, IsAbstract: false } && t.GetCustomAttribute<ZeitlichkeitAttribute>() is not null)
        .OrderBy(t => t.FullName, StringComparer.Ordinal)
        .ToList();

    public IQueryable<T> Q<T>() where T : class => Set<T>();

    /// <summary>
    /// Sperre bis zum Ende der laufenden Transaktion, z. B. für fortlaufende Nummern (zwei gleichzeitige Aufnahmen bekommen nicht dieselbe
    /// Mitgliedsnummer). Ohne Transaktion wirkungslos; der Anbieter setzt sie um.
    /// </summary>
    public virtual Task SperrenAsync(string schluessel, CancellationToken abbruch = default) => Task.CompletedTask;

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
        base.OnModelCreating(builder);   // ASP.NET Core Identity (Baustein „Anmeldung“ aus webkern)
        Webkern.Sicherheit.AnmeldeModell.Konfigurieren(builder);
        foreach (var typ in Entitaetstypen)
        {
            var e = builder.Entity(typ);
            e.ToTable(typ.Name);
            if (typeof(BitemporaleVersion).IsAssignableFrom(typ))
            {
                e.HasOne(typeof(Vorgang), nameof(BitemporaleVersion.ErfasstDurch)).WithMany()
                    .HasForeignKey(nameof(BitemporaleVersion.ErfasstDurchId)).OnDelete(DeleteBehavior.Restrict);
                e.HasOne(typeof(Vorgang), nameof(BitemporaleVersion.ErsetztDurch)).WithMany()
                    .HasForeignKey(nameof(BitemporaleVersion.ErsetztDurchId)).OnDelete(DeleteBehavior.Restrict);
                var schluessel = typ.GetCustomAttribute<ZeitlichkeitAttribute>()!.Schluessel;
                if (schluessel.Count > 0)
                {
                    e.HasIndex(schluessel.ToArray());
                }
            }

            foreach (var p in typ.GetProperties().Where(p => p.CanWrite && (p.PropertyType == typeof(Guid) || p.PropertyType == typeof(Guid?))))
            {
                if (p.Name is "Id" or nameof(BitemporaleVersion.ErfasstDurchId) or nameof(BitemporaleVersion.ErsetztDurchId))
                {
                    continue;
                }

                var ziel = Fremdschluessel.Ziel(typ, p.Name);
                if (ziel is not null)
                {
                    e.HasOne(ziel).WithMany().HasForeignKey(p.Name).OnDelete(DeleteBehavior.Restrict);
                }
                else
                {
                    e.HasIndex(p.Name);
                }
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
        builder.Entity<Domain.Identitaet.Zugang>().HasIndex(z => z.Kennung).IsUnique();
        builder.Entity<Domain.Identitaet.Zugang>().HasIndex(z => z.PersonId).IsUnique();
        builder.Entity<Domain.Identitaet.Sicherheitsereignis>().HasIndex(e => e.Zeitpunkt);
        builder.Entity<Domain.Turniere.Losprotokoll>().HasIndex(l => l.TurnierId).IsUnique();                  // ein Los je Turnier
        builder.Entity<Domain.Turniere.Gruppeneinteilung>().HasIndex(g => new { g.LosprotokollId, g.TurniermannschaftId }).IsUnique();
        builder.Entity<Domain.Turniere.Spiel>().HasIndex(s => new { s.TurnierId, s.Nummer }).IsUnique();
        builder.Entity<Domain.Turniere.Geraetezugang>().HasIndex(g => g.CodeHash).IsUnique();
        builder.Entity<Domain.Turniere.Losentscheidplatz>().HasIndex(p => new { p.LosentscheidId, p.TurniermannschaftId }).IsUnique();
        builder.Entity<Domain.Antraege.Antragsentscheidung>().HasIndex(x => x.MitgliedsantragId).IsUnique();     // eine Entscheidung je Antrag
        builder.Entity<Domain.Antraege.Antragsabteilung>().HasIndex(x => new { x.MitgliedsantragId, x.EinheitId }).IsUnique();
        builder.Entity<Domain.Antraege.Einbettungsseite>().HasIndex(x => x.Adresse).IsUnique();
        builder.Entity<Domain.Auswaerts.Mitfahrt>().HasIndex(m => m.MitfahrgesuchId).IsUnique();                  // ein Auto je Gesuch
        builder.Entity<Domain.Auswaerts.Kaderanpassung>().HasIndex(k => new { k.AuswaertsturnierId, k.PersonId }).IsUnique();
        builder.Entity<Domain.Fundbuero.Fundsachenausgabe>().HasIndex(a => a.FundsacheId).IsUnique();           // eine Übergabe je Fundsache
        builder.Entity<Domain.Turniere.Folienplanschritt>().HasIndex(f => new { f.TurnierId, f.GeraetezugangId, f.Position }).IsUnique();
        builder.Entity<Domain.Turniere.Turnierkriterium>().HasIndex(k => new { k.TurnierId, k.Position }).IsUnique();
        builder.Entity<Domain.Turniere.Geraetezugangswiderruf>().HasIndex(w => w.GeraetezugangId).IsUnique();
        builder.Entity<Domain.Termine.Kalenderabo>().HasIndex(a => a.CodeHash).IsUnique();
        builder.Entity<Domain.Termine.Kalenderabo>().HasIndex(a => a.PersonId).IsUnique().HasFilter("\"WiderrufenAm\" IS NULL");   // ein gültiger Link je Person
        builder.Entity<Domain.Kommunikation.Pushabo>().HasIndex(a => a.Endpunkt).IsUnique().HasFilter("\"BeendetAm\" IS NULL");   // ein Browser meldet einer Person
        builder.Entity<Domain.Kommunikation.Postausgangseintrag>().ToTable(t => t.HasCheckConstraint("Postausgangseintrag_Geraet_bei_Push",
            "(\"Weg\" = 'Push') = (\"PushaboId\" IS NOT NULL)"));
        // Nachricht an eine Person oder an die antragstellende Person eines Mitgliedsantrags, nie beides und nie keines
        builder.Entity<Domain.Kommunikation.Postausgangseintrag>().ToTable(t => t.HasCheckConstraint("Postausgangseintrag_ein_Empfaenger",
            "(\"EmpfaengerPersonId\" IS NULL) <> (\"MitgliedsantragId\" IS NULL)"));
        ModellErgaenzen(builder);
    }

    /// <summary>Anbieterspezifische Ergänzungen (Collation, Erweiterungen).</summary>
    protected virtual void ModellErgaenzen(ModelBuilder modell)
    {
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
    public static readonly IReadOnlySet<string> Polymorph = new HashSet<string> { "BezugId", "GegenstandId" };

    public static readonly IReadOnlySet<string> LangeTexte = new HashSet<string> { "Text", "Grund", "Bemerkung", "Notizen", "Endpunkt" };

    private static readonly Dictionary<string, string> Synonyme = new()
    {
        ["Kind"] = "Person", ["GesperrtePerson"] = "Person", ["HandelndePerson"] = "Person", ["EmpfaengerPerson"] = "Person", ["UebergeordneteEinheit"] = "Einheit", ["ErfassendePerson"] = "Person", ["MeldendePerson"] = "Person", ["FahrendePerson"] = "Person",
        ["HeimMannschaft"] = "Turniermannschaft", ["GastMannschaft"] = "Turniermannschaft", ["HeimVorspiel"] = "Spiel", ["GastVorspiel"] = "Spiel",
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
        if (Synonyme.TryGetValue(name, out var synonym))
        {
            name = synonym;
        }

        return TypNachName.GetValueOrDefault(name);
    }
}
