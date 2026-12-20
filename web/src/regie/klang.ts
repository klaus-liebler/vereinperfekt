// Audio-Engine des Medienpults (FA-2601, FA-2602): drei Kanäle, Absenkung der Musik, Begrenzer gegen Übersteuerung. Die eingebauten Klänge und
// die eingebaute Musik werden hier erzeugt, ohne Datei und ohne Lizenzfrage.

export type Kanal = "musik" | "jingle";
export type Muster = "Fanfare" | "Hupe" | "Pfiff" | "Gong" | "Trommelwirbel" | "Applaus";

export const MUSTER: Muster[] = ["Fanfare", "Hupe", "Pfiff", "Gong", "Trommelwirbel", "Applaus"];

export interface Laufend { name: string; kanal: Kanal; beginn: number; dauer: number; stoppen: (blende: number) => void }

interface Quelle { onended: (() => void) | null; stop: () => void }

type Bauplan = (k: BaseAudioContext, aus: AudioNode) => number;   // liefert die Dauer in Sekunden

function ton(k: BaseAudioContext, aus: AudioNode, art: OscillatorType, hz: number, ab: number, dauer: number, laut: number, ziel = hz): void {
	const o = k.createOscillator(), g = k.createGain();
	o.type = art;
	o.frequency.setValueAtTime(hz, ab);
	if (ziel !== hz) o.frequency.exponentialRampToValueAtTime(ziel, ab + dauer);
	g.gain.setValueAtTime(0, ab);
	g.gain.linearRampToValueAtTime(laut, ab + 0.012);
	g.gain.setValueAtTime(laut, ab + dauer * 0.6);
	g.gain.exponentialRampToValueAtTime(0.0001, ab + dauer);
	o.connect(g).connect(aus);
	o.start(ab);
	o.stop(ab + dauer);
}

let rauschpuffer: AudioBuffer | undefined;
function rauschen(k: BaseAudioContext, aus: AudioNode, filter: BiquadFilterType, hz: number, guete: number, ab: number, dauer: number, laut: number): void {
	if (!rauschpuffer || rauschpuffer.sampleRate !== k.sampleRate) {
		rauschpuffer = k.createBuffer(1, k.sampleRate * 2, k.sampleRate);
		const d = rauschpuffer.getChannelData(0);
		for (let i = 0; i < d.length; i++) d[i] = Math.random() * 2 - 1;
	}
	const q = k.createBufferSource(), f = k.createBiquadFilter(), g = k.createGain();
	q.buffer = rauschpuffer;
	q.loop = true;
	f.type = filter; f.frequency.value = hz; f.Q.value = guete;
	g.gain.setValueAtTime(laut, ab);
	g.gain.exponentialRampToValueAtTime(0.0001, ab + dauer);
	q.connect(f).connect(g).connect(aus);
	q.start(ab, Math.random());
	q.stop(ab + dauer);
}

const note = (midi: number) => 440 * 2 ** ((midi - 69) / 12);

/** Blechbläserklang: gestapelte Sägezähne durch einen Tiefpass. */
function blech(k: BaseAudioContext, aus: AudioNode, toene: number[], ab: number, dauer: number, laut: number): void {
	const f = k.createBiquadFilter();
	f.type = "lowpass";
	f.frequency.setValueAtTime(700, ab);
	f.frequency.linearRampToValueAtTime(3200, ab + 0.07);
	f.frequency.linearRampToValueAtTime(1600, ab + dauer);
	f.connect(aus);
	for (const t of toene) for (const v of [-4, 4]) ton(k, f, "sawtooth", note(t) * 2 ** (v / 1200), ab, dauer, laut);
}

