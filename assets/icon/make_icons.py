#!/usr/bin/env python3
"""Regenerates every Jotter icon from assets/icon/source.png.

Traces the feather from the source raster into a vector, writes the SVG masters to assets/icon/ and renders the
Windows .ico files, the Android/Wear vector drawables, the legacy launcher PNGs and the README logo.
Needs: pip install opencv-python-headless numpy pillow cairosvg   Run from the repository root.
"""
import io, pathlib
import cv2, numpy as np, cairosvg
from PIL import Image

ROOT = pathlib.Path(__file__).resolve().parents[2]
HERE = ROOT / "assets/icon"
SCALE = 4  # trace at 4x the source resolution

# ---------- trace ----------
src = cv2.imread(str(HERE / "source.png"), cv2.IMREAD_UNCHANGED)[:, :, :3]
hsv = cv2.cvtColor(src, cv2.COLOR_BGR2HSV)
light = ((hsv[:, :, 2] > 150) & (hsv[:, :, 1] < 110)) | ((hsv[:, :, 2] > 90) & (hsv[:, :, 1] >= 110) & (hsv[:, :, 0] > 5) & (hsv[:, :, 0] < 35))
light = light.astype(np.uint8) * 255
light[:30] = 0  # nothing of the tile's edge
yy, xx = np.mgrid[:light.shape[0], :light.shape[1]]
feather_only = light.copy()
feather_only[((xx > 135) & (yy > 340)) | (yy > 412)] = 0  # cut off the line and the sound waves

def trace(mask, eps=0.9):
    """Returns (bbox, [contours]) of the mask as smooth polylines in source pixels."""
    big = cv2.resize(mask, None, fx=SCALE, fy=SCALE, interpolation=cv2.INTER_CUBIC)
    big = cv2.GaussianBlur(big, (0, 0), SCALE * 0.5)
    big = (big > 127).astype(np.uint8) * 255
    cs, hier = cv2.findContours(big, cv2.RETR_CCOMP, cv2.CHAIN_APPROX_NONE)
    out = []
    for c in cs:
        if cv2.contourArea(c) < 6 * SCALE * SCALE: continue
        a = cv2.approxPolyDP(c, eps, True)[:, 0, :].astype(float) / SCALE
        out.append(a)
    return out

def bbox(cs):
    p = np.vstack(cs); return p.min(0), p.max(0)

# small variant (tray, notification, tiny app icon sizes): feather + thickened line + two bold wave arcs
small = feather_only.copy()
line = light.copy(); line[~(((xx > 135) & (yy > 340) & (xx < 330)) | ((yy > 412) & (xx < 330)))] = 0
small = np.maximum(small, cv2.dilate(line, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (13, 13))))
for cx, ry, rx in ((338, 40, 14), (372, 28, 11)):   # right-facing arcs standing for the sound waves
    cv2.ellipse(small, (cx, 395), (rx, ry), 0, -70, 70, 255, 11, cv2.LINE_AA)
small_cs = trace(small)
full_cs = trace(light)
feather_cs = trace(feather_only)

# the logo without its background, for the apps: the same feather, only the line and the sound wave a little bolder, so that
# they survive 28dp; and the quill alone, for the corner of the record widget, which has no room for the line
parts, label, box, _ = cv2.connectedComponentsWithStats(light, connectivity=8)
line_only = np.isin(label, [i for i in range(1, parts) if box[i][cv2.CC_STAT_TOP] > 340]).astype(np.uint8) * 255
quill = cv2.subtract(light, line_only)
quill_cs = trace(quill)
logo_cs = trace(np.maximum(quill, cv2.dilate(line_only, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (3, 3)))))

def path_d(cs, tf, nd=1):
    parts = []
    for c in cs:
        pts = [tf(p) for p in c]
        parts.append("M" + " ".join(f"{x:.{nd}f},{y:.{nd}f}" for x, y in pts) + "z")
    return "".join(parts)

def fit(cs, size, frac, cx=None, cy=None, bias=(0, 0)):
    """Transform placing the contours' bbox centre at (cx,cy) with the larger side = frac*size."""
    lo, hi = bbox(cs); w, h = hi - lo
    s = frac * size / max(w, h)
    cx = size / 2 if cx is None else cx; cy = size / 2 if cy is None else cy
    mid = (lo + hi) / 2
    return lambda p: ((p[0] - mid[0]) * s + cx + bias[0], (p[1] - mid[1]) * s + cy + bias[1])

GRAD = ('<linearGradient id="f" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#FFFDF6"/>'
        '<stop offset="0.55" stop-color="#F6E8C4"/><stop offset="1" stop-color="#DDA640"/></linearGradient>')
BG = ('<linearGradient id="b" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#3C3F45"/>'
      '<stop offset="1" stop-color="#25272B"/></linearGradient>')

