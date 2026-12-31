// Nimmt die Bilder in docs/screenshots neu auf: klickt sich mit den Demokonten durch die laufende Anwendung und legt je Ansicht ein Bild ab.
// Trägt dabei Daten ein (Tore, Bestellungen, Beschlüsse …). Deshalb nur gegen eine frisch angelegte Demodatenbank, nie gegen echte Daten.
// Braucht Playwright und Edge; Playwright gehört nicht zu diesem Repository: PLAYWRIGHT = package.json eines Projekts, das es installiert hat.
//
// Aufruf: PLAYWRIGHT=<…/package.json> node werkzeuge/bildschirmfotos.mjs <server> [ausgabeordner] [szene,szene …]
import { createRequire } from 'node:module';
import { mkdirSync } from 'node:fs';

const [, , server, ordner = 'docs/screenshots', nur] = process.argv;
if (!server || !process.env.PLAYWRIGHT) { console.error('Aufruf: PLAYWRIGHT=<…/package.json> node werkzeuge/bildschirmfotos.mjs <server> [ausgabeordner] [szene,…]'); process.exit(2); }
if (!['localhost', '127.0.0.1'].includes(new URL(server).hostname)) { console.error('Nur gegen eine Anwendung auf diesem Rechner: Das Werkzeug trägt Daten ein.'); process.exit(2); }
const { chromium } = createRequire(process.env.PLAYWRIGHT)('playwright');
const B = server.replace(/\/$/, '') + '/';
mkdirSync(ordner, { recursive: true });
const browser = await chromium.launch({ channel: 'msedge', args: ['--autoplay-policy=no-user-gesture-required', '--enable-unsafe-swiftshader', '--disable-features=LocalNetworkAccessChecks,BlockInsecurePrivateNetworkRequests'] });
const befunde = [];
let bilder = 0;

const HANDY = 390, PC = 1360, hoechstens = breite => breite > 800 ? 1600 : 2600;   // längere Seiten schneidet das Bild ab
let anmeldung = Promise.resolve();   // nacheinander: Beim ersten Klick legt die Anwendung das Konto an
const ruhe = (p, ms = 1000) => p.waitForTimeout(ms);
const waehle = async (p, feld, text) => { await p.getByRole('combobox', { name: feld, exact: true }).fill(text); await p.getByRole('option').first().click(); };

async function seite(konto, breite = HANDY, mehr = {}) {
  const k = await browser.newContext({ viewport: { width: breite, height: breite > 800 ? 900 : 844 }, deviceScaleFactor: breite > 800 ? 1.25 : 1.5, locale: 'de-DE', ...mehr });
  const p = await k.newPage();
  p.setDefaultTimeout(9000);
  p.on('console', m => m.type() === 'error' && befunde.push(`${konto ?? 'Gast'} ${p.url().replace(B, '/')}: ${m.text().slice(0, 200)}`));
  p.on('pageerror', e => befunde.push(`${konto ?? 'Gast'}: ${e.message}`));
  if (konto) {
    const vorher = anmeldung; let fertig; anmeldung = new Promise(r => { fertig = r; });
    try { await vorher; await p.goto(B + 'anmelden'); await p.click(`[data-kennung="${konto}"]`); await p.waitForURL(u => !u.pathname.includes('anmelden')); } finally { fertig(); }
  }
  return p;
}

const geh = async (p, pfad) => { await p.goto(B + pfad); await ruhe(p); };
const klick = async (p, ziel) => { await p.locator(ziel).first().click(); await ruhe(p); };
const knopf = async (p, name) => { await p.getByRole('button', { name }).first().click(); await ruhe(p); };
/** Zeilenmenü einer Datentabelle: Knopf „Aktionen für …“ öffnen, dann den Punkt wählen. */
const menue = async (p, wofuer, punkt) => {
  const b = p.getByRole('button', { name: typeof wofuer === 'string' ? `Aktionen für ${wofuer}` : wofuer }).first(); await b.click();
  await b.locator('xpath=..').getByRole('group').locator('button, a').filter({ hasText: punkt }).first().click(); await ruhe(typeof p.page === 'function' ? p.page() : p, 400);
};
const dialog = p => p.locator('dialog[open]');

/** Ganze Seite, aber nicht endlos hoch; { fenster: true } nur das Sichtbare. */
async function foto(p, name, { fenster = false } = {}) {
  await p.evaluate(() => { document.activeElement?.blur(); scrollTo(0, 0); });
  const mass = await p.evaluate(() => ({ breite: innerWidth, hoehe: document.documentElement.scrollHeight, zuviel: document.documentElement.scrollWidth - innerWidth,
    wer: [...document.querySelectorAll('body *')].filter(e => e.getBoundingClientRect().right > innerWidth + 1).slice(-1).map(e => `${e.localName}.${e.className}`)[0] }));
  if (mass.zuviel > 0) befunde.push(`${name}: ${mass.zuviel} px zu breit (${mass.wer})`);
  const alt = p.viewportSize();
  if (!fenster && mass.hoehe > alt.height) { await p.setViewportSize({ width: alt.width, height: Math.min(mass.hoehe, hoechstens(alt.width)) }); await ruhe(p, 250); }   // sonst stünde die Leiste unten mitten im Bild
  await p.screenshot({ path: `${ordner}/${name}.png` });
  await p.setViewportSize(alt);
  bilder++;
}

/** Turnier der Demodaten: Seite der Turnierleitung und seine Id. */
async function turnier(p) {
  await geh(p, 'turniere');
  const id = (await p.locator('a', { hasText: 'Hallencup E-Jugend' }).first().getAttribute('href')).match(/[0-9a-f-]{36}/)[0];
  await geh(p, `turniere/${id}`);
  return id;
}

