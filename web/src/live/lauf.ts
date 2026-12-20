// Ergebnisse eines Laufs (FA-2309): Suche nach Startnummer oder Nachname, gemerkte Nummern, Listen je Wettbewerb und Klasse.
import { html, nothing, type TemplateResult } from "lit";
import type { Neu } from "./daten.ts";
import { type Ansichten, datum, laden, lesen, reiter, schreiben, type Umgebung } from "./seite.ts";

interface Wettbewerb { nr: number; name: string; beginn: string; rangliste: boolean; vorlaeufig: boolean; ergebnisse: number; klassen: { paket: string; name: string }[] }
interface Start { name: string; ort: string; datum: string; beginn: string; wettbewerbe: Wettbewerb[] }
interface Zeile { nr: number; wer: string; verein?: string; klasse: string; ergebnis: string; gesamt?: number; platz?: number; w?: number }

const NUMMERN_JE_BLOCK = 250;   // wie Laufzuschnitt.NummernJeBlock
const MERKEN_HOECHSTENS = 10;
const TREFFER_HOECHSTENS = 30;

/** Wie Suchtext.Normalisieren auf dem Server. */
const normal = (t: string) => t.trim().toLowerCase().replace(/ä/g, "ae").replace(/ö/g, "oe").replace(/ü/g, "ue").replace(/ß/g, "ss").normalize("NFD").replace(/\p{Mn}/gu, "");
const block = (nr: number) => `nr-${Math.floor((nr - 1) / NUMMERN_JE_BLOCK)}`;

export class Lauf implements Ansichten {
	private ansicht = "suche";
	private suche = "";
	private meine: number[];
	private warten?: number;
	private readonly merkname: string;

	constructor(private readonly u: Umgebung) {
		this.merkname = u.speicher("startnummern");
		this.meine = lesen(this.merkname).split(",").map(Number).filter((n) => n > 0).slice(0, MERKEN_HOECHSTENS);
	}

	private get start(): Start { return this.u.verbindung.paket<Start>("start")!; }

	waehlen(ziel: string): void { this.ansicht = /^w\d+(-.+)?$/.test(ziel) ? ziel : "suche"; }

	pakete(): string[] {
		if (this.ansicht !== "suche") return [this.klasse()].filter((k) => k !== undefined);
		return [...new Set([...this.meine.map(block), ...this.suchpaket()])];
	}

	kopf(): string { return `${datum(this.start.datum)}, ab ${this.start.beginn} Uhr · ${this.start.ort}`; }

	reiter(): TemplateResult {
		const w = this.wettbewerb();
		return html`${reiter("suche", "Suche", !w)}${this.start.wettbewerbe.map((x) => reiter(`w${x.nr}`, x.name, x === w))}`;
	}

	ansage(neu: Neu[]): string {
		const zeilen = neu.flatMap(({ alt, neu: n }) => {
			const [vorher, jetzt] = [alt, n].map((p) => (p as { zeilen?: Zeile[] } | undefined)?.zeilen);
			if (!vorher || !jetzt) return [];
			const bekannt = new Map(vorher.map((z) => [z.nr, z.ergebnis]));
			return jetzt.filter((z) => bekannt.get(z.nr) !== z.ergebnis && (this.ansicht !== "suche" || this.meine.includes(z.nr)));
		});
		const einzeln = [...new Map(zeilen.map((z) => [z.nr, z])).values()];
		return einzeln.length > 3 ? `${einzeln.length} neue Ergebnisse.` : einzeln.map((z) => `Neues Ergebnis: ${z.wer}, ${z.ergebnis}.`).join(" ");
	}

	inhalt(): TemplateResult { return this.ansicht === "suche" ? this.suchen() : this.liste(); }

	// ---- Suche ----

	private suchpaket(): string[] {
		const s = normal(this.suche);
		if (/^\d+$/.test(s)) return Number(s) > 0 ? [block(Number(s))] : [];
		return s.length < 2 ? [] : [`name-${/^[a-z]/.test(s) ? s[0] : "andere"}`];
	}

	/** undefined, solange geladen wird; leer, wenn es das Paket nicht gibt. */
	private zeilen(paket: string): Zeile[] | undefined {
		return this.u.verbindung.fehlt(paket) ? [] : this.u.verbindung.liste<Zeile>(paket, "zeilen");
	}

	private suchen(): TemplateResult {
		const s = normal(this.suche), [paket] = this.suchpaket();
		const alle = paket ? this.zeilen(paket) : [];
		const treffer = alle?.filter((z) => paket!.startsWith("nr-") ? z.nr === Number(s) : ` ${normal(z.wer)}`.includes(` ${s}`));
		return html`
			<h2 tabindex="-1">Ergebnis suchen</h2>
			<label>Startnummer oder Nachname
				<input type="search" autocomplete="off" .value=${this.suche} @input=${(e: Event) => this.tippen((e.target as HTMLInputElement).value)}>
			</label>
			<div role="status">${!paket ? nothing : !treffer ? laden() : treffer.length === 0
				? html`<p>Noch kein Ergebnis. Namen stehen hier nur mit Einwilligung; mit der Startnummer klappt es immer.</p>`
				: treffer.length > TREFFER_HOECHSTENS ? html`<p>${treffer.length} Treffer, gezeigt werden ${TREFFER_HOECHSTENS}. Bitte genauer suchen.</p>` : nothing}</div>
			${treffer?.length ? this.karten(treffer.slice(0, TREFFER_HOECHSTENS)) : nothing}
			<h2>Meine Startnummern</h2>
			${this.meine.length === 0 ? html`<p>Merken Sie sich Nummern aus der Suche, dann stehen die Ergebnisse hier. Das bleibt nur auf diesem Gerät.</p>` : this.karten(this.meine.map((nr) =>
				this.zeilen(block(nr))?.find((z) => z.nr === nr) ?? { nr, wer: `Startnr. ${nr}`, klasse: "", ergebnis: this.zeilen(block(nr)) ? "noch kein Ergebnis" : "wird geladen …" }))}
			${/^\d+$/.test(s) && Number(s) > 0 && treffer?.length === 0 && !this.meine.includes(Number(s)) ? html`<p><button type="button" @click=${() => this.merken(Number(s))}>Startnummer ${Number(s)} schon jetzt merken</button></p>` : nothing}`;
	}