const MUSTERPLAN: Record<Muster, Bauplan> = {
	Fanfare: (k, aus) => {
		const t = k.currentTime;
		([[[60, 67], 0, 0.16], [[60, 67], 0.18, 0.16], [[60, 67], 0.36, 0.16], [[64, 72], 0.54, 0.4], [[62, 70], 0.98, 0.2], [[67, 72, 76], 1.2, 1.5]] as [number[], number, number][])
			.forEach(([toene, ab, d]) => blech(k, aus, toene, t + ab, d, 0.11));
		rauschen(k, aus, "highpass", 6000, 0.7, t + 1.2, 1.4, 0.18);
		return 2.8;
	},
	Hupe: (k, aus) => { for (const hz of [233, 311, 370]) ton(k, aus, "sawtooth", hz, k.currentTime, 1.5, 0.13); return 1.5; },
	Pfiff: (k, aus) => {
		for (const [ab, d] of [[0, 0.22], [0.3, 0.75]] as const) {
			const o = k.createOscillator(), t = k.createOscillator(), h = k.createGain(), g = k.createGain(), s = k.currentTime + ab;
			o.type = "sine"; o.frequency.value = 2850;
			t.frequency.value = 38; h.gain.value = 190;   // die Kugel in der Pfeife
			g.gain.setValueAtTime(0, s); g.gain.linearRampToValueAtTime(0.32, s + 0.02); g.gain.setValueAtTime(0.32, s + d - 0.04); g.gain.linearRampToValueAtTime(0, s + d);
			t.connect(h).connect(o.frequency);
			o.connect(g).connect(aus);
			o.start(s); t.start(s); o.stop(s + d); t.stop(s + d);
			rauschen(k, aus, "bandpass", 2850, 4, s, d, 0.1);
		}
		return 1.1;
	},
	Gong: (k, aus) => { const t = k.currentTime; [[76, 0], [72, 0.55], [67, 1.1]].forEach(([n, ab]) => { ton(k, aus, "sine", note(n!), t + ab!, 1.8, 0.3); ton(k, aus, "sine", note(n!) * 2.76, t + ab!, 0.6, 0.06); }); return 2.9; },
	Trommelwirbel: (k, aus) => {
		const t = k.currentTime;
		for (let i = 0; i < 62; i++) rauschen(k, aus, "bandpass", 1900, 0.8, t + i * 0.036, 0.07, 0.1 + i * 0.006);
		rauschen(k, aus, "highpass", 4000, 0.7, t + 2.28, 1.6, 0.6);
		ton(k, aus, "sine", 120, t + 2.28, 0.4, 0.6, 45);
		return 3.9;
	},
	Applaus: (k, aus) => {
		const t = k.currentTime;
		for (let i = 0; i < 260; i++) { const x = Math.random() * 3.8; rauschen(k, aus, "bandpass", 900 + Math.random() * 1500, 1.6, t + x, 0.05, 0.28 * Math.min(1, x * 3, (4 - x) / 1.5)); }
		return 4;
	},
};

/** Eingebaute Hintergrundmusik: acht Takte, einmal gerechnet, dann als Schleife. */
export const STUECKE = ["Hallenbeat", "Ruhiger Ausklang"] as const;
export type Stueck = typeof STUECKE[number];

async function komponieren(stueck: Stueck, rate: number): Promise<AudioBuffer> {
	const flott = stueck === "Hallenbeat", schlag = 60 / (flott ? 118 : 72), laenge = schlag * 32;
	const k = new OfflineAudioContext(2, Math.ceil(laenge * rate), rate);
	const aus = k.createGain();
	aus.gain.value = 0.8;
	aus.connect(k.destination);
	const akkorde = flott ? [[57, 60, 64], [53, 57, 60], [48, 52, 55], [55, 59, 62]] : [[60, 64, 67, 71], [57, 60, 64, 67], [53, 57, 60, 64], [55, 59, 62, 65]];
	for (let takt = 0; takt < 8; takt++) {
		const ab = takt * 4 * schlag, a = akkorde[takt % 4]!, bass = a[0]! - 24;
		if (flott) {
			for (let s = 0; s < 4; s++) {
				const t = ab + s * schlag;
				ton(k, aus, "sine", 135, t, 0.24, 0.7, 42);
				rauschen(k, aus, "highpass", 8500, 0.7, t + schlag / 2, 0.07, 0.16);
				if (s % 2 === 1) rauschen(k, aus, "bandpass", 1700, 0.7, t, 0.16, 0.34);
				ton(k, aus, "triangle", note(bass + 12), t + schlag / 2, schlag * 0.42, 0.3);
				blech(k, aus, a, t + schlag / 2, 0.2, 0.035);
			}
			const melodie = takt < 4 ? [12, 7, 12, 14, 16, 14] : [16, 19, 16, 14, 12, 7];
			melodie.forEach((n, i) => ton(k, aus, "square", note(a[0]! + n), ab + [0, 0.75, 1.5, 2, 2.75, 3.5][i]! * schlag, schlag * 0.4, 0.045));
		} else {
			a.forEach((n, i) => { ton(k, aus, "sine", note(n), ab, schlag * 4, 0.09); ton(k, aus, "triangle", note(n + 12), ab + i * schlag, schlag * 1.8, 0.08); });
			ton(k, aus, "sine", note(bass + 12), ab, schlag * 3.8, 0.2);
		}
	}
	return k.startRendering();
}