def svg(body, size=1024): return f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {size} {size}" width="{size}" height="{size}">{body}</svg>'

def full_icon(frac=0.66, tile=True, size=1024, cs=None):
    cs = cs or full_cs
    tf = fit(cs, size, frac)
    m = round(size * 0.035)  # tile margin scales with the render size
    bg = f'<rect x="{m}" y="{m}" width="{size-2*m}" height="{size-2*m}" rx="{(size-2*m)*0.225:.0f}" fill="url(#b)"/>' if tile else ""
    return svg(f'<defs>{GRAD}{BG}</defs>{bg}<path fill="url(#f)" fill-rule="evenodd" d="{path_d(cs, tf)}"/>', size)

def tray_icon(fill, size=256, thick=0):
    # feather plus line, as large as possible, a little thicker so it survives 16px
    tf = fit(small_cs, size, 0.94)
    d = path_d(small_cs, tf)
    stroke = f'stroke="{fill}" stroke-width="{thick}" stroke-linejoin="round"'
    return svg(f'<path fill="{fill}" {stroke} fill-rule="evenodd" d="{d}"/>', size)

def png(svg_text, px):
    return Image.open(io.BytesIO(cairosvg.svg2png(bytestring=svg_text.encode(), output_width=px, output_height=px))).convert("RGBA")

def ico(path, svg_for_size, sizes=(16, 20, 24, 32, 40, 48, 64, 128, 256)):
    imgs = [png(svg_for_size(s), s) for s in sizes]
    imgs[-1].save(path, format="ICO", sizes=[(s, s) for s in sizes], append_images=imgs[:-1])

# ---------- masters ----------
(HERE / "jotter-icon.svg").write_text(full_icon())
(HERE / "jotter-feather.svg").write_text(svg(f'<defs>{GRAD}</defs><path fill="url(#f)" fill-rule="evenodd" d="{path_d(full_cs, fit(full_cs, 1024, 0.9))}"/>'))
png(full_icon(), 512).save(ROOT / "docs/icon.png")

# ---------- Windows ----------
A = ROOT / "Jotter.App/Assets"
ico(A / "Jotter.ico", lambda s: full_icon(0.68, size=s * 4) if s > 32 else full_icon(0.76, size=s * 4, cs=small_cs))
# tray: cream feather for a dark taskbar, graphite feather for a light one; hairline outline
ico(A / "TrayDark.ico", lambda s: tray_icon("#F6E8C4", s * 4, thick=s * 4 * 0.006))
ico(A / "TrayLight.ico", lambda s: tray_icon("#2B2E33", s * 4, thick=s * 4 * 0.006))

# ---------- Android ----------
AR = ROOT / "android/app/src/main/res"
def vd(cs, tf, extra="", w=108, vp=108, nd=2):
    return path_d(cs, tf, nd)

def vector(name, body, w=108, vp=108, tint=None):
    t = f' android:tint="{tint}"' if tint else ""
    (name).write_text(f'<vector xmlns:android="http://schemas.android.com/apk/res/android"\n    xmlns:aapt="http://schemas.android.com/aapt"\n'
                      f'    android:width="{w}dp" android:height="{w}dp" android:viewportWidth="{vp}" android:viewportHeight="{vp}"{t}>\n{body}</vector>\n')

def gradient_fill(d):
    return (f'    <path android:pathData="{d}" android:fillType="evenOdd">\n        <aapt:attr name="android:fillColor">\n'
            '            <gradient android:type="linear" android:startX="54" android:startY="22" android:endX="54" android:endY="86">\n'
            '                <item android:offset="0" android:color="#FFFDF6" />\n                <item android:offset="0.55" android:color="#F6E8C4" />\n'
            '                <item android:offset="1" android:color="#DDA640" />\n            </gradient>\n        </aapt:attr>\n    </path>\n')

# adaptive foreground: the feather stays inside the 66dp safe zone (60% of the 108dp canvas)
tf = fit(full_cs, 108, 0.56)
d_fg = path_d(full_cs, tf, 1)
vector(AR / "drawable/ic_launcher_foreground.xml", "    <!-- Jotter feather; generated by assets/icon/make_icons.py -->\n" + gradient_fill(d_fg))
vector(AR / "drawable/ic_launcher_monochrome.xml", f'    <path android:fillColor="#000000" android:fillType="evenOdd" android:pathData="{d_fg}" />\n')
# notification icon: feather silhouette only, 24dp
tf_n = fit(small_cs, 24, 0.94)
vector(AR / "drawable/ic_stat_feather.xml", f'    <path android:fillColor="#FFFFFF" android:fillType="evenOdd" android:pathData="{path_d(small_cs, tf_n, 1)}" />\n', w=24, vp=24)
# the logo in the app and in the widgets; the colors follow light and dark (values, values-night)
for name, cs in {"ic_feather": logo_cs, "ic_quill": quill_cs}.items():
    vector(AR / f"drawable/{name}.xml", "    <!-- Jotter feather; generated by assets/icon/make_icons.py -->\n"
           + f'    <path android:pathData="{path_d(cs, fit(cs, 24, 0.96), 2)}" android:fillType="evenOdd">\n        <aapt:attr name="android:fillColor">\n'
           '            <gradient android:type="linear" android:startX="12" android:startY="0" android:endX="12" android:endY="24">\n'
           '                <item android:offset="0" android:color="@color/feather_top" />\n                <item android:offset="0.55" android:color="@color/feather_middle" />\n'
           '                <item android:offset="1" android:color="@color/feather_bottom" />\n            </gradient>\n        </aapt:attr>\n    </path>\n', w=24, vp=24)
