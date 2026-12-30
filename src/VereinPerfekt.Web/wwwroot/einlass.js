// Einlass mit dem Handy (UC-1505), auch ohne Netz: Das Gerät kennt alle gültigen Karten als Prüfsummen. Mit Netz entscheidet der Server, damit zwei
// Eingänge dieselbe Karte nicht doppelt annehmen; ohne Netz entscheidet die Liste, und der Einlass wird mit derselben Kennung nachgesendet.
(function () {
    const seite = document.getElementById('einlass');
    if (!seite) { return; }
    const basis = location.pathname.replace(/\/+$/, ''), schluessel = 'vp-einlass:' + basis.split('/').pop();
    let sendet = false, ohneNetz = false, gesperrt = '', antwort = null, ohneSpeicher = null, zuletzt = { karte: '', zeit: 0 }, strom = null, prueft = false;

    // { liste: { name, datum, beginn, karten: [{ hash, platz, art, drin }] }, zeit, puffer: [{ id, karte, hash, erfasst, zurueck }], strittig: [Text] }
    function lesen() {
        let d = null;
        try { d = ohneSpeicher || JSON.parse(localStorage.getItem(schluessel)); } catch { /* beschädigt oder gesperrt: neu anfangen */ }
        return Object.assign({ liste: null, zeit: null, puffer: [], strittig: [] }, d);
    }
    function aendern(arbeit) {
        const d = lesen();
        arbeit(d);
        try { localStorage.setItem(schluessel, JSON.stringify(d)); ohneSpeicher = null; } catch { ohneSpeicher = d; }
        return d;
    }

    function kennung() {   // UUIDv7 wie auf dem Server
        const b = crypto.getRandomValues(new Uint8Array(16));
        let t = Date.now();
        for (let i = 5; i >= 0; i--) { b[i] = t % 256; t = Math.floor(t / 256); }
        b[6] = (b[6] & 15) | 112;
        b[8] = (b[8] & 63) | 128;
        const h = Array.from(b, function (x) { return x.toString(16).padStart(2, '0'); }).join('');
        return [h.slice(0, 8), h.slice(8, 12), h.slice(12, 16), h.slice(16, 20), h.slice(20)].join('-');
    }

    async function pruefsumme(code) {
        const h = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(code));
        return Array.from(new Uint8Array(h), function (x) { return x.toString(16).padStart(2, '0'); }).join('');
    }

    async function anfrage(pfad, inhalt, frist) {
        const abbruch = new AbortController(), uhr = setTimeout(function () { abbruch.abort(); }, frist);
        try {
            const a = await fetch(basis + pfad, inhalt
                ? { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(inhalt), credentials: 'omit', signal: abbruch.signal }
                : { credentials: 'omit', signal: abbruch.signal });
            if (!a.ok && a.status !== 422) { throw new Error('Status ' + a.status); }
            return { ok: a.ok, daten: await a.json() };
        } finally { clearTimeout(uhr); }
    }

    // ---------- Karte prüfen ----------
    async function pruefen(eingabe) {
        const karte = eingabe.toUpperCase().replace(/[^A-Z0-9]/g, '');
        if (!karte || prueft) { return; }
        if (karte === zuletzt.karte && Date.now() - zuletzt.zeit < 4000) { zuletzt.zeit = Date.now(); return; }   // dieselbe Karte liegt noch vor der Kamera
        prueft = true;
        const meldung = { id: kennung(), karte: karte, erfasst: Date.now() };
        try {
            const r = await anfrage('/karte', { id: meldung.id, karte: karte, alterSekunden: 0 }, 4000);
            ohneNetz = false;
            if (!r.ok) { gesperrt = r.daten.text; antwort = null; } else {
                antwort = { ok: r.daten.ok, text: r.daten.text + (r.daten.ergebnis === 'SchonDrin' && r.daten.um ? ' um ' + r.daten.um + ' Uhr' : ''), platz: r.daten.platz, art: r.daten.art, einlass: r.daten.ok ? meldung : null };
                if (r.daten.ok) { await abhaken(karte); }
            }
        } catch {
            ohneNetz = true;
            antwort = await ohneNetzPruefen(karte, meldung);
        }
        zuletzt = { karte: karte, zeit: Date.now() };
        prueft = false;
        if (navigator.vibrate) { navigator.vibrate(antwort && antwort.ok ? 80 : [200, 100, 200]); }
        zeigen();
    }

    async function abhaken(karte) {
        if (!crypto.subtle) { return; }
        const h = await pruefsumme(karte);
        aendern(function (d) { const k = d.liste && d.liste.karten.find(function (x) { return x.hash === h; }); if (k) { k.drin = true; } });
    }

    async function ohneNetzPruefen(karte, meldung) {
        const d = lesen();
        if (!d.liste || !crypto.subtle) { return { ok: false, text: 'Kein Netz, und auf diesem Gerät ist keine Kartenliste. Bitte Karte ansehen und von Hand entscheiden.' }; }
        const h = await pruefsumme(karte), k = d.liste.karten.find(function (x) { return x.hash === h; });
        if (!k) { return { ok: false, text: 'Ohne Netz nicht auf der Liste vom ' + uhrzeit(d.zeit) + '. Gerade erst gekauft? Dann bitte an die Kasse.' }; }
        if (k.drin) { return { ok: false, text: 'Schon eingelassen', platz: k.platz, art: k.art }; }
        aendern(function (x) { x.liste.karten.find(function (y) { return y.hash === h; }).drin = true; x.puffer.push(Object.assign({ hash: h }, meldung)); });
        return { ok: true, text: 'Gültig (ohne Netz geprüft)', platz: k.platz, art: k.art, einlass: meldung };
    }

    // Irrtümlich eingelassen: geht nur für den gerade gezeigten Einlass dieses Geräts, ohne Netz später nachgesendet.
    async function zuruecknehmen(meldung) {
        const h = crypto.subtle ? await pruefsumme(meldung.karte) : '';
        aendern(function (d) {
            const k = d.liste && d.liste.karten.find(function (x) { return x.hash === h; });
            if (k) { k.drin = false; }
            d.puffer.push({ id: meldung.id, karte: meldung.karte, hash: h, erfasst: Date.now(), zurueck: true });
        });
        zuletzt = { karte: meldung.karte, zeit: Date.now() };
        antwort = { ok: false, text: 'Einlass zurückgenommen, die Karte gilt wieder' };
        zeigen();
        abgleichen();
    }

    // Nachsenden, dann die Liste erneuern.
    async function abgleichen() {
        if (sendet) { return; }
        sendet = true;
        try {
            for (let offen; (offen = lesen().puffer[0]);) {
                const r = await anfrage(offen.zurueck ? '/zurueck' : '/karte', { id: offen.id, karte: offen.karte, alterSekunden: Math.max(0, (Date.now() - offen.erfasst) / 1000) }, 8000);
                aendern(function (d) {
                    d.puffer = d.puffer.filter(function (x) { return x.id !== offen.id || !!x.zurueck !== !!offen.zurueck; });
                    if ((!r.ok || !r.daten.ok) && !offen.zurueck) { d.strittig.push((r.daten.platz ? r.daten.platz + ': ' : '') + 'um ' + uhrzeit(offen.erfasst) + ' ohne Netz eingelassen, laut Server: ' + r.daten.text); }
                });
            }
            const r = await anfrage('/stand', null, 8000);
            gesperrt = r.ok ? '' : r.daten.text;
            aendern(function (d) {
                d.liste = r.ok ? r.daten : null;   // abgelöster Link: Liste vom Gerät nehmen
                d.zeit = Date.now();
                if (d.liste) { d.liste.karten.forEach(function (k) { const p = d.puffer.filter(function (x) { return x.hash === k.hash; }).pop(); if (p) { k.drin = !p.zurueck; } }); }   // während des Ladens eingelassen
            });
            ohneNetz = false;
        } catch { ohneNetz = true; } finally { sendet = false; }
        zeigen();
    }

    // ---------- Kamera ----------
    // Der Leser des Browsers ist schneller; Safari auf dem iPhone hat keinen, dort liest jsQR.
    async function qrLeser() {
        try {
            if (window.BarcodeDetector && (await window.BarcodeDetector.getSupportedFormats()).includes('qr_code')) {
                const leser = new window.BarcodeDetector({ formats: ['qr_code'] });
                return async function (b) { const codes = await leser.detect(b); return codes.length ? codes[0].rawValue : null; };
            }
        } catch { /* dann jsQR */ }
        return (await import('./qr/leser.js')).lesen;
    }

    async function kamera() {
        if (strom) { strom.getTracks().forEach(function (t) { t.stop(); }); strom = null; zeigen(); return; }
        try {
            strom = await navigator.mediaDevices.getUserMedia({ video: { facingMode: 'environment' } });
        } catch { antwort = { ok: false, text: 'Die Kamera ist nicht freigegeben. Bitte im Browser erlauben oder den Code eintippen.' }; zeigen(); return; }
        let lesen;
        try { lesen = await qrLeser(); } catch {
            strom.getTracks().forEach(function (t) { t.stop(); });
            strom = null;
            antwort = { ok: false, text: 'Der QR-Leser ließ sich nicht laden. Bitte einmal mit Netz öffnen oder den Code eintippen.' };
            zeigen();
            return;
        }
        zeigen();
        bild.srcObject = strom;
        await bild.play();
        const takt = async function () {
            if (!strom) { return; }
            try { const code = await lesen(bild); if (code) { await pruefen(code); } } catch { /* Bild noch nicht bereit */ }
            setTimeout(takt, 200);
        };
        takt();
    }

    // ---------- Anzeige (Texte immer mit textContent); Eingabe und Kamerabild bleiben beim Aktualisieren stehen ----------
    function neu(art, text, eltern, eigenschaften) {
        const e = document.createElement(art);
        if (text) { e.textContent = text; }
        Object.entries(eigenschaften || {}).forEach(function (x) { e.setAttribute(x[0], x[1]); });
        if (eltern) { eltern.append(e); }
        return e;
    }
    function uhrzeit(zeit) { return zeit ? new Date(zeit).toLocaleTimeString('de-DE', { hour: '2-digit', minute: '2-digit' }) + ' Uhr' : '?'; }

    seite.replaceChildren();
    const titel = neu('h1', 'Einlass', seite), stand = neu('p', '', seite, { class: 'stichtag' }), hinweise = neu('div', '', seite);
    const ergebnis = neu('div', '', seite, { role: 'status', 'aria-live': 'assertive' });
    const bild = neu('video', '', seite, { class: 'einlass-bild', playsinline: '', muted: '', hidden: '' });
    const kameraknopf = navigator.mediaDevices ? neu('button', 'Kamera einschalten', seite, { type: 'button', class: 'knopf gross' }) : null;
    if (kameraknopf) { kameraknopf.addEventListener('click', kamera); }
    const formular = neu('form', '', seite, { class: 'formular' });
    const feld = neu('input', '', neu('label', 'Code der Karte eintippen', formular), { autocapitalize: 'characters', autocomplete: 'off', spellcheck: 'false', maxlength: '20', required: '', placeholder: 'XXXX-XXXX-XXXX' });
    neu('button', 'Prüfen', formular, { type: 'submit' });
    if (!kameraknopf) { neu('p', 'Dieser Browser gibt die Kamera nicht frei. Bitte über https:// öffnen oder den Code eintippen.', formular, { class: 'fussnote' }); }
    formular.addEventListener('submit', function (e) { e.preventDefault(); zuletzt.karte = ''; pruefen(feld.value).then(function () { feld.value = ''; feld.focus(); }); });

    function zeigen() {
        const d = lesen();
        if (d.liste) {
            titel.textContent = 'Einlass: ' + d.liste.name;
            document.title = titel.textContent;
            stand.textContent = d.liste.karten.filter(function (k) { return k.drin; }).length + ' von ' + d.liste.karten.length + ' Karten eingelassen · ' + d.liste.datum + ', ' + d.liste.beginn + ' Uhr · Liste von ' + uhrzeit(d.zeit);
        } else { stand.textContent = ''; }
        hinweise.replaceChildren();
        if (gesperrt) { neu('p', gesperrt, hinweise, { class: 'hinweis', role: 'alert' }); }
        if (ohneNetz) {
            neu('p', d.liste ? 'Kein Netz. Sie können weiter einlassen' + (d.puffer.length ? '; ' + d.puffer.length + ' werden nachgesendet' : '') + '. An mehreren Eingängen kann ohne Netz eine Karte doppelt durchgehen.'
                : 'Kein Netz. Dieses Gerät war mit dem Link noch nicht verbunden; bitte einmal mit Netz öffnen.', hinweise, { class: 'hinweis', role: 'status' });
        }
        d.strittig.forEach(function (t, i) {
            const k = neu('div', '', hinweise, { class: 'hinweis', role: 'alert' });
            neu('p', t, k);
            neu('button', 'Erledigt', k, { type: 'button', class: 'leise' }).addEventListener('click', function () { aendern(function (x) { x.strittig.splice(i, 1); }); zeigen(); });
        });
        ergebnis.replaceChildren();
        if (antwort) {
            const k = neu('div', '', ergebnis, { class: 'einlass-antwort ' + (antwort.ok ? 'ja' : 'nein') });
            neu('p', (antwort.ok ? '✓ ' : '✗ ') + antwort.text, k, { class: 'einlass-gross' });
            if (antwort.platz) { neu('p', antwort.platz + (antwort.art ? ' · ' + antwort.art : ''), k); }
            if (antwort.einlass) { const m = antwort.einlass; neu('button', 'Irrtum: Einlass zurücknehmen', k, { type: 'button', class: 'leise' }).addEventListener('click', function () { zuruecknehmen(m); }); }
        }
        bild.hidden = !strom;
        if (kameraknopf) { kameraknopf.textContent = strom ? 'Kamera ausschalten' : 'Kamera einschalten'; }
        formular.hidden = !!gesperrt;
    }

    window.addEventListener('online', abgleichen);
    document.addEventListener('visibilitychange', function () { if (!document.hidden) { abgleichen(); } });
    setInterval(function () { if (!document.hidden) { abgleichen(); } }, 20000);
    zeigen();
    abgleichen();
})();
