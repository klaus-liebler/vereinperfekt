<?php

declare(strict_types=1);

use TYPO3\CMS\Extbase\Utility\ExtensionUtility;

defined('TYPO3') or die();

ExtensionUtility::registerPlugin(
    'Vereinperfekt',
    'Mitgliedsantrag',
    'LLL:EXT:vereinperfekt/Resources/Private/Language/locallang_db.xlf:plugin.titel',
    'vereinperfekt-mitgliedsantrag',
    'forms',
    'LLL:EXT:vereinperfekt/Resources/Private/Language/locallang_db.xlf:plugin.beschreibung',
    'FILE:EXT:vereinperfekt/Configuration/FlexForms/Mitgliedsantrag.xml',
);
