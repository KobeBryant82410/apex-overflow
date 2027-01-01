#!/usr/bin/env python3
"""Original procedural PBR textures for Hong Kong empty-lot landscape overlays.

Outputs into release/godot/assets/models/hongkong/routes/landscape/:
  granite_plaza.png / _n.png       4.8m tile: 0.6 x 0.3m running-bond granite
  granite_border.png / _n.png      4.8m tile: darker granite soldier/band slabs
  promenade_deck.png / _n.png      4.8m tile: 0.15 x 1.2m composite timber decking
  promenade_paver.png / _n.png     3.2m tile: 0.20 x 0.10m permeable concrete pavers
  grass_lawn.png / _n.png          7.0m tile: subtropical multi-tone turf
  planting_mulch.png / _n.png      2.4m tile: bark-chip planting-bed mulch
  court_basketball.png             32 x 19m unique UV: 28 x 15m playing court + apron
  court_futsal.png                 34 x 22m unique UV: 30 x 18m playing pitch + apron
"""
from __future__ import annotations
import math
from pathlib import Path
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parents[3]
OUT = ROOT / "release/godot/assets/models/hongkong/routes/landscape"
OUT.mkdir(parents=True, exist_ok=True)
RNG = np.random.default_rng(8522027)


def periodic_noise(h: int, w: int, sigma_y: float, sigma_x: float | None = None, rng=RNG) -> np.ndarray:
    """Seamless band-limited Gaussian noise in roughly [-1, 1]."""
    sx = sigma_y if sigma_x is None else sigma_x
    arr = rng.standard_normal((h, w)).astype(np.float32)
    fy = np.fft.fftfreq(h)[:, None]
    fx = np.fft.rfftfreq(w)[None, :]
    filt = np.exp(-2.0 * (np.pi ** 2) * ((fy * sigma_y) ** 2 + (fx * sx) ** 2))
    spec = np.fft.rfft2(arr) * filt
    out = np.fft.irfft2(spec, s=(h, w)).astype(np.float32)
    out -= out.mean()
    std = float(out.std()) or 1.0
    return np.clip(out / std, -2.8, 2.8)


def save_normal(height: np.ndarray, name: str, strength: float = 1.0) -> None:
    dx = (np.roll(height, -1, axis=1) - np.roll(height, 1, axis=1)) * 0.5
    dy = (np.roll(height, -1, axis=0) - np.roll(height, 1, axis=0)) * 0.5
    nx = -dx * strength
    ny = -dy * strength
    nz = np.ones_like(height)
    norm = np.sqrt(nx * nx + ny * ny + nz * nz)
    rgb = np.stack([(nx / norm * 0.5 + 0.5), (ny / norm * 0.5 + 0.5), (nz / norm * 0.5 + 0.5)], axis=-1)
    Image.fromarray(np.clip(rgb * 255.0, 0, 255).astype(np.uint8), "RGB").save(OUT / name, optimize=True)


def save_rgb(arr: np.ndarray, name: str) -> None:
    Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), "RGB").save(OUT / name, optimize=True)


