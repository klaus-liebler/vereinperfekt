// Kleine Helfer von VereinPerfekt (ohne Abhängigkeiten).
window.vereinperfekt = {
    // Text in die Zwischenablage; ohne sicheren Kontext (http) über ein markiertes Textfeld.
    kopieren: async function (text, feldId) {
        try {
            if (navigator.clipboard && window.isSecureContext) {
                await navigator.clipboard.writeText(text);
                return true;
            }
        } catch (e) { /* Rückfall unten */ }
        let feld = document.getElementById(feldId), eigenes = null;
        if (!feld) {
            feld = eigenes = document.createElement('textarea');
            feld.value = text;
            feld.readOnly = true;
            feld.className = 'unsichtbar';
            document.body.appendChild(feld);
        }
        feld.focus();
        feld.select();
        try { return document.execCommand('copy'); } catch (e) { return false; } finally { eigenes?.remove(); }
    }
};

// Menü auf dem Handy nach der Auswahl schließen; die Seite wechselt ohne Neuladen.
document.addEventListener('click', function (e) {
    const menue = e.target instanceof Element && e.target.closest('a') ? e.target.closest('#menue') : null;
    if (menue && menue.matches(':popover-open')) { menue.hidePopover(); }
});

// Drucken ohne Inline-Skript (CSP): Knöpfe mit data-drucken.
document.addEventListener('click', function (e) {
    if (e.target instanceof Element && e.target.closest('[data-drucken]')) { window.print(); }
});

// Installierbare App (FA-401): Service Worker anmelden und den Knopf „App installieren“ zeigen, sobald der Browser es anbietet.
if ('serviceWorker' in navigator) {
    navigator.serviceWorker.register(new URL('sw.js', document.baseURI)).catch(function () { /* ohne Service Worker läuft alles außer der Offline-Seite */ });
}
(function () {
    let angebot = null;
    function zeigen() {
        document.querySelectorAll('[data-installieren]').forEach(function (k) { k.hidden = angebot === null; });
    }
    window.addEventListener('beforeinstallprompt', function (e) { e.preventDefault(); angebot = e; zeigen(); });
    window.addEventListener('appinstalled', function () { angebot = null; zeigen(); });
    document.addEventListener('click', function (e) {
        if (!angebot || !(e.target instanceof Element) || !e.target.closest('[data-installieren]')) { return; }
        const a = angebot;
        angebot = null;   // der Browser erlaubt die Frage nur einmal
        a.prompt();
        zeigen();
    });
    document.addEventListener('toggle', zeigen, true);   // Seite kann inzwischen ohne Neuladen gewechselt haben
})();

// Mitteilungen aufs Handy (FA-402): Erlaubnis erfragen, Gerät beim Push-Dienst des Browsers anmelden, Formular ausfüllen und abschicken.
document.addEventListener('click', async function (e) {
    const knopf = e.target instanceof Element ? e.target.closest('[data-push-anmelden]') : null;
    if (!knopf) { return; }
    const formular = knopf.closest('form');
    const status = formular.querySelector('[data-push-status]');
    if (!('serviceWorker' in navigator) || !('PushManager' in window) || !('Notification' in window)) {
        status.textContent = 'Dieser Browser kann hier keine Mitteilungen empfangen. Auf iPhone und iPad bitte zuerst zum Home-Bildschirm hinzufügen.';
        return;
    }
    knopf.disabled = true;
    try {
        if (await Notification.requestPermission() !== 'granted') {
            status.textContent = 'Mitteilungen sind nicht erlaubt. Sie können das in den Einstellungen des Browsers für diese Seite ändern.';
            return;
        }
        status.textContent = 'Gerät wird angemeldet …';
        const sw = await Promise.race([navigator.serviceWorker.ready,
            new Promise(function (_, ablehnen) { setTimeout(function () { ablehnen(new Error('Zeitüberschreitung')); }, 10000); })]);
        const text = atob(knopf.dataset.pushAnmelden.replace(/-/g, '+').replace(/_/g, '/'));
        const wunsch = { userVisibleOnly: true, applicationServerKey: Uint8Array.from(text, function (c) { return c.charCodeAt(0); }) };
        let abo;
        try {
            abo = await sw.pushManager.subscribe(wunsch);
        } catch (fehler) {
            // Frühere Anmeldung mit einem anderen Schlüssel des Servers: abmelden und neu versuchen
            const alt = await sw.pushManager.getSubscription();
            if (!alt) { throw fehler; }
            await alt.unsubscribe();
            abo = await sw.pushManager.subscribe(wunsch);
        }
        const daten = abo.toJSON();
        formular.elements.Endpunkt.value = daten.endpoint;
        formular.elements.P256dh.value = daten.keys.p256dh;
        formular.elements.Auth.value = daten.keys.auth;
        formular.submit();
    } catch (fehler) {
        status.textContent = 'Das hat nicht geklappt (' + fehler.message + '). Bitte später noch einmal versuchen.';
    } finally {
        knopf.disabled = false;
    }
});
