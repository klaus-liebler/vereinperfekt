// Ergebniseingabe am Feld (UC-805, FA-804), auch ohne Netz: Jede Eingabe liegt zuerst auf dem Gerät (localStorage) und geht dann an den
// Server. Nachgesendet wird mit derselben Kennung, damit nichts doppelt zählt. Ein Endstand verschwindet nie stillschweigend: Lehnt ihn der
// Server ab, bleibt er sichtbar, bis jemand „Erledigt“ tippt.
(function () {
    const seite = document.getElementById('feld');
    if (!seite) { return; }
    const basis = location.pathname.replace(/\/+$/, ''), schluessel = 'vp-feld:' + basis.split('/').pop().toUpperCase();
    let sendet = false, ohneNetz = false, meldung = '', fehler = '', gesperrt = '', zaehler = null, ohneSpeicher = null;

    // { stand, zeit, puffer: { spielId: Meldung }, abgelehnt: [{ text, spielId }] }
    function lesen() {
        let d = null;
        try { d = ohneSpeicher || JSON.parse(localStorage.getItem(schluessel)); } catch { /* beschädigt oder gesperrt: neu anfangen */ }
        return Object.assign({ stand: null, zeit: null, puffer: {}, abgelehnt: [] }, d);
    }
    function aendern(arbeit) {
        const d = lesen();
        arbeit(d);
        try { localStorage.setItem(schluessel, JSON.stringify(d)); ohneSpeicher = null; } catch { ohneSpeicher = d; }   // Speicher voll oder gesperrt: nur bis zum Schließen
        return d;
    }

    // UUIDv7 wie auf dem Server; crypto.randomUUID gibt es ohne HTTPS nicht
    function kennung() {
        const b = crypto.getRandomValues(new Uint8Array(16));
        let t = Date.now();
        for (let i = 5; i >= 0; i--) { b[i] = t % 256; t = Math.floor(t / 256); }
        b[6] = (b[6] & 15) | 112;
        b[8] = (b[8] & 63) | 128;
        const h = Array.from(b, function (x) { return x.toString(16).padStart(2, '0'); }).join('');
        return [h.slice(0, 8), h.slice(8, 12), h.slice(12, 16), h.slice(16, 20), h.slice(20)].join('-');
    }

    function fertig(d, s) {
        return s.gespielt || (d.puffer[s.id] && d.puffer[s.id].endstand) || d.abgelehnt.some(function (a) { return a.spielId === s.id; });
    }
    function tore(d, s) {
        const p = d.puffer[s.id];
        if (p) { return [p.heim, p.gast]; }
        if (zaehler && zaehler.id === s.id) { return zaehler.tore; }   // eben gesendet, Stand vom Server noch nicht zurück
        return [s.laufendHeim || 0, s.laufendGast || 0];
    }
    function erfassen(s, heim, gast, endstand) {
        meldung = fehler = '';
        zaehler = { id: s.id, tore: [heim, gast] };
        aendern(function (d) { d.puffer[s.id] = { id: kennung(), spielId: s.id, nummer: s.nummer, heim: heim, gast: gast, endstand: endstand, erfasst: Date.now() }; });
        zeigen();
        senden();
    }

    async function anfrage(pfad, inhalt) {
        const abbruch = new AbortController(), uhr = setTimeout(function () { abbruch.abort(); }, 8000);
        try {
            const a = await fetch(basis + pfad, inhalt
                ? { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(inhalt), credentials: 'omit', signal: abbruch.signal }
                : { credentials: 'omit', signal: abbruch.signal });
            if (!a.ok && a.status !== 422) { throw new Error('Status ' + a.status); }
            return { ok: a.ok, daten: await a.json() };
        } finally { clearTimeout(uhr); }
    }

    // Eine Meldung nach der anderen; danach den Stand vom Server holen.
    async function senden() {
        if (sendet) { return; }
        sendet = true;
        try {
            for (;;) {
                const offen = Object.values(lesen().puffer).sort(function (a, b) { return a.erfasst - b.erfasst; })[0];
                if (!offen) { break; }
                const r = await anfrage('/meldung', { id: offen.id, spielId: offen.spielId, heim: offen.heim, gast: offen.gast, endstand: offen.endstand,
                    alterSekunden: Math.max(0, (Date.now() - offen.erfasst) / 1000) });
                aendern(function (d) {
                    const jetzt = d.puffer[offen.spielId];
                    if (jetzt && jetzt.id === offen.id) { delete d.puffer[offen.spielId]; }   // inzwischen weitergezählt: neue Meldung bleibt
                    if (!r.ok && offen.endstand) {
                        d.abgelehnt.push({ spielId: offen.spielId, text: 'Spiel ' + offen.nummer + ', Endstand ' + offen.heim + ':' + offen.gast + ' nicht angenommen: ' + r.daten.text });
                    }
                });
                if (r.ok && r.daten.text) { meldung = r.daten.text; }
                if (!r.ok && !offen.endstand) { fehler = r.daten.text; }
            }
            const r = await anfrage('/stand');
            gesperrt = r.ok ? '' : r.daten.text;
            if (r.ok) { aendern(function (d) { d.stand = r.daten; d.zeit = Date.now(); }); if (!Object.keys(lesen().puffer).length) { zaehler = null; } }
            ohneNetz = false;
        } catch { ohneNetz = true; } finally { sendet = false; }
        zeigen();
        if (!ohneNetz && Object.keys(lesen().puffer).length) { senden(); }   // während des Ladens eingegeben
    }

    // ---------- Anzeige (Texte immer mit textContent) ----------
    function neu(art, text, eltern, eigenschaften) {
        const e = document.createElement(art);
        if (text) { e.textContent = text; }
        Object.entries(eigenschaften || {}).forEach(function (x) { e.setAttribute(x[0], x[1]); });
        if (eltern) { eltern.append(e); }
        return e;
    }
    function knopf(text, eltern, id, aktion, eigenschaften) {
        const k = neu('button', text, eltern, Object.assign({ type: 'button', id: id }, eigenschaften));
        k.addEventListener('click', aktion);
        return k;
    }
    function zaehlerZeigen(eltern, name, kuerzel, wert, setzen) {
        const z = neu('div', '', eltern, { class: 'zaehler', role: 'group', 'aria-label': 'Tore ' + name });
        neu('span', name, z, { class: 'zaehler-name' });
        knopf('−', z, kuerzel + '-weniger', function () { setzen(wert - 1); }, { 'aria-label': 'Ein Tor weniger für ' + name }).disabled = wert === 0;
        neu('output', String(wert), z, { 'aria-live': 'polite' });
        knopf('+', z, kuerzel + '-mehr', function () { setzen(Math.min(999, wert + 1)); }, { 'aria-label': 'Ein Tor mehr für ' + name });
    }

    function zeigen() {
        const d = lesen(), fokus = document.activeElement && document.activeElement.id, offenes = seite.querySelector('details[open]');
        const neuerInhalt = document.createDocumentFragment();
        const wartend = Object.values(d.puffer).filter(function (p) { return p.endstand; });
        neu('h1', d.stand ? 'Feld ' + d.stand.feld : 'Feld-Link', neuerInhalt);
        if (d.stand) { neu('p', d.stand.turnier, neuerInhalt, { class: 'stichtag' }); document.title = 'Feld ' + d.stand.feld + ' – ' + d.stand.turnier; }
        if (ohneNetz) {
            neu('p', (d.stand ? 'Kein Netz. Sie können weiter eintragen; gesendet wird, sobald wieder Verbindung besteht.' : 'Kein Netz. Dieses Gerät war mit dem Link noch nicht verbunden; bitte einmal mit Netz öffnen.')
                + (wartend.length ? ' Es warten Endstände von Spiel ' + wartend.map(function (p) { return p.nummer; }).join(', ') + '. Bitte die Seite offen lassen oder später wieder öffnen.' : ''), neuerInhalt, { class: 'hinweis', role: 'status' });
        }
        if (gesperrt) { neu('p', gesperrt, neuerInhalt, { class: 'hinweis', role: 'alert' }); }
        if (fehler) { neu('p', fehler, neuerInhalt, { class: 'hinweis', role: 'alert' }); }
        if (meldung) { neu('p', meldung, neuerInhalt, { role: 'status' }); }
        d.abgelehnt.forEach(function (a, i) {
            const k = neu('div', '', neuerInhalt, { class: 'hinweis', role: 'alert' });
            neu('p', a.text + ' Bitte der Turnierleitung sagen.', k);
            knopf('Erledigt', k, 'erledigt-' + i, function () { aendern(function (x) { x.abgelehnt.splice(i, 1); }); zeigen(); }, { class: 'leise' });
        });
        if (d.stand && !gesperrt) {
            const s = d.stand.spiele.find(function (x) { return !fertig(d, x); });
            if (!s) {
                neu('p', 'Auf diesem Feld ist kein Spiel mehr offen. Danke!', neuerInhalt, { class: 'leer' });
            } else {
                const a = neu('section', '', neuerInhalt, { class: 'feld-aktuell', 'aria-labelledby': 'aktuell' });
                neu('h2', 'Spiel ' + s.nummer + ' · ' + s.beginn + ' · ' + s.runde, a, { id: 'aktuell' });
                if (!s.besetzt) {
                    neu('p', s.heimText + ' – ' + s.gastText, a);
                    neu('p', 'Die Paarung steht noch nicht fest; die Seite aktualisiert sich von selbst' + (ohneNetz ? ', sobald wieder Netz da ist.' : '.'), a, { class: 'hinweis' });
                } else {
                    const t = tore(d, s), e = neu('div', '', a, { class: 'feld-eingabe' });
                    zaehlerZeigen(e, s.heimText, 'heim', t[0], function (w) { erfassen(s, w, tore(lesen(), s)[1], false); });
                    zaehlerZeigen(e, s.gastText, 'gast', t[1], function (w) { erfassen(s, tore(lesen(), s)[0], w, false); });
                    neu('p', 'Jedes Tor erscheint als Zwischenstand in der Live-Ansicht. Zählt erst nach „Endstand melden“.', a, { class: 'stichtag' });
                    const unentschieden = s.brauchtSieger && t[0] === t[1];
                    knopf('Endstand ' + t[0] + ':' + t[1] + ' melden', a, 'endstand', function () { erfassen(s, t[0], t[1], true); }, { class: 'knopf gross' }).disabled = unentschieden;
                    if (unentschieden) { neu('p', 'Im K.o.-Spiel braucht es einen Sieger: bitte den Stand nach Verlängerung bzw. Elfmeterschießen eintragen.', a, { class: 'fussnote' }); }
                }
            }
            const gemeldet = d.stand.spiele.filter(function (x) { return x.gespielt || (d.puffer[x.id] && d.puffer[x.id].endstand); });
            if (gemeldet.length) {
                const k = neu('details', '', neuerInhalt), liste = (neu('summary', 'Gemeldete Spiele auf Feld ' + d.stand.feld, k), neu('ul', '', k, { class: 'feld-gespielt' }));
                k.open = !!offenes;
                gemeldet.forEach(function (x) {
                    const p = d.puffer[x.id];
                    neu('li', 'Spiel ' + x.nummer + ': ' + x.heimText + ' – ' + x.gastText + ' ' + (p ? p.heim + ':' + p.gast + ' (wird noch gesendet)' : x.toreHeim + ':' + x.toreGast + (x.korrigiert ? ' (korrigiert)' : '')), liste);
                });
                neu('p', 'Stimmt ein Ergebnis nicht, bitte die Turnierleitung ansprechen: Korrekturen nimmt sie mit Grund vor.', k);
            }
            neu('p', 'Stand ' + new Date(d.zeit).toLocaleTimeString('de-DE') + ' · aktualisiert sich von selbst', neuerInhalt, { class: 'stichtag' });
        }
        seite.replaceChildren(neuerInhalt);
        const wieder = fokus && document.getElementById(fokus);
        if (wieder) { wieder.focus(); }
    }

    window.addEventListener('online', senden);
    document.addEventListener('visibilitychange', function () { if (!document.hidden) { senden(); } });
    setInterval(function () { if (!document.hidden) { senden(); } }, 10000);
    zeigen();
    senden();
})();
