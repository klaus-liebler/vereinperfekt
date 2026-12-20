#!/usr/bin/env python3
"""Baut die VereinPerfekt-Präsentationen als PowerPoint-Datei (.pptx) aus docs/praesentation/<name>/folien.json.

Aufruf aus dem Repo-Wurzelverzeichnis:  python werkzeuge/praesentation.py [name …]
Ohne Namen werden alle Ordner unter docs/praesentation/ mit einer folien.json gebaut.
Ergebnis: docs/praesentation/<name>/<name>.pptx (16:9, bearbeitbar, Sprechernotizen aus „notiz“).
Farben wie in src/VereinPerfekt.Web/wwwroot/app.css, Schrift Calibri (liegt jedem Office bei).
Braucht python-pptx und Pillow. Angepasst aus SchulPerfekt (werkzeuge/praesentation.py).
"""
import json
import sys
from pathlib import Path

from PIL import Image, ImageFont
from pptx import Presentation
from pptx.dml.color import RGBColor
from pptx.enum.shapes import MSO_SHAPE
from pptx.enum.text import MSO_ANCHOR, PP_ALIGN
from pptx.util import Emu, Pt

WURZEL = Path(__file__).resolve().parent.parent
PX = 914400 / 144  # 1920 × 1080 px auf 13,333 × 7,5 Zoll
SCHRIFT = 'Calibri'


def farbe(h): return RGBColor.from_string(h)


GRUEN, GRUEN_TIEF, ZART, AKZENT = '1D5C3A', '143F28', 'DCEBE2', 'E8A317'
TINTE, HELL, GRAU, LINIE = '13201A', 'F4F7F5', '3E4F46', 'C9D6CE'
HINTERGRUEND = {'hell': HELL, 'minze': ZART, 'dunkel': GRUEN, 'tief': GRUEN_TIEF}


class Stil:
    def __init__(self, hg):
        self.dunkel = hg in ('dunkel', 'tief')
        self.grund = HINTERGRUEND.get(hg, HELL)
        self.titel = HELL if self.dunkel else GRUEN
        self.text = 'D7E8DE' if self.dunkel else GRAU
        self.stark = HELL if self.dunkel else TINTE
        self.marke = AKZENT if self.dunkel else GRUEN
        self.fuss = 'B7D3C4' if self.dunkel else '5F7268'
        self.karte = '2A6E49' if hg == 'dunkel' else ('215235' if hg == 'tief' else ('FFFFFF' if hg != 'minze' else HELL))
        self.feld = '2A6E49' if self.dunkel else ('FFFFFF' if hg == 'minze' else ZART)


def e(px): return Emu(int(px * PX))


def rechteck(folie, x, y, b, h, fuell, rund=True, linie=None, name=None):
    form = folie.shapes.add_shape(MSO_SHAPE.ROUNDED_RECTANGLE if rund else MSO_SHAPE.RECTANGLE, e(x), e(y), e(b), e(h))
    form.fill.solid()
    form.fill.fore_color.rgb = farbe(fuell)
    if linie:
        form.line.color.rgb = farbe(linie)
        form.line.width = Pt(0.75)
    else:
        form.line.fill.background()
    if rund:
        form.adjustments[0] = min(0.5, 20 / max(1, min(b, h)))
    form.shadow.inherit = False
    if name:
        form.name = name
    return form


def text(folie, x, y, b, h, inhalt, groesse, farbe_, fett=False, oben=True, abstand=1.15, name=None, mitte=False, sperrung=None):
    """inhalt: str oder Liste von Läufen {text, fett, gelb}; Absätze mit '\n'."""
    feld = folie.shapes.add_textbox(e(x), e(y), e(b), e(h))
    if name:
        feld.name = name
    tf = feld.text_frame
    tf.word_wrap = True
    tf.margin_left = tf.margin_right = tf.margin_top = tf.margin_bottom = 0
    tf.vertical_anchor = MSO_ANCHOR.TOP if oben else MSO_ANCHOR.MIDDLE
    laeufe = [{'text': inhalt}] if isinstance(inhalt, str) else inhalt
    p = tf.paragraphs[0]
    p.line_spacing = abstand
    if mitte:
        p.alignment = PP_ALIGN.CENTER
    for lauf in laeufe:
        r = p.add_run()
        r.text = lauf['text']
        r.font.name = SCHRIFT
        r.font.size = Pt(groesse)
        r.font.bold = fett or lauf.get('fett', False)
        r.font.color.rgb = farbe(AKZENT if lauf.get('gelb') else (lauf.get('farbe') or farbe_))
        if sperrung:
            r.font._element.set('spc', str(sperrung))
    return feld


_MASS = {}
_SCHRIFTDATEIEN = ['C:/Windows/Fonts/calibrib.ttf', '/usr/share/fonts/truetype/crosextra/Carlito-Bold.ttf',
                   '/Library/Fonts/Calibri Bold.ttf']