def granite_pavers(name: str, nname: str, border: bool = False) -> None:
    n = 1024
    # 4.8m square: 0.6x0.3m slabs (128x64 px). Border variant uses 0.8x0.4m darker slabs.
    bw, bh = (102, 85) if border else (128, 64)
    if border:
        # 6 columns x 12 rows = 0.8 x 0.4 m at 4.8m tile (102.4 -> exact 6 cols with 102/103 alternating via float edges)
        cols, rows = 6, 12
        bw, bh = 1024 / cols, 1024 / rows
    mortar = np.array([116, 113, 108] if not border else [78, 78, 77], dtype=np.float32)
    arr = np.zeros((n, n, 3), dtype=np.float32) + mortar
    grain = periodic_noise(n, n, 0.55, 0.55) * 8.0 + periodic_noise(n, n, 4.0, 4.0) * 5.0
    height = periodic_noise(n, n, 1.2, 1.2) * 0.35
    # mortar joints height low
    nrows = int(math.ceil(n / bh)) + 2
    ncols = int(math.ceil(n / bw)) + 2
    local = np.random.default_rng(41 if border else 17)
    for r in range(nrows):
        y0f = r * bh
        y0, y1 = int(round(y0f)), int(round((r + 1) * bh))
        offset = (r % 2) * (bw * 0.5)
        for c in range(-1, ncols):
            x0f = c * bw - offset
            xa, xb = int(round(x0f)), int(round(x0f + bw))
            for xx in range(max(0, xa), min(n, xb)):
                pass
            x_start, x_end = max(0, xa + 2), min(n, xb - 2)
            yy0, yy1 = max(0, y0 + 2), min(n, y1 - 2)
            if x_end <= x_start or yy1 <= yy0:
                continue
            if border:
                base = np.array([143, 140, 134]) + local.normal(0, 6, 3)
            else:
                warm = local.normal(0, 6.0)
                cool = local.normal(0, 2.0)
                base = np.array([188 + warm, 183 + warm * 0.85 + cool * 0.25, 175 + warm * 0.7 - cool * 0.3])
            patch_n = grain[yy0:yy1, x_start:x_end]
            patch = np.zeros((yy1 - yy0, x_end - x_start, 3), dtype=np.float32) + base
            patch += patch_n[..., None] * np.array([1.0, 0.96, 0.9])
            # mineral biotite/quartz speckles
            u = local.random(patch.shape[:2])
            speck = u < 0.024
            light = (u > 0.986)
            patch[speck] *= 0.58
            patch[light] = np.minimum(245, patch[light] * 1.13 + 8)
            # soft mineral clouding
            cloud = periodic_noise(yy1 - yy0, x_end - x_start, 9, 14, local)
            patch += cloud[..., None] * 2.4
            arr[yy0:yy1, x_start:x_end] = patch
            # bevelled stone edge highlights/shadows
            arr[yy0, x_start:x_end] += 12
            arr[yy1 - 1, x_start:x_end] -= 14
            arr[yy0:yy1, x_start] += 9
            height[yy0:yy1, x_start:x_end] += 1.0
            height[yy0, x_start:x_end] += 0.4
            height[yy1 - 1, x_start:x_end] -= 0.5
            # fix vertical edge highlight explicitly (non-periodic interior)
            arr[yy0:yy1, min(n - 1, x_end - 1)] -= 10
    # Large-scale subtle weathering/moisture variation
    macro = periodic_noise(n, n, 95, 95)
    arr += macro[..., None] * 3.5
    save_rgb(arr, name)
    height = height + grain * 0.03
    save_normal(height, nname, 1.35 if not border else 1.1)


def promenade_deck() -> None:
    n = 1024
    rows = 32  # 0.15m planks over 4.8m
    bh = n / rows  # 32 px
    pw = 256      # 1.2m plank length
    grain = periodic_noise(n, n, 0.8, 22.0) * 9.0 + periodic_noise(n, n, 2.0, 5.0) * 4.0
    arr = np.zeros((n, n, 3), dtype=np.float32)
    height = np.zeros((n, n), dtype=np.float32)
    local = np.random.default_rng(77)
    for r in range(rows):
        y0, y1 = int(round(r * bh)) + 1, int(round((r + 1) * bh)) - 1
        shift = (r % 4) * 64 + (r % 3) * 21
        v = float(local.normal(0, 8.5))
        base = np.array([158 + v, 126 + v * 0.86, 90 + v * 0.68])
        if r % 11 == 4:
            w = float(local.normal(0, 5))
            base = np.array([142 + w, 132 + w, 116 + w])  # occasional weathered grey-brown board
        for seg in range(-1, 5):
            xa, xb = seg * pw - shift, (seg + 1) * pw - shift
            xs, xe = max(0, xa + 1), min(n, xb - 1)
            if xe <= xs:
                continue
            tone = local.normal(0, 4.5)
            patch = np.zeros((y1 - y0, xe - xs, 3), dtype=np.float32) + (base + np.array([tone, tone * 0.9, tone * 0.75]))
            patch += grain[y0:y1, xs:xe][..., None] * np.array([1.0, 0.85, 0.65])
            arr[y0:y1, xs:xe] = patch
            height[y0:y1, xs:xe] = 1.0 + grain[y0:y1, xs:xe] * 0.025
            arr[y0, xs:xe] += 10
            arr[y1 - 1, xs:xe] -= 15
            # butt joint
            arr[y0:y1, xs] = np.array([74, 57, 42])
            height[y0:y1, xs] = -1.0
        # seam between courses
        arr[max(0, y0 - 1), :] = np.array([68, 52, 39])
        height[max(0, y0 - 1), :] = -1.2
    arr += periodic_noise(n, n, 120, 90)[..., None] * 2.5
    save_rgb(arr, "promenade_deck.png")
    save_normal(height, "promenade_deck_n.png", 1.8)


