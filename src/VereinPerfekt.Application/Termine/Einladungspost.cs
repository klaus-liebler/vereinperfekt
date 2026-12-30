using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Application.Teilhabe;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Termine;

/// <summary>Warum Post zu einer Einladung hinausgeht; steht als Anlass im Postausgang und verhindert dort eine zweite.</summary>
internal static class Einladungsanlass
{
    public const string Einladung = "Termineinladung";

    /// <summary>Mail, weil die Mitteilung niemanden erreicht hat oder unbeantwortet blieb (FA-723).</summary>
    public const string Ersatz = "Termineinladung als Mail";

    public const string Erinnerung = "Erinnerung an Einladung";

    /// <summary>Vor Aufführungen und Turnieren mit der geltenden Antwort (FA-720).</summary>
    public const string Bald = "Termin steht bevor";

    /// <summary>Aus der Vorabanfrage wurde ein fester Termin; an alle, die „ich könnte“ gesagt haben (FA-726).</summary>
    public const string Fest = "Termin steht fest";

    /// <summary>Der Verein nimmt nicht teil; an alle Gefragten außer denen, die schon abgesagt hatten (FA-726).</summary>
    public const string Abgelehnt = "Keine Teilnahme";
}

/// <summary>
/// Verschickt Einladungen und Erinnerungen mit persönlichen Antwort-Links (UC-710, FA-713, FA-722). Gespeichert wird nur der Hash des Codes. Im Postausgang steht ein Platzhalter; der Code
/// liegt verschlüsselt am Link, bis die Nachricht verschickt ist, und wird dann vergessen.
/// </summary>
internal sealed partial class Einladungspost(Datenbank db, Postausgang postausgang, IFeldschutz schutz, OeffentlicheAdresse adresse, TimeProvider zeit)
{
    public const string Pfad = "antwort";

    /// <summary>Anfrage an Helfer, mit persönlichem Link zum Eintragen (UC-1402).</summary>
    internal const string Helferanlass = "Helferanfrage";

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    /// <summary>
    /// Verschickt Post zu Einladungen eines gemeinsamen Vorgangs, ohne zu speichern: je Person eine Mail mit allen Terminen, je Gerät und vertretener Person eine Mitteilung.
    /// </summary>
    /// <param name="einladungen">Einladungen desselben Vorgangs mit ihrem Ziel und den Personen, um die es geht.</param>
    /// <param name="nur">Nur an diese Empfänger; leer = an alle Berechtigten.</param>
    /// <returns>Angeschriebene und die Personen, für die niemand erreichbar ist.</returns>
    public async Task<(int Angeschrieben, IReadOnlySet<Guid> NichtErreichbar)> SendenAsync(Vorgang vorgang, IReadOnlyList<(Einladung Einladung, Einladungsziel Ziel, IReadOnlySet<Guid> Fuer)> einladungen,
        string anlass, CancellationToken abbruch, IReadOnlySet<Guid>? nur = null)
    {
        var liste = einladungen.Where(e => e.Fuer.Count > 0).OrderBy(e => e.Ziel.BeginntAm).ToList();
        var personen = liste.SelectMany(e => e.Fuer).ToHashSet();
        if (personen.Count == 0)
        {
            return (0, new HashSet<Guid>());
        }

        var aushilfen = liste.Where(e => e.Einladung.PersonId is not null).Select(e => e.Einladung.PersonId!.Value).ToHashSet();
        var paare = await EmpfaengerAsync(db, Heute, personen, aushilfen, abbruch);
        var empfaenger = paare.Select(p => p.Empfaenger).Where(p => nur?.Contains(p) != false).Distinct().ToList();
        var wuensche = await db.Q<Zustellwunsch>().Where(w => empfaenger.Contains(w.PersonId)).ToDictionaryAsync(w => w.PersonId, w => w.Wahl, abbruch);
        var mitGeraet = (await postausgang.MitGeraetAsync(empfaenger, abbruch)).ToHashSet();
        var mails = await postausgang.MailadressenAsync(empfaenger, abbruch);
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, personen, abbruch);
        var rollen = new Dictionary<Guid, ILookup<Guid, string>>();
        foreach (var einheit in liste.Select(e => e.Ziel.EinheitId).Distinct())
        {
            rollen[einheit] = await Einladungsziele.RollenAsync(db, einheit, personen, abbruch);
        }

