// Alles-Suche im Kopf (Q-05): Feld als Combobox nach WAI-ARIA, Treffer nach Art gruppiert. Der Kopf wird beim Seitenwechsel ohne Neuladen
// neu aufgebaut, deshalb hängen alle Ereignisse am Dokument. Treffer entstehen nur als Text, nie als HTML.
(function () {
    'use strict';
    const WARTEN = 250, MINDESTENS = 2;
    let uhr = 0, lauf = null, gewaehlt = -1, sofort = false;

    const feld = () => document.getElementById('allessuche');
    const liste = () => document.getElementById('allessuche-liste');
    const zeilen = () => Array.from(liste().querySelectorAll('[role=option]'));

    function element(art, klasse, text) {
        const e = document.createElement(art);
        if (klasse) { e.className = klasse; }
        if (text) { e.textContent = text; }
        return e;
    }

    function melden(text) { document.getElementById('allessuche-stand').textContent = text; }

    function schliessen() {
        clearTimeout(uhr);
        if (lauf) { lauf.abort(); lauf = null; }
        gewaehlt = -1;
        sofort = false;
        const f = feld();
        if (!f) { return; }
        liste().hidden = true;
        liste().replaceChildren();
        f.setAttribute('aria-expanded', 'false');
        f.removeAttribute('aria-activedescendant');
        melden('');
    }

    function waehlen(nummer) {
        const alle = zeilen();
        if (alle.length === 0) { return; }
        gewaehlt = (nummer + alle.length) % alle.length;
        alle.forEach((z, i) => z.setAttribute('aria-selected', i === gewaehlt ? 'true' : 'false'));
        alle[gewaehlt].scrollIntoView({ block: 'nearest' });
        feld().setAttribute('aria-activedescendant', alle[gewaehlt].id);
    }

    function zeigen(gruppen, einzeln) {
        const l = liste();
        l.replaceChildren();
        gewaehlt = -1;
        feld().removeAttribute('aria-activedescendant');
        let nr = 0, gesamt = 0;
        gruppen.forEach((g, i) => {
            gesamt += g.anzahl;
            const gruppe = element('div');
            gruppe.setAttribute('role', 'group');
            gruppe.setAttribute('aria-labelledby', 'allessuche-g' + i);
            const titel = element('div', 'allessuche-gruppe', g.name);
            titel.id = 'allessuche-g' + i;
            gruppe.append(titel);
            g.treffer.forEach((t) => {
                const a = element('a');
                a.href = t.ziel;
                a.append(element('span', '', t.titel));
                if (t.zusatz) { a.append(element('small', '', t.zusatz)); }
                einreihen(a, gruppe);
            });
            if (g.anzahl > g.treffer.length && !einzeln) {
                const mehr = element('button', 'allessuche-mehr', 'Alle ' + g.anzahl + ' Treffer unter „' + g.name + '“');
                mehr.type = 'button';
                mehr.dataset.art = g.art;
                einreihen(mehr, gruppe);
            }
            l.append(gruppe);
        });
        function einreihen(e, gruppe) {
            e.id = 'allessuche-t' + nr++;
            e.tabIndex = -1;
            e.setAttribute('role', 'option');
            e.setAttribute('aria-selected', 'false');
            gruppe.append(e);
        }
        if (gesamt === 0) { hinweis('Nichts gefunden. Gesucht wird nur, was Sie lesen dürfen.'); } else { melden(gesamt + (gesamt === 1 ? ' Treffer' : ' Treffer, mit den Pfeiltasten auswählen')); }
        oeffnen();
    }

    function hinweis(text) {
        liste().replaceChildren(element('p', 'allessuche-hinweis', text));
        melden(text);
        oeffnen();
    }

    function oeffnen() {
        liste().hidden = false;
        liste().scrollTop = 0;
        feld().setAttribute('aria-expanded', 'true');
    }

    async function suchen(art) {
        const text = feld().value.trim();
        if (lauf) { lauf.abort(); }
        if (text.length < MINDESTENS) { schliessen(); return; }
        const meiner = lauf = new AbortController();
        try {
            const r = await fetch(new URL('suche/treffer', document.baseURI), {
                method: 'POST', headers: { 'Content-Type': 'application/json' }, signal: meiner.signal, redirect: 'manual',
                body: JSON.stringify(art === undefined ? { text: text } : { text: text, art: art })
            });
            if (lauf !== meiner || !feld()) { return; }
            if (!r.ok) {
                hinweis(r.type === 'opaqueredirect' || r.status === 401 ? 'Bitte neu anmelden.' : 'Die Suche antwortet gerade nicht. Bitte gleich noch einmal versuchen.');
                return;
            }
            const gruppen = await r.json();
            if (lauf !== meiner || !feld()) { return; }
            lauf = null;
            zeigen(gruppen, art !== undefined);
            if (sofort) { sofort = false; const z = zeilen(); if (z.length > 0) { z[0].click(); } }
        } catch (e) {
            if (e.name !== 'AbortError' && feld()) { hinweis('Keine Verbindung.'); }
        } finally {
            if (lauf === meiner) { lauf = null; }
        }
    }

    document.addEventListener('input', function (e) {
        if (e.target !== feld()) { return; }
        clearTimeout(uhr);
        sofort = false;
        uhr = setTimeout(() => { uhr = 0; suchen(); }, WARTEN);
    });

    document.addEventListener('keydown', function (e) {
        if (!e.target || e.target !== feld() || e.isComposing) { return; }
        const offen = !liste().hidden;
        if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
            e.preventDefault();
            if (!offen) { suchen(); return; }
            waehlen(e.key === 'ArrowDown' ? gewaehlt + 1 : (gewaehlt < 0 ? -1 : gewaehlt - 1));
        } else if (e.key === 'Enter') {
            e.preventDefault();
            const z = zeilen();
            if (uhr || lauf) { clearTimeout(uhr); uhr = 0; sofort = true; suchen(); }   // schneller getippt als gesucht
            else if (z.length > 0) { z[Math.max(0, gewaehlt)].click(); }
        } else if (e.key === 'Escape') {
            if (offen) { schliessen(); } else { e.target.value = ''; }
        } else if (e.key === 'Tab') {
            schliessen();
        }
    });

    document.addEventListener('click', function (e) {
        const f = feld();
        if (!f || !(e.target instanceof Element)) { return; }
        const zeile = e.target.closest('#allessuche-liste [role=option]');
        if (zeile && zeile.dataset.art !== undefined) { f.focus(); suchen(Number(zeile.dataset.art)); return; }
        if (zeile) { f.value = ''; f.blur(); setTimeout(schliessen); return; }   // erst nach dem Wechsel der Seite aufräumen
        if (!e.target.closest('.allessuche')) { schliessen(); }
    });

    document.addEventListener('focusin', function (e) { if (e.target === feld() && liste().hidden && e.target.value.trim().length >= MINDESTENS) { suchen(); } });
})();
