// Notfallkontakte und Hinweise für einen Termin ohne Netz (FA-504, FA-602). Nur was die Übungsleitung selbst lädt, liegt in der IndexedDB
// dieses Geräts; gelöscht wird nach der gewählten Zeit, beim Abmelden und sobald eine andere Person angemeldet ist.
(function () {
    // Mehrere Vereine unter einem Hostnamen teilen sich die IndexedDB: je Verein ein eigener Eintrag, erkannt am Pfad der Anwendung
    const schluessel = function () { return 'gruppe:' + new URL('./', document.baseURI).pathname; };
    function speicher(art, arbeit) {
        return new Promise(function (fertig, fehler) {
            const anfrage = indexedDB.open('vp-hinweise', 1);
            anfrage.onupgradeneeded = function () { anfrage.result.createObjectStore('paket'); };
            anfrage.onerror = function () { fehler(anfrage.error); };
            anfrage.onsuccess = function () {
                const db = anfrage.result, gang = db.transaction('paket', art), ergebnis = arbeit(gang.objectStore('paket'));
                gang.oncomplete = function () { db.close(); fertig(ergebnis && ergebnis.result); };
                gang.onabort = gang.onerror = function () { db.close(); fehler(gang.error); };
            };
        });
    }
    const loeschen = function () { return speicher('readwrite', function (s) { s.delete('gruppe'); return s.delete(schluessel()); }); };   // 'gruppe': Eintrag aus der Zeit vor der Trennung
    const lesen = async function () {
        const paket = await speicher('readonly', function (s) { return s.get(schluessel()); });
        if (paket && new Date(paket.bis) <= new Date()) { await loeschen(); return undefined; }
        return paket;
    };

    async function aufraeumen() {
        const paket = await lesen();   // löscht Abgelaufenes
        if (!paket) { await speicher('readwrite', function (s) { return s.delete('gruppe'); }); return; }
        const ich = document.querySelector('form[data-angemeldet]');
        const abgemeldet = document.querySelector('a.sitzung[href="anmelden"]') || location.href.startsWith(new URL('anmelden', document.baseURI).href);
        if (abgemeldet || (ich && ich.dataset.angemeldet !== paket.fuerPersonId)) { await loeschen(); }
    }

    document.addEventListener('submit', function (e) {
        if (e.target instanceof Element && e.target.matches('form[data-angemeldet]')) { loeschen().catch(function () { }); }
    }, true);

    document.addEventListener('click', async function (e) {
        const knopf = e.target instanceof Element ? e.target.closest('[data-hinweise-knopf]') : null;
        if (!knopf) { return; }
        const formular = knopf.closest('form'), status = formular.querySelector('[data-hinweise-status]');
        knopf.disabled = true;
        status.textContent = 'Wird geladen …';
        try {
            const antwort = await fetch(formular.action, { method: 'POST', body: new FormData(formular), redirect: 'error' });
            const paket = await antwort.json();
            if (!antwort.ok) { throw new Error(paket.text); }
            await speicher('readwrite', function (s) { return s.put(paket, schluessel()); });
            status.textContent = 'Geladen. Auf diesem Gerät bis ' + zeitpunkt(paket.bis) + ' Uhr, auch ohne Netz.';
        } catch (fehler) {
            status.textContent = 'Das hat nicht geklappt (' + fehler.message + ').';
        } finally {
            knopf.disabled = false;
        }
    });

    function zeitpunkt(bis) { return new Date(bis).toLocaleString('de-DE', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' }); }

    function neu(art, text, eltern) {
        const e = document.createElement(art);
        if (text) { e.textContent = text; }   // nie als HTML
        eltern.append(e);
        return e;
    }

    async function zeigen(ziel) {
        const paket = await lesen();
        ziel.replaceChildren();
        if (!paket) { neu('p', 'Auf diesem Gerät ist nichts geladen, oder die Zeit ist abgelaufen.', ziel); return; }
        neu('p', paket.gruppe + ', auf diesem Gerät bis ' + zeitpunkt(paket.bis) + ' Uhr.', ziel);
        paket.personen.forEach(function (p) {
            const kasten = neu('details', '', ziel);
            neu('summary', p.name, kasten);
            p.angaben.forEach(function (a) { neu('p', a.art + ': ' + a.text, kasten); });
            p.plaene.forEach(function (d) {
                const bytes = Uint8Array.from(atob(d.inhalt), function (c) { return c.charCodeAt(0); });
                const link = neu('a', d.bezeichnung + ' öffnen', neu('p', '', kasten));
                link.href = URL.createObjectURL(new Blob([bytes], { type: d.typ }));
                link.target = '_blank';
            });
            if (!p.kontakte.length) { neu('p', 'Keine Kontakte hinterlegt.', kasten); }
            p.kontakte.forEach(function (k) {
                neu('h2', k.name + ' (' + k.bezug + ')', kasten);
                if (k.sperren.length) { neu('p', 'Achtung: ' + k.sperren.join(', ') + (k.ohneNummer ? '. Nicht anrufen, keine Auskunft geben.' : ''), kasten).className = 'achtung'; }
                if (!k.nummern.length && !k.ohneNummer) { neu('p', 'Keine Telefonnummer hinterlegt.', kasten); }
                k.nummern.forEach(function (n) { neu('a', n, neu('p', '', kasten)).href = 'tel:' + n.replace(/[^0-9+]/g, ''); });
            });
        });
    }

    const ziel = document.getElementById('hinweise-offline');
    if (ziel) {
        const nichts = function () { ziel.textContent = 'Die geladenen Hinweise lassen sich nicht lesen.'; };
        zeigen(ziel).catch(nichts);
        setInterval(function () { lesen().then(function (p) { if (!p) { return zeigen(ziel); } }).catch(nichts); }, 60000);   // offene Seite nach Ablauf leeren
    } else {
        aufraeumen().catch(function () { /* ohne IndexedDB gibt es auch nichts Geladenes */ });
    }
})();