        var posten = liste.Select(e => e.Einladung.BesetzungspostenId).OfType<Guid>().ToList();
        var postennamen = await db.Q<Besetzungsposten>().Where(p => posten.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, abbruch);
        var staende = anlass == Einladungsanlass.Bald ? await StaendeAsync(liste, abbruch) : [];
        var vorlauf = liste[0].Ziel.BeginntAm - Vereinszeit.Lokal(zeit.GetUtcNow());
        var erreicht = new HashSet<Guid>();
        foreach (var gruppe in paare.Where(p => empfaenger.Contains(p.Empfaenger)).GroupBy(p => p.Empfaenger))
        {
            var (push, mail) = anlass is Einladungsanlass.Ersatz or Einladungsanlass.Bald ? (false, true)
                : Zustellwahlregel.Wege(wuensche.GetValueOrDefault(gruppe.Key), mitGeraet.Contains(gruppe.Key), vorlauf);
            var an = mails.GetValueOrDefault(gruppe.Key);
            push |= an is null && mitGeraet.Contains(gruppe.Key);   // Mail gewünscht, aber keine Adresse bekannt: besser eine Mitteilung als nichts
            var fuer = gruppe.Select(p => p.Fuer).Distinct().OrderBy(p => p != gruppe.Key).ThenBy(p => namen.GetValueOrDefault(p, ""), StringComparer.CurrentCulture)
                .Select(p => (Person: p, Termine: liste.Where(e => e.Fuer.Contains(p)).ToList())).ToList();
            if (mail && an is not null)
            {
                var text = new StringBuilder("Guten Tag,\n\n");
                if (liste is [{ Ziel.Lage: { } lage }] && anlass != Einladungsanlass.Bald)
                {
                    text.Append(lage.Satz).Append("\n\n");   // zuerst, ob es schon ernst ist (FA-725)
                }

                text.Append(Einleitung(anlass, liste[0].Ziel, fuer.All(f => f.Person == gruppe.Key))).Append('\n');
                if (anlass != Einladungsanlass.Bald && liste[0].Einladung.Text is { Length: > 0 } worte)
                {
                    text.Append('\n').Append(worte).Append('\n');
                }

                if (anlass is not (Einladungsanlass.Bald or Einladungsanlass.Fest))
                {
                    text.Append(fuer.Sum(f => f.Termine.Count) > 1 ? "\nEin Klick je Termin genügt:\n" : "\nEin Klick genügt:\n");
                }

                foreach (var (person, termine) in fuer)
                {
                    if (person != gruppe.Key)
                    {
                        text.Append($"\nFür {namen.GetValueOrDefault(person, "?")}:\n");
                    }

                    foreach (var t in termine)
                    {
                        var rolle = t.Einladung.BesetzungspostenId is { } p ? postennamen.GetValueOrDefault(p) : string.Join(", ", rollen[t.Ziel.EinheitId][person]);
                        Termin(text, t.Ziel, rolle, $"{adresse.Server}/{Pfad}/{Neu(vorgang, t.Einladung, gruppe.Key, person)}", anlass, liste.Count > 1, anlass == Einladungsanlass.Bald ? staende.GetValueOrDefault((t.Einladung.Id, person)) ?? "noch keine Antwort" : null);
                    }
                }

                text.Append(anlass is Einladungsanlass.Bald or Einladungsanlass.Fest ? "\n" : $"\nBitte antworten Sie bis zum {liste.Min(e => e.Einladung.AntwortBis):dd.MM.yyyy}. ");
                text.Append("Ihre Antwort können Sie bis zum Beginn über dieselben Links ändern. Die Links gelten ohne Anmeldung: Wer diese Mail weiterleitet, gibt auch die Antwort aus der Hand.");
                postausgang.Einstellen(vorgang, gruppe.Key, Zustellweg.Mail, an, Betreff(anlass, liste), text.ToString(), anlass).EinladungId = liste[0].Einladung.Id;
                erreicht.Add(gruppe.Key);
            }

            if (push)
            {
                foreach (var (person, termine) in fuer)
                {
                    // Auf dem Sperrbildschirm: Tag, Uhrzeit und Gruppe, keine Namen, Rollen oder Stimmen (FA-402)
                    var kurz = termine.Count == 1 ? $"{termine[0].Ziel.Kurz}, {termine[0].Ziel.Gruppe}" : $"{termine.Count} Termine, {termine[0].Ziel.Gruppe}";
                    await postausgang.PushEinstellenAsync(vorgang, gruppe.Key, Titel(anlass, termine[0].Ziel),
                        $"{kurz}: {(anlass == Einladungsanlass.Fest ? person == gruppe.Key ? "Sie sind dabei." : "Ihre Zusage gilt." : person != gruppe.Key ? "Bitte für Ihre Familie antworten." : termine[0].Ziel.Vorab ? "Könnten Sie?" : "Kommen Sie?")}", () => $"{Pfad}/{Neu(vorgang, termine[0].Einladung, gruppe.Key, person)}", anlass, termine[0].Einladung.Id, abbruch);
                    // Der Link führt zu allen Terminen; die übrigen brauchen trotzdem eine Zeile, an der zu sehen ist, dass die Einladung hinausging
                    foreach (var t in termine.Skip(1))
                    {
                        Link(vorgang, t.Einladung, gruppe.Key, person).CodeGeschuetzt = null;
                    }
                }

                erreicht.Add(gruppe.Key);
            }
        }