export class Klangwerk {
	private kontext?: AudioContext;
	private haupt!: GainNode;
	private absenkung!: GainNode;
	private kanaele!: Record<Kanal, GainNode>;
	private messer!: AnalyserNode;
	private puffer = new Map<string, Promise<AudioBuffer>>();
	private gruende = new Set<unknown>();
	private regler = { haupt: 0.8, musik: 0.6, jingle: 0.9 };
	laufend: Laufend[] = [];
	absenkungDb = 18;
	blende = 0.6;

	constructor(private readonly laden: (id: string) => Promise<ArrayBuffer>, private readonly geaendert: () => void) { }

	get bereit(): boolean { return this.kontext?.state === "running"; }
	get abgesenkt(): boolean { return this.gruende.size > 0; }

	/** Erst nach einem Tipp erlaubt der Browser Ton. */
	async starten(): Promise<void> {
		if (!this.kontext) {
			const k = this.kontext = new AudioContext({ latencyHint: "interactive" });
			this.haupt = k.createGain();
			const begrenzer = k.createDynamicsCompressor();
			begrenzer.threshold.value = -6; begrenzer.knee.value = 0; begrenzer.ratio.value = 20; begrenzer.attack.value = 0.002; begrenzer.release.value = 0.15;
			this.messer = k.createAnalyser();
			this.messer.fftSize = 1024;
			this.absenkung = k.createGain();
			this.kanaele = { musik: k.createGain(), jingle: k.createGain() };
			this.kanaele.musik.connect(this.absenkung).connect(this.haupt);
			this.kanaele.jingle.connect(this.haupt);
			this.haupt.connect(begrenzer).connect(this.messer).connect(k.destination);
			for (const [r, w] of Object.entries(this.regler)) this.regeln(r as keyof typeof this.regler, w);
		}
		await this.kontext.resume();
		this.geaendert();
	}

	/** Regler 0 bis 1; das Ohr hört annähernd quadratisch. */
	regeln(welcher: "haupt" | Kanal, wert: number): void {
		this.regler[welcher] = wert;
		const knoten = welcher === "haupt" ? this.haupt : this.kanaele?.[welcher];
		if (this.kontext && knoten) knoten.gain.setTargetAtTime(wert * wert, this.kontext.currentTime, 0.02);
	}

	/** Spitzenpegel 0 bis 1 für die Anzeige. */
	pegel(): number {
		if (!this.kontext) return 0;
		const d = new Float32Array(this.messer.fftSize);
		this.messer.getFloatTimeDomainData(d);
		return Math.min(1, d.reduce((m, x) => Math.max(m, Math.abs(x)), 0));
	}

	vorladen(ids: string[]): void { for (const id of ids) void this.datei(id).catch(() => undefined); }

	private datei(id: string): Promise<AudioBuffer> {
		let p = this.puffer.get(id);
		if (!p) {
			const k = this.kontext!;
			p = (STUECKE as readonly string[]).includes(id) ? komponieren(id as Stueck, k.sampleRate) : this.laden(id).then((b) => k.decodeAudioData(b));
			p.catch(() => this.puffer.delete(id));   // beim nächsten Versuch neu laden
			this.puffer.set(id, p);
		}
		return p;
	}

	/** Musik senken, solange es einen Grund gibt (Durchsage, Jingle). */
	ducken(grund: unknown, an: boolean): void {
		if (an) this.gruende.add(grund); else this.gruende.delete(grund);
		if (!this.kontext) return;
		const t = this.kontext.currentTime, g = this.absenkung.gain;
		g.cancelScheduledValues(t);
		g.setTargetAtTime(this.abgesenkt ? 10 ** (-this.absenkungDb / 20) : 1, t, this.blende / 3 * (an ? 0.5 : 1));
		this.geaendert();
	}

