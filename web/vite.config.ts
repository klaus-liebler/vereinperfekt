import { createHash } from "node:crypto";
import { readdirSync, readFileSync, writeFileSync } from "node:fs";
import path from "node:path";
import { defineConfig, type Plugin } from "vite";

// Vier Programme, jedes in seinen eigenen Ordner unter wwwroot (Auswahl mit „--mode“):
//   live     Live-Seite für Zuschauer (FA-906), klein (NFA-19)
//   regie    Medienpult der Halle (Modul 26)
//   monitor  Toranimation des Monitors mit three.js (FA-913), als Modul mit festem Namen von der Blazor-Seite geladen
//   qr       QR-Leser für den Einlass am iPhone (jsQR, Apache-2.0), lädt einlass.js bei Bedarf
// Gewöhnliche Dateien statt einer Einzeldatei wie in Podium: Der Webschutz erlaubt keine Inline-Skripte. Das Ergebnis wird eingecheckt, damit
// „dotnet build“ ohne Node läuft. Entwicklung: VereinPerfekt starten, „npm run dev“, dann http://localhost:5174/live/<Code> öffnen.
const BACKEND = process.env.VEREINPERFEKT_BACKEND ?? "http://localhost:5310";
const hier = import.meta.dirname;

/** Merkt sich, aus welcher Quelle gebaut wurde; ein Test vergleicht das mit dem eingecheckten Stand. */
const quellenstand: Plugin = {
	name: "quellenstand",
	closeBundle() {
		const dateien = ["index.html", "package.json", "vite.config.ts",
			...readdirSync(path.join(hier, "src"), { recursive: true, encoding: "utf8" }).filter((d) => /\.(ts|css|html)$/.test(d)).map((d) => `src/${d.replaceAll("\\", "/")}`)].sort();
		const pruefsumme = createHash("sha256");
		for (const d of dateien) pruefsumme.update(`${d}\n${readFileSync(path.join(hier, d), "utf8").replaceAll("\r\n", "\n")}\n`);
		writeFileSync(path.join(hier, "gebaut.sha256"), `${pruefsumme.digest("hex")}\n`);
	},
};

export default defineConfig(({ mode }) => {
	const programm = mode === "regie" || mode === "monitor" || mode === "qr" ? mode : "live";
	return {
		root: programm === "regie" ? path.join(hier, "src", "regie") : hier,
		base: "./",
		plugins: [quellenstand],
		define: { "process.env.NODE_ENV": JSON.stringify("production") },
		build: {
			target: "es2022",
			outDir: path.join(hier, "..", "src", "VereinPerfekt.Web", "wwwroot", programm),
			emptyOutDir: true,
			modulePreload: { polyfill: false },
			chunkSizeWarningLimit: 600,
			...(programm === "monitor" ? { lib: { entry: path.join(hier, "src", "monitor", "tor.ts"), formats: ["es" as const], fileName: () => "tor.js" } } : {}),
			...(programm === "qr" ? { lib: { entry: path.join(hier, "src", "qr", "leser.ts"), formats: ["es" as const], fileName: () => "leser.js" }, rollupOptions: { output: { banner: "/*! enthält jsQR 1.4.0, Copyright Cosmo Wolfe, Apache License 2.0, http://www.apache.org/licenses/LICENSE-2.0 */" } } } : {}),
		},
		server: {
			port: 5174,
			proxy: { "^/live/[^/]+/(verzeichnis|daten|meldungen)": { target: BACKEND, changeOrigin: true } },
		},
	};
});
