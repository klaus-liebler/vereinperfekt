// Zählt eine geheime Abstimmung unabhängig von VereinPerfekt nach (FA-1202, WK-1121): node werkzeuge/stimmen-nachzaehlen.mjs stimmzettel-….json
// Die Datei holt die Versammlungsleitung unter „Stimmzettel als Datei“. Braucht nur Node ab Version 20, keine Pakete und kein Netz.
import { readFile } from 'node:fs/promises';
import { webcrypto as crypto } from 'node:crypto';

const datei = process.argv[2];
if (!datei) { console.error('Aufruf: node stimmen-nachzaehlen.mjs <Datei>'); process.exit(2); }
const d = JSON.parse(await readFile(datei, 'utf8'));
const bytes = (t) => Buffer.from(t, 'base64');
const schluessel = await crypto.subtle.importKey('spki', bytes(d.schluessel), { name: 'RSA-PSS', hash: 'SHA-384' }, false, ['verify']);
const fehler = [], nummern = new Set();
for (const [i, n] of d.nachweise.entries()) {
    if (nummern.has(n.nummer)) { fehler.push(`Nummer ${i + 1} kommt doppelt vor`); }
    nummern.add(n.nummer);
    if (!await crypto.subtle.verify({ name: 'RSA-PSS', saltLength: 48 }, schluessel, bytes(n.unterschrift), bytes(n.nummer))) { fehler.push(`Nummer ${i + 1} hat keine gültige Unterschrift`); }
}
if (d.stimmzettel.length !== d.nachweise.length) { fehler.push(`${d.stimmzettel.length} Stimmzettel, aber ${d.nachweise.length} Nummern`); }
if (d.nachweise.length > d.ausgegeben) { fehler.push(`${d.nachweise.length} Stimmen, aber nur ${d.ausgegeben} ausgegebene Stimmzettel`); }

const zahlen = new Map(d.antworten.map((a) => [a.id, 0]));
for (const [i, z] of d.stimmzettel.entries()) {
    if (z.length < 1 || z.length > d.hoechstens || new Set(z).size !== z.length || z.some((o) => !zahlen.has(o))) { fehler.push(`Stimmzettel ${i + 1} ist ungültig ausgefüllt`); continue; }
    z.forEach((o) => zahlen.set(o, zahlen.get(o) + 1));
}
console.log(`${d.versammlung}, ${d.datum}\n${d.abstimmung}\n${d.ausgegeben} Stimmzettel ausgegeben, ${d.nachweise.length} abgegeben`);
for (const a of d.antworten) {
    console.log(`  ${a.text}: ${zahlen.get(a.id)}`);
    if (zahlen.get(a.id) !== a.stimmen) { fehler.push(`„${a.text}“: eingetragen ${a.stimmen}, nachgezählt ${zahlen.get(a.id)}`); }
}
console.log(fehler.length === 0 ? 'Das Ergebnis stimmt.' : `Das Ergebnis stimmt NICHT:\n- ${fehler.join('\n- ')}`);
process.exit(fehler.length === 0 ? 0 : 1);
