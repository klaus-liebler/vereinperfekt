using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Shop;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Shop;

/// <summary>Womit sich eine Teambestellung anlegen lässt.</summary>
public sealed record Teamauswahl(IReadOnlyList<(Guid Id, string Name)> Gruppen, IReadOnlyList<Artikelzeile> Artikel);

public enum Teamstand
{
    [System.ComponentModel.Description("fehlt noch")]
    Offen,

    [System.ComponentModel.Description("bestellt")]
    Bestellt,

    [System.ComponentModel.Description("braucht nichts")]
    KeinBedarf,
}

public sealed record Teamzeile(Guid Id, string Artikel, string Gruppe, DateOnly Frist, int Offen, int Bestellt, int KeinBedarf);

/// <param name="Ware">Ausführung und Aufdruck.</param>
/// <param name="ZuschussCent">Nur, wer den Shop führt, sonst leer (Q-26).</param>
/// <param name="Eigener">Der Zuschuss weicht vom Team ab; ebenfalls nur für den Shop.</param>
public sealed record Teamkind(Guid PersonId, string Name, Teamstand Stand, string? Ware, int? ZuschussCent, bool Eigener);

/// <param name="ZuschussCent">Je Stück für das Team; nur für den Shop, sonst leer.</param>
/// <param name="Zuschuss">Ob die angemeldete Person Zuschüsse festlegt.</param>
public sealed record Teamansicht(Guid Id, Guid ArtikelId, string Artikel, string Gruppe, DateOnly Frist, string? Text, IReadOnlyList<Teamkind> Kinder, int? ZuschussCent, Freigabe Zuschuss, bool Vorbei);

/// <summary>Was der Verein für ein Kind oder die angemeldete Person vorschlägt, auf „Meine Bestellungen“.</summary>
/// <param name="Preise">Je Ausführung der Preis für diese Person nach Abzug des Zuschusses.</param>
/// <param name="ZuschussCent">Was der Verein höchstens dazugibt.</param>
public sealed record Teamvorschlag(Guid Id, Guid PersonId, string Name, string Gruppe, string Artikel, string? Beschreibung, string? Text, bool Aufdruck, DateOnly Frist, bool KeinBedarf, int ZuschussCent,
    IReadOnlyList<(Guid VarianteId, string Name, long Cent)> Preise);

/// <summary>
/// Teambestellung (UC-2505): Wer eine Gruppe leitet, schlägt ihr einen Artikel vor. Eltern oder Volljährige bestätigen Größe und Zahlung selbst; niemand
/// bestellt über ihren Kopf hinweg. Zuschüsse legt fest, wer den Shop führt; die Leitung der Gruppe sieht sie nicht (FA-2511, Q-26).
/// </summary>
public sealed class TeambestellungDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, ShopkaufDienst kauf, TurnierDienst turniere, Postausgang postausgang, OeffentlicheAdresse adresse)
{
    public const string Seite = "/shop/team";

    private const string Bestaetigen = "/shop/bestellungen";

    private const string Anlass = "Teambestellung";

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    private Task<Freigabe> ShopAsync(CancellationToken abbruch) => Kassenrechte.ShopAsync(db, ausfuehrung, Heute, abbruch);

    private async Task<Freigabe> LeitenAsync(Guid einheit, CancellationToken abbruch) =>
        (await ShopAsync(abbruch)).Erlaubt || (await turniere.DarfEinheitLeitenAsync(einheit, abbruch)).Erlaubt ? Freigabe.Ja
            : Freigabe.Nein("KEINE_GRUPPENLEITUNG", "Teambestellungen führen die Leitung der Gruppe und wer den Shop führt.", "Übungsleitung, Shop");

    // ---- Anlegen und verfolgen ----

