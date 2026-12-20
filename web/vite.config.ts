import { createHash } from "node:crypto";
import { readdirSync, readFileSync, writeFileSync } from "node:fs";
import path from "node:path";
import { defineConfig, type Plugin } from "vite";

// Baut die Live-Seite (FA-906) als gewöhnliche Dateien mit Prüfsumme im Namen nach wwwroot/live: Der Webschutz erlaubt keine Inline-Skripte,
// deshalb keine Einzeldatei wie in Podium. Das Ergebnis wird eingecheckt, damit „dotnet build“ ohne Node läuft.
// Entwicklung: VereinPerfekt starten, „npm run dev“, dann http://localhost:5174/live/<Code> öffnen.
const BACKEND = process.env.VEREINPERFEKT_BACKEND ?? "http://localhost:5310";
const hier = import.meta.dirname;

/** Merkt sich, aus welcher Quelle gebaut wurde; ein Test vergleicht das mit dem eingecheckten Stand. */
const quellenstand: Plugin = {
	name: "quellenstand",
	closeBundle() {
		const dateien = ["index.html", "package.json", "vite.config.ts",
			...readdirSync(path.join(hier, "src"), { recursive: true, encoding: "utf8" }).filter((d) => /\.(ts|css)$/.test(d)).map((d) => `src/${d.replaceAll("\\", "/")}`)].sort();
		const pruefsumme = createHash("sha256");
		for (const d of dateien) pruefsumme.update(`${d}\n${readFileSync(path.join(hier, d), "utf8").replaceAll("\r\n", "\n")}\n`);
		writeFileSync(path.join(hier, "gebaut.sha256"), `${pruefsumme.digest("hex")}\n`);
	},
};

export default defineConfig({
	base: "./",
	plugins: [quellenstand],
	build: {
		target: "es2022",
		outDir: path.join(hier, "..", "src", "VereinPerfekt.Web", "wwwroot", "live"),
		emptyOutDir: true,
		modulePreload: { polyfill: false },
	},
	server: {
		port: 5174,
		proxy: { "^/live/[^/]+/(verzeichnis|daten|meldungen)": { target: BACKEND, changeOrigin: true } },
	},
});
