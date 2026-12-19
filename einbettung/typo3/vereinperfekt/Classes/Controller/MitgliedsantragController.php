<?php

declare(strict_types=1);

namespace VereinPerfekt\Typo3\Controller;

use Psr\Http\Message\ResponseInterface;
use TYPO3\CMS\Core\Configuration\ExtensionConfiguration;
use TYPO3\CMS\Extbase\Mvc\Controller\ActionController;

/**
 * Gibt nur das Skript-Tag und das Element <verein-mitgliedsantrag> aus. Das Formular lädt und sendet der Browser direkt beim
 * VereinPerfekt-Server; TYPO3 sieht und speichert keine Antragsdaten. Lizenz: EUPL-1.2
 */
final class MitgliedsantragController extends ActionController
{
    public function __construct(private readonly ExtensionConfiguration $erweiterung)
    {
    }

    public function anzeigenAction(): ResponseInterface
    {
        $server = self::server((string)($this->settings['server'] ?? ''))
            ?? self::server((string)($this->erweiterung->get('vereinperfekt', 'server') ?? ''));
        $farbe = (string)($this->settings['farbe'] ?? '');
        $this->view->assignMultiple([
            'server' => $server,
            'abteilung' => mb_substr(trim((string)($this->settings['abteilung'] ?? '')), 0, 200),
            // Zeigt das Inhaltselement schon eine Überschrift, blendet die Komponente ihre eigene nur für Screenreader ein.
            'ohneTitel' => trim((string)($this->request->getAttribute('currentContentObject')?->data['header'] ?? '')) !== '',
            'farbe' => preg_match('/^#([0-9a-f]{3}|[0-9a-f]{6})$/i', $farbe) === 1 ? $farbe : '',
        ]);
        return $this->htmlResponse();
    }

    /** Nur http(s)-Adressen, ohne Pfad und abschließenden Schrägstrich; sonst null. */
    public static function server(string $adresse): ?string
    {
        $teile = parse_url(trim($adresse));
        if (!is_array($teile) || !in_array($teile['scheme'] ?? '', ['https', 'http'], true) || empty($teile['host'])) {
            return null;
        }
        return $teile['scheme'] . '://' . $teile['host'] . (isset($teile['port']) ? ':' . $teile['port'] : '');
    }
}
