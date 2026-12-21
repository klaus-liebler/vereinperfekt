import { html, LitElement, nothing, type TemplateResult } from "lit";
import { type Neu, Verbindung } from "./daten.ts";
import { Lauf } from "./lauf.ts";
import type { Ansichten, Umgebung } from "./seite.ts";
import { Turnier } from "./turnier.ts";
import "./live.css";

const ADRESSE = location.pathname.replace(/\/+$/, "");

/** Was hinter # stehen darf und zugleich ein Paketname ist; so lädt ein geteilter Link gleich das Richtige mit. */
const PAKET = /^(endrunde|spielplan|gruppe-.+|feld-\d+|w\d+-.+)$/;

/**
 * Live-Seite für Teilnehmende und Zuschauer (FA-906 bis FA-912, FA-2309). Die Ansicht steht hinter # in der Adresse (z. B. #gruppe-A, #w1-w35),
 * damit „Zurück“ und Teilen gehen. Ohne Schatten-DOM: eine Gestaltungsdatei, einfache Überschriftenfolge für Screenreader.
 */
class LiveSeite extends LitElement {
	private verbindung = new Verbindung(ADRESSE, (neu) => this.neues(neu));
	private ansichten?: Ansichten;
	private ansage = "";
	private hinweis = "";
	private hinweisBis = 0;

	protected override createRenderRoot(): HTMLElement { return this; }

	override connectedCallback(): void {
		super.connectedCallback();
		window.addEventListener("hashchange", () => { this.waehlen(); void this.updateComplete.then(() => this.querySelector<HTMLElement>("h2")?.focus()); });
		window.addEventListener("keydown", (e) => this.neuladen(e));
		this.waehlen();
	}

	private ziel(): string { try { return decodeURIComponent(location.hash.slice(1)); } catch { return ""; } }

	private waehlen(): void {
		this.ansichten?.waehlen(this.ziel());
		this.abonnieren();
		this.requestUpdate();
	}

	private abonnieren(): void {
		this.verbindung.abonnieren(["start", "service", ...this.ansichten?.pakete() ?? [this.ziel()].filter((z) => PAKET.test(z))]);
	}

	/** F5 und Strg+R: kurz erklären, dass es nichts bringt. Bei gestörter Verbindung oder beim zweiten Mal lädt der Browser wie gewohnt. */
	private neuladen(e: KeyboardEvent): void {
		const taste = (e.key === "F5" || ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "r")) && !e.shiftKey;
		if (!taste || this.verbindung.zustand !== "live" || Date.now() < this.hinweisBis) return;
		e.preventDefault();
		this.hinweis = "Nicht nötig, die Seite aktualisiert sich selbst.";
		this.hinweisBis = Date.now() + 4_000;
		this.requestUpdate();
		setTimeout(() => { this.hinweis = ""; this.requestUpdate(); }, 4_000);
	}

	private neues(neu: Neu[]): void {
		const start = this.verbindung.paket<{ art?: string }>("start");
		if (start && !this.ansichten) {
			const u: Umgebung = { verbindung: this.verbindung, geaendert: () => { this.abonnieren(); this.requestUpdate(); }, speicher: (name) => `vp-live-${name}:${ADRESSE}` };
			this.ansichten = start.art === "lauf" ? new Lauf(u) : new Turnier(u);
			this.waehlen();
		} else if (this.ansichten && neu.length > 0) {
			this.abonnieren();   // mit dem Start kann sich ändern, was es gibt
			this.ansage = this.ansichten.ansage(neu) || this.ansage;
		}
		this.requestUpdate();
	}

	protected override render(): TemplateResult {
		const v = this.verbindung, start = v.paket<{ name: string }>("start"), a = this.ansichten;
		if (v.zustand === "unbekannt") {
			return html`<main><h1>Nicht gefunden</h1><p>Diesen Live-Link gibt es nicht. Bitte den QR-Code noch einmal scannen oder bei der Veranstaltungsleitung fragen.</p></main>`;
		}
		if (!start || !a) {
			return html`<main><h1>Live</h1><p role="status">${v.zustand === "laedt" ? "Wird geladen …" : "Keine Verbindung. Die Seite versucht es von selbst weiter."}</p></main>`;
		}
		document.title = `${start.name} – live`;
		return html`
			<header>
				<h1>${start.name}</h1>
				<p>${a.kopf()}</p>
				<p class=${`stand ${v.zustand}`}><span aria-hidden="true">●</span> ${this.stand()}</p>
			</header>
			<nav aria-label="Ansichten">${a.reiter()}</nav>
			<main>${a.inhalt()}${this.service()}</main>
			<div class="unsichtbar" aria-live="polite">${this.ansage}</div>
			<div class="hinweis" role="status">${this.hinweis}</div>`;
	}

	/** Fundbüro, Menü, Antrag, Ruheraum (FA-914); Links relativ zum Pfad vor /live/. */
	private service(): TemplateResult | typeof nothing {
		const punkte = this.verbindung.paket<{ punkte: { frage: string; ruf: string; ziel: string }[] }>("service")?.punkte ?? [];
		return punkte.length ? html`
			<section class="service" aria-labelledby="service"><h2 id="service">Service</h2>
				<ul>${punkte.map((p) => html`<li><a href=${`${ADRESSE.replace(/live\/[^/]*$/, "")}${p.ziel}`}>${p.frage}<strong>${p.ruf}</strong></a></li>`)}</ul>
			</section>` : nothing;
	}

	private stand(): string {
		const s = Math.round((Date.now() - this.verbindung.bestaetigt) / 1000);
		const wann = s < 5 ? "gerade eben" : s < 90 ? `vor ${s} s` : `vor ${Math.round(s / 60)} Minuten`;
		return this.verbindung.zustand === "live" ? `Live – aktualisiert ${wann}` : `Verbindung unterbrochen, wird neu aufgebaut. Letzter Stand ${wann}`;
	}
}

customElements.define("vp-live", LiveSeite);
