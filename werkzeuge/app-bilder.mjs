// Echte Bildschirmfotos der laufenden Anwendung für die Präsentationen (docs/praesentation), ohne weitere Pakete: steuert ein installiertes
// Chrome oder Edge über das DevTools-Protokoll. Die Anwendung läuft im Entwicklungsmodus mit gestellter Uhr (Entwicklung:Zeitpunkt).
//
// Aufruf: node werkzeuge/app-bilder.mjs <aufnahmen.json> <ausgabeordner> [tag] [server]
// Einträge: uhr (Zeit stellen), szenario (Abschnitt der Vereinswoche), datei (Bild) mit konto (Kennung; ohne = nicht angemeldet), pfad
// („ziel:name“ = Adresse, die erst im Ablauf entsteht), app (Handy 390 × 844), klick (Knöpfe der Reihe nach), fuelle ({Beschriftung: Text}),
// scroll (Überschrift nach oben), ausloesen (Abschnitt bei geöffneter Seite, z. B. ein Tor) mit danach (Wartezeit), breite, hoehe, dichte, warte.
import { spawn } from 'node:child_process';
import { readFileSync, writeFileSync, mkdirSync, rmSync } from 'node:fs';
import { join } from 'node:path';
import { tmpdir } from 'node:os';

const [, , liste, ausgabe, nurTag, server = 'http://localhost:5310'] = process.argv;
if (!liste || !ausgabe) { console.error('Aufruf: node werkzeuge/app-bilder.mjs <aufnahmen.json> <ausgabeordner> [tag] [server]'); process.exit(2); }
const aufnahmen = JSON.parse(readFileSync(liste, 'utf8')).filter(a => !nurTag || nurTag === '-' || a.tag === nurTag);
mkdirSync(ausgabe, { recursive: true });

const CHROME = process.env.CHROME ?? [
  'C:/Program Files/Google/Chrome/Application/chrome.exe',
  'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
  '/usr/bin/chromium', '/usr/bin/google-chrome', '/opt/pw-browsers/chromium',
].find(p => { try { readFileSync(p); return true; } catch { return false; } });
const PORT = 9335;
const PROFIL = join(tmpdir(), 'vp-app-bilder');
const schlaf = ms => new Promise(r => setTimeout(r, ms));
rmSync(PROFIL, { recursive: true, force: true });
const chrome = spawn(CHROME, ['--headless=new', `--remote-debugging-port=${PORT}`, `--user-data-dir=${PROFIL}`, '--no-first-run', '--no-default-browser-check',
  '--lang=de-DE', '--hide-scrollbars', '--enable-unsafe-swiftshader', '--autoplay-policy=no-user-gesture-required', '--window-size=1600,1000', 'about:blank'], { stdio: 'ignore' });
