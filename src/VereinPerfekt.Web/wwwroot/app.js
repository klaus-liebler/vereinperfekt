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