def promenade_paver() -> None:
    n = 1024  # 3.2m tile, 0.2x0.1m bricks -> 64px x 32px, 16 cols x 32 rows
    arr = np.zeros((n, n, 3), dtype=np.float32)
    grain = periodic_noise(n, n, 0.6, 0.6) * 7.0
    height = np.zeros((n, n), dtype=np.float32)
    local = np.random.default_rng(109)
    for r in range(32):
        y0, y1 = r * 32 + 1, (r + 1) * 32 - 1
        off = 32 if r % 2 else 0
        for c in range(-1, 17):
            xa, xb = c * 64 - off, (c + 1) * 64 - off
            xs, xe = max(0, xa + 2), min(n, xb - 2)
            if xe <= xs:
                continue
            v = local.normal(0, 6)
            col = np.array([192 + v, 191 + v, 185 + v * 0.9])
            if (c + r * 3) % 29 == 0:
                col += np.array([-12, -9, -4])
            arr[y0:y1, xs:xe] = col + grain[y0:y1, xs:xe][:, :, None]
            arr[y0, xs:xe] += 8
            arr[y1 - 1, xs:xe] -= 9
            height[y0:y1, xs:xe] = 1.0 + grain[y0:y1, xs:xe] * 0.03
        arr[y0 - 1, :] = np.array([137, 137, 132])
        height[y0 - 1, :] = -1.0
    arr += periodic_noise(n, n, 70, 70)[..., None] * 3
    save_rgb(arr, "promenade_paver.png")
    save_normal(height, "promenade_paver_n.png", 1.2)


def grass_lawn() -> None:
    n = 1024  # 7m tile
    p1 = periodic_noise(n, n, 55, 55)
    p2 = periodic_noise(n, n, 18, 24)
    p3 = periodic_noise(n, n, 3.5, 2.0)
    fine = RNG.standard_normal((n, n)).astype(np.float32)
    # Blend olive, emerald and slightly dry warm patches organically
    dry = np.clip((p1 + 0.4 * p2) * 0.35 + 0.35, 0, 1)
    lush = np.clip((-p1 + 0.5 * p2) * 0.3 + 0.45, 0, 1)
    base = np.zeros((n, n, 3), dtype=np.float32)
    for ch in range(3):
        base[..., ch] = 62 + dry * np.array([38, 24, 12])[ch] + lush * np.array([-12, 14, -6])[ch] + p2 * 5 + p3 * 5 + fine * 4.5
    base[..., 0] *= 0.78
    base[..., 1] *= 1.16
    base[..., 2] *= 0.68
    img = Image.fromarray(np.clip(base, 0, 255).astype(np.uint8), "RGB")
    draw = ImageDraw.Draw(img)
    local = np.random.default_rng(333)
    # Fine individual grass blades (periodic wrap by drawing shifted copies near borders)
    blades = []
    for _ in range(42000):
        x = float(local.uniform(0, n)); y = float(local.uniform(0, n))
        length = float(local.uniform(3, 9)); ang = float(local.normal(math.pi * 0.5, 0.55))
        dx, dy = math.cos(ang) * length, math.sin(ang) * length
        delta = int(local.integers(-18, 24))
        col = (int(np.clip(52 + delta + dry[int(y), int(x)] * 24, 22, 120)),
               int(np.clip(94 + delta + dry[int(y), int(x)] * 14, 48, 150)),
               int(np.clip(42 + delta * 0.5, 22, 90)))
        blades.append((x, y, dx, dy, col))
    for x, y, dx, dy, col in blades:
        draw.line((x, y, x + dx, y + dy), fill=col, width=1)
        for ox in (-n, 0, n):
            for oy in (-n, 0, n):
                xx, yy = x + ox, y + oy
                if -12 <= xx <= n + 12 and -12 <= yy <= n + 12 and (ox != 0 or oy != 0):
                    draw.line((xx, yy, xx + dx, yy + dy), fill=col, width=1)
    # Sparse tiny clover/flower flecks kept natural (very few)
    for _ in range(220):
        x = float(local.uniform(0, n)); y = float(local.uniform(0, n))
        r = float(local.uniform(0.7, 1.5))
        draw.ellipse((x - r, y - r, x + r, y + r), fill=(138, 151, 92))
    img.save(OUT / "grass_lawn.png", optimize=True)
    h = p3 * 0.35 + fine * 0.12 + periodic_noise(n, n, 1.4, 1.4) * 0.2
    save_normal(h, "grass_lawn_n.png", 0.75)


