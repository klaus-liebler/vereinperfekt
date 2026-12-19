<?php

declare(strict_types=1);

use TYPO3\CMS\Extbase\Utility\ExtensionUtility;
use VereinPerfekt\Typo3\Controller\MitgliedsantragController;

defined('TYPO3') or die();

// Inhaltselement (CType) „Mitgliedsantrag“. Nicht cachebar ist nichts: Die Ausgabe ist statisch, das Formular lädt der Browser vom Vereinsserver.
ExtensionUtility::configurePlugin(
    'Vereinperfekt',
    'Mitgliedsantrag',
    [MitgliedsantragController::class => 'anzeigen'],
    [],
);
