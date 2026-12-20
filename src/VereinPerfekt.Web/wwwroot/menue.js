// Langes Seitenmenü: den Punkt der geöffneten Seite sichtbar machen (nur im Menü rollen, nie die Seite).
(function () {
    function zeigen() {
        const menue = document.getElementById('menue'), punkt = menue && menue.querySelector('[aria-current=page]');
        if (!punkt) { return; }
        const m = menue.getBoundingClientRect(), p = punkt.getBoundingClientRect();
        if (p.top < m.top || p.bottom > m.bottom) { menue.scrollTop += p.top - m.top - m.height / 2; }
    }
    zeigen();
    document.addEventListener('toggle', function (e) { if (e.target.id === 'menue') { zeigen(); } }, true);
    window.addEventListener('load', function () { if (window.Blazor && window.Blazor.addEventListener) { window.Blazor.addEventListener('enhancedload', zeigen); } });
})();