let bereit = false;
for (let i = 0; i < 60 && !bereit; i++) { try { await (await fetch(`http://127.0.0.1:${PORT}/json/version`)).json(); bereit = true; } catch { await schlaf(200); } }
const tab = await (await fetch(`http://127.0.0.1:${PORT}/json/new?about:blank`, { method: 'PUT' })).json();
const ws = new WebSocket(tab.webSocketDebuggerUrl);
await new Promise(r => ws.addEventListener('open', r, { once: true }));
let nr = 0; const offen = new Map(); const warter = [];
ws.addEventListener('message', e => {
  const m = JSON.parse(e.data);
  if (m.id && offen.has(m.id)) { offen.get(m.id)(m); offen.delete(m.id); }
  if (m.method) for (const w of [...warter]) if (w.name === m.method) { warter.splice(warter.indexOf(w), 1); w.r(m.params); }
});
const cdp = (method, params = {}) => new Promise((r, f) => { const id = ++nr; offen.set(id, m => m.error ? f(new Error(`${method}: ${m.error.message}`)) : r(m.result)); ws.send(JSON.stringify({ id, method, params })); });
const ereignis = (name, ms = 20000) => new Promise(r => { const w = { name, r }; warter.push(w); setTimeout(() => r(null), ms); });
await cdp('Page.enable'); await cdp('Runtime.enable');
async function js(a) { const r = await cdp('Runtime.evaluate', { expression: a, awaitPromise: true, returnByValue: true }); if (r.exceptionDetails) throw new Error(r.exceptionDetails.text); return r.result.value; }
async function gehe(pfad, warte = 2500) { const g = ereignis('Page.loadEventFired'); await cdp('Page.navigate', { url: server + pfad }); await g; await schlaf(warte); }
async function groesse(app, hoehe, breite = 1600, dichte = 2) {
  await cdp('Emulation.setDeviceMetricsOverride', app ? { width: 390, height: 844, deviceScaleFactor: 2, mobile: true } : { width: breite, height: hoehe, deviceScaleFactor: dichte, mobile: false });
}
let angemeldet = null;
async function anmelden(kennung) {
  if (angemeldet === kennung) return;
  await cdp('Network.clearBrowserCookies');
  angemeldet = null;
  if (!kennung) return;
  await groesse(false, 1000);
  await gehe('/anmelden', 800);
  const g = ereignis('Page.loadEventFired');
  const ok = await js(`(() => { const b = document.querySelector('[data-kennung=' + CSS.escape(${JSON.stringify(kennung)}) + ']'); if (!b) return false; b.click(); return true; })()`);
  if (!ok) throw new Error('Testkonto nicht gefunden: ' + kennung);
  await g; await schlaf(800);
  angemeldet = kennung;
}

// Die Uhr des Browsers geht wie die gestellte Uhr des Servers (Anzeigen wie „Stand 10:50“)
let vor = 0, skript = null;
async function browseruhr(ms) {
  if (skript) await cdp('Page.removeScriptToEvaluateOnNewDocument', { identifier: skript });
  skript = (await cdp('Page.addScriptToEvaluateOnNewDocument', { source: `(() => { const D = Date, jetzt = () => D.now() + ${ms};
    globalThis.Date = class extends D { constructor(...a) { if (a.length) super(...a); else super(jetzt()); } static now() { return jetzt(); } }; })()` })).identifier;
}

