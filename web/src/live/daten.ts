// Datenpakete der Live-Seite (FA-907 bis FA-911). Der Meldekanal nennt nur Versionen; geladen wird per HTTP und nur, was gerade zu sehen ist.

export type Zustand = "laedt" | "live" | "unterbrochen" | "unbekannt";

interface Paket { version: string; daten: unknown }

/** Ein gerade geladenes Paket mit seinem vorigen Inhalt. */
export interface Neu { alt: unknown; neu: unknown }

const PULS = 20_000;          // so oft meldet sich der Server mindestens
const TOT_NACH = 2.5 * PULS;  // so lange ohne Lebenszeichen gilt die Verbindung als unterbrochen
const PAUSE_NACH = 60_000;    // im Hintergrund nach einer Minute trennen: spart Akku und Server

/** Verbindung zu einem Turnier oder Lauf: hält die abonnierten Pakete aktuell und meldet Änderungen. */
export class Verbindung {
	zustand: Zustand = "laedt";
	/** Wann zuletzt feststand, dass alles aktuell ist. */
	bestaetigt = 0;

	private pakete = new Map<string, Paket>();
	private namen: string[] = [];
	private abgeglichen: string[] = [];
	private versionen: Record<string, string> = {};
	private kanal?: EventSource;
	private wecker?: number;
	private pause?: number;
	private fehlversuche = 0;
	private lauf = 0;

	constructor(private readonly basis: string, private readonly geaendert: (neu: Neu[]) => void) {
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

	/** Ein Paket, bei geteilten der erste Teil; undefined, solange es fehlt. */
	paket<T>(name: string): T | undefined { return this.pakete.get(name)?.daten as T | undefined; }

	/** Eine Liste, zusammengesetzt aus ihren Teilen (spielplan, spielplan~2, …); undefined, solange etwas fehlt. */
	liste<T>(name: string, feld: string): T[] | undefined {
		const teile = this.teile(name).map((t) => this.pakete.get(t)?.daten as Record<string, T[]> | undefined);
		return teile.length === 0 || teile.some((t) => !t) ? undefined : teile.flatMap((t) => t![feld]!);
	}

	/** Abonniert, aber der Server kennt das Paket (noch) nicht. */
	fehlt(name: string): boolean { return this.abgeglichen.includes(name) && this.teile(name).length === 0; }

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
		const lauf = ++this.lauf, namen = this.namen;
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
			const neu = geladen.map(([n, p]) => ({ alt: this.pakete.get(n)?.daten, neu: p.daten }));
			for (const [n, p] of geladen) this.pakete.set(n, p);
			this.versionen = { ...Object.fromEntries(Object.entries(this.versionen).filter(([n]) => !this.namen.includes(n.split("~")[0]!))), ...versionen };
			this.abgeglichen = namen;
			this.zustand = "live";
			this.bestaetigt = Date.now();
			this.geaendert(neu);
		} catch {
			if (lauf !== this.lauf) return;
			this.zustand = "unterbrochen";
			this.geaendert([]);
			if (this.kanal) this.gestoert();
		}
	}
}
