// Im iframe: Höhe an die einbettende Seite melden, damit kein Scrollbalken im Rahmen entsteht (siehe iframe-hoehe.js). Lizenz: EUPL-1.2
(() => {
  if (window.parent === window) { return; }
  const melden = () => window.parent.postMessage({ typ: 'vereinperfekt-hoehe', hoehe: Math.ceil(document.documentElement.scrollHeight) }, '*');
  new ResizeObserver(melden).observe(document.body);
  document.addEventListener('antrag-gesendet', () => { melden(); window.parent.postMessage({ typ: 'vereinperfekt-gesendet' }, '*'); });
})();
