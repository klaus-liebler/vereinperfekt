// Kamera mit QR-Leser für den Einlass und die Startunterlagen. Der Leser des Browsers ist schneller; Safari auf dem iPhone hat keinen, dort liest jsQR.
async function leserWaehlen() {
    try {
        if (window.BarcodeDetector && (await window.BarcodeDetector.getSupportedFormats()).includes('qr_code')) {
            const leser = new window.BarcodeDetector({ formats: ['qr_code'] });
            return async (b) => { const codes = await leser.detect(b); return codes.length ? codes[0].rawValue : null; };
        }
    } catch { /* dann jsQR */ }
    return (await import('./qr/leser.js')).lesen;
}

export function vorhanden() { return !!navigator.mediaDevices; }

// Startet die Kamera im <video>-Element und meldet jeden gelesenen Code. Liefert eine Funktion zum Ausschalten; wirft einen Fehler mit Text für die Anzeige.
export async function starten(bild, gelesen) {
    let strom;
    try { strom = await navigator.mediaDevices.getUserMedia({ video: { facingMode: 'environment' } }); } catch { throw new Error('Die Kamera ist nicht freigegeben. Bitte im Browser erlauben oder den Code eintippen.'); }
    const aus = () => { strom?.getTracks().forEach((t) => t.stop()); strom = null; };
    let lesen;
    try { lesen = await leserWaehlen(); } catch { aus(); throw new Error('Der QR-Leser ließ sich nicht laden. Bitte einmal mit Netz öffnen oder den Code eintippen.'); }
    const takt = async () => {
        if (!strom) { return; }
        try { const code = await lesen(bild); if (code && strom) { await gelesen(code); } } catch { /* Bild noch nicht bereit */ }
        setTimeout(takt, 200);
    };
    bild.srcObject = strom;
    bild.play().then(takt, aus);
    return aus;
}

// Für Blazor: meldet jeden Code nur einmal, solange er vor der Kamera liegt.
export async function verbinden(bild, seite) {
    let zuletzt = { code: '', zeit: 0 };
    try {
        const aus = await starten(bild, async (code) => {
            const neu = code !== zuletzt.code || Date.now() - zuletzt.zeit > 4000;
            zuletzt = { code, zeit: Date.now() };
            if (neu) { await seite.invokeMethodAsync('GelesenAsync', code); }
        });
        return { aus, fehler: () => null };
    } catch (f) { return { aus: () => { }, fehler: () => f.message }; }
}
