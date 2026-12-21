import { css, html, LitElement, nothing, type TemplateResult } from "lit";
import type { Buehne } from "./buehne.ts";

/**
 * Toranimation des Spielfeld-Monitors (UC-2602, FA-913): großer Jubel mit Mannschaft und Stand, rund sieben Sekunden. Ohne Bewegung, wenn das Turnier
 * „ruhig“ wünscht, das Gerät reduzierte Bewegung verlangt oder 3D fehlt. Ein neues `ereignis` startet sie genau einmal; Torschützen nennt sie nie.
 */
class TorAnimation extends LitElement {
	static override properties = { ereignis: {}, mannschaft: {}, heim: {}, gast: {}, stand: {}, wappen: {}, kuerzel: {}, farbe: {}, schrift: {}, ruf: {}, ruhig: { type: Boolean }, zeigt: { state: true }, bewegt: { state: true } };

	static override styles = css`
		:host { display: contents; }
		.jubel { position: fixed; inset: 0; z-index: 10; overflow: hidden; color: #fff; background: radial-gradient(circle at 50% 35%, #1D5C3A, #07110C 75%); display: grid; align-content: end; justify-items: center; text-align: center; padding: 4vh 4vw 6vh; }
		canvas { position: absolute; inset: 0; width: 100%; height: 100%; }
		.text { position: relative; display: grid; gap: 1vh; justify-items: center; }
		.ruhig .text { align-self: center; }
		.ruhig { align-content: center; }
		.tor { font-size: 15vw; line-height: .9; font-weight: 900; letter-spacing: .02em; color: #FFC940; margin: 0; text-shadow: 0 .4vw 0 #7A4B00, 0 1vw 3vw #000; }
		.wer { font-size: 5vw; font-weight: 800; margin: 0; overflow-wrap: anywhere; text-shadow: 0 .3vw 1vw #000; }
		.wappen { width: 13vw; height: 13vw; object-fit: contain; filter: drop-shadow(0 .5vw 1vw #000A); }
		.ruf { font-size: 2.8vw; font-style: italic; margin: 0; text-shadow: 0 .3vw 1vw #000; }
		.bewegt .wappen { animation: wucht .7s .9s cubic-bezier(.2, 1.6, .4, 1) both; }
		.bewegt .ruf { animation: auf .5s 1.5s ease-out both; }
		.stand { font-size: 2.6vw; margin: 0; padding: .6vh 2vw; border-radius: 99vw; background: #000B; }
		.stand strong { font-size: 4vw; font-variant-numeric: tabular-nums; margin: 0 1vw; color: #FFC940; }
		.bewegt .tor { animation: wucht .7s .75s cubic-bezier(.2, 1.6, .4, 1) both; }
		.bewegt .wer, .bewegt .stand { animation: auf .5s 1.2s ease-out both; }
		@keyframes wucht { from { transform: scale(.2) rotate(-6deg); opacity: 0; } }
		@keyframes auf { from { transform: translateY(4vh); opacity: 0; } }
		@media (prefers-reduced-motion: reduce) { .tor, .wer, .stand, .wappen, .ruf { animation: none !important; } }
	`;

	declare ereignis?: string;
	declare mannschaft?: string;
	declare heim?: string;
	declare gast?: string;
	declare stand?: string;
	/** Bild-Id des Wappens; ohne Bild ein Kreis mit Kürzel in der Vereinsfarbe (FA-815). */
	declare wappen?: string;
	declare kuerzel?: string;
	declare farbe?: string;
	declare schrift?: string;
	declare ruf?: string;
	declare ruhig: boolean;
	declare private zeigt: boolean;
	declare private bewegt: boolean;
	private gezeigt?: string;
	private ende?: number;
	private buehne?: Buehne;

	override willUpdate(): void {
		if (!this.ereignis || this.ereignis === this.gezeigt) return;
		this.gezeigt = this.ereignis;
		this.zeigt = true;
		this.bewegt = !this.ruhig && !matchMedia("(prefers-reduced-motion: reduce)").matches;
		this.abraeumen();
		clearTimeout(this.ende);
		this.ende = window.setTimeout(() => { this.zeigt = false; this.abraeumen(); }, 7_000);
		if (this.bewegt) void this.updateComplete.then(() => this.spielen(this.gezeigt!));
	}

	private async spielen(ereignis: string): Promise<void> {
		try {
			const { Buehne } = await import("./buehne.ts");   // three.js erst beim ersten Tor
			const flaeche = this.renderRoot.querySelector("canvas");
			if (!flaeche || ereignis !== this.gezeigt || !this.zeigt) return;
			this.buehne = new Buehne(flaeche);
		} catch { this.bewegt = false; }   // ohne WebGL die ruhige Fassung
	}

	private abraeumen(): void { this.buehne?.schliessen(); this.buehne = undefined; }

	override connectedCallback(): void { super.connectedCallback(); void import("./buehne.ts").catch(() => undefined); }

	override disconnectedCallback(): void { super.disconnectedCallback(); clearTimeout(this.ende); this.abraeumen(); }

	private zeichen(): TemplateResult | typeof nothing {
		if (this.wappen) return html`<img class="wappen" src=${`wappen/${this.wappen}`} alt="" />`;
		return this.kuerzel ? html`<svg class="wappen" viewBox="0 0 40 40" aria-hidden="true"><circle cx="20" cy="20" r="19" fill=${this.farbe ?? "#1D5C3A"} stroke="#fff" /><text x="20" y="21" fill=${this.schrift ?? "#fff"} font-size="13" font-weight="800" text-anchor="middle" dominant-baseline="middle">${this.kuerzel}</text></svg>` : nothing;
	}

	protected override render(): TemplateResult | typeof nothing {
		if (!this.zeigt) return nothing;
		const [h, g] = (this.stand ?? "").split(":");
		return html`<div class=${`jubel ${this.bewegt ? "bewegt" : "ruhig"}`} role="status">
			${this.bewegt ? html`<canvas aria-hidden="true"></canvas>` : nothing}
			<div class="text">${this.zeichen()}<p class="tor">TOR!</p><p class="wer">${this.mannschaft}</p>${this.ruf && this.mannschaft ? html`<p class="ruf">„${this.ruf}“</p>` : nothing}<p class="stand">${this.heim} <strong>${h}:${g}</strong> ${this.gast}</p></div>
		</div>`;
	}
}

if (!customElements.get("tor-animation")) customElements.define("tor-animation", TorAnimation);