# watch face icon while recording: feather and line, a little bolder; the arcs would blur at that size
watch = small.copy(); watch[(xx > 318) & (yy > 340)] = 0
watch_cs = trace(cv2.dilate(watch, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (5, 5))))
vector(ROOT / "wear/app/src/main/res/drawable/ic_stat_feather.xml", f'    <path android:fillColor="#FFFFFF" android:fillType="evenOdd" android:pathData="{path_d(watch_cs, fit(watch_cs, 24, 0.96), 1)}" />\n', w=24, vp=24)
# legacy launcher PNGs for the density buckets
for dens, px in {"mdpi": 48, "hdpi": 72, "xhdpi": 96, "xxhdpi": 144, "xxxhdpi": 192}.items():
    out = AR / f"mipmap-{dens}"; out.mkdir(exist_ok=True)
    png(full_icon(0.66, size=px * 4), px).save(out / "ic_launcher.png")

# ---------- Wear OS ----------
WR = ROOT / "wear/app/src/main/res/drawable"
tfw = fit(full_cs, 108, 0.56)
body = ('    <path android:pathData="M54,54m-54,0a54,54 0,1 1,108 0a54,54 0,1 1,-108 0">\n        <aapt:attr name="android:fillColor">\n'
        '            <gradient android:type="linear" android:startX="54" android:startY="0" android:endX="54" android:endY="108">\n'
        '                <item android:offset="0" android:color="#3C3F45" />\n                <item android:offset="1" android:color="#25272B" />\n            </gradient>\n'
        '        </aapt:attr>\n    </path>\n' + gradient_fill(path_d(full_cs, tfw, 1)))
vector(WR / "ic_launcher.xml", body, w=48)
print("done")

# ---------- splash screens (Android 12+ animated icon and the pre-12 launch window; same drawable) ----------
# 240dp canvas: Android 12 masks the icon to a circle of 2/3 of it, so the graphite disc (r=62) and the feather stay inside.
tfs = fit(full_cs, 240, 0.40)  # feather ~96 of 240, inside both the disc and the square
splash = ('    <path android:pathData="M120,120m-62,0a62,62 0 1 1,124 0a62,62 0 1 1,-124 0">\n        <aapt:attr name="android:fillColor">\n'
          '            <gradient android:type="linear" android:startX="120" android:startY="58" android:endX="120" android:endY="182">\n'
          '                <item android:offset="0" android:color="#3C3F45" />\n                <item android:offset="1" android:color="#25272B" />\n            </gradient>\n'
          '        </aapt:attr>\n    </path>\n'
          + gradient_fill(path_d(full_cs, tfs, 1)).replace('startY="22"', 'startY="86"').replace('endY="86"', 'endY="154"').replace('startX="54"', 'startX="120"').replace('endX="54"', 'endX="120"'))
vector(WR / "ic_splash.xml", splash, w=240, vp=240)   # Wear OS: round
# Android: the rounded square of the app icon (side 108 of 240, so it stays inside the 2/3 circle of the Android 12 splash)
splash_sq = splash.replace('    <path android:pathData="M120,120m-62,0a62,62 0 1 1,124 0a62,62 0 1 1,-124 0">',
                           '    <path android:pathData="M144,66H96A30,30 0 0 0 66,96V144A30,30 0 0 0 96,174H144A30,30 0 0 0 174,144V96A30,30 0 0 0 144,66z">')
vector(AR / "drawable/ic_splash.xml", splash_sq, w=240, vp=240)

# Android tablets (sw600dp), Android 12+: the system never shows more than the 2/3 circle (r=80). The square stays a square there
# (Tobias), so it can only grow until its corners touch that circle.
splash_lg = '    <group android:pivotX="120" android:pivotY="120" android:scaleX="1.05" android:scaleY="1.05">\n' + splash_sq + '    </group>\n'
(AR / "drawable-sw600dp-v31").mkdir(exist_ok=True)
vector(AR / "drawable-sw600dp-v31/ic_launch.xml", splash_lg, w=240, vp=240)