const szenen = {
  // Übersichtsseiten mit Menü „Termine und Ressourcen“; dazu das Feld, in dem der Verein seine Termine benennt (FA-235)
  async menueseiten() {
    const j = await seite('jonas.brinkmann', PC);
    for (const [weg, name] of [['regeltermin/belegung', 'belegungsplan-desktop'], ['raeume', 'raeume-und-plaetze-desktop'], ['verwaltung/ferien', 'ferien-desktop'], ['verwaltung/meldefristen', 'meldefristen'],
      ['mitglieder/gruppen', 'organigramm'], ['jahrestage?teil=jubilaeen', 'ehrungen-und-jahrestage'], ['repertoire', 'repertoire-liste'], ['veranstaltungen', 'veranstaltungen-desktop'], ['verwaltung/organisationen', 'vereine-und-firmen']]) {
      await geh(j, weg); await foto(j, name);
    }
    const u = await seite('ute.hoffmann'); await geh(u, 'verwaltung/vereinsprofil');
    await u.getByRole('group', { name: 'Bezeichnung der regelmäßigen Termine' }).screenshot({ path: `${ordner}/vereinsprofil-bezeichnung-handy.png` }); bilder++;
  },

  // Jede Gruppe nennt ihre Termine selbst (FA-235): Orchester „Probe“, Fußball „Training“
  async bezeichnung() {
    for (const [breite, endung] of [[PC, 'desktop'], [HANDY, 'handy']]) {
      const j = await seite('jonas.brinkmann', breite); await geh(j, 'regeltermin?alle=1');
      const termin = async name => { await j.locator('main a[href*="regeltermin/termin/"]:visible', { hasText: name }).first().click(); await ruhe(j); };
      if (breite === PC) { await foto(j, 'regeltermine-alle-gruppen-desktop'); }
      await termin('Blasorchester'); await foto(j, `probe-orchester-${endung}`);
      await klick(j, 'main a[href*="regeltermin/zusagen/"]'); await foto(j, `zusagen-orchester-${endung}`);
      await geh(j, 'regeltermin?alle=1'); await termin('E-Jugend'); await foto(j, `training-fussball-${endung}`);
      await geh(j, 'mitglieder/gruppen'); await j.locator('[aria-label="Aktionen für Blasorchester"]').first().click(); await j.getByRole('button', { name: 'Bearbeiten' }).first().click(); await ruhe(j, 700);
      await foto(j, `organigramm-bezeichnung-${endung}`, { fenster: true });
    }
  },

  // Prägung je Gruppe (FA-237): Orchester „Stimmen, Stücke“, Theater „Rollen, Szenen“, Fußball „Positionen, Übungen“
  async praegung() {
    for (const [breite, endung] of [[PC, 'desktop'], [HANDY, 'handy']]) {
      const j = await seite('jonas.brinkmann', breite);
      for (const [gruppe, name] of [['Blasorchester', 'orchester'], ['Theatergruppe', 'theater'], ['E-Jugend', 'fussball']]) {
        await geh(j, 'regeltermin?alle=1'); await j.locator('main a[href*="regeltermin/termin/"]:visible', { hasText: gruppe }).first().click(); await ruhe(j);
        const zusagen = await j.locator('main a[href*="regeltermin/zusagen/"]').first().getAttribute('href');
        await geh(j, `regeltermin/besetzung/${zusagen.match(/[0-9a-f-]{36}/)[0]}`); await foto(j, `besetzung-${name}-${endung}`);
        if (name === 'orchester') { await geh(j, zusagen.split('/').slice(0, 3).join('/')); await j.locator('main tbody tr', { hasText: 'Konzert' }).locator('a[href*="regeltermin/zusagen/"]').first().click(); await ruhe(j); await foto(j, `zusagen-konzert-${endung}`); }
      }
      await geh(j, 'mitglieder/gruppen'); await j.locator('[aria-label="Aktionen für Blasorchester"]').first().click(); await j.getByRole('button', { name: 'Bearbeiten' }).first().click(); await ruhe(j, 700);
      await foto(j, `organigramm-bezeichnung-${endung}`, { fenster: true });
    }
  },

  // Dreitägige Veranstaltung mit Konzert, Turnier, Führung und Versammlung (UC-1414, FA-1420); danach eine zweite über den Assistenten angelegt
  async mehrtaegig() {
    for (const [breite, endung] of [[PC, 'desktop'], [HANDY, 'handy']]) {
      const u = await seite('ute.hoffmann', breite); await geh(u, 'veranstaltungen?t.ansicht=tabelle');
      const pfad = (await u.locator('main a', { hasText: 'Vereinstage im Stadion' }).first().getAttribute('href')).replace(/^\//, '');
      await geh(u, pfad); await foto(u, `veranstaltung-mehrtaegig-${endung}`);
      const service = await u.locator('main a', { hasText: 'Seite für Gäste' }).first().getAttribute('href');
      if (breite === PC) {
        const programm = u.locator('main section').filter({ has: u.getByRole('heading', { name: 'Programm', exact: true }) }).last(); await u.setViewportSize({ width: PC, height: 1800 }); await programm.evaluate(e => scrollTo(0, e.getBoundingClientRect().top + scrollY - 120)); await ruhe(u, 300); await programm.screenshot({ path: `${ordner}/programm-nach-tagen-desktop.png` }); bilder++; await u.setViewportSize({ width: PC, height: 900 });
        await geh(u, `${pfad}/aushang`); await u.locator('article[aria-label="Aushang: Programm"]').screenshot({ path: `${ordner}/aushang-programm.png` }); bilder++;
      } else { const g = await seite(null); await geh(g, service.replace(/^\//, '')); await foto(g, 'service-programm-handy'); }
      await geh(u, 'veranstaltungen/neu?vorlage=mehrtaegig'); await ruhe(u, 1500); await foto(u, `assistent-mehrtaegig-${endung}`);
      if (breite === PC) {
        await u.getByLabel('Name', { exact: true }).fill('Tagung Vereinsarbeit'); await u.getByLabel('Ort', { exact: true }).fill('Bürgersaal'); await u.locator('form.formular button[type=submit]').click(); await ruhe(u, 4000);
        await foto(u, 'assistent-mehrtaegig-fertig-desktop');
      }
    }
  },

  // Heirat, Umzug und Geburt mit alten und neuen Ständen (FA-236); danach eine Aufnahme durchgespielt
  async haushalt() {
    const tag = monate => { const d = new Date(); d.setDate(28); d.setMonth(d.getMonth() - monate); return d.toISOString().slice(0, 10); };
    for (const [breite, endung] of [[PC, 'desktop'], [HANDY, 'handy']]) {
      const j = await seite('jonas.brinkmann', breite);
      await geh(j, 'mitglieder'); const akte = (await j.locator('main a[href*="personen/"]', { hasText: 'Nele' }).first().getAttribute('href')).replace(/^\//, '');
      const block = async name => { const b = j.locator('main section, main .abschnitt').filter({ has: j.locator('#haushalt') }).last(); await b.scrollIntoViewIfNeeded(); await b.screenshot({ path: `${ordner}/haushalt-${name}-${endung}.png` }); bilder++; };
      for (const [monate, name] of [[17, 'vor-heirat'], [12, 'nach-heirat'], [5, 'nach-umzug'], [0, 'nach-geburt']]) { await geh(j, akte); await j.getByLabel('Stand am').fill(tag(monate)); await j.getByLabel('Stand am').blur(); await ruhe(j, 1200); await block(name); }
      await geh(j, akte); await foto(j, `akte-haushalt-${endung}`);
      await knopf(j, '+ Partner/in oder Kind aufnehmen'); await foto(j, `haushalt-aufnehmen-${endung}`, { fenster: true });
      if (breite === HANDY) {
        const d = dialog(j); await d.getByRole('radio').nth(1).check(); await d.getByLabel('Vorname').fill('Fine'); await d.getByLabel('Nachname', { exact: true }).fill('Reuter');
        const geboren = new Date(Date.now() - 5 * 864e5).toISOString().slice(0, 10); await d.getByLabel(/Geburtsdatum/).fill(geboren); await d.getByLabel(/Geburtsdatum/).blur(); await ruhe(j, 600);
        await foto(j, 'haushalt-kind-handy', { fenster: true }); await d.locator('button[type=submit]').click(); await ruhe(j, 1500); await foto(j, 'haushalt-aufgenommen-handy', { fenster: true });
      } else {
        await j.keyboard.press('Escape'); await ruhe(j, 500); await knopf(j, 'Umzug oder Auszug'); await dialog(j).getByRole('radio').nth(1).check(); await ruhe(j, 400); await foto(j, 'haushalt-auszug-desktop', { fenster: true });
        await geh(j, 'mitglieder/aufnehmen'); await foto(j, 'mitglied-aufnehmen-desktop'); await geh(j, 'mitglieder/antraege'); await foto(j, 'antraege-desktop');
      }
    }
  },

  async uebersicht() {
    const j = await seite('jonas.brinkmann', PC);
    await geh(j, ''); await foto(j, 'heute');
    await geh(j, 'mitglieder'); await foto(j, 'mitglieder');
    await klick(j, 'main table a:has-text("Kemper")'); await foto(j, 'personenakte');
    await geh(j, 'regeltermin/belegung'); await foto(j, 'belegung');
    await geh(j, 'ergebnisse'); await foto(j, 'ergebnisse');
    const a = await seite('anna.brinkmann'); await geh(a, ''); await foto(a, 'heute-eltern-handy');
    await geh(a, 'regeltermin'); await foto(a, 'training-eltern-handy');
  },

  // Doppelte Personen (FA-233): vergleichen, zusammenführen, im Änderungsprotokoll
  async doppelte() {
    const j = await seite('jonas.brinkmann', PC);
    await geh(j, 'mitglieder/doppelte'); await foto(j, 'doppelte-eintraege');
    await klick(j, 'main table a:has-text("Demir")'); await j.getByRole('button', { name: 'Zusammenführen' }).waitFor(); await foto(j, 'doppelte-vergleichen');
    const h = await seite('jonas.brinkmann'); await h.goto(j.url()); await ruhe(h); await foto(h, 'doppelte-vergleichen-handy');
    await knopf(j, 'Zusammenführen'); await dialog(j).getByRole('button').last().click(); await ruhe(j, 2000); await foto(j, 'doppelte-zusammengefuehrt');
    await geh(j, 'verwaltung/protokoll'); await foto(j, 'protokoll-zusammengefuehrt', { fenster: true });
  },

  async suche() {
    for (const [konto, breite, name, text] of [['ute.hoffmann', PC, 'alles-suche', 'brinkmann'], ['kerstin.overbeck', HANDY, 'alles-suche-handy', 'jugend']]) {
      const p = await seite(konto, breite); await ruhe(p);
      await p.locator('#allessuche').fill(text); await p.waitForResponse(r => r.url().includes('suche/treffer')); await ruhe(p, 400);
      await p.screenshot({ path: `${ordner}/${name}.png` }); bilder++;
    }
  },

  async turnier() {
    const s = await seite('jonas.brinkmann', PC), id = await turnier(s);
    await foto(s, 'turnier-live-erfassung');
    const feld = await s.locator('a[href^="feld/"]').first().getAttribute('href'), monitor = await s.locator('a[href^="m/"]').first().getAttribute('href');
    await geh(s, `turniere/${id}/einstellungen`); await foto(s, 'turnier-einstellungen');
    await geh(s, `turniere/${id}/regie`); await s.getByRole('button', { name: 'Link erzeugen' }).click(); await ruhe(s);
    const pult = await s.locator('a[href^="regie/"]').getAttribute('href');
    await foto(s, 'hallenregie-einrichten');
    const quer = { viewport: { width: 1280, height: 720 }, deviceScaleFactor: 1.5 };
    const [m, h, ganz, f, p] = await Promise.all([seite(null, PC, quer), seite(null, 720, { viewport: { width: 720, height: 1280 } }), seite(null, PC, quer), seite(null), seite(null, 1180, { viewport: { width: 1180, height: 820 } })]);
    await Promise.all([m, h].map(x => x.goto(`${B}${monitor}/1`)));
    await ganz.goto(B + monitor); await ruhe(ganz, 2500); await ganz.screenshot({ path: `${ordner}/turnier-monitor.png` });
    await geh(p, pult); await p.getByRole('button', { name: 'Ton einschalten' }).click(); await ruhe(p); await p.getByRole('button', { name: 'Abspielen' }).click();
    await geh(f, feld); await f.click('#anpfiff'); await ruhe(f, 1500);
    await f.click('#heim-mehr'); await m.locator('canvas').first().waitFor({ state: 'attached' }); await ruhe(m, 1100);
    await Promise.all([m.screenshot({ path: `${ordner}/tor-animation-monitor.png` }), h.screenshot({ path: `${ordner}/tor-animation-hochkant.png` }), foto(p, 'medienpult-tor')]);
    await foto(f, 'feld-spieluhr-handy');
    await geh(s, `turniere/${id}`); await s.locator('.spielsteuerung').scrollIntoViewIfNeeded(); await s.screenshot({ path: `${ordner}/turnierleitung-spielsteuerung.png` });
    // jede Form des Feldmonitors einmal, sobald sie an der Reihe ist
    const formen = async (wer, namen) => {
      for (const bis = Date.now() + 130000; Object.keys(namen).length && Date.now() < bis; await ruhe(wer, 300)) {
        const art = await wer.evaluate(() => { const e = document.querySelector('.feldmonitor'); return !e || document.querySelector('canvas') ? null : e.classList.contains('hoch') ? 'hoch' : e.classList.contains('quer') ? 'quer' : 'voll'; });
        if (!namen[art]) continue;
        await ruhe(wer, 1300); await wer.screenshot({ path: `${ordner}/${namen[art]}.png` });
        if (await wer.locator('canvas').count() === 0) { bilder++; delete namen[art]; }   // kam ein Tor dazwischen, noch einmal
      }
      if (Object.keys(namen).length) throw new Error('nicht gesehen: ' + Object.values(namen));
    };
    await Promise.all([formen(m, { voll: 'feldmonitor-spielstand', hoch: 'feldmonitor-tabelle-von-rechts', quer: 'feldmonitor-spiele-von-unten' }), formen(h, { voll: 'feldmonitor-hochkant', hoch: 'feldmonitor-hochkant-tabelle' })]);
    await f.click('#pause'); await ruhe(m, 1500); await m.screenshot({ path: `${ordner}/feldmonitor-unterbrochen.png` }); await f.click('#pause'); await ruhe(f);
    await p.getByLabel('Text für Monitore').fill('Der Kuchenstand schließt in zehn Minuten. Bitte holt eure Kuchenbleche ab.'); await p.getByRole('button', { name: 'Durchsagen' }).click(); await ruhe(m);
    await m.screenshot({ path: `${ordner}/monitor-durchsage.png` });
    await m.emulateMedia({ reducedMotion: 'reduce' }); await f.click('#gast-mehr'); await ruhe(m, 1800); await m.screenshot({ path: `${ordner}/tor-animation-ruhig.png` });
    await p.setViewportSize({ width: HANDY, height: 844 }); await ruhe(p, 500); await foto(p, 'medienpult-handy');
    await f.click('#endstand'); await ruhe(f, 300); await foto(f, 'feld-beenden-frage-handy');
    await s.setViewportSize({ width: HANDY, height: 844 }); await geh(s, `turniere/${id}`);
    const live = new URL(await s.locator('a[href*="live/"]').first().getAttribute('href'), B).pathname.slice(1);
    const l = await seite(null); await geh(l, live); await foto(l, 'live-turnier-handy');
    await geh(l, `turniere/${id}/live?felder=2`); await foto(l, 'live-feld2-handy');
    await geh(l, 'meldung/SVAUENTAL-DEMO'); await l.locator('[data-coreperfect-oeffnet]', { hasText: 'Wappen' }).click(); await ruhe(l, 400); await l.locator('.zeichenpflege').scrollIntoViewIfNeeded(); await l.screenshot({ path: `${ordner}/gastverein-wappen-handy.png` });
    bilder += 10;
  },

  // Startgeld (FA-819): Einstellungen der Turnierleitung, Meldeportal des Gastvereins mit Rechnung
  async geldauswertung() {
    const b = await seite('bernd.albers', PC); await geh(b, 'mitglieder/auswertungen'); const wahl = b.locator('form.coreperfect-baukasten select');
    await wahl.first().selectOption('einnahmen'); await ruhe(b, 300); await b.getByLabel('Aufteilen nach').selectOption({ label: 'Kategorie' }); await knopf(b, /^Auswerten$/); await foto(b, 'eigene-auswertung-einnahmen');
    const h = await seite('bernd.albers'); await geh(h, 'mitglieder/auswertungen'); await h.locator('form.coreperfect-baukasten select').first().selectOption('karten'); await ruhe(h, 300); await h.locator('form.coreperfect-baukasten select').nth(1).selectOption('Fest');
    const jahr = new Date().getFullYear(); await h.locator('form.coreperfect-baukasten input[type=date]').first().fill(`${jahr}-01-01`); await h.locator('form.coreperfect-baukasten input[type=date]').last().fill(`${jahr + 1}-12-31`);
    await h.getByLabel('Aufteilen nach').selectOption({ label: 'Veranstaltung' }); await knopf(h, /^Auswerten$/); await foto(h, 'eigene-auswertung-karten-handy');
  },

  // Startgeld online bezahlen (Testanbieter der Entwicklung) und über die Kasse erstatten
  async onlineerstattung() {
    const b = await seite('bernd.albers', PC); await geh(b, 'finanzen/konto'); const frei = b.getByLabel(/Startgeld: PayPal/);
    if (!await frei.isChecked()) { await frei.check(); await ruhe(b, 600); }
    const g = await seite(null); await geh(g, 'meldung/SVAUENTAL-DEMO');
    if (await g.getByRole('button', { name: /PayPal/ }).count()) { await knopf(g, /PayPal/); await g.waitForURL(/entwicklung/); await ruhe(g, 500); await knopf(g, 'Bezahlen'); await g.waitForURL(/meldung/); await ruhe(g, 800); }
    await geh(b, 'finanzen/offen'); await b.getByLabel('auch bezahlte zeigen').check(); await ruhe(b, 800);
    for (const m of await b.getByRole('button', { name: /^Aktionen für RE/ }).all()) {
      await m.click(); const punkt = m.locator('xpath=..').getByRole('button', { name: 'Online-Zahlung erstatten' });
      if (await punkt.count()) { await punkt.click(); break; }
      await b.keyboard.press('Escape');
    }
    await ruhe(b, 500); await dialog(b).getByLabel(/Forderung danach stornieren/).check(); await dialog(b).getByLabel('Grund').fill('Mannschaft hat rechtzeitig abgesagt'); await foto(b, 'online-zahlung-erstatten', { fenster: true });
    await b.setViewportSize({ width: 390, height: 844 }); await foto(b, 'online-zahlung-erstatten-handy', { fenster: true }); await b.setViewportSize({ width: PC, height: 900 });
    await dialog(b).getByRole('button', { name: 'Erstatten', exact: true }).click(); await ruhe(b, 600); await foto(b, 'online-zahlung-erstatten-rueckfrage', { fenster: true });
    await b.locator('dialog[open]').last().getByRole('button').filter({ hasNotText: /Abbrechen|Nein|×/ }).last().click(); await ruhe(b, 1200); await foto(b, 'online-zahlung-erstattet', { fenster: true });
  },

  async rueckzug() {
    const s = await seite('jonas.brinkmann', PC), id = await turnier(s);
    await geh(s, `turniere/${id}/einstellungen`); await menue(s, 'FC Wiesenau', 'Zurückziehen'); await dialog(s).getByLabel(/Grund/).fill('Bus defekt'); await foto(s, 'mannschaft-zurueckziehen', { fenster: true });
    await s.setViewportSize({ width: 390, height: 844 }); await foto(s, 'mannschaft-zurueckziehen-handy', { fenster: true }); await s.setViewportSize({ width: PC, height: 900 });
    await dialog(s).getByRole('button', { name: 'Zurückziehen' }).click(); await ruhe(s, 1200); await geh(s, `turniere/${id}`); await foto(s, 'turnier-nach-rueckzug');
    const g = await seite(null); await geh(g, `turniere/${id}/live`); await foto(g, 'turnier-nach-rueckzug-live');
  },

  // Auszahlung des Kartengeräts: zwei Kartenkäufe der Demodaten, 54 Cent einbehalten; dazu ein gewöhnlicher Eingang
  async geldtransit() {
    const tag = n => new Date(Date.now() - n * 864e5).toISOString().slice(0, 10);
    const saldo = (art, betrag) => `<Bal><Tp><CdOrPrtry><Cd>${art}</Cd></CdOrPrtry></Tp><Amt Ccy="EUR">${betrag}</Amt><CdtDbtInd>CRDT</CdtDbtInd><Dt><Dt>${tag(1)}</Dt></Dt></Bal>`;
    const eingang = (n, betrag, name, zweck) => `<Ntry><Amt Ccy="EUR">${betrag}</Amt><CdtDbtInd>CRDT</CdtDbtInd><Sts><Cd>BOOK</Cd></Sts><BookgDt><Dt>${tag(n)}</Dt></BookgDt><NtryDtls><TxDtls><Amt Ccy="EUR">${betrag}</Amt><RltdPties><Dbtr><Pty><Nm>${name}</Nm></Pty></Dbtr></RltdPties><RmtInf><Ustrd>${zweck}</Ustrd></RmtInf></TxDtls></NtryDtls></Ntry>`;
    const camt = `<Document xmlns="urn:iso:std:iso:20022:tech:xsd:camt.053.001.08"><BkToCstmrStmt><Stmt><Id>demo-geldtransit</Id><Acct><Id><IBAN>DE89370400440532013000</IBAN></Id></Acct>${saldo('OPBD', '2000.00')}${saldo('CLBD', '2203.46')}`
      + `${eingang(8, '53.46', 'Terminaldienst Beispiel GmbH', 'Kartenzahlungen Vereinsheim')}${eingang(5, '150.00', 'Stadt Auental', 'Zuschuss Jugendarbeit')}</Stmt></BkToCstmrStmt></Document>`;
    const b = await seite('bernd.albers', PC); await geh(b, 'finanzen/auszug'); await knopf(b, 'Auszug einlesen');
    await b.locator('input[type=file]').setInputFiles({ name: 'auszug.xml', mimeType: 'text/xml', buffer: Buffer.from(camt) }); await ruhe(b, 1500);
    await geh(b, 'finanzen/auszug'); await foto(b, 'kontoauszug-auszahlung-vorschlag');
    await knopf(b, /^Vorschlag ansehen/); await foto(b, 'kontoauszug-auszahlung', { fenster: true });
    const h = await seite('bernd.albers'); await geh(h, 'finanzen/auszug'); await knopf(h, /^Vorschlag ansehen/); await foto(h, 'kontoauszug-auszahlung-handy', { fenster: true });
    await dialog(b).getByRole('button', { name: 'Zuordnen' }).click(); await ruhe(b, 1000); await b.getByLabel('auch erledigte zeigen').check(); await ruhe(b, 800); await foto(b, 'kontoauszug-auszahlung-zugeordnet');
    await geh(h, 'finanzen/jahr'); await foto(h, 'jahr-geld-unterwegs-handy', { fenster: true });
  },

  async veranstaltungsbudget() {
    const b = await seite('bernd.albers', PC); await geh(b, 'finanzen/cockpit?nach=veranstaltung'); await foto(b, 'finanzcockpit-veranstaltungen');
    await geh(b, 'veranstaltungen'); await klick(b, 'main a:has-text("Sommerfest")'); await foto(b, 'veranstaltung-geld', { fenster: true });
    const u = await seite('ute.hoffmann'); await geh(u, 'veranstaltungen'); await klick(u, 'main a:has-text("Sommerfest")'); await u.locator('section:has(#vergleich)').screenshot({ path: `${ordner}/veranstaltung-vergleich-handy.png` }); bilder++;
    const h = await seite('bernd.albers'); await geh(h, 'finanzen/cockpit?nach=veranstaltung'); await foto(h, 'finanzcockpit-veranstaltungen-handy');
    await geh(h, 'finanzen/bewegungen?art=vorgemerkt'); await knopf(h, '+ Vormerkung'); await dialog(h).getByLabel('Veranstaltung (freiwillig)').selectOption({ index: 1 }); await ruhe(h, 400); await foto(h, 'vormerkung-veranstaltung-handy', { fenster: true });
    await b.setViewportSize({ width: PC, height: 900 }); await geh(b, 'finanzen/plan'); await foto(b, 'jahresplan');
  },

  async startgeld() {
    const j = await seite('jonas.brinkmann', PC); await geh(j, 'turniere');
    const id = (await j.locator('a', { hasText: 'Frühjahrscup E-Jugend' }).first().getAttribute('href')).match(/[0-9a-f-]{36}/)[0];
    await geh(j, `turniere/${id}/einstellungen`); await foto(j, 'turnier-startgeld');
    await j.getByRole('region', { name: 'Startgeld' }).getByRole('button', { name: 'Ändern' }).first().click(); await ruhe(j, 500); await foto(j, 'turnier-startgeld-aendern', { fenster: true });
    const g = await seite(null); await geh(g, 'meldung/SVAUENTAL-DEMO'); await g.locator('section.flaeche', { hasText: 'Startgeld RE' }).screenshot({ path: `${ordner}/turniermeldung-startgeld-handy.png` }); bilder++;
  },

  async spenden() {
    const b = await seite('bernd.albers', PC); await geh(b, 'finanzen/spenden/sach'); await foto(b, 'sachspenden');
    const h = await seite('bernd.albers'); await geh(h, 'finanzen/spenden/sach'); await knopf(h, '+ Sachspende'); await dialog(h).getByLabel('Wer hat gespendet?').fill('elektro'); await dialog(h).getByRole('button', { name: 'Suchen' }).click();
    await dialog(h).getByRole('button', { name: /wählen$/ }).first().click(); await ruhe(h, 500); await foto(h, 'sachspende-erfassen-handy', { fenster: true });
    await geh(h, 'finanzen/spenden/angaben'); await h.getByRole('heading', { name: 'Meine Unterschrift' }).scrollIntoViewIfNeeded(); await knopf(h, 'Unterschreiben'); await dialog(h).getByRole('button', { name: 'Namen einsetzen' }).click(); await ruhe(h, 400); await foto(h, 'spenden-unterschrift-handy', { fenster: true });
    await geh(b, 'finanzen/spenden'); await foto(b, 'spenden');
    const l = await seite('lena.kemper'); await geh(l, 'abrechnung'); await foto(l, 'abrechnung-verzichten-handy');
    l.once('dialog', d => d.accept()); await knopf(l, /spenden$/); await ruhe(l, 500);
    const ja = l.locator('dialog[open]').getByRole('button').filter({ hasNotText: /Abbrechen|Nein|×/ }); if (await ja.count()) { await ja.last().click(); }
    await ruhe(l, 1000); await foto(l, 'abrechnung-verzichtet-handy');
    const u = await seite('ute.hoffmann'); await geh(u, 'abrechnung/freigabe'); await foto(u, 'abrechnung-freigabe-verzicht-handy');
  },

  // Belegungsmonitor, Helfen, Pflichtstunden, Vorlagen, Ferienimport, Probenplan
  async planung() {
    const m = await seite(null, PC); await geh(m, 'belegung/HEIM-DEMO'); await foto(m, 'belegungsmonitor', { fenster: true });
    const j = await seite('jonas.brinkmann', PC); await geh(j, 'raeume'); await foto(j, 'raeume-belegungsmonitore');
    await geh(j, 'veranstaltungen/vorlagen'); await j.getByRole('button', { name: /^Als Vorlage übernehmen/ }).first().click(); await j.getByText(/ist jetzt eine Vorlage/).waitFor(); await menue(j, /^Aktionen für /, 'Bearbeiten'); await ruhe(j, 500); await foto(j, 'checklistenvorlage-bearbeiten', { fenster: true });
    await dialog(j).getByRole('button', { name: '+ Punkt' }).click(); await dialog(j).getByLabel('Was ist zu tun?').last().fill('Fundsachen einsammeln'); await dialog(j).getByRole('button', { name: 'Speichern' }).click(); await j.getByText(/Fassung 2/).first().waitFor();
    const tag = n => new Date(Date.now() + n * 864e5).toISOString().slice(0, 10).replaceAll('-', '');
    const ics = ['BEGIN:VCALENDAR', 'VERSION:2.0', ...[['Osterferien', 40, 54], ['Pfingstferien', 90, 97]].flatMap(([n, a, b]) => ['BEGIN:VEVENT', `UID:${n}@example.org`, `SUMMARY:${n}`, `DTSTART;VALUE=DATE:${tag(a)}`, `DTEND;VALUE=DATE:${tag(b)}`, 'END:VEVENT']), 'END:VCALENDAR'].join('\r\n');
    await geh(j, 'verwaltung/ferien'); await knopf(j, 'Kalenderdatei hochladen'); await dialog(j).locator('input[type=file]').setInputFiles({ name: 'ferien.ics', mimeType: 'text/calendar', buffer: Buffer.from(ics) }); await ruhe(j, 500);
    await dialog(j).locator('button[type=submit]').click(); await ruhe(j, 1200); await foto(j, 'ferien-vorschau'); await knopf(j, 'Auswahl übernehmen'); await j.getByText('Pfingstferien').first().waitFor();
    const b = await seite('bernd.albers'); await geh(b, 'finanzen/pflichtstunden'); await foto(b, 'pflichtstunden-handy'); await b.getByRole('button', { name: /Regel/ }).first().click(); await ruhe(b, 400);
    await dialog(b).getByLabel('Gilt für').selectOption({ label: 'Tischtennis' }); await ruhe(b, 400); await foto(b, 'pflichtstunden-regel-abteilung-handy', { fenster: true });
    const c = await seite('jonas.brinkmann'); await geh(c, 'repertoire'); await klick(c, 'main a:has-text("Das Rätsel der alten Mühle")'); const th = await c.locator('a[href*="/einstudieren/"]').first().getAttribute('href'); await geh(c, `regeltermin/besetzung/${th.split('/').pop()}`); await foto(c, 'probenplan-theater-handy');
  },

  // Liste mitnehmen, Netz aus, erfassen, Netz an: wird von selbst nachgetragen
  async ohnenetz() {
    const s = await seite('lena.kemper'); await geh(s, 'regeltermin'); await klick(s, 'a[href*="regeltermin/termin/"]'); await klick(s, 'main a[href*="regeltermin/gruppe/"]');
    const ziele = [...new Set(await s.locator('a[href*="regeltermin/termin/"]').evaluateAll(l => l.map(a => a.getAttribute('href'))))]; let ziel;
    for (const z of ziele) { await geh(s, z); if (await s.locator('[data-anwesenheit-mitnehmen]').count()) { ziel = z; break; } }
    await s.evaluate(() => navigator.serviceWorker.ready); await s.locator('[data-anwesenheit-mitnehmen]').click(); await ruhe(s, 800); await s.locator('[data-anwesenheit-mitnehmen]').scrollIntoViewIfNeeded(); await foto(s, 'anwesenheit-mitnehmen-handy', { fenster: true });
    await s.context().setOffline(true); await s.goto(new URL(ziel, s.url().replace(/regeltermin.*/, '')).href); await ruhe(s, 500);
    await s.locator('select').first().selectOption('Entschuldigt'); await s.getByRole('button', { name: 'Auf diesem Gerät speichern' }).click(); await ruhe(s, 400); await foto(s, 'anwesenheit-ohne-netz-handy', { fenster: true });
    await s.context().setOffline(false); await geh(s, ''); await ruhe(s, 1500); await foto(s, 'anwesenheit-nachgetragen-handy', { fenster: true });
  },

  async sponsoren() {
    const u = await seite('ute.hoffmann');
    await geh(u, 'sponsoren'); await foto(u, 'sponsoren-liste-handy');
    await klick(u, 'a:has-text("Bäckerei Ährengold")'); await foto(u, 'sponsor-handy');
    await klick(u, 'main a:has-text("Turnierpartner")'); await menue(u, 'Logo auf dem Monitor', 'Nachweisen');
    await u.locator('dialog[open]').getByLabel('Was wurde geleistet?').fill('Lief beim Hallencup'); await u.locator('dialog[open]').getByRole('button', { name: 'Ohne Foto nachweisen' }).click();
    await u.locator('[data-coreperfect-erfolg]').waitFor(); await foto(u, 'sponsoringvertrag-handy');
    await geh(u, new URL(u.url()).pathname.slice(1) + '/bericht'); await foto(u, 'sponsorenbericht');
    await geh(u, 'sponsoren/pakete'); await menue(u, 'Turnierpartner', 'Ändern'); await foto(u, 'sponsoringpakete-handy');
    await geh(u, 'spendenaktionen'); await menue(u, 'Zwei neue Tischtennisplatten', 'Ändern'); await foto(u, 'spendenaktionen-handy');
    await geh(u, 'foerderung'); await klick(u, 'a:has-text("Rampe am Vereinsheim")'); await knopf(u, '+ Buchung zuordnen'); await dialog(u).getByRole('button', { name: 'Suchen' }).click(); await ruhe(u); await foto(u, 'foerderantrag-handy');
    await geh(u, 'foerderung/zahlen'); await foto(u, 'foerderzahlen'); await geh(u, 'foerderung/auswertung'); await foto(u, 'foerderung-quellen');
    const g = await seite(null); await geh(g, 'spenden/platten'); await foto(g, 'spendenaktion-handy');
  },

  async antrag() {
    const g = await seite(null); await geh(g, 'antrag/schach'); await g.getByLabel('Geburtsdatum').fill('2010-03-01');
    await g.getByText('Voraussichtlicher Beitrag').waitFor(); await ruhe(g); await foto(g, 'mitgliedsantrag-beitrag-handy');
  },

  async sponsorenfolie() {
    const m = await seite(null, PC, { viewport: { width: 1280, height: 720 } }); await m.goto(B + 'monitor');
    await m.getByText('Danke an unsere Sponsoren').waitFor({ timeout: 120000 }); await ruhe(m); await m.screenshot({ path: `${ordner}/turnier-monitor-sponsoren.png` }); bilder++;
  },

  async shop() {
    const g = await seite(null);
    await geh(g, 'shop'); await g.getByRole('button', { name: 'Vereinsschal in den Warenkorb' }).click(); await g.getByText('Im Warenkorb: 1 × Vereinsschal').waitFor(); await foto(g, 'shop-gast-handy');
    await g.getByLabel('Name', { exact: true }).fill('Mara Beispiel'); await g.getByLabel(/E-Mail/).fill('mara@verein.example.org'); await g.getByLabel(/Bei der Abholung/).check();
    await g.getByRole('button', { name: /Zahlungspflichtig/ }).click(); await g.getByRole('heading', { name: 'Abholen' }).waitFor(); await foto(g, 'shop-bestellung-handy');
    const a = await seite('anna.brinkmann', PC); await geh(a, 'shop');
    const karte = a.locator('.shopartikel > li', { hasText: 'Heimtrikot' });
    await karte.getByLabel('Für').selectOption({ label: 'Brinkmann, Mats' }); await karte.getByLabel(/Name auf/).fill('MATS'); await karte.getByRole('button').click(); await a.getByText(/Im Warenkorb: 1 × Heimtrikot/).waitFor(); await foto(a, 'shop-mitglied');
    const k = await seite('bernd.albers'); await geh(k, 'shop/ausgabe'); await foto(k, 'shop-ausgabe-handy');
    await geh(k, 'shop/verwaltung'); await klick(k, 'main a:has-text("Heimtrikot")'); await foto(k, 'shop-artikel-handy');
  },

  async teambestellung() {
    const g = await seite(null); await geh(g, 'vorverkauf/LADEN-DEMO'); await g.getByRole('button', { name: 'Gute Plätze vorschlagen' }).click(); await ruhe(g); await foto(g, 'vorverkauf-handy');
    const j = await seite('jonas.brinkmann', PC); await geh(j, 'shop/team'); await klick(j, 'main a:has-text("Heimtrikot")'); await foto(j, 'teambestellung');
    const k = await seite('kerstin.overbeck'); await geh(k, 'shop/bestellungen'); await k.getByLabel('Größe').selectOption({ index: 2 }); await ruhe(k, 300); await foto(k, 'teambestellung-familie-handy');
  },

  async zugaenge() {
    const j = await seite('jonas.brinkmann', PC); await geh(j, 'mitglieder'); await klick(j, 'main table a:has-text("Brinkmann, Anna")');
    await j.getByRole('button', { name: 'Zugangslink per Mail senden' }).click(); await j.getByText(/Der Zugangslink geht an/).waitFor(); await foto(j, 'zugangslink-per-mail');
    await geh(j, 'verwaltung/protokoll'); await j.getByPlaceholder('Was, wer oder Grund').fill('Jonas Brinkman'); await ruhe(j, 1500); await foto(j, 'aenderungsprotokoll-suche');
    const p = await seite('petra.lohmann', PC); await geh(p, 'verwaltung/protokoll'); await p.getByLabel('Zeitraum').selectOption('365'); await ruhe(p, 1500); await foto(p, 'aenderungsprotokoll-abteilung');
  },

  async loeschfristen() {
    const p = await seite('jonas.brinkmann', PC); await geh(p, 'verwaltung/datenschutz'); await p.getByRole('heading', { name: 'Geplantes Löschen' }).scrollIntoViewIfNeeded(); await ruhe(p, 800); await foto(p, 'geplantes-loeschen');
  },

  async inventar() {
    const j = await seite('jonas.brinkmann'); await geh(j, 'inventar'); await foto(j, 'inventar-handy');
    await klick(j, 'main a:has-text("Ballmaschine Tischtennis")'); await foto(j, 'inventar-gegenstand-handy');
    await geh(j, 'inventar/neu'); await j.getByLabel('Was ist es?').fill('Trompete'); await j.getByLabel('Darf an Mitglieder').check(); await j.getByLabel('Preis in Euro').fill('890.50'); await j.getByRole('button', { name: 'Speichern' }).click(); await j.waitForURL(/inventar\/[0-9a-f]{8}/); await ruhe(j);
    await knopf(j, '+ Ausgeben'); const d = dialog(j);
    await d.getByRole('combobox', { name: /^An wen/ }).fill('Mats Brinkmann'); await d.getByRole('option', { name: /Mats/ }).click(); await ruhe(j, 300);
    await d.getByLabel(/Kaution/).fill('50'); await d.getByRole('button', { name: 'Ausgeben', exact: true }).click(); await ruhe(j); await klick(j, 'a:has-text("Leihvertrag drucken")'); await foto(j, 'inventar-leihvertrag');
    await j.setViewportSize({ width: 1200, height: 800 }); await geh(j, 'inventar/etiketten'); await j.emulateMedia({ media: 'print' }); await foto(j, 'inventar-etiketten');
  },

  async verguetung() {
    const n = await seite('nina.rolfes'); await geh(n, 'abrechnung'); await knopf(n, '+ Fahrt, Auslage oder Pauschale dazu');
    await dialog(n).getByLabel('Wofür?').fill('Auswärtsturnier Auental'); await dialog(n).getByLabel(/^Kilometer/).fill('24'); await dialog(n).getByRole('button', { name: 'Dazu', exact: true }).click(); await ruhe(n);
    await dialog(n).getByRole('button', { name: 'Schließen' }).click(); await ruhe(n, 300);   // der Dialog bleibt für weitere Posten offen
    await n.getByLabel(/^Minuten am/).first().fill('105'); await n.getByLabel(/^Minuten am/).first().press('Tab'); await n.getByLabel('Warum anders?').fill('Gespräch mit Eltern'); await ruhe(n, 400); await foto(n, 'abrechnung-handy');
    await n.getByRole('button', { name: 'Einreichen' }).click(); await n.getByText(/ist eingereicht/).waitFor();
    const p = await seite('petra.lohmann'); await geh(p, 'abrechnung/freigabe'); await p.getByText(/Posten,/).first().click(); await ruhe(p, 400); await foto(p, 'abrechnung-freigabe-handy');
    const u = await seite('ute.hoffmann', PC); await geh(u, 'finanzen/verguetung'); await foto(u, 'verguetung');
    const k = await seite('bernd.albers'); await geh(k, 'finanzen/verguetung/auszahlung'); await foto(k, 'verguetung-auszahlung-handy');
  },

  async verbaende() {
    const j = await seite('jonas.brinkmann'); await geh(j, 'jahrestage?teil=jubilaeen'); await menue(j.getByRole('region', { name: /^Zu ehren/ }), /^Aktionen für /, 'Als geehrt eintragen'); await dialog(j).getByRole('button', { name: 'Als geehrt eintragen' }).click(); await j.getByText(/ist eingetragen/).waitFor(); await foto(j, 'ehrungen-handy');
    await j.getByRole('link', { name: 'Urkunde drucken' }).click(); await j.getByRole('heading', { name: 'Urkunde' }).waitFor(); await j.setViewportSize({ width: 900, height: 1000 }); await ruhe(j, 400); await foto(j, 'ehrenurkunde');
    await j.setViewportSize({ width: HANDY, height: 844 }); await geh(j, 'mitglieder/statistik'); await foto(j, 'auswertungen-handy');
    await j.setViewportSize({ width: PC, height: 900 }); await geh(j, 'mitglieder/verbaende'); await foto(j, 'bestandsmeldung');
    // Eigene Auswertungen (FA-1704): Linie mit erfundenen Zahlen, Kachel mit den Demodaten
    await geh(j, 'mitglieder/auswertungen'); const wahl = j.locator('form.coreperfect-baukasten select');
    await wahl.first().selectOption('mitglieder'); await ruhe(j, 300); await j.getByLabel('Aufteilen nach').selectOption({ label: 'Status' }); await knopf(j, /^Auswerten$/); await knopf(j, /^Speichern$/);
    await dialog(j).getByLabel('Titel').fill('Mitglieder nach Status'); await dialog(j).getByLabel('Auf meiner Startseite zeigen').check(); await dialog(j).getByRole('button', { name: 'Speichern' }).click(); await ruhe(j);
    await geh(j, 'mitglieder/auswertungen'); await wahl.first().selectOption('eintritte'); await ruhe(j, 300); await j.getByLabel('Aufteilen nach').selectOption({ label: 'Monat' }); await ruhe(j, 300);
    await j.getByLabel('und nach').first().selectOption({ label: 'Geschlecht' }); await ruhe(j, 300); await knopf(j, /^Linie$/); await knopf(j, 'Mit erfundenen Zahlen ausprobieren'); await foto(j, 'eigene-auswertungen');
    await geh(j, ''); await foto(j, 'startseite-auswertung', { fenster: true });
  },

  async versammlung() {
    const v = await seite('ute.hoffmann'); await geh(v, 'veranstaltungen?t.enthaelt=Versammlung'); await klick(v, 'main a:has-text("Jahreshauptversammlung")'); await klick(v, 'main a[href^="versammlungen/"]'); await foto(v, 'versammlung-vorbereiten-handy');
    await geh(v, 'verwaltung/satzungsregeln'); await foto(v, 'satzungsregeln-handy');
    const u = await seite('ute.hoffmann'); await geh(u, 'veranstaltungen?t.enthaelt=Versammlung'); await klick(u, 'main a:has-text("Vorstandssitzung")'); await klick(u, 'main a[href^="versammlungen/"]'); await klick(u, 'a:has-text("Zur Versammlung")'); await knopf(u, /Einlass öffnen/);
    const code = await u.locator('p:has-text("Code zum Abtippen") strong').innerText();
    const k = await seite('bernd.albers'); await k.goto(u.url() + '?code=' + code); await ruhe(k); await knopf(k, 'Ich bin da');
    await u.fill('label:has-text("Code aus") input', code); await knopf(u, 'Ich bin da');
    await waehle(u, 'Leitung', 'Hoffmann'); await waehle(u, 'Protokoll', 'Albers'); await klick(u, 'button:text-is("Eröffnen")');
    const punkt = u.locator('li:has-text("Neue Ballmaschine")').first(); await punkt.locator('[data-coreperfect-oeffnet]:has-text("Abstimmen lassen")').click(); await punkt.locator('label:has-text("Wortlaut") textarea').fill('Der Verein kauft eine Ballmaschine für höchstens 1.450 Euro.');
    await punkt.locator('label:has-text("Verfahren") select').selectOption({ label: 'Handzeichen' }); await punkt.locator('button:has-text("Abstimmung eröffnen")').click(); await ruhe(u, 1500);
    // Geheim am Handy geht erst ab 5 Stimmen: versammlung-abstimmen-, -pruefcode- und -nachzaehlen-handy stammen aus der Vereinswoche (docs/praesentation/vereinswoche)
    await foto(u, 'versammlung-leitung-handy');
    const zahlen = u.locator('form:has(button:has-text("Abstimmung beenden")) input[type=number]'); await zahlen.nth(0).fill('2'); for (let i = 1; i < await zahlen.count(); i++) { await zahlen.nth(i).fill('0'); } await knopf(u, 'Abstimmung beenden');
    await u.getByLabel(/Offene Punkte auf die nächste/).check();
    await knopf(u, 'Versammlung schließen'); await dialog(u).getByRole('button', { name: 'Versammlung schließen' }).click(); await ruhe(u);
    await knopf(u, 'Protokoll fertigstellen'); await knopf(u, 'Unterschreiben'); const feld = await dialog(u).locator('canvas').boundingBox();
    await u.mouse.move(feld.x + 30, feld.y + 60); await u.mouse.down(); for (let i = 0; i < 40; i++) { await u.mouse.move(feld.x + 30 + i * 5, feld.y + 55 + 25 * Math.sin(i / 2.2)); } await u.mouse.up();
    await foto(u, 'protokoll-unterschreiben-handy', { fenster: true }); await dialog(u).getByRole('button', { name: 'Unterschreiben', exact: true }).click(); await ruhe(u, 1500); await foto(u, 'protokoll-unterschrieben-handy');
    await geh(u, 'beschluesse'); await menue(u, /^Aktionen für: .*Ballmaschine/, 'Aufgabe dazu anlegen'); await dialog(u).getByLabel('Was ist zu tun?').fill('Ballmaschine bestellen'); await waehle(u, 'Wer kümmert sich?', 'Albers'); await foto(u, 'beschluss-aufgabe-handy', { fenster: true });
    await dialog(u).locator('button[type=submit]').click(); await ruhe(u);
    const a = await seite('anna.brinkmann'); await geh(a, 'ordnungen'); await a.fill('input[type=search]:not(#allessuche)', 'Kündigung'); await klick(a, 'button:text-is("Suchen")'); await foto(a, 'ordnungen-suche-handy');
    await geh(v, 'ordnungen'); await klick(v, 'main a[href^="ordnungen/"]'); await foto(v, 'satzung-vergleich-handy');
    await geh(v, 'beschluesse'); await knopf(v, '+ Umlaufbeschluss starten'); await v.locator('label:has-text("Gremium") select').selectOption({ label: 'Vorstand' });
    await v.locator('label:has-text("Wortlaut des") textarea').fill('Der Verein meldet sich für den Auental-Cup an.'); await v.locator('label:has-text("Begründung") textarea').fill('Die Startgebühr beträgt 40 Euro.'); await v.locator('dialog[open] button[type=submit]').click(); await ruhe(v);
    await geh(k, 'beschluesse'); await foto(k, 'beschluesse-handy');
    await geh(v, 'beschluesse'); await knopf(v, '+ Älteren Beschluss nachtragen'); const f = v.locator('dialog[open]'); await f.locator('select').first().selectOption({ label: 'Vorstand' }); await f.locator('textarea').fill('Der Vertrag mit der Reinigung wird verlängert.');
    await f.locator('label:has-text("Worum geht es") select').selectOption({ label: 'Vertrag' }); await ruhe(v, 400); await f.locator('button[type=submit]').click(); await ruhe(v);
    await menue(v, /^Aktionen für: .*Reinigung/, 'Wer darf das lesen'); await foto(v, 'beschluss-vertraulich-handy');
  },

  async veranstaltungen() {
    const a = await seite('anna.brinkmann'); await geh(a, 'veranstaltungen'); await foto(a, 'veranstaltungen-handy');
    await klick(a, 'main a:has-text("Sommerfest")'); await foto(a, 'veranstaltung-checkliste-handy');
    const l = await seite('lena.kemper'); await geh(l, 'veranstaltungen'); await klick(l, 'main a:has-text("Sommerfest")'); await l.locator('button[aria-label*="hilft: Getränke"]').first().click(); await ruhe(l); await l.locator('h2:has-text("Helfen")').scrollIntoViewIfNeeded(); await l.evaluate(() => scrollBy(0, 500)); await l.screenshot({ path: `${ordner}/schichtplan-mitglied-handy.png` }); bilder++;
    await knopf(a, '+ Schicht ergänzen'); const f = a.locator('dialog[open]'); await f.locator('input[placeholder^="Grill"]').fill('Abbau'); await ruhe(a, 300); await f.scrollIntoViewIfNeeded(); await a.screenshot({ path: `${ordner}/schichtplan-leitung-handy.png` }); bilder++;
    const b = await seite('bernd.albers'); await geh(b, 'aufgaben'); await foto(b, 'aufgaben-handy');
    const j = await seite('jonas.brinkmann', PC); await geh(j, 'veranstaltungen'); await klick(j, 'main a:has-text("Sommerfest")'); await foto(j, 'veranstaltung-leitung');
    await j.setViewportSize({ width: HANDY, height: 844 }); await knopf(j, 'Duplizieren'); await j.locator('dialog[open] button[type=submit]').click(); await ruhe(j, 2500); await j.click('[data-coreperfect-oeffnet]:has-text("Wer war beim letzten")'); await ruhe(j); await foto(j, 'veranstaltung-duplizieren-handy');
    const u = await seite('ute.hoffmann'); await geh(u, 'veranstaltungen/vorlagen'); await klick(u, '[aria-label="Als Vorlage übernehmen: Konzert"]'); await klick(u, '[aria-label="Punkte ansehen: Konzert"]'); await foto(u, 'checklisten-vorlagen-handy');
  },

  async pflichtstunden() {
    const a = await seite('bernd.albers'); await geh(a, 'finanzen/pflichtstunden'); await a.locator('label:has-text("Jahr") input').first().fill(String(new Date().getFullYear() - 1)); await a.keyboard.press('Tab'); await ruhe(a); await foto(a, 'pflichtstunden-kasse-handy');
    const c = await seite('bernd.albers'); await geh(c, await a.locator('table a:has-text("Kemper")').getAttribute('href')); await c.locator('section:has(#pflichtstunden)').screenshot({ path: `${ordner}/pflichtstunden-person-handy.png` }); bilder++;
    await knopf(a, /Zur Freigabe/); const v = await seite('ute.hoffmann'); await geh(v, 'finanzen'); await klick(v, 'main a:has-text("Pflichtstunden 20")'); await knopf(v, /Freigeben/); await v.locator('dialog.coreperfect-rueckfrage[open] .coreperfect-rueckfrage-ja').click(); await v.getByText(/angelegt/).first().waitFor(); await ruhe(v); await foto(v, 'pflichtstunden-forderungen-handy');
  },

  async terminbeitraege() {
    const a = await seite('bernd.albers', PC); await geh(a, 'finanzen/terminbeitraege'); await foto(a, 'beitrag-je-termin-pc');
    const h = await seite('bernd.albers'); await geh(h, 'finanzen/terminbeitraege'); await foto(h, 'beitrag-je-termin-handy');
    await h.getByRole('button', { name: /Tischtennis ändern/ }).click(); await ruhe(h); await foto(h, 'beitrag-je-termin-aendern-handy', { fenster: true }); await knopf(h, 'Regel speichern'); await h.getByText(/je besuchtem Termin, gültig ab/).first().waitFor();
    const m = await seite('anna.brinkmann'); await geh(m, 'beitraege'); await foto(m, 'meine-beitraege-termine-handy');
    await knopf(a, /Zur Freigabe/); const v = await seite('ute.hoffmann'); await geh(v, 'finanzen'); await klick(v, 'main a:has-text("Besuchte Termine")'); await foto(v, 'beitrag-je-termin-freigabe-handy');
  },

  async lauf() {
    const j = await seite('jonas.brinkmann');
    const leitung = async (name, filter = '') => { await geh(j, 'veranstaltungen'); await klick(j, `main a:has-text("${name}")`); await geh(j, await j.locator('main a:text-is("Verwalten")').first().getAttribute('href') + filter); };
    const oeffentlich = () => j.locator('a[href*="lauf/"]').evaluateAll(l => l.map(a => a.getAttribute('href')).find(h => /(^|\/)lauf\/[^/]+$/.test(h)));
    await leitung('Sonnenwendlauf'); const g = await seite(null); await g.goto(new URL(await oeffentlich(), B).href); await ruhe(g);
    const f = g.locator('form').first(), feld = (t, w) => f.locator(`label:has-text("${t}") input`).first().fill(w);
    await f.locator('label:has-text("Wettbewerb") select').selectOption({ label: '10 km, 18:00 Uhr' }); await feld('Vorname', 'Mara'); await feld('Nachname', 'Beispiel'); await feld('Geburtsjahr', '1988'); await f.locator('label:has-text("Wertung") select').selectOption({ label: 'Frauen' });
    await f.locator('label:has-text("Begleitperson") input').check(); await ruhe(g); await feld('Vorname der', 'Gesa'); await feld('Nachname der', 'Guide'); await feld('Geburtsjahr der', '1990');
    await f.locator('fieldset:has-text("Wer meldet an") label:has-text("Name") input').fill('Mara Beispiel'); await f.locator('input[type=email]').fill('mara@verein.example.org'); await ruhe(g); await foto(g, 'lauf-anmeldung-handy');
    await f.locator('label:has-text("Haftungshinweis") input').check(); await f.locator('button:text-is("Anmelden")').click(); await g.waitForURL(/start/); await ruhe(g); await foto(g, 'lauf-meine-anmeldung-handy');
    await leitung('Auentaler Abendlauf', '?e.wettbewerb=5+km');   // Ergebnisse stehen unter Wettbewerben und Teilnehmenden: ab dem Abschnitt aufnehmen
    await j.setViewportSize({ width: HANDY, height: hoechstens(HANDY) });
    for (let i = 0; i < 4; i++) { await j.locator('#ergebnisse').evaluate(e => scrollBy(0, e.getBoundingClientRect().top - document.querySelector('header').getBoundingClientRect().bottom - 12)); await ruhe(j, 250); }   // Zeilen außer Sicht haben nur geschätzte Höhen
    await j.screenshot({ path: `${ordner}/lauf-leitung-handy.png` }); bilder++; await j.setViewportSize({ width: HANDY, height: 844 });
    const l = await seite(null); await geh(l, await j.locator('a:text-is("Live-Ergebnisse")').getAttribute('href')); await l.fill('input[type=search]', 'möhr'); await ruhe(l, 1600); await foto(l, 'live-lauf-suche-handy');
    await klick(l, 'nav >> text=5 km'); await foto(l, 'live-lauf-rangliste-handy'); await klick(l, 'nav >> text=Kinderlauf'); await foto(l, 'live-lauf-kinder-handy');
  },

  async karten() {
    const ka = await seite('bernd.albers', PC); await geh(ka, 'finanzen/konto');
    for (const l of await ka.getByLabel(/Eintrittskarte:/).all()) if (!await l.isChecked()) { await l.click(); await ruhe(ka, 400); }
    const s = await seite('jonas.brinkmann', PC); await geh(s, 'veranstaltungen'); await klick(s, 'main a:has-text("onzert")');
    const verkauf = await s.locator('a[href*="veranstaltungen/karten/"]').first().getAttribute('href'); await geh(s, verkauf);
    const code = (await s.locator('a[href*="karten/"]').evaluateAll(l => l.map(a => a.getAttribute('href')))).map(h => h.match(/(?:^|\/)karten\/([A-Za-z0-9]{6,})(?:$|\?)/)?.[1]).find(Boolean);
    const pc = await seite(null, PC); await geh(pc, `karten/${code}`); await pc.getByRole('button', { name: 'Gute Plätze vorschlagen' }).click(); await ruhe(pc, 600); await foto(pc, 'karten-kaufseite-saalplan');
    const p = await seite(null); await geh(p, `karten/${code}`); await p.getByRole('button', { name: 'Gute Plätze vorschlagen' }).click(); await ruhe(p, 600);
    await p.getByLabel('Name', { exact: true }).fill('Gesa Wiedemann'); await p.getByLabel(/E-Mail/).fill('gesa@verein.example.org'); await knopf(p, /Zahlungspflichtig/); await ruhe(p); await knopf(p, /PayPal/); await knopf(p, /ezahl|rfolg/); await ruhe(p); await foto(p, 'karten-bezahlt-handy');
    const qr = (await p.locator('.eintrittskarte svg, .eintrittskarte img').first().screenshot()).toString('base64');
    const e = await seite(null); await geh(e, 'einlass/KONZERT-DEMO'); await foto(e, 'karten-einlass-handy');
    // iPhone ohne eigenen QR-Leser: nachgestellte Kamera zeigt die gerade gekaufte Karte
    const i = await seite(null);
    await i.addInitScript(qr => {
      delete window.BarcodeDetector;
      const c = Object.assign(document.createElement('canvas'), { width: 1280, height: 720 }), x = c.getContext('2d'), b = new Image(); b.src = 'data:image/png;base64,' + qr;
      setInterval(() => { x.fillStyle = '#776655'; x.fillRect(0, 0, 1280, 720); if (b.complete) { x.save(); x.translate(660, 350); x.rotate(.12); x.drawImage(b, -190, -190, 380, 380); x.restore(); } }, 60);
      Object.defineProperty(navigator, 'mediaDevices', { value: { getUserMedia: async () => c.captureStream(15) } });
    }, qr);
    await geh(i, 'einlass/KONZERT-DEMO'); await i.getByRole('button', { name: /[Kk]amera/ }).first().click(); await ruhe(i, 3500); await foto(i, 'einlass-kamera-iphone');
    await geh(s, `${verkauf}/kasse`); await s.getByRole('button', { name: 'Gute Plätze vorschlagen' }).click(); await ruhe(s, 600); await foto(s, 'karten-abendkasse');
    const f = await seite(null, HANDY, { deviceScaleFactor: 1 });   // mit mehr verkleinert Edge den eingebetteten Rahmen im Bild
    await f.route('https://www.verein.example.org/**', x => x.fulfill({ contentType: 'text/html; charset=utf-8', body: `<!doctype html><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>Musikverein</title><h1>Unser Konzert</h1><script src="${B}einbetten/verein.js" defer></script><verein-karten code="${code}"></verein-karten>` }));
    await f.goto('https://www.verein.example.org/'); await ruhe(f, 2500); await foto(f, 'karten-eingebettet-handy');
  },

  async auswaerts() {
    const k = await seite('kerstin.overbeck'); await geh(k, 'auswaerts'); await klick(k, 'main a:has-text("Auental-Cup")'); await foto(k, 'auswaerts-eltern-handy');
    const l = await seite('jonas.brinkmann', PC); await geh(l, 'auswaerts'); await klick(l, 'main a:has-text("Auental-Cup")'); await foto(l, 'auswaerts-trainer');
    await klick(l, 'main a[href*="regeltermin/zusagen/"]'); await foto(l, 'zusagen-kader');
    await geh(l, 'auswaerts'); await klick(l, 'main a:has-text("Wiesenauer Kleinfeldturnier")'); await foto(l, 'auswaerts-vorabanfrage');
    const j = await seite('jonas.brinkmann', PC); await geh(j, 'fundbuero'); await foto(j, 'fundbuero-leitung');
    const g = await seite(null); await geh(g, 'fundbuero/verlust'); await foto(g, 'fundbuero-verlust-handy');
    await geh(j, 'ergebnisse'); await klick(j, 'main a:has-text("Hallenkreisliga")'); await knopf(j, 'Bericht für die Website'); await foto(j, 'ergebnisse-bericht', { fenster: true });
    const w = await seite('lena.kemper'); await geh(w, 'ergebnisse/wertungszahlen'); await foto(w, 'wertungszahlen-handy');
    const f = await seite('anna.brinkmann'); await geh(f, 'familie'); await foto(f, 'familie-einwilligungen-handy');
  },

  // Die Antwortseite selbst (zusagen-antwort-handy, antwort-vorabanfrage-handy) braucht den Link aus einer Mail und ist deshalb von Hand aufgenommen
  async zusagen() {
    const l = await seite('lena.kemper', PC); await geh(l, 'regeltermin');
    const pfad = (await l.locator('a[href*="regeltermin/zusagen/"]').first().getAttribute('href')).replace(/^\//, '');
    await geh(l, pfad); await foto(l, 'zusagen-termine');
    await klick(l, 'main table a[href*="regeltermin/zusagen/"]'); await foto(l, 'zusagen-besetzung');
    await geh(l, pfad.replace('zusagen', 'besetzung')); await foto(l, 'besetzung-bedarf');
    const h = await seite('ute.hoffmann'); await geh(h, 'mitteilungen'); await foto(h, 'mitteilungen-weg-handy');
  },

  async finanzen() {
    const pc = await seite('bernd.albers', PC); await geh(pc, 'finanzen'); await foto(pc, 'finanzen'); await geh(pc, 'finanzen/einzug'); await foto(pc, 'finanzen-einzug'); await geh(pc, 'finanzen/offen'); await foto(pc, 'finanzen-offen'); await geh(pc, 'finanzen/jahr'); await foto(pc, 'finanzen-jahr');
    await geh(pc, 'finanzen/cockpit'); await foto(pc, 'finanzcockpit'); await geh(pc, 'finanzen/plan'); await foto(pc, 'jahresplan'); await geh(pc, 'finanzen/bewegungen?art=vorgemerkt'); await foto(pc, 'vormerkungen');
    const p = await seite('petra.lohmann'); await geh(p, 'finanzen/cockpit'); await foto(p, 'finanzcockpit-abteilung-handy');
    const b = await seite('bernd.albers'); await geh(b, 'finanzen/kasse'); await foto(b, 'barkasse-handy');
    const pl = await seite('petra.lohmann'); await geh(pl, 'finanzen/kasse');
    await knopf(pl, 'Einnahme oder Ausgabe'); await foto(pl, 'barkasse-buchen-handy', { fenster: true }); await pl.keyboard.press('Escape');
    await knopf(pl, 'Übergeben'); await dialog(pl).locator('select').selectOption({ index: 1 });
    for (const [was, n] of [['50 €', 1], ['10 €', 1], ['5 €', 1], ['50 ct', 1], ['10 ct', 1]]) await dialog(pl).getByLabel(was, { exact: true }).fill(String(n));
    await dialog(pl).locator('button[type=submit]').click(); await ruhe(pl); await foto(pl, 'barkasse-uebergabe-wartet-handy');
    await geh(b, ''); await b.getByRole('link', { name: /Übernahme der Kasse/ }).first().click(); await ruhe(b, 1500); await foto(b, 'barkasse-uebernehmen-handy');
    await knopf(b, /Kasse übernehmen/); await foto(b, 'barkasse-uebernommen-handy');
    const u = await seite('ute.hoffmann'); await geh(u, 'finanzen/pruefung'); await menue(u, /^Aktionen für \d{4}$/, /eröffnen$/); await ruhe(u); await foto(u, 'kassenpruefung-uebersicht-handy');
    await geh(u, 'mitglieder/gruppen'); await geh(u, 'verwaltung/vereinsprofil'); await knopf(u, 'Anschrift ändern'); await foto(u, 'vereinsprofil-anschrift-handy', { fenster: true });
    const g = await seite('guenter.bussmann'); await geh(g, 'finanzen/pruefung'); await g.locator('main a[href*="finanzen/pruefung/"]').first().click(); await ruhe(g, 1500); await foto(g, 'kassenpruefung-pruefen-handy');
  },
};

const wahl = Object.entries(szenen).filter(([n]) => !nur || nur.split(',').includes(n)), schlange = [...wahl];
await Promise.all(Array.from({ length: 4 }, async () => {
  for (let s; (s = schlange.shift());) {
    const t = Date.now();
    try { await s[1](); console.log(`✓ ${s[0]} (${Math.round((Date.now() - t) / 1000)} s)`); } catch (e) { console.log(`✗ ${s[0]}: ${e.message.split('\n').slice(0, 4).join(' | ')}\n   ${e.stack.match(/bildschirmfotos\.mjs:\d+/)?.[0] ?? ''}`); process.exitCode = 1; }
  }
}));
console.log(`${bilder} Bilder in ${ordner}`);
if (befunde.length) console.log([...new Set(befunde)].join('\n'));
await browser.close();
