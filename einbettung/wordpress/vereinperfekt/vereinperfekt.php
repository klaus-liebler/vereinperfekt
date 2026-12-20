<?php
/**
 * Plugin Name:       VereinPerfekt – Mitgliedsantrag
 * Description:       Mitgliedsantrag von VereinPerfekt als Block und Shortcode. Das Formular kommt vom Vereinsserver; WordPress speichert keine Antragsdaten.
 * Version:           0.1.0
 * Requires at least: 6.5
 * Requires PHP:      8.1
 * Author:            VereinPerfekt
 * License:           EUPL-1.2
 * License URI:       https://interoperable-europe.ec.europa.eu/collection/eupl/eupl-text-eupl-12
 * Text Domain:       vereinperfekt
 */

declare(strict_types=1);

defined('ABSPATH') || exit;

const VEREINPERFEKT_OPTION = 'vereinperfekt_server';

/** Nur http(s) mit Host, ohne Pfad; sonst ''. */
function vereinperfekt_server(string $adresse = ''): string
{
    $adresse = $adresse !== '' ? $adresse : (string) get_option(VEREINPERFEKT_OPTION, '');
    $teile = wp_parse_url(trim($adresse));
    if (!is_array($teile) || !in_array($teile['scheme'] ?? '', ['https', 'http'], true) || empty($teile['host'])) {
        return '';
    }
    return $teile['scheme'] . '://' . $teile['host'] . (isset($teile['port']) ? ':' . (int) $teile['port'] : '');
}

/** Gibt Skript und Element aus; gemeinsam für Shortcode und Block. */
function vereinperfekt_formular(array $angaben): string
{
    $server = vereinperfekt_server((string) ($angaben['server'] ?? ''));
    if ($server === '') {
        return current_user_can('manage_options')
            ? '<p>' . esc_html__('Mitgliedsantrag: Bitte unter Einstellungen → VereinPerfekt die Adresse des Servers eintragen.', 'vereinperfekt') . '</p>'
            : '';
    }
    wp_enqueue_script('vereinperfekt-antrag', $server . '/einbetten/verein.js', [], null, ['strategy' => 'defer', 'in_footer' => true]);
    $farbe = (string) ($angaben['farbe'] ?? '');
    $attribute = ' quelle="wordpress"';
    $abteilung = sanitize_text_field((string) ($angaben['abteilung'] ?? ''));
    if ($abteilung !== '') {
        $attribute .= ' abteilung="' . esc_attr(mb_substr($abteilung, 0, 200)) . '"';
    }
    if (preg_match('/^#([0-9a-f]{3}|[0-9a-f]{6})$/i', $farbe) === 1) {
        $attribute .= ' farbe="' . esc_attr($farbe) . '"';
    }
    if (!empty($angaben['ohneTitel'])) {
        $attribute .= ' ohne-titel';
    }
    $link = esc_url($server . '/antrag');
    return '<verein-mitgliedsantrag' . $attribute . '></verein-mitgliedsantrag>'
        . '<noscript><p>' . esc_html__('Das Formular braucht JavaScript. Alternativ hier:', 'vereinperfekt') . ' <a href="' . $link . '">' . $link . '</a></p></noscript>';
}

// Shortcode: [vereinperfekt_antrag abteilung="fussball" farbe="#0b6e4f"]
add_shortcode('vereinperfekt_antrag', static function ($atts): string {
    $atts = shortcode_atts(['abteilung' => '', 'farbe' => '', 'server' => '', 'ohne_titel' => ''], is_array($atts) ? $atts : [], 'vereinperfekt_antrag');
    return vereinperfekt_formular([
        'abteilung' => $atts['abteilung'], 'farbe' => $atts['farbe'], 'server' => $atts['server'], 'ohneTitel' => $atts['ohne_titel'] !== '',
    ]);
});

// Block „Mitgliedsantrag (VereinPerfekt)“: dynamisch, im Editor nur ein Platzhalter mit Einstellungen in der Seitenleiste.
add_action('init', static function (): void {
    register_block_type(__DIR__ . '/block', [
        'render_callback' => static fn (array $attr): string => vereinperfekt_formular($attr),
    ]);
});

// Einstellungen → VereinPerfekt
add_action('admin_init', static function (): void {
    register_setting('vereinperfekt', VEREINPERFEKT_OPTION, [
        'type' => 'string',
        'sanitize_callback' => static fn ($wert): string => vereinperfekt_server((string) $wert) ?: '',
        'default' => '',
    ]);
    add_settings_section('vereinperfekt_server', '', '__return_false', 'vereinperfekt');
    add_settings_field('vereinperfekt_server_feld', __('Adresse des VereinPerfekt-Servers', 'vereinperfekt'), static function (): void {
        printf(
            '<input type="url" id="vereinperfekt_server" name="%s" value="%s" class="regular-text" placeholder="https://verein.example.org" />'
            . '<p class="description">%s</p>',
            esc_attr(VEREINPERFEKT_OPTION),
            esc_attr((string) get_option(VEREINPERFEKT_OPTION, '')),
            esc_html__('Diese Website muss in VereinPerfekt unter „Verwaltung → Einbettung in die Website“ eingetragen sein, sonst nimmt der Server keine Anträge an.', 'vereinperfekt')
        );
    }, 'vereinperfekt', 'vereinperfekt_server', ['label_for' => 'vereinperfekt_server']);
});

add_action('admin_menu', static function (): void {
    add_options_page('VereinPerfekt', 'VereinPerfekt', 'manage_options', 'vereinperfekt', static function (): void {
        echo '<div class="wrap"><h1>VereinPerfekt</h1><form method="post" action="options.php">';
        settings_fields('vereinperfekt');
        do_settings_sections('vereinperfekt');
        submit_button();
        echo '</form><p>' . esc_html__('Einfügen: Block „Mitgliedsantrag (VereinPerfekt)“ oder Shortcode', 'vereinperfekt')
            . ' <code>[vereinperfekt_antrag abteilung="fussball"]</code></p></div>';
    });
});
