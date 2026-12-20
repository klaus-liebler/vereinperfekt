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
        const feld = document.getElementById(feldId);
        if (!feld) { return false; }
        feld.focus();
        feld.select();
        try { return document.execCommand('copy'); } catch (e) { return false; }
    }
};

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