def planting_mulch() -> None:
    n = 1024  # 2.4m tile
    bg = np.array([58, 43, 32], dtype=np.float32)
    arr = np.zeros((n, n, 3), dtype=np.float32) + bg + periodic_noise(n, n, 8, 8)[..., None] * 5
    height = periodic_noise(n, n, 4, 4) * 0.2
    img = Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), "RGB")
    draw = ImageDraw.Draw(img)
    him = Image.new("L", (n, n), 128)
    hdraw = ImageDraw.Draw(him)
    local = np.random.default_rng(909)
    palette = [(104, 72, 47), (88, 61, 41), (124, 87, 57), (73, 52, 38), (135, 96, 63), (95, 69, 49)]
    chips = []
    for _ in range(13500):
        x = float(local.uniform(0, n)); y = float(local.uniform(0, n))
        ln = float(local.uniform(7, 24)); wd = float(local.uniform(4, 11)); ang = float(local.uniform(0, math.pi * 2))
        ca, sa = math.cos(ang), math.sin(ang)
        pts = []
        for lx, ly in ((-ln * .5, -wd * .35), (-ln * .35, -wd * .55), (ln * .45, -wd * .42), (ln * .52, wd * .28), (ln * .1, wd * .55), (-ln * .48, wd * .4)):
            lx2, ly2 = lx + local.normal(0, 0.8), ly + local.normal(0, 0.6)
            pts.append((x + lx2 * ca - ly2 * sa, y + lx2 * sa + ly2 * ca))
        col = palette[int(local.integers(0, len(palette)))]
        delta = int(local.normal(0, 8))
        col = tuple(int(np.clip(c + delta, 30, 170)) for c in col)
        hv = int(local.integers(170, 245))
        chips.append((pts, col, hv))
    for ox in (-n, 0, n):
        for oy in (-n, 0, n):
            for pts, col, hv in chips:
                q = [(px + ox, py + oy) for px, py in pts]
                if max(px for px, _ in q) < -30 or min(px for px, _ in q) > n + 30 or max(py for _, py in q) < -30 or min(py for _, py in q) > n + 30:
                    continue
                draw.polygon(q, fill=col)
                hdraw.polygon(q, fill=hv)
                # subtle top edge highlight
                draw.line(q[0:3], fill=tuple(min(185, c + 20) for c in col), width=1)
    img = img.filter(ImageFilter.GaussianBlur(0.35))
    img.save(OUT / "planting_mulch.png", optimize=True)
    h = np.asarray(him, dtype=np.float32) / 255.0
    h = np.asarray(Image.fromarray(np.clip(h * 255, 0, 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(0.8)), dtype=np.float32) / 255.0
    save_normal(h, "planting_mulch_n.png", 2.4)


def acrylic_noise(w: int, h: int, seed: int) -> np.ndarray:
    local = np.random.default_rng(seed)
    low = periodic_noise(h, w, 45, 45, local) * 2.2
    grain = local.standard_normal((h, w)).astype(np.float32) * 2.3
    return low + grain


def apply_court_paint(base: np.ndarray, regions: list[tuple[np.ndarray, tuple[int, int, int]]], noise: np.ndarray) -> Image.Image:
    arr = base.copy()
    for mask, col in regions:
        for ch in range(3):
            plane = arr[..., ch]
            plane[mask] = col[ch] + noise[mask]
    img = Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), "RGB")
    return img


