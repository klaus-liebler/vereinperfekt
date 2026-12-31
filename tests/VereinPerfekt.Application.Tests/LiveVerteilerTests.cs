using System.Text;
using System.Text.Json;
using VereinPerfekt.Application.Laeufe;
using VereinPerfekt.Application.Live;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Laeufe;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Tests;

/// <summary>Datenpakete der Live-Seite (FA-907 bis FA-912), ohne Datenbank mit einer nachgestellten Quelle.</summary>
public sealed class LiveVerteilerTests : IDisposable
{
    private static CancellationToken A => TestContext.Current.CancellationToken;

    private sealed class Uhr : TimeProvider
    {
        public DateTimeOffset Jetzt { get; set; } = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Jetzt;
    }

    private sealed class Quelle : ILivequelle
    {
        public Turnieransicht Ansicht { get; set; } = Bauen(2, 4);

        public int Geladen { get; private set; }

        public bool Kaputt { get; set; }

        public Task<IReadOnlyList<Guid>> IdsAsync(CancellationToken abbruch) => Task.FromResult<IReadOnlyList<Guid>>([Ansicht.Id]);

        public Task<Livedaten> LadenAsync(Guid id, CancellationToken abbruch)
        {
            Geladen++;
            return Kaputt ? throw new InvalidOperationException("nachgestellt") : Task.FromResult(Livezuschnitt.Daten(Ansicht));
        }

        /// <summary>Trägt ein Ergebnis ein, wie es der Turnierdienst danach liefern würde.</summary>
        public void Ergebnis(int nummer, int heim, int gast) =>
            Ansicht = Ansicht with { Spiele = Ansicht.Spiele.Select(s => s.Nummer == nummer ? s with { ToreHeim = heim, ToreGast = gast, Meldungen = 1 } : s).ToList() };
    }

    private readonly Uhr uhr = new();
    private readonly Quelle quelle = new();
    private readonly Turnierereignisse ereignisse = new();
    private readonly LiveVerteiler verteiler;

    public LiveVerteilerTests() => verteiler = new(quelle, ereignisse, uhr);

    public void Dispose() => verteiler.Dispose();

    private string Code => LiveVerteiler.Code(quelle.Ansicht.Id);

    private void Eintragen(int nummer, int heim, int gast)
    {
        quelle.Ergebnis(nummer, heim, gast);
        ereignisse.Melden(quelle.Ansicht.Id);
    }