        return (erreicht.Count, personen.Where(p => !paare.Any(x => x.Fuer == p && (mails.ContainsKey(x.Empfaenger) || mitGeraet.Contains(x.Empfaenger)))).ToHashSet());
    }

    private static string Titel(string anlass, Einladungsziel z) => anlass switch
    {
        Einladungsanlass.Erinnerung => "Bitte noch antworten",
        Einladungsanlass.Fest => "Termin steht fest",
        _ => z.Vorab ? "Vorabanfrage" : "Einladung",
    };

    private static string Einleitung(string anlass, Einladungsziel z, bool nurSelbst) => anlass switch
    {
        Einladungsanlass.Erinnerung => $"{z.Gruppe} wartet noch auf Ihre Antwort.",
        Einladungsanlass.Ersatz => $"{z.Gruppe} {(z.Vorab ? "fragt vorab, wer könnte" : "lädt ein")}. Ihre Antwort fehlt noch, deshalb kommt die {(z.Vorab ? "Anfrage" : "Einladung")} auch als Mail.",
        Einladungsanlass.Bald => $"bald ist es so weit. So steht Ihre Antwort bei {z.Gruppe}. Stimmt etwas nicht, ändern Sie es bitte über den Link:",
        Einladungsanlass.Fest => $"Der Termin steht fest, {(nurSelbst ? "Sie sind dabei" : "Ihre Zusage aus der Vorabanfrage gilt")}. Geht es doch nicht, genügt ein Klick.",
        _ => z.Vorab ? $"{z.Gruppe} fragt vorab, wer könnte." : $"{z.Gruppe} lädt ein.",
    };

    private static string Betreff(string anlass, IReadOnlyList<(Einladung Einladung, Einladungsziel Ziel, IReadOnlySet<Guid> Fuer)> liste)
    {
        var was = liste.Count == 1 ? $"{liste[0].Ziel.Titel} am {liste[0].Ziel.Datum:dd.MM.}" : $"{liste.Count} Termine";
        return anlass switch
        {
            Einladungsanlass.Erinnerung => $"Bitte antworten: {was}, {liste[0].Ziel.Gruppe}",
            Einladungsanlass.Bald => $"Bald: {was}, {liste[0].Ziel.Gruppe}",
            Einladungsanlass.Fest => $"Termin steht fest: {was}, {liste[0].Ziel.Gruppe}",
            _ => $"{(liste[0].Ziel.Vorab ? "Vorabanfrage" : "Einladung")}: {was}, {liste[0].Ziel.Gruppe}",
        };
    }

    private static void Termin(StringBuilder text, Einladungsziel z, string? rolle, string link, string anlass, bool mitLage, string? stand)
    {
        text.Append($"\n{z.Titel}: {z.Wann}\n");
        void Zeile(string name, string? wert)
        {
            if (!string.IsNullOrEmpty(wert))
            {
                text.Append(name).Append(": ").Append(wert).Append('\n');
            }
        }

        if (mitLage && z.Lage is { } lage)
        {
            text.Append(lage.Satz).Append('\n');
        }

        Zeile("Ort", z.Ort);
        Zeile("Treffpunkt", z.Treffpunkt);
        Zeile("Barrierefreiheit", z.Barrierefreiheit);
        Zeile("Es geht um", string.Join(", ", z.Inhalt));
        Zeile("Besetzung", rolle);
        Zeile("Hinweis", z.Hinweis);
        if (z is { Art: Zielart.Auswaertsturnier, Vorab: false })
        {
            text.Append("Mitfahrgelegenheiten bieten und suchen Sie in VereinPerfekt beim Turnier.\n");
        }

        Zeile("Ihre Antwort", stand);
        Zeile("Termin ansehen", link);   // zuerst der harmlose Link, falls ein Prüfprogramm nur diesen öffnet (FA-714)
        if (anlass == Einladungsanlass.Fest)
        {
            Zeile("In den Kalender", $"{link}?a=zusage&k=1");
            Zeile("Absagen", $"{link}?a=absage");
        }
        else if (stand is null && z.Vorab)
        {
            Zeile("Ich könnte", $"{link}?a=zusage");
            Zeile("Ich kann nicht", $"{link}?a=absage");
        }
        else if (stand is null)
        {
            Zeile("Zusagen", $"{link}?a=zusage");
            Zeile("Zusagen und in den Kalender", $"{link}?a=zusage&k=1");
            Zeile("Absagen", $"{link}?a=absage");
        }
    }

    private async Task<Dictionary<(Guid Einladung, Guid Person), string?>> StaendeAsync(IReadOnlyList<(Einladung Einladung, Einladungsziel Ziel, IReadOnlySet<Guid> Fuer)> liste, CancellationToken abbruch)
    {
        var letzte = await Rueckmeldungen.LetzteJeZielAsync(db, liste.Select(e => e.Ziel.Id!.Value).Distinct().ToList(), abbruch);
        return liste.SelectMany(e => e.Fuer.Select(p => (Schluessel: (e.Einladung.Id, p), Stand: letzte.GetValueOrDefault((e.Ziel.Id!.Value, p))?.Antwort)))
            .ToDictionary(x => x.Schluessel, x => x.Stand switch { Antwort.Zusage => "zugesagt", Antwort.Absage => "abgesagt", _ => null });
    }

    /// <summary>Neuer Antwort-Link; liefert den Platzhalter für den Code.</summary>
    private string Neu(Vorgang vorgang, Einladung einladung, Guid empfaenger, Guid fuer) => Platz(Link(vorgang, einladung, empfaenger, fuer));

    private Zugangslink Link(Vorgang vorgang, Einladung einladung, Guid empfaenger, Guid fuer)
    {
        var link = MitCode(new Zugangslink { Art = Zugangslinkart.Antwort, EinladungId = einladung.Id, PersonId = empfaenger, FuerPersonId = fuer }, schutz, vorgang);
        db.Add(link);
        return link;
    }

    /// <summary>Gibt dem Link einen langen Code, der bis zum Versand nur verschlüsselt vorliegt.</summary>
    internal static Zugangslink MitCode(Zugangslink link, IFeldschutz schutz, Vorgang vorgang)
    {
        var code = Zugangslink.LangerCode();
        link.CodeHash = Zugangslink.Hash(code);
        link.CodeGeschuetzt = schutz.Verschluesseln(code, Bindung(link.Id));
        link.AngelegtVon(vorgang);
        return link;
    }

    /// <summary>Platzhalter für den Code im Text der Nachricht.</summary>
    internal static string Platz(Zugangslink link) => $"{{{{antwort:{link.Id:N}}}}}";

    /// <summary>
    /// Wer für diese Personen antworten darf und deshalb die Einladung bekommt: Volljährige selbst, Kinder, denen die Eltern es überlassen haben (FA-506), Eltern und Betreuung mit Befugnis „An- und Abmeldung“; Begleitpersonen nur, wenn es sonst niemanden gibt.
    /// </summary>
    /// <param name="aushilfen">Antworten immer selbst; über ihre Familie weiß der Verein nichts.</param>
    internal static async Task<List<(Guid Empfaenger, Guid Fuer)>> EmpfaengerAsync(Datenbank db, DateOnly heute, IReadOnlyCollection<Guid> personen, IReadOnlySet<Guid> aushilfen, CancellationToken abbruch)
    {
        var geboren = await db.Gueltig<Personenkern>(heute).Where(k => personen.Contains(k.PersonId)).ToDictionaryAsync(k => k.PersonId, k => k.Geburtsdatum, abbruch);
        var vertretend = (await Familienrechte.VertretungenAsync(db, heute, s => personen.Contains(s.KindId), abbruch)).Where(v => v.Befugnisse.Contains(Befugnis.Abmeldung)).ToLookup(v => v.KindId, v => v.PersonId);
        var begleitend = (await db.Gueltig<Bezugsperson>(heute).Where(b => b.Funktion == Bezugsfunktion.Begleitperson && personen.Contains(b.KindId)).ToListAsync(abbruch)).ToLookup(b => b.KindId, b => b.PersonId);
        var selbst = await Selbstantworten.VonAsync(db, heute, personen, abbruch);
        return personen.SelectMany(p =>
        {
            var an = vertretend[p].ToList();
            if (aushilfen.Contains(p) || (geboren.TryGetValue(p, out var g) && Lebensalter.Volljaehrig(g, heute)))
            {
                an.Add(p);
            }

            // Ein Kind, das selbst antwortet, ersetzt niemanden: Die Erwachsenen bekommen die Einladung weiter
            return (an.Count > 0 ? an : begleitend[p]).Concat(selbst.Contains(p) ? [p] : []).Distinct().Select(e => (e, p));
        }).ToList();
    }

    // ---------- Codes im Postausgang ----------

    private static string Bindung(Guid link) => $"Zugangslink:{link}";

    [GeneratedRegex(@"\{\{antwort:([0-9a-f]{32})\}\}")]
    private static partial Regex Platzhalter();

    internal static IReadOnlyList<Guid> LinksIn(Postausgangseintrag e) =>
        e.EinladungId is null && e.Anlass != Helferanlass ? [] : Platzhalter().Matches($"{e.Text} {e.Link}").Select(m => Guid.ParseExact(m.Groups[1].Value, "N")).Distinct().ToList();

    /// <summary>Setzt die Codes erst beim Versand ein.</summary>
    internal static string? Einsetzen(string? text, IReadOnlyDictionary<Guid, Zugangslink> links, IFeldschutz schutz) => text is null ? null
        : Platzhalter().Replace(text, m => links.GetValueOrDefault(Guid.ParseExact(m.Groups[1].Value, "N")) is { CodeGeschuetzt: { } geheim } l ? schutz.Entschluesseln(geheim, Bindung(l.Id)) : "ungueltig");

    /// <summary>Für die Einsicht in den Postausgang, wo die Codes nie auftauchen.</summary>
    internal static string Geschwaerzt(string text) => Platzhalter().Replace(text, "… (persönlicher Link)");

    /// <summary>Gestaltete Fassung: dieselben Zeilen, die Links als große Schaltflächen. Farben tragen nie allein die Bedeutung.</summary>
    internal static string Gestaltet(string text)
    {
        var html = new StringBuilder("<!DOCTYPE html><html lang=\"de\"><body style=\"font-family:Arial,sans-serif;font-size:16px;line-height:1.5;color:#1a1a1a;max-width:36rem\">");
        foreach (var zeile in text.Split('\n'))
        {
            var teil = zeile.Split(": ", 2);
            var sicher = WebUtility.HtmlEncode(zeile);
            html.Append(teil.Length == 2 && teil[1].StartsWith("http", StringComparison.Ordinal) && !teil[1].Contains(' ')
                ? $"<p style=\"margin:8px 0\"><a href=\"{WebUtility.HtmlEncode(teil[1])}\" style=\"display:inline-block;padding:12px 20px;border:2px solid #1d4f91;border-radius:6px;font-weight:bold;text-decoration:none;{(teil[0] == "Termin ansehen" ? "color:#1d4f91;background:#ffffff" : "color:#ffffff;background:#1d4f91")}\">{WebUtility.HtmlEncode(teil[0])}</a></p>"
                : zeile.Length == 0 ? "<br>" : $"<div>{sicher}</div>");
        }

        return html.Append("</body></html>").ToString();
    }
}
