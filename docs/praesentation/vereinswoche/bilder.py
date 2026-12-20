#!/usr/bin/env python3
"""Bildschirmfotos (PNG aus werkzeuge/app-bilder.mjs) für die Folien aufbereiten: leere Fläche unten abschneiden, als JPEG nach bilder/ legen.

Aufruf:  py -3 docs/praesentation/vereinswoche/bilder.py <ordner mit png> [name …]
"""
import sys
from pathlib import Path

from PIL import Image, ImageStat

ZIEL = Path(__file__).resolve().parent / 'bilder'


def aufbereiten(quelle: Path):
    im = Image.open(quelle).convert('RGB')
    if im.width > 2 * 1200:  # Arbeitsplatz (1280 CSS-Pixel, doppelte Dichte); Handy und Monitor bleiben unbeschnitten
        g, unten = im.convert('L'), im.height
        while unten > im.width // 2 and ImageStat.Stat(g.crop((0, unten - 8, im.width, unten))).stddev[0] <= 3:
            unten -= 8
        im = im.crop((0, 0, im.width, min(im.height, unten + 48)))
    im.save(ZIEL / (quelle.stem + '.jpg'), quality=86, optimize=True)


if __name__ == '__main__':
    namen = set(sys.argv[2:])
    for f in sorted(Path(sys.argv[1]).glob('*.png')):
        if not namen or f.stem in namen:
            aufbereiten(f)
            print('ok', f.stem)
