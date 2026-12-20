# VereinPerfekt – Mitgliedsantrag für WordPress

Block „Mitgliedsantrag (VereinPerfekt)“ und Shortcode `[vereinperfekt_antrag]` für WordPress ab 6.5 (PHP 8.1). Das Plugin gibt nur ein
Skript-Tag und das Element `<verein-mitgliedsantrag>` aus; Formular, Prüfung und Speicherung liegen beim VereinPerfekt-Server.
WordPress sieht und speichert keine Antragsdaten. Kein Build-Schritt nötig. Lizenz: EUPL-1.2.

## Einrichten

1. In VereinPerfekt unter **Verwaltung → Einbettung in die Website** die Adresse der WordPress-Website eintragen.
2. Ordner `vereinperfekt` nach `wp-content/plugins/` kopieren (oder als ZIP hochladen) und aktivieren.
3. **Einstellungen → VereinPerfekt**: Adresse des Servers, z. B. `https://verein.example.org`.
4. Block „Mitgliedsantrag (VereinPerfekt)“ einfügen; in der Seitenleiste Abteilung, Akzentfarbe und „Eigene Überschrift ausblenden“.
   Alternativ Shortcode:
   ```
   [vereinperfekt_antrag abteilung="fussball-e-jugend" farbe="#0b6e4f" ohne_titel="ja"]
   ```

Abteilungs-Schlüssel stehen in VereinPerfekt unter „Einbettung“. Gestaltung über CSS-Variablen am Element:
`--vp-farbe`, `--vp-schrift`, `--vp-rand`, `--vp-radius`.

## Geprüft

WordPress 6.9 (SQLite): Block und Shortcode auf der Seite, Block im Editor, Einstellungsseite; Antrag gesendet und in VereinPerfekt
mit Quelle „wordpress“ angekommen.
