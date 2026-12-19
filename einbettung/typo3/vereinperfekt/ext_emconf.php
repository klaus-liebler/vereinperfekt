<?php

// Nur für Installationen ohne Composer (Extension Manager); maßgeblich ist composer.json.
$EM_CONF[$_EXTKEY] = [
    'title' => 'VereinPerfekt – Mitgliedsantrag',
    'description' => 'Mitgliedsantrag von VereinPerfekt als Inhaltselement einbetten.',
    'category' => 'plugin',
    'author' => 'VereinPerfekt',
    'state' => 'beta',
    'version' => '0.1.0',
    'constraints' => [
        'depends' => ['typo3' => '13.4.0-14.99.99'],
    ],
];
