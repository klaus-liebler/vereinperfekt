// Editor des Blocks ohne Build-Schritt (nur wp-Globals). Lizenz: EUPL-1.2
(function (blocks, element, blockEditor, components, i18n) {
    var el = element.createElement;
    var __ = i18n.__;
    blocks.registerBlockType('vereinperfekt/mitgliedsantrag', {
        edit: function (props) {
            var a = props.attributes;
            return el(element.Fragment, null,
                el(blockEditor.InspectorControls, null,
                    el(components.PanelBody, { title: __('Formular', 'vereinperfekt') },
                        el(components.TextControl, {
                            label: __('Vorgewählte Abteilung', 'vereinperfekt'),
                            help: __('Schlüssel wie in VereinPerfekt unter „Einbettung“, z. B. fussball; mehrere mit Komma.', 'vereinperfekt'),
                            value: a.abteilung,
                            onChange: function (v) { props.setAttributes({ abteilung: v }); }
                        }),
                        el(components.BaseControl, { label: __('Akzentfarbe', 'vereinperfekt'), id: 'vereinperfekt-farbe' },
                            el(components.ColorPalette, {
                                value: a.farbe || undefined,
                                disableCustomColors: false,
                                onChange: function (v) { props.setAttributes({ farbe: v || '' }); }
                            })),
                        el(components.ToggleControl, {
                            label: __('Eigene Überschrift ausblenden', 'vereinperfekt'),
                            checked: a.ohneTitel,
                            onChange: function (v) { props.setAttributes({ ohneTitel: v }); }
                        })
                    )
                ),
                el('div', blockEditor.useBlockProps({ style: { border: '1px dashed #888', padding: '1rem' } }),
                    el('strong', null, __('Mitgliedsantrag (VereinPerfekt)', 'vereinperfekt')),
                    el('p', null, a.abteilung
                        ? __('Vorgewählt: ', 'vereinperfekt') + a.abteilung
                        : __('Das Formular erscheint auf der veröffentlichten Seite.', 'vereinperfekt'))
                )
            );
        },
        save: function () { return null; }
    });
})(window.wp.blocks, window.wp.element, window.wp.blockEditor, window.wp.components, window.wp.i18n);
