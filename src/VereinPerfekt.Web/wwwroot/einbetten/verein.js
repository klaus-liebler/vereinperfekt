/*
 * VereinPerfekt – Web-Komponente <verein-mitgliedsantrag> (FA-211).
 * Einbinden:
 *   <script src="https://verein.example.org/einbetten/verein.js" defer></script>
 *   <verein-mitgliedsantrag abteilung="fussball" farbe="#0b6e4f"></verein-mitgliedsantrag>
 *   <verein-karten code="…"></verein-karten> zeigt Platzwahl und Kartenkauf; den Code nennt die Seite des Kartenverkaufs.
 * Attribute: abteilung (Schlüssel oder Id, vorgewählt), farbe (#rgb/#rrggbb), quelle (typo3, wordpress, …), server (sonst Herkunft dieses Skripts),
 *   ohne-titel (wenn die Seite selbst schon eine Überschrift zeigt).
 * Gestaltung von außen über CSS-Variablen: --vp-farbe, --vp-schrift, --vp-rand, --vp-radius.
 * Kein Cookie, kein Tracking, keine Daten im Browser gespeichert. Die Website selbst sieht die Eingaben nicht (Shadow DOM, direkte Übertragung).
 * Lizenz: EUPL-1.2
 */
(() => {
  'use strict';
  if (customElements.get('verein-mitgliedsantrag')) { return; }

  const skriptServer = (() => {
    try { return new URL('..', document.currentScript.src).href; } catch { return location.origin; }
  })();

  const STIL = `
    :host { display:block; font-family: var(--vp-schrift, inherit); color: inherit; max-width: 42rem;
            --vp-akzent: var(--vp-farbe, #1f5f99); }
    form { display:grid; gap: 1rem; }
    fieldset { border: 1px solid var(--vp-rand, #c8c8c8); border-radius: var(--vp-radius, .5rem); padding: .75rem 1rem 1rem; margin:0; display:grid; gap:.75rem; }
    h2 { margin: 0; }
    [hidden] { display: none !important; }
    legend { font-weight: 600; padding: 0 .25rem; }
    label { display:grid; gap:.25rem; }
    .zeile { display:grid; gap:.75rem; grid-template-columns: repeat(auto-fit, minmax(12rem, 1fr)); }
    input, select, textarea { font: inherit; padding: .55rem .6rem; border: 1px solid #767676; border-radius: .35rem; min-height: 2.75rem; box-sizing: border-box; width: 100%; background: #fff; color: #111; }
    textarea { min-height: 5rem; }
    input:focus-visible, select:focus-visible, textarea:focus-visible, button:focus-visible { outline: 3px solid var(--vp-akzent); outline-offset: 2px; }
    .haken { display:flex; gap:.6rem; align-items:flex-start; }
    .haken input { width: 1.4rem; height: 1.4rem; min-height: 0; margin-top: .1rem; flex: none; accent-color: var(--vp-akzent); }
    .hilfe { font-size: .9em; color: #555; margin: 0; }
    .pflicht::after { content: " *"; color: #a00; }
    button { font: inherit; font-weight: 600; padding: .7rem 1.4rem; min-height: 2.75rem; border: 0; border-radius: .4rem; background: var(--vp-akzent); color: #fff; cursor: pointer; justify-self: start; }
    button[disabled] { opacity: .6; cursor: progress; }
    .meldung { padding: .75rem 1rem; border-radius: .4rem; margin: 0; }
    .meldung.fehler { background: #fdecea; border: 1px solid #b3261e; color: #5f1410; }
    .meldung.ok { background: #e7f4ea; border: 1px solid #1e7a34; color: #0f3d1a; }
    [aria-invalid="true"] { border-color: #b3261e; border-width: 2px; }
    .versteckt { position:absolute; left:-10000px; width:1px; height:1px; overflow:hidden; }
    a { color: var(--vp-akzent); }
    @media (prefers-reduced-motion: no-preference) { button { transition: filter .15s; } button:hover { filter: brightness(1.1); } }
  `;

  // Stile als konstruiertes Stylesheet: fällt nicht unter style-src der Content-Security-Policy (kein Inline-<style> nötig).
  let blatt = null;
  try { blatt = new CSSStyleSheet(); blatt.replaceSync(STIL); } catch { blatt = null; }

  const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (z) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[z]));

  /** Kleine Rechenaufgabe statt Captcha: SHA-256(aufgabe + ":" + n) mit führenden Nullbits. */
  async function loesen(aufgabe, nullbits) {
    const enc = new TextEncoder();
    for (let n = 0; n < 50_000_000; n++) {
      const h = new Uint8Array(await crypto.subtle.digest('SHA-256', enc.encode(aufgabe + ':' + n)));
      let ok = true;
      for (let i = 0; i < nullbits; i++) {
        if (h[i >> 3] & (0x80 >> (i & 7))) { ok = false; break; }
      }
      if (ok) { return String(n); }
    }
    return '';
  }

  function alter(geburt) {
    if (!geburt) { return null; }
    const g = new Date(geburt + 'T00:00:00'); const h = new Date();
    let a = h.getFullYear() - g.getFullYear();
    if (h.getMonth() < g.getMonth() || (h.getMonth() === g.getMonth() && h.getDate() < g.getDate())) { a--; }
    return a;
  }

  const euro = (cent) => (cent / 100).toLocaleString('de-DE', { style: 'currency', currency: 'EUR' });

  class VereinMitgliedsantrag extends HTMLElement {
    static get observedAttributes() { return ['farbe']; }

    constructor() {
      super();
      this.root = this.attachShadow({ mode: 'open' });
      if (blatt) { this.root.adoptedStyleSheets = [blatt]; }
      this.loesung = null;
    }

    get server() { return (this.getAttribute('server') || skriptServer).replace(/\/$/, ''); }

    get stil() { return blatt ? '' : `<style>${STIL}</style>`; }

    attributeChangedCallback() { this.farbeSetzen(); }

    farbeSetzen() {
      const f = this.getAttribute('farbe');
      if (f && /^#([0-9a-f]{3}|[0-9a-f]{6})$/i.test(f)) { this.style.setProperty('--vp-farbe', f); }
    }

    async connectedCallback() {
      if (this.gestartet) { return; }
      this.gestartet = true;
      this.farbeSetzen();
      this.root.innerHTML = `${this.stil}<p role="status">Formular wird geladen …</p>`;
      try {
        const antwort = await fetch(this.server + '/api/v1/oeffentlich/antrag', { credentials: 'omit' });
        if (!antwort.ok) { throw new Error(String(antwort.status)); }
        this.formular = await antwort.json();
      } catch {
        this.root.innerHTML = `${this.stil}<p class="meldung fehler" role="alert">Das Formular lässt sich gerade nicht laden. Bitte später erneut versuchen.</p>`;
        return;
      }
      this.zeichnen();
      this.rechnen();
    }

    rechnen() {
      this.geladen = Date.now();
      this.loesung = loesen(this.formular.aufgabe, this.formular.nullbits);
    }

    zeichnen() {
      const f = this.formular;
      const vorwahl = (this.getAttribute('abteilung') || '').toLowerCase().split(',').map((s) => s.trim()).filter(Boolean);
      const abteilungen = f.abteilungen.map((a) => {
        const an = vorwahl.includes(a.schluessel) || vorwahl.includes(a.id);
        const name = a.bereich ? `${esc(a.bereich)}: ${esc(a.name)}` : esc(a.name);
        return `<label class="haken"><input type="checkbox" name="abteilung" value="${esc(a.id)}"${an ? ' checked' : ''}><span>${name}</span></label>`;
      }).join('');
      const link = (url, text) => url ? `<a href="${esc(url)}" target="_blank" rel="noopener">${text}</a>` : text;
      this.root.innerHTML = `${this.stil}
      <form novalidate aria-labelledby="vp-titel">
        <h2 id="vp-titel"${this.hasAttribute('ohne-titel') ? ' class="versteckt"' : ''}>Mitglied werden im ${esc(f.verein)}</h2>
        <p class="hilfe">Felder mit * sind Pflicht. Das Formular geht direkt an die Geschäftsführung; wir melden uns per E-Mail.</p>
        <div id="vp-meldung" tabindex="-1"></div>
        <fieldset><legend>Wer möchte Mitglied werden?</legend>
          <div class="zeile">
            <label><span class="pflicht">Vorname</span><input name="vorname" autocomplete="given-name" required maxlength="80"></label>
            <label><span class="pflicht">Nachname</span><input name="nachname" autocomplete="family-name" required maxlength="80"></label>
          </div>
          <div class="zeile">
            <label><span class="pflicht">Geburtsdatum</span><input name="geburtsdatum" type="date" autocomplete="bday" required></label>
            <label>Geschlecht<select name="geschlecht">
              <option value="OhneAngabe">ohne Angabe</option><option value="Weiblich">weiblich</option>
              <option value="Maennlich">männlich</option><option value="Divers">divers</option></select></label>
          </div>
        </fieldset>
        <fieldset><legend>Kontakt und Anschrift</legend>
          <div class="zeile">
            <label><span class="pflicht">E-Mail</span><input name="mail" type="email" autocomplete="email" required maxlength="200"></label>
            <label>Telefon<input name="telefon" type="tel" autocomplete="tel" maxlength="40"></label>
          </div>
          <label><span class="pflicht">Straße und Hausnummer</span><input name="strasse" autocomplete="street-address" required maxlength="120"></label>
          <div class="zeile">
            <label><span class="pflicht">PLZ</span><input name="postleitzahl" autocomplete="postal-code" inputmode="numeric" required maxlength="10"></label>
            <label><span class="pflicht">Ort</span><input name="ort" autocomplete="address-level2" required maxlength="80"></label>
          </div>
        </fieldset>
        <fieldset><legend>Abteilung oder Mannschaft</legend>
          ${abteilungen || '<p class="hilfe">Keine Auswahl nötig.</p>'}
          <label class="haken"><input type="checkbox" name="probetraining"><span>Erst einmal zum Probetraining bzw. zur Schnupperprobe</span></label>
        </fieldset>
        <fieldset id="vp-beitrag" hidden><legend>Voraussichtlicher Beitrag</legend><div id="vp-beitrag-text" role="status"></div></fieldset>
        <fieldset id="vp-eltern" hidden><legend>Erziehungsberechtigte Person</legend>
          <p class="hilfe">Unter ${f.volljaehrig} Jahren stimmt eine erziehungsberechtigte Person zu.</p>
          <div class="zeile">
            <label><span class="pflicht">Name</span><input name="erziehungsberechtigtName" autocomplete="name" maxlength="120"></label>
            <label><span class="pflicht">E-Mail</span><input name="erziehungsberechtigtMail" type="email" autocomplete="email" maxlength="200"></label>
          </div>
          <label class="haken"><input type="checkbox" name="erziehungsberechtigteZustimmung"><span class="pflicht">Ich bin erziehungsberechtigt und stimme der Mitgliedschaft zu.</span></label>
        </fieldset>
        <fieldset><legend>Damit alle gut mitmachen können (freiwillig)</legend>
          <label>Gibt es etwas, das wir wissen sollten – z. B. Begleitperson, Rollstuhl, Hörgerät, Unterstützung beim Umziehen, Allergien?
            <textarea name="unterstuetzung" maxlength="1000" aria-describedby="vp-unterstuetzung-hilfe"></textarea></label>
          <p class="hilfe" id="vp-unterstuetzung-hilfe">Das lesen nur die Geschäftsführung und später die Übungsleitung. Es ist nie ein Grund für eine Ablehnung.</p>
        </fieldset>
        <fieldset><legend>Einverständnis</legend>
          <label class="haken"><input type="checkbox" name="datenschutz" required><span class="pflicht">Ich habe den ${link(f.datenschutz, 'Datenschutzhinweis')} gelesen.</span></label>
          <label class="haken"><input type="checkbox" name="satzung" required><span class="pflicht">Ich erkenne die ${link(f.satzung, 'Satzung')} an.</span></label>
          <label class="haken"><input type="checkbox" name="fotos"><span>Fotos von Training und Veranstaltungen, auf denen ich bzw. mein Kind zu sehen bin, darf der Verein veröffentlichen.</span></label>
          <label class="haken"><input type="checkbox" name="veroeffentlichung"><span>Der Name darf in Ergebnislisten und Vereinsnachrichten stehen.</span></label>
          <p class="hilfe">Fotos und Veröffentlichung sind freiwillig und jederzeit widerrufbar.</p>
        </fieldset>
        <div class="versteckt" aria-hidden="true"><label>Website<input name="website" tabindex="-1" autocomplete="off"></label></div>
        <button type="submit">Antrag absenden</button>
      </form>`;
      const form = this.root.querySelector('form');
      form.geburtsdatum.addEventListener('change', () => { this.elternPruefen(); this.beitragBald(); });
      form.querySelectorAll('input[name=abteilung]').forEach((x) => x.addEventListener('change', () => this.beitragBald()));
      form.addEventListener('submit', (e) => { e.preventDefault(); this.absenden(); });
    }

    elternPruefen() {
      const form = this.root.querySelector('form');
      const a = alter(form.geburtsdatum.value);
      this.root.getElementById('vp-eltern').hidden = !(a !== null && a < this.formular.volljaehrig);
    }

    /** Kurz warten: Beim Tippen des Datums und beim Ankreuzen kommen mehrere Änderungen hintereinander. */
    beitragBald() {
      clearTimeout(this.beitragUhr);
      this.beitragUhr = setTimeout(() => this.beitragZeigen(), 500);
    }

    /** Beitrag nach Alter und Auswahl (UC-310). Übertragen wird nur das Alter; klappt es nicht, bleibt der Kasten einfach weg. */
    async beitragZeigen() {
      const form = this.root.querySelector('form');
      const kasten = this.root.getElementById('vp-beitrag');
      const jahre = alter(form.geburtsdatum.value);
      const anfrage = this.beitragAnfrage = {};
      let b = null;
      if (jahre !== null && jahre >= 0 && jahre <= 120) {
        const frage = new URLSearchParams({ alter: jahre });
        form.querySelectorAll('input[name=abteilung]:checked').forEach((x) => frage.append('abteilung', x.value));
        try {
          const antwort = await fetch(`${this.server}/api/v1/oeffentlich/beitrag?${frage}`, { credentials: 'omit' });
          b = antwort.status === 200 ? await antwort.json() : null;
        } catch { b = null; }
      }
      if (anfrage !== this.beitragAnfrage) { return; }   // inzwischen etwas anderes gewählt
      kasten.hidden = !b;
      if (!b) { return; }
      const zeilen = b.zeilen.length > 1 ? `<ul>${b.zeilen.map((z) => `<li>${esc(z.text)}: ${euro(z.betragCent)}</li>`).join('')}</ul>` : '';
      const ermaessigt = b.ermaessigt.length ? `<p>Mit Nachweis günstiger:</p><ul>${b.ermaessigt.map((e) =>
        `<li>${esc(e.grund)}: ${euro(e.jahresbetragCent)} im Jahr${e.aufnahmegebuehrCent < b.aufnahmegebuehrCent ? `, Aufnahme ${euro(e.aufnahmegebuehrCent)}` : ''}</li>`).join('')}</ul>` : '';
      this.root.getElementById('vp-beitrag-text').innerHTML = `
        <p><strong>${euro(b.jahresbetragCent)} im Jahr</strong>, gezahlt wird ${esc(b.zahlweise)}.</p>${zeilen}
        ${b.aufnahmegebuehrCent ? `<p>Dazu einmalig ${euro(b.aufnahmegebuehrCent)} Aufnahmegebühr.</p>` : ''}
        ${b.jeTermin.map((t) => `<p>${esc(t.einheit)}: dazu ${euro(t.betragCent)} je besuchtem Termin.</p>`).join('')}
        ${ermaessigt}
        ${b.familieHoechstensCent ? `<p>Familien in einem Haushalt zahlen zusammen höchstens ${euro(b.familieHoechstensCent)} im Jahr.</p>` : ''}
        <p class="hilfe">Unverbindlich; maßgeblich ist die Beitragsordnung.${b.ermaessigt.length ? ' Den Nachweis brauchen wir erst nach der Aufnahme.' : ''} Ist der Beitrag gerade zu viel? Sprechen Sie uns an, das bleibt vertraulich.</p>`;
    }

    zeigen(art, text, fokus = true) {
      const m = this.root.getElementById('vp-meldung');
      m.innerHTML = `<p class="meldung ${art}" role="${art === 'fehler' ? 'alert' : 'status'}">${esc(text)}</p>`;
      if (fokus) { m.focus(); }
    }

    feldMarkieren(code) {
      const form = this.root.querySelector('form');
      form.querySelectorAll('[aria-invalid]').forEach((x) => x.removeAttribute('aria-invalid'));
      const felder = { VORNAME: 'vorname', NACHNAME: 'nachname', GEBURTSDATUM: 'geburtsdatum', MAIL: 'mail', ANSCHRIFT: 'strasse', PLZ: 'postleitzahl',
        EINWILLIGUNG: 'datenschutz', ERZIEHUNGSBERECHTIGTE: 'erziehungsberechtigtName' };
      const name = felder[code];
      if (name && form[name]) { form[name].setAttribute('aria-invalid', 'true'); }
    }

    async absenden() {
      const form = this.root.querySelector('form');
      const knopf = form.querySelector('button[type=submit]');
      knopf.disabled = true;
      knopf.textContent = 'Wird gesendet …';
      // Automaten schicken sofort ab; der Server verlangt drei Sekunden zwischen Laden und Absenden.
      const warten = 3500 - (Date.now() - this.geladen);
      if (warten > 0) { await new Promise((ok) => setTimeout(ok, warten)); }
      const daten = {
        vorname: form.vorname.value, nachname: form.nachname.value, geburtsdatum: form.geburtsdatum.value, geschlecht: form.geschlecht.value,
        mail: form.mail.value, telefon: form.telefon.value, strasse: form.strasse.value, postleitzahl: form.postleitzahl.value, ort: form.ort.value,
        abteilungen: [...form.querySelectorAll('input[name=abteilung]:checked')].map((x) => x.value),
        datenschutz: form.datenschutz.checked, satzung: form.satzung.checked, fotos: form.fotos.checked, veroeffentlichung: form.veroeffentlichung.checked,
        erziehungsberechtigtName: form.erziehungsberechtigtName.value, erziehungsberechtigtMail: form.erziehungsberechtigtMail.value,
        erziehungsberechtigteZustimmung: form.erziehungsberechtigteZustimmung.checked,
        unterstuetzung: form.unterstuetzung.value, probetraining: form.probetraining.checked,
        aufgabe: this.formular.aufgabe, loesung: await this.loesung, quelle: this.getAttribute('quelle') || 'komponente', website: form.website.value,
      };
      let ergebnis;
      try {
        const antwort = await fetch(this.server + '/api/v1/oeffentlich/mitgliedsantrag', {
          method: 'POST', credentials: 'omit', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(daten),
        });
        ergebnis = await antwort.json();
      } catch {
        ergebnis = { ok: false, text: 'Die Verbindung ist gerade gestört. Ihre Eingaben bleiben stehen; bitte gleich noch einmal absenden.' };
      }
      knopf.disabled = false;
      knopf.textContent = 'Antrag absenden';
      if (ergebnis.ok) {
        form.querySelectorAll('fieldset, button').forEach((x) => { x.hidden = true; });
        this.zeigen('ok', ergebnis.text);
        this.dispatchEvent(new CustomEvent('antrag-gesendet', { bubbles: true, composed: true }));
      } else {
        this.feldMarkieren(ergebnis.code);
        this.zeigen('fehler', ergebnis.text);
        if (ergebnis.code === 'PRUEFUNG' || ergebnis.code === 'DOPPELT') {
          // Neue Aufgabe holen, damit ein zweiter Versuch klappt.
          try {
            const neu = await (await fetch(this.server + '/api/v1/oeffentlich/antrag', { credentials: 'omit' })).json();
            this.formular.aufgabe = neu.aufgabe;
            this.rechnen();
          } catch { /* bleibt bei der Meldung */ }
        }
      }
    }
  }

  /**
   * Kartenkauf mit Platzwahl (FA-1505): <verein-karten code="…"></verein-karten>. Zeigt die Seite von VereinPerfekt im Rahmen und passt dessen Höhe an.
   * Bezahlt wird danach auf einer eigenen Seite, weil Zahlungsanbieter sich nicht in fremde Seiten einbetten lassen.
   */
  class VereinRahmen extends HTMLElement {
    /** Pfad und Titel der eingebetteten Seite; ohne Pfad bleibt das Element leer. */
    seite() { return null; }

    connectedCallback() {
      const seite = this.seite();
      if (this.firstChild || !seite) { return; }
      const server = (this.getAttribute('server') || skriptServer).replace(/\/$/, '');
      const rahmen = document.createElement('iframe');
      rahmen.src = server + seite.pfad + '?rahmen=1';
      rahmen.title = seite.titel;
      rahmen.style.cssText = 'width:100%;height:900px;border:0';
      this.append(rahmen);
      window.addEventListener('message', (e) => {
        if (e.source === rahmen.contentWindow && e.origin === new URL(server).origin && e.data && e.data.typ === 'vereinperfekt-hoehe') {
          rahmen.style.height = (Number(e.data.hoehe) || 0) + 20 + 'px';
        }
      });
    }
  }

  class VereinKarten extends VereinRahmen {
    seite() {
      const code = this.getAttribute('code') || '';
      return /^[A-Za-z0-9_-]+$/.test(code) ? { pfad: '/karten/' + code, titel: 'Karten kaufen' } : null;
    }
  }

  /** <verein-shop></verein-shop>: der Vereinsshop auf der Vereinswebsite. */
  class VereinShop extends VereinRahmen {
    seite() { return { pfad: '/shop', titel: 'Vereinsshop' }; }
  }

  /** <verein-spendenaktion code="platten"></verein-spendenaktion>: Ziel, Stand und Überweisungsdaten einer Spendenaktion. */
  class VereinSpendenaktion extends VereinRahmen {
    seite() {
      const code = this.getAttribute('code') || '';
      return /^[a-z0-9-]+$/.test(code) ? { pfad: '/spenden/' + code, titel: 'Spendenaktion' } : null;
    }
  }

  /** <verein-sponsoren></verein-sponsoren>: Logos der Sponsoren, deren Vertrag die Website nennt. */
  class VereinSponsoren extends VereinRahmen {
    seite() { return { pfad: '/unsere-sponsoren', titel: 'Unsere Sponsoren' }; }
  }

  /** <verein-formular code="…"></verein-formular>: ein öffentliches Formular des Vereins. */
  class VereinFormular extends VereinRahmen {
    seite() {
      const code = this.getAttribute('code') || '';
      return /^[a-z0-9]+$/.test(code) ? { pfad: '/formular/' + code, titel: 'Formular' } : null;
    }
  }

  customElements.define('verein-formular', VereinFormular);
  customElements.define('verein-sponsoren', VereinSponsoren);
  customElements.define('verein-spendenaktion', VereinSpendenaktion);
  customElements.define('verein-karten', VereinKarten);
  customElements.define('verein-shop', VereinShop);
  customElements.define('verein-mitgliedsantrag', VereinMitgliedsantrag);
})();
