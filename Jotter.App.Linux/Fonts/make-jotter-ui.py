"""
Makes the UI font of Jotter on Linux from Microsoft's Selawik (SIL Open Font License, https://github.com/microsoft/Selawik).

Selawik has the letter widths of Segoe UI, the font of the Windows app, but a lower line: 1.2 instead of 1.33 times the size. Jotter
lays out its windows by the line height, so the fonts made here get that of Segoe UI, and the few signs Jotter draws as text that
Selawik lacks. The license keeps the name "Selawik" for the original, so these are called "Jotter UI".

    python3 make-jotter-ui.py <folder with selawk.ttf, selawksb.ttf and selawkb.ttf> <output folder>
"""
import sys
from fontTools.ttLib import TTFont
from fontTools.pens.ttGlyphPen import TTGlyphPen

FAMILY = "Jotter UI"
FACES = [("selawk.ttf", "Regular", 400), ("selawksb.ttf", "SemiBold", 600), ("selawkb.ttf", "Bold", 700)]


def line(pen, a, b, w):
    """A stroke of this width from a to b, as a filled bar."""
    (x1, y1), (x2, y2) = a, b
    d = ((x2 - x1) ** 2 + (y2 - y1) ** 2) ** 0.5
    nx, ny = -(y2 - y1) / d * w / 2, (x2 - x1) / d * w / 2
    points = [(x1 + nx, y1 + ny), (x2 + nx, y2 + ny), (x2 - nx, y2 - ny), (x1 - nx, y1 - ny)]
    pen.moveTo(tuple(map(round, points[0])))
    for p in points[1:]:
        pen.lineTo(tuple(map(round, p)))
    pen.closePath()


def sign(font, name, code, width, strokes, weight):
    pen = TTGlyphPen(None)
    for a, b in strokes:
        line(pen, a, b, weight)
    glyph = pen.glyph()
    font.setGlyphOrder(font.getGlyphOrder() + [name])
    font["glyf"][name] = glyph
    glyph.recalcBounds(font["glyf"])
    font["hmtx"][name] = (width, glyph.xMin)
    for table in font["cmap"].tables:
        if table.isUnicode():
            table.cmap[code] = name


def make(source, target, style, weight):
    font = TTFont(source)
    font["hhea"].ascent, font["hhea"].descent, font["hhea"].lineGap = 2210, -514, 0      # Segoe UI
    os2 = font["OS/2"]
    os2.sTypoAscender, os2.sTypoDescender, os2.sTypoLineGap = 2210, -514, 0
    os2.usWinAscent, os2.usWinDescent = 2210, 514
    os2.usWeightClass = weight
    stroke = {400: 170, 600: 230, 700: 280}[weight]
    sign(font, "checkmark", 0x2713, 1650, [((260, 620), (640, 180)), ((560, 170), (1390, 1230))], stroke)
    sign(font, "ballotx", 0x2715, 1600, [((280, 200), (1320, 1240)), ((280, 1240), (1320, 200))], stroke)
    sign(font, "minusmath", 0x2212, 1401, [((180, 720), (1221, 720))], stroke)
    for tag in ("DSIG",):                                                              # signed for the original only
        if tag in font:
            del font[tag]
    names = font["name"]
    keep = {0, 7, 13, 14}                                                              # copyright, trademark, license
    names.names = [n for n in names.names if n.nameID in keep]
    full = FAMILY if style == "Regular" else f"{FAMILY} {style}"
    plain = style in ("Regular", "Bold")
    texts = {1: FAMILY if plain else full, 2: style if plain else "Regular", 3: f"Jotter: {full}", 4: full, 5: "Version 1.0; based on Selawik 1.01",
             6: full.replace(" ", ""), 10: "Selawik with the line height of Segoe UI and a few more signs, made for Jotter."}
    if not plain:
        texts |= {16: FAMILY, 17: style}
    for name_id, text in texts.items():
        names.setName(text, name_id, 3, 1, 0x409)
    font.save(target)


if __name__ == "__main__":
    for file, style, weight in FACES:
        make(f"{sys.argv[1]}/{file}", f"{sys.argv[2]}/JotterUI-{style}.ttf", style, weight)
