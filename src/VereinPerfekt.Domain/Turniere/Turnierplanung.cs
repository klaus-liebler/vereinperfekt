namespace VereinPerfekt.Domain.Turniere;

/// <summary>Ein angesetztes Gruppenspiel (UC-804).</summary>
public sealed record Ansetzung(int Nummer, string Gruppe, int Runde, Guid Heim, Guid Gast, int Feld, DateTimeOffset Beginn);

/// <summary>Seite eines K.o.-Spiels: feste Mannschaft oder Sieger/Verlierer eines Vorspiels (Index in der Liste der Endrundenspiele).</summary>
public sealed record KoSeite(Guid? Mannschaft, int? Vorspiel = null, bool Sieger = true)
{
    public static KoSeite Fest(Guid mannschaft) => new(mannschaft);

    public static KoSeite SiegerAus(int vorspiel) => new(null, vorspiel);

    public static KoSeite VerliererAus(int vorspiel) => new(null, vorspiel, false);
}

/// <summary>Ein Spiel der Endrunde, Runde 1 = erste K.o.-Runde.</summary>
public sealed record KoAnsetzung(int Runde, string Bezeichnung, KoSeite Heim, KoSeite Gast);

/// <summary>Für die Auflösung der Besetzung: ein Spiel mit festen Mannschaften oder Verweisen auf Vorspiele.</summary>
public sealed record Spielverweis(Guid Id, Guid? Heim, Guid? Gast, Guid? HeimVorspiel, bool HeimSieger, Guid? GastVorspiel, bool GastSieger);

/// <summary>Tatsächliche Besetzung eines Spiels; leer, solange ein Vorspiel nicht entschieden ist.</summary>
public sealed record Besetzung(Guid? Heim, Guid? Gast)
{
    public bool Vollstaendig => Heim is not null && Gast is not null;
}

/// <summary>Planung und Auswertung eines Turniers mit Gruppenphase und K.o.-Endrunde (FA-801, FA-803). Reine Funktionen.</summary>
public static class Turnierplanung
{
    /// <summary>
    /// Setzt die Gruppenspiele auf Felder und Zeiten: Runde für Runde über alle Gruppen, je Zeitfenster höchstens ein Spiel je Mannschaft.
    /// Ein Spiel, dessen Mannschaft im Zeitfenster schon spielt, rückt ins nächste Fenster.
    /// </summary>
    public static IReadOnlyList<Ansetzung> Gruppenspiele(IReadOnlyDictionary<string, IReadOnlyList<Guid>> gruppen, int felder,
        DateTimeOffset beginn, TimeSpan takt)
    {
        ArgumentNullException.ThrowIfNull(gruppen);
        ArgumentOutOfRangeException.ThrowIfLessThan(felder, 1);
        var offen = gruppen
            .SelectMany(g => Rundenturnier.Spielplan(g.Value).Select(b => (Gruppe: g.Key, Begegnung: b)))
            .OrderBy(x => x.Begegnung.Runde).ThenBy(x => x.Gruppe, StringComparer.Ordinal)
            .ToList();

        var plan = new List<Ansetzung>(offen.Count);
        var fenster = 0;
        while (offen.Count > 0)
        {
            var belegt = new HashSet<Guid>();
            var feld = 0;
            for (var i = 0; i < offen.Count && feld < felder;)
            {
                var (gruppe, b) = offen[i];
                if (belegt.Contains(b.Heim) || belegt.Contains(b.Gast))
                {
                    i++;
                    continue;
                }

                belegt.Add(b.Heim);
                belegt.Add(b.Gast);
                feld++;
                plan.Add(new Ansetzung(plan.Count + 1, gruppe, b.Runde, b.Heim, b.Gast, feld, beginn + takt * fenster));
                offen.RemoveAt(i);
            }

            fenster++;
        }

        return plan;
    }