	/** @param strom Adresse einer langen Datei: wird beim Spielen geladen, statt ganz im Speicher zu liegen. */
	async musik(id: string, name: string, schleife: boolean, amEnde?: () => void, strom?: string): Promise<void> {
		if (strom) return this.stroemen(strom, name, schleife, amEnde);
		const p = await this.datei(id);
		for (const l of this.laufend.filter((x) => x.kanal === "musik")) l.stoppen(1.2);   // überblenden
		this.abspielen("musik", name, p.duration, schleife, (aus) => {
			const q = this.kontext!.createBufferSource();
			q.buffer = p;
			q.loop = schleife;
			q.connect(aus);
			q.start();
			return q;
		}, amEnde);
	}

	private async stroemen(adresse: string, name: string, schleife: boolean, amEnde?: () => void): Promise<void> {
		const ton = new Audio(adresse);
		ton.loop = schleife;
		ton.preload = "auto";
		await new Promise((gut, schlecht) => { ton.onloadedmetadata = gut; ton.onerror = schlecht; });
		for (const l of this.laufend.filter((x) => x.kanal === "musik")) l.stoppen(1.2);
		this.abspielen("musik", name, ton.duration, schleife, (aus) => {
			const q = this.kontext!.createMediaElementSource(ton);
			q.connect(aus);
			const huelle: Quelle = { onended: null, stop: () => { ton.pause(); q.disconnect(); ton.removeAttribute("src"); ton.load(); } };
			ton.onended = () => huelle.onended?.();
			void ton.play().catch(() => huelle.onended?.());
			return huelle;
		}, amEnde);
	}

	async jingle(id: string, name: string): Promise<void> {
		const p = await this.datei(id);
		this.abspielen("jingle", name, p.duration, false, (aus) => {
			const k = this.kontext!, q = k.createBufferSource(), g = k.createGain(), ende = k.currentTime + p.duration;
			q.buffer = p;
			g.gain.setValueAtTime(1, Math.max(k.currentTime, ende - 0.4));   // ein Ausschnitt bricht sonst hart ab
			g.gain.linearRampToValueAtTime(0, ende);
			q.connect(g).connect(aus);
			q.start();
			return q;
		});
	}

	muster(m: Muster): void {
		let dauer = 0;
		this.abspielen("jingle", m, 0, false, (aus) => { dauer = MUSTERPLAN[m](this.kontext!, aus); return undefined; });
		const l = this.laufend.at(-1)!;
		l.dauer = dauer;
		setTimeout(() => l.stoppen(0.05), dauer * 1000);
	}

	alles(blende = 0.4): void { for (const l of [...this.laufend]) l.stoppen(blende); }

	private abspielen(kanal: Kanal, name: string, dauer: number, schleife: boolean, bauen: (aus: AudioNode) => AudioBufferSourceNode | Quelle | undefined, amEnde?: () => void): void {
		const k = this.kontext!, g = k.createGain();
		g.gain.setValueAtTime(kanal === "musik" ? 0.0001 : 1, k.currentTime);
		if (kanal === "musik") g.gain.linearRampToValueAtTime(1, k.currentTime + 1.2);
		g.connect(this.kanaele[kanal]);
		const q = bauen(g);
		let vorbei = false;
		const ende = (vonSelbst: boolean) => {
			if (vorbei) return;
			vorbei = true;
			this.laufend = this.laufend.filter((x) => x !== l);
			if (kanal === "jingle") this.ducken(l, false);
			if (vonSelbst) amEnde?.();
			this.geaendert();
		};
		const l: Laufend = {
			name, kanal, beginn: k.currentTime, dauer: schleife ? Infinity : dauer,
			stoppen: (blende) => {
				if (vorbei) return;
				g.gain.cancelScheduledValues(k.currentTime);
				g.gain.setTargetAtTime(0, k.currentTime, Math.max(0.01, blende / 4));
				setTimeout(() => { try { q?.stop(); } catch { /* schon zu Ende */ } g.disconnect(); }, blende * 1000 + 100);
				ende(false);
			},
		};
		if (q) q.onended = () => ende(true);
		this.laufend.push(l);
		if (kanal === "jingle") this.ducken(l, true); else this.geaendert();
	}

	/** Restzeit in Sekunden. */
	rest(l: Laufend): number { return this.kontext ? Math.max(0, l.dauer - (this.kontext.currentTime - l.beginn)) : 0; }
}
