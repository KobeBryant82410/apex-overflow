"""Procedural original Traditional-Chinese Hong Kong shop sign atlases.

Derived from field/reference-photo features (colours, layouts, frames, neon tube
pairings, pawnshop bat-coin motif, calligraphy vs heavy sans typography).
No photographic pixels are reused.

Outputs (2048x2048 RGBA PNG):
  <out_dir>/sign_fascia_atlas.png   14 horizontal lightbox slots (ratios 4:1, 3.556:1, 3.2:1)
  <out_dir>/sign_blade_atlas.png    6 vertical + 3 horizontal blade + 5 square badge slots

Usage: python tools/03_materials/hongkong_signs/generate_sign_atlas.py [out_dir]
"""
import json
import math
import os
import random
import sys
from PIL import Image, ImageDraw, ImageFilter, ImageFont

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
OUT_DIR = sys.argv[1] if len(sys.argv) > 1 else os.path.join(
    ROOT, "release", "godot", "assets", "models", "hongkong", "routes", "signs")
os.makedirs(OUT_DIR, exist_ok=True)

FONT_SANS = "C:/Windows/Fonts/msjhbd.ttc"      # Microsoft JhengHei Bold (Traditional)
FONT_KAI = "C:/Windows/Fonts/STKAITI.TTF"      # KaiTi calligraphy (Traditional glyphs)
FONT_LATIN = "C:/Windows/Fonts/arialbd.ttf"
FONT_SERIF = "C:/Windows/Fonts/georgiab.ttf"

_fcache = {}
def font(path, size):
    key = (path, int(size))
    if key not in _fcache:
        _fcache[key] = ImageFont.truetype(path, int(size))
    return _fcache[key]

def assert_glyphs(text, path):
    f = font(path, 48)
    missing_ref = bytes(f.getmask(chr(0xE000)))
    for ch in set(text):
        if ch.strip() and bytes(f.getmask(ch)) == missing_ref:
            raise RuntimeError(f"Missing glyph {ch!r} (U+{ord(ch):04X}) in {path}")

def hexrgb(h):
    h = h.lstrip("#")
    return tuple(int(h[i:i+2], 16) for i in (0, 2, 4))

def lerp(a, b, t):
    return tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(3))

def fit_font(text, path, max_w, start_size, stroke=0):
    size = start_size
    while size > 12:
        f = font(path, size)
        bb = f.getbbox(text, stroke_width=stroke)
        if bb[2] - bb[0] <= max_w:
            return f, size
        size -= 2
    return font(path, size), size

def text_wh(text, f, stroke=0):
    bb = f.getbbox(text, stroke_width=stroke)
    return bb[2] - bb[0], bb[3] - bb[1], bb

def draw_centered(draw, cx, cy, text, path, size, fill, max_w=None, stroke=0, stroke_fill=None,
                  shadow=None, shadow_off=4, spacing=0):
    assert_glyphs(text, path)
    if max_w:
        f, size = fit_font(text, path, max_w, size, stroke)
    else:
        f = font(path, size)
    w, h, bb = text_wh(text, f, stroke)
    x = cx - w / 2 - bb[0]
    y = cy - h / 2 - bb[1]
    if shadow is not None:
        draw.text((x + shadow_off, y + shadow_off), text, font=f, fill=shadow,
                  stroke_width=stroke, stroke_fill=shadow, spacing=spacing)
    draw.text((x, y), text, font=f, fill=fill, stroke_width=stroke,
              stroke_fill=stroke_fill or fill, spacing=spacing)
    return w, size