	private tippen(wert: string): void {
		this.suche = wert;
		clearTimeout(this.warten);
		this.warten = window.setTimeout(() => this.u.geaendert(), 300);
	}

	private merken(nr: number): void {
		this.meine = this.meine.includes(nr) ? this.meine.filter((n) => n !== nr) : [...this.meine, nr].slice(-MERKEN_HOECHSTENS);
		schreiben(this.merkname, this.meine.join());
		this.u.geaendert();
	}

	private karten(zeilen: Zeile[]): TemplateResult {
		return html`<ul class="spiele">${zeilen.map((z) => html`
			<li>
				<small>${z.w ? html`<a href=${`#w${z.w}`}>${this.start.wettbewerbe.find((w) => w.nr === z.w)?.name}</a> · ${z.klasse} · ` : nothing}Startnr. ${z.nr}</small>
				<span>${z.wer}${z.verein ? html`<br>${z.verein}` : nothing}${z.platz ? html`<br>Platz ${z.platz} in ${z.klasse}${z.gesamt ? `, gesamt ${z.gesamt}` : ""}` : nothing}</span>
				<strong>${z.ergebnis}</strong>
				<button type="button" aria-label=${`${z.wer} ${this.meine.includes(z.nr) ? "nicht mehr merken" : "merken"}`} @click=${() => this.merken(z.nr)}>${this.meine.includes(z.nr) ? "Nicht mehr merken" : "Merken"}</button>
			</li>`)}</ul>`;
	}

	// ---- Listen ----

	private wettbewerb(): Wettbewerb | undefined {
		const nr = Number(/^w(\d+)/.exec(this.ansicht)?.[1] ?? 0);
		return this.start.wettbewerbe.find((w) => w.nr === nr);
	}

	private klasse(): string | undefined {
		const k = this.wettbewerb()?.klassen;
		return (k?.find((x) => x.paket === this.ansicht) ?? k?.[0])?.paket;
	}

	private liste(): TemplateResult {
		const w = this.wettbewerb(), paket = this.klasse();
		if (!w) return html`<h2 tabindex="-1">Nicht gefunden</h2><p>Diesen Wettbewerb gibt es nicht (mehr).</p>`;
		const zeilen = paket ? this.zeilen(paket) : [];
		const name = w.klassen.find((k) => k.paket === paket)?.name ?? "";
		return html`
			<h2 tabindex="-1">${w.name}</h2>
			<p>Start ${w.beginn} Uhr, ${w.ergebnisse} im Ziel${w.vorlaeufig && w.ergebnisse ? html`. <strong>Vorläufig</strong>, noch nicht geprüft.` : "."}</p>
			${w.klassen.length > 1 ? html`
				<label>Wertung
					<select @change=${(e: Event) => { location.hash = (e.target as HTMLSelectElement).value; }}>
						${w.klassen.map((k) => html`<option value=${k.paket} ?selected=${k.paket === paket}>${k.name}</option>`)}
					</select>
				</label>` : nothing}
			${!zeilen ? laden() : zeilen.length === 0 ? html`<p>Noch keine Ergebnisse.</p>` : this.tabelle(zeilen, w, name)}`;
	}

	private tabelle(zeilen: Zeile[], w: Wettbewerb, name: string): TemplateResult {
		const gesamt = zeilen.some((z) => z.klasse !== name);
		return html`
			${w.rangliste ? nothing : html`<p>Hier gibt es keine Rangliste: Alle, die im Ziel sind, haben es geschafft.</p>`}
			<table>
				<caption class="unsichtbar">${w.name} ${w.rangliste ? name : ""}</caption>
				<thead><tr>${w.rangliste ? html`<th scope="col"><abbr title="Platz">Pl.</abbr></th>` : nothing}<th scope="col"><abbr title="Startnummer">Nr.</abbr></th><th scope="col">Name</th><th scope="col">Ergebnis</th></tr></thead>
				<tbody>${zeilen.map((z) => html`<tr class=${this.meine.includes(z.nr) ? "meine" : ""}>
					${w.rangliste ? html`<td>${(gesamt ? z.gesamt : z.platz) ?? ""}</td>` : nothing}<td>${z.nr}</td>
					<th scope="row">${z.wer}${z.verein || (gesamt && w.rangliste) ? html`<br><small>${[gesamt && w.rangliste ? z.klasse : "", z.verein].filter(Boolean).join(" · ")}</small>` : nothing}</th><td>${z.ergebnis}</td></tr>`)}</tbody>
			</table>
			${w.rangliste && zeilen.some((z) => !z.platz) ? html`<p>Bei Kindern bis 11 Jahre nennen wir weder Platz noch Zeit.</p>` : nothing}`;
	}
}