    /// <summary>
    /// Endrunde aus den Gruppenplatzierungen (je Gruppe die ersten zwei, über Kreuz): erste K.o.-Runde mit festen Mannschaften, danach
    /// Sieger gegen Sieger bis zum Finale; auf Wunsch Spiel um Platz 3 vor dem Finale.
    /// </summary>
    public static IReadOnlyList<KoAnsetzung> Endrunde(IReadOnlyList<IReadOnlyList<Guid>> gruppenplatzierungen, bool spielUmPlatzDrei)
    {
        var erste = KoBaum.UeberKreuz(gruppenplatzierungen);
        var spiele = new List<KoAnsetzung>();
        var runde = 1;
        var name = KoBaum.Rundenname(erste.Count);
        spiele.AddRange(erste.Select((p, i) => new KoAnsetzung(runde, Bezeichnen(name, i, erste.Count), KoSeite.Fest(p.A!.Value), KoSeite.Fest(p.B!.Value))));
        var vorrunde = Enumerable.Range(0, erste.Count).ToList();
        while (vorrunde.Count > 1)
        {
            runde++;
            var paare = vorrunde.Count / 2;
            name = KoBaum.Rundenname(paare);
            if (paare == 1 && spielUmPlatzDrei)
            {
                spiele.Add(new KoAnsetzung(runde, "Spiel um Platz 3", KoSeite.VerliererAus(vorrunde[0]), KoSeite.VerliererAus(vorrunde[1])));
            }

            var naechste = new List<int>(paare);
            for (var i = 0; i < paare; i++)
            {
                naechste.Add(spiele.Count);
                spiele.Add(new KoAnsetzung(runde, Bezeichnen(name, i, paare), KoSeite.SiegerAus(vorrunde[2 * i]), KoSeite.SiegerAus(vorrunde[2 * i + 1])));
            }

            vorrunde = naechste;
        }

        return spiele;
    }

    /// <summary>
    /// Löst die Besetzung aller Spiele auf (Vorspiele müssen in der Liste vorher stehen). Ein K.o.-Spiel ohne Sieger (Unentschieden oder
    /// kein Ergebnis) lässt die Folgespiele offen. Gegen eine zurückgezogene Mannschaft kommt die andere ohne Spiel weiter.
    /// </summary>
    public static IReadOnlyDictionary<Guid, Besetzung> Besetzungen(IReadOnlyList<Spielverweis> spiele,
        IReadOnlyDictionary<Guid, (int Heim, int Gast)> ergebnisse, IReadOnlySet<Guid>? zurueckgezogen = null)
    {
        ArgumentNullException.ThrowIfNull(spiele);
        ArgumentNullException.ThrowIfNull(ergebnisse);
        var besetzung = new Dictionary<Guid, Besetzung>(spiele.Count);
        foreach (var s in spiele)
        {
            besetzung[s.Id] = new Besetzung(
                s.Heim ?? Aus(s.HeimVorspiel, s.HeimSieger),
                s.Gast ?? Aus(s.GastVorspiel, s.GastSieger));
        }

        return besetzung;

        Guid? Aus(Guid? vorspiel, bool sieger)
        {
            if (vorspiel is not { } v || !besetzung.TryGetValue(v, out var b) || !b.Vollstaendig)
            {
                return null;
            }

            bool heimGewinnt;
            if (ergebnisse.TryGetValue(v, out var e))
            {
                if (e.Heim == e.Gast)
                {
                    return null;
                }

                heimGewinnt = e.Heim > e.Gast;
            }
            else if (zurueckgezogen is not null && (zurueckgezogen.Contains(b.Heim!.Value) || zurueckgezogen.Contains(b.Gast!.Value)))
            {
                heimGewinnt = !zurueckgezogen.Contains(b.Heim!.Value);
            }
            else
            {
                return null;
            }

            return heimGewinnt == sieger ? b.Heim : b.Gast;
        }
    }

    /// <summary>„Halbfinale 1“, „Halbfinale 2“ bzw. „Finale“ ohne Nummer.</summary>
    private static string Bezeichnen(string rundenname, int index, int anzahl) => anzahl == 1 ? rundenname : $"{rundenname} {index + 1}";
}