    public async Task<Teamauswahl> AuswahlAsync(CancellationToken abbruch = default)
    {
        var einheiten = (await ShopAsync(abbruch)).Erlaubt ? await db.Gueltig<Einheitsangaben>(Heute).AsNoTracking().OrderBy(e => e.Name).ToListAsync(abbruch) : await turniere.EinheitenZumLeitenAsync(abbruch);
        return new([.. einheiten.Where(e => e.Art is not (Einheitsart.Verein or Einheitsart.Gremium)).Select(e => (e.EinheitId, e.Name))],
            [.. (await ShopDienst.ArtikelAsync(db, nurOeffentlich: true, abbruch)).Where(a => !a.Gutschein && !(a.BestellungBis < Heute))]);
    }

    public async Task<IReadOnlyList<Teamzeile>> ListeAsync(CancellationToken abbruch = default)
    {
        var liste = new List<Teamzeile>();
        foreach (var t in await db.Q<Teambestellung>().AsNoTracking().Where(t => t.BeendetDurchId == null).ToListAsync(abbruch))
        {
            if ((await LeitenAsync(t.EinheitId, abbruch)).Erlaubt)
            {
                var staende = await StaendeAsync(t, abbruch);
                liste.Add(new(t.Id, await ArtikelnameAsync(t, abbruch), await GruppeAsync(t.EinheitId, abbruch), t.Frist, staende.Count(s => s.Stand == Teamstand.Offen), staende.Count(s => s.Stand == Teamstand.Bestellt),
                    staende.Count(s => s.Stand == Teamstand.KeinBedarf)));
            }
        }

        return liste.OrderByDescending(t => t.Frist).ThenBy(t => t.Gruppe, StringComparer.CurrentCulture).ToList();
    }

    public async Task<Teamansicht> AnsichtAsync(Guid id, CancellationToken abbruch = default)
    {
        var t = await LadenAsync(id, abbruch);
        var darf = await ShopAsync(abbruch);
        var staende = await StaendeAsync(t, abbruch);
        var namen = await Zahlerregel.NamenAsync(db, Heute, staende.Select(s => s.Person).ToList(), abbruch);
        var ware = (await Shopbestand.ZeilenAsync(db, db.Q<Artikelposten>().Where(p => p.TeambestellungId == id && p.BeendetDurchId == null), Heute, abbruch)).ToDictionary(p => p.Id);
        return new(t.Id, t.ArtikelId, await ArtikelnameAsync(t, abbruch), await GruppeAsync(t.EinheitId, abbruch), t.Frist, t.Text,
            staende.Select(s => new Teamkind(s.Person, namen[s.Person], s.Stand, s.Posten is { } p ? ware[p.Id].Text : null, darf.Erlaubt ? s.Posten?.ZuschussCent ?? s.ZuschussCent ?? t.ZuschussCent : null, darf.Erlaubt && s.ZuschussCent is not null))
                .OrderBy(k => k.Stand).ThenBy(k => k.Name, StringComparer.CurrentCulture).ToList(),
            darf.Erlaubt ? t.ZuschussCent : null, darf, t.Frist < Heute);
    }

    private async Task<Teambestellung> LadenAsync(Guid id, CancellationToken abbruch)
    {
        var t = await db.Q<Teambestellung>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw Unbekannt();
        (await LeitenAsync(t.EinheitId, abbruch)).Sicherstellen();
        return t;
    }

    private static FachlicherFehler Unbekannt() => new("TEAMBESTELLUNG_UNBEKANNT", "Diese Teambestellung gibt es nicht (mehr).");

    private Task<string> ArtikelnameAsync(Teambestellung t, CancellationToken abbruch) => db.Q<Artikel>().Where(a => a.Id == t.ArtikelId).Select(a => a.Name).SingleAsync(abbruch);

