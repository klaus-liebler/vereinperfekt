// Datenpakete der Live-Seite (FA-907 bis FA-911). Der Meldekanal nennt nur Versionen; geladen wird per HTTP und nur, was gerade zu sehen ist.

export interface Spiel {
	nr: number; runde: string; feld: number; zeit: string; heim: string; gast: string;
	toreHeim?: number; toreGast?: number; laeuft: boolean; korrigiert: boolean;
}
export interface Zeile { platz: number; name: string; spiele: number; tore: number; gegentore: number; punkte: number; gleichstand: boolean }
export interface Start {
	name: string; ort: string; datum: string; beginn: string; phase: string; rangliste: boolean; felder: number; gruppen: string[];
	endrunde: boolean; mannschaften: string[]; jetzt: Spiel[];
}
export interface Spiele { spiele: Spiel[]; tabelle?: Zeile[]; vorschau?: { runde: string; heim: string; gast: string }[] }

export type Zustand = "laedt" | "live" | "unterbrochen" | "unbekannt";

interface Paket { version: string; daten: unknown }

const PULS = 20_000;          // so oft meldet sich der Server mindestens
const TOT_NACH = 2.5 * PULS;  // so lange ohne Lebenszeichen gilt die Verbindung als unterbrochen
const PAUSE_NACH = 60_000;    // im Hintergrund nach einer Minute trennen: spart Akku und Server

/** Verbindung zu einem Turnier: hält die abonnierten Pakete aktuell und meldet Änderungen. */
export class Verbindung {
	zustand: Zustand = "laedt";
	/** Wann zuletzt feststand, dass alles aktuell ist. */
	bestaetigt = 0;

	private pakete = new Map<string, Paket>();
	private namen: string[] = [];
	private versionen: Record<string, string> = {};
	private kanal?: EventSource;
	private wecker?: number;
	private pause?: number;
	private fehlversuche = 0;
	private lauf = 0;

	constructor(private readonly basis: string, private readonly geaendert: (neu: Spiel[]) => void) {
		setInterval(() => this.pruefen(), 5_000);
		document.addEventListener("visibilitychange", () => {
			clearTimeout(this.pause);
			if (document.hidden) this.pause = window.setTimeout(() => this.trennen(), PAUSE_NACH);
			else if (!this.kanal || Date.now() - this.bestaetigt > PULS * 1.5) this.verbinden();
		});
		window.addEventListener("online", () => this.verbinden());
	}

	/** Nur diese Pakete sind gerade zu sehen. */
	abonnieren(namen: string[]): void {
		if (namen.join() === this.namen.join()) return;
		this.namen = namen;
		this.verbinden();
	}

	/** Ein Paket, zusammengesetzt aus seinen Teilen (spielplan, spielplan~2, …); undefined, solange etwas fehlt. */
	start(): Start | undefined { return this.pakete.get("start")?.daten as Start | undefined; }

	spiele(name: string): Spiele | undefined {
		const teile = this.teile(name).map((t) => this.pakete.get(t)?.daten as Spiele | undefined);
		if (teile.length === 0 || teile.some((t) => !t)) return undefined;
		return { ...teile[0]!, spiele: teile.flatMap((t) => t!.spiele) };
	}

	private teile(name: string): string[] {
		const nr = (t: string) => Number(t.split("~")[1] ?? 1);
		return Object.keys(this.versionen).filter((v) => v.split("~")[0] === name).sort((a, b) => nr(a) - nr(b));
	}

	private verbinden(): void {
		if (this.zustand === "unbekannt" || this.namen.length === 0) return;
		this.trennen();
		const kanal = new EventSource(`${this.basis}/meldungen?${this.namen.map((n) => `p=${encodeURIComponent(n)}`).join("&")}`);
		this.kanal = kanal;
		kanal.addEventListener("stand", (e) => { this.fehlversuche = 0; void this.uebernehmen(JSON.parse((e as MessageEvent<string>).data)); });
		kanal.addEventListener("puls", () => { if (this.zustand === "live") this.bestaetigt = Date.now(); else this.verbinden(); });
		kanal.onerror = () => { if (this.kanal === kanal) this.gestoert(); };
	}

