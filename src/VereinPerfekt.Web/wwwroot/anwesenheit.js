// Anwesenheit ohne Netz (UC-703, FA-729): Die Leitung nimmt die Liste eines Termins aufs Gerät mit oder speichert, während das Netz fehlt. Die Eingabe
// bleibt im localStorage, bis der Server sie angenommen hat oder jemand sie verwirft. Gelöscht wird nach Ablauf, beim Abmelden und sobald eine andere Person angemeldet ist.
(function () {
    const basis = new URL('./', document.baseURI), schluessel = 'vp-anwesenheit:' + basis.pathname;   // mehrere Vereine unter einem Hostnamen
    const ZUSTAENDE = { Anwesend: 'da', Entschuldigt: 'entschuldigt', Fehlt: 'fehlt' };
    const ROLLEN = { Teilnehmend: 'Gruppe', Begleitung: 'Begleitpersonen', Leitung: 'Leitung' };

    // { Terminschlüssel: { paket, eintraege: { Person: { stand, minuten } } | undefined, problem } }
    function lesen() {
        let d = {};
        try { d = JSON.parse(localStorage.getItem(schluessel)) || {}; } catch { /* beschädigt oder gesperrt: nichts mitgenommen */ }
        let weg = false;
        Object.keys(d).forEach(function (k) { if (new Date(d[k].paket.bis) <= new Date()) { delete d[k]; weg = true; } });
        if (weg) { schreiben(d); }
        return d;
    }
    function schreiben(d) {
        try {
            if (Object.keys(d).length) { localStorage.setItem(schluessel, JSON.stringify(d)); } else { localStorage.removeItem(schluessel); }
            return true;
        } catch { return false; }
    }
    function aendern(arbeit) { const d = lesen(); arbeit(d); return schreiben(d); }
    const offen = function (d) { return Object.values(d).filter(function (t) { return t.eintraege; }); };

    function neu(art, text, eltern, eigenschaften) {
        const e = document.createElement(art);
        if (text) { e.textContent = text; }   // nie als HTML
        Object.entries(eigenschaften || {}).forEach(function (x) { e.setAttribute(x[0], x[1]); });
        if (eltern) { eltern.append(e); }
        return e;
    }

    // ---------- Seite ohne Netz ----------
    function zeigen(ziel, gespeichert) {
        const d = lesen(), termine = Object.values(d).sort(function (a, b) { return a.paket.beginn < b.paket.beginn ? -1 : 1; });
        ziel.replaceChildren();
        if (!termine.length) { neu('p', 'Auf diesem Gerät liegt keine Anwesenheitsliste. Mitnehmen geht mit Netz auf der Seite des Termins.', ziel); return; }
        termine.forEach(function (t) {
            const p = t.paket, abschnitt = neu('section', '', ziel, { class: 'flaeche' });
            neu('h2', p.titel, abschnitt);
            if (t.eintraege) { neu('p', 'Auf diesem Gerät gespeichert, noch nicht gesendet. Das geschieht von selbst, sobald Sie VereinPerfekt mit Netz öffnen.', abschnitt, { class: 'hinweis', role: gespeichert === p.schluessel ? 'status' : 'note' }); }
            const formular = neu('form', '', abschnitt, { class: 'formular' });
            Object.keys(ROLLEN).forEach(function (rolle) {
                const personen = p.personen.filter(function (x) { return x.rolle === rolle; });
                if (!personen.length) { return; }
                const feld = neu('fieldset', '', formular);
                neu('legend', ROLLEN[rolle], feld);
                personen.forEach(function (x) {
                    const e = t.eintraege && t.eintraege[x.id], zeile = neu('div', '', feld, { class: 'terminantwort' }), wahl = 'stand-' + x.id;
                    neu('label', x.name + (x.zusatz ? ' (' + x.zusatz + ')' : ''), zeile, { for: wahl });
                    const auswahl = neu('select', '', zeile, { id: wahl, name: 'Stand[' + x.id + ']' }), stand = e ? e.stand : x.gespeichert || x.vorschlag || '';
                    if (!x.gespeichert && !x.vorschlag) { neu('option', 'nicht eintragen', auswahl, { value: '' }); }
                    Object.keys(ZUSTAENDE).forEach(function (s) { neu('option', ZUSTAENDE[s], auswahl, { value: s }); });
                    auswahl.value = stand;
                    if (rolle === 'Leitung') {
                        const minuten = neu('label', 'Minuten ', zeile);
                        neu('input', '', minuten, { type: 'number', name: 'Minuten[' + x.id + ']', min: '1', max: '1440', inputmode: 'numeric' }).value = (e && e.minuten) || x.minuten || '';
                    }
                });
            });
            const heute = new Date(), tag = p.beginn.slice(0, 10), noch = [heute.getFullYear(), heute.getMonth() + 1, heute.getDate()].map(function (n) { return String(n).padStart(2, '0'); }).join('-') < tag;
            if (noch) { neu('p', 'Eintragen geht ab dem Tag des Termins.', formular, { class: 'fussnote' }); }
            else { neu('button', 'Auf diesem Gerät speichern', formular, { type: 'submit', class: 'knopf' }); }
            formular.addEventListener('submit', function (e) {
                e.preventDefault();
                merken(p, formular);
                zeigen(ziel, p.schluessel);
                const s = ziel.querySelector('[role=status]');
                if (s) { s.scrollIntoView({ block: 'center' }); }
            });
            const mitNetz = neu('p', '', abschnitt);
            neu('a', 'Termin öffnen (mit Netz)', mitNetz, { href: 'regeltermin/termin/' + p.schluessel });
        });
    }

    function merken(paket, formular) {
        const eintraege = {};
        new FormData(formular).forEach(function (wert, name) {
            const m = /^(Stand|Minuten)\[([0-9a-f-]+)\]$/i.exec(name);
            if (m) { const e = eintraege[m[2]] = eintraege[m[2]] || {}; e[m[1].toLowerCase()] = wert; }
        });
        return aendern(function (d) { d[paket.schluessel] = { paket: paket, eintraege: eintraege }; });
    }

    // ---------- Seiten mit Netz ----------
    function melden(text, knoepfe) {
        const ort = document.querySelector('main') || document.body;
        document.querySelectorAll('[data-anwesenheit-meldung]').forEach(function (x) { x.remove(); });
        if (!text) { return; }
        const kasten = neu('div', '', null, { class: 'hinweis', role: 'status', 'data-anwesenheit-meldung': '' });
        neu('p', text, kasten);
        const reihe = neu('p', '', kasten, { class: 'knopfreihe' });
        (knoepfe || []).forEach(function (k) { neu('button', k[0], reihe, { type: 'button', class: 'leise' }).addEventListener('click', k[1]); });
        ort.prepend(kasten);
    }

    async function schicken(t, trotzdem) {
        const marke = document.querySelector('form[data-angemeldet] input[name="__RequestVerificationToken"]');
        if (!marke) { return; }
        const inhalt = new FormData();
        inhalt.append('__RequestVerificationToken', marke.value);
        inhalt.append('eintraege', JSON.stringify(t.paket.personen.filter(function (p) { return t.eintraege[p.id]; }).map(function (p) {
            const e = t.eintraege[p.id];
            return { personId: p.id, stand: e.stand || null, minuten: e.minuten ? Number(e.minuten) : null, bekannt: p.gespeichert || null };
        })));
        if (trotzdem) { inhalt.append('trotzdem', 'true'); }
        const k = t.paket.schluessel, abschicken = JSON.stringify(t.eintraege);
        let a, antwort;
        try {
            a = await fetch(new URL('regeltermin/termin/' + k + '/nachtragen', basis), { method: 'POST', body: inhalt, redirect: 'error', signal: AbortSignal.timeout(15000) });
            antwort = await a.json();
        } catch { return; }   // kein Netz: beim nächsten Mal
        if (a.ok) {
            aendern(function (d) { if (d[k] && JSON.stringify(d[k].eintraege) === abschicken) { delete d[k]; } });
            melden(t.paket.titel + ', ohne Netz erfasst: ' + antwort.text, location.pathname.endsWith('/regeltermin/termin/' + k) ? [['Seite neu laden', function () { location.reload(); }]] : []);
            return;
        }
        const knoepfe = [['Eingabe verwerfen', function () { if (confirm('Die ohne Netz erfasste Anwesenheit löschen?')) { aendern(function (d) { delete d[k]; }); melden(); } }]];
        if (a.status === 409) { knoepfe.unshift(['Meine Eingabe übernehmen', function () { schicken(t, true); }]); }
        melden(t.paket.titel + ', ohne Netz erfasst, noch nicht gespeichert: ' + antwort.text, knoepfe);
    }

    let laeuft = false;
    async function abgleichen() {
        const ich = document.querySelector('form[data-angemeldet]');
        if (!ich || laeuft) { return; }
        laeuft = true;
        try {
            const d = lesen();
            Object.keys(d).forEach(function (k) { if (d[k].paket.fuerPersonId !== ich.dataset.angemeldet) { delete d[k]; } });   // gehört einer anderen Person
            schreiben(d);
            for (const t of offen(d)) { await schicken(t); }
        } finally { laeuft = false; }
    }

    document.addEventListener('click', async function (e) {
        const knopf = e.target instanceof Element ? e.target.closest('[data-anwesenheit-mitnehmen]') : null;
        if (!knopf) { return; }
        const formular = knopf.closest('form'), status = formular.querySelector('[data-anwesenheit-status]');
        knopf.disabled = true;
        status.textContent = 'Wird geladen …';
        try {
            const antwort = await fetch(formular.action, { method: 'POST', body: new FormData(formular), redirect: 'error' }), paket = await antwort.json();
            if (!antwort.ok) { throw new Error(paket.text); }
            if (!aendern(function (d) { d[paket.schluessel] = { paket: paket, eintraege: d[paket.schluessel] && d[paket.schluessel].eintraege }; })) { throw new Error('Speicher gesperrt oder voll'); }
            status.textContent = 'Liegt auf diesem Gerät bis ' + new Date(paket.bis).toLocaleDateString('de-DE') + '. Ohne Netz einfach diese Seite öffnen.';
        } catch (fehler) {
            status.textContent = 'Das hat nicht geklappt (' + fehler.message + ').';
        } finally { knopf.disabled = false; }
    });

    // Vor dem Absenden kurz prüfen, ob der Server da ist; sonst bleibt die Eingabe auf dem Gerät
    document.addEventListener('submit', async function (e) {
        const formular = e.target;
        if (!(formular instanceof HTMLFormElement)) { return; }
        if (formular.matches('form[data-angemeldet]')) {
            const d = lesen();
            if (offen(d).length && !confirm('Eine ohne Netz erfasste Anwesenheit ist noch nicht gesendet und geht beim Abmelden verloren. Trotzdem abmelden?')) { e.preventDefault(); e.stopImmediatePropagation(); return; }
            schreiben({});
        } else if (formular.dataset.anwesenheitPaket) {
            e.preventDefault();
            e.stopImmediatePropagation();
            const paket = JSON.parse(formular.dataset.anwesenheitPaket);
            try {
                await fetch(new URL('favicon.svg?' + Date.now(), basis), { method: 'HEAD', cache: 'no-store', signal: AbortSignal.timeout(5000) });
            } catch {
                melden(merken(paket, formular) ? 'Kein Netz. Die Anwesenheit ist auf diesem Gerät gespeichert und wird gesendet, sobald Sie VereinPerfekt wieder mit Netz öffnen.'
                    : 'Kein Netz, und dieses Gerät erlaubt kein Speichern. Bitte die Seite offen lassen und später noch einmal speichern.');
                window.scrollTo(0, 0);
                return;
            }
            aendern(function (d) { delete d[paket.schluessel]; });
            HTMLFormElement.prototype.submit.call(formular);
        }
    }, true);

    const ziel = document.getElementById('anwesenheit-offline');
    if (ziel) { zeigen(ziel); return; }
    abgleichen();
    window.addEventListener('online', abgleichen);
    document.addEventListener('visibilitychange', function () { if (!document.hidden) { abgleichen(); } });
})();
