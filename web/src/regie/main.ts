import { html, LitElement, nothing, type TemplateResult } from "lit";
import { type Kanal, Klangwerk, MUSTER, type Muster, STUECKE } from "./klang.ts";
import "./regie.css";

interface KlangInfo { id: string; name: string; art: "Musik" | "Jingle" | "Spot"; urheber: string; lizenz: string; strom?: boolean }
interface Jingle { ereignis: string; mannschaft?: string; klang?: string; muster?: Muster }
interface Ereignis { id: string; art: string; feld: number; heim: string; gast: string; stand: string; mannschaft?: string; mannschaftId?: string; ruf?: string }
interface Stand {
	name: string; musikhinweis?: string; jetzt: number; klaenge: KlangInfo[]; jingles: Jingle[]; ereignisse: Ereignis[]; ansagen: string[];
	einstellung: { absenkungDb: number; blende: number; hoechst: number; ausloesung: "Automatisch" | "Vorschlagen" | "Aus"; ruheVon?: number; ruheBis?: number };
}
interface Feld { taste: string; name: string; klang?: KlangInfo; muster?: Muster }

const ADRESSE = location.pathname.replace(/\/+$/, "");
const EINGEBAUT: KlangInfo[] = STUECKE.map((id) => ({ id, name: id, art: "Musik", urheber: "VereinPerfekt, im Pult erzeugt", lizenz: "ohne Lizenzfrage" }));
const TASTEN = "1234567890qwertzuiop";
const EREIGNISTEXT: Record<string, string> = { Tor: "Tor", Anpfiff: "Anpfiff", Spielende: "Schlusspfiff", Turniersieg: "Turniersieg" };

const zeit = (s: number) => `${Math.floor(s / 60)}:${String(Math.floor(s % 60)).padStart(2, "0")}`;

/** Medienpult der Halle (Modul 26): Musik, Jingles, Durchsagen. Läuft nach dem Laden auch bei gestörter Verbindung weiter. */
class Medienpult extends LitElement {
	private stand?: Stand;
	private fehler = "";
	private verbunden = false;
	private versatz = 0;   // Uhr des Servers minus Uhr des Geräts
	private werk = new Klangwerk((id) => this.datei(id), () => this.requestUpdate());
	private gesehen = new Set<string>();
	private erster = true;
	private vorschlag?: Ereignis;
	private verlauf: string[] = [];
	private stueck?: KlangInfo;
	private haupt = 80;
	private musik = 60;
	private effekte = 90;
	private offen = false;        // Mikrofontaste gehalten
	private spricht = false;
	private ruheJetzt = false;
	private schleife = false;
	private tasten = true;
	private text = "";
	private vorlesen = "speechSynthesis" in window;
	private meldung = "";
	private nachzuholen: string[] = [];

	protected override createRenderRoot(): HTMLElement { return this; }

	override connectedCallback(): void {
		super.connectedCallback();
		window.addEventListener("keydown", (e) => this.taste(e, true));
		window.addEventListener("keyup", (e) => this.taste(e, false));
		window.addEventListener("blur", () => this.mikro(false));
		window.addEventListener("beforeunload", (e) => { if (this.werk.laufend.length > 0) e.preventDefault(); });
		this.verbinden();
		setInterval(() => this.takt(), 250);
	}

	// ---- Verbindung ----

	private verbinden(): void {
		const kanal = new EventSource(`${ADRESSE}/meldungen`);
		kanal.addEventListener("neu", () => void this.holen());
		kanal.addEventListener("puls", () => { this.verbunden = true; });
		kanal.onerror = () => {
			this.verbunden = false;
			this.requestUpdate();
			if (kanal.readyState === EventSource.CLOSED) setTimeout(() => { void this.holen(); if (!this.fehler) this.verbinden(); }, 3_000);
		};
	}

	private async holen(): Promise<void> {
		try {
			const antwort = await fetch(`${ADRESSE}/stand`);
			const daten = await antwort.json() as Stand & { text?: string };
			if (antwort.status === 422) { this.fehler = daten.text ?? "Dieser Link gilt nicht mehr."; this.werk.alles(); this.requestUpdate(); return; }
			if (!antwort.ok) throw new Error(String(antwort.status));
			this.uebernehmen(daten);
			while (this.nachzuholen.length > 0) { await this.senden("einsatz", { klangId: this.nachzuholen[0] }); this.nachzuholen.shift(); }
		} catch { this.verbunden = false; }
		this.requestUpdate();
	}