def _mass(pt):
    """Schrift zum Ausmessen (Calibri bzw. das maßgleiche Carlito, fett = sichere Seite); None, wenn keine da ist."""
    if pt not in _MASS:
        _MASS[pt] = None
        for datei in _SCHRIFTDATEIEN:
            if Path(datei).exists():
                _MASS[pt] = ImageFont.truetype(datei, int(pt * 2))
                break
    return _MASS[pt]


def zeilen(t, breite_px, pt):
    """Zeilenzahl beim Umbruch auf breite_px; misst mit Calibri/Carlito, sonst Schätzung (Zeichenbreite 0,5 × Größe)."""
    schrift = _mass(pt)
    breite = (lambda w: schrift.getlength(w)) if schrift else (lambda w: len(w) * pt)
    n, zeile = 1, ''
    for wort in t.split():
        probe = (zeile + ' ' + wort).strip()
        if zeile and breite(probe) > breite_px:
            n, zeile = n + 1, wort
        else:
            zeile = probe
    return n


def hoehe(t, breite_px, pt, abstand=1.15): return zeilen(t, breite_px, pt) * pt * 2 * abstand * 1.08


def kopf(folie, f, s, x=128, b=1664, h2pt=36):
    y = 128
    if f.get('eyebrow'):
        hh = hoehe(f['eyebrow'].upper(), b * 0.6, 12)
        text(folie, x, y, b, hh, f['eyebrow'].upper(), 12, s.marke, fett=True, sperrung=300, name='Dachzeile')
        y += hh + 24
    if f.get('h2'):
        hh = hoehe(f['h2'], b, h2pt, 1.0)
        text(folie, x, y, b, hh, f['h2'], h2pt, s.titel, fett=True, abstand=1.0, name='Titel')
        y += hh + 8
    return y


def fuss(folie, f, s, nr):
    if f.get('fuss'):
        text(folie, 128, 1000, 1300, 30, f['fuss'], 11, s.fuss, name='Fußzeile')
    text(folie, 1392, 1000, 400, 30, f.get('fuss_rechts') or str(nr), 11, s.fuss, name='Seitenzahl').text_frame.paragraphs[0].alignment = PP_ALIGN.RIGHT


def bild(folie, pfad, x, y, b, max_h, rahmen):
    with Image.open(pfad) as im:
        w, h = im.size
    hb = b * h / w
    if hb > max_h:
        hb, b = max_h, max_h * w / h
    if rahmen:
        rechteck(folie, x - 1, y - 1, b + 2, hb + 2, LINIE, rund=False, name='Bildrahmen')
    folie.shapes.add_picture(str(pfad), e(x), e(y), e(b), e(hb))


def laeufe_text(laeufe): return ''.join(l['text'] for l in laeufe)


def karten(folie, f, s):
    y = kopf(folie, f, s) + 48
    k = f['karten']
    gap = 32
    b = (1664 - gap * (len(k) - 1)) / len(k)
    ch = 0
    for kk in k:
        h = 40 + (76 if kk.get('zahl') else 0) + (30 if kk.get('marke') else 0) + hoehe(kk.get('titel') or '', b - 64, 20, 1.05) + 14 + hoehe(kk.get('text') or '', b - 64, 14) + 40
        ch = max(ch, h)
    for i, kk in enumerate(k):
        x = 128 + i * (b + gap)
        rechteck(folie, x, y, b, ch, s.karte, linie=None if s.dunkel else 'E3EAE5', name=f'Karte {i + 1}')
        yy = y + 36
        if kk.get('zahl'):
            text(folie, x + 32, yy, b - 64, 56, kk['zahl'], 30, s.marke, fett=True)
            yy += 76
        if kk.get('marke'):
            text(folie, x + 32, yy, b - 64, 24, kk['marke'], 11, s.marke, fett=True)
            yy += 30
        if kk.get('titel'):
            hh = hoehe(kk['titel'], b - 64, 20, 1.05)
            text(folie, x + 32, yy, b - 64, hh, kk['titel'], 20, s.stark, fett=True, abstand=1.05)
            yy += hh + 14
        if kk.get('text'):
            text(folie, x + 32, yy, b - 64, hoehe(kk['text'], b - 64, 14), kk['text'], 14, s.text)
    if f.get('lead'):
        text(folie, 128, y + ch + 40, 1500, 80, f['lead'], 16, s.text)


