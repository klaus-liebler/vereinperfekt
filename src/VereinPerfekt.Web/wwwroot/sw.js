// Service Worker von VereinPerfekt (FA-401): Seiten kommen immer frisch vom Server (Rechte, aktuelle Daten) und landen nie im Cache,
// weil sich mehrere Personen ein Gerät teilen können. Ohne Netz erscheint die Offline-Seite. Alles andere lädt der Browser selbst.
const HUELLE = 'vp-huelle-v7';   // neue Nummer löscht alte Stände
const DATEIEN = ['offline.html', 'offline.css', 'favicon.svg', 'hinweise-offline.html', 'hinweise-offline.js', 'feld-offline.html', 'feld.js', 'einlass-offline.html', 'einlass.js', 'qr/leser.js', 'app.css'];
const OFFLINE = new URL('offline.html', self.registration.scope).href;
const FELD = new URL('feld/', self.registration.scope).href, FELDSEITE = new URL('feld-offline.html', self.registration.scope).href;   // Eingabe am Feld (FA-804)
const EINLASS = new URL('einlass/', self.registration.scope).href, EINLASSSEITE = new URL('einlass-offline.html', self.registration.scope).href;   // Einlass (UC-1505)
const HINWEISE = new URL('hinweise-offline.html', self.registration.scope).href;   // zeigt nur, was die Übungsleitung selbst geladen hat (FA-602)

self.addEventListener('install', (e) => {
    e.waitUntil(caches.open(HUELLE).then((c) => c.addAll(DATEIEN)).then(() => self.skipWaiting()));
});

self.addEventListener('activate', (e) => {
    e.waitUntil(caches.keys().then((namen) => Promise.all(namen.filter((n) => n.startsWith('vp-') && n !== HUELLE).map((n) => caches.delete(n))))
        .then(() => self.clients.claim()));
});

// Die Ersatzseite steht unter der Adresse der gewünschten Seite; <base> lässt ihre Verweise trotzdem auf den Ordner der Anwendung zeigen.
async function ersatz(adresse) {
    const seite = await caches.match(adresse);
    return new Response((await seite.text()).replace('<head>', `<head><base href="${self.registration.scope}" />`), {
        headers: { 'Content-Type': 'text/html; charset=utf-8', 'Content-Security-Policy': seite.headers.get('Content-Security-Policy') || "default-src 'self'" }
    });
}

self.addEventListener('fetch', (e) => {
    const url = new URL(e.request.url);
    if (url.origin !== self.location.origin) { return; }
    if (e.request.mode === 'navigate') {
        e.respondWith(fetch(e.request).catch(() => ersatz(url.href === HINWEISE ? HINWEISE : url.href.startsWith(FELD) ? FELDSEITE : url.href.startsWith(EINLASS) ? EINLASSSEITE : OFFLINE)));
    } else if (e.request.method === 'GET' && DATEIEN.some((d) => new URL(d, self.registration.scope).href === url.href)) {
        e.respondWith(fetch(e.request).catch(() => caches.match(e.request)));
    }
});

// Mitteilungen (FA-402): anzeigen und beim Antippen die passende Seite öffnen, aber nur innerhalb von VereinPerfekt.
self.addEventListener('push', (e) => {
    let daten = {};
    try { daten = e.data ? e.data.json() : {}; } catch { /* leere Mitteilung: Vorgabe unten */ }
    e.waitUntil(self.registration.showNotification(daten.titel || 'VereinPerfekt', {
        body: daten.text || '', icon: 'marke/icon-192.png', lang: 'de', data: { link: daten.link || '' }
    }));
});

self.addEventListener('notificationclick', (e) => {
    e.notification.close();
    const start = self.registration.scope;
    const ziel = new URL(((e.notification.data && e.notification.data.link) || '').replace(/^\/+/, ''), start).href;
    const adresse = ziel.startsWith(start) ? ziel : start;
    e.waitUntil(self.clients.matchAll({ type: 'window', includeUncontrolled: true }).then((fenster) => {
        const offen = fenster.find((f) => f.url === adresse);
        return offen ? offen.focus() : self.clients.openWindow(adresse);
    }));
});