	private uebernehmen(neu: Stand): void {
		this.verbunden = true;
		this.versatz = neu.jetzt - Date.now();
		this.stand = neu;
		document.title = `Medienpult – ${neu.name}`;
		this.werk.absenkungDb = neu.einstellung.absenkungDb;
		this.werk.blende = neu.einstellung.blende / 1000;
		if (this.haupt > neu.einstellung.hoechst) { this.haupt = neu.einstellung.hoechst; this.werk.regeln("haupt", this.haupt / 100); }
		if (this.werk.bereit) this.vorladen();
		for (const e of neu.ereignisse) {
			if (this.gesehen.has(e.id)) continue;
			this.gesehen.add(e.id);
			if (!this.erster) this.ereignis(e);   // was vor dem Öffnen geschah, bleibt still
		}
		this.erster = false;
	}

	private async datei(id: string): Promise<ArrayBuffer> {
		const antwort = await fetch(`${ADRESSE}/klang/${id}`);
		if (!antwort.ok) throw new Error(String(antwort.status));
		return antwort.arrayBuffer();
	}

	private vorladen(): void { this.werk.vorladen([...STUECKE, ...this.stand!.klaenge.filter((k) => !k.strom).map((k) => k.id)]); }

	private async senden(was: string, inhalt: unknown): Promise<void> {
		const antwort = await fetch(`${ADRESSE}/${was}`, { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(inhalt) });
		if (antwort.status === 422) throw new Error(((await antwort.json()) as { text: string }).text);
		if (!antwort.ok) throw new Error("Keine Verbindung.");
	}

	/** Nutzungsliste für die GEMA; ohne Netz später. */
	private vermerken(k: KlangInfo): void {
		if (EINGEBAUT.includes(k)) return;
		this.senden("einsatz", { klangId: k.id }).catch(() => this.nachzuholen.push(k.id));
	}

	// ---- Ereignisse ----

	private ereignis(e: Ereignis): void {
		this.verlauf = [`${this.uhr()} ${EREIGNISTEXT[e.art]}${e.mannschaft ? ` für ${e.mannschaft}` : ""}, Feld ${e.feld}, ${e.stand}${e.art === "Tor" && e.ruf ? ` · Schlachtruf: ${e.ruf}` : ""}`, ...this.verlauf].slice(0, 6);
		const art = this.stand!.einstellung.ausloesung;
		if (!this.werk.bereit || this.ruhe() || art === "Aus") return;
		if (art === "Vorschlagen") { this.vorschlag = e; setTimeout(() => { if (this.vorschlag === e) { this.vorschlag = undefined; this.requestUpdate(); } }, 12_000); } else this.feiern(e);
	}

	private feiern(e: Ereignis): void {
		const j = this.stand!.jingles.find((x) => x.ereignis === e.art && x.mannschaft && x.mannschaft === e.mannschaftId) ?? this.stand!.jingles.find((x) => x.ereignis === e.art && !x.mannschaft);
		const k = this.stand!.klaenge.find((x) => x.id === j?.klang);
		this.spielen(k ? { taste: "", name: k.name, klang: k } : { taste: "", name: j?.muster ?? "Fanfare", muster: j?.muster ?? "Fanfare" });
		this.vorschlag = undefined;
	}

	// ---- Bedienung ----

	private uhr(): string { return new Date(Date.now() + this.versatz).toLocaleTimeString("de-DE", { hour: "2-digit", minute: "2-digit", timeZone: "Europe/Berlin" }); }

	/** Ruhige Zeit aus der Turnierleitung oder vom Pult (FA-2608). */
	private ruhe(): boolean {
		const e = this.stand?.einstellung, t = Date.now() + this.versatz;
		return this.ruheJetzt || !!(e?.ruheVon && e.ruheBis && t >= e.ruheVon && t < e.ruheBis);
	}

	private takt(): void {
		if (this.ruhe() && this.werk.laufend.length > 0) { this.werk.alles(1.5); this.stueck = undefined; }
		if (this.werk.bereit) {
			this.requestUpdate();
			this.querySelector<HTMLMeterElement>("meter")?.setAttribute("value", String(Math.round(this.werk.pegel() * 100)));
		}
	}