def pillen(folie, liste, x, y, s):
    for p in liste:
        b = len(p) * 12 * 0.95 + 44
        if x + b > 1792:
            x, y = 128, y + 64
        form = rechteck(folie, x, y, b, 48, AKZENT if p == liste[-1] else s.feld, name='Pille')
        form.adjustments[0] = 0.5
        tf = form.text_frame
        tf.margin_left = tf.margin_right = tf.margin_top = tf.margin_bottom = 0
        r = tf.paragraphs[0].add_run()
        r.text, r.font.name, r.font.size, r.font.bold = p, SCHRIFT, Pt(12), True
        r.font.color.rgb = farbe(TINTE if p == liste[-1] else (HELL if s.dunkel else GRUEN))
        tf.paragraphs[0].alignment = PP_ALIGN.CENTER
        x += b + 16


# Kurznamen der Module (docs/spezifikation/anforderungen/module)
MODULE = {'01': 'Rechte', '02': 'Mitglieder', '03': 'Beiträge und Finanzen', '04': 'App und Nachrichten', '05': 'Eltern und Kinderschutz', '06': 'Inklusion', '07': 'Training und Räume',
          '08': 'Turniere', '09': 'Live-Monitor', '10': 'Auswärts und Mitfahren', '11': 'Fremdergebnisse', '12': 'Versammlungen', '13': 'Satzung und Beschlüsse',
          '14': 'Feste und Helfende', '15': 'Kasse und Tickets', '16': 'Inventar', '17': 'Verbände und Ehrungen', '18': 'Aufgaben', '19': 'Vergütung', '20': 'Fundbüro', '21': 'Spenden',
          '22': 'Kassenprüfung', '23': 'Laufevents', '24': 'Sponsoren', '25': 'Vereinsshop', '26': 'Hallenregie'}


def modulzeile(folie, nummern, x, y, s, breite):
    """Kurznamen der gezeigten Module als Schildchen, umbrechend."""
    xx = x
    for nr in nummern:
        name, mass = MODULE[nr], _mass(13)
        b = (mass.getlength(name) if mass else len(name) * 15) + 44
        if xx > x and xx + b > x + breite:
            xx, y = x, y + 56
        rechteck(folie, xx, y, b, 46, s.feld, name=f'Modul {nr}').adjustments[0] = 0.5
        text(folie, xx + 22, y + 10, b - 22, 26, name, 13, s.marke, fett=True)
        xx += b + 12
    return y + 56