def acrylic_bg(w, h, base_hex, hi_hex=None, lo_hex=None, rim="#c9ced2", corner_bolts=True):
    """Acrylic lightbox face with soft centre illumination, bevelled aluminium rim."""
    base = hexrgb(base_hex)
    hi = hexrgb(hi_hex) if hi_hex else lerp(base, (255, 255, 255), 0.20)
    lo = hexrgb(lo_hex) if lo_hex else lerp(base, (0, 0, 0), 0.14)
    im = Image.new("RGB", (w, h))
    px = im.load()
    for y in range(h):
        for x in range(w):
            # radial-ish lamp diffusion from centre + slight top-down gradient
            dx = (x - w * 0.5) / (w * 0.5)
            dy = (y - h * 0.5) / (h * 0.5)
            d = min(1.0, math.sqrt(dx * dx * 0.6 + dy * dy * 0.85))
            col = lerp(hi, base, min(1.0, d * 1.35)) if d < 0.72 else lerp(base, lo, (d - 0.72) / 0.28)
            # subtle vertical light-tube banding (diffused T8 tubes behind acrylic)
            band = 0.985 + 0.015 * math.cos(x * 2 * math.pi / max(40.0, w / 9.0))
            px[x, y] = tuple(min(255, int(c * band)) for c in col)
    d = ImageDraw.Draw(im)
    # outer aluminium frame + inner highlight bevel
    b = max(5, int(min(w, h) * 0.028))
    for i in range(b):
        shade = lerp(hexrgb("#8e959c"), hexrgb("#e3e7ea"), i / max(1, b - 1))
        d.rectangle([i, i, w - 1 - i, h - 1 - i], outline=shade)
    d.rectangle([b + 2, b + 2, w - 3 - b - 2, h - 3 - b - 2], outline=lerp(base, (0, 0, 0), 0.32), width=2)
    if corner_bolts:
        r = max(3, b // 2)
        for bx in (b + 6, w - b - 7):
            for by in (b + 6, h - b - 7):
                d.ellipse([bx - r, by - r, bx + r, by + r], fill=hexrgb("#5d646b"), outline=hexrgb("#dfe4e8"))
    # faint acrylic sheen diagonal
    sheen = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    sd = ImageDraw.Draw(sheen)
    sd.polygon([(w * 0.08, 0), (w * 0.20, 0), (w * 0.06, h), (0, h)], fill=(255, 255, 255, 16))
    im = Image.alpha_composite(im.convert("RGBA"), sheen).convert("RGB")
    d = ImageDraw.Draw(im)
    return im, d

def neon_tube_line(base, pts, color_hex, width=7, closed=False, glow_radius=16, glow_alpha=170):
    """Draw a glowing neon glass tube with halo, saturated body and hot core."""
    col = hexrgb(color_hex)
    if closed:
        pts = list(pts) + [pts[0]]
    # wide outer bloom
    bloom = Image.new("RGBA", base.size, (0, 0, 0, 0))
    bd = ImageDraw.Draw(bloom)
    bd.line(pts, fill=col + (glow_alpha,), width=width * 3, joint="curve")
    bloom = bloom.filter(ImageFilter.GaussianBlur(glow_radius))
    base.alpha_composite(bloom)
    # mid halo
    mid = Image.new("RGBA", base.size, (0, 0, 0, 0))
    md = ImageDraw.Draw(mid)
    md.line(pts, fill=col + (210,), width=width * 2, joint="curve")
    mid = mid.filter(ImageFilter.GaussianBlur(max(3, width // 2)))
    base.alpha_composite(mid)
    d = ImageDraw.Draw(base)
    d.line(pts, fill=col + (255,), width=width, joint="curve")
    core = lerp(col, (255, 255, 255), 0.72)
    d.line(pts, fill=core + (255,), width=max(2, width // 3), joint="curve")

def neon_text(base, cx, cy, text, path, size, color_hex, max_w=None, stroke=2, vertical=False, line_gap=1.12):
    assert_glyphs(text, path)
    col = hexrgb(color_hex)
    core = lerp(col, (255, 255, 255), 0.36)
    halo = Image.new("RGBA", base.size, (0, 0, 0, 0))
    hd = ImageDraw.Draw(halo)
    body = Image.new("RGBA", base.size, (0, 0, 0, 0))
    bd = ImageDraw.Draw(body)
    top = Image.new("RGBA", base.size, (0, 0, 0, 0))
    td = ImageDraw.Draw(top)

    if vertical:
        chars = list(text)
        f = font(path, size)
        # compute total height with spacing
        pitch = size * line_gap
        total_h = pitch * (len(chars) - 1) + size
        start_y = cy - total_h / 2 + size / 2
        for i, ch in enumerate(chars):
            yy = start_y + i * pitch
            for layer_draw in (hd, bd, td):
                w, h, bb = text_wh(ch, f, stroke)
                xx, y0 = cx - w / 2 - bb[0], yy - h / 2 - bb[1]
                if layer_draw is hd:
                    layer_draw.text((xx, y0), ch, font=f, fill=col + (235,), stroke_width=stroke + 4, stroke_fill=col + (190,))
                elif layer_draw is bd:
                    layer_draw.text((xx, y0), ch, font=f, fill=col + (255,), stroke_width=stroke, stroke_fill=col + (255,))
                else:
                    layer_draw.text((xx, y0), ch, font=f, fill=core + (255,), stroke_width=0)
    else:
        f, size2 = fit_font(text, path, max_w or base.width - 60, size, stroke)
        w, h, bb = text_wh(text, f, stroke)
        xx, y0 = cx - w / 2 - bb[0], cy - h / 2 - bb[1]
        hd.text((xx, y0), text, font=f, fill=col + (235,), stroke_width=stroke + 5, stroke_fill=col + (200,))
        bd.text((xx, y0), text, font=f, fill=col + (255,), stroke_width=stroke, stroke_fill=col + (255,))
        td.text((xx, y0), text, font=f, fill=core + (255,), stroke_width=0)
    halo = halo.filter(ImageFilter.GaussianBlur(size * 0.14 + 5))
    base.alpha_composite(halo)
    base.alpha_composite(body)
    base.alpha_composite(top)

def meander_border(d, w, h, margin, cell, color_hex, thick=4):
    """Greek-key / hui-wen (回紋) geometric border typical of pawnshop & gold-shop signs."""
    col = hexrgb(color_hex)
    # Outer solid hairline + repeating stepped key motif along top and bottom
    d.rectangle([margin, margin, w - margin - 1, h - margin - 1], outline=col, width=thick)
    m2 = margin + thick + 4
    for x in range(m2 + cell, w - m2 - cell, cell):
        pts_top = [(x, m2 + cell), (x, m2), (x + cell - 4, m2), (x + cell - 4, m2 + cell // 2),
                   (x + 4, m2 + cell // 2)]
        pts_bot = [(px, h - 1 - py) for px, py in pts_top]
        d.line(pts_top, fill=col, width=max(2, thick // 2 + 1))
        d.line(pts_bot, fill=col, width=max(2, thick // 2 + 1))

def green_cross(d, cx, cy, r, fill_hex="#ffffff", inner_hex="#159a55"):
    f = hexrgb(fill_hex)
    w = int(r * 0.62)
    d.rounded_rectangle([cx - r, cy - r, cx + r, cy + r], radius=int(r * 0.18), fill=hexrgb(inner_hex) if inner_hex else None)
    d.rectangle([cx - w // 2, cy - int(r * 0.78), cx + w // 2, cy + int(r * 0.78)], fill=f)
    d.rectangle([cx - int(r * 0.78), cy - w // 2, cx + int(r * 0.78), cy + w // 2], fill=f)

# -------------------- FASCIA ATLAS (2048x2048) --------------------

FASCIA_RECTS = [
    (0, 0, 1024, 256), (1024, 0, 1024, 256),
    (0, 256, 1024, 256), (1024, 256, 1024, 256),
    (0, 512, 1024, 288), (1024, 512, 1024, 288),
    (0, 800, 1024, 288), (1024, 800, 1024, 288),
    (0, 1088, 1024, 320), (1024, 1088, 1024, 320),
    (0, 1408, 1024, 320), (1024, 1408, 1024, 320),
    (0, 1728, 1024, 320), (1024, 1728, 1024, 320),
]

def build_fascia():
    A = Image.new("RGB", (2048, 2048), (40, 44, 48))

    # 0: Seafood / sauce garden — vermilion red, cream calligraphy, white English (ref: 喜珍醬園 / 華記海味)
    im, d = acrylic_bg(1024, 256, "#cf2018", "#e33226", "#a91611", rim="#d6cfc0")
    d.rectangle([26, 24, 998, 230], outline=hexrgb("#f6d98b"), width=3)
    # red seal stamp on left
    d.rectangle([46, 58, 126, 194], fill=hexrgb("#9e120e"), outline=hexrgb("#f6d98b"), width=3)
    
    for _i, _ch in enumerate("老字號"):
        draw_centered(d, 86, 88 + _i * 38, _ch, FONT_KAI, 30, hexrgb("#ffe8a8"))
    draw_centered(d, 545, 104, "華記海鮮醬園", FONT_KAI, 132, hexrgb("#fff6df"), max_w=810, stroke=2, stroke_fill=hexrgb("#fff6df"), shadow=hexrgb("#6e0c08"), shadow_off=6)
    draw_centered(d, 545, 204, "WAH KEE SEAFOOD & SAUCE CO.", FONT_LATIN, 34, hexrgb("#ffe9b0"), max_w=800)
    A.paste(im, FASCIA_RECTS[0][:2])

    # 1: Hotpot — red bg, gold characters (ref: 紅底金/黃字火鍋)
    im, d = acrylic_bg(1024, 256, "#b8181b", "#d42c2c", "#8e0f12", rim="#c8a44e")
    d.rectangle([24, 22, 1000, 234], outline=hexrgb("#f3c65a"), width=5)
    d.ellipse([42, 52, 178, 204], fill=hexrgb("#f5c84c"), outline=hexrgb("#7d0c0e"), width=5)
    draw_centered(d, 110, 128, "鍋", FONT_KAI, 100, hexrgb("#a61316"), stroke=2, stroke_fill=hexrgb("#a61316"))
    draw_centered(d, 580, 104, "四季老火鍋", FONT_KAI, 136, hexrgb("#ffd65c"), max_w=790, stroke=2, stroke_fill=hexrgb("#ffd65c"), shadow=hexrgb("#56080a"), shadow_off=6)
    draw_centered(d, 580, 205, "SICHUAN HOT POT · 麻辣鮮香", FONT_SANS, 32, hexrgb("#fff0c2"), max_w=780)
    A.paste(im, FASCIA_RECTS[1][:2])

    # 2: Cha-chaan-teng / ice room — jade green + cream-yellow, white bold (HK cafe classic)
    im, d = acrylic_bg(1024, 256, "#0f7c5c", "#19966f", "#0a5e45", rim="#d7d9cf")
    d.rectangle([24, 22, 1000, 234], outline=hexrgb("#f7d44c"), width=5)
    d.rectangle([24, 206, 1000, 232], fill=hexrgb("#f7d44c"))
    d.ellipse([44, 48, 166, 190], fill=hexrgb("#f7d44c"), outline=hexrgb("#ffffff"), width=4)
    draw_centered(d, 105, 120, "茶", FONT_KAI, 86, hexrgb("#0d684c"))
    draw_centered(d, 575, 104, "龍記冰室", FONT_SANS, 132, hexrgb("#ffffff"), max_w=800, shadow=hexrgb("#073d2c"), shadow_off=5)
    draw_centered(d, 575, 214, "LUNG KEE CAFE · 絲襪奶茶 菠蘿油", FONT_SANS, 29, hexrgb("#0d4f3a"), max_w=790)
    A.paste(im, FASCIA_RECTS[2][:2])

    # 3: Optical — deep navy, white bold sans + yellow accent (chain-store style)
    im, d = acrylic_bg(1024, 256, "#122c5e", "#1b3f7c", "#0b1d42", rim="#bfc9d6")
    d.rectangle([0, 214, 1024, 256], fill=hexrgb("#f3c520"))
    # minimal glasses icon left
    ic = hexrgb("#ffffff")
    d.rounded_rectangle([44, 78, 118, 138], radius=14, outline=ic, width=8)
    d.rounded_rectangle([136, 78, 210, 138], radius=14, outline=ic, width=8)
    d.line([118, 98, 136, 98], fill=ic, width=8)
    d.arc([14, 56, 62, 100], 180, 280, fill=ic, width=7)
    draw_centered(d, 600, 106, "新華眼鏡行", FONT_SANS, 124, hexrgb("#ffffff"), max_w=770, shadow=hexrgb("#081530"), shadow_off=5)
    draw_centered(d, 512, 234, "SUN WAH OPTICAL  ·  專業驗光", FONT_SANS, 30, hexrgb("#102852"), max_w=820)
    A.paste(im, FASCIA_RECTS[3][:2])

    # 4: Mahjong / entertainment — near-black plum, magenta & gold neon-trimmed lightbox
    im, d = acrylic_bg(1024, 288, "#24112e", "#38183f", "#17091f", rim="#c8b48a")
    d.rectangle([24, 22, 1000, 266], outline=hexrgb("#ff4fa8"), width=5)
    d.rectangle([36, 34, 988, 254], outline=hexrgb("#48e8d8"), width=3)
    draw_centered(d, 512, 126, "金馬娛樂", FONT_KAI, 150, hexrgb("#ff66b8"), max_w=830, stroke=2, stroke_fill=hexrgb("#ffd2ec"), shadow=hexrgb("#6b1450"), shadow_off=6)
    draw_centered(d, 512, 232, "GOLDEN HORSE  ·  24小時麻雀娛樂", FONT_SANS, 34, hexrgb("#6ef5e4"), max_w=860)
    A.paste(im, FASCIA_RECTS[4][:2])

    # 5: Bone-setting / traditional medicine — warm yellow, red characters & red cross (ref: 黃底紅字跌打/藥房)
    im, d = acrylic_bg(1024, 288, "#f3cb2c", "#ffe15c", "#dcae19", rim="#c5b898")
    d.rectangle([24, 22, 1000, 266], outline=hexrgb("#c9201c"), width=7)
    green_cross(d, 106, 144, 48, fill_hex="#fff6dc", inner_hex="#c9201c")
    draw_centered(d, 560, 118, "跌打骨傷科", FONT_KAI, 138, hexrgb("#c51d18"), max_w=800, stroke=1, shadow=hexrgb("#8f6a10"), shadow_off=4)
    draw_centered(d, 560, 228, "跌打推拿  ·  中醫骨科  ·  祖傳跌打酒", FONT_SANS, 33, hexrgb("#3b2a08"), max_w=790)
    A.paste(im, FASCIA_RECTS[5][:2])

    # 6: Jewellery — deep royal blue, pink-gold/white type (ref: 周大福藍底招牌)
    im, d = acrylic_bg(1024, 288, "#132f73", "#1e4497", "#0c1e4d", rim="#d5d9e2")
    d.rectangle([26, 24, 998, 264], outline=hexrgb("#ffffff"), width=3)
    draw_centered(d, 524, 118, "大福珠寶", FONT_KAI, 152, hexrgb("#ff7a9e"), max_w=780, stroke=2, stroke_fill=hexrgb("#ffb3c8"), shadow=hexrgb("#071238"), shadow_off=6)
    draw_centered(d, 524, 234, "TAI FOOK JEWELLERY 金行鑽飾", FONT_SANS, 33, hexrgb("#ffffff"), max_w=850)
    A.paste(im, FASCIA_RECTS[6][:2])

    # 7: Health & beauty chain — Watsons-inspired teal + white (ref: 屈臣氏)
    im, d = acrylic_bg(1024, 288, "#009bb8", "#12b5cf", "#00839b", rim="#d8dde0")
    d.rectangle([0, 242, 1024, 288], fill=hexrgb("#f5f7f5"))
    # rounded droplet badge
    d.ellipse([44, 52, 166, 174], fill=hexrgb("#ffffff"))
    draw_centered(d, 105, 113, "康", FONT_SANS, 68, hexrgb("#0090ab"))
    draw_centered(d, 582, 114, "康臣藥妝", FONT_SANS, 138, hexrgb("#ffffff"), max_w=790, shadow=hexrgb("#006177"), shadow_off=5)
    draw_centered(d, 512, 264, "HEALTH & BEAUTY · 個人護理藥妝", FONT_SANS, 30, hexrgb("#007e99"), max_w=900)
    A.paste(im, FASCIA_RECTS[7][:2])

    # 8: 24h convenience — white with red/orange/green tri-stripe (HK konbini)
    im, d = acrylic_bg(1024, 320, "#f4f2eb", "#ffffff", "#e4e0d4", rim="#c5c8cc")
    # stripes at bottom
    d.rectangle([0, 262, 1024, 280], fill=hexrgb("#e8471c"))
    d.rectangle([0, 280, 1024, 298], fill=hexrgb("#c92324"))
    d.rectangle([0, 298, 1024, 318], fill=hexrgb("#0c8a4b"))
    d.rounded_rectangle([38, 62, 232, 214], radius=22, fill=hexrgb("#e8471c"))
    draw_centered(d, 135, 138, "24", FONT_LATIN, 104, hexrgb("#ffffff"), max_w=170)
    draw_centered(d, 622, 116, "便利士多", FONT_SANS, 134, hexrgb("#d4281e"), max_w=760, shadow=hexrgb("#cfc8b8"), shadow_off=4)
    draw_centered(d, 622, 216, "24小時便利店 · 24 MART", FONT_SANS, 38, hexrgb("#187a48"), max_w=760)
    A.paste(im, FASCIA_RECTS[8][:2])

    # 9: Pawnshop — red field, gold meander border, pawnshop bat-coin crest + big 押 (ref: 押店紅底招牌)
    im, d = acrylic_bg(1024, 320, "#a81816", "#c5241e", "#82100e", rim="#b9a069")
    meander_border(d, 1024, 320, 16, 26, "#f2c14e", thick=6)
    # mini gourd/coin crest on left
    d.ellipse([46, 74, 162, 190], fill=hexrgb("#1c7a54"), outline=hexrgb("#f2c14e"), width=5)
    d.ellipse([56, 82, 152, 178], fill=hexrgb("#c9241c"), outline=hexrgb("#f2c14e"), width=3)
    draw_centered(d, 104, 130, "昌", FONT_KAI, 68, hexrgb("#ffe08a"))
    d.ellipse([62, 168, 146, 252], fill=hexrgb("#1c7a54"), outline=hexrgb("#f2c14e"), width=4)
    draw_centered(d, 104, 210, "押", FONT_KAI, 62, hexrgb("#ffe08a"))
    draw_centered(d, 604, 126, "德昌押", FONT_KAI, 176, hexrgb("#ffe07a"), max_w=640, stroke=2, stroke_fill=hexrgb("#ffe07a"), shadow=hexrgb("#3d0505"), shadow_off=7)
    draw_centered(d, 604, 246, "PAWN SHOP · 通宵營業", FONT_SANS, 36, hexrgb("#fff1c8"), max_w=650)
    A.paste(im, FASCIA_RECTS[9][:2])

    # 10: Pharmacy — bright emerald green, white bold sans + green cross (ref: 祥利/藥房綠底白字)
    im, d = acrylic_bg(1024, 320, "#0e8f52", "#19ab64", "#0a6e3d", rim="#d4dad6")
    d.rectangle([24, 22, 1000, 298], outline=hexrgb("#ffffff"), width=4)
    green_cross(d, 102, 156, 56, fill_hex="#ffffff", inner_hex="#ffffff")
    # draw cross in green cutout: easier -> green cross on white circle
    d.ellipse([36, 90, 168, 222], fill=hexrgb("#ffffff"))
    green_cross(d, 102, 156, 46, fill_hex="#0e8f52", inner_hex=None)
    draw_centered(d, 586, 122, "大眾藥房", FONT_SANS, 150, hexrgb("#ffffff"), max_w=790, shadow=hexrgb("#064c28"), shadow_off=6)
    draw_centered(d, 586, 248, "POPULAR PHARMACY · 註冊藥劑師", FONT_SANS, 33, hexrgb("#e8fff1"), max_w=790)
    A.paste(im, FASCIA_RECTS[10][:2])

    # 11: Tea house — deep crimson, gold KaiTi calligraphy + ornamental corners (ref: 酒樓金漆招牌)
    im, d = acrylic_bg(1024, 320, "#8f161a", "#ad2225", "#680c0f", rim="#c7a356")
    d.rectangle([24, 22, 1000, 298], outline=hexrgb("#eec45c"), width=5)
    d.rectangle([38, 36, 986, 284], outline=hexrgb("#d8a744"), width=2)
    draw_centered(d, 540, 130, "祥雲茶樓", FONT_KAI, 164, hexrgb("#f6cf63"), max_w=780, stroke=2, stroke_fill=hexrgb("#f6cf63"), shadow=hexrgb("#3b0507"), shadow_off=7)
    draw_centered(d, 540, 256, "一盅兩件  ·  CHEUNG WAN TEA HOUSE", FONT_SANS, 32, hexrgb("#ffe8ad"), max_w=820)
    A.paste(im, FASCIA_RECTS[11][:2])

    # 12: Watchmaker — British-racing green, gold crown + gold serif/sans (ref: ROLEX/金行綠金)
    im, d = acrylic_bg(1024, 320, "#104d38", "#176246", "#0a3828", rim="#c8b06a")
    d.rectangle([24, 22, 1000, 298], outline=hexrgb("#e5c269"), width=4)
    # crown polygon
    gc = hexrgb("#e9c45f")
    cx, cy = 118, 132
    d.polygon([(cx - 52, cy + 34), (cx - 62, cy - 34), (cx - 26, cy - 6), (cx, cy - 52), (cx + 26, cy - 6), (cx + 62, cy - 34), (cx + 52, cy + 34)], fill=gc)
    d.rectangle([cx - 52, cy + 42, cx + 52, cy + 56], fill=gc)
    for dx, dy in [(-62, -40), (0, -60), (62, -40)]:
        d.ellipse([cx + dx - 8, cy + dy - 8, cx + dx + 8, cy + dy + 8], fill=gc)
    draw_centered(d, 596, 126, "瑞士名錶", FONT_KAI, 160, hexrgb("#eccb69"), max_w=760, stroke=1, shadow=hexrgb("#052016"), shadow_off=6)
    draw_centered(d, 596, 254, "SWISS WATCH · 鐘錶維修 鑽石金行", FONT_SANS, 32, hexrgb("#e5d6a6"), max_w=770)
    A.paste(im, FASCIA_RECTS[12][:2])

    # 13: Neon-style restaurant fascia — dark teal-black with bright red-gold double border & cream chars
    im, d = acrylic_bg(1024, 320, "#102d28", "#173e37", "#0a1f1b", rim="#b7bfc4")
    d.rectangle([20, 20, 1004, 300], outline=hexrgb("#ff4747"), width=8)
    d.rectangle([34, 34, 990, 286], outline=hexrgb("#ffd34d"), width=4)
    draw_centered(d, 512, 126, "鴻星海鮮酒家", FONT_KAI, 146, hexrgb("#ffdf6b"), max_w=900, stroke=2, stroke_fill=hexrgb("#ffdf6b"), shadow=hexrgb("#4a0808"), shadow_off=5)
    draw_centered(d, 512, 248, "SUPER STAR SEAFOOD RESTAURANT", FONT_LATIN, 34, hexrgb("#54f2c2"), max_w=890)
    A.paste(im, FASCIA_RECTS[13][:2])

    path = os.path.join(OUT_DIR, "sign_fascia_atlas.png")
    A.save(path, "PNG")
    return path

# -------------------- BLADE ATLAS (2048x2048) --------------------

VERT_W, VERT_H = 320, 1120
VERT_RECTS = [(8 + i * 340, 0, VERT_W, VERT_H) for i in range(6)]          # ratio 2/7
HORIZ_RECTS = [(0 + i * 688, 1136, 672, 480) for i in range(3)]            # ratio 7/5 = 1.4
SQUARE_RECTS = [(16 + i * 404, 1632, 384, 384) for i in range(5)]          # ratio 1/1
BLADE_RECTS = VERT_RECTS + HORIZ_RECTS + SQUARE_RECTS
# Brand order aligns with fascia indices 0..13:
#   0..5 vertical slots, 6..8 horizontal slots, 9..13 square slots.

def vertical_bg(w, h, top_hex, bot_hex, rim="#9aa3ac"):
    a, b = hexrgb(top_hex), hexrgb(bot_hex)
    im = Image.new("RGB", (w, h))
    d = ImageDraw.Draw(im)
    for y in range(h):
        d.line([(0, y), (w, y)], fill=lerp(a, b, y / max(1, h - 1)))
    bw = 12
    for i in range(bw):
        d.rectangle([i, i, w - 1 - i, h - 1 - i], outline=lerp(hexrgb(rim), (235, 240, 245), i / bw))
    return im.convert("RGBA")

def build_blade():
    B = Image.new("RGB", (2048, 2048), (38, 42, 46))

    # V0 (brand 0, seafood): classic HK vertical neon — dark navy, cyan outer + magenta inner frame, warm gold/pink chars
    im = vertical_bg(VERT_W, VERT_H, "#0e1828", "#0a1220")
    neon_tube_line(im, [(18, 20), (VERT_W - 18, 20), (VERT_W - 18, VERT_H - 20), (18, VERT_H - 20)], "#3af0ff", width=8, closed=True, glow_radius=18)
    neon_tube_line(im, [(32, 36), (VERT_W - 32, 36), (VERT_W - 32, VERT_H - 36), (32, VERT_H - 36)], "#ff3f96", width=5, closed=True, glow_radius=12)
    neon_text(im, VERT_W // 2, VERT_H // 2 - 20, "海鮮酒家", FONT_KAI, 198, "#ffd24a", stroke=2, vertical=True, line_gap=1.16)
    neon_text(im, VERT_W // 2, VERT_H - 104, "24H", FONT_LATIN, 44, "#48f0ff", stroke=1)
    B.paste(im.convert("RGB"), VERT_RECTS[0][:2])

    # V1 (brand 1, hotpot): red lightbox vertical, gold border, gold-red characters
    im, d = acrylic_bg(VERT_W, VERT_H, "#b4171c", "#d02b2c", "#8c0e13", rim="#d6b258")
    im = im.convert("RGBA"); d = ImageDraw.Draw(im)
    d.rectangle([28, 28, VERT_W - 29, VERT_H - 29], outline=hexrgb("#ffd35c"), width=6)
    # small seal at top
    d.ellipse([VERT_W // 2 - 52, 58, VERT_W // 2 + 52, 162], fill=hexrgb("#f6cb4e"))
    draw_centered(d, VERT_W // 2, 110, "川", FONT_KAI, 76, hexrgb("#a81317"))
    neon_text(im, VERT_W // 2, VERT_H // 2 + 20, "老火鍋", FONT_KAI, 186, "#ffe27a", stroke=2, vertical=True, line_gap=1.22)
    d = ImageDraw.Draw(im)
    draw_centered(d, VERT_W // 2, VERT_H - 86, "HOT POT", FONT_LATIN, 36, hexrgb("#ffe9ad"), max_w=250)
    B.paste(im.convert("RGB"), VERT_RECTS[1][:2])

    # V2 (brand 2, cafe/ice room): dark green back, neon green & orange frame, pink/orange glowing 龍記冰室
    im = vertical_bg(VERT_W, VERT_H, "#0d261f", "#081914")
    neon_tube_line(im, [(20, 22), (VERT_W - 20, 22), (VERT_W - 20, VERT_H - 22), (20, VERT_H - 22)], "#3dffb0", width=8, closed=True)
    neon_tube_line(im, [(34, 38), (VERT_W - 34, 38), (VERT_W - 34, VERT_H - 38), (34, VERT_H - 38)], "#ff9a2e", width=5, closed=True)
    neon_text(im, VERT_W // 2, VERT_H // 2 - 24, "龍記冰室", FONT_KAI, 178, "#ff6b8a", stroke=2, vertical=True, line_gap=1.18)
    neon_text(im, VERT_W // 2, VERT_H - 110, "冰室", FONT_KAI, 56, "#45f5ff", stroke=1)
    B.paste(im.convert("RGB"), VERT_RECTS[2][:2])

    # V3 (brand 3, optical): navy lightbox, white vertical characters + side English
    im, d = acrylic_bg(VERT_W, VERT_H, "#132f63", "#1c4485", "#0c2045", rim="#d0d8e2")
    d.rectangle([26, 26, VERT_W - 27, VERT_H - 27], outline=hexrgb("#ffffff"), width=4)
    draw_centered(d, VERT_W // 2, 112, "驗光", FONT_SANS, 64, hexrgb("#ffd24d"))
    # manual vertical draw on RGB via neon-free helper
    im_rgb = im.convert("RGB")
    d = ImageDraw.Draw(im_rgb)
    chars = list("新華眼鏡")
    for i, ch in enumerate(chars):
        draw_centered(d, VERT_W // 2 + 8, 360 + i * 178, ch, FONT_SANS, 134, hexrgb("#ffffff"), shadow=hexrgb("#081c3d"), shadow_off=4)
    # small vertical OPTICAL letters on left column
    for i, ch in enumerate("OPTIC"):
        draw_centered(d, 46, 400 + i * 92, ch, FONT_LATIN, 34, hexrgb("#ffd24d"))
    B.paste(im_rgb, VERT_RECTS[3][:2])

    # V4 (brand 4, mahjong/entertainment): magenta/cyan neon club blade with ornate double border
    im = vertical_bg(VERT_W, VERT_H, "#1d0c28", "#120619")
    neon_tube_line(im, [(20, 22), (VERT_W - 20, 22), (VERT_W - 20, VERT_H - 22), (20, VERT_H - 22)], "#ff3ea8", width=9, closed=True, glow_radius=20)
    neon_tube_line(im, [(36, 40), (VERT_W - 36, 40), (VERT_W - 36, VERT_H - 40), (36, VERT_H - 40)], "#38f2ff", width=5, closed=True, glow_radius=14)
    # corner curl arcs
    nd = ImageDraw.Draw(im)
    for ox, oy in [(44, 48), (VERT_W - 44, 48), (44, VERT_H - 48), (VERT_W - 44, VERT_H - 48)]:
        nd.ellipse([ox - 10, oy - 10, ox + 10, oy + 10], outline=hexrgb("#ffd45e"), width=4)
    neon_text(im, VERT_W // 2, VERT_H // 2 - 30, "金馬娛樂", FONT_KAI, 168, "#ff58b8", stroke=2, vertical=True, line_gap=1.18)
    neon_text(im, VERT_W // 2, VERT_H - 96, "24H", FONT_LATIN, 44, "#42f5e8", stroke=1)
    B.paste(im.convert("RGB"), VERT_RECTS[4][:2])

    # V5 (brand 5, bone-setting medicine): yellow lightbox red vertical characters
    im, d = acrylic_bg(VERT_W, VERT_H, "#f4cb2a", "#ffdd54", "#dcae18", rim="#d4c8a8")
    d.rectangle([24, 24, VERT_W - 25, VERT_H - 25], outline=hexrgb("#c9201c"), width=8)
    green_cross(d, VERT_W // 2, 104, 44, fill_hex="#fff6de", inner_hex="#c9201c")
    im_rgb = im
    d = ImageDraw.Draw(im_rgb)
    for i, ch in enumerate("跌打骨傷科"):
        draw_centered(d, VERT_W // 2, 276 + i * 164, ch, FONT_KAI, 132, hexrgb("#c41c18"), stroke=1, stroke_fill=hexrgb("#c41c18"), shadow=hexrgb("#94660c"), shadow_off=3)
    draw_centered(d, VERT_W // 2, VERT_H - 62, "中醫推拿", FONT_SANS, 34, hexrgb("#3d2b08"))
    B.paste(im_rgb, VERT_RECTS[5][:2])

    # H0 (brand 6, jewellery): navy projecting horizontal lightbox with magenta-white neon frame (ref: 周大福)
    im = Image.new("RGBA", (672, 480), (19, 47, 115, 255))
    d = ImageDraw.Draw(im)
    for y in range(480):
        d.line([(0, y), (672, y)], fill=lerp(hexrgb("#183c8c"), hexrgb("#0f2860"), y / 480))
    neon_tube_line(im, [(24, 24), (648, 24), (648, 456), (24, 456)], "#eaf6ff", width=8, closed=True, glow_radius=16)
    neon_tube_line(im, [(40, 40), (632, 40), (632, 440), (40, 440)], "#3ec8ff", width=4, closed=True, glow_radius=10)
    neon_text(im, 336, 182, "大福珠寶", FONT_KAI, 142, "#ff78a4", stroke=2, max_w=580)
    neon_text(im, 336, 354, "TAI FOOK JEWELLERY", FONT_LATIN, 44, "#ffffff", stroke=1, max_w=590)
    B.paste(im.convert("RGB"), HORIZ_RECTS[0][:2])

    # H1 (brand 7, health & beauty): teal rounded lightbox + white W badge (Watsons-style)
    im, d = acrylic_bg(672, 480, "#00a0be", "#14b8d2", "#00849e", rim="#e2e8ea")
    d.rounded_rectangle([28, 28, 644, 452], radius=34, outline=hexrgb("#ffffff"), width=6)
    d.ellipse([52, 122, 212, 282], fill=hexrgb("#ffffff"))
    draw_centered(d, 132, 202, "康", FONT_SANS, 104, hexrgb("#00a0be"))
    draw_centered(d, 424, 176, "康臣藥妝", FONT_SANS, 124, hexrgb("#ffffff"), max_w=420, shadow=hexrgb("#00697f"), shadow_off=5)
    draw_centered(d, 424, 332, "health mart", FONT_LATIN, 52, hexrgb("#ffffff"), max_w=420)
    B.paste(im, HORIZ_RECTS[1][:2])

    # H2 (brand 8, convenience): white rounded lightbox, tri-stripe bottom, orange/red logo block
    im, d = acrylic_bg(672, 480, "#f6f4ed", "#ffffff", "#e7e3d8", rim="#c8ccd0")
    d.rounded_rectangle([24, 24, 648, 456], radius=30, outline=hexrgb("#c92324"), width=5)
    d.rectangle([44, 356, 628, 382], fill=hexrgb("#e8471c"))
    d.rectangle([44, 382, 628, 408], fill=hexrgb("#c92324"))
    d.rectangle([44, 408, 628, 434], fill=hexrgb("#0c8a4b"))
    d.rounded_rectangle([56, 74, 236, 264], radius=26, fill=hexrgb("#e8471c"))
    draw_centered(d, 146, 169, "24", FONT_LATIN, 118, hexrgb("#ffffff"), max_w=160)
    draw_centered(d, 432, 154, "便利士多", FONT_SANS, 104, hexrgb("#d4281e"), max_w=380)
    draw_centered(d, 432, 266, "24小時便利店", FONT_SANS, 48, hexrgb("#187a48"), max_w=380)
    B.paste(im, HORIZ_RECTS[2][:2])

    # S0 (brand 9, pawnshop): iconic bat-coin / double-disc gourd neon badge (ref: 同昌押 / 祥利押)
    im = vertical_bg(384, 384, "#15201b", "#0d1411", rim="#b8a46a")
    # meander square frame
    d = ImageDraw.Draw(im)
    d.rectangle([14, 14, 370, 370], outline=hexrgb("#f2c14e"), width=6)
    # top smaller coin disc + lower larger coin disc connected like gourd (bat-holding-coin silhouette)
    # draw glow outline via ellipses on separate layer
    glow = Image.new("RGBA", im.size, (0, 0, 0, 0))
    gd = ImageDraw.Draw(glow)
    gd.ellipse([120, 38, 264, 182], outline=(60, 255, 150, 255), width=16)
    gd.ellipse([92, 150, 292, 346], outline=(60, 255, 150, 255), width=18)
    im.alpha_composite(glow.filter(ImageFilter.GaussianBlur(10)))
    d = ImageDraw.Draw(im)
    # green outer rim + red body (traditional colours)
    d.ellipse([120, 38, 264, 182], fill=hexrgb("#1d8a5a"), outline=hexrgb("#62ff9c"), width=5)
    d.ellipse([133, 51, 251, 169], fill=hexrgb("#c51f1b"), outline=hexrgb("#f2c14e"), width=3)
    d.ellipse([92, 150, 292, 346], fill=hexrgb("#1d8a5a"), outline=hexrgb("#62ff9c"), width=5)
    d.ellipse([105, 163, 279, 333], fill=hexrgb("#c51f1b"), outline=hexrgb("#f2c14e"), width=4)
    # small square coin hole accent at top disc + character, big 押 on lower disc
    draw_centered(d, 192, 110, "德", FONT_KAI, 84, hexrgb("#ffe27a"), stroke=1, shadow=hexrgb("#3c0606"), shadow_off=3)
    draw_centered(d, 192, 248, "押", FONT_KAI, 146, hexrgb("#ffe27a"), stroke=2, stroke_fill=hexrgb("#ffe27a"), shadow=hexrgb("#3c0606"), shadow_off=5)
    B.paste(im.convert("RGB"), SQUARE_RECTS[0][:2])

    # S1 (brand 10, pharmacy): white badge, green cross & red 藥 character
    im, d = acrylic_bg(384, 384, "#f2f6f2", "#ffffff", "#dce8de", rim="#aeb8b0")
    d.ellipse([42, 36, 342, 336], fill=hexrgb("#0f9454"), outline=hexrgb("#0a6c3c"), width=6)
    green_cross(d, 192, 134, 62, fill_hex="#ffffff", inner_hex=None)
    # clean cross cut: redraw green disc top with white cross only
    im_rgb = im.convert("RGB")
    d = ImageDraw.Draw(im_rgb)
    # bottom band with 藥房
    d.rounded_rectangle([60, 220, 324, 316], radius=14, fill=hexrgb("#ffffff"))
    draw_centered(d, 192, 268, "藥房", FONT_SANS, 72, hexrgb("#0e8a4c"))
    B.paste(im_rgb, SQUARE_RECTS[1][:2])

    # S2 (brand 11, tea house): red field, gold double-ring neon + big gold 茶
    im = vertical_bg(384, 384, "#8e1216", "#680b0e", rim="#d6b056")
    # neon circle rings
    ring = Image.new("RGBA", im.size, (0, 0, 0, 0))
    rd = ImageDraw.Draw(ring)
    rd.ellipse([26, 26, 358, 358], outline=(255, 160, 40, 255), width=16)
    rd.ellipse([46, 46, 338, 338], outline=(255, 70, 60, 255), width=10)
    im.alpha_composite(ring.filter(ImageFilter.GaussianBlur(12)))
    d = ImageDraw.Draw(im)
    d.ellipse([26, 26, 358, 358], outline=hexrgb("#ffc14d"), width=6)
    d.ellipse([46, 46, 338, 338], outline=hexrgb("#ff5a48"), width=4)
    neon_text(im, 192, 184, "茶", FONT_KAI, 208, "#ffd44d", stroke=2)
    d = ImageDraw.Draw(im)
    draw_centered(d, 192, 306, "茶樓", FONT_KAI, 46, hexrgb("#ffe39c"))
    B.paste(im.convert("RGB"), SQUARE_RECTS[2][:2])

    # S3 (brand 12, Swiss watch): deep green badge, gold crown + serif gold
    im, d = acrylic_bg(384, 384, "#0f4b35", "#176347", "#093524", rim="#cbb06b")
    d.rectangle([18, 18, 366, 366], outline=hexrgb("#e5c269"), width=4)
    gc = hexrgb("#ecc85e")
    cx, cy = 192, 124
    d.polygon([(cx - 72, cy + 42), (cx - 84, cy - 44), (cx - 34, cy - 6), (cx, cy - 66), (cx + 34, cy - 6), (cx + 84, cy - 44), (cx + 72, cy + 42)], fill=gc)
    d.rectangle([cx - 72, cy + 52, cx + 72, cy + 70], fill=gc)
    for dx, dy in [(-84, -50), (0, -76), (84, -50)]:
        d.ellipse([cx + dx - 11, cy + dy - 11, cx + dx + 11, cy + dy + 11], fill=gc)
    draw_centered(d, 192, 258, "名錶", FONT_KAI, 108, hexrgb("#f0ce6a"), stroke=1, shadow=hexrgb("#041c12"), shadow_off=4)
    draw_centered(d, 192, 330, "WATCH", FONT_SERIF, 32, hexrgb("#e8d89f"))
    B.paste(im.convert("RGB"), SQUARE_RECTS[3][:2])

    # S4 (brand 13, neon seafood banquet): dark red-black neon square with double happiness / red-gold tubes
    im = vertical_bg(384, 384, "#2a0c14", "#19060c")
    neon_tube_line(im, [(20, 20), (364, 20), (364, 364), (20, 364)], "#ff4747", width=8, closed=True)
    neon_tube_line(im, [(36, 36), (348, 36), (348, 348), (36, 348)], "#3af0ff", width=5, closed=True)
    neon_text(im, 192, 166, "囍", FONT_KAI, 198, "#ff6b4a", stroke=2)
    neon_text(im, 192, 298, "海鮮酒家", FONT_KAI, 52, "#ffd84a", stroke=1, max_w=280)
    B.paste(im.convert("RGB"), SQUARE_RECTS[4][:2])

    path = os.path.join(OUT_DIR, "sign_blade_atlas.png")
    B.save(path, "PNG")
    return path

def main():
    fpath = build_fascia()
    bpath = build_blade()
    manifest = {
        "size": [2048, 2048],
        "fascia_rects": [{"rect": r, "ratio": round(r[2] / r[3], 6)} for r in FASCIA_RECTS],
        "blade_rects": [{"rect": r, "ratio": round(r[2] / r[3], 6),
                         "kind": "vertical" if i < 6 else ("horizontal" if i < 9 else "square")}
                        for i, r in enumerate(BLADE_RECTS)],
        "brand_to_blade_slot": list(range(14)),
    }
    mpath = os.path.join(os.path.dirname(os.path.abspath(__file__)), "atlas_manifest.json")
    with open(mpath, "w", encoding="utf-8") as f:
        json.dump(manifest, f, ensure_ascii=False, indent=2)
    print("Wrote:", fpath, bpath, mpath)

if __name__ == "__main__":
    main()
