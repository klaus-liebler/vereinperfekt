# VereinPerfekt – Mitgliedsantrag für TYPO3

Inhaltselement „Mitgliedsantrag (VereinPerfekt)“ für TYPO3 13.4 LTS und 14. Die Extension gibt nur ein Skript-Tag und das Element
`<verein-mitgliedsantrag>` aus; Formular, Prüfung und Speicherung liegen beim VereinPerfekt-Server des Vereins.
TYPO3 sieht und speichert keine Antragsdaten. Lizenz: EUPL-1.2.

## Einrichten

1. In VereinPerfekt unter **Verwaltung → Einbettung in die Website** die Adresse der TYPO3-Website eintragen
   (z. B. `https://www.verein.example.org`). Ohne Eintrag lehnt der Server Anträge von dort ab.
2. Extension installieren:
   ```bash
   composer config repositories.vereinperfekt path /pfad/zu/vereinperfekt/einbettung/typo3/vereinperfekt
   composer require vereinperfekt/typo3-mitgliedsantrag:@dev
   ```
3. **Admin Tools → Settings → Extension Configuration → vereinperfekt**: Adresse des VereinPerfekt-Servers, z. B. `https://verein.example.org`.
4. Auf der Seite ein Inhaltselement **Formulare → Mitgliedsantrag (VereinPerfekt)** einfügen. Im Reiter „Plugin“:
   - *Vorgewählte Abteilung*: Schlüssel wie in VereinPerfekt angezeigt (`fussball`, `fussball-e-jugend`, mehrere mit Komma),
   - *Akzentfarbe*,
   - *Server*: nur, wenn abweichend.

Hat das Inhaltselement eine Überschrift, blendet das Formular seine eigene aus (für Screenreader bleibt sie erhalten).

## Content-Security-Policy

Nutzt die Website eine CSP für das Frontend, braucht sie den VereinPerfekt-Server in `script-src` und `connect-src`.

## Gestaltung

Das Formular übernimmt die Schrift der Seite. Weitere Anpassung über CSS-Variablen am Element:
`--vp-farbe`, `--vp-schrift`, `--vp-rand`, `--vp-radius`.

## Geprüft

TYPO3 14.3 (Composer-Installation mit SQLite): Inhaltselement mit Vorauswahl und Farbe, Antrag gesendet und in VereinPerfekt angekommen.
TYPO3 13.4 ist vorgesehen, aber noch nicht in einer echten Installation geprüft (⚑ prüfen).