    private async Task<string> GruppeAsync(Guid einheit, CancellationToken abbruch) => await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.EinheitId == einheit).Select(e => e.Name).FirstOrDefaultAsync(abbruch) ?? "?";

    private Task<List<Guid>> MitgliederAsync(Guid einheit, CancellationToken abbruch) =>
        db.Gueltig<Mitgliedschaft>(Heute).Where(m => m.EinheitId == einheit && m.Status == Mitgliedsstatus.Aktiv).Select(m => m.PersonId).Distinct().ToListAsync(abbruch);

    /// <summary>Alle, die heute dazugehören, und wer schon bestellt hat, auch wenn er inzwischen gewechselt ist.</summary>
    private async Task<List<(Guid Person, Teamstand Stand, Artikelposten? Posten, int? ZuschussCent)>> StaendeAsync(Teambestellung t, CancellationToken abbruch)
    {
        var posten = await db.Q<Artikelposten>().AsNoTracking().Where(p => p.TeambestellungId == t.Id && p.BeendetDurchId == null).ToDictionaryAsync(p => p.FuerPersonId!.Value, abbruch);
        var angaben = await db.Q<Teamangabe>().AsNoTracking().Where(a => a.TeambestellungId == t.Id).ToDictionaryAsync(a => a.PersonId, abbruch);
        return (await MitgliederAsync(t.EinheitId, abbruch)).Union(posten.Keys).Select(p =>
        {
            var (bestellt, angabe) = (posten.GetValueOrDefault(p), angaben.GetValueOrDefault(p));
            return (p, bestellt is not null ? Teamstand.Bestellt : angabe?.KeinBedarf == true ? Teamstand.KeinBedarf : Teamstand.Offen, bestellt, angabe?.ZuschussCent);
        }).ToList();
    }

    public async Task<Ergebnis<Guid>> AnlegenAsync(Guid einheitId, Guid artikelId, DateOnly frist, string? text, CancellationToken abbruch = default)
    {
        db.NeuBeginnen();
        (await LeitenAsync(einheitId, abbruch)).Sicherstellen();
        var artikel = (await AuswahlAsync(abbruch)).Artikel.FirstOrDefault(a => a.Id == artikelId) ?? throw new FachlicherFehler("ARTIKEL_UNBEKANNT", "Bitte einen Artikel wählen, der im Shop steht und noch bestellt werden kann.");
        FristPruefen(frist, artikel.BestellungBis);
        if (await db.Q<Teambestellung>().AnyAsync(x => x.ArtikelId == artikelId && x.EinheitId == einheitId && x.BeendetDurchId == null && x.Frist >= Heute, abbruch))
        {
            throw new FachlicherFehler("SCHON_OFFEN", $"Für diese Gruppe läuft schon eine Teambestellung „{artikel.Name}“.");
        }

        var mitglieder = await MitgliederAsync(einheitId, abbruch);
        if (mitglieder.Count == 0)
        {
            throw new FachlicherFehler("GRUPPE_LEER", "Zu dieser Gruppe gehört gerade niemand.");
        }

        var vorgang = db.NeuerVorgang("Teambestellung vorgeschlagen", ausfuehrung, zeit);
        var t = new Teambestellung { ArtikelId = artikelId, EinheitId = einheitId, Frist = frist, Text = Hinweis(text) };
        t.AngelegtVon(vorgang);
        db.Add(t);
        var (erreicht, nicht) = await SchreibenAsync(vorgang, t, artikel.Name, mitglieder, "", abbruch);
        await db.SaveChangesAsync(abbruch);
        return new(t.Id, NaechsteSchritte.Mit($"{erreicht} {(erreicht == 1 ? "Person wurde" : "Personen wurden")} angeschrieben und bestätigen selbst.{Unerreicht(nicht)}", new Folgeschritt("Zur Teambestellung", $"{Seite}/{t.Id}", true)));
    }

    private static string? Hinweis(string? text) => VersammlungsDienst.Leer(text) is not { } t ? null : t.Length <= 1000 ? t : throw new FachlicherFehler("TEXT_LANG", "Der Hinweis hat höchstens 1.000 Zeichen.");

    private static string Unerreicht(IReadOnlyList<Guid> nicht) => nicht.Count == 0 ? "" : $" Für {nicht.Count} ist niemand erreichbar; bitte selbst ansprechen.";

    private void FristPruefen(DateOnly frist, DateOnly? bestellungBis)
    {
        if (frist < Heute || frist > Heute.AddYears(1) || frist > bestellungBis)
        {
            throw new FachlicherFehler("FRIST", frist > bestellungBis ? $"Die Sammelbestellung schließt am {bestellungBis:dd.MM.yyyy}; bis dahin müssen alle bestätigt haben." : "Bitte eine Frist ab heute wählen, höchstens ein Jahr voraus.");
        }
    }

    /// <summary>Im Text steht nichts zum Zuschuss; den Preis für ihr Kind sieht jede Familie nach der Anmeldung.</summary>
    private async Task<(int Erreicht, IReadOnlyList<Guid> Nicht)> SchreibenAsync(Vorgang vorgang, Teambestellung t, string artikel, IReadOnlyCollection<Guid> personen, string erinnerung, CancellationToken abbruch)
    {
        var gruppe = await GruppeAsync(t.EinheitId, abbruch);
        return await Familienpost.ZustellenAsync(db, postausgang, vorgang, Heute, personen, Bestaetigen, $"{erinnerung}{artikel} für {gruppe}",
            $"für {gruppe} wird „{artikel}“ gemeinsam bestellt.{(t.Text is { } text ? $"\n\n{text}" : "")}\n\nBitte wählen Sie bis zum {t.Frist:dd.MM.yyyy} die Größe oder geben Sie an, dass nichts gebraucht wird. Dort steht auch der Preis:\n{adresse.Server}{Bestaetigen}\n", Anlass, abbruch);
    }

    public async Task<NaechsteSchritte> AendernAsync(Guid id, DateOnly frist, string? text, CancellationToken abbruch = default)
    {
        db.NeuBeginnen();
        var t = await LadenAsync(id, abbruch);
        FristPruefen(frist, await db.Q<Artikel>().Where(a => a.Id == t.ArtikelId).Select(a => a.BestellungBis).SingleAsync(abbruch));
        (t.Frist, t.Text) = (frist, Hinweis(text));
        t.GeaendertVon(db.NeuerVorgang("Teambestellung geändert", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Gespeichert.");
    }

    public async Task<NaechsteSchritte> ZurueckziehenAsync(Guid id, CancellationToken abbruch = default)
    {
        db.NeuBeginnen();
        var t = await LadenAsync(id, abbruch);
        t.BeendetVon(db.NeuerVorgang("Teambestellung zurückgezogen", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Der Vorschlag ist zurückgezogen. Was schon bestellt ist, bleibt bestellt.", new Folgeschritt("Zu den Teambestellungen", Seite, true));
    }

    /// <summary>Schreibt noch einmal allen, von denen eine Antwort fehlt, höchstens einmal am Tag.</summary>
    public async Task<NaechsteSchritte> ErinnernAsync(Guid id, CancellationToken abbruch = default)
    {
        db.NeuBeginnen();
        var t = await LadenAsync(id, abbruch);
        if (t.Frist < Heute)
        {
            throw new FachlicherFehler("FRIST_VORBEI", "Die Frist ist vorbei. Bitte erst verlängern, dann erinnern.");
        }

        const string art = "An Teambestellung erinnert";
        var seit = zeit.GetUtcNow().AddHours(-24);
        if (await db.Q<Teambestellung>().AnyAsync(x => x.Id == id && x.GeaendertDurch!.Art == art && x.GeaendertDurch.Zeitpunkt > seit, abbruch))
        {
            throw new FachlicherFehler("SCHON_ERINNERT", "In den letzten 24 Stunden ging schon eine Erinnerung raus.");
        }

        var offen = (await StaendeAsync(t, abbruch)).Where(s => s.Stand == Teamstand.Offen).Select(s => s.Person).ToList();
        if (offen.Count == 0)
        {
            throw new FachlicherFehler("ALLE_DA", "Es fehlt keine Antwort mehr.");
        }

        var vorgang = db.NeuerVorgang(art, ausfuehrung, zeit);
        t.GeaendertVon(vorgang);
        var (erreicht, nicht) = await SchreibenAsync(vorgang, t, await ArtikelnameAsync(t, abbruch), offen, "Erinnerung: ", abbruch);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"{erreicht} {(erreicht == 1 ? "Person ist" : "Personen sind")} erinnert.{Unerreicht(nicht)}");
    }

    // ---- Zuschuss ----

    /// <param name="personId">Leer = für das ganze Team, sonst nur für diese Person.</param>
    /// <param name="cent">Je Stück; leer nur bei einer Person: Es gilt wieder der Zuschuss des Teams.</param>
    public async Task<NaechsteSchritte> ZuschussAsync(Guid id, Guid? personId, int? cent, CancellationToken abbruch = default)
    {
        db.NeuBeginnen();
        var t = await LadenAsync(id, abbruch);
        (await ShopAsync(abbruch)).Sicherstellen();
        if (cent is < 0 or > 1_000_000 || (cent is null && personId is null))
        {
            throw new FachlicherFehler("BETRAG", "Bitte einen Zuschuss ab 0 Euro angeben.");
        }

        var vorgang = db.NeuerVorgang("Zuschuss zur Teambestellung", ausfuehrung, zeit);
        if (personId is { } p)
        {
            if ((await StaendeAsync(t, abbruch)).All(s => s.Person != p))
            {
                throw new FachlicherFehler("PERSON_UNBEKANNT", "Diese Person gehört nicht zur Gruppe.");
            }

            var angabe = await db.Q<Teamangabe>().FirstOrDefaultAsync(a => a.TeambestellungId == id && a.PersonId == p, abbruch);
            await AngabeAsync(t.Id, p, cent, angabe?.KeinBedarf ?? false, vorgang, abbruch);
        }
        else
        {
            t.ZuschussCent = cent!.Value;
            t.GeaendertVon(vorgang);
        }

        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Der Zuschuss gilt für alles, was ab jetzt bestätigt wird. Schon Bestelltes bleibt, wie es ist.");
    }

    private async Task AngabeAsync(Guid teambestellung, Guid person, int? zuschuss, bool keinBedarf, Vorgang vorgang, CancellationToken abbruch)
    {
        var a = await db.Q<Teamangabe>().FirstOrDefaultAsync(x => x.TeambestellungId == teambestellung && x.PersonId == person, abbruch);
        if (a is null)
        {
            a = new() { TeambestellungId = teambestellung, PersonId = person };
            a.AngelegtVon(vorgang);
            db.Add(a);
        }

        (a.ZuschussCent, a.KeinBedarf) = (zuschuss, keinBedarf);
        a.GeaendertVon(vorgang);
    }

    // ---- Familien ----

    /// <summary>Offene Vorschläge für die angemeldete Person und die Kinder, für die sie bestellen darf.</summary>
    public async Task<IReadOnlyList<Teamvorschlag>> VorschlaegeAsync(CancellationToken abbruch = default)
    {
        var fuer = (await kauf.FuerAsync(abbruch)).ToDictionary(p => p.Id, p => p.Name);
        if (fuer.Count == 0)
        {
            return [];
        }

        var personen = fuer.Keys.ToList();
        var einheiten = await db.Gueltig<Mitgliedschaft>(Heute).Where(m => personen.Contains(m.PersonId) && m.Status == Mitgliedsstatus.Aktiv).Select(m => m.EinheitId).Distinct().ToListAsync(abbruch);
        var teams = await db.Q<Teambestellung>().AsNoTracking().Where(t => einheiten.Contains(t.EinheitId) && t.BeendetDurchId == null && t.Frist >= Heute).OrderBy(t => t.Frist).ToListAsync(abbruch);
        if (teams.Count == 0)
        {
            return [];
        }

        var artikel = (await ShopDienst.ArtikelAsync(db, nurOeffentlich: true, abbruch)).ToDictionary(a => a.Id);
        var kinder = await Shopbestand.KinderAsync(db, Heute, personen, abbruch);
        var liste = new List<Teamvorschlag>();
        foreach (var t in teams.Where(t => artikel.ContainsKey(t.ArtikelId)))
        {
            var a = artikel[t.ArtikelId];
            var varianten = a.Varianten.Where(v => a.Sammelbestellung || v.Bestand > 0).ToList();
            foreach (var s in (await StaendeAsync(t, abbruch)).Where(s => s.Stand != Teamstand.Bestellt && fuer.ContainsKey(s.Person)))
            {
                var zuschuss = s.ZuschussCent ?? t.ZuschussCent;
                liste.Add(new(t.Id, s.Person, fuer[s.Person], await GruppeAsync(t.EinheitId, abbruch), a.Name, a.Text, t.Text, a.Aufdruck, t.Frist, s.Stand == Teamstand.KeinBedarf, zuschuss,
                    varianten.Select(v => (v.Id, v.Name, Math.Max(0L, Shopregeln.Guenstigster(v.PreisCent, v.MitgliedCent, kinder.Contains(s.Person) ? v.KindCent : null, null) - zuschuss))).ToList()));
            }
        }

        return liste;
    }

    private async Task<(Teambestellung Team, int ZuschussCent)> FuerFamilieAsync(Guid id, Guid personId, CancellationToken abbruch)
    {
        if ((await kauf.FuerAsync(abbruch)).All(p => p.Id != personId))
        {
            throw new FachlicherFehler("NICHT_BEFUGT", "Bestätigen können Volljährige für sich und Eltern für ihre Kinder im Verein.");
        }

        var t = await db.Q<Teambestellung>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw Unbekannt();
        var stand = (await StaendeAsync(t, abbruch)).FirstOrDefault(s => s.Person == personId);
        return stand.Person == default ? throw Unbekannt()
            : t.Frist < Heute ? throw new FachlicherFehler("FRIST_VORBEI", $"Die Frist war am {t.Frist:dd.MM.yyyy}. Bitte sprechen Sie die Leitung der Gruppe an.")
            : stand.Stand == Teamstand.Bestellt ? throw new FachlicherFehler("SCHON_BESTELLT", "Das ist schon bestellt. Sie finden es unter „Meine Bestellungen“.")
            : (t, stand.ZuschussCent ?? t.ZuschussCent);
    }

    /// <summary>Bestellt für eine Person der Gruppe; bezahlt wird wie der Beitrag.</summary>
    public async Task<NaechsteSchritte> BestaetigenAsync(Guid id, Guid personId, Guid varianteId, string? aufdruck, int? rueckennummer, CancellationToken abbruch = default)
    {
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Shopbestand.Sperre, abbruch);
        var (t, zuschuss) = await FuerFamilieAsync(id, personId, abbruch);
        if (!await db.Q<Artikelvariante>().AnyAsync(v => v.Id == varianteId && v.ArtikelId == t.ArtikelId, abbruch))
        {
            throw new FachlicherFehler("VARIANTE_UNBEKANNT", "Bitte eine der angebotenen Größen wählen.");
        }

        var ergebnis = await kauf.MitgliedAsync(new(null, null, Zahlweg.Beitragskonto, [new(varianteId, 1, aufdruck, rueckennummer, personId)]), abbruch, zuschuss, t.Id);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return ergebnis.Folgeschritte;
    }

    /// <summary>Die Familie braucht nichts, oder nimmt das zurück.</summary>
    public async Task<NaechsteSchritte> KeinBedarfAsync(Guid id, Guid personId, bool keinBedarf, CancellationToken abbruch = default)
    {
        db.NeuBeginnen();
        var (t, _) = await FuerFamilieAsync(id, personId, abbruch);
        var eigener = await db.Q<Teamangabe>().Where(a => a.TeambestellungId == id && a.PersonId == personId).Select(a => a.ZuschussCent).FirstOrDefaultAsync(abbruch);
        await AngabeAsync(t.Id, personId, eigener, keinBedarf, db.NeuerVorgang(keinBedarf ? "Teambestellung: kein Bedarf" : "Teambestellung: doch Bedarf", ausfuehrung, zeit), abbruch);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit(keinBedarf ? "Danke, die Leitung der Gruppe weiß Bescheid. Bis zur Frist können Sie es sich anders überlegen." : "Gut, dann wählen Sie bitte die Größe.");
    }
}
