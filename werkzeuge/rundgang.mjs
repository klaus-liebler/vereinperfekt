// Rundgang: ruft als mehrere Demokonten und als Gast alle internen Verweise der laufenden Anwendung ab und meldet Seiten mit Fehlerstatus.
// Findet Seiten, die nur für bestimmte Rollen abstürzen; ändert nichts (nur GET nach der Klick-Anmeldung der Entwicklung). Ohne weitere Pakete.
// Prüft außerdem jede Kennzahl-Kachel mit data-treffer: Ihr Ziel muss genau so viele Einträge zeigen (Tabelle „Einträge: n“ oder Listenpunkte unter dem Anker).
//
// Aufruf: node werkzeuge/rundgang.mjs [server] [konto,konto,…]
const [, , B = 'http://localhost:5310', konten = 'jonas.brinkmann,bernd.albers,anna.brinkmann,lena.kemper'] = process.argv;
const PFAD = new URL(B).pathname.replace(/\/$/, '');   // leer oder Pfad-Basis, z. B. /vereinperfekt
const JE_MUSTER = 4;   // so viele Seiten derselben Art, z. B. vier Personen
const START = ['', 'veranstaltungen', 'turniere', 'regeltermin', 'finanzen', 'mitglieder', 'hilfe', 'veranstaltungen?t.enthaelt=Versammlung', 'beschluesse', 'ordnungen', 'aufgaben', 'auswaerts', 'fundbuero', 'teilhabe',
  'beitraege', 'nachrichten', 'kalender', 'mitteilungen', 'postausgang', 'rundschreiben', 'abwesenheit', 'ablage', 'umfragen', 'verwaltung/vereinsprofil', 'veranstaltungen/vorlagen', 'veranstaltungen/saalplaene', 'antrag', 'shop', 'shop/verwaltung', 'shop/ausgabe', 'shop/bestellungen', 'jahrestage', 'jahrestage?teil=jubilaeen', 'jahrestage?teil=geburtstage', 'mitglieder/verbaende', 'mitglieder/statistik', 'mitglieder/auswertungen', 'inventar', 'inventar/etiketten', 'repertoire', 'repertoire/import', 'verwaltung/meldefristen', 'abrechnung', 'abrechnung/freigabe', 'auslagen', 'auslagen/freigabe', 'finanzen/verguetung', 'finanzen/verguetung/auszahlung', 'finanzen/cockpit', 'finanzen/plan', 'finanzen/bewegungen', 'finanzen/terminbeitraege'].map(p => `${PFAD}/${p}`);

const entmaskt = s => s.replaceAll('&amp;', '&').replaceAll('&#x2B;', '+');

/** Abruf mit eigenem Keksspeicher, folgt Weiterleitungen. */
function sitzung() {
  const kekse = new Map();
  return async function hole(pfad, optionen = {}) {
    for (let i = 0, ziel = new URL(pfad, B + '/'); i < 6; i++) {
      const a = await fetch(ziel, { ...optionen, redirect: 'manual', headers: { ...optionen.headers, cookie: [...kekse].map(([n, w]) => `${n}=${w}`).join('; ') } });
      for (const k of a.headers.getSetCookie()) { const [n, ...w] = k.split(';')[0].split('='); kekse.set(n, w.join('=')); }
      const weiter = a.headers.get('location');
      if (a.status < 300 || a.status >= 400 || !weiter) return a;
      await a.arrayBuffer();
      ziel = new URL(weiter, ziel);
      if (ziel.origin !== new URL(B).origin) return a;
      optionen = {};
    }
    throw new Error(`Endlose Weiterleitung: ${pfad}`);
  };
}

