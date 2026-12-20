import { html, LitElement, nothing, type TemplateResult } from "lit";
import { type Spiel, type Spiele, Verbindung } from "./daten.ts";
import "./live.css";

const ADRESSE = location.pathname.replace(/\/+$/, "");
const MEINE = `vp-live-mannschaft:${ADRESSE}`;

/**
 * Live-Seite für Teilnehmende und Zuschauer (FA-906 bis FA-912). Die Ansicht steht hinter # in der Adresse (z. B. #gruppe-A, #feld-2), damit
 * „Zurück“ und Teilen gehen. Ohne Schatten-DOM: eine Gestaltungsdatei, einfache Überschriftenfolge für Screenreader.
 */
class LiveSeite extends LitElement {
	private verbindung = new Verbindung(ADRESSE, (neu) => this.neues(neu));
	private ansicht = "jetzt";
	private meine = lesen(MEINE);
	private ansage = "";
	private hinweis = "";
	private hinweisBis = 0;

	protected override createRenderRoot(): HTMLElement { return this; }

	override connectedCallback(): void {
		super.connectedCallback();
		window.addEventListener("hashchange", () => { this.waehlen(); this.querySelector<HTMLElement>("h2")?.focus(); });
		window.addEventListener("keydown", (e) => this.neuladen(e));
		this.waehlen();
	}

	private waehlen(): void {
		const ziel = decodeURIComponent(location.hash.slice(1));
		this.ansicht = /^(endrunde|spielplan|gruppe-.+|feld-\d+)$/.test(ziel) ? ziel : "jetzt";
		this.abonnieren();
		this.requestUpdate();
	}