def basketball_court() -> None:
    ppm = 64
    Wm, Hm = 32.0, 19.0
    Lm, Bm = 28.0, 15.0
    w, h = int(Wm * ppm), int(Hm * ppm)
    noise = acrylic_noise(w, h, 501)
    # outer green apron
    arr = np.zeros((h, w, 3), dtype=np.float32) + np.array([50, 115, 94], dtype=np.float32)
    yy, xx = np.mgrid[0:h, 0:w]
    mx, my = xx / ppm, yy / ppm
    in_play = (mx >= 2) & (mx <= 30) & (my >= 2) & (my <= 17)
    arr[in_play] = (182, 87, 65)  # brick red acrylic playing floor
    # paint keys in blue
    # left baseline x=2, right x=30, centre x=16
    left_key = (mx >= 2) & (mx <= 7.8) & (np.abs(my - 9.5) <= 2.45)
    right_key = (mx <= 30) & (mx >= 24.2) & (np.abs(my - 9.5) <= 2.45)
    arr[left_key | right_key] = (43, 103, 138)
    # centre circle slightly blue tint
    centre_circle = ((mx - 16.0) ** 2 + (my - 9.5) ** 2) <= 1.8 ** 2
    arr[centre_circle] = (43, 103, 138)
    img = Image.fromarray(np.clip(arr + noise[..., None], 0, 255).astype(np.uint8), "RGB")
    d = ImageDraw.Draw(img)
    white = (244, 243, 234)
    yellow = (246, 202, 65)
    lw = 5

    def pt(xm, ym): return (xm * ppm, ym * ppm)
    def line(points, fill=white, width=lw): d.line([pt(x, y) for x, y in points], fill=fill, width=width, joint="curve")
    def rect(x0, y0, x1, y1, outline=white, width=lw): d.rectangle((*pt(x0, y0), *pt(x1, y1)), outline=outline, width=width)
    def arc(cx, cy, r, a0, a1, fill=white, width=lw):
        d.arc(((cx - r) * ppm, (cy - r) * ppm, (cx + r) * ppm, (cy + r) * ppm), start=a0, end=a1, fill=fill, width=width)

    rect(2, 2, 30, 17)
    line([(16, 2), (16, 17)])
    # circle outline on top of blue fill
    arc(16, 9.5, 1.8, 0, 360, white, lw)
    # left and right half court markings
    for sign in (-1, 1):
        baseline_x = 2.0 if sign < 0 else 30.0
        # key outline
        x_in = baseline_x - sign * 5.8
        rect(min(baseline_x, x_in), 9.5 - 2.45, max(baseline_x, x_in), 9.5 + 2.45, white, lw)
        # free throw circle: solid half toward centre, dashed outer half
        ft_cx = x_in
        if sign < 0:
            arc(ft_cx, 9.5, 1.8, -90, 90, white, lw)
            arc(ft_cx, 9.5, 1.8, 90, 270, white, lw)  # redraw full circle cleanly
        else:
            arc(ft_cx, 9.5, 1.8, -90, 270, white, lw)
        # rim centre 1.58m from baseline; hoop projection on floor
        rim_x = baseline_x - sign * 1.58
        # restricted area arc radius 1.25m facing inward
        # PIL angles clockwise from +x axis
        if sign < 0:
            arc(rim_x, 9.5, 1.25, -90, 90, white, lw)
        else:
            arc(rim_x, 9.5, 1.25, 90, 270, white, lw)
        # 3-point corner lines and arc (r=6.75, corner y offset 6.6 from centre -> y=2.9 and 16.1)
        dy = 6.6
        r3 = 6.75
        dx_arc = math.sqrt(r3 * r3 - dy * dy)
        corner_x = baseline_x - sign * 2.99  # line 2.99m from baseline where corner straight ends (6.75m dist)
        # exact intersection: |x-rim_x|=dx_arc along arc
        arc_top = (rim_x - sign * dx_arc, 9.5 - dy)
        arc_bot = (rim_x - sign * dx_arc, 9.5 + dy)
        # draw 3pt arc angles from rim centre
        theta = math.degrees(math.atan2(dy, dx_arc))
        if sign < 0:
            arc(rim_x, 9.5, r3, -theta, theta, white, lw)
        else:
            arc(rim_x, 9.5, r3, 180 - theta, 180 + theta, white, lw)
        line([(baseline_x, 9.5 - dy), arc_top], white, lw)
        line([(baseline_x, 9.5 + dy), arc_bot], white, lw)
        # neutral zone / hash marks in yellow along key
        for off in (1.8, 3.0, 4.2):
            hx = baseline_x - sign * off
            line([(hx, 9.5 - 2.45), (hx, 9.5 - 2.45 - 0.28)], yellow, 4)
            line([(hx, 9.5 + 2.45), (hx, 9.5 + 2.45 + 0.28)], yellow, 4)
    # Bench / team bench markings on apron sideline in yellow
    for xm in (10.0, 22.0):
        line([(xm, 1.35), (xm, 1.75)], yellow, 4)
        line([(xm, 17.25), (xm, 17.65)], yellow, 4)
    img.save(OUT / "court_basketball.png", optimize=True)


