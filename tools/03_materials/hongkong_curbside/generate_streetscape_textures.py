"""Original Traditional-Chinese shopfront interior, roller shutter and curbside sign atlases.

All pixels are drawn procedurally with Pillow (no photographic reuse).
Slot rectangles are shared with C# HongKongGroundFloor / HongKongCurbsideProps.

Usage: python tools/03_materials/hongkong_curbside/generate_streetscape_textures.py [out_dir]
"""
import math
import os
import random
import sys
from PIL import Image, ImageDraw, ImageFont, ImageFilter

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
OUT_DIR = sys.argv[1] if len(sys.argv) > 1 else os.path.join(
    ROOT, "release", "godot", "assets", "models", "hongkong", "routes", "streetscape")
os.makedirs(OUT_DIR, exist_ok=True)

FONT_CJK = "C:/Windows/Fonts/msjhbd.ttc"
FONT_CJK_REG = "C:/Windows/Fonts/msjh.ttc"
FONT_KAI = "C:/Windows/Fonts/STKAITI.TTF"
FONT_LATIN = "C:/Windows/Fonts/arialbd.ttf"
FONT_LATIN_REG = "C:/Windows/Fonts/arial.ttf"

_fcache = {}


def font(path, size):
    key = (path, int(size))
    if key not in _fcache:
        _fcache[key] = ImageFont.truetype(path, int(size))
    return _fcache[key]


def assert_glyphs(text, path=FONT_CJK):
    f = font(path, 44)
    missing = bytes(f.getmask(chr(0xE000)))
    for ch in set(text):
        if ch.strip() and bytes(f.getmask(ch)) == missing:
            raise RuntimeError(f"Missing glyph {ch!r} in {path}")


def hexrgb(h):
    h = h.lstrip("#")
    return tuple(int(h[i:i + 2], 16) for i in (0, 2, 4))


def lerp(a, b, t):
    return tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(3))


def text_fit(draw, cx, cy, text, path, size, max_w, fill, stroke=0, stroke_fill=None):
    assert_glyphs(text, path) if path == FONT_CJK or path == FONT_CJK_REG or path == FONT_KAI else None
    s = int(size)
    while s > 10:
        f = font(path, s)
        bb = f.getbbox(text, stroke_width=stroke)
        if bb[2] - bb[0] <= max_w:
            break
        s -= 2
    f = font(path, s)
    bb = f.getbbox(text, stroke_width=stroke)
    w, h = bb[2] - bb[0], bb[3] - bb[1]
    x = cx - w / 2 - bb[0]
    y = cy - h / 2 - bb[1]
    draw.text((x, y), text, font=f, fill=fill, stroke_width=stroke, stroke_fill=stroke_fill or fill)
    return s


def vgrad(draw, box, c0, c1):
    x0, y0, x1, y1 = box
    steps = max(1, int(y1 - y0))
    for i in range(steps):
        t = i / steps
        draw.line([(x0, y0 + i), (x1, y0 + i)], fill=lerp(c0, c1, t))