const fehler = [];
for (const a of aufnahmen) {
  try {
    if (a.uhr) {
      vor = Date.parse(a.uhr) - Date.now();
      const r = await fetch(`${server}/entwicklung/uhr?zeit=${encodeURIComponent(a.uhr)}`, { method: 'POST' });
      if (!r.ok) throw new Error('Uhr lässt sich nicht stellen (Server mit Entwicklung:Zeitpunkt starten)');
    }
    if (a.szenario) {
      const r = await fetch(`${server}/entwicklung/vereinswoche/${a.szenario}`, { method: 'POST' });
      const t = await r.text();
      console.log(t.trim());
      if (!r.ok || t.includes('✗')) throw new Error('Szenario ' + a.szenario + ' mit Fehlern');
    }
    if (!a.datei) continue;
    if (a.datei && vor) await browseruhr(vor);
    await anmelden(a.konto ?? null);
    await groesse(!!a.app, a.hoehe ?? 800, a.breite ?? 1280, a.dichte ?? 2);
    await gehe(a.pfad.startsWith('ziel:') ? '/entwicklung/ziel/' + a.pfad.slice(5) : a.pfad, a.warte ?? 1100);
    for (const [beschriftung, wert] of Object.entries(a.fuelle ?? {})) {
      const ok = await js(`(() => { const t = ${JSON.stringify(beschriftung)}, w = ${JSON.stringify(wert)};
        const l = [...document.querySelectorAll('label'), ...[...document.querySelectorAll('*')].flatMap(e => e.shadowRoot ? [...e.shadowRoot.querySelectorAll('label')] : [])].find(l => l.getClientRects().length > 0 && l.innerText.trim().startsWith(t));
        const f = l?.control ?? l?.querySelector('input,select,textarea') ?? [...document.querySelectorAll('input,select,textarea')].find(x => x.getAttribute('aria-label')?.startsWith(t)); if (!f) return false;
        if (f.type === 'checkbox' || f.type === 'radio') { f.click(); return true; }
        if (f.tagName === 'SELECT') f.value = [...f.options].find(o => o.text.trim().startsWith(w))?.value ?? w; else f.value = w;
        f.dispatchEvent(new Event('input', { bubbles: true })); f.dispatchEvent(new Event('change', { bubbles: true })); return true; })()`);
      if (!ok) throw new Error(`Feld „${beschriftung}“ nicht gefunden`);
      await schlaf(250);
    }
    for (const k of a.klick ?? []) {
      const ok = await js(`(() => { const z = ${JSON.stringify(k)};
        const text = b => { const c = b.cloneNode(true); c.querySelectorAll('i,.rzi,.material-icons,svg').forEach(x => x.remove()); return (c.textContent || b.getAttribute('aria-label') || '').replace(/\\s+/g, ' ').trim().replace(/^\\+ /, ''); };
        const sichtbar = b => b.getClientRects().length > 0;
        const b = [...document.querySelectorAll('dialog[open] button'), ...document.querySelectorAll('button,a,summary,[role=tab],label')].find(b => sichtbar(b) && text(b).startsWith(z))
          ?? [...document.querySelectorAll('li,td,.rz-dropdown,[role=option]')].find(b => sichtbar(b) && text(b) === z);
        if (!b) return false; b.click(); return true; })()`);
      if (!ok) {
        const da = await js(`[...document.querySelectorAll('button,[role=tab],li,.rz-dropdown')].filter(b => b.getClientRects().length > 0)
          .map(b => (b.textContent || '').replace(/\\s+/g, ' ').trim().slice(0, 30)).filter(t => t).slice(0, 60).join(' | ')`);
        throw new Error(`Knopf „${k}“ nicht gefunden. Sichtbar: ${da}`);
      }
      await schlaf(a.klickwarte ?? 900);
    }
    if (a.scroll) {
      const ok = await js(`(() => { const el = [...document.querySelectorAll('h1,h2,h3,h4,summary,caption,legend,label,dt,p,button'), ...[...document.querySelectorAll('*')].flatMap(e => e.shadowRoot ? [...e.shadowRoot.querySelectorAll('legend,label')] : [])].find(e => (e.innerText || '').trim().startsWith(${JSON.stringify(a.scroll)}));
        if (!el) return false; el.scrollIntoView({ block: 'start' }); window.scrollBy(0, -16); return true; })()`);
      if (!ok) throw new Error(`Überschrift „${a.scroll}“ nicht gefunden`);
      await schlaf(400);
    }
    if (a.ausloesen) {   // Ereignis bei geöffneter Seite, z. B. ein Tor vor dem Monitor
      const t = await (await fetch(`${server}/entwicklung/vereinswoche/${a.ausloesen}`, { method: 'POST' })).text();
      if (t.includes('✗')) throw new Error(t.trim());
      await schlaf(a.danach ?? 1500);
    }
    await js('document.activeElement?.blur()');
    const breiter = await js('document.documentElement.scrollWidth - document.documentElement.clientWidth');
    if (a.app && breiter > 1) console.log('  ! Seite ist', breiter, 'px breiter als das Handy');
    const bild = await cdp('Page.captureScreenshot', { format: 'png' });
    writeFileSync(join(ausgabe, a.datei), Buffer.from(bild.data, 'base64'));
    console.log('✓', a.datei);
  } catch (e) {
    fehler.push(`${a.datei}: ${e.message}`);
    console.log('✗', a.datei, e.message);
  }
}
ws.close(); chrome.kill();
if (fehler.length) { console.error('Fehler:\n' + fehler.join('\n')); process.exit(1); }
