import jsQR from "jsqr";

// QR-Codes aus dem Kamerabild für Browser ohne BarcodeDetector, vor allem Safari auf dem iPhone (UC-1505). Nur der Einlass lädt das, erst mit der Kamera.

const flaeche = document.createElement("canvas"), stift = flaeche.getContext("2d", { willReadFrequently: true })!;

/** Liest den QR-Code im mittleren Quadrat des Bildes; verkleinert, damit auch ältere Handys mitkommen. */
export function lesen(bild: HTMLVideoElement): string | null {
	const kante = Math.min(bild.videoWidth, bild.videoHeight);
	if (kante === 0) return null;
	const ziel = flaeche.width = flaeche.height = Math.min(kante, 640);
	stift.drawImage(bild, (bild.videoWidth - kante) / 2, (bild.videoHeight - kante) / 2, kante, kante, 0, 0, ziel, ziel);
	return jsQR(stift.getImageData(0, 0, ziel, ziel).data, ziel, ziel, { inversionAttempts: "dontInvert" })?.data || null;
}