	private felder(): Feld[] {
		const eigene = (this.stand?.klaenge ?? []).filter((k) => k.art !== "Musik").map((k) => ({ name: k.name, klang: k }));
		return [...eigene, ...MUSTER.map((m) => ({ name: m, muster: m }))].slice(0, TASTEN.length).map((f, i) => ({ taste: TASTEN[i]!, ...f }));
	}

	private taste(e: KeyboardEvent, runter: boolean): void {
		const ziel = e.target as HTMLElement;
		if (!this.tasten || !this.werk.bereit || e.ctrlKey || e.altKey || e.metaKey || ziel.closest("textarea, select, input:not([type=range]):not([type=checkbox])")) return;
		if (e.key === " " && !ziel.closest("button, input, summary, a")) { e.preventDefault(); if (!e.repeat) this.mikro(runter); return; }
		if (!runter || e.repeat) return;
		const f = this.felder().find((x) => x.taste === e.key.toLowerCase());
		if (f) { e.preventDefault(); this.spielen(f); }
	}

	private spielen(f: Feld): void {
		if (this.ruhe()) return;
		if (f.muster) this.werk.muster(f.muster);
		else if (f.klang) { const k = f.klang; this.werk.jingle(k.id, k.name).then(() => this.vermerken(k)).catch(() => this.sagen(`„${k.name}“ ließ sich nicht laden.`)); }
	}

	private musikSpielen(k: KlangInfo): void {
		if (this.ruhe()) return;
		this.stueck = k;
		this.werk.musik(k.id, k.name, this.schleife || EINGEBAUT.includes(k), () => this.weiter(), k.strom ? `${ADRESSE}/klang/${k.id}` : undefined).then(() => this.vermerken(k)).catch(() => { this.stueck = undefined; this.sagen(`„${k.name}“ ließ sich nicht laden.`); });
	}

	private stuecke(): KlangInfo[] { return [...(this.stand?.klaenge ?? []).filter((k) => k.art === "Musik"), ...EINGEBAUT]; }

	private weiter(): void {
		const eigene = this.stuecke().filter((k) => !EINGEBAUT.includes(k)), liste = eigene.length > 0 ? eigene : EINGEBAUT;
		this.musikSpielen(liste[(liste.findIndex((k) => k.id === this.stueck?.id) + 1) % liste.length]!);
	}

	private musikStoppen(): void { for (const l of this.werk.laufend.filter((x) => x.kanal === "musik")) l.stoppen(1.2); this.stueck = undefined; }

	private mikro(an: boolean): void { if (this.offen !== an) { this.offen = an; this.werk.ducken("mikro", an); } }

	private async durchsagen(): Promise<void> {
		const text = this.text.trim();
		if (!text) return;
		try { await this.senden("durchsage", { text }); this.sagen("Die Durchsage steht auf den Monitoren."); this.text = ""; } catch (e) { this.sagen(`${(e as Error).message} Der Text steht nicht auf den Monitoren.`); }
		if (!this.vorlesen) return;
		const s = new SpeechSynthesisUtterance(text);
		s.lang = "de-DE";
		s.rate = 0.95;
		s.volume = Math.min(1, this.haupt / 100);
		const fertig = () => { this.spricht = false; this.werk.ducken("stimme", false); };
		s.onend = s.onerror = fertig;
		this.spricht = true;
		this.werk.ducken("stimme", true);
		setTimeout(() => speechSynthesis.speak(s), 350);   // erst die Musik senken, dann sprechen
		setTimeout(() => { if (this.spricht && !speechSynthesis.speaking) fertig(); }, 4_000);   // manche Geräte haben keine Stimme
	}

	private sagen(text: string): void { this.meldung = text; this.requestUpdate(); setTimeout(() => { if (this.meldung === text) { this.meldung = ""; this.requestUpdate(); } }, 6_000); }

	private regler(welcher: "haupt" | Kanal, name: string, wert: number, hoechst: number, setzen: (w: number) => void): TemplateResult {
		return html`<label class="regler"><span>${name} <output>${wert} %</output></span>
			<input type="range" min="0" max=${hoechst} .value=${String(wert)} aria-valuetext=${`${wert} Prozent`}
				@input=${(e: Event) => { const w = Number((e.target as HTMLInputElement).value); setzen(w); this.werk.regeln(welcher, w / 100); this.requestUpdate(); }}></label>`;
	}

