// Ergebnisse eines Turniers (FA-906): laufende Spiele, Gruppen, Endrunde, Spielplan, eigene Mannschaft.
import { html, nothing, type TemplateResult } from "lit";
import type { Neu } from "./daten.ts";
import { type Ansichten, datum, laden, lesen, reiter, schreiben, type Umgebung, unterwahl } from "./seite.ts";

interface Spiel {
	nr: number; runde: string; feld: number; zeit: string; heim: string; gast: string;
	toreHeim?: number; toreGast?: number; laeuft: boolean; korrigiert: boolean;
	unterbrochen: boolean; uhrAb?: number; uhrStand?: number; spaeter?: string;
}
interface Zeile { platz: number; name: string; spiele: number; tore: number; gegentore: number; punkte: number; gleichstand: boolean }
interface Zeichen { bild?: string; kuerzel: string; farbe: string; schrift: string; ruf?: string }
interface Start {
	name: string; ort: string; datum: string; beginn: string; phase: string; rangliste: boolean; felder: number; gruppen: string[];
	endrunde: boolean; mannschaften: string[]; jetzt: Spiel[]; zeichen?: Record<string, Zeichen>; dauer: number; entfallen?: string[]; einzel?: boolean;
}
interface Spiele { spiele: Spiel[]; tabelle?: Zeile[]; vorschau?: { runde: string; heim: string; gast: string }[] }

/** Wappen je Mannschaft aus dem Startpaket; der Name steht immer daneben (FA-815). */
let zeichen: Record<string, Zeichen> = {};
const mitWappen = (name: string) => {
	const z = zeichen[name];
	return html`${!z ? nothing : z.bild ? html`<img class="wappen" src=${`../wappen/${z.bild}`} alt="" loading="lazy" />`
		: html`<svg class="wappen" viewBox="0 0 40 40" aria-hidden="true"><circle cx="20" cy="20" r="19" fill=${z.farbe} /><text x="20" y="21" fill=${z.schrift} font-size="13" font-weight="800" text-anchor="middle" dominant-baseline="middle">${z.kuerzel}</text></svg>`} ${name}`;
};

export class Turnier implements Ansichten {
	private ansicht = "jetzt";
	private meine: string;
	private readonly merkname: string;

	constructor(private readonly u: Umgebung) {
		this.merkname = u.speicher("mannschaft");
		this.meine = lesen(this.merkname);
	}

	private get start(): Start { return this.u.verbindung.paket<Start>("start")!; }

	private spiele(name: string): Spiele | undefined {
		const spiele = this.u.verbindung.liste<Spiel>(name, "spiele");
		return spiele && { ...this.u.verbindung.paket<Spiele>(name)!, spiele };
	}

	waehlen(ziel: string): void { this.ansicht = /^(endrunde|spielplan|gruppe-.+|feld-\d+)$/.test(ziel) ? ziel : "jetzt"; }

	pakete(): string[] { return this.ansicht !== "jetzt" ? [this.ansicht] : this.meine ? ["spielplan"] : []; }

	kopf(): string { return `${datum(this.start.datum)}, ab ${this.start.beginn} Uhr · ${this.start.ort} · ${this.start.phase}`; }

	reiter(): TemplateResult {
		const a = this.ansicht, start = this.start;
		return html`
			${reiter("jetzt", "Jetzt", a === "jetzt")}
			${start.gruppen.length ? reiter(`gruppe-${start.gruppen[0]}`, start.rangliste ? "Tabellen" : "Gruppen", a.startsWith("gruppe-")) : nothing}
			${start.endrunde ? reiter("endrunde", "Endrunde", a === "endrunde") : nothing}
			${reiter("spielplan", "Spielplan", a === "spielplan" || a.startsWith("feld-"))}`;
	}

	inhalt(): TemplateResult {
		const a = this.ansicht;
		zeichen = this.start.zeichen ?? {};
		return a === "jetzt" ? this.jetzt() : a.startsWith("gruppe-") ? this.gruppe(a) : a === "endrunde" ? this.endrunde() : this.plan(a);
	}

	ansage(neu: Neu[]): string {
		const spiele = [...new Map(neu.flatMap((n) => neueErgebnisse(n.alt as Spiele | undefined, n.neu as Spiele)).map((s) => [s.nr, s])).values()];
		return spiele.length > 3 ? `${spiele.length} neue Ergebnisse.` : spiele.map((s) => `Neues Ergebnis: ${s.heim} gegen ${s.gast} ${s.toreHeim} zu ${s.toreGast}.`).join(" ");
	}

	private merken(e: Event): void {
		this.meine = (e.target as HTMLSelectElement).value;
		schreiben(this.merkname, this.meine);
		this.u.geaendert();
	}

	private jetzt(): TemplateResult {
		const start = this.start;
		const eigene = this.meine && start.mannschaften.includes(this.meine) ? this.meine : "";
		const meineSpiele = eigene ? this.spiele("spielplan")?.spiele.filter((s) => s.heim === eigene || s.gast === eigene) : undefined;
		return html`
			<h2 tabindex="-1">Jetzt auf den Feldern</h2>
			${start.jetzt.length ? spielliste(start.jetzt, eigene, true) : html`<p>${start.gruppen.length ? "Alle Spiele sind beendet." : "Der Spielplan entsteht mit der Auslosung."}</p>`}
			${entfallen(start)}
			${start.mannschaften.length ? html`
				<h2>${start.einzel ? "Startplatz verfolgen" : "Meine Mannschaft"}</h2>
				<label>${start.einzel ? "Name oder Startnummer" : "Mannschaft"} merken (nur auf diesem Gerät)
					<select @change=${(e: Event) => this.merken(e)}>
						<option value="" ?selected=${!eigene}>keine</option>
						${start.mannschaften.map((m) => html`<option value=${m} ?selected=${m === eigene}>${m}</option>`)}
					</select>
				</label>
				${zeichen[eigene]?.ruf ? html`<p class="ruf">${mitWappen(eigene)}: „${zeichen[eigene].ruf}“</p>` : nothing}
				${eigene ? meineSpiele ? spielliste(meineSpiele, eigene) : laden() : nothing}` : nothing}`;
	}