    private static Turnieransicht Bauen(int felder, int spiele, int mannschaften = 4, string name = "Team")
    {
        var teams = Enumerable.Range(1, mannschaften).Select(i => new MannschaftAnsicht(Guid.NewGuid(), $"{name} {i}", "Verein", i, "A", "vertraulicher Hinweis")).ToList();
        return new(Guid.NewGuid(), Guid.NewGuid(), "Cup", "Halle", new DateOnly(2026, 12, 20), new TimeOnly(10, 0), "E-Jugend", Regelwerk.Fussball, felder, 1,
            Turnierphase.Gruppenphase, teams, 7, "Los", null,
            new Dictionary<string, IReadOnlyList<Tabellenzeile>> { ["A"] = teams.Select((t, i) => new Tabellenzeile(t.Id, i + 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, false)).ToList() },
            Enumerable.Range(1, spiele).Select(i => new SpielAnsicht(Guid.NewGuid(), i, Spielstufe.Gruppenphase, "A", null, (i - 1) % felder + 1,
                new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero), teams[0].Id, teams[1].Id, teams[0].Name, teams[1].Name, null, null, 0)).ToList(),
            [("Finale", "Team 1", "Team 2")], [Kriterium.Punkte], []);
    }

    [Fact]
    public async Task Nur_geaenderte_Pakete_bekommen_eine_neue_Version_die_erste_Aenderung_sofort()
    {
        var stand = (await verteiler.OeffnenAsync(Code, A))!;
        stand.Versionen().Keys.ShouldBe(["endrunde", "feld-1", "feld-2", "gruppe-A", "spielplan", "start"]);
        var vorher = stand.Versionen();

        Eintragen(1, 2, 0);   // Feld 1
        await verteiler.OeffnenAsync(Code, A);

        var nachher = stand.Versionen();
        nachher.Where(p => p.Value != vorher[p.Key]).Select(p => p.Key).ShouldBe(["feld-1", "gruppe-A", "spielplan", "start"]);
        Encoding.UTF8.GetString(stand.Pakete["feld-1"].Inhalt).ShouldContain("\"toreHeim\":2");

        // Meldung ohne Änderung: gleiche Versionen
        uhr.Jetzt += TimeSpan.FromMinutes(5);
        ereignisse.Melden(quelle.Ansicht.Id);
        await verteiler.OeffnenAsync(Code, A);
        stand.Versionen().ShouldBe(nachher);
    }

    [Fact]
    public async Task Hoechstens_alle_N_Sekunden_und_der_letzte_Stand_geht_nie_verloren()
    {
        var stand = (await verteiler.OeffnenAsync(Code, A))!;
        Eintragen(1, 1, 0);
        await verteiler.OeffnenAsync(Code, A);
        var erste = stand.Pakete["feld-1"].Version;

        uhr.Jetzt += TimeSpan.FromSeconds(5);
        Eintragen(1, 2, 0);
        Eintragen(2, 0, 3);
        await verteiler.OeffnenAsync(Code, A);
        stand.Pakete["feld-1"].Version.ShouldBe(erste);                                                     // wartet auf den Takt
        Encoding.UTF8.GetString(stand.Pakete["feld-2"].Inhalt).ShouldContain("\"toreGast\":3");             // anderes Paket, eigene Ruhephase

        uhr.Jetzt += TimeSpan.FromSeconds(10);   // 15 s nach der ersten, ohne neue Meldung
        await verteiler.OeffnenAsync(Code, A);
        Encoding.UTF8.GetString(stand.Pakete["feld-1"].Inhalt).ShouldContain("\"toreHeim\":2");
    }

    [Fact]
    public async Task Zuschauer_kosten_keine_Arbeit_und_Unbekanntes_gibt_nichts()
    {
        await Task.WhenAll(Enumerable.Range(0, 500).Select(_ => verteiler.OeffnenAsync(Code, A)));
        quelle.Geladen.ShouldBe(1);
        (await verteiler.OeffnenAsync("0000000000", A)).ShouldBeNull();
    }

    [Fact]
    public async Task Tabellen_die_nicht_oeffentlich_sind_verschwinden_sofort()
    {
        var stand = (await verteiler.OeffnenAsync(Code, A))!;
        Encoding.UTF8.GetString(stand.Pakete["gruppe-A"].Inhalt).ShouldContain("\"tabelle\":");
        Eintragen(1, 1, 0);
        await verteiler.OeffnenAsync(Code, A);

        uhr.Jetzt += TimeSpan.FromSeconds(1);
        quelle.Ansicht = quelle.Ansicht with { RanglisteOeffentlich = false };
        ereignisse.Melden(quelle.Ansicht.Id);
        await verteiler.OeffnenAsync(Code, A);
        Encoding.UTF8.GetString(stand.Pakete["gruppe-A"].Inhalt).ShouldNotContain("tabelle");
        Encoding.UTF8.GetString(stand.Pakete["endrunde"].Inhalt).ShouldNotContain("vorschau");
        Encoding.UTF8.GetString(stand.Pakete["start"].Inhalt).ShouldContain("\"rangliste\":false");
    }

    [Fact]
    public async Task Meldekanal_nennt_nur_abonnierte_Pakete_und_nur_Neues()
    {
        var stand = (await verteiler.OeffnenAsync(Code, A))!;
        await using var kanal = verteiler.MeldungenAsync(stand, ["start", "feld-2"], A).GetAsyncEnumerator(A);
        (await kanal.MoveNextAsync()).ShouldBeTrue();
        kanal.Current!.Keys.ShouldBe(["feld-2", "start"]);
        var vorher = kanal.Current["feld-2"];

        var naechste = kanal.MoveNextAsync().AsTask();
        Eintragen(2, 1, 1);
        (await naechste.WaitAsync(TimeSpan.FromSeconds(5), A)).ShouldBeTrue();
        kanal.Current!["feld-2"].ShouldNotBe(vorher);
    }

    [Fact]
    public async Task Nach_einem_Fehler_bleibt_der_alte_Stand_und_der_naechste_Versuch_holt_auf()
    {
        var stand = (await verteiler.OeffnenAsync(Code, A))!;
        quelle.Kaputt = true;
        Eintragen(1, 4, 0);
        await Should.ThrowAsync<InvalidOperationException>(() => verteiler.OeffnenAsync(Code, A));
        stand.Pakete.Count.ShouldBe(6);
        quelle.Kaputt = false;
        await verteiler.OeffnenAsync(Code, A);
        Encoding.UTF8.GetString(stand.Pakete["feld-1"].Inhalt).ShouldContain("\"toreHeim\":4");
    }

    [Fact]
    public void Grosse_Turniere_bleiben_unter_64_KiB_je_Paket()
    {
        var pakete = Livezuschnitt.Pakete(Bauen(16, 420, 128, "SG Überlanger Vereinsname mit Ortsteil und Zusatz, Abteilung Jugendfußball 1921 e. V."));
        pakete.Keys.Count(k => k.Split('~')[0] == "spielplan").ShouldBe(5);
        pakete.Values.Max(p => p.Length).ShouldBeLessThanOrEqualTo(Livezuschnitt.BytesHoechstens);
    }

    [Fact]
    public void Oeffentlich_sind_genau_diese_Felder()
    {
        quelle.Ergebnis(1, 1, 0);
        var a = quelle.Ansicht;
        var (an, zeichen) = (new DateTimeOffset(2026, 5, 23, 8, 0, 0, TimeSpan.Zero), new Zeichenansicht(Guid.NewGuid(), "SVA", "#1f4e8c", "Auental!"));
        var offen = a.Spiele.Where(s => !s.Gespielt).ToList();
        a = a with
        {
            Mannschaften = a.Mannschaften.Select(m => m with { Name = "name", Zeichen = zeichen }).ToList(),   // der Name ist im Paket der Schlüssel zum Zeichen
            Entfallen = [a.Spiele[0]],
            Spiele = [.. a.Spiele.Except(offen), offen[0] with { Verlauf = new(an, null, an, TimeSpan.Zero) }, offen[1] with { Verlauf = new(an, null, null, TimeSpan.FromMinutes(4)) }, offen[2] with { Voraussichtlich = an }],
        };
        var pakete = Livezuschnitt.Pakete(a).Values;
        pakete.ShouldAllBe(p => !Encoding.UTF8.GetString(p).Contains("vertraulich"));
        Felder(pakete).ShouldBe("beginn bild datum dauer endrunde entfallen farbe feld felder gast gegentore gleichstand gruppen heim jetzt korrigiert kuerzel laeuft mannschaften name nr ort phase "
            + "platz punkte rangliste ruf runde schrift spaeter spiele tabelle tore toreGast toreHeim uhrAb uhrStand unterbrochen vorschau zeichen zeit");
    }

    private static string Felder(IEnumerable<byte[]> pakete)
    {
        var namen = new SortedSet<string>(StringComparer.Ordinal);
        void Sammeln(JsonElement e)
        {
            foreach (var kind in e.ValueKind == JsonValueKind.Array ? e.EnumerateArray().ToList() : [])
            {
                Sammeln(kind);
            }

            foreach (var feld in e.ValueKind == JsonValueKind.Object ? e.EnumerateObject().ToList() : [])
            {
                namen.Add(feld.Name);
                Sammeln(feld.Value);
            }
        }

        foreach (var paket in pakete)
        {
            Sammeln(JsonDocument.Parse(paket).RootElement);
        }

        return string.Join(" ", namen);
    }

    private static Livedaten Lauf(int starts, bool namen = true)
    {
        var zeilen = Enumerable.Range(1, starts).Select(i => new Ranglistenzeile(Guid.NewGuid(), i, namen ? $"Maximiliane Überlanger-Nachname {i}" : $"Startnr. {i}", namen,
            namen ? "SG Überlanger Vereinsname mit Ortsteil, Lauftreff 1921 e. V." : null, i % 2 == 0 ? "W40" : "MU18", i % 2 == 0 ? Laufwertung.Frauen : Laufwertung.Maenner, Startart.ZuFuss, Zielstand.ImZiel, 1_200_000 + i, i, i,
            namen ? "Überlanger-Nachname" : null)).ToList();
        return Laufzuschnitt.Schneiden(new Lauf { VeranstaltungId = Guid.NewGuid(), Bezeichnung = "Volkslauf", Text = "vertraulich", Meldeschluss = default }, new() { EinheitId = Guid.NewGuid(), Name = "Fest", Ort = "Park", ErsterTag = new(2026, 12, 20), Beginn = new(9, 0) },
            [(new Laufwettbewerb { Name = "10 km", Beginn = new(10, 0), NummerVon = 1, NummerBis = starts }, zeilen)]);
    }

    [Fact]
    public void Lauf_mit_zehntausend_Starts_bleibt_in_kleinen_Paketen()
    {
        var daten = Lauf(10_000);
        daten.Pakete.Values.Max(p => p.Length).ShouldBeLessThanOrEqualTo(Livezuschnitt.BytesHoechstens);
        daten.Pakete.Keys.Count(k => k.Split('~')[0] == "w1-frauen").ShouldBe(50);
        daten.Pakete.Keys.Where(k => k.StartsWith("nr-", StringComparison.Ordinal)).Select(k => k.Split('~')[0]).Distinct().Count().ShouldBe(40);
        daten.Pakete.Keys.ShouldContain("name-u");
    }

    [Fact]
    public void Beim_Lauf_sind_genau_diese_Felder_oeffentlich()
    {
        var daten = Lauf(5);
        Felder(daten.Pakete.Values).ShouldBe("art beginn datum ergebnis ergebnisse gesamt klasse klassen name nr ort paket platz rangliste verein vorlaeufig w wer wettbewerbe zeilen");
        Lauf(5, false).Pakete.Keys.ShouldNotContain(k => k.StartsWith("name-", StringComparison.Ordinal));
        daten.Oeffentlich.IsSubsetOf(Lauf(5, false).Oeffentlich).ShouldBeFalse();   // Widerruf: geht ohne Rücksicht auf den Takt hinaus
    }

    [Theory]
    [InlineData(2016, 2026, false)]
    [InlineData(2015, 2026, false)]
    [InlineData(2014, 2026, true)]
    [InlineData(null, 2026, true)]
    public void Rangliste_ist_bei_Kindern_in_der_Vorgabe_nicht_oeffentlich(int? jahrgang, int jahr, bool erwartet) =>
        Liveregeln.RanglisteVorgabe(jahrgang, jahr).ShouldBe(erwartet);
}