	// ---- Anzeige ----

	protected override render(): TemplateResult {
		if (this.fehler) return html`<main class="mitte"><h1>Medienpult</h1><p role="alert">${this.fehler}</p></main>`;
		const s = this.stand;
		if (!s) return html`<main class="mitte"><h1>Medienpult</h1><p role="status">Wird geladen …</p></main>`;
		if (!this.werk.bereit) {
			return html`<main class="mitte"><h1>Medienpult</h1><p>${s.name}</p>
				<button class="start" @click=${() => void this.werk.starten().then(() => { this.werk.regeln("haupt", this.haupt / 100); this.werk.regeln("musik", this.musik / 100); this.werk.regeln("jingle", this.effekte / 100); this.vorladen(); })}>Ton einschalten</button>
				<p class="leise">Dieses Gerät an die Lautsprecheranlage anschließen und zuerst leise beginnen.</p></main>`;
		}
		const ruhe = this.ruhe(), musik = this.werk.laufend.find((l) => l.kanal === "musik"), e = s.einstellung, jingles = this.werk.laufend.filter((l) => l.kanal === "jingle");
		return html`
			<header>
				<div><h1>Medienpult</h1><p>${s.name}</p></div>
				<p class=${this.verbunden ? "netz da" : "netz weg"} role="status">${this.verbunden ? "verbunden" : "ohne Netz, Ton läuft weiter"}</p>
				<p class="uhr">${this.uhr()}</p>
				<button class="not" @click=${() => { this.werk.alles(0.15); this.stueck = undefined; }}>Alles stopp</button>
			</header>
			${ruhe ? html`<p class="ruhe" role="status"><strong>Ruhige Zeit.</strong> Musik und Jingles sind aus, Durchsagen gehen. ${this.ruheJetzt ? nothing : `Bis ${new Date(e.ruheBis!).toLocaleTimeString("de-DE", { hour: "2-digit", minute: "2-digit", timeZone: "Europe/Berlin" })} Uhr.`}</p>` : nothing}
			${this.vorschlag ? html`<p class="vorschlag" role="alert"><span><strong>${EREIGNISTEXT[this.vorschlag.art]}</strong> ${this.vorschlag.mannschaft ?? `Feld ${this.vorschlag.feld}`} ${this.vorschlag.stand}</span><button @click=${() => this.feiern(this.vorschlag!)}>Jingle spielen</button></p>` : nothing}
			<main class="pult">
				<section class="karte pads" aria-labelledby="t-jingles">
					<h2 id="t-jingles">Jingles</h2>
					<div class="tafel">${this.felder().map((f) => {
						const l = jingles.find((x) => x.name === f.name);
						return html`<button class=${`pad ${f.klang ? f.klang.art.toLowerCase() : "muster"}${l ? " an" : ""}`} ?disabled=${ruhe} @click=${() => this.spielen(f)}>
							<span class="name">${f.name}</span><span class="taste">${l ? `${Math.ceil(this.werk.rest(l))} s` : this.tasten ? html`<kbd>${f.taste.toUpperCase()}</kbd>` : nothing}</span></button>`;
					})}</div>
				</section>
				<section class="karte musik" aria-labelledby="t-musik">
					<h2 id="t-musik">Musik</h2>
					<div class=${`laeuft${this.werk.abgesenkt && musik ? " geduckt" : ""}`}>
						<p class="titel">${this.stueck && musik ? this.stueck.name : "Keine Musik"}</p>
						<p class="leise">${this.stueck && musik ? html`${this.stueck.urheber} · ${this.stueck.lizenz}` : "Stück unten antippen"}</p>
						<p class="leise" aria-hidden="true">${musik ? `${musik.dauer === Infinity ? "Schleife" : `noch ${zeit(this.werk.rest(musik))}`}${this.werk.abgesenkt ? " · abgesenkt" : ""}` : " "}</p>
					</div>
					<div class="knoepfe">
						<button ?disabled=${ruhe} @click=${() => musik ? this.musikStoppen() : this.weiter()}>${musik ? "Ausblenden" : "Abspielen"}</button>
						<button ?disabled=${ruhe} @click=${() => this.weiter()}>Nächstes</button>
						<label class="haken"><input type="checkbox" .checked=${this.schleife} @change=${(x: Event) => { this.schleife = (x.target as HTMLInputElement).checked; }}> wiederholen</label>
					</div>
					${s.musikhinweis ? html`<p class="leise">${s.musikhinweis}</p>` : nothing}
					<ul class="liste">${this.stuecke().map((k) => html`<li><button ?disabled=${ruhe} aria-pressed=${!!musik && this.stueck?.id === k.id} @click=${() => this.musikSpielen(k)}><span class="name">${k.name}</span><span class="leise">${k.urheber}</span></button></li>`)}</ul>
				</section>
				<section class="karte ansage" aria-labelledby="t-ansage">
					<h2 id="t-ansage">Durchsage</h2>
					<button class=${`mikro${this.offen ? " an" : ""}`} aria-pressed=${this.offen}
						@pointerdown=${(x: PointerEvent) => { (x.currentTarget as HTMLElement).setPointerCapture(x.pointerId); this.mikro(true); }} @pointerup=${() => this.mikro(false)} @pointercancel=${() => this.mikro(false)}
						@keydown=${(x: KeyboardEvent) => { if ((x.key === " " || x.key === "Enter") && !x.repeat) { x.preventDefault(); this.mikro(!this.offen); } }}>${this.offen ? "Sprechen Sie …" : "Halten und ins Mikrofon sprechen"}</button>
					<p class="leise">Die Musik wird um ${e.absenkungDb} dB leiser, solange Sie halten${this.tasten ? " (Leertaste)" : ""}.</p>
					<label>Text für Monitore <textarea rows="3" maxlength="300" .value=${this.text} @input=${(x: Event) => { this.text = (x.target as HTMLTextAreaElement).value; }}></textarea></label>
					<div class="knoepfe"><button class="haupt" @click=${() => void this.durchsagen()} ?disabled=${this.spricht}>${this.spricht ? "Wird vorgelesen …" : "Durchsagen"}</button>
						<label class="haken"><input type="checkbox" .checked=${this.vorlesen} ?disabled=${!("speechSynthesis" in window)} @change=${(x: Event) => { this.vorlesen = (x.target as HTMLInputElement).checked; }}> Gerät liest vor</label></div>
					${s.ansagen.length > 0 ? html`<ul class="liste vorlagen">${s.ansagen.map((a) => html`<li><button @click=${() => { this.text = a.slice(0, 300); this.requestUpdate(); }}>${a}</button></li>`)}</ul>` : nothing}
				</section>
				<section class="karte mischer" aria-labelledby="t-pegel">
					<h2 id="t-pegel">Lautstärke</h2>
					${this.regler("haupt", "Gesamt", this.haupt, e.hoechst, (w) => { this.haupt = w; })}
					${this.regler("musik", "Musik", this.musik, 100, (w) => { this.musik = w; })}
					${this.regler("jingle", "Jingles", this.effekte, 100, (w) => { this.effekte = w; })}
					<label class="pegel">Pegel <meter min="0" max="100" low="70" high="92" optimum="40" value="0"></meter></label>
					<p class="leise">Höchstens ${e.hoechst} % (Turnierleitung).</p>
					<label class="haken"><input type="checkbox" .checked=${this.ruheJetzt} @change=${(x: Event) => { this.ruheJetzt = (x.target as HTMLInputElement).checked; this.takt(); }}> Ruhe jetzt: keine Musik, keine Jingles</label>
					<label class="haken"><input type="checkbox" .checked=${this.tasten} @change=${(x: Event) => { this.tasten = (x.target as HTMLInputElement).checked; }}> Tastenkürzel</label>
					<h3>Vom Spielfeld</h3>
					<p class="leise">${e.ausloesung === "Automatisch" ? "Tore lösen den Jingle aus." : e.ausloesung === "Vorschlagen" ? "Tore schlagen den Jingle vor." : "Tore lösen nichts aus."}</p>
					<ul class="verlauf">${this.verlauf.map((v) => html`<li>${v}</li>`)}</ul>
				</section>
			</main>
			<div class="hinweis" role="status">${this.meldung}</div>`;
	}
}

customElements.define("vp-medienpult", Medienpult);