	private gruppe(name: string): TemplateResult {
		const start = this.start, p = this.spiele(name);
		return html`
			<h2 tabindex="-1">Gruppe ${name.slice(7)}</h2>
			${unterwahl(start.gruppen.map((g) => [`gruppe-${g}`, `Gruppe ${g}`]), name, "Gruppe wählen")}
			${!p ? laden() : html`
				${p.tabelle ? tabelle(p.tabelle, this.meine, `Tabelle Gruppe ${name.slice(7)}`, start.einzel) : html`<p>Bei diesem Turnier gibt es keine öffentliche Tabelle. Im Mittelpunkt steht das Spielen.</p>`}
				${spielliste(p.spiele, this.meine)}`}`;
	}

	private endrunde(): TemplateResult {
		const p = this.spiele("endrunde");
		return html`
			<h2 tabindex="-1">Endrunde</h2>
			${!p ? laden() : html`
				${p.vorschau ? html`<p>Nach aktuellem Stand, noch nicht endgültig:</p><ul class="spiele">${p.vorschau.map((s) => html`<li><small>${s.runde}</small><span>${mitWappen(s.heim)} – ${mitWappen(s.gast)}</span></li>`)}</ul>` : nothing}
				${p.spiele.length ? spielliste(p.spiele, this.meine) : nothing}`}`;
	}

	private plan(name: string): TemplateResult {
		const start = this.start, p: Spiele | undefined = this.spiele(name);
		const felder = Array.from({ length: start.felder }, (_, i) => [`feld-${i + 1}`, `Feld ${i + 1}`] as [string, string]);
		return html`
			<h2 tabindex="-1">Spielplan</h2>
			${unterwahl([["spielplan", "alle Felder"], ...felder], name, "Feld wählen")}
			${!p ? laden() : p.spiele.length ? spielliste(p.spiele, this.meine) : html`<p>Der Spielplan entsteht mit der Auslosung.</p>`}
			${entfallen(start)}`;
	}
}

/** Nach einem Rückzug (FA-820). */
const entfallen = (s: Start) => s.entfallen ? html`<p>Entfällt nach Rückzug: ${s.entfallen.join(", ")}.</p>` : nothing;

/** Laufende Spieluhr (FA-816): zählt auf dem Gerät weiter, ohne dass der Server etwas senden muss. */
class Spieluhr extends HTMLElement {
	static readonly observedAttributes = ["ab", "stand"];
	private takt = 0;
	connectedCallback(): void { this.zeigen(); this.takt = window.setInterval(() => this.zeigen(), 1000); }
	disconnectedCallback(): void { clearInterval(this.takt); }
	attributeChangedCallback(): void { this.zeigen(); }
	private zeigen(): void {
		const ab = Number(this.getAttribute("ab")), s = Math.max(0, ab ? Math.floor((Date.now() - ab) / 1000) : Number(this.getAttribute("stand")));
		this.textContent = `${Math.floor(s / 60)}:${String(s % 60).padStart(2, "0")}`;
	}
}
customElements.define("spiel-uhr", Spieluhr);

const spielliste = (spiele: Spiel[], meine: string, felder = false) => html`
	<ul class="spiele">${spiele.map((s) => html`
		<li class=${`${s.laeuft ? "laeuft" : ""} ${meine && (s.heim === meine || s.gast === meine) ? "meine" : ""}`}>
			<small>${s.zeit} Uhr${s.spaeter ? html`, <b>voraussichtlich ${s.spaeter}</b>` : nothing} · ${felder ? html`<a href=${`#feld-${s.feld}`}>Feld ${s.feld}</a>` : `Feld ${s.feld}`} · ${s.runde}</small>
			<span>${mitWappen(s.heim)} – ${mitWappen(s.gast)}</span>
			${s.toreHeim === undefined ? nothing : html`<strong>${s.toreHeim}:${s.toreGast}</strong>`}
			${s.laeuft ? html`<em>${s.unterbrochen ? "unterbrochen" : "läuft"} · <spiel-uhr ab=${s.uhrAb ?? ""} stand=${s.uhrStand ?? 0}></spiel-uhr></em>` : s.korrigiert ? html`<em>korrigiert</em>` : nothing}
		</li>`)}</ul>`;

const tabelle = (zeilen: NonNullable<Spiele["tabelle"]>, meine: string, titel: string, einzel = false) => html`
	<table>
		<caption class="unsichtbar">${titel}</caption>
		<thead><tr><th scope="col"><abbr title="Platz">Pl.</abbr></th><th scope="col">${einzel ? "Name" : "Mannschaft"}</th><th scope="col"><abbr title="Spiele">Sp.</abbr></th><th scope="col">Tore</th><th scope="col"><abbr title="Punkte">Pkt.</abbr></th></tr></thead>
		<tbody>${zeilen.map((z) => html`<tr class=${z.name === meine ? "meine" : ""}><td>${z.platz}</td><th scope="row">${mitWappen(z.name)}</th><td>${z.spiele}</td><td>${z.tore}:${z.gegentore}</td><td>${z.punkte.toLocaleString("de-DE")}</td></tr>`)}</tbody>
	</table>`;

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