	private trennen(): void {
		this.kanal?.close();
		this.kanal = undefined;
		clearTimeout(this.wecker);
	}

	/** Neu verbinden mit wachsendem, gestreutem Abstand, damit nicht alle gleichzeitig kommen; bis dahin per Abfrage auf dem Laufenden bleiben. */
	private gestoert(): void {
		this.trennen();
		if (document.hidden) return;
		const warten = Math.min(30_000, 1_000 * 2 ** this.fehlversuche++) * (0.5 + Math.random());
		this.wecker = window.setTimeout(() => this.verbinden(), warten);
		void this.abfragen();
	}

	private pruefen(): void {
		if (!document.hidden && this.kanal && this.bestaetigt && Date.now() - this.bestaetigt > TOT_NACH) this.gestoert();
		this.geaendert([]);   // „aktualisiert vor …“
	}

	private async abfragen(): Promise<void> {
		try {
			const antwort = await fetch(`${this.basis}/verzeichnis`);
			if (antwort.status === 404) { this.zustand = "unbekannt"; this.trennen(); this.geaendert([]); return; }
			if (!antwort.ok) throw new Error(String(antwort.status));
			const alle = (await antwort.json() as { pakete: Record<string, string> }).pakete;
			await this.uebernehmen(Object.fromEntries(Object.entries(alle).filter(([n]) => this.namen.includes(n.split("~")[0]!))));
		} catch {
			this.zustand = "unterbrochen";
			this.geaendert([]);
		}
	}

	private async uebernehmen(versionen: Record<string, string>): Promise<void> {
		const lauf = ++this.lauf;
		const fehlend = Object.entries(versionen).filter(([n, v]) => this.pakete.get(n)?.version !== v);
		try {
			// Bekannte Pakete leicht versetzt laden, damit nicht alle Zuschauer im selben Augenblick fragen
			if (fehlend.length > 0 && fehlend.every(([n]) => this.pakete.has(n))) await new Promise((f) => setTimeout(f, Math.random() * 800));
			const geladen = await Promise.all(fehlend.map(async ([n, v]) => {
				const antwort = await fetch(`${this.basis}/daten/${encodeURIComponent(n)}?v=${v}`);
				if (!antwort.ok) throw new Error(String(antwort.status));
				return [n, { version: antwort.headers.get("X-Version") ?? v, daten: await antwort.json() }] as [string, Paket];
			}));
			if (lauf !== this.lauf) return;   // inzwischen kam ein neuerer Stand
			const neu = geladen.flatMap(([n, p]) => neueErgebnisse(this.pakete.get(n)?.daten as Spiele | undefined, p.daten as Spiele));
			for (const [n, p] of geladen) this.pakete.set(n, p);
			this.versionen = { ...Object.fromEntries(Object.entries(this.versionen).filter(([n]) => !this.namen.includes(n.split("~")[0]!))), ...versionen };
			this.zustand = "live";
			this.bestaetigt = Date.now();
			this.geaendert([...new Map(neu.map((s) => [s.nr, s])).values()]);
		} catch {
			if (lauf !== this.lauf) return;
			this.zustand = "unterbrochen";
			this.geaendert([]);
			if (this.kanal) this.gestoert();
		}
	}
}

const beendet = (s: Spiel) => !s.laeuft && s.toreHeim !== undefined;

/** Endstände, die seit dem letzten Stand dazugekommen oder geändert sind (zum Vorlesen). */
function neueErgebnisse(alt: Spiele | undefined, neu: Spiele): Spiel[] {
	if (!alt?.spiele || !neu.spiele) return [];
	const vorher = new Map(alt.spiele.map((s) => [s.nr, s]));
	return neu.spiele.filter((s) => {
		const v = vorher.get(s.nr);
		return beendet(s) && (!v || !beendet(v) || v.toreHeim !== s.toreHeim || v.toreGast !== s.toreGast);
	});
}