def draw_interior(kind, w=1024, h=512):
    """Draw a detailed shop interior backdrop (shelves, counters, ceiling lights, signage)."""
    im = Image.new("RGB", (w, h), (40, 36, 32))
    d = ImageDraw.Draw(im)
    palettes = [
        ((58, 42, 30), (118, 88, 56), (236, 198, 132), "#7a1f1f"),   # 0 cha chaan teng
        ((22, 66, 56), (62, 118, 98), (220, 248, 232), "#166e52"),   # 1 pharmacy
        ((28, 36, 54), (68, 86, 116), (210, 232, 255), "#1d4f91"),   # 2 electronics
        ((46, 52, 44), (92, 104, 82), (248, 240, 200), "#c8352b"),   # 3 convenience
        ((48, 22, 24), (104, 58, 44), (255, 218, 140), "#6b1722"),   # 4 gold / jewellery
        ((52, 38, 28), (110, 84, 58), (246, 216, 168), "#8a5a2b"),   # 5 bakery / boutique
    ]
    wall_top, wall_bot, light_c, accent = palettes[kind]
    vgrad(d, (0, 0, w, int(h * 0.78)), wall_top, wall_bot)
    # floor perspective tiles
    horizon = int(h * 0.74)
    vgrad(d, (0, horizon, w, h), lerp(wall_bot, (30, 26, 24), 0.5), lerp(wall_bot, (20, 18, 16), 0.7))
    for i in range(-10, 11):
        xb = w / 2 + i * (w / 9.0)
        d.line([(w / 2 + i * (w / 22.0), horizon), (xb, h)], fill=(0, 0, 0, 35), width=2)
    for yy in range(horizon, h, max(8, (h - horizon) // 5)):
        d.line([(0, yy), (w, yy)], fill=(60, 54, 48), width=1)

    # ceiling with luminous panels and recessed downlights
    vgrad(d, (0, 0, w, int(h * 0.13)), lerp(wall_top, (0, 0, 0), 0.4), wall_top)
    for cx in [int(w * f) for f in (0.12, 0.31, 0.5, 0.69, 0.88)]:
        d.polygon([(cx - 52, 8), (cx + 52, 8), (cx + 40, 26), (cx - 40, 26)], fill=light_c)
        # warm light pool cone
        ov = Image.new("RGBA", (w, h), (0, 0, 0, 0))
        od = ImageDraw.Draw(ov)
        od.polygon([(cx - 34, 26), (cx + 34, 26), (cx + 110, horizon), (cx - 110, horizon)], fill=(*light_c, 20))
        im = Image.alpha_composite(im.convert("RGBA"), ov).convert("RGB")
        d = ImageDraw.Draw(im)

    # back-wall signage board
    signs = [
        ("港式茶餐廳", "奶茶 · 蛋撻 · 菠蘿油 · 碟頭飯", FONT_KAI),
        ("大藥房 · 西藥藥妝", "PHARMACY  ·  DISPENSARY", FONT_CJK),
        ("手機數碼廣場", "MOBILE  ·  DIGITAL  ·  5G", FONT_CJK),
        ("24小時便利店", "零食  飲品  冰鮮  日用", FONT_CJK),
        ("珠寶金行", "足金首飾 · 鐘錶鑽石", FONT_KAI),
        ("餅家 · 手信", "蛋卷  桃酥  海味禮盒", FONT_KAI),
    ]
    cn, en, fp = signs[kind]
    d.rounded_rectangle([w * 0.20, h * 0.15, w * 0.80, h * 0.31], radius=10, fill=hexrgb(accent), outline=light_c, width=4)
    text_fit(d, w * 0.5, h * 0.215, cn, fp, int(h * 0.095), w * 0.52, light_c)
    text_fit(d, w * 0.5, h * 0.285, en, FONT_CJK, int(h * 0.042), w * 0.56, (245, 238, 220))

    rng = random.Random(100 + kind)
    # shelving bays along back wall
    shelf_cols = 5 if kind != 4 else 4
    bay_w = w * 0.84 / shelf_cols
    x_start = w * 0.08
    for s in range(shelf_cols):
        bx0 = x_start + s * bay_w + 6
        bx1 = bx0 + bay_w - 12
        by0, by1 = int(h * 0.34), int(h * 0.72)
        frame_c = (40, 32, 26) if kind in (0, 5) else ((196, 200, 196) if kind in (1, 3) else (32, 34, 42))
        d.rectangle([bx0, by0, bx1, by1], fill=lerp(wall_top, (0, 0, 0), 0.22), outline=frame_c, width=5)
        for sh in range(4):
            yy = by0 + 18 + sh * (by1 - by0 - 28) // 4
            d.rectangle([bx0 + 3, yy + 22, bx1 - 3, yy + 27], fill=frame_c)
            n_items = 9 if kind != 4 else 6
            iw = (bx1 - bx0 - 12) / n_items
            for it in range(n_items):
                ih = rng.randint(16, 34) if kind != 4 else rng.randint(14, 24)
                iw2 = iw * rng.uniform(0.55, 0.85)
                ix = bx0 + 6 + it * iw + (iw - iw2) / 2
                iy = yy + 22 - ih
                if kind == 0:  # cups, jars, tins, menu posters
                    col = rng.choice([(228, 210, 176), (180, 42, 38), (42, 120, 86), (236, 178, 58), (245, 240, 230)])
                    d.rounded_rectangle([ix, iy, ix + iw2, yy + 22], radius=3, fill=col)
                    d.line([(ix + 2, iy + 5), (ix + iw2 - 2, iy + 5)], fill=(120, 80, 40), width=2)
                elif kind == 1:  # pharmacy bottles/boxes, green/white cross cards
                    col = rng.choice([(242, 246, 244), (120, 205, 168), (78, 152, 204), (238, 190, 96), (224, 120, 110)])
                    d.rectangle([ix, iy, ix + iw2, yy + 22], fill=col)
                    d.line([(ix + 3, iy + ih * 0.5), (ix + iw2 - 3, iy + ih * 0.5)], fill=(30, 120, 80), width=2)
                elif kind == 2:  # phone boxes and screens
                    col = rng.choice([(32, 38, 52), (225, 230, 238), (68, 110, 190), (180, 80, 120)])
                    d.rectangle([ix, iy, ix + iw2, yy + 22], fill=col, outline=(15, 18, 24))
                    d.rectangle([ix + 3, iy + 3, ix + iw2 - 3, yy + 18], fill=(110, 170, 220))
                elif kind == 3:  # colourful convenience packs
                    col = rng.choice([(230, 60, 48), (250, 205, 52), (52, 165, 96), (65, 125, 220), (245, 245, 240), (180, 75, 170)])
                    d.rectangle([ix, iy, ix + iw2, yy + 22], fill=col)
                    d.line([(ix, iy + 4), (ix + iw2, iy + 4)], fill=(255, 255, 255), width=2)
                elif kind == 4:  # gold display cushions & necklaces
                    d.ellipse([ix, iy, ix + iw2, yy + 22], fill=rng.choice([(168, 34, 40), (110, 20, 30), (40, 34, 36)]))
                    cxm = (ix + iw2) / 2
                    d.arc([cxm - 6, iy + 4, cxm + 6, yy + 18], 0, 180, fill=(255, 220, 110), width=3)
                    d.ellipse([cxm - 2.5, yy + 14, cxm + 2.5, yy + 19], fill=(255, 232, 150))
                else:  # bakery tins & pastry boxes
                    col = rng.choice([(212, 164, 90), (188, 52, 42), (238, 222, 188), (132, 88, 48)])
                    d.rounded_rectangle([ix, iy, ix + iw2, yy + 22], radius=2, fill=col)
                    d.ellipse([ix + iw2 * 0.25, iy + 5, ix + iw2 * 0.75, iy + 14], fill=(248, 226, 165))

    # foreground counter / display island with depth
    if kind == 4:
        # jewellery glass counters
        d.polygon([(w * 0.12, h * 0.73), (w * 0.88, h * 0.73), (w * 0.96, h * 0.88), (w * 0.04, h * 0.88)], fill=(160, 210, 215))
        d.rectangle([w * 0.04, h * 0.88, w * 0.96, h * 0.97], fill=(92, 28, 30), outline=(210, 170, 90), width=3)
        for i in range(9):
            cxm = w * 0.14 + i * w * 0.09
            d.ellipse([cxm - 12, h * 0.77, cxm + 12, h * 0.84], fill=(255, 220, 120), outline=(140, 95, 30))
    elif kind == 0:
        # booth seats and service counter
        d.rectangle([w * 0.06, h * 0.68, w * 0.38, h * 0.95], fill=(138, 40, 32), outline=(80, 22, 18), width=3)
        for k in range(5):
            d.line([(w * 0.07, h * (0.71 + k * 0.04)), (w * 0.37, h * (0.71 + k * 0.04))], fill=(165, 62, 48), width=2)
        d.rectangle([w * 0.44, h * 0.70, w * 0.94, h * 0.96], fill=(96, 62, 38), outline=(54, 34, 22), width=3)
        d.rectangle([w * 0.43, h * 0.68, w * 0.95, h * 0.72], fill=(226, 214, 192))
        # steaming milk tea cups & pastry tray on counter
        for i in range(5):
            cxm = w * 0.50 + i * w * 0.085
            d.rectangle([cxm - 10, h * 0.63, cxm + 10, h * 0.68], fill=(240, 232, 210))
            d.ellipse([cxm - 12, h * 0.615, cxm + 12, h * 0.64], fill=(250, 248, 240))
    else:
        d.polygon([(w * 0.22, h * 0.74), (w * 0.78, h * 0.74), (w * 0.85, h * 0.90), (w * 0.15, h * 0.90)], fill=lerp(wall_bot, (235, 225, 205), 0.45), outline=(40, 34, 30))
        d.rectangle([w * 0.15, h * 0.90, w * 0.85, h * 0.98], fill=lerp(wall_top, (0, 0, 0), 0.15))
        for i in range(6):
            px = w * 0.27 + i * w * 0.08
            d.rounded_rectangle([px - 14, h * 0.68, px + 14, h * 0.745], radius=4, fill=light_c, outline=(50, 50, 60))
    # pharmacy green cross plaque or neon OPEN badge on side wall
    if kind == 1:
        d.rectangle([w * 0.84, h * 0.16, w * 0.95, h * 0.31], fill=(250, 255, 250))
        gx, gy = w * 0.895, h * 0.235
        d.rectangle([gx - 8, gy - 26, gx + 8, gy + 26], fill=(26, 176, 98))
        d.rectangle([gx - 26, gy - 8, gx + 26, gy + 8], fill=(26, 176, 98))
    # side pilasters shadow vignette so bay blends into 3D side walls
    d.rectangle([0, 0, 18, h], fill=(24, 22, 20))
    d.rectangle([w - 18, 0, w, h], fill=(24, 22, 20))
    return im


def draw_lobby_interior(w=1024, h=512):
    im = Image.new("RGB", (w, h), (90, 84, 76))
    d = ImageDraw.Draw(im)
    vgrad(d, (0, 0, w, h), (198, 188, 170), (132, 122, 108))
    # marble veins
    rng = random.Random(77)
    for _ in range(40):
        x0 = rng.randint(0, w)
        y0 = rng.randint(0, int(h * 0.78))
        d.line([(x0, y0), (x0 + rng.randint(-40, 40), y0 + rng.randint(20, 90))], fill=(170, 162, 148), width=1)
    # floor
    d.rectangle([0, int(h * 0.78), w, h], fill=(116, 110, 100))
    for i in range(13):
        x = i * w / 12
        d.line([(x, int(h * 0.78)), (w / 2 + (x - w / 2) * 1.6, h)], fill=(150, 144, 134), width=2)
    # ceiling coffer lights
    for cx in (w * 0.2, w * 0.5, w * 0.8):
        d.rectangle([cx - 70, 12, cx + 70, 28], fill=(255, 242, 206))
    # three stainless lift doors with stone portals
    for cx in (w * 0.22, w * 0.50, w * 0.78):
        x0, y0, x1, y1 = cx - 78, int(h * 0.27), cx + 78, int(h * 0.78)
        d.rectangle([x0 - 12, y0 - 14, x1 + 12, y1], fill=(72, 66, 60))
        vgrad(d, (x0, y0, x1, y1), (216, 218, 220), (154, 158, 164))
        d.line([(cx, y0), (cx, y1)], fill=(88, 92, 98), width=3)
        d.rectangle([cx - 18, y0 - 24, cx + 18, y0 - 10], fill=(40, 30, 24))
        d.polygon([(cx - 7, y0 - 14), (cx + 7, y0 - 14), (cx, y0 - 21)], fill=(255, 170, 60))
    # reception desk at front right
    d.rectangle([w * 0.60, h * 0.70, w * 0.92, h * 0.94], fill=(86, 68, 52), outline=(190, 168, 128), width=3)
    d.rectangle([w * 0.59, h * 0.68, w * 0.93, h * 0.71], fill=(226, 220, 208))
    text_fit(d, w * 0.76, h * 0.82, "接待處 RECEPTION", FONT_CJK, 26, w * 0.28, (235, 220, 186))
    # indoor potted plants
    for px in (w * 0.10, w * 0.56):
        d.polygon([(px - 22, h * 0.84), (px + 22, h * 0.84), (px + 16, h * 0.96), (px - 16, h * 0.96)], fill=(150, 140, 126))
        for a in range(8):
            ang = a * math.tau / 8
            lx = px + math.cos(ang) * 24
            ly = h * 0.80 + math.sin(ang) * 22
            d.ellipse([lx - 12, ly - 12, lx + 12, ly + 12], fill=(46, 110, 64))
    return im


def draw_notice_plate(text, bg, fg, border):
    im = Image.new("RGB", (256, 256), hexrgb(bg))
    d = ImageDraw.Draw(im)
    d.rounded_rectangle([10, 10, 246, 246], radius=18, outline=hexrgb(border), width=10)
    parts = text.split("|")
    if len(parts) == 1:
        text_fit(d, 128, 128, parts[0], FONT_CJK, 68, 210, hexrgb(fg))
    else:
        text_fit(d, 128, 100, parts[0], FONT_CJK, 58, 212, hexrgb(fg))
        text_fit(d, 128, 170, parts[1], FONT_CJK, 46, 212, hexrgb(fg))
    return im


def make_shopfront_atlas(path):
    im = Image.new("RGB", (2048, 2048), (30, 30, 30))
    for k in range(6):
        x = (k % 2) * 1024
        y = (k // 2) * 512
        im.paste(draw_interior(k), (x, y))
    im.paste(draw_lobby_interior(), (0, 1536))
    # bottom right quadrant: brass lobby entablature band (1024,1536,1024,256)
    band = Image.new("RGB", (1024, 256), hexrgb("#3b3328"))
    bd = ImageDraw.Draw(band)
    bd.rectangle([8, 8, 1016, 248], outline=hexrgb("#c8a86a"), width=6)
    bd.rectangle([20, 20, 1004, 236], outline=hexrgb("#8c7448"), width=2)
    text_fit(bd, 512, 96, "大 堂 入 口", FONT_CJK, 84, 860, hexrgb("#e6cc8e"))
    text_fit(bd, 512, 182, "LOBBY   ENTRANCE", FONT_LATIN, 48, 860, hexrgb("#d8c08c"))
    im.paste(band, (1024, 1536))
    # four square notice stickers in (1024..2048, 1792..2048)
    notices = [
        draw_notice_plate("營業中|OPEN", "#b42228", "#ffffff", "#f4d57a"),
        draw_notice_plate("24小時|營業", "#154b8b", "#ffffff", "#d8ecff"),
        draw_notice_plate("請勿阻塞|NO BLOCKING", "#f3d44d", "#1d2228", "#1d2228"),
        draw_notice_plate("小心台階|MIND STEP", "#f5efe2", "#b02a24", "#b02a24"),
    ]
    for i, nt in enumerate(notices):
        im.paste(nt, (1024 + i * 256, 1792))
    im.save(path, "PNG")


def make_shutters(path):
    im = Image.new("RGB", (1024, 1024))
    tones = [(168, 172, 176), (118, 142, 136), (182, 172, 150), (110, 118, 126)]
    for k in range(4):
        tile = Image.new("RGB", (512, 512))
        d = ImageDraw.Draw(tile)
        base = tones[k]
        n_slats = 38
        sh_h = 512 / n_slats
        for i in range(n_slats):
            y0 = i * sh_h
            for dy in range(int(sh_h) + 1):
                t = dy / sh_h
                # curved slat highlight band
                factor = 0.72 + 0.34 * math.sin(t * math.pi) - (0.10 if t > 0.88 else 0)
                col = tuple(max(0, min(255, int(c * factor))) for c in base)
                d.line([(0, y0 + dy), (512, y0 + dy)], fill=col)
            d.line([(0, y0 + sh_h - 1), (512, y0 + sh_h - 1)], fill=lerp(base, (0, 0, 0), 0.38), width=1)
        # centre wicket door seam on some variants
        if k in (0, 2):
            d.rectangle([186, 118, 330, 508], outline=(70, 72, 74), width=3)
            d.rectangle([310, 300, 318, 336], fill=(52, 54, 58))
        # bottom bar and rubber seal
        d.rectangle([0, 494, 512, 506], fill=lerp(base, (0, 0, 0), 0.28))
        d.rectangle([0, 506, 512, 512], fill=(28, 28, 28))
        # painted shop number tag / faded plate
        d.rectangle([34, 36, 96, 68], fill=(236, 232, 220), outline=(70, 70, 70))
        text_fit(d, 65, 52, f"{18 + k * 7}號", FONT_CJK, 22, 56, (30, 30, 30))
        im.paste(tile, ((k % 2) * 512, (k // 2) * 512))
    im.save(path, "PNG")


def make_curbside_atlas(path):
    im = Image.new("RGB", (2048, 2048), (24, 28, 34))
    d = ImageDraw.Draw(im)
    # 4 KMB-style bus platform flags (512x256 each)
    flags = [
        ("1A   2", "1  彌敦道", "#c9272e"),
        ("6   6C", "6C   6F", "#c9272e"),
        ("101  104", "101  104", "#d73b2b"),
        ("N11  N21", "N11   N21", "#1d2530"),
    ]
    for i, (big, sub, hc) in enumerate(flags):
        x = i * 512
        d.rectangle([x, 0, x + 512, 256], fill=(22, 24, 30))
        d.rectangle([x + 6, 6, x + 506, 250], outline=(220, 224, 228), width=3)
        d.rectangle([x + 6, 6, x + 506, 58], fill=hexrgb(hc))
        text_fit(d, x + 128, 32, "月台", FONT_CJK, 32, 150, (255, 255, 255))
        text_fit(d, x + 350, 32, "Platform", FONT_LATIN, 28, 220, (255, 255, 255))
        text_fit(d, x + 256, 132, big, FONT_LATIN, 108, 480, (248, 248, 245))
        d.rectangle([x + 16, 204, x + 496, 246], fill=(240, 238, 228))
        text_fit(d, x + 256, 225, sub, FONT_CJK, 28, 460, (30, 34, 40))

    # 2 timetable boards (512x512) at y=256
    tt = [
        ("3C", "中環碼頭", "Central Ferry Piers", "慈雲山（北）"),
        ("112", "會展中心", "HK Convention Centre", "蘇屋邨"),
    ]
    for k, (num, dest_cn, dest_en, dest2) in enumerate(tt):
        x = k * 512
        d.rectangle([x, 256, x + 512, 768], fill=(242, 242, 238))
        d.rectangle([x, 256, x + 512, 326], fill=(196, 32, 40))
        text_fit(d, x + 70, 291, num, FONT_LATIN, 46, 110, (255, 255, 255))
        text_fit(d, x + 290, 280, dest_cn, FONT_CJK, 34, 320, (255, 255, 255))
        text_fit(d, x + 290, 310, dest_en, FONT_LATIN, 20, 340, (255, 240, 240))
        d.rectangle([x + 18, 340, x + 494, 374], fill=(36, 40, 46))
        text_fit(d, x + 256, 357, f"往 {dest2}", FONT_CJK, 24, 460, (255, 255, 255))
        rng = random.Random(30 + k)
        for r in range(18):
            yy = 388 + r * 17
            col = (218, 222, 226) if r % 2 else (236, 238, 240)
            d.rectangle([x + 18, yy - 8, x + 400, yy + 8], fill=col)
            mins = f"{5 + (r * 3) % 22:02d}   {10 + (r * 5) % 40:02d}   {15 + (r * 7) % 40:02d}   {20 + (r * 11) % 35:02d}"
            text_fit(d, x + 195, yy, mins, FONT_LATIN_REG, 14, 350, (38, 44, 52))
        # stylised QR-like matrix in bottom right
        qx, qy = x + 420, 388
        d.rectangle([qx - 8, qy - 8, qx + 70, qy + 70], fill=(255, 255, 255), outline=(40, 40, 40))
        for a in range(11):
            for b in range(11):
                if rng.random() < 0.48:
                    d.rectangle([qx + a * 5, qy + b * 5, qx + a * 5 + 4, qy + b * 5 + 4], fill=(20, 20, 20))
        text_fit(d, x + 256, 740, "請在此排隊候車  請勿阻塞車道", FONT_CJK, 22, 470, (44, 48, 54))

    # 2 route roundel flags (512x512) at (1024,256) and (1536,256)
    # KMB-style cream/red roundel
    x = 1024
    d.rectangle([x, 256, x + 512, 768], fill=(236, 226, 200))
    d.ellipse([x + 56, 276, x + 456, 596], fill=(190, 28, 36), outline=(120, 16, 22), width=6)
    text_fit(d, x + 256, 342, "九巴", FONT_KAI, 66, 300, (255, 246, 224))
    text_fit(d, x + 256, 404, "KOWLOON MOTOR BUS", FONT_LATIN, 24, 350, (255, 240, 210))
    # white route cells
    d.rounded_rectangle([x + 72, 444, x + 440, 566], radius=10, fill=(250, 248, 240), outline=(120, 24, 30), width=4)
    for j, rnum in enumerate(["6C", "6F", "X6C"]):
        cxm = x + 132 + j * 124
        text_fit(d, cxm, 505, rnum, FONT_LATIN, 50, 110, (30, 30, 34))
        if j < 2:
            d.line([(x + 194 + j * 124, 452), (x + 194 + j * 124, 558)], fill=(150, 40, 44), width=3)
    text_fit(d, x + 256, 646, "九龍中央郵政局", FONT_CJK, 42, 460, (32, 28, 26))
    text_fit(d, x + 256, 696, "Kowloon Central P.O.", FONT_LATIN, 26, 460, (60, 52, 46))

    # Green public light bus flag
    x = 1536
    d.rectangle([x, 256, x + 512, 768], fill=(246, 246, 240))
    d.rectangle([x, 256, x + 512, 340], fill=(26, 128, 74))
    text_fit(d, x + 256, 298, "專線小巴  PUBLIC LIGHT BUS", FONT_CJK, 38, 480, (255, 255, 255))
    d.rectangle([x + 36, 364, x + 476, 520], fill=(206, 44, 38), outline=(120, 20, 20), width=4)
    # white minibus pictogram
    d.rounded_rectangle([x + 120, 404, x + 392, 476], radius=14, outline=(255, 255, 255), width=9)
    d.line([(x + 168, 406), (x + 168, 452)], fill=(255, 255, 255), width=7)
    d.line([(x + 220, 406), (x + 220, 452)], fill=(255, 255, 255), width=7)
    d.line([(x + 272, 406), (x + 272, 452)], fill=(255, 255, 255), width=7)
    d.ellipse([x + 148, 466, x + 182, 500], fill=(255, 255, 255))
    d.ellipse([x + 330, 466, x + 364, 500], fill=(255, 255, 255))
    text_fit(d, x + 256, 578, "4A   4C   5", FONT_LATIN, 64, 440, (24, 92, 52))
    text_fit(d, x + 256, 656, "銅鑼灣 — 柴灣", FONT_CJK, 40, 440, (30, 34, 38))
    text_fit(d, x + 256, 712, "輪候處請排隊 請按次序上車", FONT_CJK, 26, 460, (60, 66, 70))

    # 4 vertical ad posters (512x1024) at y=768..1792
    # Poster 0: Hong Kong harbour travel poster
    p0 = Image.new("RGB", (512, 1024))
    pd = ImageDraw.Draw(p0)
    vgrad(pd, (0, 0, 512, 1024), (244, 168, 88), (172, 38, 48))
    pd.ellipse([150, 180, 362, 392], fill=(255, 226, 150))
    # water bands
    for yy in range(560, 1024, 10):
        pd.line([(0, yy), (512, yy)], fill=(32, 76, 96) if (yy // 10) % 2 else (26, 62, 84), width=10)
    # skyline silhouettes
    rng = random.Random(5)
    xx = 0
    while xx < 512:
        bw = rng.randint(26, 56)
        bh = rng.randint(110, 300)
        pd.rectangle([xx, 570 - bh, xx + bw - 3, 570], fill=(52, 48, 72))
        xx += bw
    pd.polygon([(70, 570), (98, 330), (126, 570)], fill=(42, 38, 62))  # Bank-style tower
    pd.rectangle([330, 250, 364, 570], fill=(38, 34, 58))
    pd.polygon([(330, 250), (347, 205), (364, 250)], fill=(38, 34, 58))
    # junk boat
    pd.polygon([(90, 740), (420, 740), (370, 800), (140, 800)], fill=(70, 26, 26))
    for sx, hgt in ((190, 210), (260, 270), (325, 190)):
        pd.polygon([(sx, 735), (sx - 58, 735 - hgt * 0.65), (sx, 735 - hgt)], fill=(196, 36, 40))
        for rib in range(5):
            yy = 735 - hgt * (0.2 + rib * 0.16)
            pd.line([(sx - 4, yy), (sx - 50 + rib * 4, yy + 8)], fill=(120, 20, 24), width=3)
    pd.rectangle([0, 0, 512, 150], fill=(172, 34, 42))
    text_fit(pd, 256, 62, "香港", FONT_KAI, 88, 360, (255, 232, 170))
    text_fit(pd, 256, 126, "HONG KONG · 東方之珠", FONT_CJK, 30, 470, (255, 246, 222))
    pd.rectangle([0, 880, 512, 1024], fill=(24, 36, 54))
    text_fit(pd, 256, 925, "維港夜景 · 海濱長廊", FONT_CJK, 38, 460, (255, 222, 150))
    text_fit(pd, 256, 978, "HARBOURFRONT PROMENADE", FONT_LATIN, 24, 460, (220, 234, 245))
    im.paste(p0, (0, 768))

    # Poster 1: lemon tea drink poster (original brand)
    p1 = Image.new("RGB", (512, 1024))
    pd = ImageDraw.Draw(p1)
    vgrad(pd, (0, 0, 512, 1024), (18, 122, 112), (8, 62, 68))
    for r in range(6):
        pd.ellipse([40 - r * 30, 220 - r * 30, 472 + r * 30, 652 + r * 30], outline=(64, 180, 150), width=3)
    # glass of iced lemon tea
    pd.polygon([(176, 320), (336, 320), (316, 760), (196, 760)], fill=(222, 156, 42), outline=(255, 246, 210))
    pd.polygon([(176, 320), (336, 320), (330, 365), (182, 365)], fill=(255, 238, 180))
    # ice cubes
    for ix, iy in ((210, 400), (268, 430), (230, 490)):
        pd.rounded_rectangle([ix, iy, ix + 44, iy + 40], radius=6, fill=(248, 228, 170), outline=(255, 250, 230), width=2)
    # lemon slice
    pd.ellipse([266, 292, 382, 408], fill=(248, 216, 54), outline=(255, 246, 180), width=8)
    for a in range(8):
        ang = a * math.tau / 8
        pd.line([(324, 350), (324 + math.cos(ang) * 48, 350 + math.sin(ang) * 48)], fill=(232, 188, 30), width=3)
    # straw
    pd.line([(290, 340), (330, 190), (365, 180)], fill=(235, 62, 62), width=14)
    text_fit(pd, 256, 110, "維港冰檸茶", FONT_CJK, 76, 460, (255, 244, 196))
    text_fit(pd, 256, 190, "ICED LEMON TEA", FONT_LATIN, 38, 440, (220, 255, 240))
    pd.rectangle([48, 820, 464, 980], fill=(248, 214, 64))
    text_fit(pd, 256, 872, "清爽解膩 · 凍檸特飲", FONT_CJK, 40, 400, (22, 86, 74))
    text_fit(pd, 256, 936, "$24   第二杯半價", FONT_CJK, 40, 400, (190, 42, 36))
    im.paste(p1, (512, 768))

    # Poster 2: HK Convention & Exhibition design expo poster
    p2 = Image.new("RGB", (512, 1024))
    pd = ImageDraw.Draw(p2)
    vgrad(pd, (0, 0, 512, 1024), (22, 28, 58), (58, 32, 96))
    pd.polygon([(0, 320), (512, 120), (512, 420), (0, 620)], fill=(232, 58, 120))
    pd.polygon([(0, 560), (512, 360), (512, 560), (0, 760)], fill=(42, 182, 216))
    pd.ellipse([120, 230, 390, 500], outline=(255, 220, 92), width=18)
    pd.rectangle([40, 40, 472, 196], fill=(16, 22, 42))
    text_fit(pd, 256, 92, "香港會議展覽中心", FONT_CJK, 48, 420, (255, 255, 255))
    text_fit(pd, 256, 156, "HKCEC  ·  WAN CHAI", FONT_LATIN, 30, 420, (140, 224, 255))
    pd.rectangle([0, 760, 512, 1024], fill=(14, 20, 40))
    text_fit(pd, 256, 824, "國際設計博覽", FONT_CJK, 66, 460, (255, 226, 110))
    text_fit(pd, 256, 894, "DESIGN  EXPO", FONT_LATIN, 56, 450, (255, 255, 255))
    text_fit(pd, 256, 958, "2027.01.08 – 01.11   灣仔會展", FONT_CJK, 28, 460, (120, 214, 240))
    im.paste(p2, (1024, 768))

    # Poster 3: retail sale poster
    p3 = Image.new("RGB", (512, 1024))
    pd = ImageDraw.Draw(p3)
    vgrad(pd, (0, 0, 512, 1024), (242, 196, 32), (234, 96, 24))
    pd.ellipse([70, 180, 442, 552], fill=(196, 28, 36), outline=(255, 246, 210), width=14)
    text_fit(pd, 256, 285, "低至", FONT_CJK, 76, 280, (255, 244, 200))
    text_fit(pd, 256, 412, "5折", FONT_CJK, 138, 320, (255, 236, 96))
    text_fit(pd, 256, 120, "年終購物節", FONT_CJK, 76, 460, (38, 28, 40))
    text_fit(pd, 256, 646, "MEGA SALE", FONT_LATIN, 72, 470, (42, 26, 36))
    text_fit(pd, 256, 730, "全場貨品 · 限時優惠", FONT_CJK, 44, 460, (255, 250, 232))
    pd.rectangle([36, 800, 476, 980], fill=(36, 28, 40))
    text_fit(pd, 256, 862, "即日起到店選購", FONT_CJK, 44, 410, (255, 226, 110))
    text_fit(pd, 256, 932, "OPEN 10:00 – 22:00", FONT_LATIN, 32, 400, (255, 255, 255))
    im.paste(p3, (1536, 768))

    # 8 street name plates (512x128) at y=1792 and y=1920
    streets = [
        ("Chater Road", "遮打道"), ("Des Voeux Rd C.", "德輔道中"),
        ("Hennessy Road", "軒尼詩道"), ("Canton Road", "廣東道"),
        ("Nathan Road", "彌敦道"), ("Convention Ave.", "會議道"),
        ("Salisbury Road", "梳士巴利道"), ("Queen's Rd C.", "皇后大道中"),
    ]
    for i, (en, cn) in enumerate(streets):
        x = (i % 4) * 512
        y = 1792 + (i // 4) * 128
        d.rectangle([x, y, x + 512, y + 128], fill=(247, 246, 240))
        d.rectangle([x + 5, y + 5, x + 507, y + 123], outline=(24, 26, 30), width=6)
        text_fit(d, 256, 0, "", FONT_LATIN, 10, 100, (0, 0, 0))  # no-op keep font cache
        text_fit(d, x + 256, y + 40, en, FONT_LATIN, 46, 478, (20, 22, 26))
        text_fit(d, x + 256, y + 94, cn, FONT_CJK, 44, 478, (20, 22, 26))
    im.save(path, "PNG")


def make_props_atlas(path):
    im = Image.new("RGB", (1024, 1024), (30, 34, 40))
    d = ImageDraw.Draw(im)
    # 4 blue direction plates (512x128) at y=0 and y=128
    dirs = [
        ("中環 Central", "→"), ("尖沙咀 Tsim Sha Tsui", "→"),
        ("灣仔 Wan Chai", "→"), ("← 金鐘 Admiralty", ""),
    ]
    for i, (txt, arr) in enumerate(dirs):
        x = (i % 2) * 512
        y = (i // 2) * 128
        d.rectangle([x, y, x + 512, y + 128], fill=(14, 66, 132))
        d.rectangle([x + 6, y + 6, x + 506, y + 122], outline=(244, 248, 255), width=5)
        if i < 3:
            text_fit(d, x + 220, y + 64, txt, FONT_CJK, 46, 350, (255, 255, 255))
            # arrow triangle pointing right
            ax = x + 450
            d.line([(ax - 42, y + 64), (ax + 30, y + 64)], fill=(255, 255, 255), width=12)
            d.polygon([(ax + 4, y + 36), (ax + 42, y + 64), (ax + 4, y + 92)], fill=(255, 255, 255))
        else:
            d.line([(x + 68, y + 64), (x + 140, y + 64)], fill=(255, 255, 255), width=12)
            d.polygon([(x + 106, y + 36), (x + 68, y + 64), (x + 106, y + 92)], fill=(255, 255, 255))
            text_fit(d, x + 330, y + 64, "金鐘 Admiralty", FONT_CJK, 44, 320, (255, 255, 255))

    # y=256..512: minibus red sign, postbox red label, postbox green label, PCCW-style kiosk side card
    # (0,256) red minibus icon sign like ref_00130
    x = 0
    d.rectangle([x, 256, x + 256, 512], fill=(246, 244, 236))
    d.rectangle([x + 8, 264, x + 248, 504], outline=(40, 44, 48), width=4)
    text_fit(d, x + 128, 296, "候車處", FONT_CJK, 36, 220, (28, 32, 36))
    d.rectangle([x + 20, 326, x + 236, 438], fill=(204, 44, 36))
    d.rounded_rectangle([x + 48, 356, x + 208, 406], radius=8, outline=(255, 255, 255), width=7)
    d.ellipse([x + 64, 398, x + 88, 422], fill=(255, 255, 255))
    d.ellipse([x + 168, 398, x + 192, 422], fill=(255, 255, 255))
    text_fit(d, x + 128, 468, "請排隊上車", FONT_CJK, 30, 216, (32, 36, 40))

    # Postbox collection plates
    for j, (bg, fg, code) in enumerate([((250, 242, 218), (176, 28, 34), "POST"), ((244, 246, 236), (26, 102, 66), "POST")]):
        x = 256 + j * 256
        d.rectangle([x, 256, x + 256, 512], fill=bg)
        d.rectangle([x + 10, 266, x + 246, 502], outline=fg, width=6)
        text_fit(d, x + 128, 304, code, FONT_LATIN, 48, 200, fg)
        text_fit(d, x + 128, 354, "郵 政", FONT_CJK, 44, 190, fg)
        d.line([(x + 30, 384), (x + 226, 384)], fill=fg, width=3)
        text_fit(d, x + 128, 412, "開箱時間 COLLECTION", FONT_CJK, 20, 210, fg)
        text_fit(d, x + 128, 446, "09:00   15:30", FONT_LATIN, 28, 200, (36, 40, 44))
        text_fit(d, x + 128, 480, "最後郵件 LAST POST", FONT_CJK, 20, 210, fg)

    # (768,256) PCCW-like phone info card (blue-white)
    x = 768
    d.rectangle([x, 256, x + 256, 512], fill=(232, 242, 250))
    d.rectangle([x + 10, 266, x + 246, 502], outline=(24, 104, 166), width=5)
    text_fit(d, x + 128, 304, "本地通話", FONT_CJK, 38, 210, (20, 84, 140))
    text_fit(d, x + 128, 352, "LOCAL CALL", FONT_LATIN, 26, 210, (24, 104, 166))
    d.rectangle([x + 30, 380, x + 226, 468], fill=(24, 104, 166))
    text_fit(d, x + 128, 412, "$2 / 5分鐘", FONT_CJK, 32, 180, (255, 255, 255))
    text_fit(d, x + 128, 482, "緊急求助 999", FONT_CJK, 22, 210, (190, 34, 38))

    # 2 phone header strips (512x128) at y=512
    for i, label in enumerate([("電話  TELEPHONE"), ("電話亭  PHONE KIOSK")]):
        x = i * 512
        vgrad(d, (x, 512, x + 512, 640), (24, 128, 152), (16, 86, 118))
        text_fit(d, x + 256, 576, label, FONT_CJK, 52, 468, (255, 255, 255))

    # 4 notice stickers at y=640 (256x256)
    notices = [
        draw_notice_plate("營業中|OPEN", "#b42228", "#ffffff", "#f4d57a"),
        draw_notice_plate("24小時|營業", "#154b8b", "#ffffff", "#d8ecff"),
        draw_notice_plate("請勿阻塞|NO BLOCKING", "#f3d44d", "#1d2228", "#1d2228"),
        draw_notice_plate("小心台階|MIND STEP", "#f5efe2", "#b02a24", "#b02a24"),
    ]
    for i, nt in enumerate(notices):
        im.paste(nt, (i * 256, 640))

    # y=896..1024: 2 route/shelter header banners (512x128)
    for i, txt in enumerate(["巴士站  BUS STOP", "專線小巴  MINIBUS"]):
        x = i * 512
        bg = (196, 34, 40) if i == 0 else (24, 118, 66)
        d.rectangle([x, 896, x + 512, 1024], fill=bg)
        d.rectangle([x + 6, 902, x + 506, 1018], outline=(250, 246, 232), width=4)
        text_fit(d, x + 256, 960, txt, FONT_CJK, 52, 470, (255, 255, 255))
    im.save(path, "PNG")


if __name__ == "__main__":
    make_shopfront_atlas(os.path.join(OUT_DIR, "shopfront_atlas.png"))
    make_shutters(os.path.join(OUT_DIR, "shop_shutters.png"))
    make_curbside_atlas(os.path.join(OUT_DIR, "curbside_signs_atlas.png"))
    make_props_atlas(os.path.join(OUT_DIR, "street_props_atlas.png"))
    print("Wrote streetscape textures to", OUT_DIR)