async function anmelden(hole, kennung) {
  const html = await (await hole(`${PFAD}/anmelden`)).text();
  const form = html.match(/<form\b[\s\S]*?<\/form>/g)?.find(f => f.includes(`data-kennung="${kennung}"`));
  const knopf = form?.match(/<button\b[^>]*>/g).find(k => k.includes(`data-kennung="${kennung}"`));
  if (!knopf) throw new Error(`Klick-Anmeldung für ${kennung} nicht gefunden (läuft die Anwendung im Entwicklungsmodus?)`);
  const felder = new URLSearchParams();
  for (const [feld] of form.matchAll(/<input\b[^>]*type="hidden"[^>]*>/g)) felder.append(entmaskt(feld.match(/name="([^"]*)"/)[1]), entmaskt(feld.match(/value="([^"]*)"/)?.[1] ?? ''));
  felder.append(knopf.match(/name="([^"]*)"/)[1], knopf.match(/value="([^"]*)"/)[1]);
  const a = await hole(entmaskt(form.match(/action="([^"]*)"/)?.[1] || `${PFAD}/anmelden`), { method: 'POST', body: felder });
  if (!a.ok || (await a.text()).includes(`data-kennung="${kennung}"`)) throw new Error(`Anmeldung als ${kennung} ging nicht (Status ${a.status})`);
}

/** Einträge, die eine Seite unter einem Anker (Listenpunkte bis zum Ende des Abschnitts) oder in ihrer Tabelle zeigt; null, wenn nicht erkennbar. */
function eintraege(html, anker) {
  if (anker) {
    const i = html.indexOf(`id="${anker}"`);
    if (i < 0) return 0;
    const ende = html.indexOf('</section>', i);
    return (html.slice(i, ende < 0 ? undefined : ende).match(/<li\b/g) ?? []).length;
  }
  const n = html.match(/Eintr(?:ä|&#xE4;)ge: (\d+)/);
  return n ? Number(n[1]) : null;
}

async function kachelnPruefen(hole, pfad, html, fehler) {
  for (const [kachel] of html.matchAll(/<a\b[^>]*class="kennzahl"[^>]*>/g)) {
    const soll = kachel.match(/data-treffer="(\d+)"/)?.[1], ziel = entmaskt(kachel.match(/href="([^"]*)"/)?.[1] ?? '');
    if (soll === undefined) continue;
    const [seite, anker] = ziel.split('#');
    const ist = eintraege(seite ? await (await hole(`${PFAD}/${seite}`)).text() : html, anker);
    if (ist !== Number(soll)) fehler.push(`${pfad}: Kachel nach ${ziel} zeigt ${soll}, das Ziel ${ist ?? 'keine erkennbaren'} Einträge`);
  }
}

async function rundgang(konto) {
  const hole = sitzung(), offen = [...START], gesehen = new Set(START), muster = new Map(), fehler = [];
  if (konto) await anmelden(hole, konto);
  let seiten = 0, unterwegs = 0;
  const gehen = async () => {
    while (offen.length || unterwegs) {
      const pfad = offen.shift();
      if (!pfad) { await new Promise(r => setTimeout(r, 20)); continue; }
      unterwegs++;
      try {
        const a = await hole(pfad), text = await a.text();
        seiten++;
        if (a.status >= 400) { fehler.push(`${a.status} ${pfad}`); continue; }
        if (!a.headers.get('content-type')?.includes('html')) continue;
        await kachelnPruefen(hole, pfad, text, fehler);
        for (const [, verweis] of text.matchAll(/<a\b[^>]*\bhref="([^"#]+)/g)) {
          const u = new URL(entmaskt(verweis), B + '/');
          if (u.origin !== new URL(B).origin || /abmelden|\.(js|css)$/.test(u.pathname)) continue;
          if (!u.pathname.startsWith(`${PFAD}/`)) { fehler.push(`${pfad}: Verweis verlässt den Pfad: ${verweis}`); continue; }
          const p = u.pathname + u.search, art = p.replace(/[0-9a-f-]{36}/g, '*').replace(/[0-9a-f]{10,}/g, '*').replace(/\d{4}-\d\d(-\d\d)?/g, '+');
          if (gesehen.has(p) || (muster.get(art) ?? 0) >= JE_MUSTER) continue;
          gesehen.add(p); muster.set(art, (muster.get(art) ?? 0) + 1); offen.push(p);
        }
      } catch (f) { fehler.push(`${pfad}: ${f.message}`); } finally { unterwegs--; }
    }
  };
  await Promise.all([1, 2, 3, 4].map(gehen));
  console.log(`${konto ?? 'Gast'}: ${seiten} Seiten, ${fehler.length ? `${fehler.length} Fehler\n  ${fehler.join('\n  ')}` : 'ohne Fehler'}`);
  return fehler.length;
}

const ergebnis = await Promise.all([...konten.split(',').filter(Boolean), null].map(rundgang));
process.exitCode = ergebnis.some(n => n > 0) ? 1 : 0;
