// Auf der Vereinswebsite: passt die Höhe von <iframe data-vereinperfekt> an den Inhalt an. Lizenz: EUPL-1.2
(() => {
  const server = (() => { try { return new URL(document.currentScript.src).origin; } catch { return null; } })();
  window.addEventListener('message', (e) => {
    if (e.origin !== server || !e.data || e.data.typ !== 'vereinperfekt-hoehe') { return; }
    document.querySelectorAll('iframe[data-vereinperfekt]').forEach((f) => {
      if (f.contentWindow === e.source) { f.style.height = (Number(e.data.hoehe) || 0) + 20 + 'px'; }
    });
  });
})();
