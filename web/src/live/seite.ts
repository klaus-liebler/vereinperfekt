// Gemeinsames von Turnier (turnier.ts) und Lauf (lauf.ts).
import { html, nothing, type TemplateResult } from "lit";
import type { Neu, Verbindung } from "./daten.ts";

/** Was eine Art von Veranstaltung zur Live-Seite beisteuert; Kopf, Verbindung und Hinweise macht main.ts. */
export interface Ansichten {
	/** Ansicht aus der Adresse hinter #; Unbekanntes führt auf die erste. */
	waehlen(ziel: string): void;
	/** Pakete, die gerade zu sehen sind, ohne „start“. */
	pakete(): string[];
	kopf(): string;
	reiter(): TemplateResult;
	inhalt(): TemplateResult;
	/** Text zum Vorlesen, leer ohne Neues. */
	ansage(neu: Neu[]): string;
}

export interface Umgebung {
	verbindung: Verbindung;
	/** Nach einer Eingabe: andere Pakete abonnieren und neu zeichnen. */
	geaendert(): void;
	/** Name im Gerätespeicher, je Veranstaltung eigener. */
	speicher(name: string): string;
}

export const laden = () => html`<p>Wird geladen …</p>`;

export const reiter = (ziel: string, text: string, an: boolean) => html`<a href=${`#${ziel}`} aria-current=${an ? "page" : nothing}>${text}</a>`;

export const unterwahl = (ziele: [string, string][], an: string, name: string) =>
	ziele.length > 1 ? html`<nav class="unterwahl" aria-label=${name}>${ziele.map(([z, t]) => reiter(z, t, z === an))}</nav>` : nothing;

export const datum = (iso: string) => new Date(`${iso}T12:00`).toLocaleDateString("de-DE", { weekday: "long", day: "numeric", month: "long" });

// Der Speicher kann gesperrt sein (privates Fenster); dann merkt sich die Seite nichts.
export function lesen(name: string): string { try { return localStorage.getItem(name) ?? ""; } catch { return ""; } }
export function schreiben(name: string, wert: string): void { try { localStorage.setItem(name, wert); } catch { /* gesperrt */ } }