def uebersicht(folie, f, s):
    """Welche Folie zeigt welches Modul (zwei Spalten)."""
    y0 = kopf(folie, f, s) + 32
    for i, (nr, name) in enumerate(MODULE.items()):
        x, y = 128 + (i // 13) * 832, y0 + (i % 13) * 52
        folien = f['zuordnung'].get(nr)
        text(folie, x, y, 400, 34, f'{nr}  {name}', 15, s.stark, fett=True)
        text(folie, x + 370, y, 450, 34, ('Folie ' + bereiche(folien)) if folien else 'Ausblick (noch ohne Bildschirm)', 13, s.text if folien else s.fuss)


def szene(folie, f, s, ordner):
    """Eine Szene der Geschichte: links Zeit, Titel, Text, Module, Nutzen; rechts ein echtes Bildschirmfoto (Verwaltung oder Handy)."""
    links = 500
    y = kopf(folie, f, s, b=links, h2pt=26)
    y += 12
    if f.get('text'):
        hh = hoehe(f['text'], links, 14)
        text(folie, 128, y, links, hh, f['text'], 14, s.text, name='Text')
        y += hh + 28
    if f.get('module'):
        y = modulzeile(folie, f['module'], 128, y, s, links) + 12
    g = f.get('gewinn')
    if g:
        hh = hoehe(g['satz'], links - 56, 16, 1.1)
        gy = max(y + 8, 930 - hh - 60)
        rechteck(folie, 128, gy, links, hh + 72, s.feld, name='Nutzen')
        text(folie, 156, gy + 16, links - 56, 24, g['marke'].upper(), 10, s.marke, fett=True, sperrung=200)
        text(folie, 156, gy + 42, links - 56, hh, g['satz'], 16, s.stark, fett=True, abstand=1.1)
    bilder = [f['bild']] + ([f['bild2']] if f.get('bild2') else [])
    x0 = 128 + links + 64
    breite = 1792 - x0
    with Image.open(ordner / bilder[0]) as im:
        hoch = im.height > im.width
    if hoch:
        # Handyansicht: bis zu zwei Geräte nebeneinander, mittig
        hb = 820
        bb = [hb * Image.open(ordner / b).width / Image.open(ordner / b).height for b in bilder]
        gesamt = sum(bb) + 64 * (len(bb) - 1)
        x = x0 + (breite - gesamt) / 2
        for b, w in zip(bilder, bb):
            rechteck(folie, x - 14, 114, w + 28, hb + 28, TINTE, name='Gerät')
            folie.shapes.add_picture(str(ordner / b), e(x), e(128), e(w), e(hb))
            x += w + 64
    else:
        bild(folie, ordner / bilder[0], x0, 128, breite, 820, True)


def kapitel(folie, f, s):
    y = 200
    text(folie, 128, y, 1600, 30, f['eyebrow'].upper(), 14, s.marke, fett=True, sperrung=300)
    y += 50
    hh = hoehe(f['kapitel'], 1600, 64, 0.95)
    text(folie, 128, y, 1600, hh, f['kapitel'], 64, s.titel, fett=True, abstand=0.95, name='Titel')
    y += hh + 30
    if f.get('lead'):
        hh = hoehe(f['lead'], 1500, 20)
        text(folie, 128, y, 1500, hh, f['lead'], 20, s.text)
        y += hh + 48
    szenen = f.get('szenen', [])
    # zwei Spalten; reicht der Platz über der Fußzeile nicht, drei Spalten und kleinere Schrift
    spalten, zeile, gr, breite = 2, 40, 16, 820
    if y + ((len(szenen) + 1) // 2) * zeile > 965:
        spalten, zeile, gr, breite = 3, 36, 15, 552
    reihen = (len(szenen) + spalten - 1) // spalten
    for i, z in enumerate(szenen):
        sp = 128 + (i // reihen) * breite
        text(folie, sp, y + (i % reihen) * zeile, breite - 20, zeile - 4, '›  ' + z, gr, s.stark)


def bereiche(zahlen):
    """[4, 5, 6, 9] → „4–6, 9“."""
    teile, z = [], sorted(set(zahlen))
    i = 0
    while i < len(z):
        j = i
        while j + 1 < len(z) and z[j + 1] == z[j] + 1:
            j += 1
        teile.append(str(z[i]) if j == i else f'{z[i]}–{z[j]}')
        i = j + 1
    return ', '.join(teile)


def folie_bauen(praes, f, nr, ordner):
    folie = praes.slides.add_slide(praes.slide_layouts[6])
    s = Stil(f.get('hintergrund', 'hell'))
    hg = folie.background.fill
    hg.solid()
    hg.fore_color.rgb = farbe(s.grund)
    if f.get('kapitel'):
        kapitel(folie, f, s)
    elif f.get('zuordnung'):
        uebersicht(folie, f, s)
    elif f.get('bild'):
        szene(folie, f, s, ordner)
    elif f.get('h1'):
        if f.get('logo'):
            folie.shapes.add_picture(str(ordner / f['logo']), e(128), e(128), height=e(128))
        text(folie, 128, 560, 1600, 30, f['eyebrow'].upper(), 12, s.marke, fett=True, sperrung=300)
        text(folie, 128, 610, 1600, 240, f['h1'], 54, s.titel, fett=True, abstand=0.95, name='Titel')
        if f.get('lead'):
            text(folie, 128, 860, 1500, 80, f['lead'], 18, s.text)
    elif f.get('aussage'):
        oben = 128
        if f.get('logo'):
            folie.shapes.add_picture(str(ordner / f['logo']), e(128), e(128), height=e(96))
            oben = 470
        else:
            oben = 300
        text(folie, 128, oben, 1600, 30, f['eyebrow'].upper(), 12, s.marke, fett=True, sperrung=300)
        gross = 40
        inhalt = [dict(l, text=' '.join(l['text'].split()) + (' ' if l['text'].endswith(' ') or not l.get('gelb') else '')) for l in f['aussage']]
        hh = hoehe(laeufe_text(inhalt), 1600, gross, 1.05)
        text(folie, 128, oben + 48, 1600, hh, inhalt, gross, s.titel, fett=True, abstand=1.05, name='Aussage')
        y = oben + 48 + hh + 48
        if f.get('pillen'):
            pillen(folie, f['pillen'], 128, y, s)
    elif f.get('karten'):
        karten(folie, f, s)
    fuss(folie, f, s, nr)
    if f.get('notiz'):
        folie.notes_slide.notes_text_frame.text = f['notiz']


def bauen(name):
    ordner = WURZEL / 'docs/praesentation' / name
    daten = json.loads((ordner / 'folien.json').read_text(encoding='utf-8'))
    praes = Presentation()
    praes.slide_width, praes.slide_height = e(1920), e(1080)
    praes.core_properties.title = daten['titel']
    praes.core_properties.author = 'VereinPerfekt'
    for nr, f in enumerate(daten['folien'], 1):
        folie_bauen(praes, f, nr, ordner)
    ziel = ordner / f'{name}.pptx'
    praes.save(ziel)
    print(f'{ziel.relative_to(WURZEL)}: {len(daten["folien"])} Folien')


if __name__ == '__main__':
    namen = sys.argv[1:] or sorted(p.parent.name for p in (WURZEL / 'docs/praesentation').glob('*/folien.json'))
    for n in namen:
        bauen(n)