def futsal_court() -> None:
    ppm = 64
    Wm, Hm = 34.0, 22.0  # outer apron rectangle
    Lm, Bm = 30.0, 18.0  # pitch
    w, h = int(Wm * ppm), int(Hm * ppm)
    noise = acrylic_noise(w, h, 777)
    arr = np.zeros((h, w, 3), dtype=np.float32) + np.array([52, 119, 93], dtype=np.float32)
    yy, xx = np.mgrid[0:h, 0:w]
    mx, my = xx / ppm, yy / ppm
    in_pitch = (mx >= 2) & (mx <= 32) & (my >= 2) & (my <= 20)
    # subtle mown/panel bands every 2.5m along length
    band = ((np.floor((mx - 2.0) / 2.5).astype(int) % 2) == 0)
    pitch_col = np.where(band[..., None], np.array([43, 114, 133], dtype=np.float32), np.array([39, 107, 126], dtype=np.float32))
    arr[in_pitch] = pitch_col[in_pitch]
    # penalty areas in warm brick-red accent zones (semicircle D arc + rectangular apron strip)
    left_pen = ((mx - 2.0) >= 0) & ((mx - 2.0) <= 6.0) & (np.abs(my - 11.0) <= 6.0) & (((mx - 2.0) ** 2 + (my - 11.0) ** 2) <= 36.0)
    right_pen = ((32.0 - mx) >= 0) & ((32.0 - mx) <= 6.0) & (np.abs(my - 11.0) <= 6.0) & (((32.0 - mx) ** 2 + (my - 11.0) ** 2) <= 36.0)
    arr[left_pen | right_pen] = (178, 86, 67)
    img = Image.fromarray(np.clip(arr + noise[..., None], 0, 255).astype(np.uint8), "RGB")
    d = ImageDraw.Draw(img)
    white = (245, 245, 238)
    yellow = (248, 205, 64)
    lw = 5

    def pt(x, y): return (x * ppm, y * ppm)
    def line(pts, fill=white, width=lw): d.line([pt(x, y) for x, y in pts], fill=fill, width=width, joint="curve")
    def arc(cx, cy, r, a0, a1, fill=white, width=lw):
        d.arc(((cx - r) * ppm, (cy - r) * ppm, (cx + r) * ppm, (cy + r) * ppm), a0, a1, fill=fill, width=width)

    d.rectangle((*pt(2, 2), *pt(32, 20)), outline=white, width=lw)
    line([(17, 2), (17, 20)])
    arc(17, 11, 3.0, 0, 360)
    # centre spot + penalty spots
    for sx, sy in [(17, 11), (2 + 6, 11), (32 - 6, 11)]:
        d.ellipse(((sx - .12) * ppm, (sy - .12) * ppm, (sx + .12) * ppm, (sy + .12) * ppm), fill=white)
    # futsal penalty D arcs radius 6m around goal centres on goal lines x=2 and x=32
    # arc from angle +/-acos? penalty D is outside line 6m from goal centre, only inside pitch
    # endpoints where circle meets goal line? Futsal arc is 6m radius from goalpost midpoint up to 6m line (6m perpendicular at apex)
    # Standard 6m penalty area = semicircle radius 6m from goal centre (chord along goal line)
    arc(2, 11, 6, -90, 90, white, lw)
    arc(32, 11, 6, 90, 270, white, lw)
    # repaint the red D interiors? Already coloured via exact circle mask.
    # corner arcs
    arc(2, 2, .35, 0, 90, white, 4)
    arc(32, 2, .35, 90, 180, white, 4)
    arc(32, 20, .35, 180, 270, white, 4)
    arc(2, 20, .35, 270, 360, white, 4)
    # yellow substitution zone ticks on near touchline
    for xm in (14.0, 20.0):
        line([(xm, 1.1), (xm, 2.0)], yellow, 5)
        line([(xm, 20.0), (xm, 20.9)], yellow, 5)
    img.save(OUT / "court_futsal.png", optimize=True)


if __name__ == "__main__":
    granite_pavers("granite_plaza.png", "granite_plaza_n.png", False)
    granite_pavers("granite_border.png", "granite_border_n.png", True)
    promenade_deck()
    promenade_paver()
    grass_lawn()
    planting_mulch()
    basketball_court()
    futsal_court()
    print("Wrote landscape textures to", OUT)