	private abonnieren(): void {
		const mehr = this.ansicht !== "jetzt" ? [this.ansicht] : this.meine ? ["spielplan"] : [];
		this.verbindung.abonnieren(["start", ...mehr]);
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

	private neues(neu: Spiel[]): void {
		if (neu.length > 3) this.ansage = `${neu.length} neue Ergebnisse.`;
		else if (neu.length > 0) this.ansage = neu.map((s) => `Neues Ergebnis: ${s.heim} gegen ${s.gast} ${s.toreHeim} zu ${s.toreGast}.`).join(" ");
		this.requestUpdate();
	}

	private merken(e: Event): void {
		this.meine = (e.target as HTMLSelectElement).value;
		schreiben(MEINE, this.meine);
		this.abonnieren();
		this.requestUpdate();
	}

	protected override render(): TemplateResult {
		const v = this.verbindung, start = v.start();
		if (v.zustand === "unbekannt") {
			return html`<main><h1>Nicht gefunden</h1><p>Diesen Live-Link gibt es nicht. Bitte den QR-Code noch einmal scannen oder bei der Turnierleitung fragen.</p></main>`;
		}
		if (!start) {
			return html`<main><h1>Live</h1><p role="status">${v.zustand === "laedt" ? "Wird geladen …" : "Keine Verbindung. Die Seite versucht es von selbst weiter."}</p></main>`;
		}
		document.title = `${start.name} – live`;
		const a = this.ansicht, gruppe = a.startsWith("gruppe-");
		return html`
			<header>
				<h1>${start.name}</h1>
				<p>${datum(start.datum)}, ab ${start.beginn} Uhr · ${start.ort} · ${start.phase}</p>
				<p class=${`stand ${v.zustand}`}><span aria-hidden="true">●</span> ${this.stand()}</p>
			</header>
			<nav aria-label="Ansichten">
				${reiter("jetzt", "Jetzt", a === "jetzt")}
				${start.gruppen.length ? reiter(`gruppe-${start.gruppen[0]}`, start.rangliste ? "Tabellen" : "Gruppen", gruppe) : nothing}
				${start.endrunde ? reiter("endrunde", "Endrunde", a === "endrunde") : nothing}
				${reiter("spielplan", "Spielplan", a === "spielplan" || a.startsWith("feld-"))}
			</nav>
			<main>${a === "jetzt" ? this.jetzt() : gruppe ? this.gruppe(a) : a === "endrunde" ? this.endrunde() : this.plan(a)}</main>
			<div class="unsichtbar" aria-live="polite">${this.ansage}</div>
			<div class="hinweis" role="status">${this.hinweis}</div>`;
	}

	private stand(): string {
		const s = Math.round((Date.now() - this.verbindung.bestaetigt) / 1000);
		const wann = s < 5 ? "gerade eben" : s < 90 ? `vor ${s} s` : `vor ${Math.round(s / 60)} Minuten`;
		return this.verbindung.zustand === "live" ? `Live – aktualisiert ${wann}` : `Verbindung unterbrochen, wird neu aufgebaut. Letzter Stand ${wann}`;
	}

	private jetzt(): TemplateResult {
		const start = this.verbindung.start()!;
		const eigene = this.meine && start.mannschaften.includes(this.meine) ? this.meine : "";
		const meineSpiele = eigene ? this.verbindung.spiele("spielplan")?.spiele.filter((s) => s.heim === eigene || s.gast === eigene) : undefined;
		return html`
			<h2 tabindex="-1">Jetzt auf den Feldern</h2>
			${start.jetzt.length ? spielliste(start.jetzt, eigene, true) : html`<p>${start.gruppen.length ? "Alle Spiele sind beendet." : "Der Spielplan entsteht mit der Auslosung."}</p>`}
			${start.mannschaften.length ? html`
				<h2>Meine Mannschaft</h2>
				<label>Mannschaft merken (nur auf diesem Gerät)
					<select @change=${(e: Event) => this.merken(e)}>
						<option value="" ?selected=${!eigene}>keine</option>
						${start.mannschaften.map((m) => html`<option value=${m} ?selected=${m === eigene}>${m}</option>`)}
					</select>
				</label>
				${eigene ? meineSpiele ? spielliste(meineSpiele, eigene) : laden() : nothing}` : nothing}`;
	}

	private gruppe(name: string): TemplateResult {
		const start = this.verbindung.start()!, p = this.verbindung.spiele(name);
		return html`
			<h2 tabindex="-1">Gruppe ${name.slice(7)}</h2>
			${unterwahl(start.gruppen.map((g) => [`gruppe-${g}`, `Gruppe ${g}`]), name, "Gruppe wählen")}
			${!p ? laden() : html`
				${p.tabelle ? tabelle(p.tabelle, this.meine, `Tabelle Gruppe ${name.slice(7)}`) : html`<p>Bei diesem Turnier gibt es keine öffentliche Tabelle. Im Mittelpunkt steht das Spielen.</p>`}
				${spielliste(p.spiele, this.meine)}`}`;
	}

	private endrunde(): TemplateResult {
		const p = this.verbindung.spiele("endrunde");
		return html`
			<h2 tabindex="-1">Endrunde</h2>
			${!p ? laden() : html`
				${p.vorschau ? html`<p>Nach aktuellem Stand, noch nicht endgültig:</p><ul class="spiele">${p.vorschau.map((s) => html`<li><small>${s.runde}</small><span>${s.heim} – ${s.gast}</span></li>`)}</ul>` : nothing}
				${p.spiele.length ? spielliste(p.spiele, this.meine) : nothing}`}`;
	}

	private plan(name: string): TemplateResult {
		const start = this.verbindung.start()!, p: Spiele | undefined = this.verbindung.spiele(name);
		const felder = Array.from({ length: start.felder }, (_, i) => [`feld-${i + 1}`, `Feld ${i + 1}`] as [string, string]);
		return html`
			<h2 tabindex="-1">Spielplan</h2>
			${unterwahl([["spielplan", "alle Felder"], ...felder], name, "Feld wählen")}
			${!p ? laden() : p.spiele.length ? spielliste(p.spiele, this.meine) : html`<p>Der Spielplan entsteht mit der Auslosung.</p>`}`;
	}
}

const laden = () => html`<p>Wird geladen …</p>`;

const reiter = (ziel: string, text: string, an: boolean) => html`<a href=${`#${ziel}`} aria-current=${an ? "page" : nothing}>${text}</a>`;

const unterwahl = (ziele: [string, string][], an: string, name: string) =>
	ziele.length > 1 ? html`<nav class="unterwahl" aria-label=${name}>${ziele.map(([z, t]) => reiter(z, t, z === an))}</nav>` : nothing;

const spielliste = (spiele: Spiel[], meine: string, felder = false) => html`
	<ul class="spiele">${spiele.map((s) => html`
		<li class=${`${s.laeuft ? "laeuft" : ""} ${meine && (s.heim === meine || s.gast === meine) ? "meine" : ""}`}>
			<small>${s.zeit} Uhr · ${felder ? html`<a href=${`#feld-${s.feld}`}>Feld ${s.feld}</a>` : `Feld ${s.feld}`} · ${s.runde}</small>
			<span>${s.heim} – ${s.gast}</span>
			${s.toreHeim === undefined ? nothing : html`<strong>${s.toreHeim}:${s.toreGast}</strong>`}
			${s.laeuft ? html`<em>läuft</em>` : s.korrigiert ? html`<em>korrigiert</em>` : nothing}
		</li>`)}</ul>`;

const tabelle = (zeilen: NonNullable<Spiele["tabelle"]>, meine: string, titel: string) => html`
	<table>
		<caption class="unsichtbar">${titel}</caption>
		<thead><tr><th scope="col"><abbr title="Platz">Pl.</abbr></th><th scope="col">Mannschaft</th><th scope="col"><abbr title="Spiele">Sp.</abbr></th><th scope="col">Tore</th><th scope="col"><abbr title="Punkte">Pkt.</abbr></th></tr></thead>
		<tbody>${zeilen.map((z) => html`<tr class=${z.name === meine ? "meine" : ""}><td>${z.platz}</td><th scope="row">${z.name}</th><td>${z.spiele}</td><td>${z.tore}:${z.gegentore}</td><td>${z.punkte.toLocaleString("de-DE")}</td></tr>`)}</tbody>
	</table>`;

const datum = (iso: string) => new Date(`${iso}T12:00`).toLocaleDateString("de-DE", { weekday: "long", day: "numeric", month: "long" });

// Der Speicher kann gesperrt sein (privates Fenster); dann merkt sich die Seite nichts.
function lesen(name: string): string { try { return localStorage.getItem(name) ?? ""; } catch { return ""; } }
function schreiben(name: string, wert: string): void { try { localStorage.setItem(name, wert); } catch { /* gesperrt */ } }

customElements.define("vp-live", LiveSeite);
